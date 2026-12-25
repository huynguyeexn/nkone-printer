using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Native
{
    public static class CredManNative
    {
        public const uint CRED_TYPE_GENERIC = 1;
        public const uint CRED_TYPE_DOMAIN_PASSWORD = 2;
        public const uint CRED_PERSIST_LOCAL_MACHINE = 2;
        public const uint CRED_PERSIST_ENTERPRISE = 3;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct CREDENTIAL
        {
            public uint Flags;
            public uint Type;
            public string TargetName;
            public string Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist;
            public uint AttributeCount;
            public IntPtr Attributes;
            public string TargetAlias;
            public string UserName;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CredEnumerate(string filter, uint flag, out uint count, out IntPtr pCredentials);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CredWrite(ref CREDENTIAL userCredential, uint flags);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CredDelete(string target, uint type, uint flags);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern void CredFree(IntPtr buffer);

        public static List<CredentialInfo> EnumerateAll(out int lastError)
        {
            lastError = 0;
            var list = new List<CredentialInfo>();
            uint count;
            IntPtr pCreds;

            if (!CredEnumerate(null, 0, out count, out pCreds))
            {
                int err = Marshal.GetLastWin32Error();
                if (err != 1168) // ERROR_NOT_FOUND
                {
                    lastError = err;
                }
                return list;
            }

            try
            {
                for (int i = 0; i < count; i++)
                {
                    IntPtr ptr = Marshal.ReadIntPtr(pCreds, i * IntPtr.Size);
                    var cred = (CREDENTIAL)Marshal.PtrToStructure(ptr, typeof(CREDENTIAL));
                    long ft = ((long)cred.LastWritten.dwHighDateTime << 32) | (uint)cred.LastWritten.dwLowDateTime;
                    DateTime dt = ft > 0 ? DateTime.FromFileTime(ft) : DateTime.MinValue;

                    list.Add(new CredentialInfo
                    {
                        TargetName = cred.TargetName ?? string.Empty,
                        UserName = cred.UserName ?? string.Empty,
                        CredentialType = FormatCredType(cred.Type),
                        Persistence = FormatPersist(cred.Persist),
                        LastWritten = dt
                    });
                }
            }
            finally
            {
                CredFree(pCreds);
            }

            return list;
        }

        public static bool SaveDomainCredential(string targetHost, string userName, string password, out int lastError)
        {
            lastError = 0;
            byte[] secret = Encoding.Unicode.GetBytes(password ?? string.Empty);
            IntPtr blob = Marshal.AllocHGlobal(secret.Length);
            try
            {
                if (secret.Length > 0)
                {
                    Marshal.Copy(secret, 0, blob, secret.Length);
                }

                var cred = new CREDENTIAL
                {
                    Type = CRED_TYPE_DOMAIN_PASSWORD,
                    TargetName = targetHost,
                    UserName = userName,
                    CredentialBlob = blob,
                    CredentialBlobSize = (uint)secret.Length,
                    Persist = CRED_PERSIST_ENTERPRISE
                };

                if (!CredWrite(ref cred, 0))
                {
                    lastError = Marshal.GetLastWin32Error();
                    return false;
                }
                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(blob);
            }
        }

        public static bool DeleteCredential(string targetName, out int lastError)
        {
            lastError = 0;
            if (CredDelete(targetName, CRED_TYPE_DOMAIN_PASSWORD, 0))
                return true;
            if (CredDelete(targetName, CRED_TYPE_GENERIC, 0))
                return true;
            lastError = Marshal.GetLastWin32Error();
            return false;
        }

        private static string FormatCredType(uint type)
        {
            if (type == CRED_TYPE_DOMAIN_PASSWORD) return Services.CredentialService.DomainType;
            if (type == CRED_TYPE_GENERIC) return "Generic";
            return "Type(" + type + ")";
        }

        private static string FormatPersist(uint persist)
        {
            if (persist == 1) return "Session";
            if (persist == CRED_PERSIST_LOCAL_MACHINE) return "LocalMachine";
            if (persist == CRED_PERSIST_ENTERPRISE) return "Enterprise";
            return persist.ToString();
        }
    }
}
