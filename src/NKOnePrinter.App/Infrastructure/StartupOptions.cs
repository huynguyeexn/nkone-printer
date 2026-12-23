using System;
using System.IO;
using System.Linq;
using NKOnePrinter.Core.Services;

namespace NKOnePrinter.App.Infrastructure
{
    /// <summary>Arguments that open the window. Anything else is a command-line run.</summary>
    public class StartupOptions
    {
        public bool StartInTray { get; private set; }
        public string ConnectionFile { get; private set; }

        /// <summary>Returns null when the arguments belong to the command line.</summary>
        public static StartupOptions Parse(string[] args)
        {
            var options = new StartupOptions();
            if (args == null || args.Length == 0)
            {
                options.ConnectionFile = FindBesideApp();
                return options;
            }
            if (args.Length != 1) return null;
            if (args[0].Equals("--tray", StringComparison.OrdinalIgnoreCase))
            {
                options.StartInTray = true;
                return options;
            }
            if (!args[0].EndsWith(ConnectionFileService.Extension, StringComparison.OrdinalIgnoreCase)) return null;
            options.ConnectionFile = Path.GetFullPath(args[0]);
            return options;
        }

        /// <summary>A folder exported by a host holds the app and one connection file.</summary>
        private static string FindBesideApp()
        {
            try
            {
                string own = Environment.MachineName + ConnectionFileService.Extension;
                var files = Directory.GetFiles(AppDomain.CurrentDomain.BaseDirectory, "*" + ConnectionFileService.Extension)
                    .Where(f => !Path.GetFileName(f).Equals(own, StringComparison.OrdinalIgnoreCase)).ToList();
                return files.Count == 1 ? files[0] : null;
            }
            catch (IOException)
            {
                return null;
            }
        }
    }
}
