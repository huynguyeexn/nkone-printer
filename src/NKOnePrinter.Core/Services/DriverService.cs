using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    public class DriverService
    {
        private readonly InfParser _infParser = new InfParser();

        public List<DriverInfoModel> ListInstalledDrivers(out int win32Error)
        {
            var combined = new List<DriverInfoModel>();
            int errX64;
            var x64 = WinSpoolNative.EnumerateDrivers(null, "Windows x64", out errX64);
            combined.AddRange(x64);

            int errX86;
            var x86 = WinSpoolNative.EnumerateDrivers(null, "Windows NT x86", out errX86);
            combined.AddRange(x86);

            win32Error = errX64 != 0 ? errX64 : 0;
            return combined.OrderBy(d => d.Name).ToList();
        }

        public InfParseResult ParseInf(string infPath)
        {
            return _infParser.ParseFile(infPath);
        }

        public List<DriverCatalogEntry> ScanDriverCatalog(string customFolderOrUnc = null)
        {
            var results = new List<DriverCatalogEntry>();
            var roots = new List<string>();

            string localDriversDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "drivers");
            if (Directory.Exists(localDriversDir))
            {
                roots.Add(localDriversDir);
            }

            if (!string.IsNullOrWhiteSpace(customFolderOrUnc) && Directory.Exists(customFolderOrUnc))
            {
                if (!roots.Any(r => r.Equals(customFolderOrUnc, StringComparison.OrdinalIgnoreCase)))
                {
                    roots.Add(customFolderOrUnc);
                }
            }

            foreach (string root in roots)
            {
                try
                {
                    var infFiles = Directory.GetFiles(root, "*.inf", SearchOption.AllDirectories);
                    foreach (string inf in infFiles)
                    {
                        string relative = inf.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                            ? inf.Substring(root.Length).TrimStart('\\', '/')
                            : Path.GetFileName(inf);

                        results.Add(new DriverCatalogEntry
                        {
                            DisplayName = relative,
                            InfPath = inf,
                            SourceRoot = root
                        });
                    }
                }
                catch
                {
                    // Ignore inaccessible subdirectories
                }
            }

            return results.OrderBy(c => c.DisplayName).ToList();
        }

        public async Task<OperationResult> InstallDriverFromInfAsync(
            string infPath,
            string modelName,
            Action<string> onLog = null)
        {
            if (string.IsNullOrWhiteSpace(infPath) || !File.Exists(infPath))
                return OperationResult.Fail("File .inf không tồn tại.");
            if (string.IsNullOrWhiteSpace(modelName))
                return OperationResult.Fail("Vui lòng chọn Model máy in từ file .inf.");

            if (onLog != null) onLog("[1/2] Đang nạp gói driver vào Driver Store bằng pnputil...");
            var pnp = await ProcessRunner.RunAsync("pnputil.exe", string.Format("/add-driver \"{0}\"", infPath), 60000, onLog);
            if (pnp.TimedOut)
            {
                return OperationResult.Fail("pnputil hết thời gian chờ (timeout 60s).");
            }

            if (onLog != null) onLog("[2/2] Đang đăng ký Print Driver qua printui.dll (/ia)...");
            string printUiArgs = string.Format("printui.dll,PrintUIEntry /ia /m \"{0}\" /f \"{1}\" /q", modelName, infPath);
            var ui = await ProcessRunner.RunAsync("rundll32.exe", printUiArgs, 60000, onLog);

            // Verify driver actually appears in EnumPrinterDrivers
            int enumErr;
            var drivers = ListInstalledDrivers(out enumErr);
            if (enumErr != 0)
            {
                var info = ErrorCodeCatalog.Lookup(enumErr);
                return OperationResult.Fail(
                    string.Format("Lỗi môi trường driver ({0}): {1}", info.HexCode, info.SummaryVi),
                    enumErr,
                    info.RootCauseVi);
            }

            bool installed = drivers.Any(d => d.Name.Equals(modelName, StringComparison.OrdinalIgnoreCase));
            if (installed)
            {
                return OperationResult.Ok("Cài đặt thành công driver \"" + modelName + "\"!", pnp.StdOut);
            }

            return OperationResult.Fail(
                string.Format("Không thấy driver \"{0}\" sau khi cài (ExitCode pnputil={1}, printui={2}). Nếu bị lỗi 0x0000070d hãy chạy Fix 0x0000070d trước.",
                    modelName, pnp.ExitCode, ui.ExitCode),
                ui.ExitCode,
                pnp.StdOut + Environment.NewLine + pnp.StdErr);
        }

        /// <summary>
        /// Force-removes a stubborn printer driver ("Driver is in use") by detaching printers using it,
        /// restarting Spooler to release DLL locks, and deleting via Win32 DeletePrinterDriverEx.
        /// </summary>
        public async Task<OperationResult> ForceRemoveDriverAsync(
            string driverName,
            string environment,
            SpoolerService spoolerService,
            Action<string> onLog = null)
        {
            if (string.IsNullOrWhiteSpace(driverName))
                return OperationResult.Fail("Vui lòng chọn Driver cần gỡ.");

            string env = string.IsNullOrWhiteSpace(environment) ? "Windows x64" : environment;

            // Step 1: Detach & delete any local printers currently bound to this driver
            int pErr;
            var printers = WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_LOCAL, null, out pErr);
            var bound = printers.Where(p => driverName.Equals(p.DriverName, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var p in bound)
            {
                if (onLog != null) onLog("Đang gỡ máy in đang gắn với driver này: " + p.Name);
                var defaults = new WinSpoolNative.PRINTER_DEFAULTS { DesiredAccess = WinSpoolNative.PRINTER_ACCESS_ADMINISTER };
                IntPtr hPrinter;
                if (WinSpoolNative.OpenPrinter(p.Name, out hPrinter, ref defaults))
                {
                    try { WinSpoolNative.DeletePrinter(hPrinter); }
                    finally { WinSpoolNative.ClosePrinter(hPrinter); }
                }
            }

            // Step 2: Restart Spooler to release file locks on driver DLLs
            if (spoolerService != null)
            {
                if (onLog != null) onLog("Khởi động lại Print Spooler để giải phóng khóa DLL...");
                await Task.Run(() => spoolerService.RestartSpooler());
            }

            // Step 3: Delete driver via Win32 DeletePrinterDriverEx
            if (onLog != null) onLog(string.Format("Đang xóa driver \"{0}\" ({1})...", driverName, env));
            bool deleted = WinSpoolNative.DeletePrinterDriverEx(null, env, driverName, WinSpoolNative.DPD_DELETE_UNUSED_FILES, 0);
            if (!deleted)
            {
                int err = Marshal.GetLastWin32Error();
                if (onLog != null) onLog("DeletePrinterDriverEx trả mã " + err + ", thử fallback qua printui.dll /dd...");
                await ProcessRunner.RunAsync("rundll32.exe",
                    string.Format("printui.dll,PrintUIEntry /dd /m \"{0}\" /q", driverName), 30000, onLog);
            }

            // Verify removal
            int checkErr;
            var remaining = ListInstalledDrivers(out checkErr);
            bool stillExists = remaining.Any(d =>
                d.Name.Equals(driverName, StringComparison.OrdinalIgnoreCase) &&
                d.Environment.Equals(env, StringComparison.OrdinalIgnoreCase));

            if (!stillExists)
            {
                return OperationResult.Ok(string.Format("Đã gỡ triệt để driver \"{0}\" ({1}) thành công!", driverName, env));
            }

            return OperationResult.Fail(
                string.Format("Driver \"{0}\" vẫn còn trong hệ thống (có tiến trình khác đang giữ file DLL). Hãy khởi động lại Windows rồi gỡ lại.", driverName));
        }
    }
}
