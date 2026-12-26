using System;
using System.Runtime.InteropServices;

namespace NKOnePrinter.Core.Native
{
    /// <summary>Asks Windows about the process of one service. The Process class would list every process of the PC to answer this.</summary>
    public static class ServiceProcessNative
    {
        private const uint ScManagerConnect = 0x0001;
        private const uint ServiceQueryStatus = 0x0004;
        private const uint ProcessQueryLimitedInformation = 0x1000;

        [StructLayout(LayoutKind.Sequential)]
        private struct SERVICE_STATUS_PROCESS
        {
            public uint ServiceType;
            public uint CurrentState;
            public uint ControlsAccepted;
            public uint Win32ExitCode;
            public uint ServiceSpecificExitCode;
            public uint CheckPoint;
            public uint WaitHint;
            public uint ProcessId;
            public uint ServiceFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_MEMORY_COUNTERS
        {
            public uint Size;
            public uint PageFaultCount;
            public UIntPtr PeakWorkingSetSize;
            public UIntPtr WorkingSetSize;
            public UIntPtr QuotaPeakPagedPoolUsage;
            public UIntPtr QuotaPagedPoolUsage;
            public UIntPtr QuotaPeakNonPagedPoolUsage;
            public UIntPtr QuotaNonPagedPoolUsage;
            public UIntPtr PagefileUsage;
            public UIntPtr PeakPagefileUsage;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenSCManager(string machine, string database, uint access);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenService(IntPtr manager, string name, uint access);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool CloseServiceHandle(IntPtr handle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool QueryServiceStatusEx(IntPtr service, int level, out SERVICE_STATUS_PROCESS status, uint size, out uint needed);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("psapi.dll", SetLastError = true)]
        private static extern bool GetProcessMemoryInfo(IntPtr process, out PROCESS_MEMORY_COUNTERS counters, uint size);

        /// <summary>The process of a service, or 0 when it is not running or cannot be read.</summary>
        public static int GetProcessId(string serviceName)
        {
            IntPtr manager = OpenSCManager(null, null, ScManagerConnect);
            if (manager == IntPtr.Zero) return 0;
            try
            {
                IntPtr service = OpenService(manager, serviceName, ServiceQueryStatus);
                if (service == IntPtr.Zero) return 0;
                try
                {
                    SERVICE_STATUS_PROCESS status;
                    uint needed;
                    return QueryServiceStatusEx(service, 0, out status, (uint)Marshal.SizeOf(typeof(SERVICE_STATUS_PROCESS)), out needed) ? (int)status.ProcessId : 0;
                }
                finally
                {
                    CloseServiceHandle(service);
                }
            }
            finally
            {
                CloseServiceHandle(manager);
            }
        }

        /// <summary>The memory a process has in RAM, or 0 when it cannot be read.</summary>
        public static long GetWorkingSet(int processId)
        {
            IntPtr process = OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
            if (process == IntPtr.Zero) return 0;
            try
            {
                PROCESS_MEMORY_COUNTERS counters;
                uint size = (uint)Marshal.SizeOf(typeof(PROCESS_MEMORY_COUNTERS));
                return GetProcessMemoryInfo(process, out counters, size) ? (long)counters.WorkingSetSize.ToUInt64() : 0;
            }
            finally
            {
                CloseHandle(process);
            }
        }
    }
}
