using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    public class HostSetupService
    {
        private readonly RegistryAuditService _registryAudit;
        private readonly SpoolerService _spoolerService;

        public HostSetupService(RegistryAuditService registryAudit, SpoolerService spoolerService)
        {
            _registryAudit = registryAudit;
            _spoolerService = spoolerService;
        }

        public OperationResult DisableUsbSelectiveSuspend()
        {
            // GUIDs: USB settings subgroup = 2a737441-1930-4402-8d77-b2bebba308a3
            // USB selective suspend setting = 48e6b7a6-50f5-4782-a5d4-53bb8f07e226
            const string usbSubgroup = "2a737441-1930-4402-8d77-b2bebba308a3";
            const string usbSuspendSetting = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226";

            var ac = ProcessRunner.RunSync("powercfg.exe", string.Format("/setacvalueindex SCHEME_CURRENT {0} {1} 0", usbSubgroup, usbSuspendSetting), 10000);
            var dc = ProcessRunner.RunSync("powercfg.exe", string.Format("/setdcvalueindex SCHEME_CURRENT {0} {1} 0", usbSubgroup, usbSuspendSetting), 10000);
            var apply = ProcessRunner.RunSync("powercfg.exe", "/setactive SCHEME_CURRENT", 10000);

            if (ac.ExitCode == 0 && apply.ExitCode == 0)
            {
                return OperationResult.Ok("Đã tắt USB Selective Suspend (AC & DC) trên máy chủ Share — ngăn máy in USB bị sleep/mất kết nối.");
            }

            return OperationResult.Fail("Không thể tắt USB Selective Suspend: " + ac.StdErr + " " + dc.StdErr);
        }

        public async Task<OperationResult> RunHostAutoSetupAsync(Action<string> onLog = null)
        {
            var sb = new StringBuilder();

            // 1. Fix 0x0000011b on Host (with automatic registry backup)
            if (onLog != null) onLog("[1/5] Đặt RpcAuthnLevelPrivacyEnabled = 0 (Fix 0x0000011b) kèm Backup Registry...");
            var rpcRes = _registryAudit.ApplyPreset(FixPresetId.Fix0x0000011b, createBackup: true);
            sb.AppendLine("- RPC 0x0000011b: " + rpcRes.Message);

            // 2. Enable File and Printer Sharing Firewall Rules (SMB 445 & RPC 135)
            if (onLog != null) onLog("[2/5] Mở Windows Firewall cho SMB (445) & RPC (135)...");
            await ProcessRunner.RunAsync("netsh.exe", "advfirewall firewall add rule name=\"NKOne_Allow_SMB_445\" dir=in action=allow protocol=TCP localport=445", 10000);
            await ProcessRunner.RunAsync("netsh.exe", "advfirewall firewall add rule name=\"NKOne_Allow_RPC_135\" dir=in action=allow protocol=TCP localport=135", 10000);
            sb.AppendLine("- Firewall 445 & 135: Đã thêm rule cho phép kết nối LAN.");
            // Windows 11 22H2 and later also reach the Spooler on dynamic RPC ports, which only this group covers.
            var sharing = await Task.Run(() => ShareFixService.OpenFirewall());
            sb.AppendLine("- File and Printer Sharing: " + sharing.Message);

            // 3. Repair NTFS Permissions on C:\Windows\System32\spool\PRINTERS
            if (onLog != null) onLog("[3/5] Kiểm tra & sửa quyền NTFS thư mục spool\\PRINTERS...");
            string printersDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"spool\PRINTERS");
            if (Directory.Exists(printersDir))
            {
                await ProcessRunner.RunAsync("icacls.exe", string.Format("\"{0}\" /grant *S-1-5-18:(OI)(CI)F /grant *S-1-5-32-544:(OI)(CI)F /grant *S-1-1-0:(OI)(CI)M /Q", printersDir), 15000);
                sb.AppendLine("- Quyền spool\\PRINTERS: Đã cấp quyền chuẩn (SYSTEM/Administrators/Everyone).");
            }

            // 4. Disable USB Selective Suspend
            if (onLog != null) onLog("[4/5] Tắt USB Selective Suspend để máy in USB không bị ngủ...");
            var usbRes = DisableUsbSelectiveSuspend();
            sb.AppendLine("- USB Selective Suspend: " + usbRes.Message);

            // 5. Restart Print Spooler
            if (onLog != null) onLog("[5/5] Khởi động lại dịch vụ Print Spooler...");
            var spoolRes = await Task.Run(() => _spoolerService.RestartSpooler());
            sb.AppendLine("- Spooler: " + spoolRes.Message);

            return OperationResult.Ok("Hoàn tất Host Auto-Setup Wizard! Máy chủ đã sẵn sàng share máy in trong mạng LAN.", sb.ToString());
        }
    }
}
