using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace NKOnePrinter.Core.Native
{
    public static class NetUseNative
    {
        public const int RESOURCETYPE_ANY = 0x00000000;
        public const int RESOURCETYPE_DISK = 0x00000001;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct NETRESOURCE
        {
            public int dwScope;
            public int dwType;
            public int dwDisplayType;
            public int dwUsage;
            public string lpLocalName;
            public string lpRemoteName;
            public string lpComment;
            public string lpProvider;
        }

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        public static extern int WNetAddConnection2(
            ref NETRESOURCE lpNetResource,
            string lpPassword,
            string lpUserName,
            int dwFlags);

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        public static extern int WNetCancelConnection2(
            string lpName,
            int dwFlags,
            bool fForce);

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        private static extern int WNetOpenEnum(int scope, int type, int usage, IntPtr resource, out IntPtr handle);

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        private static extern int WNetEnumResource(IntPtr handle, ref int count, IntPtr buffer, ref int size);

        [DllImport("mpr.dll")]
        private static extern int WNetCloseEnum(IntPtr handle);

        /// <summary>Remote paths this user is connected to now, such as \\host\share.</summary>
        public static List<string> ListConnections()
        {
            const int connected = 1;
            var result = new List<string>();
            IntPtr handle;
            if (WNetOpenEnum(connected, RESOURCETYPE_ANY, 0, IntPtr.Zero, out handle) != 0) return result;
            int size = 16384;
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                while (true)
                {
                    int count = -1; // As many entries as fit.
                    int bytes = size;
                    if (WNetEnumResource(handle, ref count, buffer, ref bytes) != 0) return result;
                    for (int i = 0; i < count; i++)
                    {
                        var entry = (NETRESOURCE)Marshal.PtrToStructure(IntPtr.Add(buffer, i * Marshal.SizeOf(typeof(NETRESOURCE))), typeof(NETRESOURCE));
                        if (!string.IsNullOrEmpty(entry.lpRemoteName)) result.Add(entry.lpRemoteName);
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
                WNetCloseEnum(handle);
            }
        }

        /// <summary>
        /// Signs in with the given account, or with the current one when no user name is given. An empty password is sent as
        /// it is, because null makes Windows use the password of the current user instead.
        /// </summary>
        public static int TestSmbConnection(string uncPath, string userName = null, string password = null)
        {
            var nr = new NETRESOURCE
            {
                dwType = RESOURCETYPE_ANY,
                lpRemoteName = uncPath
            };

            return WNetAddConnection2(
                ref nr,
                string.IsNullOrEmpty(userName) ? null : password ?? string.Empty,
                string.IsNullOrEmpty(userName) ? null : userName,
                0);
        }

        public static int DisconnectSmb(string uncPath, bool force = true)
        {
            return WNetCancelConnection2(uncPath, 0, force);
        }
    }
}
