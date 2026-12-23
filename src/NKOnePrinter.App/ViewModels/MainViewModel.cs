using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using NKOnePrinter.App.Infrastructure;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;
using NKOnePrinter.Core.Services;

namespace NKOnePrinter.App.ViewModels
{
    public class MainViewModel : INotifyPropertyChanged, IDisposable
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
            ActionLogs = new ObservableCollection<string>();

            TargetUncPath = @"\\YN-SHICB-RUANSX\Canon LBP2900";
            TcpPortNumber = 9100;
            P2PPort = 19100;
            StatusBanner = "Sẵn sàng — NKOne Printer Doctor (Quyền Administrator)";

            InitCommands();
            RefreshInitialData();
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
        public ObservableCollection<string> ActionLogs { get; private set; }
        #endregion

        #region Bound Properties
        private bool _isBusy;
        public bool IsBusy
        {
            get { return _isBusy; }
            set { _isBusy = value; OnPropertyChanged(); }
        }

        private string _statusBanner;
        public string StatusBanner
        {
            get { return _statusBanner; }
            set { _statusBanner = value; OnPropertyChanged(); }
        }

        private string _targetUncPath;
        public string TargetUncPath
        {
            get { return _targetUncPath; }
            set { _targetUncPath = value; OnPropertyChanged(); }
        }

        private TraceStepResult _selectedTraceStep;
        public TraceStepResult SelectedTraceStep
        {
            get { return _selectedTraceStep; }
            set { _selectedTraceStep = value; OnPropertyChanged(); }
        }

        private BackupRecord _selectedBackup;
        public BackupRecord SelectedBackup
        {
            get { return _selectedBackup; }
            set { _selectedBackup = value; OnPropertyChanged(); }
        }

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

        // Manual Add Printer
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

        // Spooler & System Health & CAPT
        private string _spoolerSummary;
        public string SpoolerSummary { get { return _spoolerSummary; } set { _spoolerSummary = value; OnPropertyChanged(); } }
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
        #endregion

        #region Commands
        public ICommand RunFullTraceCommand { get; private set; }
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

        public ICommand AddSmbPrinterCommand { get; private set; }
        public ICommand AddLocalPortPrinterCommand { get; private set; }
        public ICommand AddTcpIpPrinterCommand { get; private set; }

        public ICommand RefreshSpoolerAndHealthCommand { get; private set; }
        public ICommand CancelSelectedJobCommand { get; private set; }
        public ICommand RestartSpoolerCommand { get; private set; }
        public ICommand ResetSpoolerCommand { get; private set; }
        public ICommand RestartCaptCommand { get; private set; }
        public ICommand RunSfcCommand { get; private set; }

        public ICommand ToggleHostListenerCommand { get; private set; }
        public ICommand ConnectP2PClientCommand { get; private set; }
        public ICommand ExportReportCommand { get; private set; }
        #endregion

        private void InitCommands()
        {
            RunFullTraceCommand = new RelayCommand(async () => await RunFullTraceAsync());
            ApplyRecommendedTraceFixCommand = new RelayCommand(() =>
            {
                if (SelectedTraceStep != null && SelectedTraceStep.RecommendedFix != FixPresetId.None)
                {
                    ExecuteRegistryPreset(SelectedTraceStep.RecommendedFix);
                }
            });
            RefreshRegistryCommand = new RelayCommand(RefreshRegistry);
            ApplyPresetCommand = new RelayCommand(param =>
            {
                FixPresetId preset;
                if (param != null && Enum.TryParse(param.ToString(), out preset))
                {
                    ExecuteRegistryPreset(preset);
                }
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
                var res = _backupService.RestoreBackup(SelectedBackup);
                NotifyResult(res);
                RefreshRegistry();
            });

            RefreshCredentialsCommand = new RelayCommand(RefreshCredentials);
            SaveCredentialCommand = new RelayCommand(() =>
            {
                var res = _credentialService.SaveCredential(CredHost, CredUser, CredPassword);
                NotifyResult(res);
                RefreshCredentials();
            });
            DeleteCredentialCommand = new RelayCommand(() =>
            {
                if (SelectedCredential == null) return;
                var res = _credentialService.DeleteCredential(SelectedCredential.TargetName);
                NotifyResult(res);
                RefreshCredentials();
            });
            TestSmbLoginCommand = new RelayCommand(() =>
            {
                var res = _credentialService.TestSmbLogin(CredHost, CredUser, CredPassword);
                NotifyResult(res);
            });

            RefreshDriversCommand = new RelayCommand(RefreshDrivers);
            BrowseInfCommand = new RelayCommand(BrowseInfFile);
            ScanCatalogCommand = new RelayCommand(RefreshDriverCatalog);
            InstallDriverCommand = new RelayCommand(async () => await InstallSelectedDriverAsync());

            AddSmbPrinterCommand = new RelayCommand(() =>
            {
                var res = _printerProvision.AddSmbSharePrinter(AddSmbPath);
                NotifyResult(res);
            });
            AddLocalPortPrinterCommand = new RelayCommand(() =>
            {
                string drv = SelectedDriverForAdd != null ? SelectedDriverForAdd.Name : string.Empty;
                var res = _printerProvision.AddLocalPortSharePrinter(LocalPortPrinterName, LocalPortUncName, drv);
                NotifyResult(res);
            });
            AddTcpIpPrinterCommand = new RelayCommand(() =>
            {
                string drv = SelectedDriverForAdd != null ? SelectedDriverForAdd.Name : string.Empty;
                var res = _printerProvision.AddTcpIpPrinter(TcpPrinterName, TcpIpAddress, TcpPortNumber, drv);
                NotifyResult(res);
            });

            RefreshSpoolerAndHealthCommand = new RelayCommand(RefreshSpoolerAndHealth);
            CancelSelectedJobCommand = new RelayCommand(() =>
            {
                if (SelectedPrintJob == null) return;
                var res = _spoolerService.CancelJob(SelectedPrintJob.PrinterName, SelectedPrintJob.JobId);
                NotifyResult(res);
                RefreshSpoolerAndHealth();
            });
            RestartSpoolerCommand = new RelayCommand(() =>
            {
                var res = _spoolerService.RestartSpooler();
                NotifyResult(res);
                RefreshSpoolerAndHealth();
            });
            ResetSpoolerCommand = new RelayCommand(() =>
            {
                var res = _spoolerService.ResetSpoolerAndClearQueue(ClearDriverCacheOnReset);
                NotifyResult(res);
                RefreshSpoolerAndHealth();
            });
            RestartCaptCommand = new RelayCommand(() =>
            {
                var res = _captService.RestartCaptStatusMonitorProcesses();
                NotifyResult(res);
            });
            RunSfcCommand = new RelayCommand(async () => await RunSfcScanAsync());

            ToggleHostListenerCommand = new RelayCommand(ToggleHostListener);
            ConnectP2PClientCommand = new RelayCommand(async () => await ConnectP2PAsync());
            ExportReportCommand = new RelayCommand(ExportReport);
        }

