using System.Windows;
using System.Windows.Controls;
using NKOnePrinter.App.ViewModels;

namespace NKOnePrinter.App.Views
{
    public partial class HostPage : UserControl
    {
        private MainViewModel _viewModel;

        public HostPage()
        {
            InitializeComponent();
            DataContextChanged += (s, e) =>
            {
                _viewModel = (MainViewModel)e.NewValue;
                _viewModel.ShareUserCreated += () => NewSharePasswordBox.Clear();
            };
        }

        private void NewSharePasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            _viewModel.NewSharePassword = NewSharePasswordBox.Password;
        }
    }
}
