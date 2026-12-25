using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace NKOnePrinter.Core.Native
{
    public static class NetShareNative
    {
        private const uint STYPE_MASK = 0x000000FF;
        private const uint STYPE_PRINTQ = 1;
        private const int ERROR_MORE_DATA = 234;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHARE_INFO_1
        {
            public string shi1_netname;
            public uint shi1_type;
            public string shi1_remark;
        }

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int NetShareEnum(string serverName, int level, out IntPtr buffer, int maxLength, out int read, out int total, ref int resume);

        [DllImport("netapi32.dll")]
        private static extern int NetApiBufferFree(IntPtr buffer);

        /// <summary>Share name and remark of every printer a computer shares. Returns a Win32 error, 0 when it worked.</summary>
        public static int ListPrinterShares(string host, List<KeyValuePair<string, string>> printers)
        {
            int resume = 0;
            int error;
            do
            {
                IntPtr buffer;
                int read, total;
                error = NetShareEnum(@"\\" + host, 1, out buffer, -1, out read, out total, ref resume);
                if (buffer == IntPtr.Zero) return error;
                try
                {
                    if (error != 0 && error != ERROR_MORE_DATA) return error;
                    int size = Marshal.SizeOf(typeof(SHARE_INFO_1));
                    for (int i = 0; i < read; i++)
                    {
                        var share = (SHARE_INFO_1)Marshal.PtrToStructure(IntPtr.Add(buffer, i * size), typeof(SHARE_INFO_1));
                        if ((share.shi1_type & STYPE_MASK) == STYPE_PRINTQ)
                            printers.Add(new KeyValuePair<string, string>(share.shi1_netname, share.shi1_remark ?? string.Empty));
                    }
                    if (read == 0) return 0;
                }
                finally
                {
                    NetApiBufferFree(buffer);
                }
            }
            while (error == ERROR_MORE_DATA);
            return error;
        }
    }
}
