using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Native
{
    public static class WinSpoolNative
    {
        public const uint PRINTER_ENUM_LOCAL = 0x00000002;
        public const uint PRINTER_ENUM_CONNECTIONS = 0x00000004;
        public const uint PRINTER_ENUM_NAME = 0x00000008;
        public const uint PRINTER_ENUM_SHARED = 0x00000020;

        public const uint PRINTER_ATTRIBUTE_SHARED = 0x00000008;
        public const uint PRINTER_ATTRIBUTE_NETWORK = 0x00000010;
        public const uint PRINTER_ATTRIBUTE_WORK_OFFLINE = 0x00000400;
        /// <summary>Set when "Enable advanced printing features" is off.</summary>
        public const uint PRINTER_ATTRIBUTE_RAW_ONLY = 0x00001000;
        public const uint PRINTER_CONTROL_RESUME = 2;

        public const uint JOB_CONTROL_CANCEL = 3;
        public const uint JOB_CONTROL_DELETE = 5;

        public const uint SERVER_ACCESS_ADMINISTER = 0x00000001;
        public const uint PRINTER_ACCESS_ADMINISTER = 0x00000004;
        public const uint PRINTER_ACCESS_USE = 0x00000008;
        public const uint DPD_DELETE_UNUSED_FILES = 0x00000001;
        public const uint DPD_DELETE_ALL_FILES = 0x00000004;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct PRINTER_DEFAULTS
        {
            public string pDatatype;
            public IntPtr pDevMode;
            public uint DesiredAccess;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct PRINTER_INFO_2
        {
            public string pServerName;
            public string pPrinterName;
            public string pShareName;
            public string pPortName;
            public string pDriverName;
            public string pComment;
            public string pLocation;
            public IntPtr pDevMode;
            public string pSepFile;
            public string pPrintProcessor;
            public string pDatatype;
            public string pParameters;
            public IntPtr pSecurityDescriptor;
            public uint Attributes;
            public uint Priority;
            public uint DefaultPriority;
            public uint StartTime;
            public uint UntilTime;
            public uint Status;
            public uint cJobs;
            public uint AveragePPM;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DRIVER_INFO_3
        {
            public uint cVersion;
            public string pName;
            public string pEnvironment;
            public string pDriverPath;
            public string pDataFile;
            public string pConfigFile;
            public string pHelpFile;
            public string pDependentFiles;
            public string pMonitorName;
            public string pDefaultDataType;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct JOB_INFO_2
        {
            public uint JobId;
            public string pPrinterName;
            public string pMachineName;
            public string pUserName;
            public string pDocument;
            public string pNotifyName;
            public string pDatatype;
            public string pPrintProcessor;
            public string pParameters;
            public string pDriverName;
            public IntPtr pDevMode;
            public string pStatus;
            public IntPtr pSecurityDescriptor;
            public uint Status;
            public uint Priority;
            public uint Position;
            public uint StartTime;
            public uint UntilTime;
            public uint TotalPages;
            public uint Size;
            public SYSTEMTIME Submitted;
            public uint Time;
            public uint PagesPrinted;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEMTIME
        {
            public ushort wYear;
            public ushort wMonth;
            public ushort wDayOfWeek;
            public ushort wDay;
            public ushort wHour;
            public ushort wMinute;
            public ushort wSecond;
            public ushort wMilliseconds;
        }

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, ref PRINTER_DEFAULTS pDefault);

        [DllImport("winspool.drv", SetLastError = true)]
        public static extern bool ClosePrinter(IntPtr hPrinter);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool EnumPrinters(
            uint Flags,
            string Name,
            uint Level,
            IntPtr pPrinterEnum,
            uint cbBuf,
            out uint pcbNeeded,
            out uint pcReturned);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool EnumPrinterDrivers(
            string pName,
            string pEnvironment,
            uint Level,
            IntPtr pDriverInfo,
            uint cbBuf,
            out uint pcbNeeded,
            out uint pcReturned);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool EnumJobs(
            IntPtr hPrinter,
            uint FirstJob,
            uint NoJobs,
            uint Level,
            IntPtr pJob,
            uint cbBuf,
            out uint pcbNeeded,
            out uint pcReturned);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetJob(
            IntPtr hPrinter,
            uint JobId,
            uint Level,
            IntPtr pJob,
            uint Command);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool AddPrinterConnection(string pName);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr AddPrinter(string pName, uint Level, ref PRINTER_INFO_2 pPrinter);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool DeletePrinter(IntPtr hPrinter);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool DeletePrinterDriverEx(
            string pName,
            string pEnvironment,
            string pDriverName,
            uint dwDeleteFlag,
            uint dwVersionFlag);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool XcvData(
            IntPtr hXcv,
            string pszDataName,
            IntPtr pInputData,
            uint cbInputData,
            IntPtr pOutputData,
            uint cbOutputData,
            out uint pcbOutputNeeded,
            out uint pdwStatus);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool DeletePrinterConnection(string pName);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool GetPrinter(IntPtr hPrinter, uint Level, IntPtr pPrinter, uint cbBuf, out uint pcbNeeded);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetPrinter(IntPtr hPrinter, uint Level, IntPtr pPrinter, uint Command);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool GetDefaultPrinter(StringBuilder pszBuffer, ref int pcchBuffer);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetDefaultPrinter(string pszPrinter);

        public static string GetDefaultPrinterName()
        {
            int size = 512;
            var name = new StringBuilder(size);
            return GetDefaultPrinter(name, ref size) ? name.ToString() : null;
        }

        public static List<PrinterInfoModel> EnumeratePrinters(uint flags, string serverName, out int lastError)
        {
            lastError = 0;
            var result = new List<PrinterInfoModel>();
            uint cbNeeded;
            uint cReturned;

            bool isEmptyList = EnumPrinters(flags, serverName, 2, IntPtr.Zero, 0, out cbNeeded, out cReturned);
            if (cbNeeded == 0)
            {
                // A call that succeeds leaves an old error code behind.
                lastError = isEmptyList ? 0 : Marshal.GetLastWin32Error();
                return result;
            }

            IntPtr buffer = Marshal.AllocHGlobal((int)cbNeeded);
            try
            {
                if (!EnumPrinters(flags, serverName, 2, buffer, cbNeeded, out cbNeeded, out cReturned))
                {
                    lastError = Marshal.GetLastWin32Error();
                    return result;
                }

                int structSize = Marshal.SizeOf(typeof(PRINTER_INFO_2));
                IntPtr current = buffer;
                for (int i = 0; i < cReturned; i++)
                {
                    var info = (PRINTER_INFO_2)Marshal.PtrToStructure(current, typeof(PRINTER_INFO_2));
                    result.Add(new PrinterInfoModel
                    {
                        Name = info.pPrinterName ?? string.Empty,
                        ShareName = info.pShareName ?? string.Empty,
                        ServerName = info.pServerName ?? string.Empty,
                        PortName = info.pPortName ?? string.Empty,
                        DriverName = info.pDriverName ?? string.Empty,
                        PrintProcessor = info.pPrintProcessor ?? string.Empty,
                        StatusCode = info.Status,
                        StatusText = FormatPrinterStatus(info.Status),
                        JobCount = info.cJobs,
                        IsShared = (info.Attributes & PRINTER_ATTRIBUTE_SHARED) != 0,
                        IsNetwork = (info.Attributes & PRINTER_ATTRIBUTE_NETWORK) != 0,
                        IsWorkOffline = (info.Attributes & PRINTER_ATTRIBUTE_WORK_OFFLINE) != 0,
                        UsesAdvancedPrinting = (info.Attributes & PRINTER_ATTRIBUTE_RAW_ONLY) == 0
                    });
                    current = IntPtr.Add(current, structSize);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }

            return result;
        }

        public static List<DriverInfoModel> EnumerateDrivers(string serverName, string environment, out int lastError)
        {
            lastError = 0;
            var result = new List<DriverInfoModel>();
            uint cbNeeded;
            uint cReturned;

            EnumPrinterDrivers(serverName, environment, 3, IntPtr.Zero, 0, out cbNeeded, out cReturned);
            int probeErr = Marshal.GetLastWin32Error();
            if (cbNeeded == 0)
            {
                if (probeErr != 0 && probeErr != 122) // 122 = ERROR_INSUFFICIENT_BUFFER
                {
                    lastError = probeErr;
                }
                return result;
            }

            IntPtr buffer = Marshal.AllocHGlobal((int)cbNeeded);
            try
            {
                if (!EnumPrinterDrivers(serverName, environment, 3, buffer, cbNeeded, out cbNeeded, out cReturned))
                {
                    lastError = Marshal.GetLastWin32Error();
                    return result;
                }

                int structSize = Marshal.SizeOf(typeof(DRIVER_INFO_3));
                IntPtr current = buffer;
                for (int i = 0; i < cReturned; i++)
                {
                    var info = (DRIVER_INFO_3)Marshal.PtrToStructure(current, typeof(DRIVER_INFO_3));
                    result.Add(new DriverInfoModel
                    {
                        Name = info.pName ?? string.Empty,
                        Environment = info.pEnvironment ?? environment ?? string.Empty,
                        Version = info.cVersion,
                        DriverPath = info.pDriverPath ?? string.Empty,
                        DataFile = info.pDataFile ?? string.Empty,
                        ConfigFile = info.pConfigFile ?? string.Empty
                    });
                    current = IntPtr.Add(current, structSize);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }

            return result;
        }

        public static List<PrintJobInfoModel> EnumerateJobs(string printerName, out int lastError)
        {
            lastError = 0;
            var result = new List<PrintJobInfoModel>();
            IntPtr hPrinter;
            if (!OpenPrinter(printerName, out hPrinter, IntPtr.Zero))
            {
                lastError = Marshal.GetLastWin32Error();
                return result;
            }

            try
            {
                uint cbNeeded;
                uint cReturned;
                EnumJobs(hPrinter, 0, 128, 2, IntPtr.Zero, 0, out cbNeeded, out cReturned);
                if (cbNeeded == 0)
                {
                    return result;
                }

                IntPtr buffer = Marshal.AllocHGlobal((int)cbNeeded);
                try
                {
                    if (!EnumJobs(hPrinter, 0, 128, 2, buffer, cbNeeded, out cbNeeded, out cReturned))
                    {
                        lastError = Marshal.GetLastWin32Error();
                        return result;
                    }

                    int structSize = Marshal.SizeOf(typeof(JOB_INFO_2));
                    IntPtr current = buffer;
                    for (int i = 0; i < cReturned; i++)
                    {
                        var job = (JOB_INFO_2)Marshal.PtrToStructure(current, typeof(JOB_INFO_2));
                        result.Add(new PrintJobInfoModel
                        {
                            JobId = job.JobId,
                            PrinterName = printerName,
                            DocumentName = job.pDocument ?? "(Không rõ)",
                            UserName = job.pUserName ?? string.Empty,
                            StatusCode = job.Status,
                            StatusText = FormatJobStatus(job.Status, job.pStatus),
                            TotalPages = job.TotalPages,
                            PagesPrinted = job.PagesPrinted,
                            SizeBytes = job.Size,
                            IsSuspectedStuck = IsStuck(job.Status, job.Size),
                            IsWaitingForPrinter = IsWaitingForPrinter(job.Status)
                        });
                        current = IntPtr.Add(current, structSize);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                ClosePrinter(hPrinter);
            }

            return result;
        }

        public static bool AddLocalPortNative(string portName, out int win32Error)
        {
            win32Error = 0;
            var defaults = new PRINTER_DEFAULTS
            {
                pDatatype = null,
                pDevMode = IntPtr.Zero,
                DesiredAccess = SERVER_ACCESS_ADMINISTER
            };

            IntPtr hXcv;
            if (!OpenPrinter(",XcvMonitor Local Port", out hXcv, ref defaults))
            {
                win32Error = Marshal.GetLastWin32Error();
                return false;
            }

            try
            {
                byte[] portBytes = Encoding.Unicode.GetBytes(portName + "\0");
                IntPtr pInput = Marshal.AllocHGlobal(portBytes.Length);
                try
                {
                    Marshal.Copy(portBytes, 0, pInput, portBytes.Length);
                    uint needed;
                    uint status;
                    bool ok = XcvData(hXcv, "AddPort", pInput, (uint)portBytes.Length, IntPtr.Zero, 0, out needed, out status);
                    if (!ok)
                    {
                        win32Error = Marshal.GetLastWin32Error();
                        return false;
                    }
                    if (status != 0 && status != 183) // 183 = ERROR_ALREADY_EXISTS
                    {
                        win32Error = (int)status;
                        return false;
                    }
                    return true;
                }
                finally
                {
                    Marshal.FreeHGlobal(pInput);
                }
            }
            finally
            {
                ClosePrinter(hXcv);
            }
        }

        /// <summary>Offline, out of paper, or waiting for somebody at the printer.</summary>
        public static bool IsWaitingForPrinter(uint jobStatus)
        {
            return (jobStatus & (0x00000020 | 0x00000040 | 0x00000400)) != 0;
        }

        /// <summary>An error, blocked by the driver, or spooling without any data.</summary>
        public static bool IsStuck(uint jobStatus, uint size)
        {
            return !IsWaitingForPrinter(jobStatus)
                && ((jobStatus & (0x00000002 | 0x00000200)) != 0 || ((jobStatus & 0x00000008) != 0 && size == 0));
        }

        public static string FormatPrinterStatus(uint status)
        {
            if (status == 0) return "Sẵn sàng";
            var parts = new List<string>();
            if ((status & 0x00000001) != 0) parts.Add("tạm dừng");
            if ((status & 0x00000008) != 0) parts.Add("kẹt giấy");
            if ((status & 0x00000010) != 0) parts.Add("hết giấy");
            if ((status & 0x00000040) != 0) parts.Add("lỗi khay giấy");
            if ((status & 0x00000800) != 0) parts.Add("khay ra đầy");
            if ((status & 0x00020000) != 0) parts.Add("sắp hết mực");
            if ((status & 0x00040000) != 0) parts.Add("hết mực");
            if ((status & 0x00100000) != 0) parts.Add("cần người xử lý tại máy");
            if ((status & 0x00400000) != 0) parts.Add("nắp máy đang mở");
            if ((status & 0x00000080) != 0) parts.Add("Offline");
            if ((status & 0x00000400) != 0) parts.Add("đang in");
            if ((status & 0x00000002) != 0) parts.Add("báo lỗi");
            return parts.Count > 0 ? string.Join(", ", parts) : string.Format("mã 0x{0:X}", status);
        }

        public static string FormatJobStatus(uint status, string customStatus)
        {
            if (!string.IsNullOrWhiteSpace(customStatus)) return customStatus;
            if (status == 0) return "Đang xếp hàng";
            var parts = new List<string>();
            if ((status & 0x00000001) != 0) parts.Add("Tạm dừng");
            if ((status & 0x00000002) != 0) parts.Add("Lỗi");
            if ((status & 0x00000004) != 0) parts.Add("Đang xóa");
            if ((status & 0x00000008) != 0) parts.Add("Đang ghi vào hàng đợi");
            if ((status & 0x00000010) != 0) parts.Add("Đang in");
            if ((status & 0x00000020) != 0) parts.Add("Offline");
            if ((status & 0x00000040) != 0) parts.Add("Hết giấy");
            if ((status & 0x00000080) != 0) parts.Add("Đã in");
            if ((status & 0x00000200) != 0) parts.Add("Bị driver chặn");
            if ((status & 0x00000400) != 0) parts.Add("Cần người xử lý tại máy in");
            return parts.Count > 0 ? string.Join(", ", parts) : string.Format("Status(0x{0:X})", status);
        }
    }
}
