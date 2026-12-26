using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using NKOnePrinter.App.Infrastructure;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Services;

namespace NKOnePrinter.App.ViewModels
{
    /// <summary>Which printers of this PC are shared, who may print on them, and the accounts that other PCs use.</summary>
    public partial class MainViewModel
    {
        private const string Everyone = "Mọi tài khoản (Everyone)";

        private PrinterSharingService _printerSharing;

        private void InitHostShare()
        {
            _printerSharing = new PrinterSharingService(_spoolerService, _shareAccountService);
            PrinterShares = new ObservableCollection<LocalPrinterShare>();
            ShareAccounts = new ObservableCollection<ShareAccountInfo>();
            PrintAudience = new ObservableCollection<string>();

            RefreshPrinterSharesCommand = new RelayCommand(async () => await RefreshPrinterSharesAsync());
            SharePrinterCommand = new RelayCommand(async printer =>
            {
                var p = (LocalPrinterShare)printer;
                await ChangePrinterShareAsync("Đang share máy in...", () => _printerSharing.Share(p.PrinterName, p.ShareName));
            });
            StopSharingCommand = new RelayCommand(async printer =>
            {
                var p = (LocalPrinterShare)printer;
                if (!Confirm("Tắt share \"" + p.PrinterName + "\"? Các máy đang in qua máy này sẽ không in được nữa cho đến khi bật lại.", true)) return;
                await ChangePrinterShareAsync("Đang tắt share...", () => _printerSharing.StopSharing(p.PrinterName));
            });
            AllowPrintingCommand = new RelayCommand(async printer => await AllowPrintingAsync((LocalPrinterShare)printer));
            OpenWindowsPrintersCommand = new RelayCommand(() => System.Diagnostics.Process.Start("control.exe", "printers"));

            StartPasswordChangeCommand = new RelayCommand(account => PasswordAccount = ((ShareAccountInfo)account).Name);
            CancelPasswordChangeCommand = new RelayCommand(EndPasswordChange);
            SaveSharePasswordCommand = new RelayCommand(async () => await SaveSharePasswordAsync());
            ToggleShareAccountCommand = new RelayCommand(async account => await ToggleShareAccountAsync((ShareAccountInfo)account));
            DeleteShareAccountCommand = new RelayCommand(async account => await DeleteShareAccountAsync((ShareAccountInfo)account));
        }

        #region Printers
        public ObservableCollection<LocalPrinterShare> PrinterShares { get; private set; }
        /// <summary>Who gets the right to print: everyone, or one share account.</summary>
        public ObservableCollection<string> PrintAudience { get; private set; }
        private string _selectedAudience;
        public string SelectedAudience { get { return _selectedAudience; } set { _selectedAudience = value; OnPropertyChanged(); } }
        public bool HasRestrictedPrinter { get { return PrinterShares.Any(p => p.IsRestricted); } }

        public ICommand RefreshPrinterSharesCommand { get; private set; }
        public ICommand SharePrinterCommand { get; private set; }
        public ICommand StopSharingCommand { get; private set; }
        public ICommand AllowPrintingCommand { get; private set; }
        public ICommand OpenWindowsPrintersCommand { get; private set; }

        private bool _areSharesRead;
        public string NoPrinterSharesText
        {
            get { return _areSharesRead ? "Máy này chưa có máy in nào share được. Cài máy in trước, rồi bấm \"Đọc lại\"." : "Đang đọc danh sách máy in..."; }
        }

        private Task RefreshPrinterSharesAsync()
        {
            return ReadAsync(_printerSharing.List, printers =>
            {
                _areSharesRead = true;
                OnPropertyChanged("NoPrinterSharesText");
                Replace(PrinterShares, printers);
                OnPropertyChanged("HasRestrictedPrinter");
            });
        }

        private async Task ChangePrinterShareAsync(string busyText, Func<OperationResult> change)
        {
            var res = await RunExclusiveAsync(busyText, change);
            if (res == null) return;
            await RefreshPrinterSharesAsync();
            await RefreshSharedPrintersAsync();
            if (HostRole.IsChecked) await CheckShareAsync(HostRole);
        }

