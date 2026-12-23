using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Printer ports through WMI: listing and creating TCP/IP ports, and moving a printer to another port.</summary>
    public static class PrinterPortService
    {
        public static string TcpPortName(string ip, int portNumber)
        {
            return "IP_" + ip + "_" + portNumber;
        }

        public static void CreateTcpPort(string ip, int portNumber)
        {
            using (var portClass = new ManagementClass(Connect(), new ManagementPath("Win32_TCPIPPrinterPort"), null))
            using (var port = portClass.CreateInstance())
            {
                port["Name"] = TcpPortName(ip, portNumber);
                port["HostAddress"] = ip;
                port["PortNumber"] = (uint)portNumber;
                port["Protocol"] = 1u; // RAW
                port["SNMPEnabled"] = false;
                port.Put();
            }
        }

        /// <summary>Address and port number of every TCP/IP port, by port name.</summary>
        public static Dictionary<string, KeyValuePair<string, int>> ListTcpPorts()
        {
            var result = new Dictionary<string, KeyValuePair<string, int>>(StringComparer.OrdinalIgnoreCase);
            using (var searcher = new ManagementObjectSearcher(Connect(), new ObjectQuery("SELECT Name, HostAddress, PortNumber FROM Win32_TCPIPPrinterPort")))
            {
                foreach (ManagementObject port in searcher.Get())
                {
                    string address = port["HostAddress"] as string;
                    if (string.IsNullOrWhiteSpace(address)) continue;
                    result[(string)port["Name"]] = new KeyValuePair<string, int>(address.Trim(), Convert.ToInt32(port["PortNumber"] ?? 9100));
                }
            }
            return result;
        }

        public static void Rebind(string printerName, string portName)
        {
            string escaped = printerName.Replace("\\", "\\\\").Replace("'", "\\'");
            using (var searcher = new ManagementObjectSearcher(Connect(), new ObjectQuery("SELECT * FROM Win32_Printer WHERE Name = '" + escaped + "'")))
            {
                var printer = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                if (printer == null) throw new InvalidOperationException("Không tìm thấy máy in \"" + printerName + "\".");
                printer["PortName"] = portName;
                printer.Put();
            }
        }

        private static ManagementScope Connect()
        {
            var scope = new ManagementScope(@"\\.\root\cimv2");
            scope.Connect();
            return scope;
        }
    }
}
