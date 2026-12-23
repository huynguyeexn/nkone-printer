using System;
using System.Diagnostics;
using System.Linq;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    public class CaptSpecialtyService
    {
        private static readonly string[] CaptProcessNames =
        {
            "CAP2SWK",
            "CAP3SWK",
            "CNAB4RPK",
            "CNAB4MON",
            "CNAB4SWK",
            "RPCSS"
        };

        public CaptDiagnosticResult InspectCaptEnvironment()
        {
            var res = new CaptDiagnosticResult();

            int err;
            var printers = WinSpoolNative.EnumeratePrinters(
                WinSpoolNative.PRINTER_ENUM_LOCAL | WinSpoolNative.PRINTER_ENUM_CONNECTIONS,
                null, out err);

            foreach (var p in printers)
            {
                if ((p.Name != null && (p.Name.IndexOf("LBP2900", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                        p.Name.IndexOf("LBP3300", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                        p.Name.IndexOf("LBP3000", StringComparison.OrdinalIgnoreCase) >= 0)) ||
                    (p.DriverName != null && p.DriverName.IndexOf("CAPT", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    res.IsCaptDetected = true;
                    res.InstalledCaptPrinters.Add(string.Format("{0} (Port: {1}, Driver: {2}, Processor: {3})",
                        p.Name, p.PortName, p.DriverName, p.PrintProcessor));
                }
            }

            foreach (string procName in CaptProcessNames.Where(n => n != "RPCSS"))
            {
                var procs = Process.GetProcessesByName(procName);
                foreach (var p in procs)
                {
                    res.IsCaptDetected = true;
                    res.RunningCaptProcesses.Add(string.Format("{0}.exe (PID {1})", p.ProcessName, p.Id));
                }
            }

            if (res.IsCaptDetected)
            {
                res.Warnings.Add("Canon LBP2900/3300 dùng driver CAPT đặc thù (không phải PCL/PS chuẩn), rất nhạy cảm với lỗi môi trường Windows x64 (0x0000070d) và hay treo popup 'Please wait a moment' khi job Size = 0.");
                res.Advice = "Khuyến nghị: 1) Đảm bảo nhánh Registry Environments\\Windows x64 & Local Port đầy đủ; 2) Nếu Point & Print lỗi, hãy cài driver CAPT bản x64 thủ công (.inf) rồi thêm máy in qua Local Port \\\\Host\\Canon LBP2900.";
            }
            else
            {
                res.Advice = "Không phát hiện máy in hoặc tiến trình Canon CAPT trên máy này.";
            }

            return res;
        }

        public OperationResult RestartCaptStatusMonitorProcesses()
        {
            int killed = 0;
            foreach (string procName in new[] { "CAP2SWK", "CAP3SWK", "CNAB4RPK", "CNAB4MON", "CNAB4SWK" })
            {
                foreach (var proc in Process.GetProcessesByName(procName))
                {
                    try { proc.Kill(); killed++; } catch { }
                }
            }

            return OperationResult.Ok(string.Format(
                "Đã khởi tạo lại trạng thái Canon CAPT (dừng {0} tiến trình Status Monitor đang treo). Hãy khởi động lại Spooler và in thử.",
                killed));
        }
    }
}
