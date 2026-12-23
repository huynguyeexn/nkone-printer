using System.Windows;
using NKOnePrinter.App.Infrastructure;

namespace NKOnePrinter.App
{
    public partial class App : Application
    {
        // Properties, because the generated App.Main needs a constructor without arguments.
        internal SingleInstance Instance { get; set; }
        internal StartupOptions Options { get; set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            var window = new MainWindow();
            MainWindow = window;
            Instance.Listen(path => Dispatcher.BeginInvoke(new System.Action(() => window.ShowAndOpen(path))));
            if (Options.StartInTray) window.StartInTray();
            else window.ShowAndOpen(Options.ConnectionFile);
        }
    }
}
