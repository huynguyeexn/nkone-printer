using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace NKOnePrinter.Core.Native
{
    /// <summary>
    /// Works on behalf of the person at the keyboard when the app was elevated with somebody else's admin account.
    /// </summary>
    public static class DesktopUserNative
    {
        private const uint ProcessQueryLimitedInformation = 0x1000;
        private const uint TokenRead = 0x0002 | 0x0008; // TOKEN_DUPLICATE | TOKEN_QUERY
        private const uint TokenLaunch = TokenRead | 0x0001 | 0x0004 | 0x0080 | 0x0100; // plus ASSIGN_PRIMARY, IMPERSONATE, ADJUST_DEFAULT, ADJUST_SESSIONID
        private const int WtsUserName = 5;
        private const int WtsDomainName = 7;
        private const uint CreateNoWindow = 0x08000000;
        private const uint WaitTimeout = 0x00000102;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess, hThread;
            public int dwProcessId, dwThreadId;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attributes, int impersonationLevel, int tokenType, out IntPtr copy);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcessWithTokenW(IntPtr token, uint logonFlags, string application, StringBuilder commandLine,
            uint flags, IntPtr environment, string directory, ref STARTUPINFO startup, out PROCESS_INFORMATION info);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(IntPtr process, out int exitCode);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool WTSQuerySessionInformation(IntPtr server, int session, int infoClass, out IntPtr buffer, out int bytes);

        [DllImport("wtsapi32.dll")]
        private static extern void WTSFreeMemory(IntPtr buffer);

        /// <summary>DOMAIN\user signed in to a Windows session, or null.</summary>
        public static string GetSessionUser(int session)
        {
            string user = QuerySession(session, WtsUserName);
            return string.IsNullOrEmpty(user) ? null : QuerySession(session, WtsDomainName) + "\\" + user;
        }

        private static string QuerySession(int session, int infoClass)
        {
            IntPtr buffer;
            int bytes;
            if (!WTSQuerySessionInformation(IntPtr.Zero, session, infoClass, out buffer, out bytes)) return null;
            try { return Marshal.PtrToStringUni(buffer); }
            finally { WTSFreeMemory(buffer); }
        }

        /// <summary>Returns the account a process runs as. The caller disposes it.</summary>
        public static WindowsIdentity GetProcessIdentity(int pid)
        {
            IntPtr token = OpenToken(pid);
            try { return new WindowsIdentity(token); }
            finally { CloseHandle(token); }
        }

        /// <summary>Runs a command as the account of another process and returns its exit code, or null on timeout.</summary>
        public static int? RunAs(int pid, string application, string arguments, int timeoutMs)
        {
            IntPtr token = OpenToken(pid);
            IntPtr primary = IntPtr.Zero;
            try
            {
                if (!DuplicateTokenEx(token, TokenLaunch, IntPtr.Zero, 2, 1, out primary)) throw new Win32Exception();
                var startup = new STARTUPINFO();
                startup.cb = Marshal.SizeOf(startup);
                PROCESS_INFORMATION info;
                var commandLine = new StringBuilder("\"" + application + "\" " + arguments);
                // LOGON_WITH_PROFILE: printer connections are stored in the user's registry hive.
                if (!CreateProcessWithTokenW(primary, 1, application, commandLine, CreateNoWindow, IntPtr.Zero, null, ref startup, out info))
                    throw new Win32Exception();
                try
                {
                    if (WaitForSingleObject(info.hProcess, (uint)timeoutMs) == WaitTimeout) return null;
                    int exitCode;
                    return GetExitCodeProcess(info.hProcess, out exitCode) ? exitCode : -1;
                }
                finally
                {
                    CloseHandle(info.hThread);
                    CloseHandle(info.hProcess);
                }
            }
            finally
            {
                if (primary != IntPtr.Zero) CloseHandle(primary);
                CloseHandle(token);
            }
        }

        private static IntPtr OpenToken(int pid)
        {
            // The process belongs to another account, so its own permissions may not mention administrators.
            System.Diagnostics.Process.EnterDebugMode();
            IntPtr process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
            if (process == IntPtr.Zero) throw new Win32Exception();
            try
            {
                IntPtr token;
                if (!OpenProcessToken(process, TokenRead, out token)) throw new Win32Exception();
                return token;
            }
            finally
            {
                CloseHandle(process);
            }
        }
    }
}
