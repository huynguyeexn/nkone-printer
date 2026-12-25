using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    public class P2PTraceHostService : IDisposable
    {
        private readonly IRegistryProvider _registry;
        private readonly SpoolerService _spoolerService;
        private readonly SystemHealthService _healthService;
        private HttpListener _listener;
        private CancellationTokenSource _cts;
        private readonly object _firewall = new object();
        private bool _isPortOpen;

        public int Port { get; private set; }
        public string Pin { get; private set; }
        public bool IsRunning { get; private set; }

        public P2PTraceHostService(
            IRegistryProvider registry,
            SpoolerService spoolerService,
            SystemHealthService healthService)
        {
            _registry = registry;
            _spoolerService = spoolerService;
            _healthService = healthService;
        }

        public OperationResult Start(int port = 19100)
        {
            if (IsRunning)
                return OperationResult.Ok("Host P2P Listener đang chạy tại cổng " + Port + " (PIN: " + Pin + ").");

            Port = port;
            Pin = new Random().Next(100000, 999999).ToString();

            try
            {
                OpenPort(port);

                _listener = new HttpListener();
                _listener.Prefixes.Add(string.Format("http://+:{0}/", port));
                _listener.Start();
                IsRunning = true;

                _cts = new CancellationTokenSource();
                Task.Run(() => ListenLoopAsync(_cts.Token));

                return OperationResult.Ok(string.Format("Đã mở cổng so sánh TCP {0}, mã PIN: {1}", port, Pin));
            }
            catch (Exception ex)
            {
                Stop();
                return OperationResult.Fail("Không thể bật Host Listener (cần quyền Admin): " + ex.Message);
            }
        }

        public void Stop()
        {
            IsRunning = false;
            try { if (_cts != null) _cts.Cancel(); } catch { }
            try { if (_listener != null && _listener.IsListening) _listener.Stop(); } catch { }
            try { if (_listener != null) _listener.Close(); } catch { }
            _listener = null;

            lock (_firewall)
            {
                if (_isPortOpen) DeleteFirewallRule();
                _isPortOpen = false;
            }
        }

        /// <summary>Closes the port when an earlier run of the app ended without doing so.</summary>
        public void RemoveLeftoverRule()
        {
            lock (_firewall)
            {
                if (!_isPortOpen) DeleteFirewallRule();
            }
        }

        private void OpenPort(int port)
        {
            lock (_firewall)
            {
                _isPortOpen = true;
                ProcessRunner.RunSync("netsh.exe",
                    string.Format("advfirewall firewall add rule name=\"NKOnePrinterDoctor_P2P\" dir=in action=allow protocol=TCP localport={0}", port),
                    5000);
            }
        }

        private static void DeleteFirewallRule()
        {
            ProcessRunner.RunSync("netsh.exe", "advfirewall firewall delete rule name=\"NKOnePrinterDoctor_P2P\"", 5000);
        }

        public HostSnapshot CaptureHostSnapshot()
        {
            var health = _healthService.InspectSystemHealth();
            var spooler = _spoolerService.GetSpoolerMetrics();
            int pErr;
            var printers = WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_LOCAL, null, out pErr);
            int dErr;
            var drivers = WinSpoolNative.EnumerateDrivers(null, Environment.Is64BitOperatingSystem ? "Windows x64" : "Windows NT x86", out dErr);

            var sessions = new List<string>();
            var netSess = ProcessRunner.RunSync("net.exe", "session", 5000);
            if (netSess.ExitCode == 0 && !string.IsNullOrWhiteSpace(netSess.StdOut))
            {
                foreach (string line in netSess.StdOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (line.TrimStart().StartsWith(@"\\"))
                        sessions.Add(line.Trim());
                }
            }

            return new HostSnapshot
            {
                MachineName = Environment.MachineName,
                OsVersion = Environment.OSVersion.VersionString,
                OsBuild = Environment.OSVersion.Version.Build,
                MachineSid = MachineSidService.GetMachineSid(),
                Is64BitOs = Environment.Is64BitOperatingSystem,
                CapturedAt = DateTime.Now,
                SpoolerStatus = spooler.Status,
                RpcAuthnLevelPrivacyEnabled = FormatRegVal(_registry.GetValue(RegistryAuditService.KeyControlPrint, "RpcAuthnLevelPrivacyEnabled")),
                RpcUseNamedPipeProtocol = FormatRegVal(_registry.GetValue(RegistryAuditService.KeyPolicyRpc, "RpcUseNamedPipeProtocol")),
                RestrictDriverInstallToAdmins = FormatRegVal(_registry.GetValue(RegistryAuditService.KeyPolicyPointAndPrint, "RestrictDriverInstallationToAdministrators")),
                FirewallSmb445Open = health.FirewallSmb445Open == true, // Older versions of the app read a plain true or false.
                FirewallRpc135Open = health.FirewallRpc135Open == true,
                SharedPrinters = printers.Where(p => p.IsShared).ToList(),
                InstalledDrivers = drivers,
                ActiveSmbSessions = sessions
            };
        }

        private async Task ListenLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested && _listener != null && _listener.IsListening)
            {
                try
                {
                    var ctx = await _listener.GetContextAsync();
                    HandleRequest(ctx);
                }
                catch
                {
                    if (token.IsCancellationRequested) break;
                }
            }
        }

        private void HandleRequest(HttpListenerContext ctx)
        {
            try
            {
                string reqPin = ctx.Request.Headers["X-Pin"];
                if (!string.Equals(reqPin, Pin, StringComparison.Ordinal))
                {
                    WriteJson(ctx.Response, 401, new { error = "Sai mã PIN xác thực phiên P2P." });
                    return;
                }

                string path = (ctx.Request.Url.AbsolutePath ?? "/").TrimEnd('/').ToLowerInvariant();
                if (path == "/api/ping")
                {
                    WriteJson(ctx.Response, 200, new { ok = true, host = Environment.MachineName, time = DateTime.Now });
                }
                else if (path == "/api/host-snapshot")
                {
                    WriteJson(ctx.Response, 200, CaptureHostSnapshot());
                }
                else if (path == "/api/host-jobs")
                {
                    WriteJson(ctx.Response, 200, _spoolerService.ListAllPrintJobs());
                }
                else
                {
                    WriteJson(ctx.Response, 404, new { error = "Endpoint not found" });
                }
            }
            catch (Exception ex)
            {
                try { WriteJson(ctx.Response, 500, new { error = ex.Message }); } catch { }
            }
        }

        private static void WriteJson(HttpListenerResponse response, int statusCode, object payload)
        {
            response.StatusCode = statusCode;
            response.ContentType = "application/json; charset=utf-8";
            byte[] data = Encoding.UTF8.GetBytes(SimpleJson.Serialize(payload));
            response.ContentLength64 = data.Length;
            using (Stream output = response.OutputStream)
            {
                output.Write(data, 0, data.Length);
            }
        }

        private static string FormatRegVal(object val)
        {
            return val == null ? "(Mặc định)" : val.ToString();
        }

        public void Dispose()
        {
            Stop();
        }
    }

    public class P2PTraceClientService
    {
        private readonly IRegistryProvider _registry;

        public P2PTraceClientService(IRegistryProvider registry)
        {
            _registry = registry;
        }

        public async Task<Tuple<OperationResult, HostSnapshot>> FetchHostSnapshotAsync(string host, int port, string pin)
        {
            string cleanHost = (host ?? string.Empty).Trim().TrimStart('\\');
            if (string.IsNullOrEmpty(cleanHost))
                return Tuple.Create(OperationResult.Fail("Vui lòng nhập IP/Tên máy chủ Host."), (HostSnapshot)null);

            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) })
                {
                    http.DefaultRequestHeaders.Add("X-Pin", (pin ?? string.Empty).Trim());
                    string url = string.Format("http://{0}:{1}/api/host-snapshot", cleanHost, port);
                    var resp = await http.GetAsync(url);
                    string body = await resp.Content.ReadAsStringAsync();
                    if (!resp.IsSuccessStatusCode)
                    {
                        return Tuple.Create(OperationResult.Fail("Host từ chối kết nối (HTTP " + (int)resp.StatusCode + "): " + body), (HostSnapshot)null);
                    }

                    var snapshot = SimpleJson.Deserialize<HostSnapshot>(body);
                    return Tuple.Create(OperationResult.Ok("Đã kết nối P2P thành công tới Host " + snapshot.MachineName + "!"), snapshot);
                }
            }
            catch (Exception ex)
            {
                return Tuple.Create(OperationResult.Fail("Không thể kết nối P2P tới Host: " + ex.Message), (HostSnapshot)null);
            }
        }

        public List<P2PComparisonItem> CompareClientAndHost(HostSnapshot host)
        {
            var list = new List<P2PComparisonItem>();
            if (host == null) return list;

            // 1. OS Architecture
            bool client64 = Environment.Is64BitOperatingSystem;
            list.Add(new P2PComparisonItem
            {
                Category = "Kiến trúc OS (x64/x86)",
                ClientValue = client64 ? "64-bit (x64)" : "32-bit (x86)",
                HostValue = host.Is64BitOs ? "64-bit (x64)" : "32-bit (x86)",
                Status = client64 == host.Is64BitOs ? CheckStatus.Ok : CheckStatus.Warning,
                Analysis = client64 == host.Is64BitOs
                    ? "Cùng kiến trúc, tương thích kéo driver trực tiếp."
                    : "Khác kiến trúc x64/x86! Host cần cài Additional Drivers hoặc Client phải cài driver thủ công bằng file .inf."
            });

            // 2. Host RpcAuthnLevelPrivacyEnabled (0x0000011b)
            object clientRpcPrivacy = _registry.GetValue(RegistryAuditService.KeyControlPrint, "RpcAuthnLevelPrivacyEnabled");
            bool hostRpcOk = host.RpcAuthnLevelPrivacyEnabled == "0";
            list.Add(new P2PComparisonItem
            {
                Category = "Chính sách 0x0000011b (RpcAuthnLevelPrivacyEnabled)",
                ClientValue = clientRpcPrivacy == null ? "(Mặc định)" : clientRpcPrivacy.ToString(),
                HostValue = host.RpcAuthnLevelPrivacyEnabled,
                Status = hostRpcOk ? CheckStatus.Ok : CheckStatus.Warning,
                Analysis = hostRpcOk
                    ? "Host đã đặt = 0, không bị chặn bởi lỗi 0x0000011b."
                    : "Host chưa đặt RpcAuthnLevelPrivacyEnabled = 0! Nếu Client báo lỗi 0x0000011b, hãy chạy Fix 0x0000011b trên Host."
            });

            // 3. Host Spooler
            bool spoolOk = string.Equals(host.SpoolerStatus, "Running", StringComparison.OrdinalIgnoreCase);
            list.Add(new P2PComparisonItem
            {
                Category = "Print Spooler trên Host",
                ClientValue = "Đã kiểm tra cục bộ",
                HostValue = host.SpoolerStatus,
                Status = spoolOk ? CheckStatus.Ok : CheckStatus.Error,
                Analysis = spoolOk ? "Spooler trên Host đang hoạt động." : "Spooler trên Host đang DỪNG! Không thể in từ mạng LAN."
            });

            // 4. Shared Printers on Host
            list.Add(new P2PComparisonItem
            {
                Category = "Máy in đang Share trên Host",
                ClientValue = "-",
                HostValue = host.SharedPrinters.Count + " máy in share",
                Status = host.SharedPrinters.Count > 0 ? CheckStatus.Ok : CheckStatus.Error,
                Analysis = host.SharedPrinters.Count > 0
                    ? string.Join("; ", host.SharedPrinters.Select(p => p.ShareName + " [" + p.PortName + " / " + p.StatusText + "]"))
                    : "Host chưa bật Share cho máy in nào!"
            });

            // 5. Firewall 445/135 on Host
            bool fwOk = host.FirewallSmb445Open && host.FirewallRpc135Open;
            list.Add(new P2PComparisonItem
            {
                Category = "Firewall trên Host (445 / 135)",
                ClientValue = "-",
                HostValue = string.Format("445:{0}, 135:{1}", host.FirewallSmb445Open ? "Mở" : "Chưa mở", host.FirewallRpc135Open ? "Mở" : "Chưa mở"),
                Status = fwOk ? CheckStatus.Ok : CheckStatus.Warning,
                Analysis = fwOk ? "Firewall trên Host đã mở rule cho SMB/RPC." : "Kiểm tra lại File and Printer Sharing trên Firewall của Host."
            });

            // 6. Duplicate machine SID (cloned Windows)
            list.Add(MachineSidService.Compare(
                Environment.MachineName,
                MachineSidService.GetMachineSid(),
                Environment.OSVersion.Version.Build,
                host,
                MachineSidService.CountMachineIdMismatchEvents()));

            return list;
        }
    }
}
