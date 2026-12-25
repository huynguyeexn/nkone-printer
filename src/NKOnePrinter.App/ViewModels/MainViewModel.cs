using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using NKOnePrinter.App.Infrastructure;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;
using NKOnePrinter.Core.Services;

namespace NKOnePrinter.App.ViewModels
{
    public partial class MainViewModel : INotifyPropertyChanged, IDisposable
    {
        private readonly IRegistryProvider _registryProvider;
        private readonly RegistryBackupService _backupService;
        private readonly RegistryAuditService _registryAudit;
        private readonly CredentialService _credentialService;
        private readonly NetworkTraceService _networkTrace;
        private readonly DriverService _driverService;
        private readonly PrinterProvisionService _printerProvision;
        private readonly SpoolerService _spoolerService;
        private readonly SystemHealthService _healthService;
        private readonly CaptSpecialtyService _captService;
        private readonly P2PTraceHostService _p2pHost;
        private readonly P2PTraceClientService _p2pClient;
        private readonly ReportExportService _reportService;
        private readonly WsdPortMigrationService _wsdService;
        private readonly LanDiscoveryService _lanService;
        private readonly PrinterProfileService _profileService;
        private readonly UpdateService _updateService;
        private readonly ShareAccountService _shareAccountService;
        private readonly AccountLockoutService _lockoutService;
        private readonly LanSharingService _lanSharingService;
        private readonly WindowsToolsService _windowsToolsService;

        public event Action RequestShutdownForUpdate;

        private CancellationTokenSource _lanScanCts;
        private DispatcherTimer _spoolerPollTimer;

        public MainViewModel()
        {
            _registryProvider = new WindowsRegistryProvider();
            _backupService = new RegistryBackupService();
            _registryAudit = new RegistryAuditService(_registryProvider, _backupService);
            _credentialService = new CredentialService();
            _networkTrace = new NetworkTraceService(_registryAudit, _credentialService);
            _driverService = new DriverService();
            _printerProvision = new PrinterProvisionService(_registryAudit);
            _spoolerService = new SpoolerService();
            _healthService = new SystemHealthService();
            _captService = new CaptSpecialtyService();
            _p2pHost = new P2PTraceHostService(_registryProvider, _spoolerService, _healthService);
            _p2pClient = new P2PTraceClientService(_registryProvider);
            _reportService = new ReportExportService();
            _wsdService = new WsdPortMigrationService();
            _lanService = new LanDiscoveryService();
            _profileService = new PrinterProfileService(_driverService, _printerProvision);
            _updateService = new UpdateService();
            _shareAccountService = new ShareAccountService(_registryProvider);
            _lockoutService = new AccountLockoutService();
            _lanSharingService = new LanSharingService();
            _windowsToolsService = new WindowsToolsService();

            TraceSteps = new ObservableCollection<TraceStepResult>();
            RegistryChecks = new ObservableCollection<RegistryCheckItem>();
            Backups = new ObservableCollection<BackupRecord>();
            Credentials = new ObservableCollection<CredentialInfo>();
            InstalledDrivers = new ObservableCollection<DriverInfoModel>();
            DriverCatalog = new ObservableCollection<DriverCatalogEntry>();
            InfModels = new ObservableCollection<InfDriverModelEntry>();
            PrintJobs = new ObservableCollection<PrintJobInfoModel>();
            CoreServices = new ObservableCollection<ServiceStatusModel>();
            PrintEvents = new ObservableCollection<EventLogEntryModel>();
            P2PComparisons = new ObservableCollection<P2PComparisonItem>();
            HostSharedPrinters = new ObservableCollection<PrinterInfoModel>();
            WsdPrinters = new ObservableCollection<AddressRow<WsdPrinterItem>>();
            DiscoveredDevices = new ObservableCollection<LanDiscoveredDevice>();
            OfficeProfiles = new ObservableCollection<PrinterProfileEntry>();
            AvailablePrinterPaths = new ObservableCollection<string>();
            ActionLogs = new ObservableCollection<string>();
            WindowsTools = new ObservableCollection<WindowsToolItem>(_windowsToolsService.ListAvailableTools());
            MachineIdentityText = Environment.MachineName + " — SID: " + (MachineSidService.GetMachineSid() ?? "(không đọc được)");

            TargetUncPath = string.Empty;
            CredUser = CredentialService.Guest;
            ExportShareUser = CredentialService.Guest;
            TcpPortNumber = 9100;
            P2PPort = 19100;
            HostPinDisplay = "(chưa bật)";
            LanSubnetPrefix = LanDiscoveryService.DetectLocalSubnetPrefix();
            ProfileFilePath = PrinterProfileService.DefaultProfilePath;
            ActiveCommandText = "Không có lệnh nào đang chạy";
            MinimizeToTrayOnClose = true;
            StatusBanner = "Sẵn sàng — NKOne Printer Doctor " + UpdateService.DisplayVersion;

            AppLogBus.LogEmitted += OnBusLogEmitted;
            AppLogBus.ActiveCommandChanged += OnActiveCommandChanged;

            InitCommands();
            InitSharePathPickers();
            InitNavigation();
            InitFeatures();
            RefreshInitialData();
            StartSpoolerMonitorTimer();
        }

        #region Collections
        public ObservableCollection<TraceStepResult> TraceSteps { get; private set; }
        public ObservableCollection<RegistryCheckItem> RegistryChecks { get; private set; }
        public ObservableCollection<BackupRecord> Backups { get; private set; }
        public ObservableCollection<CredentialInfo> Credentials { get; private set; }
        public ObservableCollection<DriverInfoModel> InstalledDrivers { get; private set; }
        public ObservableCollection<DriverCatalogEntry> DriverCatalog { get; private set; }
        public ObservableCollection<InfDriverModelEntry> InfModels { get; private set; }
        public ObservableCollection<PrintJobInfoModel> PrintJobs { get; private set; }
        public ObservableCollection<ServiceStatusModel> CoreServices { get; private set; }
        public ObservableCollection<EventLogEntryModel> PrintEvents { get; private set; }
        public ObservableCollection<P2PComparisonItem> P2PComparisons { get; private set; }
        public ObservableCollection<PrinterInfoModel> HostSharedPrinters { get; private set; }
        public ObservableCollection<AddressRow<WsdPrinterItem>> WsdPrinters { get; private set; }
        public ObservableCollection<LanDiscoveredDevice> DiscoveredDevices { get; private set; }
        public ObservableCollection<PrinterProfileEntry> OfficeProfiles { get; private set; }
        public ObservableCollection<string> AvailablePrinterPaths { get; private set; }
        public ObservableCollection<string> ActionLogs { get; private set; }
        public ObservableCollection<WindowsToolItem> WindowsTools { get; private set; }
        public string MachineIdentityText { get; private set; }
        public string WindowTitle
        {
            get { return "NKOne Printer Doctor " + UpdateService.DisplayVersion + " — Chẩn Đoán & Sửa Lỗi Máy In Share LAN"; }
        }
        #endregion

        #region Bound Properties
        private bool _isBusy;
        public bool IsBusy { get { return _isBusy; } set { _isBusy = value; OnPropertyChanged(); } }

        private string _statusBanner;
        public string StatusBanner { get { return _statusBanner; } set { _statusBanner = value; OnPropertyChanged(); } }

        private string _activeCommandText;
        public string ActiveCommandText { get { return _activeCommandText; } set { _activeCommandText = value; OnPropertyChanged(); } }

