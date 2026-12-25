using System;
using System.Collections.Generic;
using System.Linq;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    /// <summary>What the share checks read from this PC. Every call is read-only.</summary>
    public interface IShareProbe
    {
        int WindowsBuild { get; }
        bool IsHomeEdition { get; }
        bool IsServerEdition { get; }
        bool IsServiceRunning(string name);
        bool IsServiceDisabled(string name);
        /// <summary>A DWORD under HKLM, or null when it is not set.</summary>
        int? ReadRegistry(string key, string name);
        List<NetworkInfo> ListNetworks();
        bool IsFirewallOn(int profile);
        bool BlocksAllInbound(int profile);
        List<FirewallRuleInfo> ReadInboundRules();
        List<SharedPrinterInfo> ListSharedPrinters();
        /// <summary>False when Guest may connect, null when unknown.</summary>
        bool? IsPasswordRequired();
        uint? GetSleepTimeout();
        /// <summary>Null when the power plan could not be read.</summary>
        bool? IsUsbSuspendOn();
        /// <summary>False when Windows or ordinary accounts cannot write print jobs, null when unknown.</summary>
        bool? IsSpoolFolderWritable();
        /// <summary>False when Guest cannot write print jobs, null when unknown.</summary>
        bool? IsSpoolFolderWritableByGuest();
        /// <summary>True when the Local Port monitor and the x64 print environment are registered.</summary>
        bool IsPrintEnvironmentIntact();
    }

    /// <summary>
    /// Lists what a PC needs to share a printer (host) or to use a shared one (client), with the current state of each.
    /// </summary>
    public class ShareConditionService
    {
        private const string KeyLanmanServer = @"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters";
        private const string KeyNtlm = @"SYSTEM\CurrentControlSet\Control\Lsa\MSV1_0";
        private const int Windows11Version22H2 = 22621;
        private const int Windows11Version24H2 = 26100;
        public const int GuestBlocked = 1272;

        private readonly IShareProbe _pc;
        private readonly ISymptomProbe _lan;

        public ShareConditionService(IShareProbe pc, ISymptomProbe lan)
        {
            _pc = pc;
            _lan = lan;
        }

        public static string Summarize(IEnumerable<ShareCondition> conditions, bool isHost)
        {
            var list = conditions.ToList();
            string pc = isHost ? "Máy Host" : "Máy trạm";
            int missing = list.Count(c => c.Status == CheckStatus.Error);
            int advised = list.Count(c => c.Status == CheckStatus.Warning);
            if (missing > 0) return pc + " còn " + missing + " điều kiện chưa đạt" + (advised > 0 ? " và " + advised + " mục nên sửa." : ".");
            return pc + " đã đủ điều kiện" + (advised > 0 ? ", còn " + advised + " mục nên sửa để chạy ổn định." : ".");
        }

        #region Host
        public List<ShareCondition> CheckHost()
        {
            return Run(new Func<IEnumerable<ShareCondition>>[]
            {
                () => One(Service("Dịch vụ in (Print Spooler)", "Spooler", ShareFix.StartSpooler)),
                () => One(Service("Dịch vụ chia sẻ (Server)", "LanmanServer", ShareFix.StartServer)),
                () => One(CheckPrintEnvironment()),
                () => One(CheckSpoolFolder()),
                CheckSharedPrinters,
                () => One(CheckNetworkCategory()),
                CheckFirewall,
                () => One(CheckClientsAccepted()),
                () => One(CheckPasswordSharing()),
                () => One(CheckNtlm("RestrictReceivingNTLMTraffic", "nhận")),
                () => One(CheckProtectedPrint()),
                () => One(CheckDiscovery()),
                () => One(CheckSleep()),
                () => One(CheckUsbSuspend()),
                CheckRpcListener,
                () => One(CheckRpcPrivacy())
            });
        }

        private IEnumerable<ShareCondition> CheckSharedPrinters()
        {
            const string title = "Máy in đã bật Share";
            const string howTo = "Vào tab \"Máy in\" ở trên, đặt tên share ngắn, không dấu rồi bấm \"Share\".";
            if (!_pc.IsServiceRunning("Spooler"))
            {
                yield return Missing(title, "Chưa đọc được vì Print Spooler đang dừng.", "Bật Print Spooler rồi kiểm tra lại.", ShareFix.None);
                yield break;
            }
            var printers = _pc.ListSharedPrinters();
            if (printers.Count == 0)
            {
                yield return WithGuide(GuideId.SharePrinter, Missing(title, "Chưa có máy in nào được share.", howTo, ShareFix.OpenPrinterShares));
                yield break;
            }
            yield return Met(title, "Đang share: " + string.Join(", ", printers.Select(p => p.Name)) + ".", "Tắt share máy in nào không còn dùng chung.");

            yield return CheckPrintPermission(printers);

            var bidi = printers.Where(p => p.SendsBidiFile).Select(p => p.Name).ToList();
            if (bidi.Count > 0)
                yield return Situational("Không gửi file BIDI (0x0000007e)", "Đang gửi kèm file BIDI cho máy trạm: " + string.Join(", ", bidi) + ".",
                    "Chỉ bỏ khi máy trạm báo 0x0000007e hoặc 0x0000007c lúc thêm máy in, hay gặp với driver HP. App backup Registry trước và khởi động lại dịch vụ in.", ShareFix.RemoveBidiFiles);
        }

        private static ShareCondition CheckPrintPermission(List<SharedPrinterInfo> printers)
        {
            const string title = "Quyền in";
            var closed = printers.Where(p => p.EveryoneCanPrint == false && p.AllowedAccounts.Count == 0).Select(p => p.Name).ToList();
            if (closed.Count > 0)
                return WithGuide(GuideId.SharePrinter, Advised(title, "Chỉ một số tài khoản được in trên: " + string.Join(", ", closed) + ".",
                    "Vào \"Máy này share máy in\", tab \"Máy in\", bấm \"Cho phép in\" ở máy in đó.", ShareFix.OpenPrinterShares));
            var accounts = printers.SelectMany(p => p.AllowedAccounts).Distinct().ToList();
            return Met(title, accounts.Count == 0 ? "Tài khoản thường được phép in." : "Tài khoản share được phép in: " + string.Join(", ", accounts) + ".",
                "Mặc định Windows cho Everyone quyền Print.");
        }

        /// <summary>What other computers need from this PC to find one of its printers.</summary>
        /// <param name="printerName">Null for every shared printer.</param>
        public List<ShareCondition> CheckVisibleToOthers(string printerName)
        {
            return Run(new Func<IEnumerable<ShareCondition>>[]
            {
                () => One(Service("Dịch vụ chia sẻ (Server)", "LanmanServer", ShareFix.StartServer)),
                CheckFirewall,
                () => One(CheckClientsAccepted()),
                () => One(CheckNetworkCategory()),
                () => One(CheckDiscovery()),
                () => One(CheckSleep()),
                () => One(CheckPrintPermission(SharedPrinters(printerName)))
            });
        }

        /// <summary>What decides whether an account of another computer is let in to print.</summary>
        /// <param name="printerName">Null for every shared printer.</param>
        public List<ShareCondition> CheckSignInFromOthers(string printerName)
        {
            return Run(new Func<IEnumerable<ShareCondition>>[]
            {
                () => One(Service("Dịch vụ chia sẻ (Server)", "LanmanServer", ShareFix.StartServer)),
                () => One(CheckPasswordSharing()),
                () => One(CheckNtlm("RestrictReceivingNTLMTraffic", "nhận")),
                () => One(CheckPrintPermission(SharedPrinters(printerName)))
            });
        }

        private List<SharedPrinterInfo> SharedPrinters(string printerName)
        {
            return _pc.ListSharedPrinters().Where(p => printerName == null || printerName.Equals(p.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        private IEnumerable<ShareCondition> CheckFirewall()
        {
            var profiles = FirewallService.ProfilesOf(_pc.ListNetworks()).Where(_pc.IsFirewallOn).ToList();
            const string advice = "Bật nhóm rule File and Printer Sharing trong Windows Firewall cho mạng Private. Nếu mạng đang là Public thì đổi sang Private trước. Nếu dùng phần mềm diệt virus có firewall riêng, mở thêm trong phần mềm đó.";
            if (profiles.Count == 0)
            {
                yield return Met("Firewall", "Windows Firewall đang tắt nên không chặn máy trạm.", "Nên bật lại Firewall, chỉ mở nhóm File and Printer Sharing.");
                yield break;
            }
            if (profiles.Any(_pc.BlocksAllInbound))
            {
                yield return Missing("Firewall", "Firewall đang chặn mọi kết nối vào.",
                    "Mở Windows Security, Firewall & network protection, chọn mạng đang dùng và bỏ tick \"Blocks all incoming connections\".", ShareFix.None);
                yield break;
            }

            var rules = _pc.ReadInboundRules();
            Func<string, bool> open = port => profiles.All(p => FirewallService.IsOpen(rules, p, port));
            yield return open(FirewallService.SmbPort)
                ? Met("Firewall: chia sẻ (TCP 445)", "Đang mở.", "Cần mở để máy trạm đăng nhập và thấy máy in share.")
                : Missing("Firewall: chia sẻ (TCP 445)", "Đang chặn máy trạm đăng nhập vào share.", advice, ShareFix.OpenFirewall);
            yield return open(FirewallService.RpcMapperPort) && open(FirewallService.RpcDynamicPort)
                ? Met("Firewall: dịch vụ in (RPC)", "Đang mở.", "Windows 11 từ bản 22H2 gửi lệnh in qua RPC over TCP: cổng 135 và cổng động của Spooler.")
                : Missing("Firewall: dịch vụ in (RPC)", "Đang chặn cổng 135 hoặc cổng động của Spooler. Máy trạm Windows 11 sẽ báo lỗi khi thêm máy in.", advice, ShareFix.OpenFirewall);
        }

        private ShareCondition CheckClientsAccepted()
        {
            const string title = "Spooler nhận kết nối từ máy khác";
            return _pc.ReadRegistry(RegistryAuditService.KeyPolicyPrinters, "RegisterSpoolerRemoteRpcEndPoint") == 2
                ? Preset(Missing(title, "Policy \"Allow Print Spooler to accept client connections\" đang tắt.", "Bật lại policy này, nếu không mọi máy trạm đều bị từ chối.", ShareFix.ApplyPreset), FixPresetId.AllowSpoolerClients)
                : Met(title, "Đang cho phép.", "Policy \"Allow Print Spooler to accept client connections\" phải bật hoặc để mặc định.");
        }

        private ShareCondition CheckPasswordSharing()
        {
            const string title = "Cách máy trạm đăng nhập";
            bool? required = _pc.IsPasswordRequired();
            if (required == null) return Situational(title, "Không đọc được cấu hình yêu cầu mật khẩu.", "Xem Password protected sharing trong Advanced sharing settings.", ShareFix.OpenHostPage);
            if (required == true)
                return Met(title, "Phải có tài khoản (nên giữ như vậy).",
                    "Tạo một tài khoản share ở tab \"Tài khoản share\", rồi nhập tài khoản đó trên máy trạm. Tài khoản không mật khẩu chỉ vào được khi bật mục cho phép ở tab đó. Muốn máy khác vào bằng guest thì tắt mục hỏi mật khẩu ở tab đó.", ShareFix.OpenHostPage);
            return SigningRequired(KeyLanmanServer, inbound: true)
                ? Missing(title, "Đã tắt yêu cầu mật khẩu, nhưng Windows bắt buộc SMB Signing nên Guest vẫn không vào được.",
                    "Bật lại yêu cầu mật khẩu ở tab \"Tài khoản share\" và dùng tài khoản share.", ShareFix.OpenHostPage)
                : Advised(title, "Ai cùng mạng cũng vào được mà không cần mật khẩu.",
                    "Nên bật lại yêu cầu mật khẩu ở tab \"Tài khoản share\" và dùng tài khoản share. Windows 11 mặc định chặn kiểu vào không mật khẩu.", ShareFix.OpenHostPage);
        }

        private ShareCondition CheckSleep()
        {
            const string title = "Không tự ngủ (Sleep)";
            uint? seconds = _pc.GetSleepTimeout();
            return seconds > 0
                ? Advised(title, "Máy tự ngủ sau " + Math.Max(1, seconds.Value / 60) + " phút không dùng, khi đó máy trạm không in được.", "Đặt Sleep thành Never khi cắm điện.", ShareFix.DisableSleep)
                : Met(title, seconds == 0 ? "Máy không tự ngủ khi cắm điện." : "Máy không có chế độ tự ngủ.", "Host phải bật thì máy trạm mới in được.");
        }

        private ShareCondition CheckUsbSuspend()
        {
            const string title = "Cổng USB không tự tắt nguồn";
            const string advice = "Tắt USB Selective Suspend để máy in cắm USB không mất kết nối khi máy để lâu.";
            bool? on = _pc.IsUsbSuspendOn();
            return on == true
                ? Advised(title, "Windows được phép tắt nguồn cổng USB khi máy để lâu.", advice, ShareFix.DisableUsbSuspend)
                : Met(title, on == false ? "Cổng USB luôn có nguồn." : "Máy không có cài đặt này.", advice, ShareFix.None, ShareNeed.Recommended);
        }

        private ShareCondition CheckSpoolFolder()
        {
            const string title = "Quyền thư mục lệnh in";
            const string advice = @"Windows giữ lệnh in trong System32\spool\PRINTERS. Dịch vụ in và người dùng phải ghi được vào đó.";
            bool? writable = _pc.IsSpoolFolderWritable();
            if (writable == true && _pc.IsPasswordRequired() == false && _pc.IsSpoolFolderWritableByGuest() == false)
                return Missing(title, "Host cho vào không cần mật khẩu, nhưng Guest chưa có quyền ghi nên bị từ chối khi in.", advice, ShareFix.RepairSpoolFolder);
            return writable == false
                ? Missing(title, "Thiếu quyền ghi nên lệnh in từ máy trạm có thể bị mất.", advice, ShareFix.RepairSpoolFolder)
                : Met(title, writable == true ? "Đủ quyền ghi." : "Không đọc được quyền của thư mục này.", advice);
        }

        private IEnumerable<ShareCondition> CheckRpcListener()
        {
            // Older Windows always answers both ways.
            if (_pc.WindowsBuild < Windows11Version22H2) yield break;
            const string title = "Nhận lệnh in qua Named Pipes";
            int? protocols = _pc.ReadRegistry(RegistryAuditService.KeyPolicyRpc, "RpcProtocols");
            yield return protocols == 7
                ? Preset(Met(title, "Đang nhận cả TCP và Named Pipes.", "Khi mọi máy trạm đã là Windows 11, nên đưa về mặc định.", ShareFix.ApplyPreset, ShareNeed.Situational), FixPresetId.ListenRpcRestoreDefault)
                : Preset(Situational(title, "Chỉ nhận qua TCP (mặc định của Windows 11 từ 22H2).",
                    "Chỉ bật khi máy trạm báo 0x00000709 hoặc 0x0000011b, thường là Windows 7, 8.1 hoặc 10 cũ.", ShareFix.ApplyPreset), FixPresetId.ListenRpcNamedPipes);
        }

        private ShareCondition CheckRpcPrivacy()
        {
            const string title = "Cho phép máy trạm cũ (0x0000011b)";
            return _pc.ReadRegistry(RegistryAuditService.KeyControlPrint, "RpcAuthnLevelPrivacyEnabled") == 0
                ? Preset(Met(title, "Đang cho phép.", "Khi mọi máy trạm đã cập nhật Windows, nên đưa về mặc định.", ShareFix.ApplyPreset, ShareNeed.Situational), FixPresetId.Fix0x0000011bRestoreDefault)
                : Preset(Situational(title, "Windows đang yêu cầu mã hóa RPC (mặc định, an toàn).",
                    "Chỉ bật khi máy trạm báo 0x0000011b và không cập nhật Windows được. Bật mục này làm máy kém an toàn hơn.", ShareFix.ApplyPreset), FixPresetId.Fix0x0000011b);
        }
        #endregion

        #region Client
        /// <summary>Checks this PC, and the host when a path or name is given.</summary>
        public List<ShareCondition> CheckClient(string target)
        {
            string host, share;
            target = (target ?? string.Empty).Trim();
            NetworkTraceService.ParseUncPrinterPath(target, out host, out share);
            var checks = new List<Func<IEnumerable<ShareCondition>>>
            {
                () => One(Service("Dịch vụ in (Print Spooler)", "Spooler", ShareFix.StartSpooler)),
                () => One(Service("Dịch vụ vào share (Workstation)", "LanmanWorkstation", ShareFix.StartWorkstation)),
                () => One(CheckPrintEnvironment()),
                () => One(CheckProtectedPrint()),
                () => One(CheckNtlm("RestrictSendingNTLMTraffic", "gửi"))
            };

            int login = 0;
            if (host.Length == 0)
            {
                checks.Add(() => One(Advised("Máy Host", "Chưa nhập máy Host nên chưa kiểm tra được kết nối.", @"Nhập \\TenMayHost\TenMayIn ở ô phía trên rồi kiểm tra lại.", ShareFix.None)));
            }
            else
            {
                checks.Add(() => CheckReachHost(host, share, target, out login));
            }
            checks.Add(() => One(CheckNetworkCategory()));
            checks.Add(() => One(CheckDiscovery()));
            checks.Add(() => One(CheckRpcConnection()));
            checks.Add(() => One(CheckDriverInstall()));
            checks.Add(() => CheckGuest(login));
            return Run(checks);
        }

        private List<ShareCondition> CheckReachHost(string host, string share, string target, out int login)
        {
            var found = new List<ShareCondition>();
            login = 0;
            var ips = _lan.Resolve(host);
            bool isIp = HostRelocationService.IsIpv4(host);
            if (ips.Count == 0)
            {
                found.Add(Missing("Tìm được máy Host", "Không tìm được máy tên " + host + ".",
                    "Hai máy phải cùng mạng LAN, không dùng Wi-Fi khách. Kiểm tra lại tên máy, hoặc nhập IP của Host.", ShareFix.None));
                return found;
            }
            found.Add(Met("Tìm được máy Host", host + " có địa chỉ " + ips[0] + ".", "Hai máy phải cùng mạng LAN. Nên trỏ theo tên máy, hoặc đặt IP cố định cho Host."));

            if (!_lan.IsPortOpen(host, 445))
            {
                found.Add(Missing("Vào được Host (TCP 445)", "Host không trả lời.", "Kiểm tra Host đang bật, rồi trên máy đó mở \"Máy này share máy in\" và bấm \"Kiểm tra\".",
                    isIp ? ShareFix.FindMovedHost : ShareFix.None));
                return found;
            }
            found.Add(_lan.IsPortOpen(host, 135)
                ? Met("Vào được Host (TCP 445, 135)", "Host đang mở cả hai cổng.", "Hai cổng này mở trong Firewall của máy Host.")
                : Missing("Vào được Host (TCP 445, 135)", "Cổng 445 mở nhưng 135 bị chặn.", "Mở nhóm File and Printer Sharing trong Firewall của máy Host.", ShareFix.None));

            // One attempt only: retries can lock the account on the host.
            login = _lan.TryLogin(host);
            if (login != 0)
            {
                var info = ErrorCodeCatalog.Lookup(login);
                found.Add(Missing("Đăng nhập vào Host", info.SummaryVi + " (" + info.HexCode + ").",
                    login == GuestBlocked
                        ? "Host không yêu cầu mật khẩu nhưng máy này chặn kiểu đó. Nên tạo tài khoản share trên Host rồi nhập ở tab \"Tài khoản đã lưu\"."
                        : "Lưu đúng tài khoản và mật khẩu của máy Host ở tab \"Tài khoản đã lưu\".", ShareFix.OpenCredentialPage));
                return found;
            }
            found.Add(Met("Đăng nhập vào Host", _lan.HasSavedCredential(host) ? "Vào được bằng tài khoản đã lưu." : "Vào được bằng tài khoản Windows hiện tại.",
                "Lưu tài khoản share ở tab \"Tài khoản đã lưu\" để Windows không hỏi lại."));

            if (share.Length == 0) return found;
            int open = _lan.OpenPrinter(target);
            if (open != 0)
            {
                var info = ErrorCodeCatalog.Lookup(open);
                found.Add(Missing("Mở được máy in share", info.SummaryVi + " (" + info.HexCode + ").", info.RootCauseVi, ShareFix.None));
                return found;
            }
            bool added = _lan.ListPrinters().Any(p => target.Equals(p.Name, StringComparison.OrdinalIgnoreCase) || target.Equals(p.PortName, StringComparison.OrdinalIgnoreCase));
            found.Add(added
                ? Met("Mở được máy in share", "Mở được và đã thêm vào máy này.", "Có thể in thử ở \"Sửa lỗi in\", tab \"Kiểm tra 7 tầng\".")
                : Advised("Mở được máy in share", "Mở được nhưng chưa thêm vào máy này.", "Thêm máy in để dùng.", ShareFix.AddPrinter));
            return found;
        }

        private ShareCondition CheckRpcConnection()
        {
            const string title = "Gửi lệnh in qua RPC";
            return _pc.ReadRegistry(RegistryAuditService.KeyPolicyRpc, "RpcUseNamedPipeProtocol") == 1
                ? Preset(Advised(title, "Đang ép dùng Named Pipes.", "Host Windows 11 từ 22H2 phải bật \"Nhận lệnh in qua Named Pipes\" mới dùng được. Nếu Host không bật, trả về mặc định.", ShareFix.ApplyPreset, ShareNeed.Situational), FixPresetId.Fix0x00000709RestoreDefault)
                : Met(title, "Đang dùng mặc định của Windows.", "Chỉ đổi sang Named Pipes (\"Nâng cao\", tab \"Registry\") khi thêm máy in báo lỗi này.", ShareFix.None, ShareNeed.Situational);
        }

        private ShareCondition CheckDriverInstall()
        {
            const string title = "Người dùng thường tự lấy driver từ Host";
            return _pc.ReadRegistry(RegistryAuditService.KeyPolicyPointAndPrint, "RestrictDriverInstallationToAdministrators") == 0
                ? Preset(Met(title, "Đang cho phép.", "Kém an toàn hơn mặc định. Cài xong máy in nên đưa về mặc định.", ShareFix.ApplyPreset, ShareNeed.Situational), FixPresetId.Fix0x00000bcbRestoreDefault)
                : Preset(Situational(title, "Chỉ quản trị viên được cài driver (mặc định, an toàn).",
                    "Thêm máy in bằng app này thì không cần bật. Chỉ bật khi người dùng thường tự thêm và báo 0x00000bcb.", ShareFix.ApplyPreset), FixPresetId.Fix0x00000bcb);
        }

        /// <summary>The repairs this PC still needs before it can enter a host as Guest.</summary>
        public List<FixPresetId> MissingGuestPresets()
        {
            return CheckGuest(GuestBlocked).Where(c => c.Status == CheckStatus.Error).Select(c => c.Preset).ToList();
        }

        private IEnumerable<ShareCondition> CheckGuest(int login)
        {
            bool needed = login == GuestBlocked;
            bool allowed = _pc.ReadRegistry(RegistryAuditService.KeyLanmanParams, "AllowInsecureGuestAuth") == 1;
            const string guest = "Vào Host không mật khẩu (Guest)";
            const string why = "Chỉ bật khi Host không yêu cầu mật khẩu và không đổi được. An toàn hơn là dùng tài khoản share.";
            yield return allowed
                ? Preset(Met(guest, "Đang cho phép.", "Kém an toàn hơn. Khi đã dùng tài khoản share, nên đưa về mặc định.", ShareFix.ApplyPreset, ShareNeed.Situational), FixPresetId.GuestAuthRestoreDefault)
                : Preset(needed ? Missing(guest, "Host này cần mục này nhưng máy đang chặn.", why, ShareFix.ApplyPreset, ShareNeed.Situational)
                    : Situational(guest, "Đang chặn (mặc định, an toàn).", why, ShareFix.ApplyPreset), FixPresetId.FixAllowInsecureGuestAuth);

            const string signing = "Bắt buộc SMB Signing";
            const string signingWhy = "Bắt buộc ký thì không vào được bằng Guest. Dùng tài khoản và mật khẩu thì không cần tắt.";
            bool required = SigningRequired(RegistryAuditService.KeyLanmanParams, inbound: false);
            // Older Windows sets the value to 0 by itself, so there it is nobody's change to take back.
            bool turnedOff = !required && _pc.WindowsBuild >= Windows11Version24H2 && !_pc.IsHomeEdition;
            yield return turnedOff
                ? Preset(Met(signing, "Đã bỏ bắt buộc.", "Kém an toàn hơn. Khi Host đã nâng cấp hoặc đã dùng tài khoản share, nên đưa về mặc định.", ShareFix.ApplyPreset, ShareNeed.Situational), FixPresetId.SmbSigningRestoreDefault)
                : !required
                ? Met(signing, "Không bắt buộc.", signingWhy, ShareFix.None, ShareNeed.Situational)
                : Preset(needed ? Missing(signing, "Đang bắt buộc nên Guest không vào được Host.", signingWhy, ShareFix.ApplyPreset, ShareNeed.Situational)
                    : Met(signing, "Đang bắt buộc (an toàn).", signingWhy, ShareFix.ApplyPreset, ShareNeed.Situational), FixPresetId.FixSmbSigningWin11);
        }
        #endregion

        #region Both
        private ShareCondition Service(string title, string name, ShareFix fix)
        {
            if (_pc.IsServiceRunning(name)) return Met(title, "Đang chạy.", "Phải luôn chạy và tự khởi động cùng Windows.");
            return Missing(title, _pc.IsServiceDisabled(name) ? "Đang bị tắt hẳn (Disabled)." : "Đang dừng.", "Bật dịch vụ và đặt tự khởi động cùng Windows.", fix);
        }

        private ShareCondition CheckPrintEnvironment()
        {
            const string title = "Thành phần in của Windows";
            return _pc.IsPrintEnvironmentIntact()
                ? Met(title, "Đầy đủ.", "Gồm Local Port, môi trường x64 và winprint.")
                : Preset(Missing(title, "Thiếu khóa Registry của Local Port hoặc môi trường x64, thường gây lỗi 0x0000070d.", "Khôi phục các khóa này.", ShareFix.ApplyPreset), FixPresetId.Fix0x0000070d);
        }

        private ShareCondition CheckNetworkCategory()
        {
            const string title = "Loại mạng là Private";
            const string advice = "Đổi mạng nội bộ sang Private. Không đổi khi đang dùng Wi-Fi công cộng.";
            var networks = _pc.ListNetworks();
            if (networks.Count == 0) return Missing(title, "Máy chưa kết nối mạng.", "Cắm dây mạng hoặc kết nối Wi-Fi nội bộ.", ShareFix.None);
            var open = networks.Where(n => n.Category == NetworkInfo.Public).Select(n => n.Name).ToList();
            if (open.Count == 0) return Met(title, "Mạng \"" + string.Join(", ", networks.Select(n => n.Name)) + "\" là Private hoặc Domain.", advice, ShareFix.None, ShareNeed.Recommended);
            return Advised(title, "Mạng \"" + string.Join(", ", open) + "\" đang là Public nên Windows ẩn máy này, và Firewall chặn máy khác nhiều hơn.", advice, ShareFix.SetNetworkPrivate);
        }

        private ShareCondition CheckDiscovery()
        {
            const string title = "Thấy máy trong mục Network";
            var stopped = new[] { "fdPHost", "FDResPub" }.Where(s => !_pc.IsServiceRunning(s)).ToList();
            return stopped.Count == 0
                ? Met(title, "Các dịch vụ tìm máy đang chạy.", "Tương đương bật Network discovery.", ShareFix.None, ShareNeed.Recommended)
                : Advised(title, "Dịch vụ tìm máy đang dừng: " + string.Join(", ", stopped) + ".", "Bật Network discovery. Nếu nhập thẳng tên máy hoặc IP thì không cần.", ShareFix.EnableDiscovery);
        }

        private ShareCondition CheckNtlm(string valueName, string direction)
        {
            const string title = "Đăng nhập kiểu WORKGROUP (NTLM)";
            const string advice = "Hai máy không vào domain cần NTLM. Policy \"Restrict NTLM\" trong Local Security Policy phải để Allow all hoặc mặc định.";
            return _pc.ReadRegistry(KeyNtlm, valueName) == 2
                ? Missing(title, "Policy đang chặn " + direction + " NTLM.", advice, ShareFix.None)
                : Met(title, "Không bị chặn.", advice);
        }

        private ShareCondition CheckProtectedPrint()
        {
            const string title = "Windows protected print mode đang tắt";
            const string key = RegistryAuditService.KeyPolicyPrinters + @"\WPP";
            const string advice = "Tắt Windows protected print mode trong Settings > Bluetooth & devices > Printers & scanners. Chế độ này không cho dùng driver của hãng máy in.";
            return _pc.ReadRegistry(key, "WindowsProtectedPrintMode") == 1 || _pc.ReadRegistry(key, "WindowsProtectedPrintGroupPolicyState") == 1
                ? WithGuide(GuideId.ProtectedPrint, Missing(title, "Đang bật nên driver của hãng máy in bị chặn.", advice, ShareFix.OpenPrinterSettings))
                : Met(title, "Đang tắt.", advice);
        }

        /// <summary>From 24H2, Windows 11 requires signing unless told otherwise, except Home. Windows Server requires it only outbound.</summary>
        private bool SigningRequired(string key, bool inbound)
        {
            int? set = _pc.ReadRegistry(key, "RequireSecuritySignature");
            if (set != null) return set != 0;
            return _pc.WindowsBuild >= Windows11Version24H2 && !_pc.IsHomeEdition && !(inbound && _pc.IsServerEdition);
        }

        /// <summary>A check that Windows refuses to answer becomes a row of its own instead of hiding the other results.</summary>
        private static List<ShareCondition> Run(IEnumerable<Func<IEnumerable<ShareCondition>>> checks)
        {
            var results = new List<ShareCondition>();
            foreach (var check in checks)
            {
                try { results.AddRange(check()); }
                catch (Exception ex) { results.Add(Advised("Không kiểm tra được", ex.Message, "Chạy app bằng quyền quản trị rồi kiểm tra lại.", ShareFix.None)); }
            }
            return results;
        }

        private static IEnumerable<ShareCondition> One(ShareCondition condition)
        {
            return new[] { condition };
        }

        private static ShareCondition WithGuide(GuideId guide, ShareCondition condition)
        {
            condition.Guide = guide;
            return condition;
        }

        private static ShareCondition Met(string title, string finding, string advice, ShareFix fix = ShareFix.None, ShareNeed need = ShareNeed.Required)
        {
            return new ShareCondition { Title = title, Status = CheckStatus.Ok, Finding = finding, Advice = advice, Fix = fix, Need = need };
        }

        private static ShareCondition Missing(string title, string finding, string advice, ShareFix fix, ShareNeed need = ShareNeed.Required)
        {
            return new ShareCondition { Title = title, Status = CheckStatus.Error, Finding = finding, Advice = advice, Fix = fix, Need = need };
        }

        private static ShareCondition Advised(string title, string finding, string advice, ShareFix fix, ShareNeed need = ShareNeed.Recommended)
        {
            return new ShareCondition { Title = title, Status = CheckStatus.Warning, Finding = finding, Advice = advice, Fix = fix, Need = need };
        }

        private static ShareCondition Situational(string title, string finding, string advice, ShareFix fix)
        {
            return new ShareCondition { Title = title, Status = CheckStatus.Skipped, Finding = finding, Advice = advice, Fix = fix, Need = ShareNeed.Situational };
        }

        private static ShareCondition Preset(ShareCondition condition, FixPresetId preset)
        {
            condition.Preset = preset;
            return condition;
        }
        #endregion
    }
}
