using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using Microsoft.Win32;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>
    /// SMB printer connections and saved passwords belong to one Windows user. When a standard user elevates the app with
    /// an admin's account, this service puts them in the profile of the person at the keyboard instead of the admin's.
    /// </summary>
    public class DesktopUserService
    {
        private readonly int? _testPid;
        private readonly string _testUser;

        public DesktopUserService()
        {
        }

        /// <summary>Lets a check use any process and account in place of Explorer and the signed-in user.</summary>
        public DesktopUserService(int desktopPid, string desktopUser)
        {
            _testPid = desktopPid;
            _testUser = desktopUser;
        }

        /// <summary>DOMAIN\user at the keyboard when it is not the account the app runs as, otherwise null.</summary>
        public string OtherUserName
        {
            get
            {
                try
                {
                    string user = _testUser ?? DesktopUserNative.GetSessionUser(Process.GetCurrentProcess().SessionId);
                    if (user == null) return null;
                    using (var self = WindowsIdentity.GetCurrent())
                    {
                        return SidOf(user).Equals(self.User) ? null : user;
                    }
                }
                catch
                {
                    return null;
                }
            }
        }

        public OperationResult SaveCredential(CredentialService credentials, string host, string userName, string password)
        {
            string other = OtherUserName;
            if (other == null) return credentials.SaveCredential(host, userName, password);
            try
            {
                // Impersonation keeps the password off any command line.
                using (var user = DesktopUserNative.GetProcessIdentity(DesktopPid()))
                using (user.Impersonate())
                {
                    return credentials.SaveCredential(host, userName, password);
                }
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Không lưu được mật khẩu cho người dùng " + other + ": " + ex.Message);
            }
        }

        /// <summary>Printers that the person at the keyboard connected to, as \\host\share. Empty when the app runs as that person.</summary>
        public List<string> ListOtherUserConnections()
        {
            string other = OtherUserName;
            return other == null ? new List<string>() : ReadConnections(SidOf(other).Value);
        }

        /// <summary>
        /// Repeats a connection made by the admin account for the person at the keyboard. The admin account goes first because
        /// only an administrator may install the driver.
        /// </summary>
        public OperationResult HandOverConnection(string uncPath)
        {
            string other = OtherUserName;
            if (other == null) return OperationResult.Ok(string.Empty);

            AppLogBus.Emit("PRINTER", "Thêm " + uncPath + " cho người dùng " + other);
            var res = RunPrintUi("/in /q /n \"" + uncPath + "\"", other);
            if (!res.Success) return res;
            if (!ReadConnections(SidOf(other).Value).Contains(uncPath, StringComparer.OrdinalIgnoreCase))
                return OperationResult.Fail("Windows không thêm được máy in cho người dùng " + other + ".", 0, res.Details);

            WinSpoolNative.DeletePrinterConnection(uncPath);
            return OperationResult.Ok("Đã thêm máy in cho người dùng " + other + ".");
        }

        public OperationResult RemoveConnection(string uncPath)
        {
            string other = OtherUserName;
            if (other != null) return RunPrintUi("/dn /q /n \"" + uncPath + "\"", other);
            return WinSpoolNative.DeletePrinterConnection(uncPath)
                ? OperationResult.Ok("Đã xóa kết nối cũ " + uncPath + ".")
                : OperationResult.Fail("Không xóa được kết nối cũ " + uncPath + ".", System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        }

        /// <summary>Default printer of the person at the keyboard, or null when there is none.</summary>
        public string GetDefaultPrinter()
        {
            if (OtherUserName == null) return WinSpoolNative.GetDefaultPrinterName();
            using (var key = OpenUserPrintSettings(false))
            {
                // Written as "name,winspool,port".
                string device = key == null ? null : key.GetValue("Device") as string;
                return string.IsNullOrEmpty(device) ? null : device.Split(',')[0];
            }
        }

        /// <summary>Sets the default printer, and stops Windows from replacing it with the last one used.</summary>
        public OperationResult SetDefaultPrinter(string printerName)
        {
            using (var key = OpenUserPrintSettings(true))
            {
                if (key != null) key.SetValue("LegacyDefaultPrinterMode", 1, RegistryValueKind.DWord);
            }
            string other = OtherUserName;
            if (other != null) RunPrintUi("/y /q /n \"" + printerName + "\"", other);
            else WinSpoolNative.SetDefaultPrinter(printerName);
            return printerName.Equals(GetDefaultPrinter(), StringComparison.OrdinalIgnoreCase)
                ? OperationResult.Ok("\"" + printerName + "\" đã là máy in mặc định, Windows sẽ không tự đổi nữa.")
                : OperationResult.Fail("Windows không đổi được máy in mặc định.");
        }

        private RegistryKey OpenUserPrintSettings(bool writable)
        {
            const string path = @"Software\Microsoft\Windows NT\CurrentVersion\Windows";
            string other = OtherUserName;
            return other == null ? Registry.CurrentUser.OpenSubKey(path, writable) : Registry.Users.OpenSubKey(SidOf(other).Value + @"\" + path, writable);
        }

        /// <summary>Reads Windows' own notation for a connection: \\host\share is the registry key ",,host,share".</summary>
        public static string ParseConnectionKey(string keyName)
        {
            string[] parts = (keyName ?? string.Empty).Split(new[] { ',' }, 4);
            return parts.Length == 4 && parts[0].Length == 0 && parts[1].Length == 0 ? @"\\" + parts[2] + @"\" + parts[3] : null;
        }

        private OperationResult RunPrintUi(string arguments, string user)
        {
            try
            {
                string rundll = Path.Combine(Environment.SystemDirectory, "rundll32.exe");
                int? exit = DesktopUserNative.RunAs(DesktopPid(), rundll, "printui.dll,PrintUIEntry " + arguments, 60000);
                return exit == null
                    ? OperationResult.Fail("Windows không trả lời khi đổi máy in của người dùng " + user + ".")
                    : OperationResult.Ok(string.Empty, "printui 0x" + exit.Value.ToString("X"));
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Không đổi được máy in của người dùng " + user + ": " + ex.Message);
            }
        }

        private static List<string> ReadConnections(string sid)
        {
            using (var key = Registry.Users.OpenSubKey(sid + @"\Printers\Connections"))
            {
                return key == null ? new List<string>() : key.GetSubKeyNames().Select(ParseConnectionKey).Where(p => p != null).ToList();
            }
        }

        private static SecurityIdentifier SidOf(string user)
        {
            return (SecurityIdentifier)new NTAccount(user).Translate(typeof(SecurityIdentifier));
        }

        private int DesktopPid()
        {
            if (_testPid != null) return _testPid.Value;
            int session = Process.GetCurrentProcess().SessionId;
            var shell = Process.GetProcessesByName("explorer").FirstOrDefault(p => p.SessionId == session);
            if (shell == null) throw new InvalidOperationException("không tìm thấy màn hình làm việc của người dùng");
            return shell.Id;
        }
    }
}
