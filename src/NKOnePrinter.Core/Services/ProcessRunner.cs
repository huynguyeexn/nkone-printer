using System;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;

namespace NKOnePrinter.Core.Services
{
    public class ProcessOutput
    {
        public int ExitCode { get; set; }
        public string StdOut { get; set; }
        public string StdErr { get; set; }
        public bool TimedOut { get; set; }
    }

    public static class ProcessRunner
    {
        public static Task<ProcessOutput> RunAsync(
            string fileName,
            string arguments,
            int timeoutMs = 30000,
            Action<string> onOutputLine = null)
        {
            return Task.Run(() => RunSync(fileName, arguments, timeoutMs, onOutputLine));
        }

        public static ProcessOutput RunSync(
            string fileName,
            string arguments,
            int timeoutMs = 30000,
            Action<string> onOutputLine = null)
        {
            var stdout = new StringBuilder();
            var stderr = new StringBuilder();
            string fullCmd = string.IsNullOrWhiteSpace(arguments) ? fileName : (fileName + " " + arguments);
            var sw = Stopwatch.StartNew();

            AppLogBus.SetActiveCommand(fullCmd);
            AppLogBus.Emit("RUNNING", fullCmd);

            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            try
            {
                using (var proc = new Process { StartInfo = psi })
                {
                    proc.OutputDataReceived += (s, e) =>
                    {
                        if (e.Data != null)
                        {
                            stdout.AppendLine(e.Data);
                            if (onOutputLine != null) onOutputLine(e.Data);
                        }
                    };
                    proc.ErrorDataReceived += (s, e) =>
                    {
                        if (e.Data != null)
                        {
                            stderr.AppendLine(e.Data);
                            if (onOutputLine != null) onOutputLine("[ERR] " + e.Data);
                        }
                    };

                    proc.Start();
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();

                    bool exited = proc.WaitForExit(timeoutMs);
                    sw.Stop();

                    if (!exited)
                    {
                        try { proc.Kill(); } catch { }
                        AppLogBus.Emit("TIMEOUT", string.Format("{0} (>{1} ms)", fullCmd, timeoutMs));
                        return new ProcessOutput
                        {
                            ExitCode = -1,
                            StdOut = stdout.ToString(),
                            StdErr = stderr.ToString(),
                            TimedOut = true
                        };
                    }

                    proc.WaitForExit();

                    AppLogBus.Emit(
                        proc.ExitCode == 0 ? "DONE" : "EXIT=" + proc.ExitCode,
                        string.Format("{0} ({1} ms)", fullCmd, sw.ElapsedMilliseconds));

                    return new ProcessOutput
                    {
                        ExitCode = proc.ExitCode,
                        StdOut = stdout.ToString().Trim(),
                        StdErr = stderr.ToString().Trim(),
                        TimedOut = false
                    };
                }
            }
            catch (Exception ex)
            {
                sw.Stop();
                AppLogBus.Emit("CMD-ERR", fullCmd + " -> " + ex.Message);
                return new ProcessOutput
                {
                    ExitCode = -1,
                    StdOut = stdout.ToString(),
                    StdErr = ex.Message,
                    TimedOut = false
                };
            }
            finally
            {
                AppLogBus.SetActiveCommand(string.Empty);
            }
        }
    }
}
