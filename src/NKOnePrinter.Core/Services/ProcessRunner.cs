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

            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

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
                if (!exited)
                {
                    try { proc.Kill(); } catch { }
                    return new ProcessOutput
                    {
                        ExitCode = -1,
                        StdOut = stdout.ToString(),
                        StdErr = stderr.ToString(),
                        TimedOut = true
                    };
                }

                // Flush async output streams
                proc.WaitForExit();

                return new ProcessOutput
                {
                    ExitCode = proc.ExitCode,
                    StdOut = stdout.ToString().Trim(),
                    StdErr = stderr.ToString().Trim(),
                    TimedOut = false
                };
            }
        }
    }
}
