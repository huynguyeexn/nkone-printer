using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Services;

namespace NKOnePrinter.App.ViewModels
{
    /// <summary>The list of what a host and a client need before a shared printer works.</summary>
    public partial class MainViewModel
    {
        private ShareConditionService _shareConditions;
        private ShareFixService _shareFixes;

        public ShareRoleViewModel HostRole { get; private set; }
        public ShareRoleViewModel ClientRole { get; private set; }

        private void InitShareConditions(ISymptomProbe lan)
        {
            _shareConditions = new ShareConditionService(new SystemShareProbe(_registryProvider, _registryAudit, _lanSharingService, _printerSharing), lan);
            _shareFixes = new ShareFixService(_registryAudit, _lanSharingService, _spoolerService, _backupService);
            HostRole = new ShareRoleViewModel(true, () => CheckShareAsync(HostRole), () => FixAllShareAsync(HostRole), c => FixShareConditionAsync(HostRole, c));
            ClientRole = new ShareRoleViewModel(false, () => CheckShareAsync(ClientRole), () => FixAllShareAsync(ClientRole), c => FixShareConditionAsync(ClientRole, c));
        }

        private async Task CheckShareAsync(ShareRoleViewModel role)
        {
            if (IsBusy) return;
            IsBusy = true;
            bool asHost = role == HostRole;
            string target = TargetUncPath;
            role.Clear(asHost ? "Đang kiểm tra máy này..." : "Đang kiểm tra máy này và đường tới Host...");
            try
            {
                var found = await Task.Run(() => asHost ? _shareConditions.CheckHost() : _shareConditions.CheckClient(target));
                role.Show(found);
                Log("[ĐIỀU KIỆN SHARE] " + role.Summary);
                foreach (var c in found.Where(c => c.Status == CheckStatus.Error)) Log("[ĐIỀU KIỆN SHARE] " + c.Title + ": " + c.Finding);
            }
            finally { IsBusy = false; }
        }

        private async Task FixAllShareAsync(ShareRoleViewModel role)
        {
            var fixes = role.BulkFixes;
            if (IsBusy || fixes.Count == 0) return;
            if (!Confirm("App sẽ sửa " + fixes.Count + " mục:\n\n" + string.Join("\n", fixes.Select(c => "• " + c.Title + ": " + c.Advice))
                + "\n\nCác mục \"Tùy chọn\" được giữ nguyên. Tiếp tục?")) return;
            var res = await RunExclusiveAsync("Đang sửa các điều kiện chưa đạt...", () => _shareFixes.Apply(fixes));
            if (res != null) await CheckShareAsync(role);
        }

        private async Task FixShareConditionAsync(ShareRoleViewModel role, ShareCondition condition)
        {
            if (await ApplyShareConditionAsync(condition)) await CheckShareAsync(role);
        }

        /// <summary>Repairs one condition, or opens the place to do it. True when it was repaired here and is worth checking again.</summary>
        private async Task<bool> ApplyShareConditionAsync(ShareCondition condition)
        {
            if (IsBusy) return false;
            string target = (TargetUncPath ?? string.Empty).Trim();
            OperationResult res;
            switch (condition.Fix)
            {
                case ShareFix.None:
                    return false;
                case ShareFix.OpenPrinterShares:
                    await RefreshPrinterSharesAsync();
                    Open(HostTab.Printers);
                    return false;
                case ShareFix.OpenPrinterSettings:
                    Process.Start(new ProcessStartInfo("ms-settings:printers") { UseShellExecute = true });
                    return false;
                case ShareFix.OpenHostPage:
                    Open(HostTab.Account);
                    return false;
                case ShareFix.OpenCredentialPage:
                    OpenCredentials(target);
                    return false;
                case ShareFix.FindMovedHost:
                    Open(ClientTab.MovedHost);
                    await CheckMovedHostsAsync();
                    return false;
                case ShareFix.AddPrinter:
                    res = await RunExclusiveAsync("Đang thêm máy in...", () => AddSharedPrinter(target));
                    break;
                case ShareFix.ApplyPreset:
                    if (!ConfirmPreset(condition.Preset)) return false;
                    res = await RunExclusiveAsync("Đang sửa: " + condition.Title + "...", () => _shareFixes.Apply(new[] { condition }));
                    await RefreshRegistryAsync();
                    await RefreshBackupsAsync();
                    break;
                default:
                    if (!Confirm(condition.Title + "\n\n" + condition.Finding + "\n" + condition.Advice + "\n\n\"" + condition.FixText + "\" ngay bây giờ?")) return false;
                    res = await RunExclusiveAsync("Đang sửa: " + condition.Title + "...", () => _shareFixes.Apply(new[] { condition }));
                    if (condition.Fix == ShareFix.RemoveBidiFiles) await RefreshBackupsAsync();
                    break;
            }
            return res != null && res.Success;
        }

        private void OpenCredentials(string printerPath)
        {
            string host, share;
            NetworkTraceService.ParseUncPrinterPath(printerPath, out host, out share);
            CredHost = host;
            Open(ClientTab.Credentials);
        }

        /// <summary>Says what a registry repair changes, and what it costs in security, before it runs.</summary>
        private static bool ConfirmPreset(FixPresetId preset)
        {
            var info = FixPresetCatalog.Get(preset);
            return Confirm(info.Effect
                + (info.WeakensSecurity ? "\n\nKÉM AN TOÀN HƠN: " + info.Risk : string.Empty)
                + "\n\nApp backup Registry trước rồi khởi động lại dịch vụ in."
                + (FixPresetCatalog.IsUndo(preset) ? string.Empty : " Hoàn tác ở \"Nâng cao\", tab \"Registry\".") + " Tiếp tục?", info.WeakensSecurity);
        }

        /// <summary>
        /// When this PC refused to enter a host as Guest, asks to lift what blocks it. Returns true when the login is worth another try.
        /// </summary>
        private async Task<bool> OfferGuestAccessAsync(OperationResult login)
        {
            if (login.Success || login.Win32ErrorCode != ShareConditionService.GuestBlocked) return false;
            var presets = _shareConditions.MissingGuestPresets();
            if (presets.Count == 0) return false;
            string changes = string.Join("\n\n", presets.Select(FixPresetCatalog.Get).Select(i => "- " + i.Effect + " " + i.Risk));
            if (!Confirm("Host nhận tài khoản này như Guest (không mật khẩu), còn Windows trên máy này đang chặn. Cho phép rồi kết nối lại?\n\nKÉM AN TOÀN HƠN:\n" + changes
                + "\n\nApp backup Registry trước. Hoàn tác ở \"Nâng cao\", tab \"Registry\".", true)) return false;

            foreach (var preset in presets)
            {
                var res = await Task.Run(() => _registryAudit.ApplyPreset(preset));
                NotifyResult(res);
                if (!res.Success) return false;
            }
            await RefreshRegistryAsync();
            await RefreshBackupsAsync();
            return true;
        }

        /// <summary>Adds a shared printer for the person at the keyboard, also when the app runs as another administrator.</summary>
        private OperationResult AddSharedPrinter(string target)
        {
            var added = _printerProvision.AddSmbSharePrinter(target);
            if (!added.Success) return added;
            var handOver = _desktopUser.HandOverConnection(target);
            return handOver.Success ? added : handOver;
        }
    }
}
