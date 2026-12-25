using System.Windows;
using NKOnePrinter.App.Infrastructure;

namespace NKOnePrinter.App
{
    public partial class App : Application
    {
        // A property, because the generated App.Main needs a constructor without arguments.
        internal StartupOptions Options { get; set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            MainWindow window = null;
            new CrashGuard(() => window != null, text => window.ShowError(text)).Attach(this);
            window = new MainWindow();
            MainWindow = window;
            if (Options.StartInTray) window.StartInTray();
            else window.ShowAndOpen(Options.ConnectionFile);
        }

        /// <summary>Brings the window forward for a second start, with the file that it was given.</summary>
        internal void Open(string connectionFile)
        {
            ((MainWindow)MainWindow).ShowAndOpen(connectionFile);
        }
    }
}
