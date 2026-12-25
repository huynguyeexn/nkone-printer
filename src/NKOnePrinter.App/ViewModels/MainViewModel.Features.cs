using System;
using System.Collections.Generic;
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
        private DesktopUserService _desktopUser;
        private ConnectionFileService _connectionFiles;
        private HostRelocationService _relocation;
        private HostWatchService _hostWatch;
        private SymptomWizardService _symptoms;
        private WindowsUpdateService _updates;
        private TestPrintService _testPrint;
        private Timer _watchTimer;
        private int _watchBusy;
        private string _watchError;
        private HostConnectionFile _connectionFile;
        private string _connectionFilePath;
        private int _addModeBeforeFile;
        private SymptomId _lastSymptom;

        /// <summary>Raised with a title and a text to show from the tray.</summary>
        public event Action<string, string> TrayAlert;
        /// <summary>Raised when the password typed for a connection file is no longer needed.</summary>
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
            var symptomProbe = new SystemSymptomProbe(probe, _credentialService, _spoolerService, _driverService, _desktopUser);
            InitHostShare();
            InitShareConditions(symptomProbe);
            InitPinTransfer();
            _symptoms = new SymptomWizardService(symptomProbe, _shareConditions);
            _updates = new WindowsUpdateService();
            _testPrint = new TestPrintService();
            _hostWatch = new HostWatchService(store, _spoolerService);
            _hostWatch.Alert += (title, text) =>
            {
                var handler = TrayAlert;
                if (handler != null) handler(title, text);
            };

            SharedPrintersToExport = new ObservableCollection<HostConnectionPrinter>();
            PrintersToConnect = new ObservableCollection<HostConnectionPrinter>();
            SymptomCauses = new ObservableCollection<SymptomStep>();
            SymptomPassed = new ObservableCollection<SymptomStep>();
            RelocationItems = new ObservableCollection<AddressRow<RelocationItem>>();
            InstalledUpdates = new ObservableCollection<InstalledUpdateItem>();
            SymptomSummary = "Chọn điều bạn đang gặp ở trên để bắt đầu.";
            UpdateSummary = "Bấm \"Kiểm tra\" để xem các bản cập nhật gần đây.";
            RefreshWatchText();

            RefreshSharedPrintersCommand = new RelayCommand(async () => await RefreshSharedPrintersAsync());
            ExportConnectionFileCommand = new RelayCommand(async () => await ExportConnectionFileAsync());
            ExportConnectionFolderCommand = new RelayCommand(async () => await ExportConnectionFolderAsync());
            BrowseConnectionFileCommand = new RelayCommand(BrowseConnectionFile);
            CloseConnectionFileCommand = new RelayCommand(CloseConnectionFile);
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
            FixSymptomCommand = new RelayCommand(async step => await FixSymptomAsync((SymptomStep)step));

            CheckMovedHostsCommand = new RelayCommand(async () => await CheckMovedHostsAsync());
            RepointPrinterCommand = new RelayCommand(async item => await RepointPrinterAsync((AddressRow<RelocationItem>)item));

            CheckUpdatesHistoryCommand = new RelayCommand(async () => await CheckUpdateHistoryAsync(FailureDate));
            FindFailureDateCommand = new RelayCommand(async () => await FindFailureDateAsync());
            OpenKbCommand = new RelayCommand(kb => OpenAsDesktopUser("https://support.microsoft.com/help/" + ((string)kb).Substring(2)));
            OpenUninstallUpdatesCommand = new RelayCommand(() => Process.Start("control.exe", "appwiz.cpl,,2"));

            _hostWatch.RefreshInstalledCopy(ExePath);
            _watchTimer = new Timer(_ => WatchTick(), null, 5000, 5000);
        }

        #region Host watch
        private void WatchTick()
        {
            // A slow restart must not overlap with the next tick.
            if (Interlocked.Exchange(ref _watchBusy, 1) == 1) return;
            try
            {
                _hostWatch.Tick(DateTime.UtcNow);
                _watchError = null;
            }
            catch (Exception ex)
            {
                // The same error every 5 seconds would fill the log file.
                if (ex.Message != _watchError) AppLogBus.Emit("WATCH", "Lỗi khi canh Host: " + ex.Message);
                _watchError = ex.Message;
            }
            finally { Interlocked.Exchange(ref _watchBusy, 0); }
        }

        private void StopWatching()
        {
            if (_watchTimer != null) _watchTimer.Dispose();
        }

        private bool _isWatchOn;
        public bool IsWatchOn { get { return _isWatchOn; } set { _isWatchOn = value; OnPropertyChanged(); } }
        private string _watchText;
        public string WatchText { get { return _watchText; } set { _watchText = value; OnPropertyChanged(); } }

        private void RefreshWatchText()
        {
            IsWatchOn = _hostWatch.IsEnabled;
            WatchText = IsWatchOn ? "● Đang bật" : "– Đang tắt";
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

        private string _sharedPrintersText;
        public string SharedPrintersText { get { return _sharedPrintersText; } set { _sharedPrintersText = value; OnPropertyChanged(); } }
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
        public ICommand CloseConnectionFileCommand { get; private set; }
        public ICommand ConnectFromFileCommand { get; private set; }

        private Task RefreshSharedPrintersAsync()
        {
            return ReadAsync(_connectionFiles.ListSharedPrinters, printers =>
            {
                Replace(SharedPrintersToExport, printers);
                SharedPrintersText = printers.Count == 0 ? "Máy này chưa share máy in nào."
                    : "Máy này đang share: " + string.Join(", ", printers.Select(p => p.DisplayName)) + ".";
            });
        }

        private bool HasPrintersToExport()
        {
            if (SharedPrintersToExport.Any(p => p.IsSelected)) return true;
            StatusBanner = SharedPrintersToExport.Count == 0
                ? "Máy này chưa share máy in nào. Vào tab \"Máy in\" để share."
                : "Hãy tick ít nhất một máy in để gửi.";
            return false;
        }

        /// <summary>A file that names Guest is useless while this PC keeps Guest out, so offers to let Guest in first.</summary>
        private async Task OfferGuestOnThisPcAsync()
        {
            if (!CredentialService.IsGuest(ExportShareUser) || await Task.Run(() => _lanSharingService.IsPasswordRequired()) != true) return;
            await DisablePasswordSharingAsync("File này cho máy khác vào bằng tài khoản guest không mật khẩu, nhưng máy này đang chặn guest nên máy khác sẽ không in được."
                + "\n\nBấm Yes để cho guest vào. Bấm No thì app vẫn tạo file.\n\n");
        }

        private async Task ExportConnectionFileAsync()
        {
            if (!HasPrintersToExport()) return;
            await OfferGuestOnThisPcAsync();
            var dlg = new SaveFileDialog
            {
                Title = "Lưu file kết nối máy in",
                Filter = "File kết nối (*" + ConnectionFileService.Extension + ")|*" + ConnectionFileService.Extension,
                FileName = Environment.MachineName + ConnectionFileService.Extension
            };
            if (dlg.ShowDialog() != true) return;
            var selected = SharedPrintersToExport.Where(p => p.IsSelected).ToList();
            string user = ExportShareUser;
            await RunExclusiveAsync("Đang xuất file kết nối...", () => _connectionFiles.Export(dlg.FileName, selected, user));
        }

        private async Task ExportConnectionFolderAsync()
        {
            if (!HasPrintersToExport()) return;
            await OfferGuestOnThisPcAsync();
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
            if (SelectedAddMode != (int)AddMode.File && SelectedAddMode != (int)AddMode.Receive) _addModeBeforeFile = SelectedAddMode;
            SelectedAddMode = (int)AddMode.File;
            Open(ClientTab.AddPrinter);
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
            // Without a name in the file, an account already saved for this host stays in use.
            ConnectUser = !string.IsNullOrEmpty(file.ShareUser) ? file.ShareUser
                : _credentialService.ListCredentials(file.HostName).Count > 0 ? string.Empty : CredentialService.Guest;
            OnPropertyChanged("ConnectUsers");
            string other = _desktopUser.OtherUserName;
            ConnectionFileText = "Host " + file.HostName + " (" + string.Join(", ", file.IpAddresses) + "), xuất lúc " + file.CreatedAt + "."
                + (other == null ? string.Empty : " Máy in sẽ được thêm cho người dùng " + other + ".");
            StatusBanner = "Đã đọc file kết nối. Kiểm tra tên Host, nhập mật khẩu nếu tài khoản có, rồi bấm \"Kết nối\".";
        }

        /// <summary>Goes back to the way of adding a printer that was on screen before the file.</summary>
        private void CloseConnectionFile()
        {
            if (IsBusy) return;
            _connectionFile = null;
            _connectionFilePath = null;
            PrintersToConnect.Clear();
            ConnectionFileText = null;
            SelectedAddMode = _addModeBeforeFile;
            StatusBanner = "Đã đóng file kết nối.";
            var handler = ConnectionFinished;
            if (handler != null) handler();
        }

        private async Task ConnectFromFileAsync()
        {
            if (IsBusy) return;
            if (_connectionFile == null)
            {
                StatusBanner = "Hãy mở file kết nối trước.";
                return;
            }

            IsBusy = true;
            StatusBanner = "Đang kết nối tới Host " + _connectionFile.HostName + "...";
            bool? paperOut = null;
            try
            {
                var file = _connectionFile;
                string path = _connectionFilePath, user = ConnectUser, password = ConnectPassword;
                Func<Task<OperationResult>> connect = () => Task.Run(() => _connectionFiles.ConnectAsync(file, path, user, password,
                    line => Dispatch(() => Log("[KẾT NỐI] " + line))));
                var res = await connect();
                if (await OfferGuestAccessAsync(res)) res = await connect();
                NotifyResult(res);
                await RefreshCredentialsAsync();
                await RefreshInstalledPrintersAsync();
                if (!res.Success) return;

                var handler = ConnectionFinished;
                if (handler != null) handler();
                var first = _connectionFile.Printers.First(p => p.IsSelected);
                TargetUncPath = res.Details + @"\" + first.ShareName;
                var ans = MessageBox.Show(res.Message + "\n\nIn một trang thử trên \"" + first.DisplayName + "\" ngay bây giờ?",
                    "Kết nối máy in", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (ans == MessageBoxResult.Yes) paperOut = await PrintTestPageAsync(FindInstalledName(TargetUncPath, _installedPrinters));
            }
            finally { IsBusy = false; }
            if (paperOut == false) await FindWhyNoPaperAsync();
        }

        /// <summary>A printer added through a Local Port has a name of its own, and only its port shows the path.</summary>
        private static string FindInstalledName(string uncPath, IEnumerable<PrinterInfoModel> installed)
        {
            var match = installed
                .FirstOrDefault(p => uncPath.Equals(p.Name, StringComparison.OrdinalIgnoreCase) || uncPath.Equals(p.PortName, StringComparison.OrdinalIgnoreCase));
            return match == null ? uncPath : match.Name;
        }

        /// <summary>Prints a test page and asks whether paper came out. Null when Windows already reported why it did not.</summary>
        private async Task<bool?> PrintTestPageAsync(string printerName, string p2pHost = null, string p2pPin = null)
        {
            var seen = await _testPrint.SendAsync(printerName, p2pHost, P2PPort, p2pPin, line => Dispatch(() => Log("[IN THỬ] " + line)));
            var res = TestPrintService.Describe(seen);
            NotifyResult(res);
            if (!res.Success) return null;

            bool paperOut = MessageBox.Show(res.Message + "\n\nWindows không biết máy in có ra giấy hay không. Nhìn máy in: trang thử đã ra chưa?\n\nBấm No để app tìm nguyên nhân.",
                "In trang thử", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
            NotifyResult(paperOut
                ? OperationResult.Ok("In thử thành công trên \"" + seen.PrinterName + "\".")
                : OperationResult.Fail("Trang thử không ra giấy trên \"" + seen.PrinterName + "\"."));
            return paperOut;
        }

        /// <summary>Goes on to the checks for a printer that prints nothing. The printer is the one in the box on that page.</summary>
        private async Task FindWhyNoPaperAsync()
        {
            Open(FixTab.Symptom);
            await CheckSymptomAsync(SymptomId.NotPrinting);
        }
        #endregion

        #region Symptom wizard
        public ObservableCollection<SymptomStep> SymptomCauses { get; private set; }
        public ObservableCollection<SymptomStep> SymptomPassed { get; private set; }
        private int _selectedSymptom = -1;
        public int SelectedSymptom { get { return _selectedSymptom; } set { _selectedSymptom = value; OnPropertyChanged(); } }
        public string SymptomPassedText { get { return "Xem " + SymptomPassed.Count + " bước không có lỗi"; } }
        private string _symptomSummary;
        public string SymptomSummary { get { return _symptomSummary; } set { _symptomSummary = value; OnPropertyChanged(); } }
        private List<PrinterInfoModel> _installedPrinters = new List<PrinterInfoModel>();
        /// <summary>Says whether the chosen printer belongs to this PC or to another one.</summary>
        public string PrinterPlaceText { get { return PrinterLocator.Locate(TargetUncPath, _installedPrinters, PrinterLocator.IsThisComputer).Text; } }

        public ICommand CheckSymptomCommand { get; private set; }
        public ICommand FixSymptomCommand { get; private set; }

        private async Task CheckSymptomAsync(SymptomId symptom)
        {
            if (IsBusy) return;
            IsBusy = true;
            _lastSymptom = symptom;
            SelectedSymptom = (int)symptom;
            SymptomCauses.Clear();
            SymptomPassed.Clear();
            OnPropertyChanged("SymptomPassedText");
            SymptomSummary = string.IsNullOrWhiteSpace(TargetUncPath) ? "Đang kiểm tra..." : "Đang kiểm tra " + TargetUncPath + "...";
            try
            {
                await RefreshInstalledPrintersAsync();
                var steps = await _symptoms.RunAsync(symptom, TargetUncPath, step => Dispatch(() =>
                {
                    (step.Status == CheckStatus.Ok ? SymptomPassed : SymptomCauses).Add(step);
                    OnPropertyChanged("SymptomPassedText");
                }));
                var error = steps.FirstOrDefault(s => s.Status == CheckStatus.Error);
                var hints = steps.Where(s => s.Status == CheckStatus.Warning).ToList();
                SymptomSummary = error != null ? "Nguyên nhân: " + error.Finding
                    : hints.Count == 0 ? "Không tìm thấy lỗi nào."
                    : hints.Count == 1 ? hints[0].Finding : "Có " + hints.Count + " điểm nên thử, làm lần lượt từ trên xuống.";
                Log("[TRIỆU CHỨNG] " + SymptomSummary);
            }
            catch (Exception ex)
            {
                SymptomSummary = "Không kiểm tra hết được: " + ex.Message;
                Log("[LỖI] " + SymptomSummary);
            }
            finally { IsBusy = false; }
        }

        private async Task FixSymptomAsync(SymptomStep step)
        {
            if (IsBusy) return;
            string target = step.HostPath ?? (TargetUncPath ?? string.Empty).Trim();
            string host, share;
            NetworkTraceService.ParseUncPrinterPath(target, out host, out share);

            OperationResult res;
            switch (step.Fix)
            {
                case SymptomFix.EnterCredential:
                    OpenCredentials(target);
                    StatusBanner = "Nhập tài khoản của Host " + host + ", bấm \"Thử và lưu\", rồi quay lại \"Sửa lỗi in\" kiểm tra.";
                    return;
                case SymptomFix.OpenDriverPage:
                    Open(QueueTab.Driver);
                    return;
                case SymptomFix.OpenGuides:
                    SelectedGuide = null;
                    Open(FixTab.Guides);
                    return;
                case SymptomFix.OpenPrinterShares:
                    await RefreshPrinterSharesAsync();
                    Open(HostTab.Printers);
                    return;
                case SymptomFix.FixShareCondition:
                    if (await ApplyShareConditionAsync(step.Condition)) await CheckSymptomAsync(_lastSymptom);
                    return;
                case SymptomFix.FindMovedHost:
                    Open(ClientTab.MovedHost);
                    await CheckMovedHostsAsync();
                    return;
                case SymptomFix.PrintTestPage:
                    IsBusy = true;
                    bool? paperOut;
                    try { paperOut = await PrintTestPageAsync(step.PrinterName); }
                    finally { IsBusy = false; }
                    if (paperOut != false) return;
                    if (_lastSymptom != SymptomId.NotPrinting)
                    {
                        await FindWhyNoPaperAsync();
                        return;
                    }
                    // Every check on this PC has just passed, so what is left is the printer itself.
                    SelectedGuide = null;
                    Open(FixTab.Guides);
                    StatusBanner = "Windows trên máy này không có lỗi. Chọn hướng dẫn đúng với những gì bạn thấy ở máy in.";
                    return;
                case SymptomFix.ApplyPreset:
                    if (!ConfirmPreset(step.Preset)) return;
                    res = await ExecuteRegistryPresetAsync(step.Preset);
                    break;
                case SymptomFix.ClearPrinterJobs:
                    if (!Confirm("Xóa TẤT CẢ lệnh in đang chờ của \"" + step.PrinterName + "\", kể cả của người khác? Không hoàn tác được.", true)) return;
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
                    res = await RunExclusiveAsync("Đang thêm máy in...", () => AddSharedPrinter(target));
                    break;
                case SymptomFix.ResumePrinter:
                    res = await RunExclusiveAsync("Đang cho in tiếp...", () => _spoolerService.ResumePrinter(step.PrinterName));
                    break;
                case SymptomFix.CleanDisk:
                    try { Process.Start("cleanmgr.exe"); }
                    catch (System.ComponentModel.Win32Exception) { Process.Start("explorer.exe", "shell:MyComputerFolder"); } // Windows Server has no Disk Cleanup.
                    return;
                case SymptomFix.SetDefaultPrinter:
                    res = await RunExclusiveAsync("Đang đổi máy in mặc định...", () => _desktopUser.SetDefaultPrinter(step.PrinterName));
                    break;
                case SymptomFix.DisableAdvancedPrinting:
                    if (!Confirm("Tắt in nâng cao cho \"" + step.PrinterName + "\"?\n\nIn kiểu sách, đổi thứ tự trang có thể không dùng được. Muốn bật lại: Printer properties, tab Advanced, Enable advanced printing features.")) return;
                    res = await RunExclusiveAsync("Đang tắt in nâng cao...", () => _spoolerService.DisableAdvancedPrinting(step.PrinterName));
                    break;
                case SymptomFix.SwitchDriver:
                    if (!Confirm("Đổi driver của \"" + step.PrinterName + "\" sang \"" + step.DriverName + "\"?\n\nCài đặt in như khổ giấy, khay giấy của máy in này sẽ về mặc định.")) return;
                    res = await RunExclusiveAsync("Đang đổi driver...", () => _spoolerService.SwitchDriver(step.PrinterName, step.DriverName));
                    break;
                case SymptomFix.RepairSpoolerDependencies:
                    if (!Confirm(step.Finding + "\n\nApp sẽ bỏ dịch vụ đó khỏi danh sách phụ thuộc của Print Spooler rồi bật lại. Tiếp tục?")) return;
                    res = await RunExclusiveAsync("Đang sửa Print Spooler...", SpoolerCrashService.RemoveBrokenDependencies);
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

        /// <summary>For a step that loses data or lowers security, the Enter key answers no.</summary>
        private static bool Confirm(string question, bool isRisky = false)
        {
            return MessageBox.Show(question, "Xác nhận", MessageBoxButton.YesNo, isRisky ? MessageBoxImage.Warning : MessageBoxImage.Question,
                isRisky ? MessageBoxResult.No : MessageBoxResult.Yes) == MessageBoxResult.Yes;
        }
        #endregion

        #region Moved hosts
        public ObservableCollection<AddressRow<RelocationItem>> RelocationItems { get; private set; }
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
                    var kind = printer.Kind == PrinterAddressKind.TcpIp ? PickerKind.NetworkPrinter : PickerKind.Host;
                    RelocationItems.Add(new AddressRow<RelocationItem>(item, NewPicker(kind, item.NewAddress)));
                    if (item.Status != CheckStatus.Ok) Log("[HOST ĐỔI IP] " + item.PrinterName + ": " + item.Message);
                }
                int moved = RelocationItems.Count(i => i.Item.Status == CheckStatus.Error);
                StatusBanner = printers.Count == 0 ? "Máy này không có máy in mạng nào."
                    : moved > 0 ? "Có " + moved + " máy in đang trỏ sai địa chỉ và đã tìm được địa chỉ mới."
                    : RelocationItems.Any(i => i.Item.Status == CheckStatus.Warning) ? "Có máy in không liên lạc được, xem chi tiết từng dòng."
                    : "Mọi máy in mạng đều trỏ đúng địa chỉ.";
            }
            catch (Exception ex)
            {
                NotifyResult(OperationResult.Fail("Không kiểm tra được địa chỉ máy in: " + ex.Message));
            }
            finally { IsBusy = false; }
        }

        private async Task RepointPrinterAsync(AddressRow<RelocationItem> row)
        {
            if (IsBusy) return;
            var printer = row.Item.Printer;
            string address = row.Address.Text.Trim();
            if (address.Length == 0)
            {
                StatusBanner = "Hãy chọn hoặc nhập địa chỉ mới cho \"" + printer.PrinterName + "\".";
                return;
            }
            if (!Confirm("Trỏ \"" + printer.PrinterName + "\" từ " + printer.Address + " sang " + address + "?"
                + (printer.Kind == PrinterAddressKind.Smb ? "\n\nMáy in sẽ được kết nối lại nên các tùy chọn in riêng (khổ giấy, in hai mặt) trở về mặc định." : string.Empty))) return;

            var res = await RunExclusiveAsync("Đang trỏ lại máy in...", () => _relocation.Repoint(printer, address));
            if (res == null) return;
            if (res.Success)
            {
                await RefreshInstalledPrintersAsync();
                await CheckMovedHostsAsync();
                NotifyResult(res);
            }
            else if (res.Win32ErrorCode == 1326 || res.Win32ErrorCode == 5 || res.Win32ErrorCode == 86)
            {
                CredHost = address;
                Open(ClientTab.Credentials);
            }
        }
        #endregion

        #region Windows updates
        public ObservableCollection<InstalledUpdateItem> InstalledUpdates { get; private set; }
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
