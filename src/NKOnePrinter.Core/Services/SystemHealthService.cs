using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.ServiceProcess;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    public class SystemHealthService
    {
        private static readonly string[] CoreServices =
        {
            "Spooler",
            "RpcSs",
            "LanmanWorkstation",
            "LanmanServer",
            "FDResPub",
            "stisvc"
        };

        public SystemHealthReport InspectSystemHealth()
        {
            var report = new SystemHealthReport();
            string sys32 = Environment.GetFolderPath(Environment.SpecialFolder.System);

            report.LocalSplExists = File.Exists(Path.Combine(sys32, "localspl.dll"));
            report.WinPrintExists = File.Exists(Path.Combine(sys32, @"spool\prtprocs\x64\winprint.dll")) ||
                                    File.Exists(Path.Combine(sys32, @"spool\prtprocs\w32x86\winprint.dll"));

            foreach (string svcName in CoreServices)
            {
                var item = new ServiceStatusModel { ServiceName = svcName };
                try
                {
                    using (var sc = new ServiceController(svcName))
                    {
                        item.DisplayName = sc.DisplayName;
                        item.Status = sc.Status.ToString();
                        item.StartType = sc.StartType.ToString();
                        item.Health = sc.Status == ServiceControllerStatus.Running
                            ? CheckStatus.Ok
                            : (svcName == "FDResPub" || svcName == "stisvc" ? CheckStatus.Warning : CheckStatus.Error);
                    }
                }
                catch (Exception ex)
                {
                    item.DisplayName = svcName;
                    item.Status = "Không tìm thấy (" + ex.Message + ")";
                    item.Health = CheckStatus.Warning;
                }
                report.Services.Add(item);
            }

            // Check Firewall rules via netsh (locale-independent port check)
            var fw445 = ProcessRunner.RunSync("netsh.exe", "advfirewall firewall show rule name=all dir=in", 10000);
            string fwOut = fw445.StdOut ?? string.Empty;
            report.FirewallSmb445Open = fwOut.IndexOf("445", StringComparison.OrdinalIgnoreCase) >= 0;
            report.FirewallRpc135Open = fwOut.IndexOf("135", StringComparison.OrdinalIgnoreCase) >= 0;

            report.PrintEvents = ReadPrintServiceEvents(40);
            return report;
        }

        public List<EventLogEntryModel> ReadPrintServiceEvents(int maxEvents = 40)
        {
            var list = new List<EventLogEntryModel>();
            try
            {
                var query = new EventLogQuery("Microsoft-Windows-PrintService/Operational", PathType.LogName)
                {
                    ReverseDirection = true
                };

                using (var reader = new EventLogReader(query))
                {
                    EventRecord record;
                    while ((record = reader.ReadEvent()) != null && list.Count < maxEvents)
                    {
                        using (record)
                        {
                            string msg = string.Empty;
                            try { msg = record.FormatDescription() ?? string.Empty; } catch { }
                            list.Add(new EventLogEntryModel
                            {
                                TimeCreated = record.TimeCreated ?? DateTime.MinValue,
                                EventId = record.Id,
                                Level = record.LevelDisplayName ?? (record.Level.HasValue ? record.Level.Value.ToString() : "Info"),
                                Message = msg
                            });
                        }
                    }
                }
            }
            catch
            {
                // Operational log may be disabled by default on some Windows machines
            }
            return list;
        }

        /// <summary>Re-enables Windows Image Acquisition, which scanners and multifunction printers need for scanning.</summary>
        public OperationResult FixScanService()
        {
            var res = ServiceControlHelper.EnableAndStart("stisvc");
            return res.Success
                ? OperationResult.Ok("Đã bật dịch vụ Scan (WIA). Lưu ý: share máy in qua Windows chỉ share phần in, máy trạm muốn scan cần driver scan của hãng.", res.Message)
                : OperationResult.Fail("Không bật được dịch vụ Scan (WIA).", res.Win32ErrorCode, res.Message);
        }

        public Task<ProcessOutput> RunSfcScanNowAsync(Action<string> onOutputLine)
        {
            return ProcessRunner.RunAsync("sfc.exe", "/scannow", 600000, onOutputLine);
        }
    }
}
