using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Services;

namespace NKOnePrinter.App.ViewModels
{
    /// <summary>The computers of the network and their shared printers, or the printers with an address of their own, kept for every box that asks for one. Used on the UI thread only.</summary>
    public class ShareHostDirectory
    {
        private readonly SharedPrinterBrowser _browser;
        private readonly int _port;
        private readonly Func<string> _subnet;
        private readonly Func<IEnumerable<LanHost>> _known;
        private readonly List<LanHost> _hosts = new List<LanHost>();
        private readonly Dictionary<string, SharedPrinterList> _printers = new Dictionary<string, SharedPrinterList>(StringComparer.OrdinalIgnoreCase);
        private bool _scanned;

        public ShareHostDirectory(SharedPrinterBrowser browser, int port, Func<string> subnet, Func<IEnumerable<LanHost>> known)
        {
            _browser = browser;
            _port = port;
            _subnet = subnet;
            _known = known;
        }

        public event Action Changed;

        public IReadOnlyList<LanHost> Hosts { get { return _hosts; } }
        public bool IsScanning { get; private set; }

        /// <summary>Lists what is already known, and looks through the network the first time.</summary>
        public void Open()
        {
            foreach (var host in _known()) SharePathQuery.Merge(_hosts, host);
            // An account may have been saved since, so ask again where it failed.
            foreach (string host in _printers.Where(p => p.Value != null && p.Value.Error != null).Select(p => p.Key).ToList()) _printers.Remove(host);
            if (!_scanned) Scan();
        }

        public async void Scan()
        {
            if (IsScanning) return;
            IsScanning = true;
            _scanned = true;
            _printers.Clear();
            RaiseChanged();
            try
            {
                string subnet = _subnet();
                var found = new Progress<LanHost>(host => { SharePathQuery.Merge(_hosts, host); RaiseChanged(); });
                await Task.Run(() => _browser.FindHostsAsync(subnet, _port, found));
            }
            catch (Exception ex)
            {
                AppLogBus.Emit("TÌM MÁY", ex.Message);
            }
            finally
            {
                IsScanning = false;
                RaiseChanged();
            }
        }

        /// <summary>The printers of a computer, or null while they are unknown.</summary>
        public SharedPrinterList PrintersOf(string host)
        {
            SharedPrinterList list;
            return _printers.TryGetValue(host, out list) ? list : null;
        }

        public async void Load(string host)
        {
            if (_printers.ContainsKey(host)) return;
            _printers[host] = null; // On its way.
            SharedPrinterList list;
            try
            {
                list = await _browser.ListPrintersAsync(host);
            }
            catch (Exception ex)
            {
                list = new SharedPrinterList { Error = "Không đọc được danh sách máy in của " + host + ": " + ex.Message };
            }
            _printers[host] = list;
            RaiseChanged();
        }

        private void RaiseChanged()
        {
            if (Changed != null) Changed();
        }
    }
}
