using System;
using System.Collections.Generic;
using System.Linq;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Reads and enables Windows Firewall rules through its COM interface, which does not depend on the display language.</summary>
    public static class FirewallService
    {
        // Resource IDs keep the rule group names independent of the Windows display language.
        public const string NetworkDiscoveryGroup = "@FirewallAPI.dll,-32752";
        public const string FileAndPrinterSharingGroup = "@FirewallAPI.dll,-28502";

        public const int DomainProfile = 1;
        public const int PrivateProfile = 2;
        public const int PublicProfile = 4;

        public const string SmbPort = "445";
        public const string RpcMapperPort = "RPC-EPMap";
        /// <summary>Ports that Windows hands out to RPC services such as the Spooler.</summary>
        public const string RpcDynamicPort = "RPC";

        private const int Inbound = 1;
        private const int Tcp = 6;
        private const int AnyProtocol = 256;

        private static dynamic OpenPolicy()
        {
            return Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true));
        }

        /// <summary>
        /// Enables a rule group for private and domain networks. Some Windows builds ship these rules for every profile
        /// at once; those are narrowed first, so that nothing opens on public Wi-Fi.
        /// </summary>
        public static int EnableGroup(string group)
        {
            const int domainAndPrivate = DomainProfile | PrivateProfile;
            int enabled = 0;
            foreach (dynamic rule in OpenPolicy().Rules)
            {
                if (!string.Equals((string)rule.Grouping, group, StringComparison.OrdinalIgnoreCase)) continue;
                int profiles = (int)rule.Profiles;
                if ((profiles & domainAndPrivate) == 0) continue;
                if (!(bool)rule.Enabled)
                {
                    if ((profiles & PublicProfile) != 0) rule.Profiles = domainAndPrivate;
                    rule.Enabled = true;
                }
                enabled++;
            }
            return enabled;
        }

        public static List<FirewallRuleInfo> ReadInboundRules()
        {
            var rules = new List<FirewallRuleInfo>();
            foreach (dynamic rule in OpenPolicy().Rules)
            {
                if ((int)rule.Direction != Inbound || !(bool)rule.Enabled) continue;
                int protocol = (int)rule.Protocol;
                if (protocol != Tcp && protocol != AnyProtocol) continue;
                rules.Add(new FirewallRuleInfo
                {
                    Allow = (int)rule.Action == 1,
                    Profiles = (int)rule.Profiles,
                    Protocol = protocol,
                    LocalPorts = protocol == Tcp ? (string)rule.LocalPorts : null,
                    Application = (string)rule.ApplicationName
                });
            }
            return rules;
        }

        public static bool IsFirewallOn(int profile)
        {
            return (bool)OpenPolicy().FirewallEnabled[profile];
        }

        public static bool BlocksAllInbound(int profile)
        {
            return (bool)OpenPolicy().BlockAllInboundTraffic[profile];
        }

        /// <summary>True when the rules let a port through on a profile. As in Windows, a block rule wins over an allow rule.</summary>
        public static bool IsOpen(IEnumerable<FirewallRuleInfo> rules, int profile, string port)
        {
            var matching = rules.Where(r => (r.Profiles & profile) != 0 && CoversPort(r.LocalPorts, port) && CoversProgram(r.Application, port)).ToList();
            return matching.Any(r => r.Allow) && matching.All(r => r.Allow);
        }

        private static bool CoversPort(string ports, string wanted)
        {
            if (string.IsNullOrEmpty(ports) || ports == "*") return true;
            int number;
            if (!int.TryParse(wanted == RpcMapperPort ? "135" : wanted, out number)) number = -1;
            foreach (string part in ports.Split(',').Select(p => p.Trim()))
            {
                if (part.Equals(wanted, StringComparison.OrdinalIgnoreCase)) return true;
                string[] range = part.Split('-');
                int from, to;
                if (number > 0 && int.TryParse(range[0], out from) && int.TryParse(range[range.Length - 1], out to) && number >= from && number <= to) return true;
            }
            return false;
        }

        private static bool CoversProgram(string application, string port)
        {
            if (string.IsNullOrEmpty(application)) return true;
            string owner = port == SmbPort ? "System" : port == RpcMapperPort ? "svchost.exe" : "spoolsv.exe";
            return application.Equals(owner, StringComparison.OrdinalIgnoreCase) || application.EndsWith("\\" + owner, StringComparison.OrdinalIgnoreCase);
        }
    }
}
