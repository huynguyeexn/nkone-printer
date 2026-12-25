using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Services;

namespace NKOnePrinter.App.ViewModels
{
    /// <summary>The boxes that ask for the path of a shared printer.</summary>
    public partial class MainViewModel
    {
        public SharePathPickerViewModel TracePathPicker { get; private set; }
        /// <summary>The printer whose conditions are checked. It holds the same path as the trace.</summary>
        public SharePathPickerViewModel CheckPathPicker { get; private set; }
        public SharePathPickerViewModel CredHostPicker { get; private set; }
        public SharePathPickerViewModel P2PHostPicker { get; private set; }
        public SharePathPickerViewModel TcpIpPicker { get; private set; }

        private ShareHostDirectory _hostDirectory;
        private ShareHostDirectory _printerDirectory;

        private void InitSharePathPickers()
        {
            var browser = new SharedPrinterBrowser();
            _hostDirectory = new ShareHostDirectory(browser, SharedPrinterBrowser.SharingPort, () => LanSubnetPrefix, KnownShareHosts);
            _printerDirectory = new ShareHostDirectory(browser, SharedPrinterBrowser.RawPrintPort, () => LanSubnetPrefix, KnownNetworkPrinters);
            SmbPathPicker = NewPicker(PickerKind.SharedPrinter);
            LocalPortPathPicker = NewPicker(PickerKind.SharedPrinter);
            TracePathPicker = NewPicker(PickerKind.SharedPrinter);
            CheckPathPicker = NewPicker(PickerKind.SharedPrinter);
            CredHostPicker = NewPicker(PickerKind.Host);
            P2PHostPicker = NewPicker(PickerKind.Host);
            TcpIpPicker = NewPicker(PickerKind.NetworkPrinter);
            CredHostPicker.PropertyChanged += (s, e) => { if (e.PropertyName == "Text") OnPropertyChanged("CredUsers"); };
            TcpIpPicker.PropertyChanged += (s, e) => { if (e.PropertyName == "Text") OnPropertyChanged("TcpNames"); };
            LocalPortPathPicker.PropertyChanged += (s, e) => { if (e.PropertyName == "Text") OnPropertyChanged("LocalPortNames"); };
            foreach (var picker in new[] { TracePathPicker, CheckPathPicker })
            {
                picker.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == "Text" && TargetUncPath != picker.Text) TargetUncPath = picker.Text;
                };
            }
        }

        private SharePathPickerViewModel NewPicker(PickerKind kind, string text = null)
        {
            return new SharePathPickerViewModel(kind == PickerKind.NetworkPrinter ? _printerDirectory : _hostDirectory, OpenCredentials, kind) { Text = text };
        }

        /// <summary>Names to choose from for a printer added through a Local Port.</summary>
        public List<string> LocalPortNames
        {
            get
            {
                string host, share;
                NetworkTraceService.ParseUncPrinterPath(LocalPortPathPicker.Text, out host, out share);
                return NameChoices(LocalPortPrinterName, share, string.IsNullOrEmpty(share) ? null : share + " (" + host + ")", SelectedDriverName);
            }
        }

        /// <summary>Names to choose from for a printer with its own IP address.</summary>
        public List<string> TcpNames
        {
            get
            {
                string driver = SelectedDriverName;
                return NameChoices(TcpPrinterName, driver, string.IsNullOrWhiteSpace(TcpIpAddress) || driver == null ? null : driver + " (" + TcpIpAddress.Trim() + ")");
            }
        }

        /// <summary>Accounts for the host in the credentials form: guest, then the ones Windows already saved for it.</summary>
        public List<string> CredUsers { get { return NameChoices(CredUser, SavedUsers(CredHost)); } }

        /// <summary>Accounts for the host of the opened connection file.</summary>
        public List<string> ConnectUsers
        {
            get { return NameChoices(ConnectUser, SavedUsers(_connectionFile == null ? null : _connectionFile.HostName)); }
        }

        /// <summary>Accounts that other computers can use on this one.</summary>
        public List<string> ExportUsers
        {
            get { return NameChoices(ExportShareUser, new[] { CredentialService.Guest }.Concat(ShareAccounts.Where(a => !a.IsDisabled).Select(a => a.Name)).ToArray()); }
        }

        private string[] SavedUsers(string host)
        {
            return new[] { CredentialService.Guest }.Concat(CredentialService.UsersFor(Credentials, host)).ToArray();
        }

        public List<string> SubnetChoices { get { return LanDiscoveryService.ListLocalSubnetPrefixes(); } }
        public int[] PrinterPorts { get { return new[] { 9100, 9101, 9102 }; } }

        private string SelectedDriverName { get { return SelectedDriverForAdd == null ? null : SelectedDriverForAdd.Name; } }

        /// <summary>Keeps the current name in the list, because a drop-down clears its text when the chosen row goes away.</summary>
        private static List<string> NameChoices(string current, params string[] names)
        {
            return names.Concat(new[] { current }).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The other pages share this path, so a choice made there shows up in the trace.</summary>
        private void SyncTracePath()
        {
            foreach (var picker in new[] { TracePathPicker, CheckPathPicker })
                if (picker != null && picker.Text != (TargetUncPath ?? string.Empty)) picker.Text = TargetUncPath;
        }

        /// <summary>Printers with an address of their own that the network scan already found.</summary>
        private IEnumerable<LanHost> KnownNetworkPrinters()
        {
            return DiscoveredDevices.Where(d => !d.IsThisComputer && !d.SuggestedTargetPath.StartsWith(@"\\"))
                .Select(d => new LanHost { IpAddress = d.IpAddress, Name = d.HostName == d.IpAddress ? null : d.HostName });
        }

        /// <summary>Computers the app already knows from the network scan, the printers of this PC and the office profiles.</summary>
        private IEnumerable<LanHost> KnownShareHosts()
        {
            foreach (var device in DiscoveredDevices.Where(d => !d.IsThisComputer && d.SuggestedTargetPath.StartsWith(@"\\")))
                yield return new LanHost { IpAddress = device.IpAddress, Name = device.HostName == device.IpAddress ? null : device.HostName };

            foreach (string path in AvailablePrinterPaths.Where(p => p.StartsWith(@"\\")))
            {
                string host, share;
                NetworkTraceService.ParseUncPrinterPath(path, out host, out share);
                IPAddress ip;
                if (host.Length == 0 || host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) continue;
                yield return IPAddress.TryParse(host, out ip) ? new LanHost { IpAddress = host } : new LanHost { Name = host };
            }
        }
    }
}
