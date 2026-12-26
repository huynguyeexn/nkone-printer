using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>What the header and footer tell about this PC. Every read can be slow, so call it off the UI thread.</summary>
    public class MachineStatusService
    {
        private readonly DesktopUserService _desktopUser = new DesktopUserService();

        public MachineStatus Read()
        {
            var status = new MachineStatus { Addresses = ListAddresses(), PublicNetworks = new List<string>() };
            try { status.PublicNetworks = NetworkCategoryService.List().Where(n => n.Category == NetworkInfo.Public).Select(n => n.Name).ToList(); }
            catch { } // The network list service can be off. Then there is nothing to warn about.
            try { status.DefaultPrinter = _desktopUser.GetDefaultPrinter(); }
            catch { }
            return status;
        }

        /// <summary>Jobs waiting at the printers of this PC, or null when the print service does not answer. Asks no other PC.</summary>
        public int? CountLocalJobs()
        {
            int error;
            var printers = WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_LOCAL, null, out error);
            return error == 0 ? (int?)printers.Sum(p => (int)p.JobCount) : null;
        }

        /// <summary>IPv4 addresses that other PCs may use, the ones of a network with a router first.</summary>
        private static List<string> ListAddresses()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up
                        && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    .Select(n => n.GetIPProperties())
                    .OrderByDescending(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
                    .SelectMany(p => p.UnicastAddresses)
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(a => a.Address.ToString())
                    .Where(a => !a.StartsWith("169.254.")) // Windows makes these up when no router answers.
                    .Distinct().ToList();
            }
            catch (NetworkInformationException)
            {
                return new List<string>();
            }
        }
    }
}
