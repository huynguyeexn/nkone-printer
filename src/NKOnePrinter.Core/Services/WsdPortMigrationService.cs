using System;
using System.Collections.Generic;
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
            string newPortName = PrinterPortService.TcpPortName(cleanIp, portNumber);

            try
            {
                PrinterPortService.CreateTcpPort(cleanIp, portNumber);
                PrinterPortService.Rebind(printerName, newPortName);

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
