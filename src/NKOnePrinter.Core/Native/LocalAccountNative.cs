using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Native
{
    /// <summary>
    /// Local account, machine SID and logon-right calls. These use Win32 directly rather than net.exe,
    /// so a password never reaches a command line or the command log.
    /// </summary>
    public static class LocalAccountNative
    {
        public const int NERR_Success = 0;
        public const int NERR_UserExists = 2224;
        public const string DenyNetworkLogonRight = "SeDenyNetworkLogonRight";
        public const string DenyInteractiveLogonRight = "SeDenyInteractiveLogonRight";
        public const string DenyRemoteInteractiveLogonRight = "SeDenyRemoteInteractiveLogonRight";

        private const uint USER_PRIV_USER = 1;
        private const uint UF_SCRIPT = 0x0001;
        private const uint UF_ACCOUNTDISABLE = 0x0002;
        private const uint UF_LOCKOUT = 0x0010;
        private const uint UF_NORMAL_ACCOUNT = 0x0200;
        private const uint UF_DONT_EXPIRE_PASSWD = 0x10000;

        private const uint FILTER_NORMAL_ACCOUNT = 0x0002;
        private const uint MAX_PREFERRED_LENGTH = 0xFFFFFFFF;

        private const uint POLICY_LOOKUP_NAMES = 0x0800;
        private const uint POLICY_CREATE_ACCOUNT = 0x0010;
        private const uint POLICY_VIEW_LOCAL_INFORMATION = 0x0001;
        private const uint STATUS_OBJECT_NAME_NOT_FOUND = 0xC0000034;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct USER_INFO_1
        {
            public string usri1_name;
            public string usri1_password;
            public uint usri1_password_age;
            public uint usri1_priv;
            public string usri1_home_dir;
            public string usri1_comment;
            public uint usri1_flags;
            public string usri1_script_path;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct USER_INFO_1003
        {
            [MarshalAs(UnmanagedType.LPWStr)]
            public string usri1003_password;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct USER_INFO_1008
        {
            public uint usri1008_flags;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct USER_MODALS_INFO_2
        {
            public IntPtr usrmod2_domain_name;
            public IntPtr usrmod2_domain_id;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct USER_MODALS_INFO_3
        {
            public uint usrmod3_lockout_duration;
            public uint usrmod3_lockout_observation_window;
            public uint usrmod3_lockout_threshold;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LSA_OBJECT_ATTRIBUTES
        {
            public int Length;
            public IntPtr RootDirectory;
            public IntPtr ObjectName;
            public uint Attributes;
            public IntPtr SecurityDescriptor;
            public IntPtr SecurityQualityOfService;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LSA_UNICODE_STRING
        {
            public ushort Length;
            public ushort MaximumLength;
            public IntPtr Buffer;
        }

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int NetUserAdd(string servername, uint level, ref USER_INFO_1 buf, out uint parmErr);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int NetUserGetInfo(string servername, string username, uint level, out IntPtr bufptr);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int NetUserSetInfo(string servername, string username, uint level, ref USER_INFO_1008 buf, out uint parmErr);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "NetUserSetInfo")]
        private static extern int NetUserSetPassword(string servername, string username, uint level, ref USER_INFO_1003 buf, out uint parmErr);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int NetUserDel(string servername, string username);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int NetUserModalsGet(string servername, uint level, out IntPtr bufptr);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int NetUserModalsSet(string servername, uint level, ref USER_MODALS_INFO_3 buf, out uint parmErr);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int NetUserEnum(string servername, uint level, uint filter, out IntPtr bufptr, uint prefmaxlen,
            out uint entriesread, out uint totalentries, IntPtr resumeHandle);

        [DllImport("netapi32.dll")]
        private static extern int NetApiBufferFree(IntPtr buffer);

        [DllImport("advapi32.dll")]
        private static extern uint LsaOpenPolicy(IntPtr systemName, ref LSA_OBJECT_ATTRIBUTES attributes, uint access, out IntPtr policy);

        [DllImport("advapi32.dll")]
        private static extern uint LsaClose(IntPtr policy);

        [DllImport("advapi32.dll")]
        private static extern uint LsaFreeMemory(IntPtr buffer);

        [DllImport("advapi32.dll")]
        private static extern int LsaNtStatusToWinError(uint status);

        [DllImport("advapi32.dll")]
        private static extern uint LsaEnumerateAccountRights(IntPtr policy, byte[] sid, out IntPtr rights, out uint count);

        [DllImport("advapi32.dll")]
        private static extern uint LsaAddAccountRights(IntPtr policy, byte[] sid, LSA_UNICODE_STRING[] rights, uint count);

        [DllImport("advapi32.dll")]
        private static extern uint LsaRemoveAccountRights(IntPtr policy, byte[] sid, [MarshalAs(UnmanagedType.U1)] bool allRights, LSA_UNICODE_STRING[] rights, uint count);

        /// <summary>Returns the machine SID (S-1-5-21-x-y-z), or null if Windows does not report one.</summary>
        public static SecurityIdentifier GetMachineSid()
        {
            IntPtr buf;
            if (NetUserModalsGet(null, 2, out buf) != NERR_Success) return null;
            try
            {
                var info = (USER_MODALS_INFO_2)Marshal.PtrToStructure(buf, typeof(USER_MODALS_INFO_2));
                return info.usrmod2_domain_id == IntPtr.Zero ? null : new SecurityIdentifier(info.usrmod2_domain_id);
            }
            finally
            {
                NetApiBufferFree(buf);
            }
        }

        /// <summary>
        /// Creates a local account that belongs to no local group. That alone does not stop a sign-in at the PC,
        /// because the Users group contains Authenticated Users; deny the interactive logon rights as well.
        /// </summary>
        public static int AddUser(string userName, string password, string comment)
        {
            var info = new USER_INFO_1
            {
                usri1_name = userName,
                usri1_password = password,
                usri1_priv = USER_PRIV_USER,
                usri1_comment = comment,
                usri1_flags = UF_SCRIPT | UF_NORMAL_ACCOUNT | UF_DONT_EXPIRE_PASSWD
            };
            uint parmErr;
            return NetUserAdd(null, 1, ref info, out parmErr);
        }

        /// <summary>Returns a Windows error code, 0 when done.</summary>
        public static int SetPassword(string userName, string password)
        {
            var info = new USER_INFO_1003 { usri1003_password = password };
            uint parmErr;
            return NetUserSetPassword(null, userName, 1003, ref info, out parmErr);
        }

        /// <summary>Returns a Windows error code, 0 when done.</summary>
        public static int DeleteUser(string userName)
        {
            return NetUserDel(null, userName);
        }

        /// <summary>The local accounts whose comment is exactly the given one.</summary>
        public static List<ShareAccountInfo> ListUsers(string comment)
        {
            return EnumerateUsers().Where(u => u.usri1_comment == comment).Select(u => new ShareAccountInfo
            {
                Name = u.usri1_name,
                IsDisabled = (u.usri1_flags & UF_ACCOUNTDISABLE) != 0,
                IsLocked = (u.usri1_flags & UF_LOCKOUT) != 0,
                PasswordSetAt = DateTime.Now.AddSeconds(-(double)u.usri1_password_age)
            }).ToList();
        }

        private static List<USER_INFO_1> EnumerateUsers()
        {
            IntPtr buf;
            uint read, total;
            ThrowOnError(NetUserEnum(null, 1, FILTER_NORMAL_ACCOUNT, out buf, MAX_PREFERRED_LENGTH, out read, out total, IntPtr.Zero));
            try
            {
                int size = Marshal.SizeOf(typeof(USER_INFO_1));
                return Enumerable.Range(0, (int)read).Select(i => (USER_INFO_1)Marshal.PtrToStructure(IntPtr.Add(buf, i * size), typeof(USER_INFO_1))).ToList();
            }
            finally
            {
                NetApiBufferFree(buf);
            }
        }

        public static SecurityIdentifier GetLocalAccountSid(string userName)
        {
            return (SecurityIdentifier)new NTAccount(Environment.MachineName, userName).Translate(typeof(SecurityIdentifier));
        }

        /// <summary>Resolves the built-in Guest account by RID 501, because its name is localized.</summary>
        public static SecurityIdentifier GetGuestSid()
        {
            var machine = GetMachineSid();
            return machine == null ? null : new SecurityIdentifier(machine.Value + "-501");
        }

        public static bool IsAccountEnabled(SecurityIdentifier sid)
        {
            uint flags;
            ThrowOnError(GetFlags(AccountName(sid), out flags));
            return (flags & UF_ACCOUNTDISABLE) == 0;
        }

        public static void SetAccountEnabled(SecurityIdentifier sid, bool enabled)
        {
            string name = AccountName(sid);
            uint flags;
            ThrowOnError(GetFlags(name, out flags));
            var info = new USER_INFO_1008
            {
                usri1008_flags = enabled ? flags & ~UF_ACCOUNTDISABLE : flags | UF_ACCOUNTDISABLE
            };
            uint parmErr;
            ThrowOnError(NetUserSetInfo(null, name, 1008, ref info, out parmErr));
        }

        public static bool HasAccountRight(SecurityIdentifier sid, string right)
        {
            return WithPolicy(policy =>
            {
                IntPtr buf;
                uint count;
                uint status = LsaEnumerateAccountRights(policy, SidBytes(sid), out buf, out count);
                if (status == STATUS_OBJECT_NAME_NOT_FOUND) return false;
                ThrowOnNtStatus(status);
                try
                {
                    int size = Marshal.SizeOf(typeof(LSA_UNICODE_STRING));
                    for (int i = 0; i < count; i++)
                    {
                        var item = (LSA_UNICODE_STRING)Marshal.PtrToStructure(IntPtr.Add(buf, i * size), typeof(LSA_UNICODE_STRING));
                        if (Marshal.PtrToStringUni(item.Buffer, item.Length / 2) == right) return true;
                    }
                    return false;
                }
                finally
                {
                    LsaFreeMemory(buf);
                }
            });
        }

        public static void SetAccountRight(SecurityIdentifier sid, string right, bool granted)
        {
            if (HasAccountRight(sid, right) == granted) return;

            IntPtr text = Marshal.StringToHGlobalUni(right);
            try
            {
                var rights = new[]
                {
                    new LSA_UNICODE_STRING
                    {
                        Buffer = text,
                        Length = (ushort)(right.Length * 2),
                        MaximumLength = (ushort)((right.Length + 1) * 2)
                    }
                };
                WithPolicy(policy =>
                {
                    ThrowOnNtStatus(granted
                        ? LsaAddAccountRights(policy, SidBytes(sid), rights, 1)
                        : LsaRemoveAccountRights(policy, SidBytes(sid), false, rights, 1));
                    return true;
                });
            }
            finally
            {
                Marshal.FreeHGlobal(text);
            }
        }

        public static LockoutPolicy GetLockoutPolicy()
        {
            IntPtr buf;
            ThrowOnError(NetUserModalsGet(null, 3, out buf));
            try
            {
                var info = (USER_MODALS_INFO_3)Marshal.PtrToStructure(buf, typeof(USER_MODALS_INFO_3));
                return new LockoutPolicy
                {
                    Threshold = info.usrmod3_lockout_threshold,
                    DurationSeconds = info.usrmod3_lockout_duration,
                    WindowSeconds = info.usrmod3_lockout_observation_window
                };
            }
            finally
            {
                NetApiBufferFree(buf);
            }
        }

        public static void SetLockoutPolicy(LockoutPolicy policy)
        {
            var info = new USER_MODALS_INFO_3
            {
                usrmod3_lockout_threshold = policy.Threshold,
                usrmod3_lockout_duration = policy.DurationSeconds,
                usrmod3_lockout_observation_window = policy.WindowSeconds
            };
            uint parmErr;
            ThrowOnError(NetUserModalsSet(null, 3, ref info, out parmErr));
        }

        /// <summary>Unlocks every local account that is locked out, and returns their names.</summary>
        public static List<string> UnlockLockedAccounts()
        {
            var unlocked = new List<string>();
            foreach (var user in EnumerateUsers().Where(u => (u.usri1_flags & UF_LOCKOUT) != 0))
            {
                var info = new USER_INFO_1008 { usri1008_flags = user.usri1_flags & ~UF_LOCKOUT };
                uint parmErr;
                ThrowOnError(NetUserSetInfo(null, user.usri1_name, 1008, ref info, out parmErr));
                unlocked.Add(user.usri1_name);
            }
            return unlocked;
        }

        private static string AccountName(SecurityIdentifier sid)
        {
            string full = sid.Translate(typeof(NTAccount)).Value;
            return full.Substring(full.IndexOf('\\') + 1);
        }

        private static int GetFlags(string name, out uint flags)
        {
            flags = 0;
            IntPtr buf;
            int rc = NetUserGetInfo(null, name, 1, out buf);
            if (rc != NERR_Success) return rc;
            try
            {
                flags = ((USER_INFO_1)Marshal.PtrToStructure(buf, typeof(USER_INFO_1))).usri1_flags;
                return NERR_Success;
            }
            finally
            {
                NetApiBufferFree(buf);
            }
        }

        private static byte[] SidBytes(SecurityIdentifier sid)
        {
            var bytes = new byte[sid.BinaryLength];
            sid.GetBinaryForm(bytes, 0);
            return bytes;
        }

        private static T WithPolicy<T>(Func<IntPtr, T> action)
        {
            var attributes = new LSA_OBJECT_ATTRIBUTES();
            IntPtr policy;
            ThrowOnNtStatus(LsaOpenPolicy(IntPtr.Zero, ref attributes,
                POLICY_LOOKUP_NAMES | POLICY_CREATE_ACCOUNT | POLICY_VIEW_LOCAL_INFORMATION, out policy));
            try
            {
                return action(policy);
            }
            finally
            {
                LsaClose(policy);
            }
        }

        private static void ThrowOnError(int code)
        {
            if (code != NERR_Success) throw new Win32Exception(code);
        }

        private static void ThrowOnNtStatus(uint status)
        {
            if (status != 0) throw new Win32Exception(LsaNtStatusToWinError(status));
        }
    }
}
