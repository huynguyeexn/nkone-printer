using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>
    /// Some drivers, mostly HP, tell every client to copy an extra two-way communication file. A client that cannot load it
    /// fails to add the printer with 0x0000007e or 0x0000007c.
    /// </summary>
    public static class PrinterBidiService
    {
        private const string KeyPrinters = RegistryAuditService.KeyControlPrint + @"\Printers";

        public static bool SendsBidiFile(string printerName)
        {
            using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = root.OpenSubKey(CopyFilesKey(printerName) + @"\BIDI"))
            {
                return key != null;
            }
        }

        /// <summary>Makes a registry backup, then removes the entry from every shared printer. The Spooler has to restart after it.</summary>
        public static OperationResult RemoveFromSharedPrinters(RegistryBackupService backups)
        {
            int err;
            var names = WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_LOCAL, null, out err)
                .Where(p => p.IsShared && SendsBidiFile(p.Name)).Select(p => p.Name).ToList();
            if (names.Count == 0) return OperationResult.Ok("Không có máy in nào gửi file BIDI.");
            try
            {
                backups.CreateBackup("Trước khi bỏ file BIDI của " + string.Join(", ", names));
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                {
                    foreach (string name in names)
                    {
                        AppLogBus.Emit("REG-DEL", @"HKLM\" + CopyFilesKey(name) + @"\BIDI");
                        using (var key = root.OpenSubKey(CopyFilesKey(name), true)) key.DeleteSubKeyTree("BIDI", false);
                    }
                }
                return OperationResult.Ok("Đã bỏ file BIDI của " + string.Join(", ", names) + ". Hãy thêm lại máy in trên máy trạm.");
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Không bỏ được file BIDI: " + ex.Message);
            }
        }

        // The registry writes a backslash in a printer name as a comma.
        private static string CopyFilesKey(string printerName)
        {
            return KeyPrinters + @"\" + printerName.Replace('\\', ',') + @"\CopyFiles";
        }
    }
}
