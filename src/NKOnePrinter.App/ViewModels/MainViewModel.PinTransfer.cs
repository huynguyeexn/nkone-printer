using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using NKOnePrinter.App.Infrastructure;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Services;

namespace NKOnePrinter.App.ViewModels
{
    /// <summary>Sends the connection file and drivers straight to another PC, which proves itself with a PIN.</summary>
    public partial class MainViewModel
    {
        private const string OutgoingFolder = "outgoing";
        private const string ReceivedFolder = "received";

        private readonly AppDataStore _transferStore = new AppDataStore();
        private PinTransferHost _pinHost;
        private ShareHostDirectory _senders;
        private CancellationTokenSource _receiving;

        private void InitPinTransfer()
        {
            _pinHost = new PinTransferHost();
            _pinHost.Changed += () =>
            {
                // Not Invoke: closing the window waits for this object, which would wait for the window.
                if (Application.Current != null) Application.Current.Dispatcher.BeginInvoke(new Action(ShowPinHost));
            };
            ExportDrivers = true;
            SendByPinCommand = new RelayCommand(async () => await SendByPinAsync());
            StopSendingCommand = new RelayCommand(async () => await Task.Run(() => _pinHost.Stop()));
            OpenReceiveCommand = new RelayCommand(OpenReceive);
            CloseReceiveCommand = new RelayCommand(CloseReceive);
            ReceiveByPinCommand = new RelayCommand(async () => await ReceiveByPinAsync());
        }

        #region Host side
        public ICommand SendByPinCommand { get; private set; }
        public ICommand StopSendingCommand { get; private set; }

        private bool _isSendingByPin;
        public bool IsSendingByPin { get { return _isSendingByPin; } set { _isSendingByPin = value; OnPropertyChanged(); } }
        private string _sendPin;
        public string SendPin { get { return _sendPin; } set { _sendPin = value; OnPropertyChanged(); } }
        private string _sendTitle;
        public string SendTitle { get { return _sendTitle; } set { _sendTitle = value; OnPropertyChanged(); } }
        private string _sendDetail;
        public string SendDetail { get { return _sendDetail; } set { _sendDetail = value; OnPropertyChanged(); } }

        private async Task SendByPinAsync()
        {
            if (IsBusy || !HasPrintersToExport()) return;
            await OfferGuestOnThisPcAsync();
            if (!await OfferPrivateNetworkAsync()) return;

            var selected = SharedPrintersToExport.Where(p => p.IsSelected).ToList();
            string user = ExportShareUser;
            bool drivers = ExportDrivers;
            await RunExclusiveAsync("Đang chuẩn bị file để gửi...", () =>
            {
                string folder = _transferStore.PathOf(OutgoingFolder);
                try
                {
                    if (Directory.Exists(folder)) Directory.Delete(folder, true); // Left from a run that crashed.
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    return OperationResult.Fail("Không dọn được thư mục tạm để gửi: " + ex.Message);
                }
                var package = _connectionFiles.ExportPackage(folder, selected, user, drivers);
                if (!package.Success) return package;
                var started = _pinHost.Start(folder);
                if (started.Success) started.Details = string.Join(" ", new[] { started.Details, package.Details }.Where(t => !string.IsNullOrEmpty(t)));
                return started;
            });
        }

