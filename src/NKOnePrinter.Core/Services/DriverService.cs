using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    }
}
