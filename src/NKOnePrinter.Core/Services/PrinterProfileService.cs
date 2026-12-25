using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    public class PrinterProfileService
    {
        private readonly DriverService _driverService;
        private readonly PrinterProvisionService _provisionService;

        public PrinterProfileService(DriverService driverService, PrinterProvisionService provisionService)
        {
            _driverService = driverService;
            _provisionService = provisionService;
        }

        public static string DefaultProfilePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "printers.json"); }
        }

        public List<PrinterProfileEntry> LoadProfiles(string path = null)
        {
            string target = string.IsNullOrWhiteSpace(path) ? DefaultProfilePath : path.Trim();
            if (!File.Exists(target))
                return new List<PrinterProfileEntry>();

            string json = File.ReadAllText(target, Encoding.UTF8);
            var list = SimpleJson.Deserialize<List<PrinterProfileEntry>>(json);
            return list ?? new List<PrinterProfileEntry>();
        }

        public void SaveProfiles(string path, List<PrinterProfileEntry> entries)
        {
            string target = string.IsNullOrWhiteSpace(path) ? DefaultProfilePath : path.Trim();
            string dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = SimpleJson.Serialize(entries ?? new List<PrinterProfileEntry>(), true);
            File.WriteAllText(target, json, Encoding.UTF8);
        }

        public bool HasProfiles(string path)
        {
            return File.Exists(string.IsNullOrWhiteSpace(path) ? DefaultProfilePath : path.Trim());
        }

        /// <summary>Writes the sample list. A list that is already there is kept next to it under another name.</summary>
        public OperationResult ReplaceWithSample(string path)
        {
            try
            {
                string target = TargetOf(path);
                string kept = null;
                if (File.Exists(target))
                {
                    kept = Path.Combine(Path.GetDirectoryName(target), Path.GetFileNameWithoutExtension(target) + "_cu_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + Path.GetExtension(target));
                    File.Copy(target, kept);
                }
                CreateSampleProfiles(target);
                return OperationResult.Ok("Đã tạo danh sách mẫu tại " + target + (kept == null ? "." : ". Bản cũ được giữ ở " + kept + "."));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                return OperationResult.Fail("Không tạo được danh sách mẫu: " + ex.Message);
            }
        }

        private static string TargetOf(string path)
        {
            return Path.GetFullPath(string.IsNullOrWhiteSpace(path) ? DefaultProfilePath : path.Trim());
        }

        public List<PrinterProfileEntry> CreateSampleProfiles(string path = null)
        {
            var samples = new List<PrinterProfileEntry>
            {
                new PrinterProfileEntry
                {
                    IsSelected = true,
                    Department = "Văn phòng / Sản xuất",
                    DisplayName = "Canon LBP2900 (Share LocalPort)",
                    ConnectionType = "LocalPort",
                    TargetPath = @"\\YN-SHICB-RUANSX\Canon LBP2900",
                    TcpPort = 0,
                    DriverName = "Canon LBP2900",
                    InfRelativePath = @"drivers\CanonLBP2900\CNAB4STD.INF"
                },
                new PrinterProfileEntry
                {
                    IsSelected = false,
                    Department = "Kế toán",
                    DisplayName = "HP LaserJet Pro (SMB Share)",
                    ConnectionType = "SMB",
                    TargetPath = @"\\PC-KETOAN\HP LaserJet",
                    TcpPort = 0,
                    DriverName = "",
                    InfRelativePath = ""
                },
                new PrinterProfileEntry
                {
                    IsSelected = false,
                    Department = "Hành chính",
                    DisplayName = "Brother HL-L2366DW (IP)",
                    ConnectionType = "TcpIp",
                    TargetPath = "192.168.1.200",
                    TcpPort = 9100,
                    DriverName = "Brother HL-L2360D series",
                    InfRelativePath = ""
                }
            };

            SaveProfiles(path, samples);
            return samples;
        }

        public async Task<OperationResult> InstallProfileEntryAsync(
            PrinterProfileEntry entry,
            string profileFilePath = null,
            Action<string> onLog = null)
        {
            if (entry == null)
                return OperationResult.Fail("Hồ sơ máy in không hợp lệ.");

            string baseDir = !string.IsNullOrWhiteSpace(profileFilePath)
                ? Path.GetDirectoryName(profileFilePath)
                : AppDomain.CurrentDomain.BaseDirectory;

            // Step 1: Auto-install .inf driver if specified and not already installed
            if (!string.IsNullOrWhiteSpace(entry.DriverName) && !string.IsNullOrWhiteSpace(entry.InfRelativePath))
            {
                int err;
                var installed = _driverService.ListInstalledDrivers(out err);
                bool hasDriver = installed.Any(d => d.Name.Equals(entry.DriverName, StringComparison.OrdinalIgnoreCase));

                if (!hasDriver)
                {
                    string infPath = Path.IsPathRooted(entry.InfRelativePath)
                        ? entry.InfRelativePath
                        : Path.Combine(baseDir ?? string.Empty, entry.InfRelativePath);

                    if (File.Exists(infPath))
                    {
                        if (onLog != null) onLog("Tự động cài driver " + entry.DriverName + " từ " + infPath);
                        var drvRes = await _driverService.InstallDriverFromInfAsync(infPath, entry.DriverName, onLog);
                        if (!drvRes.Success)
                        {
                            return OperationResult.Fail("Cài driver tự động thất bại cho " + entry.DisplayName + ": " + drvRes.Message, drvRes.Win32ErrorCode);
                        }
                    }
                    else
                    {
                        if (onLog != null) onLog("[Cảnh báo] Không tìm thấy file .inf: " + infPath + " — thử tiếp tục với driver sẵn có.");
                    }
                }
            }

            // Step 2: Provision printer by ConnectionType
            string connType = (entry.ConnectionType ?? "SMB").Trim();
            if (connType.Equals("LocalPort", StringComparison.OrdinalIgnoreCase))
            {
                return _provisionService.AddLocalPortSharePrinter(entry.DisplayName, entry.TargetPath, entry.DriverName);
            }
            if (connType.Equals("TcpIp", StringComparison.OrdinalIgnoreCase))
            {
                return _provisionService.AddTcpIpPrinter(entry.DisplayName, entry.TargetPath, entry.TcpPort > 0 ? entry.TcpPort : 9100, entry.DriverName);
            }
            return _provisionService.AddSmbSharePrinter(entry.TargetPath);
        }
    }
}
