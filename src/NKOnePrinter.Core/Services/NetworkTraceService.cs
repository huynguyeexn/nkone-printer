using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    public class NetworkTraceService
    {
        private readonly RegistryAuditService _registryAudit;
        private readonly CredentialService _credentialService;

        public NetworkTraceService(RegistryAuditService registryAudit, CredentialService credentialService)
        {
            _registryAudit = registryAudit;
            _credentialService = credentialService;
        }

        public static void ParseUncPrinterPath(string input, out string host, out string shareName)
        {
            host = string.Empty;
            shareName = string.Empty;
            if (string.IsNullOrWhiteSpace(input)) return;

            string trimmed = input.Trim().TrimStart('\\');
            int slash = trimmed.IndexOf('\\');
            if (slash < 0)
            {
                host = trimmed;
            }
            else
            {
                host = trimmed.Substring(0, slash).Trim();
                shareName = trimmed.Substring(slash + 1).Trim().TrimEnd('\\');
            }
        }

        public async Task<List<TraceStepResult>> RunFullClientTraceAsync(
            string targetUncOrHost,
            Action<TraceStepResult> onStepCompleted = null)
        {
            var results = new List<TraceStepResult>();
            string host;
            string shareName;
            var installed = await Task.Run(() => ListInstalledPrinters());
            string hostPath = TraceTargetResolver.ToHostPath(targetUncOrHost, installed);
            ParseUncPrinterPath(hostPath, out host, out shareName);

            // Step 1: Local Registry Integrity (0x0000070d, Local Port, winprint)
            var step1 = await Task.Run(() => CheckLocalRegistryStep());
            results.Add(step1);
            if (onStepCompleted != null) onStepCompleted(step1);

            // Step 2: Local Spooler & Stuck Jobs
            var step2 = await Task.Run(() => CheckLocalSpoolerStep());
            results.Add(step2);
            if (onStepCompleted != null) onStepCompleted(step2);

            if (string.IsNullOrWhiteSpace(host))
            {
                var skip = new TraceStepResult
                {
                    StepNumber = 3,
                    LayerName = "Target",
                    Title = "Chưa có máy Host để kiểm tra",
                    Status = CheckStatus.Warning,
                    Summary = hostPath == null
                        ? "\"" + targetUncOrHost.Trim() + "\" gắn thẳng vào máy này hoặc in qua IP, không đi qua máy Host nào."
                        : "Chưa chọn máy Host nên mới kiểm tra được máy này.",
                    RecommendationText = "Chọn máy Host ở ô phía trên, hoặc nhập \\\\TenMayHost. Không cần thêm máy in trước."
                };
                results.Add(skip);
                if (onStepCompleted != null) onStepCompleted(skip);
                return results;
            }

            // Step 3: DNS / NetBIOS & Ping
            var step3 = await CheckDnsAndPingAsync(host);
            results.Add(step3);
            if (onStepCompleted != null) onStepCompleted(step3);

            // Step 4: TCP Ports 445 (SMB) & 135 (RPC)
            var step4 = await CheckTcpPortsAsync(host);
            results.Add(step4);
            if (onStepCompleted != null) onStepCompleted(step4);

            // Step 5: Credential Manager & SMB IPC$ / print$
            var step5 = await Task.Run(() => CheckCredentialAndSmbStep(host));
            results.Add(step5);
            if (onStepCompleted != null) onStepCompleted(step5);

            // Step 6: Win32 Print Spooler RPC (OpenPrinter / EnumPrinters)
            List<string> hostShares = null;
            var step6 = await Task.Run(() => CheckRemotePrintRpcStep(host, shareName, out hostShares));
            results.Add(step6);
            if (onStepCompleted != null) onStepCompleted(step6);

            // Step 7: Local Driver Enumeration Integrity (detects 0x8007070d)
            var step7 = await Task.Run(() => CheckDriverEnvironmentStep());
            results.Add(step7);
            if (onStepCompleted != null) onStepCompleted(step7);

            // Conclusion: is the printer added on this PC
            var last = await Task.Run(() =>
            {
                string share = shareName.Length == 0 && hostShares != null && hostShares.Count == 1 ? hostShares[0] : shareName;
                var found = share.Length == 0 ? null : FindInstalled(host, share, installed);
                return TraceTargetResolver.Conclude(host, shareName, results.Any(r => r.Status == CheckStatus.Error), hostShares, found);
            });
            results.Add(last);
            if (onStepCompleted != null) onStepCompleted(last);

            return results;
        }

        /// <summary>The printer on this PC that prints to a \\host\share path, or null when it is not added.</summary>
        public static PrinterInfoModel FindInstalled(string uncPath)
        {
            string host, share;
            ParseUncPrinterPath(uncPath, out host, out share);
            return share.Length == 0 ? null : FindInstalled(host, share, ListInstalledPrinters());
        }

        private static PrinterInfoModel FindInstalled(string host, string share, List<PrinterInfoModel> installed)
        {
            return TraceTargetResolver.FindInstalled(host, share, installed, (a, b) => TraceTargetResolver.IsSameHost(a, b, ResolveHost));
        }

        private static List<PrinterInfoModel> ListInstalledPrinters()
        {
            int err;
            return WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_LOCAL | WinSpoolNative.PRINTER_ENUM_CONNECTIONS, null, out err);
        }

        private static List<string> ResolveHost(string host)
        {
            try { return Dns.GetHostAddresses(host).Select(a => a.ToString()).ToList(); }
            catch (SocketException) { return new List<string>(); }
        }

        private TraceStepResult CheckLocalRegistryStep()
        {
            var sw = Stopwatch.StartNew();
            var audit = _registryAudit.AuditAll();
            var errors = audit.Where(a => a.DisplayStatus == CheckStatus.Error).ToList();
            var warnings = audit.Where(a => a.DisplayStatus == CheckStatus.Warning).ToList();
            sw.Stop();

            if (errors.Count > 0)
            {
                return new TraceStepResult
                {
                    StepNumber = 1,
                    LayerName = "Registry Local",
                    Title = "Kiểm tra nhánh Registry môi trường in 64-bit & Local Port",
                    Status = CheckStatus.Error,
                    Summary = string.Format("Phát hiện {0} khóa Registry quan trọng bị thiếu/hỏng!", errors.Count),
                    Details = string.Join(Environment.NewLine, errors.Select(e => "- " + e.KeyPath + " (" + e.ValueName + "): " + e.ActualValue)),
                    Win32ErrorCode = 1805,
                    RecommendedFix = errors[0].RelatedPreset,
                    RecommendationText = "Khôi phục Environments\\Windows x64, Print Processors\\winprint và Local Port.",
                    ElapsedMs = sw.ElapsedMilliseconds
                };
            }

            return new TraceStepResult
            {
                StepNumber = 1,
                LayerName = "Registry Local",
                Title = "Kiểm tra nhánh Registry môi trường in 64-bit & Local Port",
                Status = warnings.Count > 0 ? CheckStatus.Warning : CheckStatus.Ok,
                Summary = warnings.Count > 0
                    ? string.Format("Các khóa bắt buộc đều đúng. Có {0} cài đặt khác mặc định của Windows.", warnings.Count)
                    : "Tất cả khóa Registry cốt lõi (Local Port, Environments\\x64, winprint) đều hợp lệ.",
                Details = warnings.Count > 0
                    ? string.Join(Environment.NewLine, warnings.Select(w => "- " + w.Category + ": " + w.ActualValue))
                    : "Không có lỗi cấu trúc Registry.",
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }

        private TraceStepResult CheckLocalSpoolerStep()
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using (var sc = new ServiceController("Spooler"))
                {
                    bool running = sc.Status == ServiceControllerStatus.Running;
                    int err;
                    var printers = WinSpoolNative.EnumeratePrinters(
                        WinSpoolNative.PRINTER_ENUM_LOCAL | WinSpoolNative.PRINTER_ENUM_CONNECTIONS,
                        null, out err);

                    int stuckCount = 0;
                    foreach (var p in printers)
                    {
                        int jobErr;
                        var jobs = WinSpoolNative.EnumerateJobs(p.Name, out jobErr);
                        stuckCount += jobs.Count(j => j.IsSuspectedStuck);
                    }

                    sw.Stop();
                    if (!running)
                    {
                        return new TraceStepResult
                        {
                            StepNumber = 2,
                            LayerName = "Print Spooler",
                            Title = "Kiểm tra dịch vụ Print Spooler & hàng đợi in",
                            Status = CheckStatus.Error,
                            Summary = "Dịch vụ Print Spooler đang " + sc.Status + "!",
                            RecommendationText = "Vào tab Spooler & Hệ thống để khởi động lại dịch vụ Print Spooler.",
                            ElapsedMs = sw.ElapsedMilliseconds
                        };
                    }

                    if (stuckCount > 0)
                    {
                        return new TraceStepResult
                        {
                            StepNumber = 2,
                            LayerName = "Print Spooler",
                            Title = "Kiểm tra dịch vụ Print Spooler & hàng đợi in",
                            Status = CheckStatus.Warning,
                            Summary = string.Format("Spooler đang chạy, phát hiện {0} lệnh in nghi ngờ bị treo (Size=0/Error).", stuckCount),
                            RecommendationText = "Vào tab Spooler & Hệ thống để xóa job treo hoặc Reset Spooler.",
                            ElapsedMs = sw.ElapsedMilliseconds
                        };
                    }

                    return new TraceStepResult
                    {
                        StepNumber = 2,
                        LayerName = "Print Spooler",
                        Title = "Kiểm tra dịch vụ Print Spooler & hàng đợi in",
                        Status = CheckStatus.Ok,
                        Summary = string.Format("Spooler đang Running ({0} máy in, không có job treo).", printers.Count),
                        ElapsedMs = sw.ElapsedMilliseconds
                    };
                }
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new TraceStepResult
                {
                    StepNumber = 2,
                    LayerName = "Print Spooler",
                    Title = "Kiểm tra dịch vụ Print Spooler & hàng đợi in",
                    Status = CheckStatus.Error,
                    Summary = "Không thể kiểm tra Spooler: " + ex.Message,
                    ElapsedMs = sw.ElapsedMilliseconds
                };
            }
        }

        private async Task<TraceStepResult> CheckDnsAndPingAsync(string host)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var addresses = await Dns.GetHostAddressesAsync(host);
                var ipv4 = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses.FirstOrDefault();
                string ipStr = ipv4 != null ? ipv4.ToString() : "(Không phân giải được)";

                using (var ping = new Ping())
                {
                    var reply = await ping.SendPingAsync(host, 2000);
                    sw.Stop();
                    if (reply.Status == IPStatus.Success)
                    {
                        return new TraceStepResult
                        {
                            StepNumber = 3,
                            LayerName = "Network / DNS",
                            Title = "Phân giải tên máy chủ & Ping tới " + host,
                            Status = CheckStatus.Ok,
                            Summary = string.Format("Thông mạng tới {0} ({1}), RTT = {2} ms.", host, ipStr, reply.RoundtripTime),
                            ElapsedMs = sw.ElapsedMilliseconds
                        };
                    }

                    return new TraceStepResult
                    {
                        StepNumber = 3,
                        LayerName = "Network / DNS",
                        Title = "Phân giải tên máy chủ & Ping tới " + host,
                        Status = CheckStatus.Warning,
                        Summary = string.Format("Phân giải IP = {0} nhưng Ping thất bại ({1}) — có thể Firewall chặn ICMP.", ipStr, reply.Status),
                        ElapsedMs = sw.ElapsedMilliseconds
                    };
                }
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new TraceStepResult
                {
                    StepNumber = 3,
                    LayerName = "Network / DNS",
                    Title = "Phân giải tên máy chủ & Ping tới " + host,
                    Status = CheckStatus.Error,
                    Summary = "Không thể phân giải tên máy chủ " + host + ": " + ex.Message,
                    RecommendationText = "Kiểm tra lại tên máy chủ, cáp mạng/Wi-Fi LAN hoặc thử nhập trực tiếp địa chỉ IP.",
                    ElapsedMs = sw.ElapsedMilliseconds
                };
            }
        }

        private async Task<TraceStepResult> CheckTcpPortsAsync(string host)
        {
            var sw = Stopwatch.StartNew();
            bool port445 = await TestTcpPortAsync(host, 445, 2000);
            bool port135 = await TestTcpPortAsync(host, 135, 2000);
            sw.Stop();

            if (port445 && port135)
            {
                return new TraceStepResult
                {
                    StepNumber = 4,
                    LayerName = "TCP Ports",
                    Title = "Kiểm tra cổng SMB (445) & RPC Endpoint Mapper (135)",
                    Status = CheckStatus.Ok,
                    Summary = "Cả 2 cổng TCP 445 (SMB) và TCP 135 (RPC) trên " + host + " đều đang MỞ.",
                    ElapsedMs = sw.ElapsedMilliseconds
                };
            }

            return new TraceStepResult
            {
                StepNumber = 4,
                LayerName = "TCP Ports",
                Title = "Kiểm tra cổng SMB (445) & RPC Endpoint Mapper (135)",
                Status = CheckStatus.Error,
                Summary = string.Format("Cổng 445 (SMB): {0} | Cổng 135 (RPC): {1}",
                    port445 ? "MỞ" : "BỊ CHẶN",
                    port135 ? "MỞ" : "BỊ CHẶN"),
                RecommendationText = "Bật File and Printer Sharing trên Windows Firewall của máy chủ " + host + ".",
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }

        private TraceStepResult CheckCredentialAndSmbStep(string host)
        {
            var sw = Stopwatch.StartNew();
            var savedCreds = _credentialService.ListCredentials(host);
            var smbRes = _credentialService.TestSmbLogin(host);
            sw.Stop();

            if (smbRes.Success)
            {
                return new TraceStepResult
                {
                    StepNumber = 5,
                    LayerName = "Credential & SMB",
                    Title = "Kiểm tra Credential & phiên SMB tới \\\\" + host + "\\IPC$",
                    Status = CheckStatus.Ok,
                    Summary = string.Format("Truy cập SMB IPC$ thành công (Tìm thấy {0} credential đã lưu cho {1}).", savedCreds.Count, host),
                    Details = savedCreds.Count > 0
                        ? "Credential: " + string.Join(", ", savedCreds.Select(c => c.TargetName + " (" + c.UserName + ")"))
                        : "Đang truy cập bằng phiên hiện tại / Guest.",
                    ElapsedMs = sw.ElapsedMilliseconds
                };
            }

            var errInfo = ErrorCodeCatalog.Lookup(smbRes.Win32ErrorCode);
            return new TraceStepResult
            {
                StepNumber = 5,
                LayerName = "Credential & SMB",
                Title = "Kiểm tra Credential & phiên SMB tới \\\\" + host + "\\IPC$",
                Status = CheckStatus.Error,
                Summary = smbRes.Message,
                Details = string.Format("Số credential đã lưu cho {0}: {1}. {2}", host, savedCreds.Count, errInfo.RootCauseVi),
                Win32ErrorCode = smbRes.Win32ErrorCode,
                RecommendedFix = errInfo.RecommendedPreset,
                RecommendationText = "Vào tab Credential & SMB để thêm tài khoản đăng nhập Host, hoặc bật AllowInsecureGuestAuth nếu Host share không mật khẩu.",
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }

        private TraceStepResult CheckRemotePrintRpcStep(string host, string shareName, out List<string> hostShares)
        {
            hostShares = null;
            var sw = Stopwatch.StartNew();
            string serverUnc = @"\\" + host;

            if (!string.IsNullOrWhiteSpace(shareName))
            {
                string fullUnc = serverUnc + @"\" + shareName;
                IntPtr hPrinter;
                if (WinSpoolNative.OpenPrinter(fullUnc, out hPrinter, IntPtr.Zero))
                {
                    WinSpoolNative.ClosePrinter(hPrinter);
                    sw.Stop();
                    return new TraceStepResult
                    {
                        StepNumber = 6,
                        LayerName = "Spooler RPC",
                        Title = "Kiểm tra giao tiếp Win32 OpenPrinter tới " + fullUnc,
                        Status = CheckStatus.Ok,
                        Summary = "Mở kết nối RPC tới máy in share " + fullUnc + " thành công!",
                        ElapsedMs = sw.ElapsedMilliseconds
                    };
                }

                int err = Marshal.GetLastWin32Error();
                var info = ErrorCodeCatalog.Lookup(err);
                sw.Stop();
                return new TraceStepResult
                {
                    StepNumber = 6,
                    LayerName = "Spooler RPC",
                    Title = "Kiểm tra giao tiếp Win32 OpenPrinter tới " + fullUnc,
                    Status = CheckStatus.Error,
                    Summary = string.Format("OpenPrinter thất bại ({0}): {1}", info.HexCode, info.SummaryVi),
                    Details = info.RootCauseVi,
                    Win32ErrorCode = err,
                    RecommendedFix = info.RecommendedPreset,
                    RecommendationText = info.RecommendedPreset != FixPresetId.None
                        ? "Áp dụng Preset " + info.RecommendedPreset + " hoặc thử cài qua Local Port."
                        : "Kiểm tra tên share máy in và dịch vụ Spooler trên máy chủ.",
                    ElapsedMs = sw.ElapsedMilliseconds
                };
            }
            else
            {
                int err;
                var shared = WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_NAME, serverUnc, out err);
                sw.Stop();
                if (err == 0)
                {
                    // An administrator of the host also sees printers that are not shared.
                    shared = shared.Where(p => !string.IsNullOrEmpty(p.ShareName)).ToList();
                    hostShares = shared.Select(p => p.ShareName).ToList();
                    if (shared.Count == 0)
                    {
                        return new TraceStepResult
                        {
                            StepNumber = 6,
                            LayerName = "Spooler RPC",
                            Title = "Liệt kê máy in đang Share trên " + serverUnc,
                            Status = CheckStatus.Error,
                            Summary = "Vào được " + serverUnc + " nhưng máy này chưa share máy in nào.",
                            RecommendationText = "Trên máy Host, mở Printer properties, tab Sharing, rồi chọn Share this printer.",
                            ElapsedMs = sw.ElapsedMilliseconds
                        };
                    }
                    return new TraceStepResult
                    {
                        StepNumber = 6,
                        LayerName = "Spooler RPC",
                        Title = "Liệt kê máy in đang Share trên " + serverUnc,
                        Status = CheckStatus.Ok,
                        Summary = string.Format("Lấy được {0} máy in share từ {1}.", shared.Count, serverUnc),
                        Details = string.Join(Environment.NewLine, shared.Select(p => "- " + p.ShareName + " (Driver: " + p.DriverName + ")")),
                        ElapsedMs = sw.ElapsedMilliseconds
                    };
                }

                var info = ErrorCodeCatalog.Lookup(err);
                return new TraceStepResult
                {
                    StepNumber = 6,
                    LayerName = "Spooler RPC",
                    Title = "Liệt kê máy in đang Share trên " + serverUnc,
                    Status = CheckStatus.Error,
                    Summary = string.Format("EnumPrinters thất bại ({0}): {1}", info.HexCode, info.SummaryVi),
                    Details = info.RootCauseVi,
                    Win32ErrorCode = err,
                    RecommendedFix = info.RecommendedPreset,
                    ElapsedMs = sw.ElapsedMilliseconds
                };
            }
        }

        private TraceStepResult CheckDriverEnvironmentStep()
        {
            var sw = Stopwatch.StartNew();
            int err;
            var drivers = WinSpoolNative.EnumerateDrivers(null, "Windows x64", out err);
            sw.Stop();

            if (err == 0)
            {
                return new TraceStepResult
                {
                    StepNumber = 7,
                    LayerName = "Driver Environment",
                    Title = "Kiểm tra API EnumPrinterDrivers (Windows x64)",
                    Status = CheckStatus.Ok,
                    Summary = string.Format("Môi trường driver x64 khỏe mạnh ({0} driver đã cài).", drivers.Count),
                    ElapsedMs = sw.ElapsedMilliseconds
                };
            }

            var info = ErrorCodeCatalog.Lookup(err);
            return new TraceStepResult
            {
                StepNumber = 7,
                LayerName = "Driver Environment",
                Title = "Kiểm tra API EnumPrinterDrivers (Windows x64)",
                Status = CheckStatus.Error,
                Summary = string.Format("EnumPrinterDrivers báo lỗi {0}: {1}", info.HexCode, info.SummaryVi),
                Details = info.RootCauseVi,
                Win32ErrorCode = err,
                RecommendedFix = info.RecommendedPreset,
                RecommendationText = "Chạy One-Click Fix 0x0000070d và khởi động lại Spooler.",
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }

        private static async Task<bool> TestTcpPortAsync(string host, int port, int timeoutMs)
        {
            try
            {
                using (var client = new TcpClient())
                {
                    var connectTask = client.ConnectAsync(host, port);
                    connectTask.IgnoreError();
                    var completed = await Task.WhenAny(connectTask, Task.Delay(timeoutMs));
                    return completed == connectTask && client.Connected;
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
