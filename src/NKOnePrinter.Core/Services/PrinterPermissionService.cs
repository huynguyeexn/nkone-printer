using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Tells whether an ordinary account may print on a shared printer.</summary>
    public static class PrinterPermissionService
    {
        private const uint ReadControl = 0x00020000;
        private const int PrintRights = 0x00000008 | 0x10000000 | 0x20000000; // PRINTER_ACCESS_USE, GENERIC_ALL, GENERIC_EXECUTE

        private static readonly WellKnownSidType[] OrdinaryGroups =
        {
            WellKnownSidType.WorldSid, WellKnownSidType.AuthenticatedUserSid, WellKnownSidType.NetworkSid, WellKnownSidType.BuiltinUsersSid
        };

        [DllImport("advapi32.dll")]
        private static extern uint GetSecurityDescriptorLength(IntPtr descriptor);

        /// <summary>Returns null when the permissions cannot be read.</summary>
        public static bool? EveryoneCanPrint(string printerName)
        {
            var access = new WinSpoolNative.PRINTER_DEFAULTS { DesiredAccess = ReadControl };
            IntPtr handle;
            if (!WinSpoolNative.OpenPrinter(printerName, out handle, ref access)) return null;
            IntPtr buffer = IntPtr.Zero;
            try
            {
                uint needed;
                WinSpoolNative.GetPrinter(handle, 3, IntPtr.Zero, 0, out needed);
                if (needed == 0) return null;
                buffer = Marshal.AllocHGlobal((int)needed);
                if (!WinSpoolNative.GetPrinter(handle, 3, buffer, needed, out needed)) return null;
                IntPtr descriptor = Marshal.ReadIntPtr(buffer); // PRINTER_INFO_3 holds only this pointer.
                if (descriptor == IntPtr.Zero) return null;
                var bytes = new byte[GetSecurityDescriptorLength(descriptor)];
                Marshal.Copy(descriptor, bytes, 0, bytes.Length);
                return AllowsEveryone(new RawSecurityDescriptor(bytes, 0));
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
                WinSpoolNative.ClosePrinter(handle);
            }
        }

        public static bool AllowsEveryone(RawSecurityDescriptor descriptor)
        {
            if (descriptor.DiscretionaryAcl == null) return true; // No list at all means no restriction.
            var aces = descriptor.DiscretionaryAcl.Cast<GenericAce>().OfType<CommonAce>()
                .Where(a => (a.AceFlags & AceFlags.InheritOnly) == 0 && (a.AccessMask & PrintRights) != 0
                    && OrdinaryGroups.Any(g => a.SecurityIdentifier.IsWellKnown(g))).ToList();
            return aces.Any(a => a.AceQualifier == AceQualifier.AccessAllowed) && aces.All(a => a.AceQualifier != AceQualifier.AccessDenied);
        }
    }
}
