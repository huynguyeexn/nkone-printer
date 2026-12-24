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

        private void InitSharePathPickers()
        {
            var directory = new ShareHostDirectory(new SharedPrinterBrowser(), () => LanSubnetPrefix, KnownShareHosts);
            SmbPathPicker = new SharePathPickerViewModel(directory, OpenCredentials);
            LocalPortPathPicker = new SharePathPickerViewModel(directory, OpenCredentials);
            TracePathPicker = new SharePathPickerViewModel(directory, OpenCredentials);
            TracePathPicker.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == "Text" && TargetUncPath != TracePathPicker.Text) TargetUncPath = TracePathPicker.Text;
            };
        }

        /// <summary>The other pages share this path, so a choice made there shows up in the trace.</summary>
        private void SyncTracePath()
        {
            if (TracePathPicker != null && TracePathPicker.Text != (TargetUncPath ?? string.Empty)) TracePathPicker.Text = TargetUncPath;
        }

        /// <summary>Computers the app already knows from the network scan, the printers of this PC and the office profiles.</summary>
        private IEnumerable<LanHost> KnownShareHosts()
        {
            foreach (var device in DiscoveredDevices.Where(d => d.SuggestedTargetPath.StartsWith(@"\\")))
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
