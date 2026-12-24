using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Input;
using NKOnePrinter.App.Infrastructure;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Services;

namespace NKOnePrinter.App.ViewModels
{
    /// <summary>The conditions for one role of this PC (host or client), split by what the person has to do about them.</summary>
    public class ShareRoleViewModel : INotifyPropertyChanged
    {
        private readonly bool _isHost;

        public ShareRoleViewModel(bool isHost, Func<Task> check, Func<Task> fixAll, Func<ShareCondition, Task> fix)
        {
            _isHost = isHost;
            ToFix = new ObservableCollection<ShareCondition>();
            Optional = new ObservableCollection<ShareCondition>();
            Passed = new ObservableCollection<ShareCondition>();
            Summary = "Chưa kiểm tra máy này.";
            CheckCommand = new RelayCommand(async () => await check());
            FixAllCommand = new RelayCommand(async () => await fixAll());
            FixCommand = new RelayCommand(async condition => await fix((ShareCondition)condition));
        }

        public ObservableCollection<ShareCondition> ToFix { get; private set; }
        /// <summary>Settings that only some networks need. They are never changed in bulk.</summary>
        public ObservableCollection<ShareCondition> Optional { get; private set; }
        public ObservableCollection<ShareCondition> Passed { get; private set; }

        public ICommand CheckCommand { get; private set; }
        public ICommand FixAllCommand { get; private set; }
        public ICommand FixCommand { get; private set; }

        private string _summary;
        public string Summary { get { return _summary; } set { _summary = value; OnPropertyChanged(); } }

        public bool IsChecked { get; private set; }
        public bool HasOptional { get { return Optional.Count > 0; } }
        public string PassedText { get { return "Xem " + Passed.Count + " mục đã đạt"; } }
        public List<ShareCondition> BulkFixes { get { return ToFix.Where(c => c.CanFixInBulk).ToList(); } }
        public bool CanFixAll { get { return BulkFixes.Count > 0; } }
        public string FixAllText { get { return "Sửa " + BulkFixes.Count + " mục"; } }

        public void Clear(string summary)
        {
            ToFix.Clear();
            Optional.Clear();
            Passed.Clear();
            IsChecked = false;
            Summary = summary;
            RaiseCounts();
        }

        public void Show(IEnumerable<ShareCondition> found)
        {
            var list = found.ToList();
            Clear(ShareConditionService.Summarize(list, _isHost));
            // What blocks printing goes first, in the order that the checks ran.
            foreach (var c in list.OrderBy(c => c.Status == CheckStatus.Error ? 0 : 1))
            {
                bool broken = c.Status == CheckStatus.Error || c.Status == CheckStatus.Warning;
                (broken ? ToFix : c.Need == ShareNeed.Situational && c.CanFix ? Optional : Passed).Add(c);
            }
            IsChecked = true;
            RaiseCounts();
        }

        private void RaiseCounts()
        {
            foreach (string name in new[] { "IsChecked", "HasOptional", "PassedText", "CanFixAll", "FixAllText" }) OnPropertyChanged(name);
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string name = null)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
