using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>
    /// Writes a file on the host that describes its shared printers, and connects a client from that file.
    /// The file travels by chat and USB, so everything read from it is treated as untrusted.
    /// </summary>
    public class ConnectionFileService
    {
        public const string Extension = ".nkprinter";
        public const string DriversFolder = "drivers";
        private const int MaxFileBytes = 256 * 1024;
        private const int SmbPort = 445;

        private static readonly Regex HostNamePattern = new Regex(@"^[\p{L}\p{N}_][\p{L}\p{N}_-]{0,62}$");
        private static readonly Regex ShareNamePattern = new Regex(@"^[^\\/:*?""<>|,\p{C}]{1,80}$");
        private static readonly Regex PrinterTextPattern = new Regex(@"^[^\\""<>|,\p{C}]{1,200}$");
        private static readonly Regex UserNamePattern = new Regex(@"^[^""/\\\[\]:;|=,+*?<>@\p{C}]{1,20}$");

        private readonly DriverService _drivers;
        private readonly PrinterProvisionService _provision;
        private readonly CredentialService _credentials;
        private readonly DesktopUserService _desktopUser;
        private readonly HostIdentityService _identity;
        private readonly IHostProbe _probe;

        public ConnectionFileService(DriverService drivers, PrinterProvisionService provision, CredentialService credentials,
            DesktopUserService desktopUser, HostIdentityService identity, IHostProbe probe)
        {
            _drivers = drivers;
            _provision = provision;
            _credentials = credentials;
            _desktopUser = desktopUser;
            _identity = identity;
            _probe = probe;
        }

        #region Host side
        public List<HostConnectionPrinter> ListSharedPrinters()
        {
            int err;
            return WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_LOCAL, null, out err)
                .Where(p => p.IsShared && !string.IsNullOrEmpty(p.ShareName))
                .Select(p => new HostConnectionPrinter { IsSelected = true, DisplayName = p.Name, ShareName = p.ShareName, DriverName = p.DriverName })
                .ToList();
        }

        public static HostConnectionFile Describe(IEnumerable<HostConnectionPrinter> printers, string shareUser)
        {
            var file = new HostConnectionFile
            {
                Format = HostConnectionFile.FormatName,
                Version = HostConnectionFile.CurrentVersion,
                HostName = Environment.MachineName,
                Is64BitOs = Environment.Is64BitOperatingSystem,
                ShareUser = (shareUser ?? string.Empty).Trim(),
                CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                Printers = printers.ToList()
            };
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                var props = nic.GetIPProperties();
                if (props.GatewayAddresses.Count == 0) continue; // Virtual adapters that clients cannot reach.
                var ips = props.UnicastAddresses.Select(a => a.Address.ToString()).Where(IsPrivateIpv4).ToList();
                if (ips.Count == 0) continue;
                file.IpAddresses.AddRange(ips);
                file.MacAddresses.Add(string.Join("-", nic.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2"))));
            }
            return file;
        }

        public OperationResult Export(string path, IEnumerable<HostConnectionPrinter> printers, string shareUser)
        {
            try
            {
                var file = Describe(printers, shareUser);
                string problem = Validate(file, Path.GetDirectoryName(path));
                if (problem != null) return OperationResult.Fail("Chưa xuất được file kết nối: " + problem);
                File.WriteAllText(path, SimpleJson.Serialize(file, true), Encoding.UTF8);
                return OperationResult.Ok("Đã xuất file kết nối: " + path, "File không chứa mật khẩu, nếu tài khoản có mật khẩu thì hãy báo riêng cho người dùng.");
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Không ghi được file kết nối: " + ex.Message);
            }
        }

        /// <summary>Exports a folder with the app itself next to the file, so that a client needs nothing else.</summary>
        public OperationResult ExportFolder(string parentFolder, IEnumerable<HostConnectionPrinter> printers, string shareUser, string exePath, bool includeDrivers)
        {
            try
            {
                string folder = Path.Combine(parentFolder, "KetNoiMayIn_" + Environment.MachineName);
                var res = ExportPackage(folder, printers, shareUser, includeDrivers);
                if (!res.Success) return res;
                File.Copy(exePath, Path.Combine(folder, Path.GetFileName(exePath)), true);
                return OperationResult.Ok("Đã xuất thư mục kết nối: " + folder + ". Chép cả thư mục sang máy trạm rồi mở app trong đó.", res.Details);
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Không xuất được thư mục kết nối: " + ex.Message);
            }
        }

        /// <summary>Writes the connection file, and the drivers when asked, into a folder.</summary>
        public OperationResult ExportPackage(string folder, IEnumerable<HostConnectionPrinter> printers, string shareUser, bool includeDrivers)
        {
            try
            {
                Directory.CreateDirectory(folder);
                var notes = new List<string>();
                var copies = printers.Select(p => new HostConnectionPrinter { DisplayName = p.DisplayName, ShareName = p.ShareName, DriverName = p.DriverName }).ToList();
                if (includeDrivers)
                {
                    foreach (var printer in copies) notes.Add(CopyDriver(printer, folder));
                }
                var res = Export(Path.Combine(folder, Environment.MachineName + Extension), copies, shareUser);
                if (!res.Success) return res;
                notes.Add(res.Details);
                return OperationResult.Ok(res.Message, string.Join(" ", notes));
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Không chuẩn bị được gói kết nối: " + ex.Message);
            }
        }

        private static string CopyDriver(HostConnectionPrinter printer, string folder)
        {
            string inf = null;
            try { inf = FindDriverInf(printer.DriverName); }
            catch (ManagementException) { } // The driver class exists from Windows 8.
            if (inf == null || !File.Exists(inf)) return "Không đóng gói được driver " + printer.DriverName + ".";
            if (Path.GetFileName(inf).StartsWith("ntprint", StringComparison.OrdinalIgnoreCase))
                return "Driver " + printer.DriverName + " có sẵn trong Windows nên không cần đóng gói.";

            // The driver store keeps each package, with its signature, in a folder of its own.
            string source = Path.GetDirectoryName(inf);
            string relative = Path.Combine(DriversFolder, Path.GetFileNameWithoutExtension(inf));
            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(folder, relative, file.Substring(source.Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target, true);
            }
            printer.InfRelativePath = Path.Combine(relative, Path.GetFileName(inf));
            return "Đã đóng gói driver " + printer.DriverName + ".";
        }

        private static string FindDriverInf(string driverName)
        {
            string environment = Environment.Is64BitOperatingSystem ? "Windows x64" : "Windows NT x86";
            using (var searcher = new ManagementObjectSearcher(@"root\StandardCimv2", "SELECT Name, InfPath, PrinterEnvironment FROM MSFT_PrinterDriver"))
            {
                return searcher.Get().Cast<ManagementObject>()
                    .Where(d => driverName.Equals(d["Name"] as string, StringComparison.OrdinalIgnoreCase) && environment.Equals(d["PrinterEnvironment"] as string))
                    .Select(d => d["InfPath"] as string)
                    .FirstOrDefault(p => !string.IsNullOrEmpty(p));
            }
        }
        #endregion

        #region Client side
        /// <summary>Reads a connection file. On failure the result is null and the message says why.</summary>
        public static HostConnectionFile Read(string path, out string problem)
        {
            try
            {
                if (new FileInfo(path).Length > MaxFileBytes)
                {
                    problem = "file quá lớn, không phải file kết nối.";
                    return null;
                }
                var file = SimpleJson.Deserialize<HostConnectionFile>(File.ReadAllText(path, Encoding.UTF8));
                problem = file == null ? "file trống." : Validate(file, Path.GetDirectoryName(Path.GetFullPath(path)));
                return problem == null ? file : null;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            {
                problem = "nội dung không đúng định dạng.";
                return null;
            }
            catch (Exception ex)
            {
                problem = ex.Message;
                return null;
            }
        }

        /// <summary>Returns what is wrong with a file, or null when every value is safe to use.</summary>
        public static string Validate(HostConnectionFile file, string folder)
        {
            if (file.Format != HostConnectionFile.FormatName) return "đây không phải file kết nối của NKOne Printer Doctor.";
            if (file.Version > HostConnectionFile.CurrentVersion) return "file tạo bằng bản app mới hơn, hãy cập nhật app trên máy này.";
            if (!IsValidHostName(file.HostName)) return "tên máy Host không hợp lệ.";
            if (file.IpAddresses == null || file.IpAddresses.Count > 16 || !file.IpAddresses.All(IsPrivateIpv4)) return "địa chỉ IP của Host không thuộc mạng nội bộ.";
            if (file.MacAddresses == null || file.MacAddresses.Count > 16) return "địa chỉ MAC không hợp lệ.";
            if (!string.IsNullOrEmpty(file.ShareUser) && !UserNamePattern.IsMatch(file.ShareUser)) return "tên tài khoản share không hợp lệ.";
            if (file.Printers == null || file.Printers.Count == 0) return "chưa có máy in nào được chọn.";
            if (file.Printers.Count > 50) return "file có quá nhiều máy in.";
            foreach (var p in file.Printers)
            {
                if (p == null || p.ShareName == null || !ShareNamePattern.IsMatch(p.ShareName)) return "tên share có ký tự không dùng được.";
                if (p.DisplayName == null || !PrinterTextPattern.IsMatch(p.DisplayName)) return "tên máy in \"" + p.ShareName + "\" có ký tự không dùng được.";
                if (!string.IsNullOrEmpty(p.DriverName) && !PrinterTextPattern.IsMatch(p.DriverName)) return "tên driver của \"" + p.ShareName + "\" không hợp lệ.";
                if (!string.IsNullOrEmpty(p.InfRelativePath) && ResolveInf(folder, p.InfRelativePath) == null) return "đường dẫn driver của \"" + p.ShareName + "\" nằm ngoài thư mục kết nối.";
            }
            return null;
        }

        /// <summary>Full path of a bundled .inf, or null when it would leave the folder the file came in.</summary>
        public static string ResolveInf(string folder, string relativePath)
        {
            try
            {
                if (string.IsNullOrEmpty(folder) || Path.IsPathRooted(relativePath) || relativePath.IndexOf('"') >= 0) return null;
                string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string full = Path.GetFullPath(Path.Combine(root, relativePath));
                return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && full.EndsWith(".inf", StringComparison.OrdinalIgnoreCase) ? full : null;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return null;
            }
        }

        public static bool IsValidHostName(string name)
        {
            return name != null && HostNamePattern.IsMatch(name);
        }

        public static bool IsPrivateIpv4(string text)
        {
            if (!HostRelocationService.IsIpv4(text)) return false;
            byte[] b = IPAddress.Parse(text).GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
        }

        /// <summary>
        /// Picks the address to use: the name when it leads to a machine on the LAN, otherwise an IP from the file that still
        /// belongs to that host. Returns null when the host cannot be reached.
        /// </summary>
        public static string ChooseAddress(HostConnectionFile file, IHostProbe probe, Action<string> log)
        {
            var resolved = probe.Resolve(file.HostName);
            if (resolved.Count > 0 && resolved.All(IsPrivateIpv4) && probe.IsPortOpen(file.HostName, SmbPort)) return file.HostName;

            log("Không vào được Host bằng tên " + file.HostName + ", thử bằng địa chỉ IP.");
            foreach (string ip in file.IpAddresses)
            {
                if (!probe.IsPortOpen(ip, SmbPort)) continue;
                var known = new KnownHost { HostName = file.HostName, LastIp = ip };
                bool? same = file.MacAddresses.Contains(probe.GetMacAddress(ip)) ? true : HostIdentityService.IsSameMachine(probe, known, ip);
                if (same == false)
                {
                    log("Bỏ qua " + ip + " vì địa chỉ này giờ là của máy khác.");
                    continue;
                }
                return ip;
            }
            return null;
        }

        public async Task<OperationResult> ConnectAsync(HostConnectionFile file, string filePath, string userName, string password, Action<string> log)
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(filePath));
            string problem = Validate(file, folder);
            if (problem != null) return OperationResult.Fail("File kết nối không dùng được: " + problem);

            string address = await Task.Run(() => ChooseAddress(file, _probe, log));
            if (address == null)
                return OperationResult.Fail("Không tìm thấy máy Host " + file.HostName + ". Kiểm tra Host đang bật, cùng mạng, và đã mở firewall cổng 445.");
            log("Kết nối tới Host qua " + address + ".");

            userName = (userName ?? string.Empty).Trim();
            if (userName.Length > 0)
            {
                // Without the host name Windows may try the account of this PC instead.
                string account = userName.IndexOf('\\') >= 0 || userName.IndexOf('@') >= 0 ? userName : file.HostName + "\\" + userName;
                // One attempt only: retries can lock the account on the host.
                var login = await Task.Run(() => _credentials.TestSmbLogin(address, account, password));
                if (!login.Success) return login;
                var saved = _desktopUser.SaveCredential(_credentials, address, account, password);
                if (!saved.Success) return saved;
                log("Đăng nhập được, đã lưu tài khoản " + account + ".");
            }

            int done = 0;
            var failures = new List<string>();
            foreach (var printer in file.Printers.Where(p => p.IsSelected))
            {
                var res = await ConnectPrinterAsync(address, printer, folder, log);
                log(printer.DisplayName + ": " + res.Message);
                if (res.Success) done++;
                else failures.Add(printer.DisplayName + ": " + res.Message);
            }

            string ip = _probe.Resolve(address).FirstOrDefault();
            _identity.Remember(file.HostName, ip, ip == null ? null : _probe.GetMacAddress(ip));

            if (failures.Count > 0) return OperationResult.Fail("Chưa thêm được " + failures.Count + " máy in. " + string.Join(" ", failures));
            return done == 0
                ? OperationResult.Fail("Chưa chọn máy in nào.")
                : OperationResult.Ok("Đã kết nối " + done + " máy in từ Host " + file.HostName + ".", @"\\" + address);
        }

        private async Task<OperationResult> ConnectPrinterAsync(string address, HostConnectionPrinter printer, string folder, Action<string> log)
        {
            string unc = @"\\" + address + @"\" + printer.ShareName;
            bool hasDriver = HasDriver(printer.DriverName);
            string inf = string.IsNullOrEmpty(printer.InfRelativePath) ? null : ResolveInf(folder, printer.InfRelativePath);
            if (!hasDriver && inf != null && File.Exists(inf))
            {
                var driver = await _drivers.InstallDriverFromInfAsync(inf, printer.DriverName, log);
                log(driver.Message);
                hasDriver = driver.Success;
            }

            var smb = await Task.Run(() => _provision.AddSmbSharePrinter(unc));
            if (smb.Success)
            {
                var handOver = await Task.Run(() => _desktopUser.HandOverConnection(unc));
                if (handOver.Success) return CanOpen(unc);
                log(handOver.Message);
            }
            else
            {
                log(smb.Message);
            }

            if (!hasDriver)
                return OperationResult.Fail(smb.Success ? "Không thêm được cho người dùng đang đăng nhập." : smb.Message + " Máy này cũng chưa có driver để thử cách Local Port.", smb.Win32ErrorCode);

            log("Chuyển sang cách Local Port.");
            int listError;
            var existing = WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_LOCAL, null, out listError);
            var sameShare = existing.FirstOrDefault(p => unc.Equals(p.PortName, StringComparison.OrdinalIgnoreCase));
            if (sameShare != null) return CanOpen(sameShare.Name); // The file was used on this PC before.

            // This PC may have a printer of its own with that name, often the same model on USB.
            string name = printer.DisplayName;
            if (existing.Any(p => name.Equals(p.Name, StringComparison.OrdinalIgnoreCase))) name += " (" + address + ")";
            var local = await Task.Run(() => _provision.AddLocalPortSharePrinter(name, unc, printer.DriverName));
            return local.Success ? CanOpen(name) : local;
        }

        private bool HasDriver(string driverName)
        {
            int err;
            return !string.IsNullOrEmpty(driverName) && _drivers.ListInstalledDrivers(out err).Any(d => driverName.Equals(d.Name, StringComparison.OrdinalIgnoreCase));
        }

        private static OperationResult CanOpen(string printerName)
        {
            IntPtr handle;
            if (WinSpoolNative.OpenPrinter(printerName, out handle, IntPtr.Zero))
            {
                WinSpoolNative.ClosePrinter(handle);
                return OperationResult.Ok("đã thêm, sẵn sàng in.");
            }
            int err = Marshal.GetLastWin32Error();
            return OperationResult.Fail("đã thêm nhưng chưa mở được: " + ErrorCodeCatalog.Lookup(err).SummaryVi, err);
        }
        #endregion
    }
}
