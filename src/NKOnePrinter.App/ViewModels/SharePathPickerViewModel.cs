using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Threading;
using NKOnePrinter.App.Infrastructure;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.App.ViewModels
{
    public class SharePathSuggestion
    {
        public string Title { get; set; }
        public string Detail { get; set; }
        /// <summary>What the box holds once this is chosen. A computer ends with a backslash, a printer does not.</summary>
        public string Path { get; set; }
        public bool IsHost { get { return Path.EndsWith("\\"); } }
    }

    /// <summary>What a box asks for.</summary>
    public enum PickerKind
    {
        SharedPrinter,
        Host,
        NetworkPrinter
    }

    /// <summary>A row with a box for the address of a computer or a printer.</summary>
    public class AddressRow<T>
    {
        public AddressRow(T item, SharePathPickerViewModel address)
        {
            Item = item;
            Address = address;
        }

        public T Item { get; private set; }
        public SharePathPickerViewModel Address { get; private set; }
    }

    /// <summary>A box for \\host\printer that suggests computers first, then the printers of the chosen one. It can also ask only for a computer or a network printer. Any text can be typed.</summary>
    public class SharePathPickerViewModel : INotifyPropertyChanged
    {
        private readonly ShareHostDirectory _directory;
        private readonly PickerKind _kind;
        private readonly DispatcherTimer _typingPause;
        /// <summary>Lists every computer, whatever the box holds.</summary>
        private bool _browsingHosts;

        public SharePathPickerViewModel(ShareHostDirectory directory, Action<string> openCredentials, PickerKind kind = PickerKind.SharedPrinter)
        {
            _directory = directory;
            _kind = kind;
            // The computer's name may still be half typed, so wait before asking it.
            _typingPause = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _typingPause.Tick += (s, e) => { _typingPause.Stop(); if (IsOpen) LoadPrinters(); };
            Suggestions = new ObservableCollection<SharePathSuggestion>();
            ScanCommand = new RelayCommand(_directory.Scan);
            ChangeHostCommand = new RelayCommand(() => { _browsingHosts = true; Refresh(); });
            OpenCredentialsCommand = new RelayCommand(() => { Close(); openCredentials(Text); });
        }

        public ObservableCollection<SharePathSuggestion> Suggestions { get; private set; }
        public ICommand ScanCommand { get; private set; }
        public ICommand ChangeHostCommand { get; private set; }
        public ICommand OpenCredentialsCommand { get; private set; }

        /// <summary>Whether Enter takes the only row left. An address is complete as typed, even when it is the start of another one.</summary>
        public bool TakesOnlyRow { get { return _kind == PickerKind.SharedPrinter && IsChoosingHost; } }

        private string _text = string.Empty;
        public string Text { get { return _text; } set { _text = value ?? string.Empty; OnPropertyChanged(); } }
        private bool _isOpen;
        public bool IsOpen { get { return _isOpen; } private set { _isOpen = value; OnPropertyChanged(); } }
        private SharePathSuggestion _selected;
        public SharePathSuggestion Selected { get { return _selected; } set { _selected = value; OnPropertyChanged(); } }
        private string _header;
        public string Header { get { return _header; } private set { _header = value; OnPropertyChanged(); } }
        private string _status;
        public string Status { get { return _status; } private set { _status = value; OnPropertyChanged(); } }
        private bool _isChoosingHost;
        public bool IsChoosingHost { get { return _isChoosingHost; } private set { _isChoosingHost = value; OnPropertyChanged(); } }
        private bool _needsLogin;
        public bool NeedsLogin { get { return _needsLogin; } private set { _needsLogin = value; OnPropertyChanged(); } }

        public void Open()
        {
            // With a finished path in the box, the person wants another one: start again from the computers.
            var query = SharePathQuery.Parse(Text);
            _browsingHosts = _kind != PickerKind.SharedPrinter || query.Host == null || query.Filter.Length > 0;
            Show();
            if (!_browsingHosts) LoadPrinters();
        }

        public void Typed(string text)
        {
            Text = text;
            _browsingHosts = false;
            _typingPause.Stop();
            if (IsOpen) Refresh(); else Show();
            if (!IsChoosingHost) _typingPause.Start();
        }

        public void Close()
        {
            _typingPause.Stop();
            _directory.Changed -= Refresh;
            IsOpen = false;
        }

        public void Choose(SharePathSuggestion suggestion)
        {
            Text = suggestion.Path;
            _browsingHosts = false;
            if (!suggestion.IsHost)
            {
                Close();
                return;
            }
            LoadPrinters();
            Refresh();
        }

        public void Move(int step)
        {
            if (Suggestions.Count == 0) return;
            int index = Selected == null ? (step > 0 ? 0 : Suggestions.Count - 1) : Suggestions.IndexOf(Selected) + step;
            Selected = Suggestions[Math.Max(0, Math.Min(Suggestions.Count - 1, index))];
        }

        private void Show()
        {
            Selected = null;
            _directory.Changed -= Refresh;
            _directory.Changed += Refresh; // Only while open, because rows with a box come and go.
            _directory.Open();
            Refresh();
            IsOpen = true;
        }

        private void LoadPrinters()
        {
            string host = SharePathQuery.Parse(Text).Host;
            if (!string.IsNullOrEmpty(host)) _directory.Load(host);
        }

        private void Refresh()
        {
            var query = SharePathQuery.Parse(Text);
            IsChoosingHost = _kind != PickerKind.SharedPrinter || _browsingHosts || string.IsNullOrEmpty(query.Host);
            NeedsLogin = false;
            string chosen = Selected == null ? null : Selected.Path;
            List<SharePathSuggestion> rows;
            if (IsChoosingHost)
            {
                rows = HostRows(_browsingHosts ? string.Empty : _kind == PickerKind.SharedPrinter ? query.Filter : Text.Trim());
                bool printers = _kind == PickerKind.NetworkPrinter;
                Header = printers ? "Chọn máy in trong mạng" : _kind == PickerKind.Host ? "Chọn máy trong mạng" : "Chọn máy đang share máy in";
                Status = _directory.IsScanning ? (printers ? "Đang tìm máy in trong mạng..." : "Đang tìm máy trong mạng...")
                    : rows.Count > 0 ? string.Empty
                    : printers ? "Không có máy in nào khớp. Bạn có thể nhập IP in trên trang cấu hình của máy in."
                    : "Không có máy nào khớp. Bạn có thể nhập tên hoặc IP của máy.";
            }
            else
            {
                var list = _directory.PrintersOf(query.Host);
                rows = PrinterRows(query, list);
                Header = "Máy in trên " + query.Host;
                Status = list == null ? "Đang lấy danh sách máy in..."
                    : list.Error ?? (list.Printers.Count == 0 ? "Máy này không share máy in nào."
                    : rows.Count == 0 ? "Không có máy in nào khớp. App sẽ dùng đúng tên bạn nhập." : string.Empty);
                NeedsLogin = list != null && list.NeedsLogin;
            }

            Suggestions.Clear();
            foreach (var row in rows) Suggestions.Add(row);
            Selected = rows.FirstOrDefault(r => r.Path == chosen);
        }

        private List<SharePathSuggestion> HostRows(string filter)
        {
            var rows = _directory.Hosts.Where(h => SharePathQuery.Matches(h.Name, filter) || SharePathQuery.Matches(h.IpAddress, filter))
                .Select(h => new SharePathSuggestion
                {
                    Title = string.IsNullOrEmpty(h.Name) ? h.IpAddress : h.Name,
                    Detail = string.IsNullOrEmpty(h.Name) ? string.Empty : h.IpAddress,
                    Path = _kind == PickerKind.SharedPrinter ? @"\\" + SharePathQuery.AddressOf(h, filter) + "\\"
                        : _kind == PickerKind.NetworkPrinter ? h.IpAddress ?? h.Name : SharePathQuery.AddressOf(h, filter)
                }).ToList();
            if (_kind != PickerKind.SharedPrinter) return rows;
            string typed = @"\\" + filter + "\\";
            if (filter.Length > 0 && !rows.Any(r => r.Path.Equals(typed, StringComparison.OrdinalIgnoreCase)))
                rows.Add(new SharePathSuggestion { Title = "Lấy máy in trên \"" + filter + "\"", Detail = "Dùng đúng tên hoặc IP vừa nhập", Path = typed });
            return rows;
        }

        private static List<SharePathSuggestion> PrinterRows(SharePathQuery query, SharedPrinterList list)
        {
            if (list == null) return new List<SharePathSuggestion>();
            return list.Printers.Where(p => SharePathQuery.Matches(p.ShareName, query.Filter) || SharePathQuery.Matches(p.Description, query.Filter))
                .Select(p => new SharePathSuggestion { Title = p.ShareName, Detail = p.Description, Path = @"\\" + query.Host + "\\" + p.ShareName }).ToList();
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string name = null)
        {
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(name));
        }
    }
}