        private bool _isCommandRunning;
        public bool IsCommandRunning { get { return _isCommandRunning; } set { _isCommandRunning = value; OnPropertyChanged(); } }

        private bool _isLogPanelExpanded;
        public bool IsLogPanelExpanded
        {
            get { return _isLogPanelExpanded; }
            set
            {
                _isLogPanelExpanded = value;
                OnPropertyChanged();
                OnPropertyChanged("LogToggleButtonText");
            }
        }

        public string LogToggleButtonText
        {
            get { return IsLogPanelExpanded ? "Ẩn nhật ký lệnh" : "Hiện nhật ký lệnh"; }
        }

        private bool _minimizeToTrayOnClose;
        public bool MinimizeToTrayOnClose
        {
            get { return _minimizeToTrayOnClose; }
            set { _minimizeToTrayOnClose = value; OnPropertyChanged(); }
        }

        // Error Code Quick Search
        private string _errorSearchQuery;
        public string ErrorSearchQuery { get { return _errorSearchQuery; } set { _errorSearchQuery = value; OnPropertyChanged(); } }

        private string _targetUncPath;
        public string TargetUncPath { get { return _targetUncPath; } set { _targetUncPath = value; OnPropertyChanged(); OnPropertyChanged("PrinterPlaceText"); SyncTracePath(); } }

        private ErrorCodeInfo _errorResult;
        public ErrorCodeInfo ErrorResult { get { return _errorResult; } set { _errorResult = value; OnPropertyChanged(); OnPropertyChanged("CanFixError"); OnPropertyChanged("ErrorFixText"); OnPropertyChanged("IsErrorFixRisky"); OnPropertyChanged("IsErrorFixSafe"); } }
        public bool CanFixError { get { return ErrorResult != null && ErrorResult.FixText.Length > 0; } }
        public string ErrorFixText { get { return CanFixError ? ErrorResult.FixText : string.Empty; } }
        public bool IsErrorFixRisky { get { return CanFixError && FixPresetCatalog.Get(ErrorResult.RecommendedPreset).WeakensSecurity; } }
        public bool IsErrorFixSafe { get { return CanFixError && !IsErrorFixRisky; } }
        public IReadOnlyList<ErrorCodeInfo> KnownErrors { get { return ErrorCodeCatalog.All; } }
        private ErrorCodeInfo _chosenError;
        /// <summary>The code picked from the list. Picking one looks it up right away.</summary>
        public ErrorCodeInfo ChosenError
        {
            get { return _chosenError; }
            set
            {
                _chosenError = value;
                OnPropertyChanged();
                if (value == null) return;
                ErrorSearchQuery = value.HexCode;
                SearchErrorCode();
            }
        }

        private string _errorSearchText;
        public string ErrorSearchText { get { return _errorSearchText; } set { _errorSearchText = value; OnPropertyChanged(); } }

        // Credentials
        public string CredHost { get { return CredHostPicker.Text; } set { CredHostPicker.Text = value; } }
        private string _credUser;
        public string CredUser { get { return _credUser; } set { _credUser = value; OnPropertyChanged(); } }
        private string _credPassword;
        public string CredPassword { get { return _credPassword; } set { _credPassword = value; OnPropertyChanged(); } }

        // Drivers & INF
        private string _customDriverCatalogPath;
        public string CustomDriverCatalogPath { get { return _customDriverCatalogPath; } set { _customDriverCatalogPath = value; OnPropertyChanged(); } }
        private string _selectedInfPath;
        public string SelectedInfPath { get { return _selectedInfPath; } set { _selectedInfPath = value; OnPropertyChanged(); } }
        private DriverCatalogEntry _selectedCatalogEntry;
        public DriverCatalogEntry SelectedCatalogEntry
        {
            get { return _selectedCatalogEntry; }
            set
            {
                _selectedCatalogEntry = value;
                OnPropertyChanged();
                if (value != null)
                {
                    SelectedInfPath = value.InfPath;
                    ParseCurrentInf();
                }
            }
        }
        private InfDriverModelEntry _selectedInfModel;
        public InfDriverModelEntry SelectedInfModel { get { return _selectedInfModel; } set { _selectedInfModel = value; OnPropertyChanged(); } }

        // Manual Add Printer & WSD Migration
        public SharePathPickerViewModel SmbPathPicker { get; private set; }
        public SharePathPickerViewModel LocalPortPathPicker { get; private set; }
        private string _localPortPrinterName;
        public string LocalPortPrinterName { get { return _localPortPrinterName; } set { _localPortPrinterName = value; OnPropertyChanged(); } }
        private string _tcpPrinterName;
        public string TcpPrinterName { get { return _tcpPrinterName; } set { _tcpPrinterName = value; OnPropertyChanged(); } }
        public string TcpIpAddress { get { return TcpIpPicker.Text; } set { TcpIpPicker.Text = value; } }
        private int _tcpPortNumber;
        public int TcpPortNumber { get { return _tcpPortNumber; } set { _tcpPortNumber = value; OnPropertyChanged(); } }
        private DriverInfoModel _selectedDriverForAdd;
        public DriverInfoModel SelectedDriverForAdd { get { return _selectedDriverForAdd; } set { _selectedDriverForAdd = value; OnPropertyChanged(); OnPropertyChanged("LocalPortNames"); OnPropertyChanged("TcpNames"); } }

        // Spooler & System Health & CAPT
        private string _spoolerSummary;
        public string SpoolerSummary { get { return _spoolerSummary; } set { _spoolerSummary = value; OnPropertyChanged(); } }
        private string _spoolerHeaderStatusText;
        public string SpoolerHeaderStatusText { get { return _spoolerHeaderStatusText; } set { _spoolerHeaderStatusText = value; OnPropertyChanged(); } }
        private CheckStatus _spoolerHeaderHealth;
        public CheckStatus SpoolerHeaderHealth { get { return _spoolerHeaderHealth; } set { _spoolerHeaderHealth = value; OnPropertyChanged(); } }
        private string _spoolerHeaderTooltip;
        public string SpoolerHeaderTooltip { get { return _spoolerHeaderTooltip; } set { _spoolerHeaderTooltip = value; OnPropertyChanged(); } }
        private bool _clearDriverCacheOnReset;
        public bool ClearDriverCacheOnReset { get { return _clearDriverCacheOnReset; } set { _clearDriverCacheOnReset = value; OnPropertyChanged(); } }
        private string _systemHealthSummary;
        public string SystemHealthSummary { get { return _systemHealthSummary; } set { _systemHealthSummary = value; OnPropertyChanged(); } }
        private string _captAdviceText;
        public string CaptAdviceText { get { return _captAdviceText; } set { _captAdviceText = value; OnPropertyChanged(); } }

        // P2P Host / Client
        private int _p2pPort;
        public int P2PPort { get { return _p2pPort; } set { _p2pPort = value; OnPropertyChanged(); } }
        private string _hostPinDisplay;
        public string HostPinDisplay { get { return _hostPinDisplay; } set { _hostPinDisplay = value; OnPropertyChanged(); } }
        private bool _isHostListenerRunning;
        public bool IsHostListenerRunning { get { return _isHostListenerRunning; } set { _isHostListenerRunning = value; OnPropertyChanged(); } }
        public string P2PTargetHost { get { return P2PHostPicker.Text; } set { P2PHostPicker.Text = value; } }
        private string _p2pTargetPin;
        public string P2PTargetPin { get { return _p2pTargetPin; } set { _p2pTargetPin = value; OnPropertyChanged(); } }

