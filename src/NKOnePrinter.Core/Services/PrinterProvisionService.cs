using System;
using System.Management;
using System.Runtime.InteropServices;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    public class PrinterProvisionService
    {
        private readonly RegistryAuditService _registryAudit;

        public PrinterProvisionService(RegistryAuditService registryAudit)
        {
            _registryAudit = registryAudit;
        }

        /// <summary>
        /// Method 1: Standard SMB Point & Print connection (\\Host\Share)
        /// </summary>
        public OperationResult AddSmbSharePrinter(string uncPrinterPath)
        {
            if (string.IsNullOrWhiteSpace(uncPrinterPath) || !uncPrinterPath.StartsWith(@"\\"))
                return OperationResult.Fail("Đường dẫn máy in phải có dạng \\\\TenMayChu\\TenMayIn.");

            if (WinSpoolNative.AddPrinterConnection(uncPrinterPath.Trim()))
            {
                return OperationResult.Ok("Đã kết nối máy in share " + uncPrinterPath + " thành công!");
            }

            int err = Marshal.GetLastWin32Error();
            var info = ErrorCodeCatalog.Lookup(err);
            return OperationResult.Fail(
                string.Format("Kết nối SMB thất bại ({0}): {1}", info.HexCode, info.SummaryVi),
                err,
                info.RootCauseVi);
        }

        /// <summary>
        /// Method 2: Local Port fallback (creates Local Port named \\Host\Share and binds to local driver).
        /// Ideal for Canon LBP2900 CAPT when Point & Print fails.
        /// </summary>
        public OperationResult AddLocalPortSharePrinter(string displayPrinterName, string uncSharePortName, string driverName)
        {
            if (string.IsNullOrWhiteSpace(displayPrinterName))
                return OperationResult.Fail("Vui lòng nhập tên hiển thị cho máy in.");
            if (string.IsNullOrWhiteSpace(uncSharePortName))
                return OperationResult.Fail("Vui lòng nhập tên Local Port (ví dụ \\\\Host\\Canon LBP2900).");
            if (string.IsNullOrWhiteSpace(driverName))
                return OperationResult.Fail("Vui lòng chọn Driver đã cài trên máy.");

            int portErr;
            bool portCreated = WinSpoolNative.AddLocalPortNative(uncSharePortName.Trim(), out portErr);
            if (!portCreated)
            {
                var info = ErrorCodeCatalog.Lookup(portErr);
                return OperationResult.Fail(
                    string.Format("Không thể tạo Local Port \"{0}\" ({1}): {2}", uncSharePortName, info.HexCode, info.SummaryVi),
                    portErr,
                    "Nếu thiếu Local Port, hãy chạy One-Click Fix 0x0000070d và Restart Spooler trước.");
            }

            return CreateLocalPrinterWithPort(displayPrinterName.Trim(), uncSharePortName.Trim(), driverName.Trim());
        }

        /// <summary>
        /// Method 3: Standard TCP/IP Port (direct network printer via IP:9100)
        /// </summary>
        public OperationResult AddTcpIpPrinter(string displayPrinterName, string ipAddress, int portNumber, string driverName)
        {
            if (string.IsNullOrWhiteSpace(displayPrinterName))
                return OperationResult.Fail("Vui lòng nhập tên máy in.");
            if (string.IsNullOrWhiteSpace(ipAddress))
                return OperationResult.Fail("Vui lòng nhập địa chỉ IP máy in.");
            if (string.IsNullOrWhiteSpace(driverName))
                return OperationResult.Fail("Vui lòng chọn Driver đã cài trên máy.");

            if (portNumber <= 0) portNumber = 9100;
            string portName = "IP_" + ipAddress.Trim() + "_" + portNumber;

            try
            {
                var scope = new ManagementScope(@"\\.\root\cimv2");
                scope.Connect();
                using (var portClass = new ManagementClass(scope, new ManagementPath("Win32_TCPIPPrinterPort"), null))
                using (var newPort = portClass.CreateInstance())
                {
                    newPort["Name"] = portName;
                    newPort["HostAddress"] = ipAddress.Trim();
                    newPort["PortNumber"] = (uint)portNumber;
                    newPort["Protocol"] = 1u; // RAW
                    newPort["SNMPEnabled"] = false;
                    newPort.Put();
                }
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Không thể tạo Standard TCP/IP Port: " + ex.Message);
            }

            return CreateLocalPrinterWithPort(displayPrinterName.Trim(), portName, driverName.Trim());
        }

        private OperationResult CreateLocalPrinterWithPort(string printerName, string portName, string driverName)
        {
            var info2 = new WinSpoolNative.PRINTER_INFO_2
            {
                pPrinterName = printerName,
                pPortName = portName,
                pDriverName = driverName,
                pPrintProcessor = "winprint",
                pDatatype = "RAW"
            };

            IntPtr hPrinter = WinSpoolNative.AddPrinter(null, 2, ref info2);
            if (hPrinter != IntPtr.Zero)
            {
                WinSpoolNative.ClosePrinter(hPrinter);
                return OperationResult.Ok(string.Format("Đã thêm máy in \"{0}\" qua cổng \"{1}\" (Driver: {2}) thành công!",
                    printerName, portName, driverName));
            }

            int err = Marshal.GetLastWin32Error();
            var errInfo = ErrorCodeCatalog.Lookup(err);
            return OperationResult.Fail(
                string.Format("AddPrinter thất bại ({0}): {1}", errInfo.HexCode, errInfo.SummaryVi),
                err,
                errInfo.RootCauseVi);
        }
    }
}