        private void RefreshInitialData()
        {
            RefreshRegistry();
            RefreshBackups();
            RefreshCredentials();
            RefreshDrivers();
            RefreshDriverCatalog();
            RefreshSpoolerAndHealth();

            string host;
            string share;
            NetworkTraceService.ParseUncPrinterPath(TargetUncPath, out host, out share);
            CredHost = host;
            P2PTargetHost = host;
            AddSmbPath = TargetUncPath;
            LocalPortUncName = TargetUncPath;
            LocalPortPrinterName = string.IsNullOrEmpty(share) ? "Canon LBP2900 (Local Port)" : share + " (Local Port)";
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
                await _networkTrace.RunFullClientTraceAsync(TargetUncPath, step =>
                {
                    Dispatch(() => TraceSteps.Add(step));
                });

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

        private void ExecuteRegistryPreset(FixPresetId preset)
        {
            var res = _registryAudit.ApplyPreset(preset, true);
            NotifyResult(res);
            if (res.Success)
            {
                var restart = _spoolerService.RestartSpooler();
                Log(restart.Message);
            }
            RefreshRegistry();
            RefreshBackups();
        }

        private void RefreshRegistry()
        {
            RegistryChecks.Clear();
            foreach (var item in _registryAudit.AuditAll())
            {
                RegistryChecks.Add(item);
            }
        }

        private void RefreshBackups()
        {
            Backups.Clear();
            foreach (var b in _backupService.ListBackups())
            {
                Backups.Add(b);
            }
        }

        private void RefreshCredentials()
        {
            Credentials.Clear();
            foreach (var c in _credentialService.ListCredentials())
            {
                Credentials.Add(c);
            }
        }

        private void RefreshDrivers()
        {
            InstalledDrivers.Clear();
            int err;
            var drivers = _driverService.ListInstalledDrivers(out err);
            foreach (var d in drivers)
            {
                InstalledDrivers.Add(d);
            }
            if (err != 0)
            {
                var info = ErrorCodeCatalog.Lookup(err);
                Log(string.Format("[CẢNH BÁO] Liệt kê Driver gặp lỗi {0}: {1}", info.HexCode, info.SummaryVi));
            }
            if (SelectedDriverForAdd == null && InstalledDrivers.Count > 0)
            {
                SelectedDriverForAdd = InstalledDrivers[0];
            }
        }

        private void RefreshDriverCatalog()
        {
            DriverCatalog.Clear();
            foreach (var entry in _driverService.ScanDriverCatalog(CustomDriverCatalogPath))
            {
                DriverCatalog.Add(entry);
            }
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

            foreach (var m in parsed.Models)
            {
                InfModels.Add(m);
            }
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
            finally
            {
                IsBusy = false;
            }
        }

        private void RefreshSpoolerAndHealth()
        {
            var metrics = _spoolerService.GetSpoolerMetrics();
            SpoolerSummary = string.Format("Spooler: {0} ({1}) | PID: {2} | RAM: {3} MB",
                metrics.Status, metrics.StartType, metrics.ProcessId, metrics.WorkingSetMb);

            PrintJobs.Clear();
            foreach (var job in _spoolerService.ListAllPrintJobs())
            {
                PrintJobs.Add(job);
            }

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
            finally
            {
                IsBusy = false;
            }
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
                    foreach (var cmp in _p2pClient.CompareClientAndHost(tuple.Item2))
                    {
                        P2PComparisons.Add(cmp);
                    }
                    HostSharedPrinters.Clear();
                    foreach (var p in tuple.Item2.SharedPrinters)
                    {
                        HostSharedPrinters.Add(p);
                    }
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
                string content = _reportService.BuildMarkdownReport(
                    TargetUncPath, TraceSteps, RegistryChecks, P2PComparisons, ActionLogs);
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

        private void Log(string message)
        {
            ActionLogs.Insert(0, string.Format("[{0:HH:mm:ss}] {1}", DateTime.Now, message));
            if (ActionLogs.Count > 300)
            {
                ActionLogs.RemoveAt(ActionLogs.Count - 1);
            }
        }

        private static void Dispatch(Action action)
        {
            if (Application.Current != null && Application.Current.Dispatcher != null)
            {
                Application.Current.Dispatcher.Invoke(action);
            }
            else
            {
                action();
            }
        }

        public void Dispose()
        {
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