        // Share account & workgroup sharing
        public event Action SharePasswordCleared;
        private string _newShareUser;
        public string NewShareUser { get { return _newShareUser; } set { _newShareUser = value; OnPropertyChanged(); } }
        public string NewSharePassword { get; set; }
        private string _lockoutPolicyText;
        public string LockoutPolicyText { get { return _lockoutPolicyText; } set { _lockoutPolicyText = value; OnPropertyChanged(); } }
        private bool _isPasswordSharingOff;
        public bool IsPasswordSharingOff { get { return _isPasswordSharingOff; } set { _isPasswordSharingOff = value; OnPropertyChanged(); } }
        private string _passwordSharingText;
        public string PasswordSharingText { get { return _passwordSharingText; } set { _passwordSharingText = value; OnPropertyChanged(); } }

        private bool _isBlankPasswordAllowed;
        public bool IsBlankPasswordAllowed { get { return _isBlankPasswordAllowed; } set { _isBlankPasswordAllowed = value; OnPropertyChanged(); } }
        private string _blankPasswordText;
        public string BlankPasswordText { get { return _blankPasswordText; } set { _blankPasswordText = value; OnPropertyChanged(); } }

        // LAN Discovery & Office Profiles
        private string _lanSubnetPrefix;
        public string LanSubnetPrefix { get { return _lanSubnetPrefix; } set { _lanSubnetPrefix = value; OnPropertyChanged(); } }
        private string _lanScanProgressText;
        public string LanScanProgressText { get { return _lanScanProgressText; } set { _lanScanProgressText = value; OnPropertyChanged(); } }
        private string _profileFilePath;
        public string ProfileFilePath { get { return _profileFilePath; } set { _profileFilePath = value; OnPropertyChanged(); } }
        #endregion

        #region Commands
        public ICommand SearchErrorCodeCommand { get; private set; }
        public ICommand RunFullTraceCommand { get; private set; }
        public ICommand SendTestPrintTraceCommand { get; private set; }
        public ICommand AddTracedPrinterCommand { get; private set; }
        public ICommand FixErrorCodeCommand { get; private set; }

        public ICommand RefreshRegistryCommand { get; private set; }
        public ICommand ApplyPresetCommand { get; private set; }
        public ICommand CreateManualBackupCommand { get; private set; }
        public ICommand RestoreBackupCommand { get; private set; }

        public ICommand RefreshCredentialsCommand { get; private set; }
        public ICommand SaveCredentialCommand { get; private set; }
        public ICommand DeleteCredentialCommand { get; private set; }
        public ICommand TestSmbLoginCommand { get; private set; }

        public ICommand RefreshDriversCommand { get; private set; }
        public ICommand BrowseInfCommand { get; private set; }
        public ICommand ScanCatalogCommand { get; private set; }
        public ICommand BrowseCatalogCommand { get; private set; }
        public ICommand InstallDriverCommand { get; private set; }
        public ICommand ForceRemoveDriverCommand { get; private set; }

        public ICommand AddSmbPrinterCommand { get; private set; }
        public ICommand AddLocalPortPrinterCommand { get; private set; }
        public ICommand AddTcpIpPrinterCommand { get; private set; }
        public ICommand RefreshWsdPrintersCommand { get; private set; }
        public ICommand MigrateWsdToTcpIpCommand { get; private set; }

        public ICommand RefreshSpoolerAndHealthCommand { get; private set; }
        public ICommand CancelJobCommand { get; private set; }
        public ICommand RestartSpoolerCommand { get; private set; }
        public ICommand ResetSpoolerCommand { get; private set; }
        public ICommand RestartCaptCommand { get; private set; }
        public ICommand RunSfcCommand { get; private set; }

        public ICommand ToggleHostListenerCommand { get; private set; }
        public ICommand ConnectP2PClientCommand { get; private set; }
        public ICommand ExportReportCommand { get; private set; }

        public ICommand ScanLanCommand { get; private set; }
        public ICommand UseDiscoveredDeviceCommand { get; private set; }
        public ICommand LoadProfilesCommand { get; private set; }
        public ICommand BrowseProfilesCommand { get; private set; }
        public ICommand CreateSampleProfilesCommand { get; private set; }
        public ICommand InstallSelectedProfilesCommand { get; private set; }
        public ICommand ClearLogsCommand { get; private set; }
        public ICommand CopyLogsCommand { get; private set; }
        public ICommand OpenLogFolderCommand { get; private set; }
        public ICommand ToggleLogPanelCommand { get; private set; }
        public ICommand CheckForUpdatesCommand { get; private set; }
        public ICommand OpenWindowsToolCommand { get; private set; }
        public ICommand FixScanServiceCommand { get; private set; }
        public ICommand CopyMachineIdentityCommand { get; private set; }
        public ICommand CreateShareUserCommand { get; private set; }
        public ICommand DisableLockoutCommand { get; private set; }
        public ICommand UndoLockoutCommand { get; private set; }
        public ICommand UnlockAccountsCommand { get; private set; }
        public ICommand FixWorkgroupCommand { get; private set; }
        public ICommand EnableNetbiosCommand { get; private set; }
        public ICommand UndoNetbiosCommand { get; private set; }
        public ICommand DisablePasswordSharingCommand { get; private set; }
        public ICommand EnablePasswordSharingCommand { get; private set; }
        public ICommand AllowBlankPasswordCommand { get; private set; }
        public ICommand BlockBlankPasswordCommand { get; private set; }
        #endregion

