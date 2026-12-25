using System;
using System.Collections.Generic;
using System.Linq;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;
using NKOnePrinter.Core.Services;

namespace NKOnePrinter.App
{
    public static class CliRunner
    {
        public static int Run(string[] args)
        {
            bool silent = args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase) || a.Equals("-s", StringComparison.OrdinalIgnoreCase));

            if (args.Any(a => a.Equals("--help", StringComparison.OrdinalIgnoreCase) || a.Equals("-h", StringComparison.OrdinalIgnoreCase) || a.Equals("/?")))
            {
                PrintHelp();
                return 0;
            }

            var reg = new WindowsRegistryProvider();
            var backup = new RegistryBackupService();
            var audit = new RegistryAuditService(reg, backup);
            var cred = new CredentialService();
            var trace = new NetworkTraceService(audit, cred);
            var spooler = new SpoolerService();
            var driver = new DriverService();
            var provision = new PrinterProvisionService(audit);
            var profiles = new PrinterProfileService(driver, provision);
            var hostSetup = new HostSetupService(audit, spooler);
            var report = new ReportExportService();

            bool hasError = false;
            var actionLog = new List<string>();
            List<TraceStepResult> traceResults = null;
            string traceTarget = string.Empty;
            string exportPath = string.Empty;
            string profileFile = PrinterProfileService.DefaultProfilePath;

            Action<string> write = msg =>
            {
                actionLog.Add(msg);
                FileLog.Default.Write(msg);
                if (!silent) Console.WriteLine(msg);
            };

