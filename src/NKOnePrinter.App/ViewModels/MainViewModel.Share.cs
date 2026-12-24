using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using NKOnePrinter.App.Infrastructure;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Services;

namespace NKOnePrinter.App.ViewModels
{
    /// <summary>The list of what a host and a client need before a shared printer works.</summary>
    public partial class MainViewModel
    {
        private const int HostPage = 6;

        private ShareConditionService _shareConditions;
        private ShareFixService _shareFixes;
        private bool _checkedAsHost = true;

        public ObservableCollection<ShareCondition> ShareConditions { get; private set; }

        private ShareCondition _selectedShareCondition;
        public ShareCondition SelectedShareCondition
        {
            get { return _selectedShareCondition; }
            set { _selectedShareCondition = value; OnPropertyChanged(); OnPropertyChanged("ShareFixText"); OnPropertyChanged("CanFixShare"); }
        }

        private string _shareSummary;
        public string ShareSummary { get { return _shareSummary; } set { _shareSummary = value; OnPropertyChanged(); } }

        public bool CanFixShare { get { return SelectedShareCondition != null && SelectedShareCondition.Fix != ShareFix.None; } }
        public bool CanFixAllShare { get { return ShareConditions.Any(c => c.CanFixInBulk); } }

        public string ShareFixText
        {
            get
            {
                switch (SelectedShareCondition == null ? ShareFix.None : SelectedShareCondition.Fix)
                {
                    case ShareFix.StartSpooler:
                    case ShareFix.StartServer:
                    case ShareFix.StartWorkstation: return "Bật dịch vụ";
                    case ShareFix.SetNetworkPrivate: return "Đổi sang Private";
                    case ShareFix.OpenFirewall: return "Mở Firewall";
                    case ShareFix.EnableDiscovery: return "Bật tìm máy";
                    case ShareFix.DisableSleep: return "Tắt tự ngủ";
                    case ShareFix.ApplyPreset: return "Đổi cài đặt này";
                    case ShareFix.OpenPrinters: return "Mở danh sách máy in";
                    case ShareFix.OpenPrinterSettings: return "Mở Settings";
                    case ShareFix.OpenHostPage: return "Mở mục 3";
                    case ShareFix.OpenCredentialPage: return "Nhập tài khoản";
                    case ShareFix.FindMovedHost: return "Tìm lại Host";
                    case ShareFix.AddPrinter: return "Thêm máy in";
                    default: return "Sửa mục này";
                }
            }
        }

        public ICommand CheckShareHostCommand { get; private set; }
        public ICommand CheckShareClientCommand { get; private set; }
        public ICommand FixShareConditionCommand { get; private set; }
        public ICommand FixAllShareCommand { get; private set; }

        private void InitShareConditions(ISymptomProbe lan)
        {
            _shareConditions = new ShareConditionService(new SystemShareProbe(_registryProvider, _registryAudit, _lanSharingService), lan);
            _shareFixes = new ShareFixService(_registryAudit, _lanSharingService, _spoolerService);
            ShareConditions = new ObservableCollection<ShareCondition>();
            ShareSummary = "Chọn vai trò của máy này để kiểm tra.";
            CheckShareHostCommand = new RelayCommand(async () => await CheckShareAsync(true));
            CheckShareClientCommand = new RelayCommand(async () => await CheckShareAsync(false));
            FixShareConditionCommand = new RelayCommand(async () => await FixShareConditionAsync());
            FixAllShareCommand = new RelayCommand(async () => await FixAllShareAsync());
        }

        private async Task CheckShareAsync(bool asHost)
        {
            if (IsBusy) return;
            IsBusy = true;
            _checkedAsHost = asHost;
            string target = TargetUncPath;
            ShareConditions.Clear();
            OnPropertyChanged("CanFixAllShare");
            ShareSummary = asHost ? "Đang kiểm tra máy này với vai trò Host..." : "Đang kiểm tra máy này và đường tới Host...";
            try
            {
                var found = await Task.Run(() => asHost ? _shareConditions.CheckHost() : _shareConditions.CheckClient(target));
                // What needs work goes first, in the order that the checks ran.
                foreach (var condition in found.OrderBy(c => c.Status == CheckStatus.Error ? 0 : c.Status == CheckStatus.Warning ? 1 : 2)) ShareConditions.Add(condition);
                SelectedShareCondition = ShareConditions.FirstOrDefault();
                ShareSummary = ShareConditionService.Summarize(found, asHost);
                Log("[ĐIỀU KIỆN SHARE] " + ShareSummary);
                foreach (var c in found.Where(c => c.Status == CheckStatus.Error)) Log("[ĐIỀU KIỆN SHARE] " + c.Title + ": " + c.Finding);
            }
            finally
            {
                IsBusy = false;
                OnPropertyChanged("CanFixAllShare");
            }
        }

        private async Task FixAllShareAsync()
        {
            var fixes = ShareConditions.Where(c => c.CanFixInBulk).ToList();
            if (IsBusy || fixes.Count == 0) return;
            if (!Confirm("App sẽ sửa " + fixes.Count + " mục:\n\n" + string.Join("\n", fixes.Select(c => "• " + c.Title + ": " + c.Advice))
                + "\n\nCác mục \"Tùy trường hợp\" được giữ nguyên. Tiếp tục?")) return;
            var res = await RunExclusiveAsync("Đang sửa các điều kiện chưa đạt...", () => _shareFixes.Apply(fixes));
            if (res != null) await CheckShareAsync(_checkedAsHost);
        }

        private async Task FixShareConditionAsync()
        {
            var condition = SelectedShareCondition;
            if (IsBusy || condition == null) return;
            string target = (TargetUncPath ?? string.Empty).Trim();
            OperationResult res;
            switch (condition.Fix)
            {
                case ShareFix.None:
                    return;
                case ShareFix.OpenPrinters:
                    Process.Start("control.exe", "printers");
                    return;
                case ShareFix.OpenPrinterSettings:
                    Process.Start(new ProcessStartInfo("ms-settings:printers") { UseShellExecute = true });
                    return;
                case ShareFix.OpenHostPage:
                    SelectedTabIndex = HostPage;
                    return;
                case ShareFix.OpenCredentialPage:
                    string host, share;
                    NetworkTraceService.ParseUncPrinterPath(target, out host, out share);
                    CredHost = host;
                    SelectedTabIndex = CredentialPage;
                    return;
                case ShareFix.FindMovedHost:
                    SelectedTabIndex = AddPrinterPage;
                    await CheckMovedHostsAsync();
                    return;
                case ShareFix.AddPrinter:
                    res = await RunExclusiveAsync("Đang thêm máy in...", () => AddSharedPrinter(target));
                    break;
                default:
                    if (!Confirm(condition.Title + "\n\n" + condition.Finding + "\n" + condition.Advice + "\n\n\"" + ShareFixText + "\" ngay bây giờ?"
                        + (condition.Fix == ShareFix.ApplyPreset ? "\nApp backup Registry trước và khởi động lại Print Spooler. Hoàn tác bằng Rollback ở mục 4." : string.Empty))) return;
                    res = await RunExclusiveAsync("Đang sửa: " + condition.Title + "...", () => _shareFixes.Apply(new[] { condition }));
                    RefreshRegistry();
                    RefreshBackups();
                    break;
            }
            if (res != null && res.Success) await CheckShareAsync(_checkedAsHost);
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
