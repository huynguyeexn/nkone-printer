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
        private void InitSharePathPickers()
        {
            var directory = new ShareHostDirectory(new SharedPrinterBrowser(), () => LanSubnetPrefix, KnownShareHosts);
            SmbPathPicker = new SharePathPickerViewModel(directory, OpenCredentials);
            LocalPortPathPicker = new SharePathPickerViewModel(directory, OpenCredentials);
        }

        /// <summary>Computers the app already knows from the network scan, the printers of this PC and the office profiles.</summary>
        private IEnumerable<LanHost> KnownShareHosts()
        {
            foreach (var device in DiscoveredDevices.Where(d => d.SuggestedTargetPath.StartsWith(@"\\")))
                yield return new LanHost { IpAddress = device.IpAddress, Name = device.HostName == device.IpAddress ? null : device.HostName };

            foreach (string path in AvailablePrinterPaths.Where(p => p.StartsWith(@"\\") && p != ExampleTarget))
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
