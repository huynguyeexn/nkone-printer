using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Finds computers that share something, and the printers one of them shares. Only reads.</summary>
    public class SharedPrinterBrowser
    {
        public const int SharingPort = 445;
        public const int RawPrintPort = 9100;

        /// <summary>Reports every other device of the subnet that answers on a port: computers that share, or printers with an address of their own.</summary>
        public async Task FindHostsAsync(string subnetPrefix, int port, IProgress<LanHost> found)
        {
            string prefix = (subnetPrefix ?? string.Empty).Trim().TrimEnd('.');
            IPAddress valid;
            if (prefix.Split('.').Length != 3 || !IPAddress.TryParse(prefix + ".1", out valid)) return;

            var own = new HashSet<string>(NetworkInterface.GetAllNetworkInterfaces()
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address.ToString()));
            using (var gate = new SemaphoreSlim(64))
            {
                await Task.WhenAll(Enumerable.Range(1, 254).Select(i => prefix + "." + i).Where(ip => !own.Contains(ip)).Select(async ip =>
                {
                    await gate.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        if (!await LanDiscoveryService.ProbeTcpAsync(ip, port, 500).ConfigureAwait(false)) return;
                        found.Report(new LanHost { IpAddress = ip, Name = await LanDiscoveryService.ResolveHostNameAsync(ip, 1500).ConfigureAwait(false) });
                    }
                    finally
                    {
                        gate.Release();
                    }
                })).ConfigureAwait(false);
            }
        }

        public async Task<SharedPrinterList> ListPrintersAsync(string host)
        {
            if (!await LanDiscoveryService.ProbeTcpAsync(host, SharingPort, 2000).ConfigureAwait(false))
            {
                return new SharedPrinterList { Error = "Không vào được máy " + host + " qua mạng. Kiểm tra máy đó đã bật, cùng mạng và đã bật chia sẻ." };
            }
            return await Task.Run(() => ReadPrinters(host)).ConfigureAwait(false);
        }

        private static SharedPrinterList ReadPrinters(string host)
        {
            // The share list works even where Windows blocks the print service of the other computer.
            var shares = new List<KeyValuePair<string, string>>();
            int error = NetShareNative.ListPrinterShares(host, shares);
            if (error == 0) return FromShares(shares);

            int spoolerError;
            var printers = WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_NAME, @"\\" + host, out spoolerError);
            if (spoolerError == 0)
            {
                return FromShares(printers.Where(p => p.IsShared && !string.IsNullOrEmpty(p.ShareName))
                    .Select(p => new KeyValuePair<string, string>(p.ShareName, p.DriverName)));
            }
            return Failed(host, error);
        }

        public static SharedPrinterList FromShares(IEnumerable<KeyValuePair<string, string>> shares)
        {
            return new SharedPrinterList
            {
                Printers = shares.Where(s => !s.Key.EndsWith("$")) // Hidden on purpose.
                    .OrderBy(s => s.Key, StringComparer.CurrentCultureIgnoreCase)
                    .Select(s => new SharedPrinter
                    {
                        ShareName = s.Key,
                        Description = string.Equals(s.Key, s.Value, StringComparison.OrdinalIgnoreCase) ? string.Empty : s.Value
                    }).ToList()
            };
        }

        public static SharedPrinterList Failed(string host, int error)
        {
            switch (error)
            {
                case 5:    // Access denied
                case 86:   // Wrong network password
                case 1219: // Already connected with another account
                case 1272: // Guest blocked by policy
                case 1326: // Wrong user name or password
                case 1327: // Account restriction, such as an empty password
                case 1330: // Password expired
                case 1331: // Account disabled
                case 1385: // Logon type not granted
                case 1907: // Password must change
                case 1909: // Account locked out
                    return new SharedPrinterList
                    {
                        NeedsLogin = true,
                        Error = "Máy " + host + " chưa cho xem danh sách máy in (mã " + error + "). Lưu tài khoản của máy đó, hoặc nhập tiếp tên máy in."
                    };
                default:
                    return new SharedPrinterList { Error = "Không đọc được danh sách máy in của " + host + " (mã " + error + "). Bạn vẫn có thể nhập tiếp tên máy in." };
            }
        }
    }
}
