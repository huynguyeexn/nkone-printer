using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Questions about machines on the LAN, separated out so that the logic using them can be tested.</summary>
    public interface IHostProbe
    {
        /// <summary>IPv4 addresses of a name or address. Empty when it cannot be resolved.</summary>
        List<string> Resolve(string host);
        bool IsPortOpen(string address, int port);
        string GetMacAddress(string ip);
        string GetComputerName(string address);
        /// <summary>Addresses in the same /24 as the given one that answer on the port.</summary>
        List<string> FindOpenPort(string nearIp, int port);
        List<string> ListShareNames(string address);
    }

    public class NetworkHostProbe : IHostProbe
    {
        public List<string> Resolve(string host)
        {
            try
            {
                return Dns.GetHostAddresses(host).Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        public bool IsPortOpen(string address, int port)
        {
            return LanDiscoveryService.ProbeTcpAsync(address, port, 1500).GetAwaiter().GetResult();
        }

        public string GetMacAddress(string ip)
        {
            return NetworkIdentityNative.GetMacAddress(ip);
        }

        public string GetComputerName(string address)
        {
            return NetworkIdentityNative.GetComputerName(address);
        }

        public List<string> FindOpenPort(string nearIp, int port)
        {
            string prefix = nearIp.Substring(0, nearIp.LastIndexOf('.') + 1);
            var probes = Enumerable.Range(1, 254).Select(i => prefix + i)
                .ToDictionary(ip => ip, ip => LanDiscoveryService.ProbeTcpAsync(ip, port, 1500));
            Task.WhenAll(probes.Values).GetAwaiter().GetResult();
            return probes.Where(p => p.Value.Result).Select(p => p.Key).ToList();
        }

        public List<string> ListShareNames(string address)
        {
            int err;
            return WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_NAME, @"\\" + address, out err)
                .Select(p => p.ShareName).Where(s => !string.IsNullOrEmpty(s)).ToList();
        }
    }

    /// <summary>Remembers name, IP and MAC of each host while it works, so that it can be recognised at a new address.</summary>
    public class HostIdentityService
    {
        private const string FileName = "known_hosts.json";
        private readonly AppDataStore _store;

        public HostIdentityService(AppDataStore store)
        {
            _store = store;
        }

        public KnownHost FindByIp(string ip)
        {
            return Load().FirstOrDefault(h => h.LastIp == ip);
        }

        public void Remember(string hostName, string ip, string mac)
        {
            if (string.IsNullOrEmpty(ip) || (string.IsNullOrEmpty(hostName) && string.IsNullOrEmpty(mac))) return;
            var hosts = Load();
            var existing = hosts.FirstOrDefault(h => h.LastIp == ip);
            if (existing != null && existing.HostName == hostName && existing.MacAddress == mac) return;
            hosts.RemoveAll(h => h.LastIp == ip);
            hosts.Add(new KnownHost { HostName = hostName, LastIp = ip, MacAddress = mac });
            _store.Save(FileName, hosts);
        }

        /// <summary>True or false when the machine could be identified, null when it does not say who it is.</summary>
        public static bool? IsSameMachine(IHostProbe probe, KnownHost known, string ip)
        {
            string mac = string.IsNullOrEmpty(known.MacAddress) ? null : probe.GetMacAddress(ip);
            if (mac != null && mac == known.MacAddress) return true;
            string name = string.IsNullOrEmpty(known.HostName) ? null : probe.GetComputerName(ip);
            // The name decides when the MAC differs: a host that moved from cable to Wi-Fi is still the same host.
            if (name != null) return name.Equals(known.HostName, StringComparison.OrdinalIgnoreCase);
            return mac != null ? false : (bool?)null;
        }

        private List<KnownHost> Load()
        {
            return _store.Load<List<KnownHost>>(FileName);
        }
    }
}
