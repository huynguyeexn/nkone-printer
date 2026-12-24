using System.Windows;
using System.Windows.Controls;
using NKOnePrinter.App.ViewModels;

namespace NKOnePrinter.App.Views
{
    public partial class ClientPage : UserControl
    {
        private MainViewModel _viewModel;

        public ClientPage()
        {
            InitializeComponent();
            DataContextChanged += (s, e) =>
            {
                _viewModel = (MainViewModel)e.NewValue;
                _viewModel.ConnectionFinished += () => ConnectPasswordBox.Clear();
            };
        }

        private void ConnectPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            _viewModel.ConnectPassword = ConnectPasswordBox.Password;
        }

        private void CredPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            _viewModel.CredPassword = CredPasswordBox.Password;
        }
    }
}
