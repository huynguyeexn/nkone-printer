using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using NKOnePrinter.App.Infrastructure;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Services;
using Forms = System.Windows.Forms;

namespace NKOnePrinter.App.ViewModels
{
    /// <summary>Connection file, symptom wizard, moved hosts, host watch and Windows updates.</summary>
    public partial class MainViewModel
    {
        private const int CredentialPage = 2;
        private const int DriverPage = 3;
        private const int AddPrinterPage = 4;
        private const int ConnectionPage = 9;

        private DesktopUserService _desktopUser;
        private ConnectionFileService _connectionFiles;
        private HostRelocationService _relocation;
        private HostWatchService _hostWatch;
        private SymptomWizardService _symptoms;
        private WindowsUpdateService _updates;
        private Timer _watchTimer;
        private int _watchBusy;
        private HostConnectionFile _connectionFile;
        private string _connectionFilePath;
        private SymptomId _lastSymptom;

        /// <summary>Raised with a title and a text to show from the tray.</summary>
        public event Action<string, string> TrayAlert;
        public event Action ConnectionFinished;

        private static string ExePath { get { return Assembly.GetExecutingAssembly().Location; } }

        private void InitFeatures()
        {
            var store = new AppDataStore();
            var probe = new NetworkHostProbe();
            var identity = new HostIdentityService(store);
            _desktopUser = new DesktopUserService();
            _connectionFiles = new ConnectionFileService(_driverService, _printerProvision, _credentialService, _desktopUser, identity, probe);
            _relocation = new HostRelocationService(probe, identity, _credentialService, _desktopUser);
            _symptoms = new SymptomWizardService(new SystemSymptomProbe(probe, _credentialService, _spoolerService, _driverService));
            _updates = new WindowsUpdateService();
            _hostWatch = new HostWatchService(store, _spoolerService);
            _hostWatch.Alert += (title, text) =>
            {
                var handler = TrayAlert;
                if (handler != null) handler(title, text);
            };

            SharedPrintersToExport = new ObservableCollection<HostConnectionPrinter>();
            PrintersToConnect = new ObservableCollection<HostConnectionPrinter>();
            SymptomSteps = new ObservableCollection<SymptomStep>();
            RelocationItems = new ObservableCollection<RelocationItem>();
            InstalledUpdates = new ObservableCollection<InstalledUpdateItem>();
            ConnectionFileText = "Chưa mở file kết nối nào.";
            SymptomSummary = "Chọn một triệu chứng ở trên để bắt đầu.";
            UpdateSummary = "Bấm \"Kiểm tra\" để xem các bản cập nhật gần đây.";
            RefreshWatchText();

            RefreshSharedPrintersCommand = new RelayCommand(RefreshSharedPrinters);
            ExportConnectionFileCommand = new RelayCommand(ExportConnectionFile);
            ExportConnectionFolderCommand = new RelayCommand(async () => await ExportConnectionFolderAsync());
            BrowseConnectionFileCommand = new RelayCommand(BrowseConnectionFile);
            ConnectFromFileCommand = new RelayCommand(async () => await ConnectFromFileAsync());
            EnableWatchCommand = new RelayCommand(async () => await EnableWatchAsync());
            DisableWatchCommand = new RelayCommand(async () =>
            {
                await RunExclusiveAsync("Đang tắt canh Host...", _hostWatch.Disable);
                RefreshWatchText();
            });

            CheckSymptomCommand = new RelayCommand(async param =>
            {
                SymptomId symptom;
                if (param != null && Enum.TryParse(param.ToString(), out symptom)) await CheckSymptomAsync(symptom);
            });
            FixSymptomCommand = new RelayCommand(async () => await FixSymptomAsync());

            CheckMovedHostsCommand = new RelayCommand(async () => await CheckMovedHostsAsync());
            RepointPrinterCommand = new RelayCommand(async () => await RepointPrinterAsync());

            CheckUpdatesHistoryCommand = new RelayCommand(async () => await CheckUpdateHistoryAsync(FailureDate));
            FindFailureDateCommand = new RelayCommand(async () => await FindFailureDateAsync());
            OpenKbCommand = new RelayCommand(() =>
            {
                if (SelectedUpdate == null || SelectedUpdate.Kb == null) StatusBanner = "Hãy chọn một bản cập nhật có mã KB.";
                else OpenAsDesktopUser("https://support.microsoft.com/help/" + SelectedUpdate.Kb.Substring(2));
            });
            OpenUninstallUpdatesCommand = new RelayCommand(() => Process.Start("control.exe", "appwiz.cpl,,2"));

            _hostWatch.RefreshInstalledCopy(ExePath);
            _watchTimer = new Timer(_ => WatchTick(), null, 5000, 5000);
        }

