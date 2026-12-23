using System.ComponentModel;
using System.Windows;
using NKOnePrinter.App.ViewModels;

namespace NKOnePrinter.App
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _viewModel;

        public MainWindow()
        {
            InitializeComponent();
            _viewModel = new MainViewModel();
            DataContext = _viewModel;
        }

        private void CredPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (_viewModel != null)
            {
                _viewModel.CredPassword = CredPasswordBox.Password;
            }
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (_viewModel != null)
            {
                _viewModel.Dispose();
            }
        }
    }
}
