using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Finds printers that point to an IP their host no longer has, and points them to the host again.</summary>
    public class HostRelocationService
    {
        private const int SmbPort = 445;

        private readonly IHostProbe _probe;
        private readonly HostIdentityService _identity;
        private readonly CredentialService _credentials;
        private readonly DesktopUserService _desktopUser;

        public HostRelocationService(IHostProbe probe, HostIdentityService identity, CredentialService credentials, DesktopUserService desktopUser)
        {
            _probe = probe;
            _identity = identity;
            _credentials = credentials;
            _desktopUser = desktopUser;
        }

        /// <summary>Works out what a printer points to, or null for USB and other printers without a network address.</summary>
        public static PrinterAddress Classify(string printerName, string portName, IDictionary<string, KeyValuePair<string, int>> tcpPorts)
        {
            string host, share;
            if (printerName != null && printerName.StartsWith(@"\\"))
            {
                NetworkTraceService.ParseUncPrinterPath(printerName, out host, out share);
                return new PrinterAddress { PrinterName = printerName, Kind = PrinterAddressKind.Smb, Address = host, ShareName = share, TcpPort = SmbPort };
            }
            if (portName != null && portName.StartsWith(@"\\"))
            {
                NetworkTraceService.ParseUncPrinterPath(portName, out host, out share);
                return new PrinterAddress { PrinterName = printerName, Kind = PrinterAddressKind.LocalPort, Address = host, ShareName = share, TcpPort = SmbPort };
            }
            KeyValuePair<string, int> port;
            if (portName != null && tcpPorts.TryGetValue(portName, out port))
            {
                return new PrinterAddress { PrinterName = printerName, Kind = PrinterAddressKind.TcpIp, Address = port.Key, TcpPort = port.Value };
            }
            return null;
        }

        public List<PrinterAddress> ListNetworkPrinters()
        {
            int err;
            var tcpPorts = PrinterPortService.ListTcpPorts();
            var printers = WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_LOCAL | WinSpoolNative.PRINTER_ENUM_CONNECTIONS, null, out err)
                .Select(p => Classify(p.Name, p.PortName, tcpPorts))
                .Concat(_desktopUser.ListOtherUserConnections().Select(c => Classify(c, null, tcpPorts)));
            return printers.Where(p => p != null)
                .GroupBy(p => p.PrinterName, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        }

        public RelocationItem Check(PrinterAddress printer)
        {
            var item = new RelocationItem { Printer = printer };
            if (!IsIpv4(printer.Address))
            {
                // Windows looks a name up again on every use, so these follow the host on their own.
                item.Status = CheckStatus.Ok;
                item.Message = "Trỏ theo tên máy, không bị ảnh hưởng khi Host đổi IP.";
                return item;
            }

            var known = _identity.FindByIp(printer.Address);
            bool answers = _probe.IsPortOpen(printer.Address, printer.TcpPort);
            if (answers && (known == null || HostIdentityService.IsSameMachine(_probe, known, printer.Address) != false))
            {
                Learn(printer, known);
                item.Status = CheckStatus.Ok;
                item.Message = "Địa chỉ IP vẫn đúng.";
                return item;
            }

            string problem = answers
                ? "IP " + printer.Address + " giờ là của máy khác."
                : "IP " + printer.Address + " không trả lời.";
            var found = known != null ? FindKnown(printer, known) : FindByShare(printer);
            if (found.Count == 1)
            {
                item.Status = CheckStatus.Error;
                item.NewAddress = found[0];
                item.Message = problem + " Đã tìm thấy " + (known != null ? "đúng máy cũ" : "một máy có cùng tên share") + " tại " + found[0] + ".";
            }
            else
            {
                item.Status = CheckStatus.Warning;
                item.Message = problem + (found.Count > 1
                    ? " Có nhiều máy cùng tên share: " + string.Join(", ", found) + ". Hãy nhập địa chỉ đúng."
                    : " Không tìm thấy máy ở địa chỉ khác, có thể máy đang tắt.");
            }
            return item;
        }

        /// <summary>Points a printer to a new address. The old port or connection stays until the new one is in place.</summary>
        public OperationResult Repoint(PrinterAddress printer, string newAddress)
        {
            newAddress = (newAddress ?? string.Empty).Trim().TrimStart('\\');
            if (!ConnectionFileService.IsValidHostName(newAddress) && !IsIpv4(newAddress))
                return OperationResult.Fail("Hãy nhập tên máy hoặc địa chỉ IP mới.");
            if (newAddress.Equals(printer.Address, StringComparison.OrdinalIgnoreCase))
                return OperationResult.Fail("Địa chỉ mới trùng với địa chỉ cũ.");
            if (!_probe.IsPortOpen(newAddress, printer.TcpPort))
                return OperationResult.Fail("Máy " + newAddress + " không trả lời ở cổng " + printer.TcpPort + ", chưa thay đổi gì.");

            try
            {
                if (printer.Kind == PrinterAddressKind.TcpIp)
                {
                    PrinterPortService.CreateTcpPort(newAddress, printer.TcpPort);
                    PrinterPortService.Rebind(printer.PrinterName, PrinterPortService.TcpPortName(newAddress, printer.TcpPort));
                }
                else
                {
                    // The saved password belongs to the old address and Windows does not let an app read it back.
                    var login = _credentials.TestSmbLogin(newAddress);
                    if (!login.Success)
                        return OperationResult.Fail("Cần lưu tài khoản cho địa chỉ mới " + newAddress + " trước khi trỏ lại. " + login.Message, login.Win32ErrorCode);

                    string newPath = @"\\" + newAddress + @"\" + printer.ShareName;
                    if (printer.Kind == PrinterAddressKind.LocalPort)
                    {
                        int portError;
                        if (!WinSpoolNative.AddLocalPortNative(newPath, out portError))
                            return OperationResult.Fail("Không tạo được cổng " + newPath + ": " + ErrorCodeCatalog.Lookup(portError).SummaryVi, portError);
                        PrinterPortService.Rebind(printer.PrinterName, newPath);
                    }
                    else
                    {
                        var moved = MoveSmbConnection(printer.PrinterName, newPath);
                        if (!moved.Success) return moved;
                    }
                }
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Không trỏ lại được máy in: " + ex.Message);
            }

            string ip = _probe.Resolve(newAddress).FirstOrDefault();
            _identity.Remember(_probe.GetComputerName(newAddress), ip, ip == null ? null : _probe.GetMacAddress(ip));
            return OperationResult.Ok("Đã trỏ \"" + printer.PrinterName + "\" sang " + newAddress + ".",
                "Để không bị lại, hãy đặt IP cố định cho máy này trên router.");
        }

        private OperationResult MoveSmbConnection(string oldPath, string newPath)
        {
            bool wasDefault = oldPath.Equals(WinSpoolNative.GetDefaultPrinterName(), StringComparison.OrdinalIgnoreCase);
            if (!WinSpoolNative.AddPrinterConnection(newPath))
            {
                int err = Marshal.GetLastWin32Error();
                return OperationResult.Fail("Không kết nối được " + newPath + ": " + ErrorCodeCatalog.Lookup(err).SummaryVi, err);
            }
            var handOver = _desktopUser.HandOverConnection(newPath);
            if (!handOver.Success) return handOver;
            if (wasDefault) WinSpoolNative.SetDefaultPrinter(newPath);
            var removed = _desktopUser.RemoveConnection(oldPath);
            if (!removed.Success) AppLogBus.Emit("PRINTER", removed.Message);
            return OperationResult.Ok(string.Empty);
        }

        private void Learn(PrinterAddress printer, KnownHost known)
        {
            string name = printer.Kind == PrinterAddressKind.TcpIp ? null : _probe.GetComputerName(printer.Address);
            string mac = _probe.GetMacAddress(printer.Address);
            _identity.Remember(name ?? (known == null ? null : known.HostName), printer.Address, mac ?? (known == null ? null : known.MacAddress));
        }

        private List<string> FindKnown(PrinterAddress printer, KnownHost known)
        {
            if (!string.IsNullOrEmpty(known.HostName))
            {
                bool nameWorks = _probe.Resolve(known.HostName).Any(ip => ip != printer.Address
                    && _probe.IsPortOpen(ip, printer.TcpPort)
                    && HostIdentityService.IsSameMachine(_probe, known, ip) != false);
                // Prefer the name: the printer then survives the next IP change as well.
                if (nameWorks) return new List<string> { known.HostName };
            }
            return _probe.FindOpenPort(printer.Address, printer.TcpPort)
                .Where(ip => ip != printer.Address && HostIdentityService.IsSameMachine(_probe, known, ip) == true)
                .Take(1).ToList();
        }

        private List<string> FindByShare(PrinterAddress printer)
        {
            // A plain network printer that was never seen working has nothing to recognise it by.
            if (printer.Kind == PrinterAddressKind.TcpIp) return new List<string>();
            return _probe.FindOpenPort(printer.Address, printer.TcpPort)
                .Where(ip => ip != printer.Address && _probe.ListShareNames(ip).Contains(printer.ShareName, StringComparer.OrdinalIgnoreCase))
                .ToList();
        }

        public static bool IsIpv4(string text)
        {
            IPAddress ip;
            return text != null && text.Count(c => c == '.') == 3 && IPAddress.TryParse(text, out ip) && ip.AddressFamily == AddressFamily.InterNetwork;
        }
    }
}
