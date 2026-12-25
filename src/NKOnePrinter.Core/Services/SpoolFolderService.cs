using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Permissions of the folder where Windows keeps waiting print jobs.</summary>
    public static class SpoolFolderService
    {
        private static string Folder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"spool\PRINTERS"); }
        }

        /// <summary>The drive with waiting jobs, which an administrator can move away from the system drive. Null when it cannot be read.</summary>
        public static SpoolDisk ReadDisk()
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var key = root.OpenSubKey(RegistryAuditService.KeyControlPrint + @"\Printers"))
                {
                    string folder = key == null ? null : key.GetValue("DefaultSpoolDirectory") as string;
                    var drive = new DriveInfo(Path.GetPathRoot(string.IsNullOrEmpty(folder) ? Folder : folder));
                    return new SpoolDisk { Drive = drive.Name.TrimEnd('\\'), FreeBytes = drive.AvailableFreeSpace };
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) { return null; }
        }

        /// <summary>Returns null when the permissions cannot be read.</summary>
        public static bool? IsWritable()
        {
            try { return AllowsPrinting(Directory.GetAccessControl(Folder, AccessControlSections.Access)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        /// <summary>The Spooler writes as SYSTEM, and creates each job file as the person who prints.</summary>
        public static bool AllowsPrinting(DirectorySecurity security)
        {
            var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Where(r => r.AccessControlType == AccessControlType.Allow).ToList();
            return Allows(rules, FileSystemRights.Read | FileSystemRights.Write | FileSystemRights.Delete, WellKnownSidType.LocalSystemSid)
                && Allows(rules, FileSystemRights.CreateFiles, WellKnownSidType.WorldSid, WellKnownSidType.BuiltinUsersSid, WellKnownSidType.AuthenticatedUserSid);
        }

        /// <summary>Guest is not in Users, so by default Windows lets it sign in but denies it when it prints.</summary>
        public static bool AllowsGuest(DirectorySecurity security)
        {
            var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Where(r => r.AccessControlType == AccessControlType.Allow);
            return Allows(rules, FileSystemRights.CreateFiles, WellKnownSidType.WorldSid, WellKnownSidType.BuiltinGuestsSid);
        }

        /// <summary>Returns null when the permissions cannot be read.</summary>
        public static bool? IsWritableByGuest()
        {
            try { return AllowsGuest(Directory.GetAccessControl(Folder, AccessControlSections.Access)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        /// <summary>Gives Guests the same rights that Windows gives Users on this folder, or takes them away again.</summary>
        public static OperationResult SetGuestAccess(bool allowed)
        {
            var run = ProcessRunner.RunSync("icacls.exe",
                "\"" + Folder + "\" " + (allowed ? "/grant *S-1-5-32-546:(CI)(S,WD,AD,REA,RA)" : "/remove:g *S-1-5-32-546") + " /Q", 15000);
            return run.ExitCode == 0
                ? OperationResult.Ok("Đã đổi quyền của Guest trên thư mục lệnh in.")
                : OperationResult.Fail("Không đổi được quyền của Guest trên thư mục lệnh in: " + run.StdErr, run.ExitCode);
        }

        private static bool Allows(System.Collections.Generic.IEnumerable<FileSystemAccessRule> rules, FileSystemRights rights, params WellKnownSidType[] groups)
        {
            return rules.Any(r => (r.FileSystemRights & rights) == rights && groups.Any(((SecurityIdentifier)r.IdentityReference).IsWellKnown));
        }

        public static OperationResult Repair()
        {
            string folder = Folder;
            if (!Directory.Exists(folder)) return OperationResult.Fail("Không tìm thấy thư mục " + folder + ".");
            var run = ProcessRunner.RunSync("icacls.exe",
                "\"" + folder + "\" /grant *S-1-5-18:(OI)(CI)F /grant *S-1-5-32-544:(OI)(CI)F /grant *S-1-1-0:(OI)(CI)M /Q", 15000);
            return run.ExitCode == 0
                ? OperationResult.Ok("Đã cấp lại quyền ghi cho thư mục lệnh in.")
                : OperationResult.Fail("Không sửa được quyền thư mục lệnh in: " + run.StdErr, run.ExitCode);
        }
    }
}
