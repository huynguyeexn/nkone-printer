using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using NKOnePrinter.Core.Services;

namespace NKOnePrinter.App.Infrastructure
{
    /// <summary>
    /// Keeps an error that nothing else caught from closing the app without a word. The person sees what failed, and the
    /// log file gets the details.
    /// </summary>
    public class CrashGuard
    {
        private readonly Func<bool> _isWindowReady;
        private readonly Action<string> _showInApp;
        private bool _isShowing;
        private string _lastShown;
        private DateTime _lastShownAt;

        /// <param name="isWindowReady">False while the app is still starting. An error then means that it cannot run.</param>
        /// <param name="showInApp">Shows a line in the window, for an error that repeats.</param>
        public CrashGuard(Func<bool> isWindowReady, Action<string> showInApp)
        {
            _isWindowReady = isWindowReady;
            _showInApp = showInApp;
        }

        public void Attach(Application app)
        {
            app.DispatcherUnhandledException += OnDispatcherException;
            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                FileLog.Default.Write("[LỖI NỀN] " + e.Exception);
                e.SetObserved();
            };
            // Windows closes the app after this one, so all that is left is to write it down.
            AppDomain.CurrentDomain.UnhandledException += (s, e) => FileLog.Default.Write("[APP DỪNG] " + e.ExceptionObject);
        }

        private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            FileLog.Default.Write("[LỖI CHƯA XỬ LÝ] " + e.Exception);
            e.Handled = true;

            string log = "Chi tiết đã ghi vào:\n" + FileLog.Default.PathFor(DateTime.Now);
            if (!_isWindowReady())
            {
                MessageBox.Show("App không khởi động được: " + e.Exception.Message + "\n\n" + log, "NKOne Printer Doctor", MessageBoxButton.OK, MessageBoxImage.Error);
                Application.Current.Shutdown(1);
                return;
            }

            _showInApp("Có lỗi ngoài dự kiến: " + e.Exception.Message);
            // A timer can hit the same error every few seconds, also while the message is open.
            bool repeats = e.Exception.Message == _lastShown && DateTime.UtcNow - _lastShownAt < TimeSpan.FromMinutes(1);
            if (_isShowing || repeats) return;
            _isShowing = true;
            try
            {
                MessageBox.Show("Việc vừa làm chưa xong vì có lỗi: " + e.Exception.Message + "\n\nApp vẫn chạy tiếp, bạn có thể thử lại. " + log,
                    "NKOne Printer Doctor", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _isShowing = false;
                _lastShown = e.Exception.Message;
                _lastShownAt = DateTime.UtcNow;
            }
        }
    }
}
