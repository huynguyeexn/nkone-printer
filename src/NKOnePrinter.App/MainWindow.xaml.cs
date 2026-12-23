using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows;
using Forms = System.Windows.Forms;
using NKOnePrinter.App.ViewModels;

namespace NKOnePrinter.App
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _viewModel;
        private Forms.NotifyIcon _trayIcon;
        private bool _isExplicitExit;
        private bool _hasShownTrayBalloon;

        public MainWindow()
        {
            InitializeComponent();
            _viewModel = new MainViewModel();
            _viewModel.RequestShutdownForUpdate += ForceExitApplication;
            _viewModel.TrayAlert += ShowTrayAlert;
            _viewModel.ConnectionFinished += () => ConnectPasswordBox.Clear();
            _viewModel.ShareUserCreated += () => NewSharePasswordBox.Clear();
            DataContext = _viewModel;
            InitializeSystemTray();

            Loaded += async (s, e) => await _viewModel.CheckForUpdatesAsync(isManual: false);

            if (Application.Current != null)
            {
                Application.Current.SessionEnding += (s, e) => ForceExitApplication();
            }
        }

        private void InitializeSystemTray()
        {
            System.Drawing.Icon appIcon = null;
            try
            {
                appIcon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location);
            }
            catch
            {
            }

            var menu = new Forms.ContextMenuStrip();

            var openItem = new Forms.ToolStripMenuItem("Mở NKOne Printer Doctor")
            {
                ToolTipText = "Hiện lại cửa sổ chính của ứng dụng."
            };
            openItem.Font = new Font(openItem.Font, System.Drawing.FontStyle.Bold);
            openItem.Click += (s, e) => RestoreFromTray();
            menu.Items.Add(openItem);

            var restartSpoolerItem = new Forms.ToolStripMenuItem("Restart Print Spooler")
            {
                ToolTipText = "Khởi động lại dịch vụ in của Windows. Lệnh đang in có thể bị gián đoạn."
            };
            restartSpoolerItem.Click += (s, e) =>
            {
                Dispatcher.Invoke(() =>
                {
                    if (_viewModel.RestartSpoolerCommand.CanExecute(null))
                        _viewModel.RestartSpoolerCommand.Execute(null);
                });
            };
            menu.Items.Add(restartSpoolerItem);

            menu.Items.Add(new Forms.ToolStripSeparator());

            var exitItem = new Forms.ToolStripMenuItem("Thoát hẳn (Exit)")
            {
                ToolTipText = "Đóng hoàn toàn ứng dụng và tắt Host Listener nếu đang bật."
            };
            exitItem.Click += (s, e) => Dispatcher.Invoke(ForceExitApplication);
            menu.Items.Add(exitItem);

            _trayIcon = new Forms.NotifyIcon
            {
                Icon = appIcon ?? SystemIcons.Application,
                Text = "NKOne Printer Doctor — Đang chạy nền",
                ContextMenuStrip = menu,
                Visible = true
            };
            _trayIcon.BalloonTipClicked += (s, e) => Dispatcher.Invoke(RestoreFromTray);
            _trayIcon.DoubleClick += (s, e) => Dispatcher.Invoke(RestoreFromTray);
        }

        /// <summary>Runs in the background without ever showing the window.</summary>
        public void StartInTray()
        {
            _hasShownTrayBalloon = true;
        }

        public void ShowAndOpen(string connectionFile)
        {
            RestoreFromTray();
            if (!string.IsNullOrEmpty(connectionFile)) _viewModel.OpenConnectionFile(connectionFile);
        }

        private void ShowTrayAlert(string title, string text)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_trayIcon != null) _trayIcon.ShowBalloonTip(10000, title, text, Forms.ToolTipIcon.Warning);
            }));
        }

        private void RestoreFromTray()
        {
            Show();
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }
            Activate();
            Topmost = true;
            Topmost = false;
            Focus();
        }

        private void ForceExitApplication()
        {
            _isExplicitExit = true;
            CleanupResources();
            if (Application.Current != null)
            {
                Application.Current.Shutdown();
            }
            else
            {
                Close();
            }
        }

        private void CleanupResources()
        {
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            if (_viewModel != null)
            {
                _viewModel.Dispose();
            }
        }

        private void CredPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (_viewModel != null)
            {
                _viewModel.CredPassword = CredPasswordBox.Password;
            }
        }

        private void ConnectPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (_viewModel != null)
            {
                _viewModel.ConnectPassword = ConnectPasswordBox.Password;
            }
        }

        private void NewSharePasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (_viewModel != null)
            {
                _viewModel.NewSharePassword = NewSharePasswordBox.Password;
            }
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!_isExplicitExit && _viewModel != null && _viewModel.MinimizeToTrayOnClose)
            {
                e.Cancel = true;
                Hide();

                if (!_hasShownTrayBalloon && _trayIcon != null)
                {
                    _hasShownTrayBalloon = true;
                    _trayIcon.ShowBalloonTip(
                        3000,
                        "NKOne Printer Doctor đang chạy nền",
                        "Ứng dụng đã thu gọn xuống khay hệ thống (System Tray). Nhấp đúp biểu tượng để mở lại hoặc chuột phải chọn Thoát hẳn.",
                        Forms.ToolTipIcon.Info);
                }
                return;
            }

            CleanupResources();
        }
    }
}