        /// <summary>The port stays shut on public networks, so without this the other PC could never get in.</summary>
        private async Task<bool> OfferPrivateNetworkAsync()
        {
            bool blocked = await Task.Run(() =>
            {
                try
                {
                    var networks = NetworkCategoryService.List();
                    return networks.Count > 0 && networks.All(n => n.Category == NetworkInfo.Public);
                }
                catch (Exception ex)
                {
                    Dispatch(() => Log("[GỬI PIN] Không đọc được loại mạng: " + ex.Message));
                    return false;
                }
            });
            if (!blocked) return true;
            var ans = MessageBox.Show("Mạng đang để Public nên Windows chặn máy khác vào máy này.\n\n"
                + "Đổi mạng sang Private để gửi? Chỉ nên đổi khi đây là mạng của công ty hoặc ở nhà, không phải Wi-Fi công cộng.",
                "Gửi qua mạng", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (ans != MessageBoxResult.Yes)
            {
                StatusBanner = "Chưa gửi vì mạng đang để Public.";
                return false;
            }
            var res = await RunExclusiveAsync("Đang đổi loại mạng...", NetworkCategoryService.SetPrivate);
            return res != null && res.Success;
        }

        private void ShowPinHost()
        {
            string pin = _pinHost.Pin;
            var state = _pinHost.State;
            bool wasSending = IsSendingByPin;
            IsSendingByPin = pin != null;
            if (pin != null)
            {
                SendPin = pin.Substring(0, 3) + " " + pin.Substring(3);
                if (state == PinTransferState.Sending)
                {
                    SendTitle = "Đang gửi... " + _pinHost.PercentSent + "%";
                    SendDetail = "Giữ app mở trên cả hai máy tới khi xong.";
                    return;
                }
                var addresses = ConnectionFileService.Describe(Enumerable.Empty<HostConnectionPrinter>(), null).IpAddresses;
                SendTitle = "Đang chờ máy trạm nhập mã PIN này";
                SendDetail = "Trên máy trạm: Máy này cần in > Nhận qua mạng, chọn máy " + Environment.MachineName
                    + (addresses.Count > 0 ? " (" + string.Join(", ", addresses) + ")" : string.Empty)
                    + ". Mã dùng một lần, hết hạn lúc " + _pinHost.ExpiresAt.ToString("HH:mm") + "."
                    + (_pinHost.WrongPins > 0 ? " Đã có " + _pinHost.WrongPins + " lần nhập sai." : string.Empty);
                return;
            }

            SendPin = null;
            if (!wasSending) return;
            switch (state)
            {
                case PinTransferState.Done:
                    NotifyResult(OperationResult.Ok("Đã gửi xong. Mã PIN đã hết tác dụng, muốn gửi cho máy khác thì bấm gửi lại."));
                    break;
                case PinTransferState.Expired:
                    NotifyResult(OperationResult.Fail("Mã PIN đã hết hạn mà chưa có máy nào nhận. Bấm gửi lại để lấy mã mới."));
                    break;
                case PinTransferState.Locked:
                    NotifyResult(OperationResult.Fail("Đã dừng gửi vì có máy nhập sai mã PIN " + PinTransferHost.MaxWrongPins + " lần. Bấm gửi lại để lấy mã mới."));
                    break;
                case PinTransferState.Stopped:
                    NotifyResult(OperationResult.Ok("Đã dừng gửi."));
                    break;
            }
        }
        #endregion

        #region Client side
        public ICommand OpenReceiveCommand { get; private set; }
        public ICommand CloseReceiveCommand { get; private set; }
        public ICommand ReceiveByPinCommand { get; private set; }

        private SharePathPickerViewModel _senderPicker;
        public SharePathPickerViewModel SenderPicker { get { return _senderPicker; } set { _senderPicker = value; OnPropertyChanged(); } }
        private string _receivePin;
        public string ReceivePin { get { return _receivePin; } set { _receivePin = value; OnPropertyChanged(); } }
        private string _receiveText;
        public string ReceiveText { get { return _receiveText; } set { _receiveText = value; OnPropertyChanged(); } }

        private void OpenReceive()
        {
            if (IsBusy) return;
            _addModeBeforeFile = SelectedAddMode;
            SelectedAddMode = (int)AddMode.Receive;
            ReceivePin = string.Empty;

            // Only a PC that shows a PIN right now answers on this port, so look afresh each time.
            var senders = new ShareHostDirectory(new SharedPrinterBrowser(), PinTransferHost.DefaultPort, () => LanSubnetPrefix, Enumerable.Empty<LanHost>);
            var picker = new SharePathPickerViewModel(senders, OpenCredentials, PickerKind.Host);
            _senders = senders;
            SenderPicker = picker;
            senders.Changed += () =>
            {
                if (_senders != senders || IsBusy) return;
                if (senders.IsScanning)
                {
                    ReceiveText = "Đang tìm máy Host đang gửi...";
                    return;
                }
                if (senders.Hosts.Count == 1 && picker.Text.Length == 0) picker.Text = SharePathQuery.AddressOf(senders.Hosts[0], string.Empty);
                ReceiveText = senders.Hosts.Count == 0
                    ? "Chưa thấy máy nào đang gửi. Bấm gửi trên Host rồi tìm lại, hoặc nhập IP hiện trên Host."
                    : senders.Hosts.Count == 1 ? "Đã tìm thấy máy Host đang gửi." : "Có " + senders.Hosts.Count + " máy đang gửi, hãy chọn đúng máy.";
            };
            senders.Scan();
        }

        private void CloseReceive()
        {
            if (_receiving != null)
            {
                _receiving.Cancel(); // Stops the transfer first; a second press goes back.
                return;
            }
            if (IsBusy) return;
            _senders = null;
            ReceivePin = string.Empty;
            SelectedAddMode = _addModeBeforeFile;
        }

        private async Task ReceiveByPinAsync()
        {
            if (IsBusy || SenderPicker == null) return;
            string host = SenderPicker.Text.Trim();
            // The name may not resolve while sharing is broken, and the scan already knows the address.
            var known = _senders == null ? null : _senders.Hosts.FirstOrDefault(h => host.Equals(h.Name, StringComparison.OrdinalIgnoreCase));
            if (known != null && !string.IsNullOrEmpty(known.IpAddress)) host = known.IpAddress;

            IsBusy = true;
            StatusBanner = ReceiveText = "Đang nối tới Host...";
            _receiving = new CancellationTokenSource();
            OperationResult res;
            try
            {
                res = await new PinTransferClient().ReceiveAsync(host, ReceivePin, _transferStore.PathOf(ReceivedFolder),
                    percent => Dispatch(() => ReceiveText = "Đang nhận... " + percent + "%"), _receiving.Token);
            }
            finally
            {
                _receiving.Dispose();
                _receiving = null;
                IsBusy = false;
            }
            NotifyResult(res);
            ReceiveText = res.Message;
            if (!res.Success) return;

            _senders = null;
            ReceivePin = string.Empty;
            OpenConnectionFile(res.Details);
        }
        #endregion
    }
}