        #region Host watch
        private void WatchTick()
        {
            // A slow restart must not overlap with the next tick.
            if (Interlocked.Exchange(ref _watchBusy, 1) == 1) return;
            try { _hostWatch.Tick(DateTime.UtcNow); }
            catch (Exception ex) { AppLogBus.Emit("WATCH", "Lỗi khi canh Host: " + ex.Message); }
            finally { Interlocked.Exchange(ref _watchBusy, 0); }
        }

        private void StopWatching()
        {
            if (_watchTimer != null) _watchTimer.Dispose();
        }

        private string _watchText;
        public string WatchText { get { return _watchText; } set { _watchText = value; OnPropertyChanged(); } }

        private void RefreshWatchText()
        {
            WatchText = _hostWatch.IsEnabled ? "Đang bật" : "Đang tắt";
        }

        private async Task EnableWatchAsync()
        {
            var confirm = MessageBox.Show(
                "Bật canh Host sẽ:\n" +
                "1. Đặt Windows tự khởi động lại Print Spooler khi bị crash\n" +
                "2. Chép app vào Program Files và cho tự chạy dưới khay hệ thống khi tài khoản quản trị đăng nhập\n" +
                "3. Bật lại Spooler khi bị dừng và báo khi có lệnh in kẹt\n\n" +
                "Chỉ nên bật trên máy đang share máy in. Bấm \"Tắt canh\" để hoàn tác. Tiếp tục?",
                "Bật canh Host", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;
            await RunExclusiveAsync("Đang bật canh Host...", () => _hostWatch.Enable(ExePath));
            RefreshWatchText();
        }

        public ICommand EnableWatchCommand { get; private set; }
        public ICommand DisableWatchCommand { get; private set; }
        #endregion

        #region Connection file
        public ObservableCollection<HostConnectionPrinter> SharedPrintersToExport { get; private set; }
        public ObservableCollection<HostConnectionPrinter> PrintersToConnect { get; private set; }

        private string _exportShareUser;
        public string ExportShareUser { get { return _exportShareUser; } set { _exportShareUser = value; OnPropertyChanged(); } }
        private bool _exportDrivers;
        public bool ExportDrivers { get { return _exportDrivers; } set { _exportDrivers = value; OnPropertyChanged(); } }
        private string _connectionFileText;
        public string ConnectionFileText { get { return _connectionFileText; } set { _connectionFileText = value; OnPropertyChanged(); } }
        private string _connectUser;
        public string ConnectUser { get { return _connectUser; } set { _connectUser = value; OnPropertyChanged(); } }
        public string ConnectPassword { get; set; }

        public ICommand RefreshSharedPrintersCommand { get; private set; }
        public ICommand ExportConnectionFileCommand { get; private set; }
        public ICommand ExportConnectionFolderCommand { get; private set; }
        public ICommand BrowseConnectionFileCommand { get; private set; }
        public ICommand ConnectFromFileCommand { get; private set; }

        private void RefreshSharedPrinters()
        {
            SharedPrintersToExport.Clear();
            foreach (var p in _connectionFiles.ListSharedPrinters()) SharedPrintersToExport.Add(p);
        }

        private bool HasPrintersToExport()
        {
            if (SharedPrintersToExport.Any(p => p.IsSelected)) return true;
            StatusBanner = SharedPrintersToExport.Count == 0
                ? "Máy này chưa share máy in nào. Share máy in rồi bấm \"Làm mới\"."
                : "Hãy tick ít nhất một máy in để xuất.";
            return false;
        }

        private void ExportConnectionFile()
        {
            if (!HasPrintersToExport()) return;
            var dlg = new SaveFileDialog
            {
                Title = "Lưu file kết nối máy in",
                Filter = "File kết nối (*" + ConnectionFileService.Extension + ")|*" + ConnectionFileService.Extension,
                FileName = Environment.MachineName + ConnectionFileService.Extension
            };
            if (dlg.ShowDialog() == true)
                NotifyResult(_connectionFiles.Export(dlg.FileName, SharedPrintersToExport.Where(p => p.IsSelected), ExportShareUser));
        }

        private async Task ExportConnectionFolderAsync()
        {
            if (!HasPrintersToExport()) return;
            using (var dlg = new Forms.FolderBrowserDialog { Description = "Chọn nơi lưu thư mục kết nối, ví dụ USB" })
            {
                if (dlg.ShowDialog() != Forms.DialogResult.OK) return;
                var selected = SharedPrintersToExport.Where(p => p.IsSelected).ToList();
                string folder = dlg.SelectedPath, user = ExportShareUser;
                bool drivers = ExportDrivers;
                await RunExclusiveAsync("Đang xuất thư mục kết nối...", () => _connectionFiles.ExportFolder(folder, selected, user, ExePath, drivers));
            }
        }

        private void BrowseConnectionFile()
        {
            var dlg = new OpenFileDialog
            {
                Title = "Mở file kết nối do máy Host xuất",
                Filter = "File kết nối (*" + ConnectionFileService.Extension + ")|*" + ConnectionFileService.Extension
            };
            if (dlg.ShowDialog() == true) OpenConnectionFile(dlg.FileName);
        }

        /// <summary>Shows what a file contains. Nothing is changed until the person presses the connect button.</summary>
        public void OpenConnectionFile(string path)
        {
            string problem;
            var file = ConnectionFileService.Read(path, out problem);
            SelectedTabIndex = ConnectionPage;
            PrintersToConnect.Clear();
            _connectionFile = file;
            _connectionFilePath = path;
            if (file == null)
            {
                ConnectionFileText = "Không mở được " + Path.GetFileName(path) + ": " + problem;
                NotifyResult(OperationResult.Fail(ConnectionFileText));
                return;
            }

            foreach (var p in file.Printers)
            {
                p.IsSelected = true;
                PrintersToConnect.Add(p);
            }
            ConnectUser = file.ShareUser;
            string other = _desktopUser.OtherUserName;
            ConnectionFileText = "Host " + file.HostName + " (" + string.Join(", ", file.IpAddresses) + "), xuất lúc " + file.CreatedAt + "."
                + (other == null ? string.Empty : " Máy in sẽ được thêm cho người dùng " + other + ".");
            StatusBanner = "Đã đọc file kết nối. Kiểm tra tên Host, nhập mật khẩu rồi bấm \"Kết nối\".";
        }

        private async Task ConnectFromFileAsync()
        {
            if (IsBusy) return;
            if (_connectionFile == null)
            {
                StatusBanner = "Hãy mở file kết nối trước.";
                return;
            }
            if (!string.IsNullOrWhiteSpace(ConnectUser) && string.IsNullOrEmpty(ConnectPassword))
            {
                StatusBanner = "Hãy nhập mật khẩu của tài khoản " + ConnectUser + " trên Host.";
                return;
            }

            IsBusy = true;
            StatusBanner = "Đang kết nối tới Host " + _connectionFile.HostName + "...";
            try
            {
                var res = await _connectionFiles.ConnectAsync(_connectionFile, _connectionFilePath, ConnectUser, ConnectPassword,
                    line => Dispatch(() => Log("[KẾT NỐI] " + line)));
                NotifyResult(res);
                RefreshCredentials();
                RefreshAvailablePrinterPaths();
                if (!res.Success) return;

                var handler = ConnectionFinished;
                if (handler != null) handler();
                var first = _connectionFile.Printers.First(p => p.IsSelected);
                TargetUncPath = res.Details + @"\" + first.ShareName;
                var ans = MessageBox.Show(res.Message + "\n\nIn một trang thử trên \"" + first.DisplayName + "\" ngay bây giờ?",
                    "Kết nối máy in", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (ans == MessageBoxResult.Yes) NotifyResult(await PrintTestPageAsync(FindInstalledName(TargetUncPath)));
            }
            finally { IsBusy = false; }
        }

        /// <summary>A printer added through a Local Port has a name of its own, and only its port shows the path.</summary>
        private string FindInstalledName(string uncPath)
        {
            var match = _spoolerService.ListLocalAndConnectedPrinters()
                .FirstOrDefault(p => uncPath.Equals(p.Name, StringComparison.OrdinalIgnoreCase) || uncPath.Equals(p.PortName, StringComparison.OrdinalIgnoreCase));
            return match == null ? uncPath : match.Name;
        }

        private Task<OperationResult> PrintTestPageAsync(string printerName)
        {
            return _spoolerService.SendTestPrintAndTraceAsync(printerName, onLog: line => Dispatch(() => Log("[TEST PRINT] " + line)));
        }
        #endregion

        #region Symptom wizard
        public ObservableCollection<SymptomStep> SymptomSteps { get; private set; }
        private SymptomStep _selectedSymptomStep;
        public SymptomStep SelectedSymptomStep { get { return _selectedSymptomStep; } set { _selectedSymptomStep = value; OnPropertyChanged(); OnPropertyChanged("SymptomFixText"); OnPropertyChanged("CanFixSymptom"); } }
        private string _symptomSummary;
        public string SymptomSummary { get { return _symptomSummary; } set { _symptomSummary = value; OnPropertyChanged(); } }
        public bool CanFixSymptom { get { return SelectedSymptomStep != null && SelectedSymptomStep.Fix != SymptomFix.None; } }

        public string SymptomFixText
        {
            get
            {
                switch (SelectedSymptomStep == null ? SymptomFix.None : SelectedSymptomStep.Fix)
                {
                    case SymptomFix.StartSpooler: return "Bật Print Spooler";
                    case SymptomFix.FixWorkgroup: return "Bật dịch vụ tìm máy";
                    case SymptomFix.EnterCredential: return "Nhập tài khoản";
                    case SymptomFix.DisconnectSession: return "Ngắt phiên cũ";
                    case SymptomFix.ApplyPreset: return "Áp dụng bản sửa";
                    case SymptomFix.ConnectPrinter: return "Thêm máy in";
                    case SymptomFix.ResumePrinter: return "Cho in tiếp";
                    case SymptomFix.SetPrinterOnline: return "Tắt chế độ Offline";
                    case SymptomFix.ClearPrinterJobs: return "Xóa hàng đợi";
                    case SymptomFix.FindMovedHost: return "Tìm lại Host";
                    case SymptomFix.PrintTestPage: return "In trang thử";
                    case SymptomFix.OpenDriverPage: return "Mở trang Driver";
                    default: return "Sửa bước này";
                }
            }
        }

        public ICommand CheckSymptomCommand { get; private set; }
        public ICommand FixSymptomCommand { get; private set; }

        private async Task CheckSymptomAsync(SymptomId symptom)
        {
            if (IsBusy) return;
            IsBusy = true;
            _lastSymptom = symptom;
            SymptomSteps.Clear();
            SymptomSummary = "Đang kiểm tra " + TargetUncPath + "...";
            try
            {
                var steps = await _symptoms.RunAsync(symptom, TargetUncPath, step => Dispatch(() => SymptomSteps.Add(step)));
                var cause = steps.FirstOrDefault(s => s.Status == CheckStatus.Error) ?? steps.LastOrDefault(s => s.Status == CheckStatus.Warning);
                SelectedSymptomStep = cause ?? steps.LastOrDefault();
                SymptomSummary = cause == null ? "Không tìm thấy lỗi nào."
                    : cause.Status == CheckStatus.Error ? "Nguyên nhân: " + cause.Finding : cause.Finding;
                Log("[TRIỆU CHỨNG] " + SymptomSummary);
            }
            catch (Exception ex)
            {
                SymptomSummary = "Không kiểm tra hết được: " + ex.Message;
                Log("[LỖI] " + SymptomSummary);
            }
            finally { IsBusy = false; }
        }

        private async Task FixSymptomAsync()
        {
            var step = SelectedSymptomStep;
            if (IsBusy || step == null || step.Fix == SymptomFix.None) return;
            string target = (TargetUncPath ?? string.Empty).Trim();
            string host, share;
            NetworkTraceService.ParseUncPrinterPath(target, out host, out share);

            OperationResult res;
            switch (step.Fix)
            {
                case SymptomFix.EnterCredential:
                    CredHost = host;
                    SelectedTabIndex = CredentialPage;
                    StatusBanner = "Nhập tài khoản của Host " + host + " rồi bấm lưu, sau đó quay lại kiểm tra.";
                    return;
                case SymptomFix.OpenDriverPage:
                    SelectedTabIndex = DriverPage;
                    return;
                case SymptomFix.FindMovedHost:
                    SelectedTabIndex = AddPrinterPage;
                    await CheckMovedHostsAsync();
                    return;
                case SymptomFix.PrintTestPage:
                    IsBusy = true;
                    try { NotifyResult(await PrintTestPageAsync(step.PrinterName)); }
                    finally { IsBusy = false; }
                    return;
                case SymptomFix.ApplyPreset:
                    if (!Confirm("App sẽ backup Registry, áp dụng " + step.Preset + " rồi khởi động lại Print Spooler. Hoàn tác bằng Rollback ở mục 4. Tiếp tục?")) return;
                    ExecuteRegistryPreset(step.Preset);
                    res = OperationResult.Ok(string.Empty);
                    break;
                case SymptomFix.ClearPrinterJobs:
                    if (!Confirm("Xóa TẤT CẢ lệnh in đang chờ của \"" + step.PrinterName + "\", kể cả của người khác? Không hoàn tác được.")) return;
                    res = await RunExclusiveAsync("Đang xóa hàng đợi...", () => _spoolerService.ClearPrinterJobs(step.PrinterName));
                    break;
                case SymptomFix.StartSpooler:
                    res = await RunExclusiveAsync("Đang bật Print Spooler...", () => ServiceControlHelper.EnableAndStart("Spooler"));
                    break;
                case SymptomFix.FixWorkgroup:
                    if (!Confirm("App sẽ bật 4 dịch vụ tìm máy và rule firewall Network Discovery cho mạng Private. Tiếp tục?")) return;
                    res = await RunExclusiveAsync("Đang bật dịch vụ tìm máy...", _lanSharingService.FixWorkgroupVisibility);
                    break;
                case SymptomFix.DisconnectSession:
                    if (!Confirm("Ngắt mọi kết nối từ máy này tới " + host + ", kể cả thư mục share đang mở. Tiếp tục?")) return;
                    res = await RunExclusiveAsync("Đang ngắt phiên cũ...", () => _credentialService.DisconnectHost(host));
                    break;
                case SymptomFix.ConnectPrinter:
                    res = await RunExclusiveAsync("Đang thêm máy in...", () =>
                    {
                        var added = _printerProvision.AddSmbSharePrinter(target);
                        if (!added.Success) return added;
                        var handOver = _desktopUser.HandOverConnection(target);
                        return handOver.Success ? added : handOver;
                    });
                    break;
                case SymptomFix.ResumePrinter:
                    res = await RunExclusiveAsync("Đang cho in tiếp...", () => _spoolerService.ResumePrinter(step.PrinterName));
                    break;
                case SymptomFix.SetPrinterOnline:
                    res = await RunExclusiveAsync("Đang tắt chế độ Offline...", () => _spoolerService.SetPrinterOnline(step.PrinterName));
                    break;
                default:
                    return;
            }
            // Check again, which confirms the repair and shows the next cause if there is one.
            if (res != null && res.Success) await CheckSymptomAsync(_lastSymptom);
        }

        private static bool Confirm(string question)
        {
            return MessageBox.Show(question, "Xác nhận", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        }
        #endregion

        #region Moved hosts
        public ObservableCollection<RelocationItem> RelocationItems { get; private set; }
        private RelocationItem _selectedRelocation;
        public RelocationItem SelectedRelocation
        {
            get { return _selectedRelocation; }
            set
            {
                _selectedRelocation = value;
                OnPropertyChanged();
                RelocationTarget = value == null ? string.Empty : value.NewAddress;
            }
        }
        private string _relocationTarget;
        public string RelocationTarget { get { return _relocationTarget; } set { _relocationTarget = value; OnPropertyChanged(); } }
        public ICommand CheckMovedHostsCommand { get; private set; }
        public ICommand RepointPrinterCommand { get; private set; }

        private async Task CheckMovedHostsAsync()
        {
            if (IsBusy) return;
            IsBusy = true;
            RelocationItems.Clear();
            StatusBanner = "Đang kiểm tra địa chỉ của từng máy in...";
            try
            {
                var printers = await Task.Run(() => _relocation.ListNetworkPrinters());
                foreach (var printer in printers)
                {
                    var item = await Task.Run(() => _relocation.Check(printer));
                    RelocationItems.Add(item);
                    if (item.Status != CheckStatus.Ok) Log("[HOST ĐỔI IP] " + item.PrinterName + ": " + item.Message);
                }
                SelectedRelocation = RelocationItems.FirstOrDefault(i => i.Status == CheckStatus.Error) ?? RelocationItems.FirstOrDefault(i => i.Status != CheckStatus.Ok);
                int moved = RelocationItems.Count(i => i.Status == CheckStatus.Error);
                StatusBanner = printers.Count == 0 ? "Máy này không có máy in mạng nào."
                    : moved > 0 ? "Có " + moved + " máy in đang trỏ sai địa chỉ và đã tìm được địa chỉ mới."
                    : RelocationItems.Any(i => i.Status == CheckStatus.Warning) ? "Có máy in không liên lạc được, xem chi tiết trong bảng."
                    : "Mọi máy in mạng đều trỏ đúng địa chỉ.";
            }
            catch (Exception ex)
            {
                NotifyResult(OperationResult.Fail("Không kiểm tra được địa chỉ máy in: " + ex.Message));
            }
            finally { IsBusy = false; }
        }

        private async Task RepointPrinterAsync()
        {
            if (IsBusy) return;
            if (SelectedRelocation == null)
            {
                StatusBanner = "Hãy chọn một máy in trong bảng.";
                return;
            }
            var printer = SelectedRelocation.Printer;
            string address = RelocationTarget;
            if (!Confirm("Trỏ \"" + printer.PrinterName + "\" từ " + printer.Address + " sang " + address + "?"
                + (printer.Kind == PrinterAddressKind.Smb ? "\n\nMáy in sẽ được kết nối lại nên các tùy chọn in riêng (khổ giấy, in hai mặt) trở về mặc định." : string.Empty))) return;

            var res = await RunExclusiveAsync("Đang trỏ lại máy in...", () => _relocation.Repoint(printer, address));
            if (res == null) return;
            if (res.Success)
            {
                RefreshAvailablePrinterPaths();
                await CheckMovedHostsAsync();
                NotifyResult(res);
            }
            else if (res.Win32ErrorCode == 1326 || res.Win32ErrorCode == 5 || res.Win32ErrorCode == 86)
            {
                CredHost = address;
                SelectedTabIndex = CredentialPage;
            }
        }
        #endregion

        #region Windows updates
        public ObservableCollection<InstalledUpdateItem> InstalledUpdates { get; private set; }
        private InstalledUpdateItem _selectedUpdate;
        public InstalledUpdateItem SelectedUpdate { get { return _selectedUpdate; } set { _selectedUpdate = value; OnPropertyChanged(); } }
        private DateTime? _failureDate;
        public DateTime? FailureDate { get { return _failureDate; } set { _failureDate = value; OnPropertyChanged(); } }
        private string _updateSummary;
        public string UpdateSummary { get { return _updateSummary; } set { _updateSummary = value; OnPropertyChanged(); } }
        public ICommand CheckUpdatesHistoryCommand { get; private set; }
        public ICommand FindFailureDateCommand { get; private set; }
        public ICommand OpenKbCommand { get; private set; }
        public ICommand OpenUninstallUpdatesCommand { get; private set; }

        private async Task CheckUpdateHistoryAsync(DateTime? failureDate)
        {
            if (IsBusy) return;
            IsBusy = true;
            UpdateSummary = "Đang đọc lịch sử cập nhật...";
            try
            {
                var updates = await Task.Run(() =>
                {
                    var list = _updates.ListInstalled();
                    WindowsUpdateService.Rate(list, failureDate);
                    return list.OrderByDescending(u => u.Relevance).ThenByDescending(u => u.InstalledOn).ToList();
                });
                InstalledUpdates.Clear();
                foreach (var u in updates) InstalledUpdates.Add(u);

                int known = updates.Count(u => u.Relevance == UpdateRelevance.KnownIssue);
                int near = updates.Count(u => u.Relevance == UpdateRelevance.NearFailure);
                UpdateSummary = known > 0 ? "Có " + known + " bản cập nhật từng gây lỗi in, xem cách sửa trong bảng."
                    : near > 0 ? "Có " + near + " bản cài gần lúc bắt đầu lỗi. Chưa chắc là nguyên nhân."
                    : failureDate == null ? "Không có bản nào nằm trong danh sách từng gây lỗi in. Chọn ngày bắt đầu lỗi để tìm bản cài gần lúc đó."
                    : "Không có bản cập nhật nào cài trong 7 ngày trước khi bắt đầu lỗi.";
            }
            finally { IsBusy = false; }
        }

        private async Task FindFailureDateAsync()
        {
            if (IsBusy) return;
            DateTime? crash = null;
            IsBusy = true;
            try { crash = await Task.Run(() => _updates.FindFirstSpoolerCrash()); }
            catch (Exception ex) { Log("[LỖI] Không đọc được nhật ký Spooler: " + ex.Message); }
            finally { IsBusy = false; }

            if (crash == null)
            {
                UpdateSummary = "Nhật ký Windows không ghi lần Spooler crash nào trong 30 ngày qua. Hãy tự chọn ngày bắt đầu lỗi.";
                return;
            }
            FailureDate = crash.Value.Date;
            await CheckUpdateHistoryAsync(FailureDate);
            UpdateSummary = "Spooler crash lần đầu lúc " + crash.Value.ToString("dd/MM/yyyy HH:mm") + ". " + UpdateSummary;
        }

        /// <summary>Explorer opens links in the browser of the person at the keyboard, not in an elevated one.</summary>
        private static void OpenAsDesktopUser(string url)
        {
            Process.Start("explorer.exe", "\"" + url + "\"");
        }
        #endregion
    }
}
