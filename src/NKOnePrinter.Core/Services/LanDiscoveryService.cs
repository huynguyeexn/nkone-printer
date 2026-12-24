using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    public class LanDiscoveryService
    {
        public static string DetectLocalSubnetPrefix()
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                    var props = ni.GetIPProperties();
                    if (props.GatewayAddresses.Count == 0) continue;

                    foreach (var unicast in props.UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            byte[] bytes = unicast.Address.GetAddressBytes();
                            if (bytes[0] == 169 && bytes[1] == 254) continue; // APIPA
                            return string.Format("{0}.{1}.{2}", bytes[0], bytes[1], bytes[2]);
                        }
                    }
                }
            }
            catch
            {
            }
            return "192.168.1";
        }

        public async Task<List<LanDiscoveredDevice>> ScanSubnetAsync(
            string subnetPrefix,
            Action<LanDiscoveredDevice> onDeviceFound = null,
            Action<int, int> onProgress = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var discovered = new List<LanDiscoveredDevice>();
            if (string.IsNullOrWhiteSpace(subnetPrefix))
                return discovered;

            string cleanPrefix = subnetPrefix.Trim().TrimEnd('.');
            var sync = new object();
            int completed = 0;
            const int total = 254;

            using (var gate = new SemaphoreSlim(64))
            {
                var tasks = new List<Task>();
                for (int hostOctet = 1; hostOctet <= total; hostOctet++)
                {
                    string ip = cleanPrefix + "." + hostOctet;
                    tasks.Add(Task.Run(async () =>
                    {
                        await gate.WaitAsync(cancellationToken);
                        try
                        {
                            if (cancellationToken.IsCancellationRequested) return;

                            var t445 = ProbeTcpAsync(ip, 445, 350);
                            var t9100 = ProbeTcpAsync(ip, 9100, 350);
                            await Task.WhenAll(t445, t9100);

                            bool open445 = t445.Result;
                            bool open9100 = t9100.Result;

                            if (open445 || open9100)
                            {
                                string hostName = await ResolveHostNameAsync(ip, 400);
                                string sharedSummary = string.Empty;
                                string suggestedTarget = open9100 ? ip : @"\\" + (string.IsNullOrEmpty(hostName) ? ip : hostName);

                                if (open445)
                                {
                                    int err;
                                    var shares = WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_NAME, @"\\" + ip, out err);
                                    if (err == 0 && shares.Count > 0)
                                    {
                                        sharedSummary = string.Join(", ", shares.Select(s => string.IsNullOrEmpty(s.ShareName) ? s.Name : s.ShareName));
                                        string firstShare = string.IsNullOrEmpty(shares[0].ShareName) ? shares[0].Name : shares[0].ShareName;
                                        if (!firstShare.StartsWith(@"\\"))
                                        {
                                            suggestedTarget = @"\\" + (string.IsNullOrEmpty(hostName) ? ip : hostName) + @"\" + firstShare;
                                        }
                                        else
                                        {
                                            suggestedTarget = firstShare;
                                        }
                                    }
                                    else
                                    {
                                        sharedSummary = err == 5 ? "(Cần đăng nhập SMB)" : "(Không có máy in share / Cần quyền)";
                                    }
                                }

                                var ports = new List<string>();
                                if (open445) ports.Add("445(SMB)");
                                if (open9100) ports.Add("9100(RAW)");

                                var device = new LanDiscoveredDevice
                                {
                                    IpAddress = ip,
                                    HostName = string.IsNullOrEmpty(hostName) ? ip : hostName,
                                    DeviceType = open9100
                                        ? (open445 ? "Printer / SMB Host" : "Máy in mạng IP (9100)")
                                        : "Windows Share Host (445)",
                                    OpenPorts = string.Join(", ", ports),
                                    SharedPrintersSummary = open9100 && !open445 ? "Cổng in RAW 9100 trực tiếp" : sharedSummary,
                                    SuggestedTargetPath = suggestedTarget
                                };

                                lock (sync)
                                {
                                    discovered.Add(device);
                                }
                                if (onDeviceFound != null) onDeviceFound(device);
                            }
                        }
                        catch
                        {
                        }
                        finally
                        {
                            gate.Release();
                            int done = Interlocked.Increment(ref completed);
                            if (onProgress != null && (done % 10 == 0 || done == total))
                            {
                                onProgress(done, total);
                            }
                        }
                    }, cancellationToken));
                }

                try
                {
                    await Task.WhenAll(tasks);
                }
                catch (OperationCanceledException)
                {
                }
            }

            return discovered.OrderBy(d => d.IpAddress).ToList();
        }

        public static async Task<bool> ProbeTcpAsync(string ip, int port, int timeoutMs)
        {
            try
            {
                using (var client = new TcpClient())
                {
                    var connectTask = client.ConnectAsync(ip, port);
                    var finished = await Task.WhenAny(connectTask, Task.Delay(timeoutMs));
                    return finished == connectTask && client.Connected;
                }
            }
            catch
            {
                return false;
            }
        }

        internal static async Task<string> ResolveHostNameAsync(string ip, int timeoutMs)
        {
            try
            {
                var dnsTask = Dns.GetHostEntryAsync(ip);
                var finished = await Task.WhenAny(dnsTask, Task.Delay(timeoutMs));
                if (finished == dnsTask && dnsTask.Status == TaskStatus.RanToCompletion && dnsTask.Result != null)
                {
                    string name = dnsTask.Result.HostName;
                    int dot = name.IndexOf('.');
                    return dot > 0 ? name.Substring(0, dot) : name;
                }
            }
            catch
            {
            }
            return string.Empty;
        }
    }
}
