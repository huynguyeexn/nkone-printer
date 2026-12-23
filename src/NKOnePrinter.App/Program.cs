using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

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

            if (args != null && args.Length > 0)
            {
                AttachConsole(-1); // Attach to parent cmd/powershell console if invoked from CLI
                return RunCliEntryPoint(args);
            }

            return RunWpfEntryPoint();
        }

        private static int RunCliEntryPoint(string[] args)
        {
            return CliRunner.Run(args);
        }

        private static int RunWpfEntryPoint()
        {
            var app = new App();
            app.InitializeComponent();
            return app.Run();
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
