using System.Windows.Input;
using NKOnePrinter.App.Infrastructure;

namespace NKOnePrinter.App.ViewModels
{
    public enum AppPage
    {
        Home,
        Fix,
        Host,
        Client,
        Queue,
        Advanced
    }

    public enum FixTab { Symptom, Trace, ErrorCode, Guides }
    public enum HostTab { Conditions, Printers, Account, Export, Watch }
    public enum ClientTab { AddPrinter, Conditions, Credentials, MovedHost }
    public enum QueueTab { Jobs, Driver }
    public enum AdvancedTab { Registry, Compare, Profiles, Network, Windows }

    /// <summary>Which of the ways to add a printer is open.</summary>
    public enum AddMode { None, File, Scan, Manual, Receive }
    public enum ManualKind { Share, LocalPort, TcpIp }

    /// <summary>The six pages, their tabs, and moving between them.</summary>
    public partial class MainViewModel
    {
        private int _selectedPage;
        public int SelectedPage
        {
            get { return _selectedPage; }
            set
            {
                // A result belongs to the page that produced it.
                if (value != _selectedPage && !IsBusy) StatusBanner = "Sẵn sàng";
                _selectedPage = value;
                OnPropertyChanged();
                // A printer can have been shared on another page since the list was read.
                if (value == (int)AppPage.Fix) { var ignored = LoadInTurnAsync(RefreshInstalledPrintersAsync); }
                // This check only reads settings of this PC, so the page can open with its answer.
                ReadHealthIfShown();
                if (value == (int)AppPage.Host && !HostRole.IsChecked && !IsBusy) HostRole.CheckCommand.Execute(null);
            }
        }

        private int _fixTab;
        public int SelectedFixTab { get { return _fixTab; } set { _fixTab = value; OnPropertyChanged(); } }
        private int _hostTab;
        public int SelectedHostTab { get { return _hostTab; } set { _hostTab = value; OnPropertyChanged(); } }
        private int _clientTab;
        public int SelectedClientTab { get { return _clientTab; } set { _clientTab = value; OnPropertyChanged(); } }
        private int _queueTab;
        public int SelectedQueueTab { get { return _queueTab; } set { _queueTab = value; OnPropertyChanged(); } }
        private int _advancedTab;
        public int SelectedAdvancedTab { get { return _advancedTab; } set { _advancedTab = value; OnPropertyChanged(); ReadHealthIfShown(); } }

        private void ReadHealthIfShown()
        {
            if (SelectedPage == (int)AppPage.Advanced && SelectedAdvancedTab == (int)AdvancedTab.Windows) { var ignored = LoadInTurnAsync(RefreshSystemHealthAsync); }
        }

        private int _addMode;
        public int SelectedAddMode { get { return _addMode; } set { _addMode = value; OnPropertyChanged(); } }
        private int _manualKind;
        public int SelectedManualKind { get { return _manualKind; } set { _manualKind = value; OnPropertyChanged(); } }

        public ICommand OpenPageCommand { get; private set; }
        public ICommand OpenErrorCodeCommand { get; private set; }

        private void InitNavigation()
        {
            OpenPageCommand = new RelayCommand(page => SelectedPage = (int)(AppPage)page);
            OpenErrorCodeCommand = new RelayCommand(() => Open(FixTab.ErrorCode));
            InitGuides();
        }

        private void Open(FixTab tab)
        {
            SelectedFixTab = (int)tab;
            SelectedPage = (int)AppPage.Fix;
        }

        private void Open(HostTab tab)
        {
            SelectedHostTab = (int)tab;
            SelectedPage = (int)AppPage.Host;
        }

        private void Open(ClientTab tab)
        {
            SelectedClientTab = (int)tab;
            SelectedPage = (int)AppPage.Client;
        }

        private void Open(QueueTab tab)
        {
            SelectedQueueTab = (int)tab;
            SelectedPage = (int)AppPage.Queue;
        }
    }
}
