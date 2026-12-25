using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Reads and widens the list of accounts that may print on a printer.</summary>
    public static class PrinterPermissionService
    {
        private const uint ReadControl = 0x00020000;
        private const uint WriteDac = 0x00040000;
        private const int PrintAccess = 0x00000008 | 0x00020000; // What the Print box in Printer properties gives.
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
            var descriptor = Read(printerName);
            return descriptor == null ? (bool?)null : AllowsEveryone(descriptor);
        }

        /// <summary>Whether this account is on the list by itself or as part of everyone. Null when unknown.</summary>
        public static bool? CanPrint(string printerName, SecurityIdentifier sid)
        {
            var descriptor = Read(printerName);
            return descriptor == null ? (bool?)null : Allows(descriptor, sid);
        }

        /// <summary>Lets an account print, and leaves every other line of the list as it is.</summary>
        public static OperationResult Grant(string printerName, SecurityIdentifier sid)
        {
            var current = Read(printerName);
            if (current == null) return OperationResult.Fail("Không đọc được quyền của máy in \"" + printerName + "\".");
            if (current.DiscretionaryAcl == null) return OperationResult.Ok("Máy in này không giới hạn người in.");

            // Only the list of permissions is sent, so the owner and the audit settings stay untouched.
            var changed = new RawSecurityDescriptor(ControlFlags.DiscretionaryAclPresent | ControlFlags.SelfRelative, null, null, null, WithPrintAccess(current.DiscretionaryAcl, sid));
            var bytes = new byte[changed.BinaryLength];
            changed.GetBinaryForm(bytes, 0);

            var access = new WinSpoolNative.PRINTER_DEFAULTS { DesiredAccess = ReadControl | WriteDac };
            IntPtr handle;
            if (!WinSpoolNative.OpenPrinter(printerName, out handle, ref access)) return Failed(Marshal.GetLastWin32Error());
            IntPtr descriptor = Marshal.AllocHGlobal(bytes.Length);
            IntPtr info = Marshal.AllocHGlobal(IntPtr.Size); // PRINTER_INFO_3 holds only a pointer to the descriptor.
            try
            {
                Marshal.Copy(bytes, 0, descriptor, bytes.Length);
                Marshal.WriteIntPtr(info, descriptor);
                return WinSpoolNative.SetPrinter(handle, 3, info, 0) ? OperationResult.Ok(string.Empty) : Failed(Marshal.GetLastWin32Error());
            }
            finally
            {
                Marshal.FreeHGlobal(info);
                Marshal.FreeHGlobal(descriptor);
                WinSpoolNative.ClosePrinter(handle);
            }
        }

        private static OperationResult Failed(int error)
        {
            return OperationResult.Fail("Không đổi được quyền in: " + ErrorCodeCatalog.Lookup(error).SummaryVi, error);
        }

        /// <summary>Windows wants denied entries first, then allowed ones, then inherited ones.</summary>
        public static RawAcl WithPrintAccess(RawAcl list, SecurityIdentifier sid)
        {
            var changed = new RawAcl(list.Revision, list.Count + 1);
            foreach (var ace in list)
            {
                var common = ace as CommonAce;
                bool deniesSame = common != null && common.AceQualifier == AceQualifier.AccessDenied && (common.AccessMask & PrintRights) != 0 && common.SecurityIdentifier == sid;
                if (!deniesSame) changed.InsertAce(changed.Count, ace);
            }
            int position = 0;
            while (position < changed.Count && !changed[position].IsInherited && IsDenied(changed[position])) position++;
            changed.InsertAce(position, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, PrintAccess, sid, false, null));
            return changed;
        }

        private static bool IsDenied(GenericAce ace)
        {
            var qualified = ace as QualifiedAce;
            return qualified != null && qualified.AceQualifier == AceQualifier.AccessDenied;
        }

        private static RawSecurityDescriptor Read(string printerName)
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
                return new RawSecurityDescriptor(bytes, 0);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
                WinSpoolNative.ClosePrinter(handle);
            }
        }

        public static bool AllowsEveryone(RawSecurityDescriptor descriptor)
        {
            return Allows(descriptor, null);
        }

        /// <param name="account">Also counts what is given to this account alone. Null for everyone.</param>
        public static bool Allows(RawSecurityDescriptor descriptor, SecurityIdentifier account)
        {
            if (descriptor.DiscretionaryAcl == null) return true; // No list at all means no restriction.
            var aces = descriptor.DiscretionaryAcl.Cast<GenericAce>().OfType<CommonAce>()
                .Where(a => (a.AceFlags & AceFlags.InheritOnly) == 0 && (a.AccessMask & PrintRights) != 0
                    && (a.SecurityIdentifier == account || OrdinaryGroups.Any(g => a.SecurityIdentifier.IsWellKnown(g)))).ToList();
            return aces.Any(a => a.AceQualifier == AceQualifier.AccessAllowed) && aces.All(a => a.AceQualifier != AceQualifier.AccessDenied);
        }
    }
}
