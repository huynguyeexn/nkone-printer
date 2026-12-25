using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>What was seen of a test page while it went through the queue of this PC.</summary>
    public class TestPrintObservation
    {
        public string PrinterName { get; set; }
        /// <summary>Not 0 when the printer could not be opened, so that nothing was sent.</summary>
        public int OpenError { get; set; }
        /// <summary>False when the Windows command that sends the page reported an error or did not end.</summary>
        public bool CommandEnded { get; set; }
        public bool SeenInQueue { get; set; }
        public bool StillInQueue { get; set; }
        public bool IsStuck { get; set; }
        public bool IsWaitingForPrinter { get; set; }
        public string LastStatus { get; set; }
        /// <summary>Null when the host is not sharing its queue with this app.</summary>
        public bool? SeenOnHost { get; set; }
    }

    /// <summary>
    /// Sends a Windows test page and tells how far it got. Windows only knows that the page left the queue, never that
    /// paper came out, so the person has to answer that.
    /// </summary>
    public class TestPrintService
    {
        private const int PollMs = 300;
        private const int WatchMs = 9000;

        public async Task<TestPrintObservation> SendAsync(string printerName, string p2pHost = null, int p2pPort = 19100, string p2pPin = null, Action<string> onLog = null)
        {
            var log = onLog ?? (_ => { });
            string printer = printerName.Trim();
            var seen = new TestPrintObservation { PrinterName = printer, CommandEnded = true };

            int error;
            int openError = 0;
            var before = new HashSet<uint>((await Task.Run(() => WinSpoolNative.EnumerateJobs(printer, out openError))).Select(j => j.JobId));
            if (openError != 0)
            {
                seen.OpenError = openError;
                return seen;
            }

            bool askHost = !string.IsNullOrWhiteSpace(p2pHost) && !string.IsNullOrWhiteSpace(p2pPin);
            log("Gửi trang thử tới " + printer);
            // Watch while the command runs: a small page can be gone from the queue before the command ends.
            var command = ProcessRunner.RunAsync("rundll32.exe", string.Format("printui.dll,PrintUIEntry /k /n \"{0}\"", printer), 15000);
            var clock = Stopwatch.StartNew();
            string lastLine = null;
            while (clock.ElapsedMilliseconds < WatchMs || !command.IsCompleted)
            {
                var job = await Task.Run(() => WinSpoolNative.EnumerateJobs(printer, out error).FirstOrDefault(j => !before.Contains(j.JobId)));
                seen.StillInQueue = job != null;
                if (job != null)
                {
                    seen.SeenInQueue = true;
                    seen.IsStuck = job.IsSuspectedStuck;
                    seen.IsWaitingForPrinter = job.IsWaitingForPrinter;
                    seen.LastStatus = job.StatusText;
                }
                string line = job != null ? string.Format("Lệnh in {0}: {1}, {2} byte", job.JobId, job.StatusText, job.SizeBytes)
                    : seen.SeenInQueue ? "Lệnh in đã rời hàng đợi của máy này" : null;
                if (line != null && line != lastLine) log(line);
                lastLine = line;

                if (askHost && seen.SeenOnHost != true) seen.SeenOnHost = await AskHostAsync(p2pHost, p2pPort, p2pPin) ?? seen.SeenOnHost;
                if (command.IsCompleted && seen.SeenInQueue && !seen.StillInQueue && (!askHost || seen.SeenOnHost != false)) break;
                await Task.Delay(PollMs);
            }
            if (!seen.StillInQueue) seen.IsStuck = seen.IsWaitingForPrinter = false;
            seen.CommandEnded = (await command).ExitCode == 0;
            return seen;
        }

        private static async Task<bool?> AskHostAsync(string host, int port, string pin)
        {
            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) })
                {
                    http.DefaultRequestHeaders.Add("X-Pin", pin.Trim());
                    var response = await http.GetAsync(string.Format("http://{0}:{1}/api/host-jobs", host.Trim().TrimStart('\\'), port));
                    if (!response.IsSuccessStatusCode) return null;
                    var jobs = SimpleJson.Deserialize<List<PrintJobInfoModel>>(await response.Content.ReadAsStringAsync());
                    return jobs != null && jobs.Count > 0;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is ArgumentException || ex is InvalidOperationException || ex is UriFormatException)
            {
                return null; // Only adds a detail to the result.
            }
        }

        /// <summary>Success means that nothing went wrong on the Windows side. It does not promise that paper came out.</summary>
        public static OperationResult Describe(TestPrintObservation seen)
        {
            string printer = "\"" + seen.PrinterName + "\"";
            if (seen.OpenError != 0)
                return OperationResult.Fail("Chưa in thử được: không mở được máy in " + printer + ". " + ErrorCodeCatalog.Lookup(seen.OpenError).SummaryVi, seen.OpenError);
            if (seen.IsWaitingForPrinter)
                return OperationResult.Fail("Trang thử đang chờ máy in " + printer + " (" + seen.LastStatus + "). Kiểm tra nguồn, giấy và nắp máy. Máy in sẵn sàng là trang tự in ra, không cần gửi lại.");
            if (seen.IsStuck)
                return OperationResult.Fail("Trang thử bị kẹt trong hàng đợi của " + printer + " (" + seen.LastStatus + "). Xóa lệnh in này ở \"Hàng đợi và driver\", rồi kiểm tra driver.");
            if (!seen.SeenInQueue && !seen.CommandEnded)
                return OperationResult.Fail("Windows không gửi được trang thử tới " + printer + ". Kiểm tra driver của máy in.");

            string host = seen.SeenOnHost == null ? string.Empty
                : seen.SeenOnHost.Value ? " Host đã nhận được lệnh in." : " Chưa thấy lệnh in trên Host.";
            if (seen.StillInQueue)
                return OperationResult.Ok("Trang thử vẫn đang in ở " + printer + "." + host);
            return seen.SeenInQueue
                ? OperationResult.Ok("Windows đã gửi xong trang thử tới " + printer + "." + host)
                : OperationResult.Ok("Đã yêu cầu in trang thử ở " + printer + " nhưng app không kịp thấy lệnh in trong hàng đợi." + host);
        }
    }
}
