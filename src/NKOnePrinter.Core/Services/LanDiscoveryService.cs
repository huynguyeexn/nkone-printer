using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    public class LanDiscoveryService
    {
        /// <summary>A PC that lets others in but does not answer about its printers would otherwise hold up the scan for a minute.</summary>
        private const int ListPrintersMs = 10000;
        private const string NoAnswer = "(Máy này không trả lời danh sách máy in)";

        private readonly PrinterModelService _modelService = new PrinterModelService();

        public static string DetectLocalSubnetPrefix()
        {
            return ListLocalSubnetPrefixes().FirstOrDefault() ?? "192.168.1";
        }

        /// <summary>The first three numbers of every network this PC is on, the ones with a gateway first.</summary>
        public static List<string> ListLocalSubnetPrefixes()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces()
                    .Where(ni => ni.OperationalStatus == OperationalStatus.Up
                        && ni.NetworkInterfaceType != NetworkInterfaceType.Loopback && ni.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    .Select(ni => ni.GetIPProperties())
                    .OrderByDescending(p => p.GatewayAddresses.Count > 0)
                    .SelectMany(p => p.UnicastAddresses)
                    .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(u => u.Address.GetAddressBytes())
                    .Where(b => !(b[0] == 169 && b[1] == 254)) // APIPA
                    .Select(b => string.Format("{0}.{1}.{2}", b[0], b[1], b[2]))
                    .Distinct().ToList();
            }
            catch (NetworkInformationException)
            {
                return new List<string>();
            }
        }

        /// <summary>Every address of this PC.</summary>
        internal static HashSet<string> ListOwnAddresses()
        {
            return new HashSet<string>(NetworkInterface.GetAllNetworkInterfaces()
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address.ToString()));
        }

        public async Task<List<LanDiscoveredDevice>> ScanSubnetAsync(
            string subnetPrefix,
            Action<LanDiscoveredDevice> onDeviceFound = null,
            Action<int, int> onProgress = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var discovered = new List<LanDiscoveredDevice>();
            if (string.IsNullOrWhiteSpace(subnetPrefix))
                return discovered;

            string cleanPrefix = subnetPrefix.Trim().TrimEnd('.');
            var sync = new object();
            int completed = 0;
            const int total = 254;
            var own = ListOwnAddresses();

            using (var gate = new SemaphoreSlim(64))
            {
                var tasks = new List<Task>();
                for (int hostOctet = 1; hostOctet <= total; hostOctet++)
                {
                    string ip = cleanPrefix + "." + hostOctet;
                    tasks.Add(Task.Run(async () =>
                    {
                        await gate.WaitAsync(cancellationToken);
                        try
                        {
                            if (cancellationToken.IsCancellationRequested) return;

                            var t445 = ProbeTcpAsync(ip, 445, 350);
                            var t9100 = ProbeTcpAsync(ip, 9100, 350);
                            await Task.WhenAll(t445, t9100);

                            bool open445 = t445.Result;
                            bool open9100 = t9100.Result;

                            if (open445 || open9100)
                            {
                                bool isThisComputer = own.Contains(ip);
                                var modelTask = open9100 && !isThisComputer ? _modelService.GetModelAsync(ip) : Task.FromResult<string>(null);
                                string hostName = isThisComputer ? Environment.MachineName : await ResolveHostNameAsync(ip, 400);
                                string sharedSummary = string.Empty;
                                string notSharedSummary = string.Empty;
                                string suggestedTarget = open9100 ? ip : @"\\" + (string.IsNullOrEmpty(hostName) ? ip : hostName);

                                if (open445)
                                {
                                    int err = 0;
                                    var shares = await SlowCall.RunAsync(() => WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_NAME, @"\\" + ip, out err),
                                        ListPrintersMs, null, cancellationToken);
                                    if (shares == null)
                                    {
                                        sharedSummary = NoAnswer;
                                    }
                                    else if (err == 0 && shares.Count > 0)
                                    {
                                        var shared = shares.Where(IsReachable).Select(PrinterNameOf).ToList();
                                        sharedSummary = shared.Count > 0 ? string.Join(", ", shared) : "(Không có máy in share)";
                                        notSharedSummary = string.Join(", ", shares.Where(s => !IsReachable(s)).Select(PrinterNameOf));
                                        // Only a shared printer can be connected to.
                                        if (shared.Count > 0) suggestedTarget = @"\\" + (string.IsNullOrEmpty(hostName) ? ip : hostName) + @"\" + shared[0];
                                    }
                                    else
                                    {
                                        sharedSummary = err == 5 ? "(Cần đăng nhập SMB)" : "(Không có máy in share / Cần quyền)";
                                    }
                                }

                                var ports = new List<string>();
                                if (open445) ports.Add("445(SMB)");
                                if (open9100) ports.Add("9100(RAW)");

                                string model = await modelTask;
                                if (cancellationToken.IsCancellationRequested) return;
                                var device = new LanDiscoveredDevice
                                {
                                    IpAddress = ip,
                                    HostName = string.IsNullOrEmpty(hostName) ? ip : hostName,
                                    DeviceType = open9100
                                        ? (open445 ? "Printer / SMB Host" : "Máy in mạng IP (9100)")
                                        : "Windows Share Host (445)",
                                    OpenPorts = string.Join(", ", ports),
                                    SharedPrintersSummary = open9100 && !open445
                                        ? "Cổng in RAW 9100 trực tiếp" + (model == null ? ". Máy in không cho biết tên." : string.Empty)
                                        : sharedSummary,
                                    SuggestedTargetPath = suggestedTarget,
                                    NotSharedPrintersSummary = notSharedSummary,
                                    PrinterModel = model,
                                    IsThisComputer = isThisComputer
                                };

                                lock (sync)
                                {
                                    discovered.Add(device);
                                }
                                if (onDeviceFound != null) onDeviceFound(device);
                            }
                        }
                        catch
                        {
                        }
                        finally
                        {
                            gate.Release();
                            int done = Interlocked.Increment(ref completed);
                            if (onProgress != null && (done % 10 == 0 || done == total))
                            {
                                onProgress(done, total);
                            }
                        }
                    }, cancellationToken));
                }

                try
                {
                    await Task.WhenAll(tasks);
                }
                catch (OperationCanceledException)
                {
                }
            }

            return discovered.OrderBy(d => d.IpAddress).ToList();
        }

        private static bool IsReachable(PrinterInfoModel printer)
        {
            return printer.IsShared && !string.IsNullOrEmpty(printer.ShareName);
        }

        /// <summary>The share name, or the printer name without the \\computer\ that Windows puts before it.</summary>
        public static string PrinterNameOf(PrinterInfoModel printer)
        {
            if (IsReachable(printer)) return printer.ShareName;
            string name = printer.Name;
            int slash = name.StartsWith(@"\\") ? name.IndexOf('\\', 2) : -1;
            return slash < 0 ? name : name.Substring(slash + 1);
        }

        public static async Task<bool> ProbeTcpAsync(string ip, int port, int timeoutMs)
        {
            try
            {
                using (var client = new TcpClient())
                {
                    var connectTask = client.ConnectAsync(ip, port);
                    connectTask.IgnoreError();
                    var finished = await Task.WhenAny(connectTask, Task.Delay(timeoutMs)).ConfigureAwait(false);
                    return finished == connectTask && client.Connected;
                }
            }
            catch
            {
                return false;
            }
        }

        internal static async Task<string> ResolveHostNameAsync(string ip, int timeoutMs)
        {
            try
            {
                var entry = await SlowCall.RunAsync(() => Dns.GetHostEntry(ip), timeoutMs, null).ConfigureAwait(false);
                if (entry != null)
                {
                    string name = entry.HostName;
                    int dot = name.IndexOf('.');
                    return dot > 0 ? name.Substring(0, dot) : name;
                }
            }
            catch
            {
            }
            return string.Empty;
        }
    }
}
