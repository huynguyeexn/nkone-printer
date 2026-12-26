using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using NKOnePrinter.App.Infrastructure;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Services;

namespace NKOnePrinter.App.ViewModels
{
    /// <summary>What the header and footer tell about this PC. Read in the background, and only while the window is shown.</summary>
    public partial class MainViewModel
    {
        private const int TicksBetweenMachineReads = 6;

        private readonly MachineStatusService _machineStatus = new MachineStatusService();
        private bool _isCountingJobs;
        private bool _isReadingMachine;
        private int _ticksToMachineRead;

        public string AppVersionText { get { return UpdateService.DisplayVersion; } }
        public string ComputerName { get { return Environment.MachineName; } }

        private string _addressText = string.Empty;
        /// <summary>The address most likely used by other PCs, with the dot that parts it from the name.</summary>
        public string AddressText { get { return _addressText; } private set { _addressText = value; OnPropertyChanged(); } }
        private string _addressTooltip;
        public string AddressTooltip { get { return _addressTooltip; } private set { _addressTooltip = value; OnPropertyChanged(); } }
        private string _mainAddress;

        private bool _isNetworkPublic;
        public bool IsNetworkPublic { get { return _isNetworkPublic; } private set { _isNetworkPublic = value; OnPropertyChanged(); } }
        private string _publicNetworkTooltip;
        public string PublicNetworkTooltip { get { return _publicNetworkTooltip; } private set { _publicNetworkTooltip = value; OnPropertyChanged(); } }

        private string _defaultPrinterText = string.Empty;
        public string DefaultPrinterText { get { return _defaultPrinterText; } private set { _defaultPrinterText = value; OnPropertyChanged(); } }

        private string _waitingJobsText = string.Empty;
        public string WaitingJobsText { get { return _waitingJobsText; } private set { _waitingJobsText = value; OnPropertyChanged(); } }
        private bool _hasWaitingJobs;
        public bool HasWaitingJobs { get { return _hasWaitingJobs; } private set { _hasWaitingJobs = value; OnPropertyChanged(); } }

        private string _updateButtonText = "Cập nhật";
        public string UpdateButtonText { get { return _updateButtonText; } private set { _updateButtonText = value; OnPropertyChanged(); } }

        private string _statusTimeText = string.Empty;
        public string StatusTimeText { get { return _statusTimeText; } private set { _statusTimeText = value; OnPropertyChanged(); } }

        public ICommand CopyAddressCommand { get; private set; }
        public ICommand ShowQueueCommand { get; private set; }

        private void InitStatusBar()
        {
            CopyAddressCommand = new RelayCommand(() =>
            {
                string text = (ComputerName + " " + _mainAddress).Trim();
                try
                {
                    Clipboard.SetText(text);
                    StatusBanner = "Đã sao chép: " + text;
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    StatusBanner = "Chưa sao chép được vì app khác đang giữ Clipboard. Hãy bấm lại.";
                }
            });
            ShowQueueCommand = new RelayCommand(async () =>
            {
                Open(QueueTab.Jobs);
                await RefreshPrintQueueAsync();
            });
        }

        /// <summary>A finished job may have changed what the bars show, such as the queue or the network type.</summary>
        private void RefreshAfterWork()
        {
            if (IsWindowShown) RefreshStatusBar(true);
        }

        /// <summary>Called on every tick of the timer. The jobs change often, the rest seldom.</summary>
        private void RefreshStatusBar(bool everything)
        {
            var jobs = CountJobsAsync();
            if (!everything && --_ticksToMachineRead > 0) return;
            _ticksToMachineRead = TicksBetweenMachineReads;
            var machine = ReadMachineStatusAsync();
        }

        private async Task CountJobsAsync()
        {
            // When Windows does not answer, more questions would only pile up.
            if (_isCountingJobs) return;
            _isCountingJobs = true;
            try
            {
                int? count = await Task.Run(() => _machineStatus.CountLocalJobs());
                WaitingJobsText = StatusBarText.Jobs(count);
                HasWaitingJobs = count > 0;
            }
            finally { _isCountingJobs = false; }
        }

        private async Task ReadMachineStatusAsync()
        {
            if (_isReadingMachine) return;
            _isReadingMachine = true;
            try
            {
                var status = await Task.Run(() => _machineStatus.Read());
                _mainAddress = status.MainAddress;
                AddressText = " · " + (status.MainAddress ?? "chưa có mạng");
                AddressTooltip = status.Addresses.Count == 0
                    ? "Máy này chưa có địa chỉ mạng, nên máy khác chưa kết nối tới được."
                    : "Tên và địa chỉ của máy này. Mọi địa chỉ: " + string.Join(", ", status.Addresses);
                PublicNetworkTooltip = "Windows đang coi mạng \"" + string.Join(", ", status.PublicNetworks) + "\" là Public, nên máy khác có thể không thấy "
                    + "máy in share ở máy này. Nếu là mạng của công ty hoặc ở nhà, sửa ở trang Máy này share máy in, tab Điều kiện.";
                IsNetworkPublic = status.PublicNetworks.Count > 0;
                DefaultPrinterText = StatusBarText.DefaultPrinter(status.DefaultPrinter);
            }
            finally { _isReadingMachine = false; }
        }
    }
}