        private void InitCommands()
        {
            SearchErrorCodeCommand = new RelayCommand(SearchErrorCode);
            RunFullTraceCommand = new RelayCommand(async () => await RunFullTraceAsync());
            SendTestPrintTraceCommand = new RelayCommand(async () => await SendTestPrintAndTraceAsync());
            AddTracedPrinterCommand = new RelayCommand(async path =>
            {
                var res = await RunExclusiveAsync("Đang thêm máy in...", () => AddSharedPrinter((string)path));
                if (res == null || !res.Success) return;
                RefreshAvailablePrinterPaths();
                await RunFullTraceAsync();
            });
            FixErrorCodeCommand = new RelayCommand(() =>
            {
                if (!CanFixError) return;
                switch (ErrorResult.Guide)
                {
                    case ErrorGuide.AddViaLocalPort:
                        SelectedAddMode = (int)AddMode.Manual;
                        SelectedManualKind = (int)ManualKind.LocalPort;
                        Open(ClientTab.AddPrinter);
                        break;
                    case ErrorGuide.InstallDriver:
                        Open(QueueTab.Driver);
                        break;
                    default:
                        ConfirmAndApplyPreset(ErrorResult.RecommendedPreset);
                        break;
                }
            });

            RefreshRegistryCommand = new RelayCommand(RefreshRegistry);
            ApplyPresetCommand = new RelayCommand(preset => ConfirmAndApplyPreset((FixPresetId)preset));
            CreateManualBackupCommand = new RelayCommand(() =>
            {
                var rec = _backupService.CreateBackup("Backup thủ công");
                NotifyResult(OperationResult.Ok("Đã tạo backup Registry: " + rec.FilePath));
                RefreshBackups();
            });
            RestoreBackupCommand = new RelayCommand(param =>
            {
                var backup = (BackupRecord)param;
                string origin = backup.IsFromUnknownMachine
                    ? "\n\nBản này do phiên bản cũ tạo và không ghi tên máy. Nếu app từng chạy từ USB trên máy khác thì đây có thể là Registry của máy đó. Chỉ tiếp tục khi chắc chắn bản này của máy này."
                    : string.Empty;
                if (!Confirm("Đưa các khóa Registry của máy in về lúc " + backup.Timestamp.ToString("dd/MM/yyyy HH:mm:ss") + "? Mọi thay đổi sau lúc đó sẽ mất." + origin, true)) return;
                NotifyResult(_backupService.RestoreBackup(backup));
                RefreshRegistry();
            });

            RefreshCredentialsCommand = new RelayCommand(RefreshCredentials);
            SaveCredentialCommand = new RelayCommand(() =>
            {
                var login = _credentialService.TestSmbLogin(CredHost, CredUser, CredPassword);
                if (OfferGuestAccess(login)) login = _credentialService.TestSmbLogin(CredHost, CredUser, CredPassword);
                NotifyResult(login);
                if (!login.Success && !Confirm("Chưa đăng nhập được vào Host:\n" + login.Message + "\n\nVẫn lưu tài khoản này?", true)) return;
                NotifyResult(_credentialService.SaveCredential(CredHost, CredUser, CredPassword));
                RefreshCredentials();
            });
            DeleteCredentialCommand = new RelayCommand(param =>
            {
                string target = ((CredentialInfo)param).TargetName;
                if (!Confirm("Xóa tài khoản đã lưu cho \"" + target + "\"? Windows sẽ hỏi lại mật khẩu khi vào máy đó.", true)) return;
                NotifyResult(_credentialService.DeleteCredential(target));
                RefreshCredentials();
            });
            TestSmbLoginCommand = new RelayCommand(() => NotifyResult(_credentialService.TestSmbLogin(CredHost, CredUser, CredPassword)));

            RefreshDriversCommand = new RelayCommand(RefreshDrivers);
            BrowseInfCommand = new RelayCommand(BrowseInfFile);
            ScanCatalogCommand = new RelayCommand(RefreshDriverCatalog);
            BrowseCatalogCommand = new RelayCommand(BrowseDriverCatalog);
            InstallDriverCommand = new RelayCommand(async () => await InstallSelectedDriverAsync());
            ForceRemoveDriverCommand = new RelayCommand(async driver => await ForceRemoveDriverAsync((DriverInfoModel)driver));

            AddSmbPrinterCommand = new RelayCommand(async () =>
            {
                string path = SmbPathPicker.Text.Trim();
                await RunExclusiveAsync("Đang thêm máy in...", () => AddSharedPrinter(path));
            });
            AddLocalPortPrinterCommand = new RelayCommand(() =>
            {
                string drv = SelectedDriverForAdd != null ? SelectedDriverForAdd.Name : string.Empty;
                NotifyResult(_printerProvision.AddLocalPortSharePrinter(LocalPortPrinterName, LocalPortPathPicker.Text.Trim(), drv));
            });
            AddTcpIpPrinterCommand = new RelayCommand(() =>
            {
                string drv = SelectedDriverForAdd != null ? SelectedDriverForAdd.Name : string.Empty;
                NotifyResult(_printerProvision.AddTcpIpPrinter(TcpPrinterName, TcpIpAddress, TcpPortNumber, drv));
            });
            RefreshWsdPrintersCommand = new RelayCommand(RefreshWsdPrinters);
            MigrateWsdToTcpIpCommand = new RelayCommand(param =>
            {
                var row = (AddressRow<WsdPrinterItem>)param;
                NotifyResult(_wsdService.MigrateWsdPrinterToTcpIp(row.Item.PrinterName, row.Address.Text.Trim(), 9100));
                RefreshWsdPrinters();
            });

            RefreshSpoolerAndHealthCommand = new RelayCommand(RefreshSpoolerAndHealth);
            CancelJobCommand = new RelayCommand(param =>
            {
                var job = (PrintJobInfoModel)param;
                NotifyResult(_spoolerService.CancelJob(job.PrinterName, job.JobId));
                RefreshSpoolerAndHealth();
            });
            RestartSpoolerCommand = new RelayCommand(() =>
            {
                NotifyResult(_spoolerService.RestartSpooler());
                RefreshSpoolerAndHealth();
            });
            ResetSpoolerCommand = new RelayCommand(() =>
            {
                if (!Confirm("Xóa TẤT CẢ lệnh in đang chờ của mọi máy in trên máy này" + (ClearDriverCacheOnReset ? ", kèm file driver x64 đã lưu (có thể phải cài lại driver)" : string.Empty)
                    + "? Không hoàn tác được.", true)) return;
                NotifyResult(_spoolerService.ResetSpoolerAndClearQueue(ClearDriverCacheOnReset));
                RefreshSpoolerAndHealth();
            });
            RestartCaptCommand = new RelayCommand(() => NotifyResult(_captService.RestartCaptStatusMonitorProcesses()));
            RunSfcCommand = new RelayCommand(async () => await RunSfcScanAsync());

            ToggleHostListenerCommand = new RelayCommand(ToggleHostListener);
            ConnectP2PClientCommand = new RelayCommand(async () => await ConnectP2PAsync());
            ExportReportCommand = new RelayCommand(ExportReport);

            ScanLanCommand = new RelayCommand(async () => await ScanLanAsync());
            UseDiscoveredDeviceCommand = new RelayCommand(device => UseDiscoveredDevice((LanDiscoveredDevice)device));
            LoadProfilesCommand = new RelayCommand(LoadOfficeProfiles);
            BrowseProfilesCommand = new RelayCommand(BrowseProfiles);
            CreateSampleProfilesCommand = new RelayCommand(() =>
            {
                if (_profileService.HasProfiles(ProfileFilePath) &&
                    !Confirm("Đã có danh sách máy in ở:\n" + ProfileFilePath + "\n\nThay bằng danh sách mẫu? App giữ bản đang có thành một file khác cùng thư mục.", true)) return;
                NotifyResult(_profileService.ReplaceWithSample(ProfileFilePath));
                LoadOfficeProfiles();
            });
            InstallSelectedProfilesCommand = new RelayCommand(async () => await InstallSelectedProfilesAsync());
            ClearLogsCommand = new RelayCommand(() =>
            {
                ActionLogs.Clear();
                StatusBanner = "Đã xóa nhật ký lệnh.";
            });
            CopyLogsCommand = new RelayCommand(() =>
            {
                if (ActionLogs.Count == 0) return;
                Clipboard.SetText(string.Join(Environment.NewLine, ActionLogs));
                StatusBanner = string.Format("Đã copy {0} dòng log vào Clipboard.", ActionLogs.Count);
            });
            OpenLogFolderCommand = new RelayCommand(() => System.Diagnostics.Process.Start("explorer.exe", "\"" + FileLog.Default.Folder + "\""));
            ToggleLogPanelCommand = new RelayCommand(() =>
            {
                IsLogPanelExpanded = !IsLogPanelExpanded;
            });
            CheckForUpdatesCommand = new RelayCommand(async () => await CheckForUpdatesAsync(isManual: true));

            OpenWindowsToolCommand = new RelayCommand(tool => NotifyResult(_windowsToolsService.Open(tool as WindowsToolItem)));
            FixScanServiceCommand = new RelayCommand(async () =>
            {
                await RunExclusiveAsync("Đang bật dịch vụ Scan (WIA)...", _healthService.FixScanService);
                RefreshSpoolerAndHealth();
            });
            CopyMachineIdentityCommand = new RelayCommand(() =>
            {
                Clipboard.SetText(MachineIdentityText);
                StatusBanner = "Đã copy tên máy và SID vào Clipboard.";
            });
            CreateShareUserCommand = new RelayCommand(async () => await CreateShareUserAsync());
            DisableLockoutCommand = new RelayCommand(async () => await DisableLockoutAsync());
            UndoLockoutCommand = new RelayCommand(async () =>
            {
                await RunExclusiveAsync("Đang hoàn tác chính sách khóa tài khoản...", _lockoutService.UndoLockout);
                RefreshLockoutPolicy();
            });
            UnlockAccountsCommand = new RelayCommand(async () =>
            {
                await RunExclusiveAsync("Đang mở khóa tài khoản...", _lockoutService.UnlockAccounts);
                RefreshShareAccounts();
            });
            FixWorkgroupCommand = new RelayCommand(async () =>
                await RunExclusiveAsync("Đang bật các dịch vụ tìm máy trong WORKGROUP...", _lanSharingService.FixWorkgroupVisibility));
            EnableNetbiosCommand = new RelayCommand(async () => await EnableNetbiosAsync());
            UndoNetbiosCommand = new RelayCommand(async () =>
                await RunExclusiveAsync("Đang hoàn tác NetBIOS...", _lanSharingService.UndoNetbios));
            DisablePasswordSharingCommand = new RelayCommand(async () => await DisablePasswordSharingAsync());
            EnablePasswordSharingCommand = new RelayCommand(async () =>
            {
                await RunExclusiveAsync("Đang bật lại yêu cầu mật khẩu...", () => _lanSharingService.SetPasswordRequired(true));
                RefreshPasswordSharingState();
            });
            AllowBlankPasswordCommand = new RelayCommand(async () =>
            {
                if (!Confirm(BlankPasswordRisk + "\n\nBạn vẫn muốn cho phép?", true)) return;
                await RunExclusiveAsync("Đang cho phép tài khoản không mật khẩu...", () => _shareAccountService.SetBlankPasswordAllowed(true));
                RefreshBlankPasswordState();
            });
            BlockBlankPasswordCommand = new RelayCommand(async () =>
            {
                await RunExclusiveAsync("Đang chặn tài khoản không mật khẩu...", () => _shareAccountService.SetBlankPasswordAllowed(false));
                RefreshBlankPasswordState();
            });
        }

