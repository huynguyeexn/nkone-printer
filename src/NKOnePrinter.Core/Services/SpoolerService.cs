using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    public class SpoolerService
    {
        private const int ErrorNotSupported = 50;
        private const int SharedAttribute = (int)WinSpoolNative.PRINTER_ATTRIBUTE_SHARED;

        private static int _plannedStops;

        /// <summary>True while the app itself has the Spooler stopped, so that the watcher does not interfere.</summary>
        public static bool IsPlannedStop { get { return _plannedStops > 0; } }

        private static OperationResult DuringPlannedStop(Func<OperationResult> action)
        {
            System.Threading.Interlocked.Increment(ref _plannedStops);
            try { return action(); }
            finally { System.Threading.Interlocked.Decrement(ref _plannedStops); }
        }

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

        public List<PrintJobInfoModel> ListLocalPrintJobs()
        {
            int err;
            return WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_LOCAL, null, out err)
                .Where(p => p.JobCount > 0)
                .SelectMany(p => WinSpoolNative.EnumerateJobs(p.Name, out err))
                .ToList();
        }

        public OperationResult ClearPrinterJobs(string printerName)
        {
            return ChangePrinter(printerName, handle => WinSpoolNative.SetPrinter(handle, 0, IntPtr.Zero, 3), // PRINTER_CONTROL_PURGE
                "Đã xóa mọi lệnh in đang chờ của \"" + printerName + "\".");
        }

        public OperationResult ResumePrinter(string printerName)
        {
            return ChangePrinter(printerName, handle => WinSpoolNative.SetPrinter(handle, 0, IntPtr.Zero, WinSpoolNative.PRINTER_CONTROL_RESUME),
                "Đã cho \"" + printerName + "\" in tiếp.");
        }

        /// <summary>Clears "Use Printer Offline".</summary>
        public OperationResult SetPrinterOnline(string printerName)
        {
            return EditPrinter(printerName, buffer => SetAttributes(buffer, a => a & ~(int)WinSpoolNative.PRINTER_ATTRIBUTE_WORK_OFFLINE),
                "Đã tắt chế độ Use Printer Offline của \"" + printerName + "\".");
        }

        /// <summary>Clears "Enable advanced printing features", which Microsoft suggests for slow or missing output.</summary>
        public OperationResult DisableAdvancedPrinting(string printerName)
        {
            return EditPrinter(printerName, buffer => SetAttributes(buffer, a => a | (int)WinSpoolNative.PRINTER_ATTRIBUTE_RAW_ONLY),
                "Đã tắt in nâng cao của \"" + printerName + "\". Muốn bật lại: Printer properties, tab Advanced, Enable advanced printing features.");
        }

        public OperationResult SwitchDriver(string printerName, string driverName)
        {
            IntPtr name = Marshal.StringToHGlobalUni(driverName);
            try
            {
                string done = "Máy in \"" + printerName + "\" đã dùng driver \"" + driverName + "\".";
                Action<IntPtr> useDriver = buffer =>
                {
                    Marshal.WriteIntPtr(buffer, Offset("pDriverName"), name);
                    Marshal.WriteIntPtr(buffer, Offset("pDevMode"), IntPtr.Zero); // Print settings belong to the old driver.
                };
                var res = EditPrinter(printerName, useDriver, done);
                if (res.Win32ErrorCode != ErrorNotSupported) return res;

                // Windows refuses to replace a class driver with a maker's driver while the printer is shared.
                string shareName = null;
                var unshare = EditPrinter(printerName, buffer =>
                {
                    if ((Marshal.ReadInt32(buffer, Offset("Attributes")) & SharedAttribute) != 0)
                        shareName = Marshal.PtrToStringUni(Marshal.ReadIntPtr(buffer, Offset("pShareName")));
                    SetAttributes(buffer, a => a & ~SharedAttribute);
                }, string.Empty);
                if (unshare.Success && shareName != null)
                {
                    res = EditPrinter(printerName, useDriver, done);
                    var share = Share(printerName, shareName);
                    if (!share.Success)
                        return OperationResult.Fail("Máy in \"" + printerName + "\" đang tắt chia sẻ và app không bật lại được. Hãy chia sẻ lại với tên \"" + shareName + "\".", share.Win32ErrorCode);
                }
                return res.Win32ErrorCode == ErrorNotSupported
                    ? OperationResult.Fail("Driver \"" + driverName + "\" không dùng được cho máy in này. Hãy thêm lại máy in và chọn driver khác.", ErrorNotSupported)
                    : res;
            }
            finally
            {
                Marshal.FreeHGlobal(name);
            }
        }

        private static OperationResult Share(string printerName, string shareName)
        {
            IntPtr name = Marshal.StringToHGlobalUni(shareName);
            try
            {
                return EditPrinter(printerName, buffer =>
                {
                    Marshal.WriteIntPtr(buffer, Offset("pShareName"), name);
                    SetAttributes(buffer, a => a | SharedAttribute);
                }, string.Empty);
            }
            finally
            {
                Marshal.FreeHGlobal(name);
            }
        }

        private static int Offset(string field)
        {
            return (int)Marshal.OffsetOf(typeof(WinSpoolNative.PRINTER_INFO_2), field);
        }

        private static void SetAttributes(IntPtr buffer, Func<int, int> change)
        {
            Marshal.WriteInt32(buffer, Offset("Attributes"), change(Marshal.ReadInt32(buffer, Offset("Attributes"))));
        }

        private static OperationResult EditPrinter(string printerName, Action<IntPtr> edit, string success)
        {
            return ChangePrinter(printerName, handle =>
            {
                uint needed;
                WinSpoolNative.GetPrinter(handle, 2, IntPtr.Zero, 0, out needed);
                IntPtr buffer = Marshal.AllocHGlobal((int)needed);
                try
                {
                    if (!WinSpoolNative.GetPrinter(handle, 2, buffer, needed, out needed)) return false;
                    Marshal.WriteIntPtr(buffer, Offset("pSecurityDescriptor"), IntPtr.Zero); // Leave permissions as they are.
                    edit(buffer);
                    return WinSpoolNative.SetPrinter(handle, 2, buffer, 0);
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }, success);
        }

        private static OperationResult ChangePrinter(string printerName, Func<IntPtr, bool> change, string success)
        {
            var access = new WinSpoolNative.PRINTER_DEFAULTS { DesiredAccess = WinSpoolNative.PRINTER_ACCESS_ADMINISTER | WinSpoolNative.PRINTER_ACCESS_USE };
            IntPtr handle;
            if (!WinSpoolNative.OpenPrinter(printerName, out handle, ref access))
            {
                int openError = Marshal.GetLastWin32Error();
                return OperationResult.Fail("Không mở được máy in \"" + printerName + "\": " + ErrorCodeCatalog.Lookup(openError).SummaryVi, openError);
            }
            try
            {
                if (change(handle)) return OperationResult.Ok(success);
                int err = Marshal.GetLastWin32Error();
                return OperationResult.Fail("Không đổi được thiết lập máy in: " + ErrorCodeCatalog.Lookup(err).SummaryVi, err);
            }
            finally
            {
                WinSpoolNative.ClosePrinter(handle);
            }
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
            return DuringPlannedStop(RestartSpoolerCore);
        }

        private static OperationResult RestartSpoolerCore()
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
            return DuringPlannedStop(() => ResetSpoolerCore(clearDriverCacheX64));
        }

        private static OperationResult ResetSpoolerCore(bool clearDriverCacheX64)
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

        /// <summary>
        /// Triggers a Windows Test Page on the target printer and traces job lifecycle for 8 seconds
        /// on both Client Spooler and (optionally) P2P Host Spooler to detect Size=0 / stall issues.
        /// </summary>
        public async Task<OperationResult> SendTestPrintAndTraceAsync(
            string printerName,
            string optionalP2PHost = null,
            int p2pPort = 19100,
            string p2pPin = null,
            Action<string> onLog = null)
        {
            if (string.IsNullOrWhiteSpace(printerName))
                return OperationResult.Fail("Vui lòng nhập hoặc chọn tên máy in để in thử.");

            if (onLog != null) onLog("Đang gửi lệnh In Trang Thử (Test Page) tới: " + printerName);
            var proc = await ProcessRunner.RunAsync("rundll32.exe",
                string.Format("printui.dll,PrintUIEntry /k /n \"{0}\"", printerName.Trim()), 15000);

            bool sawClientJob = false;
            bool sawStuckZeroSize = false;
            bool sawHostJob = false;

            for (int tick = 1; tick <= 6; tick++)
            {
                await Task.Delay(1200);
                int jErr;
                var clientJobs = WinSpoolNative.EnumerateJobs(printerName.Trim(), out jErr);
                if (clientJobs.Count > 0)
                {
                    sawClientJob = true;
                    foreach (var j in clientJobs)
                    {
                        if (j.IsSuspectedStuck) sawStuckZeroSize = true;
                        if (onLog != null)
                        {
                            onLog(string.Format("[Client T+{0}s] Job #{1}: {2} | Status={3} | Size={4}B",
                                tick, j.JobId, j.DocumentName, j.StatusText, j.SizeBytes));
                        }
                    }
                }
                else if (sawClientJob)
                {
                    if (onLog != null) onLog(string.Format("[Client T+{0}s] Hàng đợi Client đã trống (Job đã rời Client Spooler).", tick));
                }

                if (!string.IsNullOrWhiteSpace(optionalP2PHost) && !string.IsNullOrWhiteSpace(p2pPin))
                {
                    try
                    {
                        using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) })
                        {
                            http.DefaultRequestHeaders.Add("X-Pin", p2pPin.Trim());
                            string url = string.Format("http://{0}:{1}/api/host-jobs", optionalP2PHost.Trim().TrimStart('\\'), p2pPort);
                            var resp = await http.GetAsync(url);
                            if (resp.IsSuccessStatusCode)
                            {
                                string body = await resp.Content.ReadAsStringAsync();
                                var hostJobs = SimpleJson.Deserialize<List<PrintJobInfoModel>>(body);
                                if (hostJobs != null && hostJobs.Count > 0)
                                {
                                    sawHostJob = true;
                                    if (onLog != null)
                                    {
                                        onLog(string.Format("[Host P2P T+{0}s] Nhận thấy {1} job trên Host Spooler (Job #{2}, Status={3}, Size={4}B).",
                                            tick, hostJobs.Count, hostJobs[0].JobId, hostJobs[0].StatusText, hostJobs[0].SizeBytes));
                                    }
                                }
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }

            if (sawStuckZeroSize)
            {
                return OperationResult.Fail("CẢNH BÁO: Lệnh in thử bị treo ở trạng thái Spooling/Error (Size = 0)! Kiểm tra lại Driver/CAPT hoặc Reset Spooler.");
            }

            string summary = string.Format("Đã gửi Test Page tới \"{0}\" (ExitCode={1}). ClientJob={2}{3}.",
                printerName,
                proc.ExitCode,
                sawClientJob ? "Đã ghi nhận" : "Đã chuyển nhanh/Trống",
                string.IsNullOrWhiteSpace(optionalP2PHost) ? string.Empty : (", HostP2PJob=" + (sawHostJob ? "Đã tới Host" : "Không thấy trên Host")));

            return OperationResult.Ok(summary);
        }
    }
}
