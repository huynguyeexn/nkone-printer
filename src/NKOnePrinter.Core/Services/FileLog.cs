using System;
using System.IO;
using System.Linq;
using System.Text;

namespace NKOnePrinter.Core.Services
{
    /// <summary>
    /// Keeps what the app did in one file per day, so that a problem can still be read after the app was closed.
    /// A log that cannot be written never stops the app.
    /// </summary>
    public class FileLog
    {
        public const int KeepDays = 30;
        private const string Pattern = "nkone_*.log";

        private readonly object _gate = new object();
        private readonly string _folder;

        public FileLog(string folder = null)
        {
            _folder = folder ?? Path.Combine(AppDataStore.DefaultRoot, "logs");
        }

        public static readonly FileLog Default = new FileLog();

        public string Folder { get { return _folder; } }

        public string PathFor(DateTime day)
        {
            return Path.Combine(_folder, "nkone_" + day.ToString("yyyy-MM-dd") + ".log");
        }

        /// <summary>Writes the header of a run, removes old files, and records every command that the app runs.</summary>
        public void Start()
        {
            DeleteOld(DateTime.Now);
            Write("==== NKOne Printer Doctor " + UpdateService.DisplayVersion + ", máy " + Environment.MachineName + ", " + Environment.OSVersion.VersionString + " ====");
            AppLogBus.LogEmitted += WriteLine;
        }

        /// <summary>Adds the time to a message.</summary>
        public void Write(string message)
        {
            WriteLine(string.Format("[{0:HH:mm:ss}] {1}", DateTime.Now, message));
        }

        public void WriteLine(string line)
        {
            try
            {
                lock (_gate)
                {
                    Directory.CreateDirectory(_folder);
                    File.AppendAllText(PathFor(DateTime.Now), line + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public void DeleteOld(DateTime now)
        {
            try
            {
                if (!Directory.Exists(_folder)) return;
                foreach (string file in Directory.GetFiles(_folder, Pattern).Where(f => File.GetLastWriteTime(f) < now.AddDays(-KeepDays))) File.Delete(file);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