        private void RefreshInitialData()
        {
            RefreshRegistry();
            RefreshBackups();
            RefreshCredentials();
            RefreshDrivers();
            RefreshDriverCatalog();
            RefreshSpoolerAndHealth();
            RefreshWsdPrinters();
            RefreshPasswordSharingState();
            RefreshBlankPasswordState();
            RefreshLockoutPolicy();
            LoadOfficeProfiles();
            RefreshAvailablePrinterPaths();
            RefreshSharedPrinters();
            RefreshShareAccounts();
            RefreshPrinterShares();

            string host;
            string share;
            NetworkTraceService.ParseUncPrinterPath(TargetUncPath, out host, out share);
            CredHost = host;
            P2PTargetHost = host;
            SmbPathPicker.Text = TargetUncPath;
            LocalPortPathPicker.Text = TargetUncPath;
        }

        private void RefreshAvailablePrinterPaths()
        {
            var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> addIfNew = path =>
            {
                if (!string.IsNullOrWhiteSpace(path))
                {
                    string clean = path.Trim();
                    if (seen.Add(clean)) AvailablePrinterPaths.Add(clean);
                }
            };

            AvailablePrinterPaths.Clear();

            // 1. Installed local & network shared printers on this PC
            _installedPrinters = _spoolerService.ListLocalAndConnectedPrinters();
            foreach (var p in _installedPrinters)
            {
                addIfNew(p.Name);
                if (!string.IsNullOrWhiteSpace(p.PortName) && p.PortName.StartsWith(@"\\"))
                    addIfNew(p.PortName);
            }

            // 2. Loaded Office Profiles (printers.json)
            foreach (var prof in OfficeProfiles)
            {
                if (!string.IsNullOrWhiteSpace(prof.TargetPath))
                    addIfNew(prof.TargetPath);
            }

            // 3. Discovered LAN devices
            foreach (var dev in DiscoveredDevices)
            {
                if (!string.IsNullOrWhiteSpace(dev.SuggestedTargetPath))
                    addIfNew(dev.SuggestedTargetPath);
            }

            // 4. Current text if user typed a custom path
            addIfNew(TargetUncPath);
        }

        private void SearchErrorCode()
        {
            ErrorResult = string.IsNullOrWhiteSpace(ErrorSearchQuery) ? null : ErrorCodeCatalog.Search(ErrorSearchQuery);
            ErrorSearchText = ErrorResult != null ? string.Empty
                : string.IsNullOrWhiteSpace(ErrorSearchQuery) ? "Hãy nhập mã lỗi mà Windows báo."
                : "Không tìm thấy mã lỗi khớp với \"" + ErrorSearchQuery + "\".";
        }

