using System;
using System.IO;
using System.Text;

namespace NKOnePrinter.Core.Services
{
    /// <summary>
    /// Per-machine state. The exe may run from a USB stick, so this is a fixed folder. It is under Program Files, not
    /// ProgramData, because the app acts on it with admin rights and only administrators may write there.
    /// </summary>
    public class AppDataStore
    {
        private const string Backups = "backups";

        private readonly string _root;

        public AppDataStore(string root = null)
        {
            _root = root ?? DefaultRoot;
        }

        public static string DefaultRoot
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NKOnePrinterDoctor", "data"); }
        }

        /// <summary>Where versions up to 1.5.0 kept backups. On a USB stick this folder can hold those of several PCs.</summary>
        public static string OldBackupsFolder
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Backups); }
        }

        /// <summary>The backups folder of this PC, or one under another root for tests.</summary>
        public static string BackupsFolder(string root = null)
        {
            return Path.Combine(string.IsNullOrWhiteSpace(root) ? DefaultRoot : root, Backups);
        }

        /// <summary>
        /// Takes over what an older version saved next to the exe, so that its change can still be undone. Only from a
        /// fixed disk: on a USB stick the file may describe another PC.
        /// </summary>
        public static void AdoptOldState(string newPath)
        {
            string old = Path.Combine(OldBackupsFolder, Path.GetFileName(newPath));
            if (File.Exists(newPath) || !File.Exists(old)) return;
            string drive = Path.GetPathRoot(old);
            if (drive.StartsWith(@"\\") || new DriveInfo(drive).DriveType != DriveType.Fixed) return;
            Directory.CreateDirectory(Path.GetDirectoryName(newPath));
            File.Move(old, newPath);
        }

        public string PathOf(string fileName)
        {
            return Path.Combine(_root, fileName);
        }

        public T Load<T>(string fileName) where T : class, new()
        {
            try
            {
                string path = PathOf(fileName);
                return File.Exists(path) ? SimpleJson.Deserialize<T>(File.ReadAllText(path, Encoding.UTF8)) ?? new T() : new T();
            }
            catch
            {
                return new T();
            }
        }

        public void Save(string fileName, object value)
        {
            Directory.CreateDirectory(_root);
            File.WriteAllText(PathOf(fileName), SimpleJson.Serialize(value, true), Encoding.UTF8);
        }

        public void Delete(string fileName)
        {
            string path = PathOf(fileName);
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
