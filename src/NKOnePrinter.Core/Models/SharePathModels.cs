using System;
using System.Collections.Generic;
using System.Linq;

namespace NKOnePrinter.Core.Models
{
    /// <summary>A computer that may share printers. Its name or its address can be unknown, never both.</summary>
    public class LanHost
    {
        public string Name { get; set; }
        public string IpAddress { get; set; }
    }

    public class SharedPrinter
    {
        public string ShareName { get; set; }
        public string Description { get; set; }
    }

    public class SharedPrinterList
    {
        public List<SharedPrinter> Printers { get; set; } = new List<SharedPrinter>();
        /// <summary>Why the list could not be read, otherwise null.</summary>
        public string Error { get; set; }
        /// <summary>The computer wants another account.</summary>
        public bool NeedsLogin { get; set; }
    }

    /// <summary>What a half-typed \\host\printer path is asking for.</summary>
    public class SharePathQuery
    {
        /// <summary>The computer, once the path names one, otherwise null.</summary>
        public string Host { get; private set; }
        /// <summary>What was typed so far of the computer, or of the printer once the computer is known.</summary>
        public string Filter { get; private set; }

        public static SharePathQuery Parse(string text)
        {
            string path = (text ?? string.Empty).Trim().TrimStart('\\');
            int slash = path.IndexOf('\\');
            return slash < 0
                ? new SharePathQuery { Filter = path }
                : new SharePathQuery { Host = path.Substring(0, slash).Trim(), Filter = path.Substring(slash + 1).Trim() };
        }

        public static bool Matches(string value, string filter)
        {
            return string.IsNullOrEmpty(filter) || (value != null && value.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>The name to put in the path: the address when that is what the person searched by, otherwise the name.</summary>
        public static string AddressOf(LanHost host, string filter)
        {
            if (string.IsNullOrEmpty(host.Name)) return host.IpAddress;
            bool byAddress = !string.IsNullOrEmpty(host.IpAddress) && Matches(host.IpAddress, filter) && !Matches(host.Name, filter);
            return byAddress ? host.IpAddress : host.Name;
        }

        /// <summary>Adds a computer, or completes the one already listed. New ones go last so that rows do not move under the mouse.</summary>
        public static void Merge(List<LanHost> hosts, LanHost found)
        {
            var known = hosts.FirstOrDefault(h => Same(h.IpAddress, found.IpAddress) || Same(h.Name, found.Name));
            if (known == null)
            {
                hosts.Add(new LanHost { Name = found.Name, IpAddress = found.IpAddress });
                return;
            }
            if (string.IsNullOrEmpty(known.Name)) known.Name = found.Name;
            // The latest answer wins: a computer can get another address.
            if (!string.IsNullOrEmpty(found.IpAddress)) known.IpAddress = found.IpAddress;
            // A row known by name and a row known by address can turn out to be one computer.
            hosts.RemoveAll(h => h != known && (Same(h.IpAddress, known.IpAddress) || Same(h.Name, known.Name)));
        }

        private static bool Same(string a, string b)
        {
            return !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
