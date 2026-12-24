using System;
using System.Collections.Generic;
using System.Linq;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Applies the repairs that <see cref="ShareConditionService"/> suggests.</summary>
    public class ShareFixService
    {
        private readonly RegistryAuditService _audit;
        private readonly LanSharingService _lanSharing;
        private readonly SpoolerService _spooler;
        private readonly RegistryBackupService _backups;

        public ShareFixService(RegistryAuditService audit, LanSharingService lanSharing, SpoolerService spooler, RegistryBackupService backups)
        {
            _audit = audit;
            _lanSharing = lanSharing;
            _spooler = spooler;
            _backups = backups;
        }

        public OperationResult Apply(IEnumerable<ShareCondition> conditions)
        {
            var done = new List<string>();
            var failed = new List<string>();
            var fixes = conditions.ToList();
            // Two conditions can share one repair, such as both firewall rows.
            foreach (var group in fixes.GroupBy(c => new { c.Fix, c.Preset }).OrderBy(g => g.Key.Fix))
            {
                var res = ApplyOne(group.Key.Fix, group.Key.Preset);
                (res.Success ? done : failed).Add(res.Message);
            }
            if (fixes.Any(c => c.Fix == ShareFix.ApplyPreset || c.Fix == ShareFix.RemoveBidiFiles))
            {
                var restart = _spooler.RestartSpooler(); // The Spooler reads these values only when it starts.
                if (!restart.Success) failed.Add(restart.Message);
            }
            return failed.Count == 0
                ? OperationResult.Ok(string.Join(" ", done))
                : OperationResult.Fail(string.Join(" ", failed), 0, string.Join(" ", done));
        }

        private OperationResult ApplyOne(ShareFix fix, FixPresetId preset)
        {
            switch (fix)
            {
                case ShareFix.StartSpooler: return ServiceControlHelper.EnableAndStart("Spooler");
                case ShareFix.StartServer: return ServiceControlHelper.EnableAndStart("LanmanServer");
                case ShareFix.StartWorkstation: return ServiceControlHelper.EnableAndStart("LanmanWorkstation");
                case ShareFix.SetNetworkPrivate: return NetworkCategoryService.SetPrivate();
                case ShareFix.EnableDiscovery: return _lanSharing.FixWorkgroupVisibility();
                case ShareFix.OpenFirewall: return OpenFirewall();
                case ShareFix.DisableUsbSuspend: return HostSetupService.DisableUsbSelectiveSuspend();
                case ShareFix.RepairSpoolFolder: return SpoolFolderService.Repair();
                case ShareFix.RemoveBidiFiles: return PrinterBidiService.RemoveFromSharedPrinters(_backups);
                case ShareFix.ApplyPreset: return _audit.ApplyPreset(preset);
                case ShareFix.DisableSleep:
                    var run = ProcessRunner.RunSync("powercfg.exe", "/change standby-timeout-ac 0", 10000);
                    return run.ExitCode == 0
                        ? OperationResult.Ok("Đã đặt máy không tự ngủ khi cắm điện.")
                        : OperationResult.Fail("Không tắt được chế độ tự ngủ: " + run.StdErr, run.ExitCode);
                default: throw new ArgumentOutOfRangeException(nameof(fix), fix, null);
            }
        }

        public static OperationResult OpenFirewall()
        {
            try
            {
                AppLogBus.Emit("FIREWALL", "Bật nhóm rule File and Printer Sharing cho mạng Private và Domain");
                return FirewallService.EnableGroup(FirewallService.FileAndPrinterSharingGroup) > 0
                    ? OperationResult.Ok("Đã mở Firewall cho File and Printer Sharing trên mạng Private và Domain.")
                    : OperationResult.Fail("Không tìm thấy nhóm rule File and Printer Sharing trong Windows Firewall.");
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Không mở được Firewall: " + ex.Message);
            }
        }
    }
}
