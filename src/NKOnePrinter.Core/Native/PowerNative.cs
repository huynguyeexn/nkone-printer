using System;
using System.Runtime.InteropServices;

namespace NKOnePrinter.Core.Native
{
    public static class PowerNative
    {
        private static Guid SleepSubgroup = new Guid("238C9FA8-0AAD-41ED-83F4-97BE242C8F20");
        private static Guid StandbyIdle = new Guid("29F6C1DB-86DA-48C5-9FDB-F2B67B1F44DA");

        private static Guid UsbSubgroup = new Guid("2A737441-1930-4402-8D77-B2BEBBA308A3");
        private static Guid UsbSuspend = new Guid("48E6B7A6-50F5-4782-A5D4-53BB8F07E226");

        [DllImport("powrprof.dll")]
        private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);

        [DllImport("powrprof.dll")]
        private static extern uint PowerReadACValueIndex(IntPtr root, IntPtr scheme, ref Guid subgroup, ref Guid setting, out uint value);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        /// <summary>Idle seconds before the PC sleeps on mains power, 0 for never, or null when it cannot be read.</summary>
        public static uint? GetSleepTimeout()
        {
            return ReadOnMains(ref SleepSubgroup, ref StandbyIdle);
        }

        /// <summary>0 when USB ports keep their power on mains, or null when it cannot be read.</summary>
        public static uint? GetUsbSuspend()
        {
            return ReadOnMains(ref UsbSubgroup, ref UsbSuspend);
        }

        private static uint? ReadOnMains(ref Guid subgroup, ref Guid setting)
        {
            IntPtr scheme;
            if (PowerGetActiveScheme(IntPtr.Zero, out scheme) != 0) return null;
            try
            {
                uint value;
                return PowerReadACValueIndex(IntPtr.Zero, scheme, ref subgroup, ref setting, out value) == 0 ? value : (uint?)null;
            }
            finally
            {
                LocalFree(scheme);
            }
        }
    }
}
