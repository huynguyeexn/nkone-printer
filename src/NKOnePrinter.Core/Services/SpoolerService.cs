using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    public class SpoolerService
    {
        public List<PrinterInfoModel> ListLocalAndConnectedPrinters()
        {
            int err;
            return WinSpoolNative.EnumeratePrinters(
                WinSpoolNative.PRINTER_ENUM_LOCAL | WinSpoolNative.PRINTER_ENUM_CONNECTIONS,
                null, out err);
        }

        public List<PrintJobInfoModel> ListAllPrintJobs()
        {
            var allJobs = new List<PrintJobInfoModel>();
            var printers = ListLocalAndConnectedPrinters();
            foreach (var p in printers)
            {
                int err;
                var jobs = WinSpoolNative.EnumerateJobs(p.Name, out err);
                allJobs.AddRange(jobs);
            }
            return allJobs;
        }

        public OperationResult CancelJob(string printerName, uint jobId)
        {
            var defaults = new WinSpoolNative.PRINTER_DEFAULTS
            {
                DesiredAccess = WinSpoolNative.PRINTER_ACCESS_ADMINISTER
            };

            IntPtr hPrinter;
            if (!WinSpoolNative.OpenPrinter(printerName, out hPrinter, ref defaults))
            {
                if (!WinSpoolNative.OpenPrinter(printerName, out hPrinter, IntPtr.Zero))
                {
                    int openErr = Marshal.GetLastWin32Error();
                    return OperationResult.Fail("Không mở được máy in để hủy job: " + ErrorCodeCatalog.Lookup(openErr).SummaryVi, openErr);
                }
            }

            try
            {
                if (WinSpoolNative.SetJob(hPrinter, jobId, 0, IntPtr.Zero, WinSpoolNative.JOB_CONTROL_DELETE))
                {
                    return OperationResult.Ok(string.Format("Đã xóa lệnh in ID {0} trên {1}.", jobId, printerName));
                }

                int err = Marshal.GetLastWin32Error();
                return OperationResult.Fail("Không xóa được job ID " + jobId + ": " + ErrorCodeCatalog.Lookup(err).SummaryVi, err);
            }
            finally
            {
                WinSpoolNative.ClosePrinter(hPrinter);
            }
        }

        public OperationResult RestartSpooler()
        {
            try
            {
                using (var sc = new ServiceController("Spooler"))
                {
                    if (sc.Status != ServiceControllerStatus.Stopped && sc.Status != ServiceControllerStatus.StopPending)
                    {
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
                    }
                    sc.Start();
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
                }
                return OperationResult.Ok("Đã khởi động lại dịch vụ Print Spooler thành công.");
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Lỗi khi khởi động lại Print Spooler: " + ex.Message);
            }
        }

        public OperationResult ResetSpoolerAndClearQueue(bool clearDriverCacheX64 = false)
        {
            int deletedJobs = 0;
            int deletedCache = 0;

            try
            {
                using (var sc = new ServiceController("Spooler"))
                {
                    if (sc.Status != ServiceControllerStatus.Stopped)
                    {
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
                    }

                    string sys32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
                    string printersDir = Path.Combine(sys32, @"spool\PRINTERS");
                    if (Directory.Exists(printersDir))
                    {
                        foreach (string file in Directory.GetFiles(printersDir))
                        {
                            try { File.Delete(file); deletedJobs++; } catch { }
                        }
                    }

                    if (clearDriverCacheX64)
                    {
                        string cacheDir = Path.Combine(sys32, @"spool\drivers\x64\3");
                        if (Directory.Exists(cacheDir))
                        {
                            foreach (string file in Directory.GetFiles(cacheDir))
                            {
                                try { File.Delete(file); deletedCache++; } catch { }
                            }
                        }
                    }

                    sc.Start();
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
                }

                return OperationResult.Ok(string.Format(
                    "Đã reset Spooler thành công! Đã xóa {0} file hàng đợi{1}.",
                    deletedJobs,
                    clearDriverCacheX64 ? string.Format(" và {0} file cache driver x64\\3", deletedCache) : string.Empty));
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Lỗi khi dọn Spooler: " + ex.Message);
            }
        }

        public ServiceStatusModel GetSpoolerMetrics()
        {
            var model = new ServiceStatusModel { ServiceName = "Spooler", DisplayName = "Print Spooler" };
            try
            {
                using (var sc = new ServiceController("Spooler"))
                {
                    model.Status = sc.Status.ToString();
                    model.StartType = sc.StartType.ToString();
                    model.Health = sc.Status == ServiceControllerStatus.Running ? CheckStatus.Ok : CheckStatus.Error;
                }

                var proc = Process.GetProcessesByName("spoolsv").FirstOrDefault();
                if (proc != null)
                {
                    model.ProcessId = proc.Id;
                    model.WorkingSetMb = Math.Round(proc.WorkingSet64 / (1024.0 * 1024.0), 1);
                }
            }
            catch (Exception ex)
            {
                model.Status = "Error: " + ex.Message;
                model.Health = CheckStatus.Error;
            }
            return model;
        }
    }
}
