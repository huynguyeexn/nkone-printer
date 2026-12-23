using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Shortcuts to the built-in Windows tools that IT support opens most often.</summary>
    public class WindowsToolsService
    {
        private static readonly WindowsToolItem[] AllTools =
        {
            new WindowsToolItem("Máy in", "control.exe", "printers", "control.exe",
                "Mở Devices and Printers để xem, xóa máy in hoặc đặt máy in mặc định."),
            new WindowsToolItem("Print Management", "mmc.exe", "printmanagement.msc", "printmanagement.msc",
                "Mở Print Management: quản lý tập trung máy in, driver, cổng và hàng đợi. Windows Home thường không có công cụ này."),
            new WindowsToolItem("User & Group", "mmc.exe", "lusrmgr.msc", "lusrmgr.msc",
                "Mở Local Users and Groups để đổi mật khẩu, khóa hoặc xóa tài khoản share. Không có trên Windows Home.", true),
            new WindowsToolItem("Tài khoản", "netplwiz.exe", "", "netplwiz.exe",
                "Mở User Accounts (netplwiz) để xem tài khoản Windows. Dùng được trên cả Windows Home."),
            new WindowsToolItem("Credential Manager", "control.exe", "/name Microsoft.CredentialManager", "control.exe",
                "Mở Credential Manager của Windows để xem mật khẩu đã lưu khi vào máy chủ share."),
            new WindowsToolItem("Sharing Center", "control.exe", "/name Microsoft.NetworkAndSharingCenter", "control.exe",
                "Mở Network and Sharing Center để xem loại mạng, card mạng và cài đặt chia sẻ nâng cao."),
            new WindowsToolItem("Tên máy / Workgroup", "control.exe", "sysdm.cpl,,1", "sysdm.cpl",
                "Mở System Properties, thẻ Computer Name, để đổi tên máy hoặc Workgroup."),
            new WindowsToolItem("Services", "mmc.exe", "services.msc", "services.msc",
                "Mở danh sách dịch vụ Windows (Print Spooler, Server, Function Discovery...)."),
            new WindowsToolItem("Phiên bản Windows", "winver.exe", "", "winver.exe",
                "Xem phiên bản và số build Windows (winver), ví dụ 24H2 build 26100.")
        };

        public List<WindowsToolItem> ListAvailableTools()
        {
            string sys32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
            return Filter(name => File.Exists(Path.Combine(sys32, name)), IsHomeEdition());
        }

        public static List<WindowsToolItem> Filter(Func<string, bool> fileExists, bool isHomeEdition)
        {
            return AllTools.Where(t => fileExists(t.RequiredFile) && !(isHomeEdition && t.UnavailableOnHome)).ToList();
        }

        public OperationResult Open(WindowsToolItem tool)
        {
            if (tool == null) return OperationResult.Fail("Chưa chọn công cụ Windows.");
            try
            {
                AppLogBus.Emit("OPEN", (tool.FileName + " " + tool.Arguments).Trim());
                using (Process.Start(new ProcessStartInfo(tool.FileName, tool.Arguments) { UseShellExecute = true }))
                {
                }
                return OperationResult.Ok("Đã mở " + tool.Name + ".");
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Không mở được " + tool.Name + ": " + ex.Message);
            }
        }

        // Home editions ship lusrmgr.msc but the snap-in refuses to run; their EditionID starts with "Core".
        private static bool IsHomeEdition()
        {
            using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", false))
            {
                string edition = key == null ? null : key.GetValue("EditionID") as string;
                return edition != null && (edition.StartsWith("Core", StringComparison.OrdinalIgnoreCase) ||
                                           edition.StartsWith("Home", StringComparison.OrdinalIgnoreCase));
            }
        }
    }
}