        private async Task RunFullTraceAsync()
        {
            if (IsBusy) return;
            IsBusy = true;
            TraceSteps.Clear();
            string target = string.IsNullOrWhiteSpace(TargetUncPath) ? "máy này (chưa chọn Host)" : TargetUncPath.Trim();
            StatusBanner = "Đang kiểm tra 7 tầng tới " + target + "...";
            Log("Bắt đầu kiểm tra 7 tầng tới " + target);

            try
            {
                await _networkTrace.RunFullClientTraceAsync(TargetUncPath, step => Dispatch(() => TraceSteps.Add(step)));
                int errCount = TraceSteps.Count(s => s.Status == CheckStatus.Error);
                StatusBanner = errCount > 0
                    ? string.Format("Đã kiểm tra xong: có {0} tầng bị lỗi.", errCount)
                    : "Đã kiểm tra xong, không có tầng nào bị lỗi. " + TraceSteps.Last().Summary; // The last line can be below the fold.
                Log(StatusBanner);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task SendTestPrintAndTraceAsync()
        {
            if (IsBusy) return;
            IsBusy = true;
            StatusBanner = "Đang in trang thử và theo dõi lệnh in...";
            bool? paperOut = null;
            try
            {
                string target = (TargetUncPath ?? string.Empty).Trim();
                if (target.StartsWith(@"\\"))
                {
                    var installed = await Task.Run(() => NetworkTraceService.FindInstalled(target));
                    if (installed == null)
                    {
                        NotifyResult(OperationResult.Fail("Máy in này chưa được thêm vào máy này nên chưa in thử được. Bấm \"Chạy kiểm tra\", rồi \"Thêm máy in\"."));
                        return;
                    }
                    target = installed.Name;
                }
                if (target.Length == 0)
                {
                    NotifyResult(OperationResult.Fail("Hãy chọn máy in cần in thử ở ô phía trên."));
                    return;
                }
                paperOut = await PrintTestPageAsync(target, P2PTargetHost, P2PTargetPin);
            }
            finally
            {
                IsBusy = false;
            }
            if (paperOut == false) await FindWhyNoPaperAsync();
        }

        private void ConfirmAndApplyPreset(FixPresetId preset)
        {
            if (ConfirmPreset(preset)) ExecuteRegistryPreset(preset);
        }

        private void ExecuteRegistryPreset(FixPresetId preset)
        {
            var res = _registryAudit.ApplyPreset(preset, true);
            NotifyResult(res);
            if (res.Success)
            {
                Log(_spoolerService.RestartSpooler().Message);
            }
            RefreshRegistry();
            RefreshBackups();
        }

        private void RefreshRegistry()
        {
            RegistryChecks.Clear();
            foreach (var item in _registryAudit.AuditAll()) RegistryChecks.Add(item);
        }

        private void RefreshBackups()
        {
            Backups.Clear();
            foreach (var b in _backupService.ListBackups()) Backups.Add(b);
        }

        private void RefreshCredentials()
        {
            Credentials.Clear();
            foreach (var c in _credentialService.ListCredentials()) Credentials.Add(c);
            OnPropertyChanged("CredUsers");
            OnPropertyChanged("ConnectUsers");
        }

        private void RefreshDrivers()
        {
            InstalledDrivers.Clear();
            int err;
            foreach (var d in _driverService.ListInstalledDrivers(out err)) InstalledDrivers.Add(d);
            if (err != 0)
            {
                var info = ErrorCodeCatalog.Lookup(err);
                Log(string.Format("[CẢNH BÁO] Liệt kê Driver gặp lỗi {0}: {1}", info.HexCode, info.SummaryVi));
            }
            if (SelectedDriverForAdd == null && InstalledDrivers.Count > 0)
                SelectedDriverForAdd = InstalledDrivers[0];
        }

        private void RefreshDriverCatalog()
        {
            DriverCatalog.Clear();
            foreach (var entry in _driverService.ScanDriverCatalog(CustomDriverCatalogPath)) DriverCatalog.Add(entry);
        }

        private void BrowseDriverCatalog()
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Chọn thư mục chứa driver máy in", SelectedPath = CustomDriverCatalogPath, ShowNewFolderButton = false })
            {
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                CustomDriverCatalogPath = dlg.SelectedPath;
            }
            RefreshDriverCatalog();
        }

        private void BrowseProfiles()
        {
            var dlg = new OpenFileDialog { Title = "Chọn danh sách máy in của công ty", Filter = "Danh sách máy in (*.json)|*.json" };
            if (dlg.ShowDialog() != true) return;
            ProfileFilePath = dlg.FileName;
            LoadOfficeProfiles();
        }

        private void BrowseInfFile()
        {
            var dlg = new OpenFileDialog
            {
                Title = "Chọn file Driver máy in (.inf)",
                Filter = "Driver INF files (*.inf)|*.inf|All files (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                SelectedInfPath = dlg.FileName;
                ParseCurrentInf();
            }
        }

        private void ParseCurrentInf()
        {
            InfModels.Clear();
            var parsed = _driverService.ParseInf(SelectedInfPath);
            if (!parsed.Success)
            {
                StatusBanner = parsed.ErrorMessage;
                Log("[INF] " + parsed.ErrorMessage);
                return;
            }
            foreach (var m in parsed.Models) InfModels.Add(m);
            if (InfModels.Count > 0)
            {
                SelectedInfModel = InfModels[0];
                StatusBanner = string.Format("Đã đọc {0} model từ {1}.", InfModels.Count, Path.GetFileName(SelectedInfPath));
            }
        }

        private async Task InstallSelectedDriverAsync()
        {
            if (IsBusy) return;
            string model = SelectedInfModel != null ? SelectedInfModel.ModelName : string.Empty;
            IsBusy = true;
            StatusBanner = "Đang cài driver " + model + "...";
            try
            {
                var res = await _driverService.InstallDriverFromInfAsync(SelectedInfPath, model, line => Dispatch(() => Log("[DRV] " + line)));
                NotifyResult(res);
                RefreshDrivers();
            }
            finally { IsBusy = false; }
        }

        private async Task ForceRemoveDriverAsync(DriverInfoModel driver)
        {
            if (IsBusy) return;
            var confirm = MessageBox.Show(
                string.Format("Xác nhận Gỡ Driver cứng đầu:\n- Driver: {0}\n- Kiến trúc: {1}\n\nThao tác này sẽ gỡ các máy in cục bộ đang gắn với driver này và khởi động lại Print Spooler. Tiếp tục?",
                    driver.Name, driver.Environment),
                "Xác nhận Force Remove Driver",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes) return;

            IsBusy = true;
            try
            {
                var res = await _driverService.ForceRemoveDriverAsync(
                    driver.Name,
                    driver.Environment,
                    _spoolerService,
                    line => Dispatch(() => Log("[FORCE-DEL] " + line)));
                NotifyResult(res);
                RefreshDrivers();
            }
            finally { IsBusy = false; }
        }

        private void RefreshWsdPrinters()
        {
            WsdPrinters.Clear();
            foreach (var w in _wsdService.DetectWsdPrinters()) WsdPrinters.Add(new AddressRow<WsdPrinterItem>(w, NewPicker(PickerKind.NetworkPrinter, w.ResolvedIp)));
        }

        private void StartSpoolerMonitorTimer()
        {
            UpdateSpoolerHeaderMetrics();
            _spoolerPollTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            _spoolerPollTimer.Tick += async (s, e) => await UpdateSpoolerHeaderMetricsAsync();
            _spoolerPollTimer.Start();
        }

        private void UpdateSpoolerHeaderMetrics()
        {
            ApplySpoolerMetricsToHeader(_spoolerService.GetSpoolerMetrics());
        }

        private async Task UpdateSpoolerHeaderMetricsAsync()
        {
            var metrics = await Task.Run(() => _spoolerService.GetSpoolerMetrics());
            ApplySpoolerMetricsToHeader(metrics);
        }

        private void ApplySpoolerMetricsToHeader(ServiceStatusModel metrics)
        {
            if (metrics == null) return;
            bool running = metrics.Health == CheckStatus.Ok;
            SpoolerHeaderHealth = metrics.Health;
            SpoolerHeaderStatusText = running
                ? "Dịch vụ in: đang chạy"
                : "Dịch vụ in: " + metrics.Status;
            SpoolerHeaderTooltip = string.Format(
                "Print Spooler: {0} ({1}) | PID: {2} | RAM: {3} MB",
                metrics.Status, metrics.StartType, metrics.ProcessId, metrics.WorkingSetMb);
            SpoolerSummary = string.Format("Spooler: {0} ({1}) | PID: {2} | RAM: {3} MB",
                metrics.Status, metrics.StartType, metrics.ProcessId, metrics.WorkingSetMb);
        }

        private void RefreshSpoolerAndHealth()
        {
            UpdateSpoolerHeaderMetrics();

            PrintJobs.Clear();
            foreach (var job in _spoolerService.ListAllPrintJobs()) PrintJobs.Add(job);

            var health = _healthService.InspectSystemHealth();
            SystemHealthSummary = string.Format("localspl.dll: {0} | winprint.dll: {1} | Firewall 445: {2} | Firewall 135: {3}",
                health.LocalSplExists ? "OK" : "THIẾU",
                health.WinPrintExists ? "OK" : "THIẾU",
                FirewallService.Describe(health.FirewallSmb445Open),
                FirewallService.Describe(health.FirewallRpc135Open));

            CoreServices.Clear();
            foreach (var s in health.Services) CoreServices.Add(s);

            PrintEvents.Clear();
            foreach (var ev in health.PrintEvents) PrintEvents.Add(ev);

            var capt = _captService.InspectCaptEnvironment();
            CaptAdviceText = capt.Advice + (capt.RunningCaptProcesses.Count > 0
                ? " | Tiến trình đang chạy: " + string.Join(", ", capt.RunningCaptProcesses)
                : string.Empty);
        }

        private async Task RunSfcScanAsync()
        {
            if (IsBusy) return;
            IsBusy = true;
            StatusBanner = "Đang chạy sfc /scannow (có thể mất vài phút)...";
            Log("Bắt đầu chạy sfc /scannow...");
            try
            {
                var res = await _healthService.RunSfcScanNowAsync(line => Dispatch(() => Log("[SFC] " + line)));
                StatusBanner = res.ExitCode == 0 ? "sfc /scannow hoàn tất." : "sfc /scannow kết thúc với mã " + res.ExitCode;
                Log(StatusBanner);
            }
            finally { IsBusy = false; }
        }

        private void ToggleHostListener()
        {
            if (_p2pHost.IsRunning)
            {
                _p2pHost.Stop();
                IsHostListenerRunning = false;
                HostPinDisplay = "(chưa bật)";
                StatusBanner = "Đã đóng cổng so sánh.";
                Log(StatusBanner);
            }
            else
            {
                var res = _p2pHost.Start(P2PPort);
                IsHostListenerRunning = _p2pHost.IsRunning;
                HostPinDisplay = _p2pHost.IsRunning ? _p2pHost.Pin : "(Lỗi)";
                NotifyResult(res);

                if (_p2pHost.IsRunning)
                {
                    var snap = _p2pHost.CaptureHostSnapshot();
                    HostSharedPrinters.Clear();
                    foreach (var p in snap.SharedPrinters) HostSharedPrinters.Add(p);
                }
            }
        }

        private async Task ConnectP2PAsync()
        {
            if (IsBusy) return;
            IsBusy = true;
            P2PComparisons.Clear();
            try
            {
                var tuple = await _p2pClient.FetchHostSnapshotAsync(P2PTargetHost, P2PPort, P2PTargetPin);
                NotifyResult(tuple.Item1);
                if (tuple.Item1.Success && tuple.Item2 != null)
                {
                    var comparisons = await Task.Run(() => _p2pClient.CompareClientAndHost(tuple.Item2));
                    foreach (var cmp in comparisons) P2PComparisons.Add(cmp);
                    HostSharedPrinters.Clear();
                    foreach (var p in tuple.Item2.SharedPrinters) HostSharedPrinters.Add(p);
                }
            }
            finally { IsBusy = false; }
        }

        private async Task<OperationResult> RunExclusiveAsync(string busyText, Func<OperationResult> action)
        {
            if (IsBusy) return null;
            IsBusy = true;
            StatusBanner = busyText;
            try
            {
                var res = await Task.Run(action);
                NotifyResult(res);
                return res;
            }
            finally { IsBusy = false; }
        }

        private async Task CreateShareUserAsync()
        {
            string user = NewShareUser;
            string password = NewSharePassword;
            if (string.IsNullOrEmpty(password) && ShareAccountService.Validate(user, password, Environment.MachineName) == null &&
                !Confirm("Tạo tài khoản " + user.Trim() + " không có mật khẩu?\n\n" + BlankPasswordRisk, true)) return;
            var res = await RunExclusiveAsync("Đang tạo tài khoản share...", () => _shareAccountService.CreateShareUser(user, password));
            RefreshBlankPasswordState();
            if (res == null || !res.Success) return;

            NewShareUser = string.Empty;
            ClearSharePassword();
            RefreshShareAccounts();
            RefreshPrinterShares();
        }

        private async Task DisableLockoutAsync()
        {
            var confirm = MessageBox.Show(
                "CẢNH BÁO: sau khi tắt, Windows không còn chặn việc thử mật khẩu liên tục. Thay đổi áp dụng cho mọi tài khoản trên máy này, kể cả tài khoản quản trị, nên các tài khoản cần có mật khẩu mạnh.\n\n" +
                "Nếu chỉ cần cứu một tài khoản vừa bị khóa, hãy dùng nút \"Mở khóa ngay\".\n\n" +
                "App lưu cấu hình hiện tại để hoàn tác, đồng thời mở khóa các tài khoản đang bị khóa. Bạn muốn tắt?",
                "Tắt khóa tài khoản khi nhập sai mật khẩu", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes) return;
            await RunExclusiveAsync("Đang tắt khóa tài khoản...", _lockoutService.DisableLockout);
            RefreshLockoutPolicy();
            RefreshShareAccounts();
        }

        private void RefreshLockoutPolicy()
        {
            LockoutPolicyText = AccountLockoutService.Describe(_lockoutService.GetPolicy());
        }

        private async Task EnableNetbiosAsync()
        {
            var confirm = MessageBox.Show(
                "Chỉ nên bật NetBIOS khi máy trạm không tìm thấy máy chủ theo tên, hoặc mạng còn máy Windows đời cũ.\n\n" +
                "App sẽ lưu cấu hình hiện tại của từng card mạng để bạn hoàn tác được. Bật NetBIOS trên mọi card mạng đang dùng?",
                "Bật NetBIOS over TCP/IP", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;
            await RunExclusiveAsync("Đang bật NetBIOS over TCP/IP...", _lanSharingService.EnableNetbios);
        }

        private async Task DisablePasswordSharingAsync(string reason = null)
        {
            var confirm = MessageBox.Show(reason +
                "CẢNH BÁO: sau khi tắt, bất kỳ ai cùng mạng đều vào được các thư mục và máy in share cho Everyone trên máy này mà không cần mật khẩu.\n\n" +
                "Cách an toàn hơn là tạo tài khoản share riêng ở tab \"Tài khoản share\".\n\nBạn vẫn muốn tắt yêu cầu mật khẩu?",
                "Tắt Password Protected Sharing", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes) return;
            await RunExclusiveAsync("Đang tắt yêu cầu mật khẩu...", () => _lanSharingService.SetPasswordRequired(false));
            RefreshPasswordSharingState();
        }

        private void RefreshPasswordSharingState()
        {
            bool? required = _lanSharingService.IsPasswordRequired();
            IsPasswordSharingOff = required == false;
            PasswordSharingText = required == null ? "Không đọc được" : required.Value ? "Đang bật" : "Đang tắt";
        }

        private const string BlankPasswordRisk =
            "KÉM AN TOÀN HƠN: ai cùng mạng biết tên tài khoản là vào được các share của tài khoản đó. Windows áp dụng cho mọi tài khoản không mật khẩu trên máy này, kể cả tài khoản quản trị và Remote Desktop.\n\n" +
            "Chặn lại lúc nào cũng được ở tab \"Tài khoản share\".";

        private void RefreshBlankPasswordState()
        {
            IsBlankPasswordAllowed = _shareAccountService.IsBlankPasswordAllowed();
            BlankPasswordText = IsBlankPasswordAllowed ? "Cho phép" : "Đang chặn";
        }

        /// <summary>Fills in every place that needs the chosen device, and opens the form that adds it.</summary>
        private void UseDiscoveredDevice(LanDiscoveredDevice device)
        {
            string path = device.SuggestedTargetPath;
            CredHost = device.IpAddress;
            P2PTargetHost = device.IpAddress;
            SelectedAddMode = (int)AddMode.Manual;
            if (path.StartsWith(@"\\"))
            {
                TargetUncPath = path;
                SmbPathPicker.Text = path;
                LocalPortPathPicker.Text = path;
                SelectedManualKind = (int)ManualKind.Share;
                StatusBanner = path.TrimStart('\\').Contains("\\")
                    ? "Đã chọn " + path + ". Bấm \"Thêm máy in\" để kết nối."
                    : "Đã chọn máy " + path + ". Nhập thêm tên máy in share phía sau.";
            }
            else
            {
                TcpIpAddress = path;
                SelectedManualKind = (int)ManualKind.TcpIp;
                StatusBanner = "Đã chọn máy in " + path + ". Đặt tên, chọn driver rồi bấm \"Thêm máy in\".";
            }
        }

        private async Task ScanLanAsync()
        {
            if (IsBusy) return;
            IsBusy = true;
            DiscoveredDevices.Clear();
            _lanScanCts = new CancellationTokenSource();
            LanScanProgressText = "Đang quét dải " + LanSubnetPrefix + ".1-254...";
            Log(LanScanProgressText);

            try
            {
                await _lanService.ScanSubnetAsync(
                    LanSubnetPrefix,
                    dev => Dispatch(() => DiscoveredDevices.Insert(dev.IsThisComputer ? 0 : DiscoveredDevices.Count, dev)),
                    (done, total) => Dispatch(() => LanScanProgressText = string.Format("Đang quét: {0}/{1} IP ({2} thiết bị tìm thấy)", done, total, DiscoveredDevices.Count)),
                    _lanScanCts.Token);

                LanScanProgressText = string.Format("Quét hoàn tất: Tìm thấy {0} máy chủ Share / máy in IP.", DiscoveredDevices.Count);
                StatusBanner = LanScanProgressText;
                Log(LanScanProgressText);
                RefreshAvailablePrinterPaths();
            }
            finally { IsBusy = false; }
        }

        private void LoadOfficeProfiles()
        {
            OfficeProfiles.Clear();
            try
            {
                foreach (var p in _profileService.LoadProfiles(ProfileFilePath)) OfficeProfiles.Add(p);
            }
            catch (Exception ex)
            {
                Log("[PROFILE] Lỗi đọc printers.json: " + ex.Message);
            }
        }

        private async Task InstallSelectedProfilesAsync()
        {
            if (IsBusy) return;
            var selected = OfficeProfiles.Where(p => p.IsSelected).ToList();
            if (selected.Count == 0)
            {
                StatusBanner = "Vui lòng tick chọn ít nhất 1 máy in trong danh sách hồ sơ để cài đặt.";
                return;
            }

            IsBusy = true;
            try
            {
                int ok = 0;
                foreach (var entry in selected)
                {
                    StatusBanner = "Đang cài hồ sơ: " + entry.DisplayName + "...";
                    var res = await _profileService.InstallProfileEntryAsync(entry, ProfileFilePath, line => Dispatch(() => Log("[PROFILE] " + line)));
                    NotifyResult(res);
                    if (res.Success) ok++;
                }
                StatusBanner = string.Format("Hoàn tất cài hàng loạt: {0}/{1} máy in thành công.", ok, selected.Count);
            }
            finally { IsBusy = false; }
        }

        public async Task CheckForUpdatesAsync(bool isManual)
        {
            if (isManual)
            {
                StatusBanner = "Đang kiểm tra bản cập nhật mới từ GitHub...";
            }

            var check = await _updateService.CheckForUpdatesAsync();
            if (!check.Success)
            {
                if (isManual)
                {
                    StatusBanner = check.ErrorMessage;
                    MessageBox.Show(check.ErrorMessage, "Kiểm tra cập nhật", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                return;
            }

            if (!check.UpdateAvailable)
            {
                if (isManual)
                {
                    StatusBanner = string.Format("Bạn đang dùng phiên bản mới nhất (v{0}).", check.CurrentVersion);
                    MessageBox.Show(StatusBanner, "Kiểm tra cập nhật", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                return;
            }

            string prompt = string.Format(
                "Đã có phiên bản mới NKOne Printer Doctor v{0} (hiện tại: v{1}).\n\n" +
                "Bạn có muốn tự động tải về, ghi đè file .exe hiện tại và mở lại ứng dụng ngay không?",
                check.LatestVersion, check.CurrentVersion);

            var ans = MessageBox.Show(prompt, "Cập nhật phần mềm", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ans != MessageBoxResult.Yes) return;

            IsBusy = true;
            try
            {
                var dl = await _updateService.DownloadAndStageUpdateAsync(
                    check.DownloadUrl,
                    pct => Dispatch(() => StatusBanner = string.Format("Đang tải bản cập nhật v{0}... {1}%", check.LatestVersion, pct)));

                if (!dl.Success)
                {
                    NotifyResult(dl);
                    MessageBox.Show(dl.Message, "Lỗi cập nhật", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                var launch = _updateService.LaunchOverwriteAndRestartHelper(dl.Details);
                if (launch.Success)
                {
                    var handler = RequestShutdownForUpdate;
                    if (handler != null) handler();
                }
                else
                {
                    NotifyResult(launch);
                }
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void ExportReport()
        {
            var dlg = new SaveFileDialog
            {
                Title = "Xuất báo cáo chẩn đoán máy in LAN",
                Filter = "Markdown Report (*.md)|*.md|Text Report (*.txt)|*.txt",
                FileName = "NKOne_Printer_Report_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".md"
            };
            if (dlg.ShowDialog() == true)
            {
                string content = _reportService.BuildMarkdownReport(TargetUncPath, TraceSteps, RegistryChecks, P2PComparisons, ActionLogs);
                _reportService.SaveReport(dlg.FileName, content);
                StatusBanner = "Đã xuất báo cáo tới " + dlg.FileName;
                Log(StatusBanner);
            }
        }

        private void NotifyResult(OperationResult res)
        {
            if (res == null) return;
            StatusBanner = res.Message;
            Log((res.Success ? "[OK] " : "[LỖI] ") + res.Message + (string.IsNullOrWhiteSpace(res.Details) ? "" : " — " + res.Details));
        }

        private void OnBusLogEmitted(string formattedLine)
        {
            Dispatch(() =>
            {
                ActionLogs.Insert(0, formattedLine);
                if (ActionLogs.Count > 500) ActionLogs.RemoveAt(ActionLogs.Count - 1);
            });
        }

        private void OnActiveCommandChanged(string cmd)
        {
            Dispatch(() =>
            {
                if (string.IsNullOrWhiteSpace(cmd))
                {
                    IsCommandRunning = false;
                    ActiveCommandText = "Không có lệnh nào đang chạy";
                }
                else
                {
                    IsCommandRunning = true;
                    ActiveCommandText = "Đang chạy: " + cmd;
                }
            });
        }

        /// <summary>For an error that no command handled.</summary>
        public void ReportError(string text)
        {
            StatusBanner = text;
            Log("[LỖI] " + text);
        }

        private void Log(string message)
        {
            string line = string.Format("[{0:HH:mm:ss}] {1}", DateTime.Now, message);
            FileLog.Default.WriteLine(line);
            ActionLogs.Insert(0, line);
            if (ActionLogs.Count > 500) ActionLogs.RemoveAt(ActionLogs.Count - 1);
        }

        private static void Dispatch(Action action)
        {
            if (Application.Current != null && Application.Current.Dispatcher != null)
                Application.Current.Dispatcher.Invoke(action);
            else
                action();
        }

        public void Dispose()
        {
            if (_spoolerPollTimer != null) _spoolerPollTimer.Stop();
            StopWatching();
            AppLogBus.LogEmitted -= OnBusLogEmitted;
            AppLogBus.ActiveCommandChanged -= OnActiveCommandChanged;
            if (_lanScanCts != null) _lanScanCts.Cancel();
            _p2pHost.Dispose();
            if (_receiving != null) _receiving.Cancel();
            _pinHost.Dispose();
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
