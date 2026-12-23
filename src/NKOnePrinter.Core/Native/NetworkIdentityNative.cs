using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace NKOnePrinter.Core.Native
{
    /// <summary>Asks a machine at an address who it is, without logging on to it.</summary>
    public static class NetworkIdentityNative
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WKSTA_INFO_100
        {
            public uint PlatformId;
            [MarshalAs(UnmanagedType.LPWStr)] public string ComputerName;
            [MarshalAs(UnmanagedType.LPWStr)] public string LanGroup;
            public uint VersionMajor;
            public uint VersionMinor;
        }

        [DllImport("iphlpapi.dll")]
        private static extern int SendARP(uint destIp, uint srcIp, byte[] mac, ref int macLength);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int NetWkstaGetInfo(string server, int level, out IntPtr buffer);

        [DllImport("netapi32.dll")]
        private static extern int NetApiBufferFree(IntPtr buffer);

        /// <summary>MAC address of a machine on the same subnet, or null.</summary>
        public static string GetMacAddress(string ipv4)
        {
            IPAddress ip;
            if (!IPAddress.TryParse(ipv4, out ip) || ip.AddressFamily != AddressFamily.InterNetwork) return null;
            try
            {
                var mac = new byte[6];
                int length = mac.Length;
                if (SendARP(BitConverter.ToUInt32(ip.GetAddressBytes(), 0), 0, mac, ref length) != 0 || length != 6) return null;
                return mac.All(b => b == 0) ? null : string.Join("-", mac.Select(b => b.ToString("X2")));
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Computer name of a Windows machine, or null when it does not say.</summary>
        public static string GetComputerName(string address)
        {
            IntPtr buffer = IntPtr.Zero;
            try
            {
                if (NetWkstaGetInfo(@"\\" + address, 100, out buffer) != 0) return null;
                return ((WKSTA_INFO_100)Marshal.PtrToStructure(buffer, typeof(WKSTA_INFO_100))).ComputerName;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (buffer != IntPtr.Zero) NetApiBufferFree(buffer);
            }
        }
    }
}
