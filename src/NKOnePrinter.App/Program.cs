using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using NKOnePrinter.App.Infrastructure;
using NKOnePrinter.Core.Services;

namespace NKOnePrinter.App
{
    public static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        [STAThread]
        public static int Main(string[] args)
        {
            // Register embedded assembly resolver BEFORE touching any NKOnePrinter.Core type
            AppDomain.CurrentDomain.AssemblyResolve += ResolveEmbeddedAssembly;

            return Start(args);
        }

        // Separate from Main, because it uses types from the embedded NKOnePrinter.Core.
        private static int Start(string[] args)
        {
            var options = StartupOptions.Parse(args);
            FileLog.Default.Start();
            if (options != null) return RunWpfEntryPoint(options);
            AttachConsole(-1); // Attach to parent cmd/powershell console if invoked from CLI
            return RunCliEntryPoint(args);
        }

        private static int RunCliEntryPoint(string[] args)
        {
            return CliRunner.Run(args);
        }

        private static int RunWpfEntryPoint(StartupOptions options)
        {
            // The 5-second default is too short to read a description.
            ToolTipService.ShowDurationProperty.OverrideMetadata(typeof(DependencyObject), new FrameworkPropertyMetadata(30000));

            using (var instance = new SingleInstance())
            {
                if (!instance.TryStart(options.ConnectionFile, options.StartInTray)) return 0;
                var app = new App { Options = options };
                app.InitializeComponent();
                // Listen before the window loads, which can take seconds, so that a second start finds this one.
                // The dispatcher keeps requests until OnStartup has created the window.
                instance.Listen(path => app.Dispatcher.BeginInvoke(new Action(() => app.Open(path))));
                return app.Run();
            }
        }

        private static Assembly ResolveEmbeddedAssembly(object sender, ResolveEventArgs e)
        {
            var requestedName = new AssemblyName(e.Name).Name;
            string resourceName = "NKOnePrinter.App.EmbeddedLibs." + requestedName + ".dll";
            var executing = Assembly.GetExecutingAssembly();

            using (Stream stream = executing.GetManifestResourceStream(resourceName))
            {
                if (stream == null) return null;
                byte[] buffer = new byte[stream.Length];
                int offset = 0;
                while (offset < buffer.Length)
                {
                    int read = stream.Read(buffer, offset, buffer.Length - offset);
                    if (read <= 0) break;
                    offset += read;
                }
                return Assembly.Load(buffer);
            }
        }
    }
}