        private async Task AllowPrintingAsync(LocalPrinterShare printer)
        {
            string account = SelectedAudience == Everyone ? null : SelectedAudience;
            if (account == null && !Confirm("Cho mọi tài khoản vào được máy này in trên \"" + printer.PrinterName + "\"? Đây là mặc định của Windows."
                + "\n\nHiện máy in này đang giới hạn người in. Muốn giữ giới hạn, bấm No rồi chọn một tài khoản share ở ô \"Ai được in\".")) return;
            await ChangePrinterShareAsync("Đang cấp quyền in...", () => _printerSharing.AllowPrinting(printer.PrinterName, account));
        }
        #endregion

        #region Accounts
        public ObservableCollection<ShareAccountInfo> ShareAccounts { get; private set; }

        private string _passwordAccount;
        /// <summary>The account whose password is being changed, or null while the form makes a new account.</summary>
        public string PasswordAccount
        {
            get { return _passwordAccount; }
            set
            {
                _passwordAccount = value;
                ClearSharePassword();
                OnPropertyChanged();
                OnPropertyChanged("IsChangingPassword");
                OnPropertyChanged("PasswordChangeTitle");
            }
        }
        public bool IsChangingPassword { get { return PasswordAccount != null; } }
        public string PasswordChangeTitle { get { return "Đổi mật khẩu của " + PasswordAccount; } }

        public ICommand StartPasswordChangeCommand { get; private set; }
        public ICommand CancelPasswordChangeCommand { get; private set; }
        public ICommand SaveSharePasswordCommand { get; private set; }
        public ICommand ToggleShareAccountCommand { get; private set; }
        public ICommand DeleteShareAccountCommand { get; private set; }

        private Task RefreshShareAccountsAsync()
        {
            return ReadAsync(() => _shareAccountService.ListAccounts(), ShowShareAccounts);
        }

        private void ShowShareAccounts(IEnumerable<ShareAccountInfo> accounts)
        {
            Replace(ShareAccounts, accounts);

            string chosen = SelectedAudience;
            PrintAudience.Clear();
            foreach (string who in new List<string> { Everyone }.Concat(ShareAccounts.Where(a => !a.IsDisabled).Select(a => a.Name))) PrintAudience.Add(who);
            SelectedAudience = PrintAudience.Contains(chosen) ? chosen : Everyone;
            OnPropertyChanged("ExportUsers");
        }

        private void ClearSharePassword()
        {
            NewSharePassword = null;
            var handler = SharePasswordCleared;
            if (handler != null) handler();
        }

        private void EndPasswordChange()
        {
            PasswordAccount = null;
        }

        private async Task SaveSharePasswordAsync()
        {
            string name = PasswordAccount;
            string password = NewSharePassword;
            if (string.IsNullOrEmpty(password) && !Confirm("Bỏ mật khẩu của " + name + "?\n\n" + BlankPasswordRisk, true)) return;
            var res = await RunExclusiveAsync("Đang đổi mật khẩu...", () => _shareAccountService.ChangePassword(name, password));
            if (res == null || !res.Success) return;
            EndPasswordChange();
            await RefreshShareAccountsAsync();
            await RefreshBlankPasswordStateAsync();
        }

        private async Task ToggleShareAccountAsync(ShareAccountInfo account)
        {
            bool enable = account.IsDisabled;
            if (!enable && !Confirm("Tắt tài khoản " + account.Name + "? Các máy đang dùng tài khoản này sẽ không in được. Bật lại lúc nào cũng được, mật khẩu giữ nguyên.")) return;
            await ChangeShareAccountAsync(enable ? "Đang bật tài khoản..." : "Đang tắt tài khoản...", () => _shareAccountService.SetEnabled(account.Name, enable));
        }

        private async Task DeleteShareAccountAsync(ShareAccountInfo account)
        {
            if (!Confirm("Xóa tài khoản " + account.Name + "? Các máy đang dùng tài khoản này sẽ không in được. Không hoàn tác được, chỉ muốn ngừng tạm thời thì bấm \"Tắt\".", true)) return;
            await ChangeShareAccountAsync("Đang xóa tài khoản...", () => _shareAccountService.Delete(account.Name));
            if (PasswordAccount == account.Name) EndPasswordChange();
        }

        private async Task ChangeShareAccountAsync(string busyText, Func<OperationResult> change)
        {
            if (await RunExclusiveAsync(busyText, change) == null) return;
            await RefreshShareAccountsAsync();
            await RefreshPrinterSharesAsync(); // Which accounts may print is shown there.
        }
        #endregion
    }
}
