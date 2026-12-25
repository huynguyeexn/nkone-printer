using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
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
                _viewModel.SharePasswordCleared += () =>
                {
                    NewSharePasswordBox.Clear();
                    ChangedPasswordBox.Clear();
                    // The box shows up only after this event, so it can take the cursor only then.
                    if (_viewModel.IsChangingPassword) Dispatcher.BeginInvoke(new Action(() => ChangedPasswordBox.Focus()), DispatcherPriority.Input);
                };
            };
        }

        private void SharePassword_PasswordChanged(object sender, RoutedEventArgs e)
        {
            _viewModel.NewSharePassword = ((PasswordBox)sender).Password;
        }
    }
}
