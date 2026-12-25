using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    public enum PrinterPlace
    {
        /// <summary>Nothing was chosen, or this PC has no printer with that name.</summary>
        Unknown,
        /// <summary>This PC drives the printer, over USB or its own IP port, so this PC is the host.</summary>
        ThisComputer,
        OtherComputer
    }

    /// <summary>Which computer shares a printer.</summary>
    public class PrinterLocation
    {
        public PrinterPlace Place { get; set; }
        public string Host { get; set; }
        public string Share { get; set; }
        /// <summary>The printer as installed on this PC, or null.</summary>
        public PrinterInfoModel Printer { get; set; }
        /// <summary>The name looks like a printer of this PC, but its port sends to another computer.</summary>
        public bool IsThroughPort { get; set; }

        public string HostPath
        {
            get { return string.IsNullOrEmpty(Host) ? null : @"\\" + Host + (string.IsNullOrEmpty(Share) ? string.Empty : @"\" + Share); }
        }

        public string Text
        {
            get
            {
                switch (Place)
                {
                    case PrinterPlace.OtherComputer:
                        return "Máy in ở máy " + Host + (IsThroughPort ? ", thêm vào máy này qua Local Port." : ".");
                    case PrinterPlace.ThisComputer:
                        if (Printer != null) return Printer.IsShared ? "Máy in của máy này, đang share tên \"" + Printer.ShareName + "\"." : "Máy in của máy này, chưa share.";
                        return string.IsNullOrEmpty(Share) ? "Đây là máy này." : "Đây là máy này, nhưng máy này không có máy in tên \"" + Share + "\".";
                    default:
                        return string.Empty;
                }
            }
        }
    }

    public static class PrinterLocator
    {
        /// <param name="target">A printer name, or a path such as \\HOST\Printer.</param>
        public static PrinterLocation Locate(string target, IEnumerable<PrinterInfoModel> installed, Func<string, bool> isThisComputer)
        {
            target = (target ?? string.Empty).Trim();
            if (target.StartsWith(@"\\")) return FromPath(target, installed, isThisComputer);

            var printer = installed.FirstOrDefault(p => target.Equals(p.Name, StringComparison.OrdinalIgnoreCase));
            if (printer == null) return new PrinterLocation();
            if (!(printer.PortName ?? string.Empty).StartsWith(@"\\"))
                return new PrinterLocation { Place = PrinterPlace.ThisComputer, Printer = printer };

            var location = FromPath(printer.PortName, installed, isThisComputer);
            location.IsThroughPort = location.Place == PrinterPlace.OtherComputer;
            if (location.IsThroughPort) location.Printer = printer;
            return location;
        }

        private static PrinterLocation FromPath(string path, IEnumerable<PrinterInfoModel> installed, Func<string, bool> isThisComputer)
        {
            string host, share;
            NetworkTraceService.ParseUncPrinterPath(path, out host, out share);
            if (host.Length == 0) return new PrinterLocation();
            var location = new PrinterLocation { Host = host, Share = share, Place = PrinterPlace.OtherComputer };
            if (!isThisComputer(host)) return location;

            location.Place = PrinterPlace.ThisComputer;
            // Windows opens a shared printer by its share name and by its printer name.
            location.Printer = installed.Where(p => !p.Name.StartsWith(@"\\") && !(p.PortName ?? string.Empty).StartsWith(@"\\"))
                .Where(p => share.Length > 0 && (share.Equals(p.ShareName, StringComparison.OrdinalIgnoreCase) || share.Equals(p.Name, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(p => p.IsShared).FirstOrDefault();
            return location;
        }

        /// <summary>True when a host name or address written in a path is this PC.</summary>
        public static bool IsThisComputer(string host)
        {
            return IsThisComputer(host, Environment.MachineName, LanDiscoveryService.ListOwnAddresses);
        }

        public static bool IsThisComputer(string host, string machineName, Func<ICollection<string>> ownAddresses)
        {
            IPAddress ip;
            if (host == "." || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
            if (IPAddress.TryParse(host, out ip)) return IPAddress.IsLoopback(ip) || ownAddresses().Contains(ip.ToString());
            // A full name such as KETOAN.congty.local starts with the machine name.
            return host.Split('.')[0].Equals(machineName, StringComparison.OrdinalIgnoreCase);
        }
    }
}
