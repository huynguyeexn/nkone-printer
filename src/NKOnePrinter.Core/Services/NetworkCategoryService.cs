using System;
using System.Collections.Generic;
using System.Linq;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Reads and changes whether Windows treats a network as Public or Private. Works from Windows 7.</summary>
    public static class NetworkCategoryService
    {
        private static readonly Guid NetworkListManager = new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B");
        private const int Connected = 1;
        // IPv4 with a router or the internet. Leaves out virtual adapters that no other PC can reach.
        private const int Ipv4Routed = 0x20 | 0x40;

        /// <summary>Networks that other PCs can reach this one through.</summary>
        public static List<NetworkInfo> List()
        {
            return Find().Select(n => new NetworkInfo { Name = (string)n.GetName(), Category = (int)n.GetCategory() }).ToList();
        }

        public static OperationResult SetPrivate()
        {
            try
            {
                var changed = new List<string>();
                foreach (dynamic network in Find().Where(n => (int)n.GetCategory() == NetworkInfo.Public))
                {
                    network.SetCategory(NetworkInfo.Private);
                    changed.Add((string)network.GetName());
                }
                return OperationResult.Ok(changed.Count == 0
                    ? "Mạng đã là Private hoặc Domain."
                    : "Đã đổi mạng \"" + string.Join(", ", changed) + "\" sang Private.");
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Không đổi được loại mạng sang Private: " + ex.Message);
            }
        }

        private static List<dynamic> Find()
        {
            dynamic manager = Activator.CreateInstance(Type.GetTypeFromCLSID(NetworkListManager, true));
            var all = new List<dynamic>();
            foreach (dynamic network in manager.GetNetworks(Connected)) all.Add(network);
            var routed = all.Where(n => ((int)n.GetConnectivity() & Ipv4Routed) != 0).ToList();
            return routed.Count > 0 ? routed : all;
        }
    }
}
