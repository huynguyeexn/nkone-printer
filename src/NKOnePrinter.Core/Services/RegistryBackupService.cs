using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    public class RegistryBackupService
    {
        private readonly string _backupDir;
        private readonly string _indexFile;

        public RegistryBackupService(string baseDir = null)
        {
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
                var list = JsonConvert.DeserializeObject<List<BackupRecord>>(json);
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
            string json = JsonConvert.SerializeObject(records, Formatting.Indented);
            File.WriteAllText(_indexFile, json, Encoding.UTF8);
        }
    }
}
