using System;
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

        public static int TestSmbConnection(string uncPath, string userName = null, string password = null)
        {
            var nr = new NETRESOURCE
            {
                dwType = RESOURCETYPE_ANY,
                lpRemoteName = uncPath
            };

            return WNetAddConnection2(
                ref nr,
                string.IsNullOrEmpty(password) ? null : password,
                string.IsNullOrEmpty(userName) ? null : userName,
                0);
        }

        public static int DisconnectSmb(string uncPath, bool force = true)
        {
            return WNetCancelConnection2(uncPath, 0, force);
        }
    }
}
