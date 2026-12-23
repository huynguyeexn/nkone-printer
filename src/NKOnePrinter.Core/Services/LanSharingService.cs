using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Security.Principal;
using System.Text;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Workgroup visibility, NetBIOS over TCP/IP and password protected sharing.</summary>
    public class LanSharingService
    {
        // Resource IDs keep the rule group name independent of the Windows display language.
        private const string NetworkDiscoveryGroup = "@FirewallAPI.dll,-32752";
        private static readonly string[] DiscoveryServices = { "fdPHost", "FDResPub", "SSDPSRV", "upnphost" };
        private const uint NetbiosEnabled = 1;

        private readonly string _netbiosStateFile;

        public LanSharingService(string baseDir = null)
        {
            string root = string.IsNullOrWhiteSpace(baseDir) ? AppDomain.CurrentDomain.BaseDirectory : baseDir;
            _netbiosStateFile = Path.Combine(root, "backups", "netbios_state.json");
        }

        public OperationResult FixWorkgroupVisibility()
        {
            var details = new StringBuilder();
            bool allOk = true;

            foreach (string svc in DiscoveryServices)
            {
                var res = ServiceControlHelper.EnableAndStart(svc);
                allOk &= res.Success;
                details.Append(res.Message).Append(' ');
            }

            try
            {
                int rules = EnableDiscoveryFirewallRules();
                details.Append("Rule firewall Network Discovery đã bật: ").Append(rules).Append(". ");
                allOk &= rules > 0;
            }
            catch (Exception ex)
            {
                allOk = false;
                details.Append("Không bật được rule firewall Network Discovery: ").Append(ex.Message).Append(' ');
            }

            var publicNetworks = GetPublicNetworks();
            if (publicNetworks.Count > 0)
            {
                return OperationResult.Fail(
                    "Đã bật dịch vụ tìm máy, nhưng mạng \"" + string.Join(", ", publicNetworks) + "\" đang là Public nên Windows vẫn ẩn máy. " +
                    "Nếu đây là mạng nội bộ, hãy đổi sang Private trong Settings > Network.", 0, details.ToString().Trim());
            }

            return allOk
                ? OperationResult.Ok("Đã bật các dịch vụ và rule firewall để thấy máy trong WORKGROUP. Có thể cần vài phút để danh sách cập nhật.", details.ToString().Trim())
                : OperationResult.Fail("Chỉ bật được một phần các dịch vụ tìm máy trong WORKGROUP.", 0, details.ToString().Trim());
        }

        /// <summary>
        /// Enables the Network Discovery rules for private and domain networks. Some Windows builds ship these rules for
        /// every profile at once; those are narrowed first, so that discovery never opens on public Wi-Fi.
        /// </summary>
        private static int EnableDiscoveryFirewallRules()
        {
            const int domainAndPrivate = 1 | 2;
            const int publicProfile = 4;

            AppLogBus.Emit("FIREWALL", "Bật rule Network Discovery cho mạng Private và Domain");
            dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true));
            int enabled = 0;
            foreach (dynamic rule in policy.Rules)
            {
                if (!string.Equals((string)rule.Grouping, NetworkDiscoveryGroup, StringComparison.OrdinalIgnoreCase)) continue;
                int profiles = (int)rule.Profiles;
                if ((profiles & domainAndPrivate) == 0) continue;
                if (!(bool)rule.Enabled)
                {
                    if ((profiles & publicProfile) != 0) rule.Profiles = domainAndPrivate;
                    rule.Enabled = true;
                }
                enabled++;
            }
            return enabled;
        }

        public OperationResult EnableNetbios()
        {
            try
            {
                var saved = LoadNetbiosState();
                var changes = new List<KeyValuePair<ManagementObject, NetbiosAdapterState>>();
                foreach (var nic in QueryAdapters())
                {
                    uint current = Convert.ToUInt32(nic["TcpipNetbiosOptions"] ?? 0u);
                    if (current == NetbiosEnabled) continue;
                    changes.Add(new KeyValuePair<ManagementObject, NetbiosAdapterState>(nic, new NetbiosAdapterState
                    {
                        SettingId = (string)nic["SettingID"],
                        Description = (string)nic["Description"],
                        Option = current
                    }));
                }
                if (changes.Count == 0) return OperationResult.Ok("NetBIOS over TCP/IP đã bật sẵn trên mọi card mạng.");

                // Save before changing anything, and keep the oldest value so repeated runs still undo to the original.
                foreach (var change in changes)
                {
                    if (saved.All(s => s.SettingId != change.Value.SettingId)) saved.Add(change.Value);
                }
                SaveNetbiosState(saved);

                return ApplyNetbios(changes.Select(c => Tuple.Create(c.Key, c.Value.Description, NetbiosEnabled)),
                    "Đã bật NetBIOS over TCP/IP");
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Lỗi khi bật NetBIOS: " + ex.Message);
            }
        }

        public OperationResult UndoNetbios()
        {
            try
            {
                var saved = LoadNetbiosState();
                if (saved.Count == 0) return OperationResult.Fail("Chưa có thay đổi NetBIOS nào do app thực hiện để hoàn tác.");

                var adapters = QueryAdapters().ToDictionary(n => (string)n["SettingID"], StringComparer.OrdinalIgnoreCase);
                var present = saved.Where(s => adapters.ContainsKey(s.SettingId)).ToList();
                if (present.Count == 0) return OperationResult.Fail("Card mạng đã đổi NetBIOS hiện không hoạt động. Hãy bật card mạng rồi hoàn tác lại.");

                var res = ApplyNetbios(present.Select(s => Tuple.Create(adapters[s.SettingId], s.Description, s.Option)),
                    "Đã trả NetBIOS về cấu hình trước khi app thay đổi");
                if (res.Success) SaveNetbiosState(saved.Except(present).ToList());
                return res;
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Lỗi khi hoàn tác NetBIOS: " + ex.Message);
            }
        }

        /// <summary>Returns true when visitors need an account, false when Guest may connect, null when unknown.</summary>
        public bool? IsPasswordRequired()
        {
            try
            {
                var guest = LocalAccountNative.GetGuestSid();
                if (guest == null) return null;
                return !LocalAccountNative.IsAccountEnabled(guest) ||
                       LocalAccountNative.HasAccountRight(guest, LocalAccountNative.DenyNetworkLogonRight) ||
                       LocalAccountNative.HasAccountRight(GuestsGroup, LocalAccountNative.DenyNetworkLogonRight);
            }
            catch
            {
                return null;
            }
        }

        public OperationResult SetPasswordRequired(bool required)
        {
            try
            {
                var guest = LocalAccountNative.GetGuestSid();
                if (guest == null) return OperationResult.Fail("Không tìm thấy tài khoản Guest trên máy này.");

                AppLogBus.Emit("ACCOUNT", required ? "Khóa Guest và chặn Guest đăng nhập qua mạng" : "Bật Guest và cho phép Guest đăng nhập qua mạng");
                if (required)
                {
                    LocalAccountNative.SetAccountRight(guest, LocalAccountNative.DenyNetworkLogonRight, true);
                    LocalAccountNative.SetAccountEnabled(guest, false);
                }
                else
                {
                    LocalAccountNative.SetAccountRight(guest, LocalAccountNative.DenyNetworkLogonRight, false);
                    LocalAccountNative.SetAccountEnabled(guest, true);
                }

                bool? now = IsPasswordRequired();
                if (now != required)
                    return OperationResult.Fail("Windows chưa áp dụng thay đổi. Có thể máy đang bị Group Policy của công ty quản lý.");

                return required
                    ? OperationResult.Ok("Đã bật lại yêu cầu mật khẩu: máy khác phải có tài khoản mới vào được share.")
                    : OperationResult.Ok("Đã tắt yêu cầu mật khẩu: mọi máy trong mạng vào được các share cho phép Everyone. Nhớ bật lại khi không cần.");
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Lỗi khi đổi Password Protected Sharing: " + ex.Message);
            }
        }

        private static SecurityIdentifier GuestsGroup
        {
            get { return new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null); }
        }

        private static OperationResult ApplyNetbios(IEnumerable<Tuple<ManagementObject, string, uint>> targets, string successText)
        {
            var details = new List<string>();
            bool ok = true;
            bool reboot = false;
            foreach (var t in targets)
            {
                AppLogBus.Emit("WMI", string.Format("SetTcpipNetbios({0}) — {1}", t.Item3, t.Item2));
                uint rc = Convert.ToUInt32(t.Item1.InvokeMethod("SetTcpipNetbios", new object[] { t.Item3 }));
                // 0 = done, 1 = done but a reboot is needed.
                ok &= rc <= 1;
                reboot |= rc == 1;
                details.Add(t.Item2 + (rc <= 1 ? ": OK" : ": lỗi " + rc));
            }
            string joined = string.Join("; ", details);
            return ok
                ? OperationResult.Ok(successText + (reboot ? ". Cần khởi động lại máy để có hiệu lực." : "."), joined)
                : OperationResult.Fail("Một số card mạng không đổi được NetBIOS.", 0, joined);
        }

        private static List<ManagementObject> QueryAdapters()
        {
            using (var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled = TRUE"))
            {
                return searcher.Get().Cast<ManagementObject>().ToList();
            }
        }

        private static List<string> GetPublicNetworks()
        {
            var names = new List<string>();
            try
            {
                using (var searcher = new ManagementObjectSearcher(@"root\StandardCimv2", "SELECT Name, NetworkCategory FROM MSFT_NetConnectionProfile"))
                {
                    foreach (var profile in searcher.Get())
                    {
                        if (Convert.ToUInt32(profile["NetworkCategory"]) == 0) names.Add((string)profile["Name"]);
                    }
                }
            }
            catch
            {
                // Windows 7 has no MSFT_NetConnectionProfile class.
            }
            return names;
        }

        private List<NetbiosAdapterState> LoadNetbiosState()
        {
            if (!File.Exists(_netbiosStateFile)) return new List<NetbiosAdapterState>();
            return SimpleJson.Deserialize<List<NetbiosAdapterState>>(File.ReadAllText(_netbiosStateFile, Encoding.UTF8))
                ?? new List<NetbiosAdapterState>();
        }

        private void SaveNetbiosState(List<NetbiosAdapterState> state)
        {
            if (state.Count == 0)
            {
                File.Delete(_netbiosStateFile);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(_netbiosStateFile));
            File.WriteAllText(_netbiosStateFile, SimpleJson.Serialize(state, true), Encoding.UTF8);
        }
    }
}
