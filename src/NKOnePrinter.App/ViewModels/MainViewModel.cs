using System;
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
        private readonly HostSetupService _hostSetupService;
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
            _hostSetupService = new HostSetupService(_registryAudit, _spoolerService);
            _updateService = new UpdateService();
            _shareAccountService = new ShareAccountService();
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
            WsdPrinters = new ObservableCollection<WsdPrinterItem>();
            DiscoveredDevices = new ObservableCollection<LanDiscoveredDevice>();
            OfficeProfiles = new ObservableCollection<PrinterProfileEntry>();
            AvailablePrinterPaths = new ObservableCollection<string>();
            ActionLogs = new ObservableCollection<string>();
            WindowsTools = new ObservableCollection<WindowsToolItem>(_windowsToolsService.ListAvailableTools());
            MachineIdentityText = Environment.MachineName + " — SID: " + (MachineSidService.GetMachineSid() ?? "(không đọc được)");

            TargetUncPath = @"\\YN-SHICB-RUANSX\Canon LBP2900";
            TcpPortNumber = 9100;
            P2PPort = 19100;
            LanSubnetPrefix = LanDiscoveryService.DetectLocalSubnetPrefix();
            ProfileFilePath = PrinterProfileService.DefaultProfilePath;
            ActiveCommandText = "Nhàn rỗi (Idle)";
            IsLogPanelExpanded = true;
            MinimizeToTrayOnClose = true;
            StatusBanner = "Sẵn sàng — NKOne Printer Doctor " + UpdateService.DisplayVersion;

            AppLogBus.LogEmitted += OnBusLogEmitted;
            AppLogBus.ActiveCommandChanged += OnActiveCommandChanged;

            InitCommands();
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
        public ObservableCollection<WsdPrinterItem> WsdPrinters { get; private set; }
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

        private int _selectedTabIndex;
        public int SelectedTabIndex { get { return _selectedTabIndex; } set { _selectedTabIndex = value; OnPropertyChanged(); } }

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
            get { return IsLogPanelExpanded ? "Thu gọn" : "Mở rộng"; }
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
        public string TargetUncPath { get { return _targetUncPath; } set { _targetUncPath = value; OnPropertyChanged(); } }

        private TraceStepResult _selectedTraceStep;
        public TraceStepResult SelectedTraceStep { get { return _selectedTraceStep; } set { _selectedTraceStep = value; OnPropertyChanged(); } }

        private BackupRecord _selectedBackup;
        public BackupRecord SelectedBackup { get { return _selectedBackup; } set { _selectedBackup = value; OnPropertyChanged(); } }

        // Credentials
        private string _credHost;
        public string CredHost { get { return _credHost; } set { _credHost = value; OnPropertyChanged(); } }
        private string _credUser;
        public string CredUser { get { return _credUser; } set { _credUser = value; OnPropertyChanged(); } }
        private string _credPassword;
        public string CredPassword { get { return _credPassword; } set { _credPassword = value; OnPropertyChanged(); } }
        private CredentialInfo _selectedCredential;
        public CredentialInfo SelectedCredential { get { return _selectedCredential; } set { _selectedCredential = value; OnPropertyChanged(); } }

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
        private DriverInfoModel _selectedInstalledDriver;
        public DriverInfoModel SelectedInstalledDriver { get { return _selectedInstalledDriver; } set { _selectedInstalledDriver = value; OnPropertyChanged(); } }

        // Manual Add Printer & WSD Migration
        private string _addSmbPath;
        public string AddSmbPath { get { return _addSmbPath; } set { _addSmbPath = value; OnPropertyChanged(); } }
        private string _localPortPrinterName;
        public string LocalPortPrinterName { get { return _localPortPrinterName; } set { _localPortPrinterName = value; OnPropertyChanged(); } }
        private string _localPortUncName;
        public string LocalPortUncName { get { return _localPortUncName; } set { _localPortUncName = value; OnPropertyChanged(); } }
        private string _tcpPrinterName;
        public string TcpPrinterName { get { return _tcpPrinterName; } set { _tcpPrinterName = value; OnPropertyChanged(); } }
        private string _tcpIpAddress;
        public string TcpIpAddress { get { return _tcpIpAddress; } set { _tcpIpAddress = value; OnPropertyChanged(); } }
        private int _tcpPortNumber;
        public int TcpPortNumber { get { return _tcpPortNumber; } set { _tcpPortNumber = value; OnPropertyChanged(); } }
        private DriverInfoModel _selectedDriverForAdd;
        public DriverInfoModel SelectedDriverForAdd { get { return _selectedDriverForAdd; } set { _selectedDriverForAdd = value; OnPropertyChanged(); } }

        private WsdPrinterItem _selectedWsdPrinter;
        public WsdPrinterItem SelectedWsdPrinter
        {
            get { return _selectedWsdPrinter; }
            set
            {
                _selectedWsdPrinter = value;
                OnPropertyChanged();
                if (value != null && !string.IsNullOrEmpty(value.ResolvedIp))
                    WsdTargetIp = value.ResolvedIp;
            }
        }
        private string _wsdTargetIp;
        public string WsdTargetIp { get { return _wsdTargetIp; } set { _wsdTargetIp = value; OnPropertyChanged(); } }

        // Spooler & System Health & CAPT
        private string _spoolerSummary;
        public string SpoolerSummary { get { return _spoolerSummary; } set { _spoolerSummary = value; OnPropertyChanged(); } }
        private string _spoolerHeaderStatusText;
        public string SpoolerHeaderStatusText { get { return _spoolerHeaderStatusText; } set { _spoolerHeaderStatusText = value; OnPropertyChanged(); } }
        private CheckStatus _spoolerHeaderHealth;
        public CheckStatus SpoolerHeaderHealth { get { return _spoolerHeaderHealth; } set { _spoolerHeaderHealth = value; OnPropertyChanged(); } }
        private string _spoolerHeaderTooltip;
        public string SpoolerHeaderTooltip { get { return _spoolerHeaderTooltip; } set { _spoolerHeaderTooltip = value; OnPropertyChanged(); } }
        private PrintJobInfoModel _selectedPrintJob;
        public PrintJobInfoModel SelectedPrintJob { get { return _selectedPrintJob; } set { _selectedPrintJob = value; OnPropertyChanged(); } }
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
        private string _p2pTargetHost;
        public string P2PTargetHost { get { return _p2pTargetHost; } set { _p2pTargetHost = value; OnPropertyChanged(); } }
        private string _p2pTargetPin;
        public string P2PTargetPin { get { return _p2pTargetPin; } set { _p2pTargetPin = value; OnPropertyChanged(); } }

        // Share account & workgroup sharing
        public event Action ShareUserCreated;
        private string _newShareUser;
        public string NewShareUser { get { return _newShareUser; } set { _newShareUser = value; OnPropertyChanged(); } }
        public string NewSharePassword { get; set; }
        private string _lockoutPolicyText;
        public string LockoutPolicyText { get { return _lockoutPolicyText; } set { _lockoutPolicyText = value; OnPropertyChanged(); } }
        private string _passwordSharingText;
        public string PasswordSharingText { get { return _passwordSharingText; } set { _passwordSharingText = value; OnPropertyChanged(); } }

        // LAN Discovery & Office Profiles
        private string _lanSubnetPrefix;
        public string LanSubnetPrefix { get { return _lanSubnetPrefix; } set { _lanSubnetPrefix = value; OnPropertyChanged(); } }
        private string _lanScanProgressText;
        public string LanScanProgressText { get { return _lanScanProgressText; } set { _lanScanProgressText = value; OnPropertyChanged(); } }
        private LanDiscoveredDevice _selectedLanDevice;
        public LanDiscoveredDevice SelectedLanDevice { get { return _selectedLanDevice; } set { _selectedLanDevice = value; OnPropertyChanged(); } }
        private string _profileFilePath;
        public string ProfileFilePath { get { return _profileFilePath; } set { _profileFilePath = value; OnPropertyChanged(); } }
        #endregion

        #region Commands
        public ICommand SearchErrorCodeCommand { get; private set; }
        public ICommand RunFullTraceCommand { get; private set; }
        public ICommand SendTestPrintTraceCommand { get; private set; }
        public ICommand ApplyRecommendedTraceFixCommand { get; private set; }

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
        public ICommand InstallDriverCommand { get; private set; }
        public ICommand ForceRemoveDriverCommand { get; private set; }

        public ICommand AddSmbPrinterCommand { get; private set; }
        public ICommand AddLocalPortPrinterCommand { get; private set; }
        public ICommand AddTcpIpPrinterCommand { get; private set; }
        public ICommand RefreshWsdPrintersCommand { get; private set; }
        public ICommand MigrateWsdToTcpIpCommand { get; private set; }

        public ICommand RefreshSpoolerAndHealthCommand { get; private set; }
        public ICommand CancelSelectedJobCommand { get; private set; }
        public ICommand RestartSpoolerCommand { get; private set; }
        public ICommand ResetSpoolerCommand { get; private set; }
        public ICommand RestartCaptCommand { get; private set; }
        public ICommand RunSfcCommand { get; private set; }

        public ICommand ToggleHostListenerCommand { get; private set; }
        public ICommand ConnectP2PClientCommand { get; private set; }
        public ICommand RunHostAutoSetupCommand { get; private set; }
        public ICommand DisableUsbSuspendCommand { get; private set; }
        public ICommand ExportReportCommand { get; private set; }

        public ICommand ScanLanCommand { get; private set; }
        public ICommand UseDiscoveredDeviceCommand { get; private set; }
        public ICommand LoadProfilesCommand { get; private set; }
        public ICommand CreateSampleProfilesCommand { get; private set; }
        public ICommand InstallSelectedProfilesCommand { get; private set; }
        public ICommand ClearLogsCommand { get; private set; }
        public ICommand CopyLogsCommand { get; private set; }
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
        #endregion

        private void InitCommands()
        {
            SearchErrorCodeCommand = new RelayCommand(SearchErrorCode);
            RunFullTraceCommand = new RelayCommand(async () => await RunFullTraceAsync());
            SendTestPrintTraceCommand = new RelayCommand(async () => await SendTestPrintAndTraceAsync());
            ApplyRecommendedTraceFixCommand = new RelayCommand(() =>
            {
                if (SelectedTraceStep != null && SelectedTraceStep.RecommendedFix != FixPresetId.None)
                    ExecuteRegistryPreset(SelectedTraceStep.RecommendedFix);
            });

            RefreshRegistryCommand = new RelayCommand(RefreshRegistry);
            ApplyPresetCommand = new RelayCommand(param =>
            {
                FixPresetId preset;
                if (param != null && Enum.TryParse(param.ToString(), out preset))
                    ExecuteRegistryPreset(preset);
            });
            CreateManualBackupCommand = new RelayCommand(() =>
            {
                var rec = _backupService.CreateBackup("Backup thủ công");
                Log("Đã tạo backup Registry: " + rec.FilePath);
                RefreshBackups();
            });
            RestoreBackupCommand = new RelayCommand(() =>
            {
                if (SelectedBackup == null) return;
                NotifyResult(_backupService.RestoreBackup(SelectedBackup));
                RefreshRegistry();
            });

            RefreshCredentialsCommand = new RelayCommand(RefreshCredentials);
            SaveCredentialCommand = new RelayCommand(() =>
            {
                NotifyResult(_credentialService.SaveCredential(CredHost, CredUser, CredPassword));
                RefreshCredentials();
            });
            DeleteCredentialCommand = new RelayCommand(() =>
            {
                if (SelectedCredential == null) return;
                NotifyResult(_credentialService.DeleteCredential(SelectedCredential.TargetName));
                RefreshCredentials();
            });
            TestSmbLoginCommand = new RelayCommand(() => NotifyResult(_credentialService.TestSmbLogin(CredHost, CredUser, CredPassword)));

            RefreshDriversCommand = new RelayCommand(RefreshDrivers);
            BrowseInfCommand = new RelayCommand(BrowseInfFile);
            ScanCatalogCommand = new RelayCommand(RefreshDriverCatalog);
            InstallDriverCommand = new RelayCommand(async () => await InstallSelectedDriverAsync());
            ForceRemoveDriverCommand = new RelayCommand(async () => await ForceRemoveSelectedDriverAsync());

            AddSmbPrinterCommand = new RelayCommand(() => NotifyResult(_printerProvision.AddSmbSharePrinter(AddSmbPath)));
            AddLocalPortPrinterCommand = new RelayCommand(() =>
            {
                string drv = SelectedDriverForAdd != null ? SelectedDriverForAdd.Name : string.Empty;
                NotifyResult(_printerProvision.AddLocalPortSharePrinter(LocalPortPrinterName, LocalPortUncName, drv));
            });
            AddTcpIpPrinterCommand = new RelayCommand(() =>
            {
                string drv = SelectedDriverForAdd != null ? SelectedDriverForAdd.Name : string.Empty;
                NotifyResult(_printerProvision.AddTcpIpPrinter(TcpPrinterName, TcpIpAddress, TcpPortNumber, drv));
            });
            RefreshWsdPrintersCommand = new RelayCommand(RefreshWsdPrinters);
            MigrateWsdToTcpIpCommand = new RelayCommand(() =>
            {
                if (SelectedWsdPrinter == null) return;
                NotifyResult(_wsdService.MigrateWsdPrinterToTcpIp(SelectedWsdPrinter.PrinterName, WsdTargetIp, 9100));
                RefreshWsdPrinters();
            });

            RefreshSpoolerAndHealthCommand = new RelayCommand(RefreshSpoolerAndHealth);
            CancelSelectedJobCommand = new RelayCommand(() =>
            {
                if (SelectedPrintJob == null) return;
                NotifyResult(_spoolerService.CancelJob(SelectedPrintJob.PrinterName, SelectedPrintJob.JobId));
                RefreshSpoolerAndHealth();
            });
            RestartSpoolerCommand = new RelayCommand(() =>
            {
                NotifyResult(_spoolerService.RestartSpooler());
                RefreshSpoolerAndHealth();
            });
            ResetSpoolerCommand = new RelayCommand(() =>
            {
                NotifyResult(_spoolerService.ResetSpoolerAndClearQueue(ClearDriverCacheOnReset));
                RefreshSpoolerAndHealth();
            });
            RestartCaptCommand = new RelayCommand(() => NotifyResult(_captService.RestartCaptStatusMonitorProcesses()));
            RunSfcCommand = new RelayCommand(async () => await RunSfcScanAsync());

            ToggleHostListenerCommand = new RelayCommand(ToggleHostListener);
            ConnectP2PClientCommand = new RelayCommand(async () => await ConnectP2PAsync());
            RunHostAutoSetupCommand = new RelayCommand(async () => await RunHostAutoSetupAsync());
            DisableUsbSuspendCommand = new RelayCommand(() => NotifyResult(_hostSetupService.DisableUsbSelectiveSuspend()));
            ExportReportCommand = new RelayCommand(ExportReport);

            ScanLanCommand = new RelayCommand(async () => await ScanLanAsync());
            UseDiscoveredDeviceCommand = new RelayCommand(() =>
            {
                if (SelectedLanDevice == null) return;
                TargetUncPath = SelectedLanDevice.SuggestedTargetPath;
                AddSmbPath = SelectedLanDevice.SuggestedTargetPath;
                LocalPortUncName = SelectedLanDevice.SuggestedTargetPath;
                CredHost = SelectedLanDevice.IpAddress;
                P2PTargetHost = SelectedLanDevice.IpAddress;
                SelectedTabIndex = 0;
                StatusBanner = "Đã chọn mục tiêu: " + SelectedLanDevice.SuggestedTargetPath + " — sẵn sàng Trace.";
            });
            LoadProfilesCommand = new RelayCommand(LoadOfficeProfiles);
            CreateSampleProfilesCommand = new RelayCommand(() =>
            {
                var samples = _profileService.CreateSampleProfiles(ProfileFilePath);
                OfficeProfiles.Clear();
                foreach (var s in samples) OfficeProfiles.Add(s);
                StatusBanner = "Đã tạo file mẫu printers.json tại " + ProfileFilePath;
                Log(StatusBanner);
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
                await RunExclusiveAsync("Đang mở khóa tài khoản...", _lockoutService.UnlockAccounts));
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
            RefreshLockoutPolicy();
            LoadOfficeProfiles();
            RefreshAvailablePrinterPaths();
            RefreshSharedPrinters();

            string host;
            string share;
            NetworkTraceService.ParseUncPrinterPath(TargetUncPath, out host, out share);
            CredHost = host;
            P2PTargetHost = host;
            AddSmbPath = TargetUncPath;
            LocalPortUncName = TargetUncPath;
            LocalPortPrinterName = string.IsNullOrEmpty(share) ? "Canon LBP2900 (Local Port)" : share + " (Local Port)";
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
            foreach (var p in _spoolerService.ListLocalAndConnectedPrinters())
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
            if (string.IsNullOrWhiteSpace(ErrorSearchQuery))
            {
                MessageBox.Show("Nhập mã lỗi cần tra cứu (ví dụ: 0x0000070d, 0x0000011b, 0x00000709, 0x00000040, 24H2).",
                    "Tra cứu mã lỗi", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var info = ErrorCodeCatalog.Search(ErrorSearchQuery);
            if (info == null)
            {
                MessageBox.Show("Không tìm thấy mã lỗi khớp với: " + ErrorSearchQuery, "Tra cứu mã lỗi", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string msg = string.Format("Mã lỗi: {0} ({1})\n\nTóm tắt: {2}\n\nNguyên nhân gốc: {3}",
                info.HexCode, info.Name, info.SummaryVi, info.RootCauseVi);

            if (info.RecommendedPreset != FixPresetId.None)
            {
                msg += "\n\nBạn có muốn áp dụng bản sửa lỗi đề xuất (" + info.RecommendedPreset + ") ngay bây giờ không?";
                var ans = MessageBox.Show(msg, "Kết quả tra cứu mã lỗi", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (ans == MessageBoxResult.Yes)
                {
                    ExecuteRegistryPreset(info.RecommendedPreset);
                }
            }
            else
            {
                MessageBox.Show(msg, "Kết quả tra cứu mã lỗi", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private async Task RunFullTraceAsync()
        {
            if (IsBusy) return;
            IsBusy = true;
            TraceSteps.Clear();
            StatusBanner = "Đang chạy Trace 7 tầng tới " + TargetUncPath + "...";
            Log("Bắt đầu Trace 7 tầng tới " + TargetUncPath);

            try
            {
                await _networkTrace.RunFullClientTraceAsync(TargetUncPath, step => Dispatch(() => TraceSteps.Add(step)));
                int errCount = TraceSteps.Count(s => s.Status == CheckStatus.Error);
                StatusBanner = errCount > 0
                    ? string.Format("Trace hoàn tất: Phát hiện {0} lỗi cần xử lý!", errCount)
                    : "Trace hoàn tất: Tất cả các tầng kiểm tra đều ổn định.";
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
            StatusBanner = "Đang gửi Test Page & theo dõi vòng đời Job...";
            try
            {
                var res = await _spoolerService.SendTestPrintAndTraceAsync(
                    TargetUncPath,
                    P2PTargetHost,
                    P2PPort,
                    P2PTargetPin,
                    line => Dispatch(() => Log("[TEST PRINT] " + line)));
                NotifyResult(res);
            }
            finally
            {
                IsBusy = false;
            }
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

        private async Task ForceRemoveSelectedDriverAsync()
        {
            if (IsBusy || SelectedInstalledDriver == null) return;
            var confirm = MessageBox.Show(
                string.Format("Xác nhận Gỡ Driver cứng đầu:\n- Driver: {0}\n- Kiến trúc: {1}\n\nThao tác này sẽ gỡ các máy in cục bộ đang gắn với driver này và khởi động lại Print Spooler. Tiếp tục?",
                    SelectedInstalledDriver.Name, SelectedInstalledDriver.Environment),
                "Xác nhận Force Remove Driver",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes) return;

            IsBusy = true;
            try
            {
                var res = await _driverService.ForceRemoveDriverAsync(
                    SelectedInstalledDriver.Name,
                    SelectedInstalledDriver.Environment,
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
            foreach (var w in _wsdService.DetectWsdPrinters()) WsdPrinters.Add(w);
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
                ? "● Spooler: Running"
                : "✕ Spooler: " + metrics.Status;
            SpoolerHeaderTooltip = string.Format(
                "Print Spooler: {0} ({1}) | PID: {2} | RAM: {3} MB\nBấm để Restart Print Spooler nhanh.",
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
                health.FirewallSmb445Open ? "Mở" : "Kiểm tra",
                health.FirewallRpc135Open ? "Mở" : "Kiểm tra");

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
                HostPinDisplay = "(Đã tắt)";
                StatusBanner = "Đã tắt Host Mode P2P Listener.";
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

        private async Task RunHostAutoSetupAsync()
        {
            if (IsBusy) return;
            var confirm = MessageBox.Show(
                "Host Auto-Setup Wizard sẽ thực hiện 5 thao tác trên máy chủ Share này:\n" +
                "1. Tự động Backup Registry & đặt RpcAuthnLevelPrivacyEnabled = 0 (Fix 0x0000011b)\n" +
                "2. Mở Windows Firewall cho SMB (445) & RPC (135)\n" +
                "3. Sửa quyền NTFS thư mục spool\\PRINTERS\n" +
                "4. Tắt USB Selective Suspend (chống mất kết nối máy in USB)\n" +
                "5. Khởi động lại Print Spooler\n\nBạn có muốn tiếp tục?",
                "Xác nhận Host Auto-Setup Wizard",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            IsBusy = true;
            try
            {
                var res = await _hostSetupService.RunHostAutoSetupAsync(line => Dispatch(() => Log("[HOST-SETUP] " + line)));
                NotifyResult(res);
                RefreshRegistry();
                RefreshBackups();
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
            var res = await RunExclusiveAsync("Đang tạo tài khoản share...", () => _shareAccountService.CreateShareUser(user, password));
            if (res == null || !res.Success) return;

            NewShareUser = string.Empty;
            var handler = ShareUserCreated;
            if (handler != null) handler();
        }

        private async Task DisableLockoutAsync()
        {
            var confirm = MessageBox.Show(
                "CẢNH BÁO: sau khi tắt, Windows không còn chặn việc thử mật khẩu liên tục. Thay đổi áp dụng cho mọi tài khoản trên máy này, kể cả tài khoản quản trị, nên các tài khoản cần có mật khẩu mạnh.\n\n" +
                "Nếu chỉ cần cứu một tài khoản vừa bị khóa, hãy dùng nút \"Mở khóa\".\n\n" +
                "App lưu cấu hình hiện tại để hoàn tác, đồng thời mở khóa các tài khoản đang bị khóa. Bạn muốn tắt?",
                "Tắt khóa tài khoản khi nhập sai mật khẩu", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes) return;
            await RunExclusiveAsync("Đang tắt khóa tài khoản...", _lockoutService.DisableLockout);
            RefreshLockoutPolicy();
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

        private async Task DisablePasswordSharingAsync()
        {
            var confirm = MessageBox.Show(
                "CẢNH BÁO: sau khi tắt, bất kỳ ai cùng mạng đều vào được các thư mục và máy in share cho Everyone trên máy này mà không cần mật khẩu.\n\n" +
                "Cách an toàn hơn là tạo tài khoản share riêng ở khung bên cạnh.\n\nBạn vẫn muốn tắt yêu cầu mật khẩu?",
                "Tắt Password Protected Sharing", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes) return;
            await RunExclusiveAsync("Đang tắt yêu cầu mật khẩu...", () => _lanSharingService.SetPasswordRequired(false));
            RefreshPasswordSharingState();
        }

        private void RefreshPasswordSharingState()
        {
            bool? required = _lanSharingService.IsPasswordRequired();
            PasswordSharingText = required == null ? "Không đọc được" : required.Value ? "Đang bật" : "ĐANG TẮT";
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
                    dev => Dispatch(() => DiscoveredDevices.Add(dev)),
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
                    ActiveCommandText = "Nhàn rỗi (Idle)";
                }
                else
                {
                    IsCommandRunning = true;
                    ActiveCommandText = "Đang chạy: " + cmd;
                }
            });
        }

        private void Log(string message)
        {
            ActionLogs.Insert(0, string.Format("[{0:HH:mm:ss}] {1}", DateTime.Now, message));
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
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
