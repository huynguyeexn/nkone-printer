using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace NKOnePrinter.Core.Native
{
    /// <summary>Recovery settings of a Windows service (the "Recovery" tab in services.msc).</summary>
    public class ServiceRecovery
    {
        public const int ActionRestart = 1;

        public uint ResetPeriodSeconds { get; set; }
        public string RebootMessage { get; set; }
        public string Command { get; set; }
        /// <summary>Pairs of action type and delay in milliseconds.</summary>
        public List<int[]> Actions { get; set; } = new List<int[]>();
    }

    public static class ServiceRecoveryNative
    {
        private const uint ScManagerConnect = 0x0001;
        private const uint ServiceQueryConfig = 0x0001;
        private const uint ServiceChangeConfig = 0x0002;
        private const uint ServiceStart = 0x0010; // Needed to set a restart action.
        private const uint ConfigFailureActions = 2;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SERVICE_FAILURE_ACTIONS
        {
            public uint ResetPeriod;
            [MarshalAs(UnmanagedType.LPWStr)] public string RebootMsg;
            [MarshalAs(UnmanagedType.LPWStr)] public string Command;
            public uint ActionCount;
            public IntPtr Actions;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenSCManager(string machine, string database, uint access);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenService(IntPtr manager, string name, uint access);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool CloseServiceHandle(IntPtr handle);

        [DllImport("advapi32.dll", EntryPoint = "QueryServiceConfig2W", SetLastError = true)]
        private static extern bool QueryServiceConfig2(IntPtr service, uint level, IntPtr buffer, uint size, out uint needed);

        [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", SetLastError = true)]
        private static extern bool ChangeServiceConfig2(IntPtr service, uint level, ref SERVICE_FAILURE_ACTIONS info);

        public static ServiceRecovery Get(string serviceName)
        {
            return WithService(serviceName, ServiceQueryConfig, service =>
            {
                uint needed;
                QueryServiceConfig2(service, ConfigFailureActions, IntPtr.Zero, 0, out needed);
                IntPtr buffer = Marshal.AllocHGlobal((int)needed);
                try
                {
                    if (!QueryServiceConfig2(service, ConfigFailureActions, buffer, needed, out needed)) throw new Win32Exception();
                    var raw = (SERVICE_FAILURE_ACTIONS)Marshal.PtrToStructure(buffer, typeof(SERVICE_FAILURE_ACTIONS));
                    var result = new ServiceRecovery { ResetPeriodSeconds = raw.ResetPeriod, RebootMessage = raw.RebootMsg, Command = raw.Command };
                    for (int i = 0; i < raw.ActionCount; i++)
                    {
                        result.Actions.Add(new[] { Marshal.ReadInt32(raw.Actions, i * 8), Marshal.ReadInt32(raw.Actions, i * 8 + 4) });
                    }
                    return result;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            });
        }

        public static void Set(string serviceName, ServiceRecovery recovery)
        {
            WithService(serviceName, ServiceQueryConfig | ServiceChangeConfig | ServiceStart, service =>
            {
                // A non-null pointer with a count of zero is what tells Windows to clear the actions.
                IntPtr actions = Marshal.AllocHGlobal(Math.Max(8, recovery.Actions.Count * 8));
                try
                {
                    for (int i = 0; i < recovery.Actions.Count; i++)
                    {
                        Marshal.WriteInt32(actions, i * 8, recovery.Actions[i][0]);
                        Marshal.WriteInt32(actions, i * 8 + 4, recovery.Actions[i][1]);
                    }
                    var raw = new SERVICE_FAILURE_ACTIONS
                    {
                        ResetPeriod = recovery.ResetPeriodSeconds,
                        RebootMsg = recovery.RebootMessage,
                        Command = recovery.Command,
                        ActionCount = (uint)recovery.Actions.Count,
                        Actions = actions
                    };
                    if (!ChangeServiceConfig2(service, ConfigFailureActions, ref raw)) throw new Win32Exception();
                    return true;
                }
                finally
                {
                    Marshal.FreeHGlobal(actions);
                }
            });
        }

        private static T WithService<T>(string name, uint access, Func<IntPtr, T> action)
        {
            IntPtr manager = OpenSCManager(null, null, ScManagerConnect);
            if (manager == IntPtr.Zero) throw new Win32Exception();
            try
            {
                IntPtr service = OpenService(manager, name, access);
                if (service == IntPtr.Zero) throw new Win32Exception();
                try { return action(service); }
                finally { CloseServiceHandle(service); }
            }
            finally
            {
                CloseServiceHandle(manager);
            }
        }
    }
}
