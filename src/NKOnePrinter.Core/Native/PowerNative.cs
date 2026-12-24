using System;
using System.Runtime.InteropServices;

namespace NKOnePrinter.Core.Native
{
    public static class PowerNative
    {
        private static Guid SleepSubgroup = new Guid("238C9FA8-0AAD-41ED-83F4-97BE242C8F20");
        private static Guid StandbyIdle = new Guid("29F6C1DB-86DA-48C5-9FDB-F2B67B1F44DA");

        [DllImport("powrprof.dll")]
        private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);

        [DllImport("powrprof.dll")]
        private static extern uint PowerReadACValueIndex(IntPtr root, IntPtr scheme, ref Guid subgroup, ref Guid setting, out uint value);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        /// <summary>Idle seconds before the PC sleeps on mains power, 0 for never, or null when it cannot be read.</summary>
        public static uint? GetSleepTimeout()
        {
            IntPtr scheme;
            if (PowerGetActiveScheme(IntPtr.Zero, out scheme) != 0) return null;
            try
            {
                uint value;
                return PowerReadACValueIndex(IntPtr.Zero, scheme, ref SleepSubgroup, ref StandbyIdle, out value) == 0 ? value : (uint?)null;
            }
            finally
            {
                LocalFree(scheme);
            }
        }
    }
}
