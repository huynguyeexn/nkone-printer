using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    public class RegistryBackupService
    {
        private readonly string _backupDir;
        private readonly string _indexFile;
        private readonly IRegistryProvider _registry;

        public RegistryBackupService(string baseDir = null, IRegistryProvider registry = null)
        {
            _registry = registry ?? new WindowsRegistryProvider();
            string root = string.IsNullOrWhiteSpace(baseDir)
                ? AppDomain.CurrentDomain.BaseDirectory
                : baseDir;
            _backupDir = Path.Combine(root, "backups");
            _indexFile = Path.Combine(_backupDir, "backups.json");
        }

        public string BackupDirectory
        {
            get { return _backupDir; }
        }

        public BackupRecord CreateBackup(string reason)
        {
            Directory.CreateDirectory(_backupDir);
            var now = DateTime.Now;
            string id = now.ToString("yyyyMMdd_HHmmss");
            string filePath = Path.Combine(_backupDir, "print_backup_" + id + ".reg");

            var tempParts = new List<string>();
            string[] keysToExport =
            {
                @"HKLM\SYSTEM\CurrentControlSet\Control\Print",
                @"HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers",
                @"HKLM\SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters"
            };

            var combined = new StringBuilder();
            combined.AppendLine("Windows Registry Editor Version 5.00");
            combined.AppendLine("; NKOne Printer Doctor Backup - " + now.ToString("yyyy-MM-dd HH:mm:ss"));
            combined.AppendLine("; Reason: " + (reason ?? "Manual"));
            combined.AppendLine();

            for (int i = 0; i < keysToExport.Length; i++)
            {
                string tmpFile = Path.Combine(_backupDir, string.Format("_tmp_{0}_{1}.reg", id, i));
                tempParts.Add(tmpFile);
                var output = ProcessRunner.RunSync("reg.exe", string.Format("export \"{0}\" \"{1}\" /y", keysToExport[i], tmpFile), 15000);
                if (output.ExitCode == 0 && File.Exists(tmpFile))
                {
                    string content = File.ReadAllText(tmpFile);
                    int firstLineEnd = content.IndexOf('\n');
                    if (firstLineEnd >= 0)
                    {
                        content = content.Substring(firstLineEnd + 1);
                    }
                    combined.AppendLine(content.Trim());
                    combined.AppendLine();
                }
            }

            combined.Append(BuildAbsentValueSection(_registry, RegistryAuditService.ManagedValues));
            File.WriteAllText(filePath, combined.ToString(), Encoding.Unicode);

            foreach (string tmp in tempParts)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }

            var record = new BackupRecord
            {
                Id = id,
                Timestamp = now,
                Reason = reason ?? "Backup tự động",
                FilePath = filePath
            };

            var records = ListBackups();
            records.Insert(0, record);
            SaveIndex(records);
            return record;
        }

        /// <summary>
        /// Importing a .reg file only adds or overwrites values, so a value that a fix creates later would survive a rollback.
        /// Values missing at backup time are therefore written as "name"=-, which makes the import delete them.
        /// </summary>
        public static string BuildAbsentValueSection(IRegistryProvider registry, IEnumerable<KeyValuePair<string, string>> values)
        {
            var sb = new StringBuilder();
            foreach (var group in values.Where(v => registry.GetValue(v.Key, v.Value) == null).GroupBy(v => v.Key))
            {
                sb.AppendLine(@"[HKEY_LOCAL_MACHINE\" + group.Key + "]");
                foreach (var v in group) sb.AppendLine("\"" + v.Value + "\"=-");
                sb.AppendLine();
            }
            return sb.ToString();
        }

        public OperationResult RestoreBackup(BackupRecord record)
        {
            if (record == null || !File.Exists(record.FilePath))
            {
                return OperationResult.Fail("Không tìm thấy file backup .reg để khôi phục.");
            }

            var res = ProcessRunner.RunSync("reg.exe", string.Format("import \"{0}\"", record.FilePath), 20000);
            if (res.ExitCode != 0)
            {
                return OperationResult.Fail("Lỗi khi import file backup .reg: " + res.StdErr, res.ExitCode, res.StdOut);
            }

            return OperationResult.Ok("Đã khôi phục Registry từ " + Path.GetFileName(record.FilePath) + ". Nên khởi động lại Print Spooler.");
        }

        public List<BackupRecord> ListBackups()
        {
            try
            {
                if (!File.Exists(_indexFile))
                    return new List<BackupRecord>();

                string json = File.ReadAllText(_indexFile, Encoding.UTF8);
                var list = SimpleJson.Deserialize<List<BackupRecord>>(json);
                return list == null
                    ? new List<BackupRecord>()
                    : list.Where(r => !string.IsNullOrEmpty(r.FilePath)).ToList();
            }
            catch
            {
                return new List<BackupRecord>();
            }
        }

        private void SaveIndex(List<BackupRecord> records)
        {
            Directory.CreateDirectory(_backupDir);
            string json = SimpleJson.Serialize(records, true);
            File.WriteAllText(_indexFile, json, Encoding.UTF8);
        }
    }
}