            // Pre-scan --export and --profile-file
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i].Equals("--export", StringComparison.OrdinalIgnoreCase))
                    exportPath = args[i + 1];
                else if (args[i].Equals("--profile-file", StringComparison.OrdinalIgnoreCase))
                    profileFile = args[i + 1];
            }

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg.Equals("--silent", StringComparison.OrdinalIgnoreCase) || arg.Equals("-s", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (arg.Equals("--export", StringComparison.OrdinalIgnoreCase) || arg.Equals("--profile-file", StringComparison.OrdinalIgnoreCase))
                {
                    i++;
                    continue;
                }

                if (arg.Equals("--fix-070d", StringComparison.OrdinalIgnoreCase))
                {
                    var res = audit.ApplyPreset(FixPresetId.Fix0x0000070d, true);
                    write("[fix-070d] " + res.Message);
                    if (res.Success) spooler.RestartSpooler(); else hasError = true;
                }
                else if (arg.Equals("--fix-011b", StringComparison.OrdinalIgnoreCase))
                {
                    var res = audit.ApplyPreset(FixPresetId.Fix0x0000011b, true);
                    write("[fix-011b] " + res.Message);
                    if (res.Success) spooler.RestartSpooler(); else hasError = true;
                }
                else if (arg.Equals("--fix-0709", StringComparison.OrdinalIgnoreCase))
                {
                    var res = audit.ApplyPreset(FixPresetId.Fix0x00000709EnableNamedPipe, true);
                    write("[fix-0709] " + res.Message);
                    if (res.Success) spooler.RestartSpooler(); else hasError = true;
                }
                else if (arg.Equals("--fix-0bcb", StringComparison.OrdinalIgnoreCase))
                {
                    var res = audit.ApplyPreset(FixPresetId.Fix0x00000bcb, true);
                    write("[fix-0bcb] " + res.Message);
                    if (res.Success) spooler.RestartSpooler(); else hasError = true;
                }
                else if (arg.Equals("--fix-guest", StringComparison.OrdinalIgnoreCase))
                {
                    var res = audit.ApplyPreset(FixPresetId.FixAllowInsecureGuestAuth, true);
                    write("[fix-guest] " + res.Message);
                    if (!res.Success) hasError = true;
                }
                else if (arg.Equals("--fix-smb-signing", StringComparison.OrdinalIgnoreCase))
                {
                    var res = audit.ApplyPreset(FixPresetId.FixSmbSigningWin11, true);
                    write("[fix-smb-signing] " + res.Message);
                    if (!res.Success) hasError = true;
                }
                else if (arg.Equals("--reset-spooler", StringComparison.OrdinalIgnoreCase))
                {
                    var res = spooler.ResetSpoolerAndClearQueue(false);
                    write("[reset-spooler] " + res.Message);
                    if (!res.Success) hasError = true;
                }
                else if (arg.Equals("--host-setup", StringComparison.OrdinalIgnoreCase))
                {
                    var res = hostSetup.RunHostAutoSetupAsync(write).GetAwaiter().GetResult();
                    write("[host-setup] " + res.Message);
                    if (!res.Success) hasError = true;
                }
                else if (arg.Equals("--trace", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    traceTarget = args[++i];
                    write("[trace] Running 7-layer trace to " + traceTarget + "...");
                    traceResults = trace.RunFullClientTraceAsync(traceTarget, s =>
                    {
                        write(string.Format("  [{0}] Step {1} ({2}): {3}", s.Status, s.StepNumber, s.LayerName, s.Summary));
                    }).GetAwaiter().GetResult();

                    if (traceResults.Any(s => s.Status == CheckStatus.Error)) hasError = true;
                }
                else if (arg.Equals("--install-profile", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string filter = args[++i];
                    var all = profiles.LoadProfiles(profileFile);
                    var matched = all.Where(p =>
                        (!string.IsNullOrEmpty(p.Department) && p.Department.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (!string.IsNullOrEmpty(p.DisplayName) && p.DisplayName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        filter.Equals("all", StringComparison.OrdinalIgnoreCase)).ToList();

                    if (matched.Count == 0)
                    {
                        write("[install-profile] Không tìm thấy hồ sơ khớp với: " + filter);
                        hasError = true;
                    }
                    else
                    {
                        foreach (var entry in matched)
                        {
                            var res = profiles.InstallProfileEntryAsync(entry, profileFile, write).GetAwaiter().GetResult();
                            write("[install-profile] " + entry.DisplayName + " -> " + res.Message);
                            if (!res.Success) hasError = true;
                        }
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(exportPath))
            {
                string md = report.BuildMarkdownReport(traceTarget, traceResults, audit.AuditAll(), null, actionLog);
                report.SaveReport(exportPath, md);
                write("[export] Đã xuất báo cáo tới: " + exportPath);
            }

            return hasError ? 1 : 0;
        }

        private static void PrintHelp()
        {
            Console.WriteLine("NKOne Printer Doctor " + UpdateService.DisplayVersion + " — CLI / Silent Mode");
            Console.WriteLine("Cách dùng: NKOnePrinterDoctor.exe [options]");
            Console.WriteLine("  --fix-070d                 Khôi phục Local Port & Environments\\Windows x64");
            Console.WriteLine("  --fix-011b                 Đặt RpcAuthnLevelPrivacyEnabled = 0");
            Console.WriteLine("  --fix-0709                 Bật RPC over Named Pipes (Win11 22H2+)");
            Console.WriteLine("  --fix-0bcb                 Tắt chặn Point & Print");
            Console.WriteLine("  --fix-guest                Bật AllowInsecureGuestAuth = 1");
            Console.WriteLine("  --fix-smb-signing          Tắt bắt buộc SMB Signing (Win11 24H2)");
            Console.WriteLine("  --reset-spooler            Dọn sạch hàng đợi spool\\PRINTERS & Restart Spooler");
            Console.WriteLine("  --host-setup               Chạy Host Auto-Setup (0x11b, Firewall, spool NTFS, USB Suspend)");
            Console.WriteLine("  --trace <\\\\Host\\Printer>   Chạy Trace 7 tầng tới máy in share");
            Console.WriteLine("  --install-profile <Tên>    Cài máy in từ printers.json (hoặc 'all')");
            Console.WriteLine("  --profile-file <path>      Đường dẫn file printers.json (mặc định cạnh .exe)");
            Console.WriteLine("  --export <report.md>       Xuất báo cáo chẩn đoán ra file Markdown");
            Console.WriteLine("  --silent / -s              Chạy im lặng, chỉ trả exit code (0=OK, 1=Error)");
        }
    }
}
