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
        private const string IndexName = "backups.json";

        private readonly string _backupDir;
        private readonly string _oldBackupDir;
        private readonly string _indexFile;
        private readonly IRegistryProvider _registry;

        public RegistryBackupService(string baseDir = null, IRegistryProvider registry = null, string oldBackupDir = null)
        {
            _registry = registry ?? new WindowsRegistryProvider();
            _backupDir = AppDataStore.BackupsFolder(baseDir);
            _oldBackupDir = oldBackupDir ?? AppDataStore.OldBackupsFolder;
            _indexFile = Path.Combine(_backupDir, IndexName);
        }

        public string BackupDirectory
        {
            get { return _backupDir; }
        }

        public BackupRecord CreateBackup(string reason)
        {
            Directory.CreateDirectory(_backupDir);
            var now = DateTime.Now;
            string second = now.ToString("yyyyMMdd_HHmmss");
            string id = second;
            string filePath = PathOf(id);
            // Two repairs in one second must not share a file, or the second would replace the original values.
            for (int n = 2; File.Exists(filePath); n++)
            {
                id = second + "_" + n;
                filePath = PathOf(id);
            }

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
            combined.AppendLine("; Computer: " + Environment.MachineName);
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
                FilePath = filePath,
                MachineName = Environment.MachineName
            };

            var records = ReadIndex(_backupDir);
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

        /// <summary>Lists the managed values whose current registry content differs from what the .reg file sets.</summary>
        public static List<string> FindUnrestoredValues(string regFileText, IRegistryProvider registry)
        {
            var wrong = new List<string>();
            var managed = new HashSet<string>(RegistryAuditService.ManagedValues.Select(v => v.Key + "::" + v.Value), StringComparer.OrdinalIgnoreCase);
            const string root = @"[HKEY_LOCAL_MACHINE\";
            string key = null;

            foreach (string raw in regFileText.Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("["))
                {
                    key = line.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? line.Substring(root.Length).TrimEnd(']') : null;
                    continue;
                }

                int split = line.IndexOf("\"=", StringComparison.Ordinal);
                if (key == null || split < 1 || line[0] != '"') continue;
                string name = line.Substring(1, split - 1);
                if (!managed.Contains(key + "::" + name)) continue;

                object current = registry.GetValue(key, name);
                string expected = line.Substring(split + 2);
                bool same;
                if (expected == "-") same = current == null;
                else if (expected.StartsWith("dword:", StringComparison.OrdinalIgnoreCase))
                    same = current is int && ((int)current).ToString("x8") == expected.Substring(6).ToLowerInvariant();
                else same = current != null && string.Equals("\"" + current.ToString().Replace("\\", "\\\\") + "\"", expected, StringComparison.OrdinalIgnoreCase);

                if (!same) wrong.Add(name);
            }
            return wrong;
        }

        public OperationResult RestoreBackup(BackupRecord record)
        {
            if (record != null && record.IsFromOtherMachine)
                return OperationResult.Fail("Bản backup này của máy " + record.MachineName + ", không khôi phục lên máy này được.");
            if (record == null || !File.Exists(record.FilePath))
            {
                return OperationResult.Fail("Không tìm thấy file backup .reg để khôi phục.");
            }

            var res = ProcessRunner.RunSync("reg.exe", string.Format("import \"{0}\"", record.FilePath), 20000);
            if (res.ExitCode != 0)
            {
                // reg.exe reports an error when Windows protects any subkey of Print, although it imports everything else.
                // What matters is whether the values that the fixes change are back, so check those directly.
                var wrong = FindUnrestoredValues(File.ReadAllText(record.FilePath), _registry);
                if (wrong.Count > 0)
                {
                    return OperationResult.Fail("Chưa khôi phục được hết Registry: " + string.Join(", ", wrong), res.ExitCode, res.StdErr);
                }
                return OperationResult.Ok("Đã khôi phục Registry từ " + Path.GetFileName(record.FilePath) + ". Nên khởi động lại Print Spooler.",
                    "Windows giữ nguyên một số khóa in được bảo vệ, các khóa này không bị nút Fix thay đổi.");
            }

            return OperationResult.Ok("Đã khôi phục Registry từ " + Path.GetFileName(record.FilePath) + ". Nên khởi động lại Print Spooler.");
        }

        /// <summary>The backups of this PC, then those that an older version left next to the exe without a computer name.</summary>
        public List<BackupRecord> ListBackups()
        {
            var old = ReadIndex(_oldBackupDir);
            // The stick may have had another drive letter when the path was written.
            foreach (var record in old) record.FilePath = Path.Combine(_oldBackupDir, Path.GetFileName(record.FilePath));
            return ReadIndex(_backupDir).Concat(old.Where(r => File.Exists(r.FilePath))).ToList();
        }

        private string PathOf(string id)
        {
            return Path.Combine(_backupDir, "print_backup_" + id + ".reg");
        }

        private static List<BackupRecord> ReadIndex(string folder)
        {
            try
            {
                string index = Path.Combine(folder, IndexName);
                if (!File.Exists(index)) return new List<BackupRecord>();
                var list = SimpleJson.Deserialize<List<BackupRecord>>(File.ReadAllText(index, Encoding.UTF8));
                if (list == null) return new List<BackupRecord>();
                foreach (var record in list) record.Timestamp = record.Timestamp.ToLocalTime(); // JSON dates are read back as UTC.
                return list.Where(r => !string.IsNullOrEmpty(r.FilePath)).ToList();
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
