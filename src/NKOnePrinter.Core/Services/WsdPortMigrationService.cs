using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    public class WsdPortMigrationService
    {
        private static readonly Regex Ipv4Regex = new Regex(@"\b(?:\d{1,3}\.){3}\d{1,3}\b", RegexOptions.Compiled);

        public List<WsdPrinterItem> DetectWsdPrinters()
        {
            var result = new List<WsdPrinterItem>();
            int err;
            var printers = WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_LOCAL, null, out err);

            foreach (var p in printers)
            {
                if (!string.IsNullOrEmpty(p.PortName) &&
                    p.PortName.StartsWith("WSD-", StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(new WsdPrinterItem
                    {
                        PrinterName = p.Name,
                        CurrentPort = p.PortName,
                        DriverName = p.DriverName,
                        ResolvedIp = TryResolveWsdPortIp(p.PortName),
                        StatusText = p.StatusText
                    });
                }
            }
            return result;
        }

        public OperationResult MigrateWsdPrinterToTcpIp(string printerName, string ipAddress, int portNumber = 9100)
        {
            if (string.IsNullOrWhiteSpace(printerName))
                return OperationResult.Fail("Vui lòng chọn máy in đang dùng WSD Port.");
            if (string.IsNullOrWhiteSpace(ipAddress) || !Ipv4Regex.IsMatch(ipAddress.Trim()))
                return OperationResult.Fail("Vui lòng nhập địa chỉ IPv4 hợp lệ của máy in.");

            string cleanIp = ipAddress.Trim();
            if (portNumber <= 0) portNumber = 9100;
            string newPortName = "IP_" + cleanIp + "_" + portNumber;

            try
            {
                var scope = new ManagementScope(@"\\.\root\cimv2");
                scope.Connect();

                // 1. Create Standard TCP/IP Port
                using (var portClass = new ManagementClass(scope, new ManagementPath("Win32_TCPIPPrinterPort"), null))
                using (var newPort = portClass.CreateInstance())
                {
                    newPort["Name"] = newPortName;
                    newPort["HostAddress"] = cleanIp;
                    newPort["PortNumber"] = (uint)portNumber;
                    newPort["Protocol"] = 1u; // RAW
                    newPort["SNMPEnabled"] = false;
                    newPort.Put();
                }

                // 2. Rebind existing printer to the new TCP/IP port
                string escapedName = printerName.Replace("\\", "\\\\").Replace("'", "\\'");
                var query = new ObjectQuery("SELECT * FROM Win32_Printer WHERE Name = '" + escapedName + "'");
                using (var searcher = new ManagementObjectSearcher(scope, query))
                {
                    var printerObj = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                    if (printerObj == null)
                    {
                        return OperationResult.Fail("Không tìm thấy máy in \"" + printerName + "\" trong WMI.");
                    }

                    printerObj["PortName"] = newPortName;
                    printerObj.Put();
                }

                return OperationResult.Ok(string.Format(
                    "Đã chuyển máy in \"{0}\" từ WSD sang Standard TCP/IP Port ({1}) thành công!",
                    printerName, newPortName));
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Lỗi chuyển đổi WSD sang TCP/IP: " + ex.Message);
            }
        }

        private static string TryResolveWsdPortIp(string wsdPortName)
        {
            try
            {
                string keyPath = @"SYSTEM\CurrentControlSet\Control\Print\Monitors\WSD Port\Ports\" + wsdPortName;
                using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var sub = baseKey.OpenSubKey(keyPath, false))
                {
                    if (sub == null) return string.Empty;
                    foreach (string valName in sub.GetValueNames())
                    {
                        object val = sub.GetValue(valName);
                        if (val != null)
                        {
                            var match = Ipv4Regex.Match(val.ToString());
                            if (match.Success) return match.Value;
                        }
                    }
                }
            }
            catch
            {
            }
            return string.Empty;
        }
    }
}
