using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    public enum PinTransferState
    {
        Idle,
        Waiting,
        Sending,
        Done,
        Expired,
        Locked,
        Stopped
    }

    public class PinTransferFile
    {
        /// <summary>Relative, with forward slashes.</summary>
        public string Path { get; set; }
        public long Size { get; set; }
    }

    public class PinTransferManifest
    {
        public string HostName { get; set; }
        public List<PinTransferFile> Files { get; set; } = new List<PinTransferFile>();
    }

    /// <summary>What both sides agree on before the first encrypted record.</summary>
    internal static class PinTransferProtocol
    {
        public const byte Version = 1;
        public const byte WrongPin = 0, Accepted = 1, Busy = 2;
        public const int MaxFiles = 5000;
        public const long MaxTotalBytes = 2L * 1024 * 1024 * 1024;
        public const int TimeoutMs = 30000;
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("NKPIN");

        public static void SendHello(Stream stream)
        {
            stream.Write(Magic.Concat(new[] { Version }).ToArray(), 0, Magic.Length + 1);
        }

        /// <summary>The version the other PC speaks, or null when it is not this app.</summary>
        public static byte? ReadHello(Stream stream)
        {
            byte[] hello = SecureChannel.ReadExactly(stream, Magic.Length + 1);
            return hello.Take(Magic.Length).SequenceEqual(Magic) ? hello[Magic.Length] : (byte?)null;
        }

        /// <summary>Whether a received name stays inside the folder: one connection file, and drivers under "drivers".</summary>
        public static bool IsSafePath(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 200) return false;
            if (path.Any(c => c < 32 || "\\:*?\"<>|".IndexOf(c) >= 0)) return false;
            string[] parts = path.Split('/');
            // Windows drops a dot or a space at the end, which would turn one name into another.
            if (parts.Any(p => p.Trim().Length == 0 || p.EndsWith(".") || p.EndsWith(" "))) return false;
            return parts.Length == 1
                ? path.EndsWith(ConnectionFileService.Extension, StringComparison.OrdinalIgnoreCase)
                : parts[0] == ConnectionFileService.DriversFolder;
        }

        public static string Problem(PinTransferManifest manifest)
        {
            if (manifest == null || manifest.Files == null || manifest.Files.Any(f => f == null || !IsSafePath(f.Path) || f.Size < 0)) return "danh sách file không hợp lệ.";
            if (manifest.Files.Count > MaxFiles) return "gói có quá nhiều file.";
            if (manifest.Files.Sum(f => (decimal)f.Size) > MaxTotalBytes) return "gói lớn hơn 2 GB.";
            if (manifest.Files.Count(f => f.Path.IndexOf('/') < 0) != 1) return "gói phải có đúng một file kết nối.";
            if (manifest.Files.Select(f => f.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != manifest.Files.Count) return "gói có hai file trùng tên.";
            return null;
        }
    }

    /// <summary>
    /// Offers one package on the LAN to whoever knows the PIN. The port closes after one PC has received it, after
    /// ten minutes, or after five wrong PINs.
    /// </summary>
    public class PinTransferHost : IDisposable
    {
        public const int DefaultPort = 19101;
        public const int MaxWrongPins = 5;
        private const int MaxConnections = 8;
        private const int HandshakeMs = 20000;
        private const string FirewallRule = "NKOnePrinterDoctor_PIN";

        private readonly object _sync = new object();
        /// <summary>Held while starting and while cleaning up, so that whoever stops or starts again waits for the firewall rule and the folder to be gone. Taken before _sync.</summary>
        private readonly object _lifecycle = new object();
        private readonly int _port;
        private readonly TimeSpan _lifetime;
        private readonly bool _useFirewall;
        private readonly HashSet<TcpClient> _connections = new HashSet<TcpClient>();
        private TcpListener _listener;
        private Timer _expiry;
        private string _folder;
        private PinTransferManifest _manifest;
        private int _wrongPins;
        private TcpClient _receiver;

        public PinTransferHost(int port = DefaultPort, TimeSpan? lifetime = null, bool useFirewall = true)
        {
            _port = port;
            _lifetime = lifetime ?? TimeSpan.FromMinutes(10);
            _useFirewall = useFirewall;
        }

        public PinTransferState State { get; private set; }
        public string Pin { get; private set; }
        public int Port { get; private set; }
        public DateTime ExpiresAt { get; private set; }
        public int PercentSent { get; private set; }
        public int WrongPins { get { return _wrongPins; } }

        /// <summary>Raised on any thread when the state, the progress or the number of wrong PINs changes.</summary>
        public event Action Changed;

        private bool IsOpen { get { return State == PinTransferState.Waiting || State == PinTransferState.Sending; } }

        /// <summary>Starts offering a folder. The folder belongs to this object from here on and is deleted at the end.</summary>
        public OperationResult Start(string folder)
        {
            OperationResult res;
            lock (_lifecycle) res = Open(folder);
            if (res.Success) RaiseChanged();
            return res;
        }

        private OperationResult Open(string folder)
        {
            lock (_sync)
            {
                if (IsOpen) return OperationResult.Fail("Máy này đang gửi rồi.");
                try
                {
                    _folder = Path.GetFullPath(folder);
                    _manifest = new PinTransferManifest
                    {
                        HostName = Environment.MachineName,
                        Files = Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Select(f => new PinTransferFile
                        {
                            Path = f.Substring(_folder.Length + 1).Replace(Path.DirectorySeparatorChar, '/'),
                            Size = new FileInfo(f).Length
                        }).ToList()
                    };
                    string problem = PinTransferProtocol.Problem(_manifest);
                    if (problem != null) return Abandon("Không gửi được: " + problem);

                    _listener = new TcpListener(IPAddress.Any, _port);
                    _listener.Server.ExclusiveAddressUse = true;
                    _listener.Start();
                }
                catch (SocketException ex)
                {
                    return Abandon("Không mở được cổng " + _port + " để gửi: " + ex.Message);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    return Abandon("Không đọc được gói cần gửi: " + ex.Message);
                }
                Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                Pin = PinHandshake.NewPin();
                _wrongPins = 0;
                PercentSent = 0;
                ExpiresAt = DateTime.Now + _lifetime;
                State = PinTransferState.Waiting;
                _expiry = new Timer(_ => ExpireWhenIdle(), null, _lifetime, TimeSpan.FromSeconds(1));
                var listener = _listener;
                Task.Run(() => AcceptAsync(listener));
            }
            return OperationResult.Ok("Đang chờ máy trạm nhập mã PIN.", OpenFirewall());
        }

        public void Stop()
        {
            Finish(PinTransferState.Stopped);
        }

        private OperationResult Abandon(string message)
        {
            _listener = null;
            DeleteFolder();
            return OperationResult.Fail(message);
        }

        private void ExpireWhenIdle()
        {
            lock (_sync)
            {
                if (_receiver != null) return; // Let a transfer that has begun finish.
            }
            Finish(PinTransferState.Expired);
        }

        private void Finish(PinTransferState end)
        {
            lock (_lifecycle)
            {
                lock (_sync)
                {
                    if (!IsOpen) return;
                    State = end;
                    Pin = null;
                    _expiry.Dispose();
                    try { _listener.Stop(); } catch (SocketException) { }
                    // The PC that has just received everything, or typed the last wrong PIN, still has to read the answer.
                    if (end == PinTransferState.Stopped || end == PinTransferState.Expired)
                        foreach (var connection in _connections) connection.Close();
                }
                CloseFirewall();
                DeleteFolder();
            }
            RaiseChanged();
        }

        private async Task AcceptAsync(TcpListener listener)
        {
            while (true)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is ObjectDisposedException || ex is InvalidOperationException)
                {
                    return;
                }
                catch (SocketException)
                {
                    lock (_sync) { if (!IsOpen) return; }
                    continue; // The other PC hung up before it was accepted, as a port scan does.
                }

                lock (_sync)
                {
                    if (!IsOpen || _connections.Count >= MaxConnections)
                    {
                        client.Close();
                        continue;
                    }
                    _connections.Add(client);
                }
                var ignored = Task.Run(() => Serve(client));
            }
        }

        private void Serve(TcpClient client)
        {
            bool accepted = false;
            // A PC that connects and stays silent must not hold a place.
            using (var patience = new Timer(_ => { if (!Volatile.Read(ref accepted)) client.Close(); }, null, HandshakeMs, Timeout.Infinite))
            {
                try
                {
                    client.NoDelay = true;
                    client.ReceiveTimeout = client.SendTimeout = PinTransferProtocol.TimeoutMs;
                    var stream = client.GetStream();
                    byte? version = PinTransferProtocol.ReadHello(stream);
                    if (version == null) return;
                    PinTransferProtocol.SendHello(stream);
                    if (version != PinTransferProtocol.Version) return;

                    string pin;
                    lock (_sync) pin = Pin;
                    if (pin == null) return;
                    var handshake = new PinHandshake.Host(pin);
                    byte[] clientPublic = SecureChannel.ReadExactly(stream, PinHandshake.NumberBytes);
                    stream.Write(handshake.Salt, 0, handshake.Salt.Length);
                    stream.Write(handshake.Public, 0, handshake.Public.Length);
                    var keys = handshake.Finish(clientPublic);
                    byte[] proof = SecureChannel.ReadExactly(stream, PinHandshake.ProofBytes);

                    byte answer = Judge(client, PinKeys.Same(proof, keys.ClientProof));
                    stream.WriteByte(answer);
                    if (answer == PinTransferProtocol.WrongPin)
                    {
                        int left;
                        lock (_sync) left = MaxWrongPins - _wrongPins;
                        stream.WriteByte((byte)Math.Max(0, left));
                        if (left <= 0) Finish(PinTransferState.Locked);
                        else RaiseChanged();
                        return;
                    }
                    if (answer != PinTransferProtocol.Accepted) return;
                    Volatile.Write(ref accepted, true);
                    stream.Write(keys.HostProof, 0, PinHandshake.ProofBytes);
                    RaiseChanged();

                    using (var channel = new SecureChannel(stream, keys, true)) SendPackage(channel);
                    AppLogBus.Emit("GỬI PIN", "Đã gửi xong cho " + ((IPEndPoint)client.Client.RemoteEndPoint).Address + ".");
                    Finish(PinTransferState.Done);
                }
                catch (Exception ex) when (ex is IOException || ex is SocketException || ex is ObjectDisposedException || ex is InvalidOperationException
                    || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is System.Security.Cryptography.CryptographicException)
                {
                    if (accepted) AppLogBus.Emit("GỬI PIN", "Gửi dở dang: " + ex.Message);
                }
                finally
                {
                    Release(client);
                }
            }
        }

        /// <summary>Decides in one step, so that many connections at once cannot get more tries than allowed.</summary>
        private byte Judge(TcpClient client, bool rightPin)
        {
            lock (_sync)
            {
                // Past the limit even the right PIN is refused.
                if (!IsOpen || _wrongPins >= MaxWrongPins) return PinTransferProtocol.WrongPin;
                if (!rightPin)
                {
                    _wrongPins++;
                    return PinTransferProtocol.WrongPin;
                }
                if (_receiver != null) return PinTransferProtocol.Busy;
                _receiver = client;
                State = PinTransferState.Sending;
                return PinTransferProtocol.Accepted;
            }
        }

        private void Release(TcpClient client)
        {
            bool interrupted;
            lock (_sync)
            {
                _connections.Remove(client);
                interrupted = _receiver == client && State == PinTransferState.Sending;
                if (_receiver == client) _receiver = null;
                if (interrupted)
                {
                    State = PinTransferState.Waiting; // The PIN stays good until a PC has everything.
                    PercentSent = 0;
                }
            }
            client.Close();
            if (interrupted) RaiseChanged();
        }

        private void SendPackage(SecureChannel channel)
        {
            byte[] manifest = Encoding.UTF8.GetBytes(SimpleJson.Serialize(_manifest));
            channel.Send(BitConverter.GetBytes(manifest.Length), 4);
            for (int offset = 0; offset < manifest.Length; offset += SecureChannel.MaxRecord)
            {
                byte[] part = manifest.Skip(offset).Take(SecureChannel.MaxRecord).ToArray();
                channel.Send(part, part.Length);
            }

            long total = Math.Max(1, _manifest.Files.Sum(f => f.Size)), sent = 0;
            var buffer = new byte[SecureChannel.MaxRecord];
            foreach (var file in _manifest.Files)
            {
                using (var source = File.OpenRead(Path.Combine(_folder, file.Path.Replace('/', Path.DirectorySeparatorChar))))
                {
                    long left = file.Size;
                    while (left > 0)
                    {
                        int read = source.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                        if (read <= 0) throw new EndOfStreamException(file.Path);
                        channel.Send(buffer, read);
                        left -= read;
                        sent += read;
                        int percent = (int)(sent * 100 / total);
                        if (percent == PercentSent) continue;
                        PercentSent = percent;
                        RaiseChanged();
                    }
                }
            }
            channel.Receive(); // The client answers once every file is on its disk.
        }

        /// <summary>Returns what went wrong, or null.</summary>
        private string OpenFirewall()
        {
            if (!_useFirewall) return null;
            CloseFirewall(); // One may be left from a run that crashed.
            // Not on public networks, and only for PCs of the same network.
            var res = ProcessRunner.RunSync("netsh.exe", "advfirewall firewall add rule name=\"" + FirewallRule + "\" dir=in action=allow protocol=TCP localport="
                + Port + " profile=private,domain remoteip=localsubnet", 10000);
            return res.ExitCode == 0 ? null : "Chưa mở được tường lửa cho cổng " + Port + ", máy trạm có thể không vào được.";
        }

        private void CloseFirewall()
        {
            if (_useFirewall) ProcessRunner.RunSync("netsh.exe", "advfirewall firewall delete rule name=\"" + FirewallRule + "\"", 10000);
        }

        private void DeleteFolder()
        {
            try
            {
                if (_folder != null && Directory.Exists(_folder)) Directory.Delete(_folder, true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                AppLogBus.Emit("GỬI PIN", "Chưa xóa được thư mục tạm " + _folder + ": " + ex.Message);
            }
        }

        private void RaiseChanged()
        {
            var handler = Changed;
            if (handler != null) handler();
        }

        public void Dispose()
        {
            Stop();
        }
    }

    /// <summary>Fetches the package a host offers, once the person has typed the PIN shown there.</summary>
    public class PinTransferClient
    {
        private const int ConnectMs = 5000;
        private readonly int _port;

        public PinTransferClient(int port = PinTransferHost.DefaultPort)
        {
            _port = port;
        }

        /// <summary>The six digits of what was typed, or null.</summary>
        public static string CleanPin(string text)
        {
            string pin = new string((text ?? string.Empty).Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
            return pin.Length == 6 && pin.All(c => c >= '0' && c <= '9') ? pin : null;
        }

        /// <summary>
        /// Saves the package in a new folder under <paramref name="root"/>, and removes earlier ones. The details of a good
        /// result hold the path of the connection file. Nothing is kept unless everything arrived.
        /// </summary>
        public Task<OperationResult> ReceiveAsync(string host, string pin, string root, Action<int> onPercent, CancellationToken cancel)
        {
            return Task.Run(() => Receive(host, pin, root, onPercent, cancel));
        }

        private OperationResult Receive(string host, string pin, string root, Action<int> onPercent, CancellationToken cancel)
        {
            host = (host ?? string.Empty).Trim().Trim('\\');
            if (host.Length == 0) return OperationResult.Fail("Hãy chọn hoặc nhập máy Host.");
            pin = CleanPin(pin);
            if (pin == null) return OperationResult.Fail("Mã PIN gồm 6 số, xem trên máy Host.");

            string folder = Path.Combine(root, Guid.NewGuid().ToString("N"));
            bool complete = false;
            using (var client = new TcpClient())
            using (cancel.Register(client.Close))
            {
                try
                {
                    if (!Connect(client, host))
                    {
                        if (cancel.IsCancellationRequested) return Cancelled();
                        return OperationResult.Fail("Không nối được tới " + host + ". Kiểm tra máy Host đang hiện mã PIN, hai máy cùng mạng và mạng của Host là Private.");
                    }
                    client.NoDelay = true;
                    client.ReceiveTimeout = client.SendTimeout = PinTransferProtocol.TimeoutMs;
                    var stream = client.GetStream();
                    PinTransferProtocol.SendHello(stream);
                    byte? version = PinTransferProtocol.ReadHello(stream);
                    if (version == null) return OperationResult.Fail("Máy " + host + " không trả lời đúng kiểu của app này.");
                    if (version != PinTransferProtocol.Version) return OperationResult.Fail("Hai máy dùng hai bản app khác nhau. Cập nhật app trên cả hai máy rồi thử lại.");

                    var handshake = new PinHandshake.Client();
                    stream.Write(handshake.Public, 0, handshake.Public.Length);
                    byte[] salt = SecureChannel.ReadExactly(stream, PinHandshake.SaltBytes);
                    var keys = handshake.Finish(pin, salt, SecureChannel.ReadExactly(stream, PinHandshake.NumberBytes));
                    stream.Write(keys.ClientProof, 0, PinHandshake.ProofBytes);
                    byte answer = SecureChannel.ReadExactly(stream, 1)[0];
                    if (answer == PinTransferProtocol.WrongPin)
                    {
                        int left = SecureChannel.ReadExactly(stream, 1)[0];
                        return OperationResult.Fail(left > 0
                            ? "Sai mã PIN. Còn " + left + " lần thử."
                            : "Sai mã PIN quá nhiều lần nên máy Host đã khóa mã này. Bấm gửi lại trên Host để có mã mới.");
                    }
                    if (answer == PinTransferProtocol.Busy) return OperationResult.Fail("Máy Host đang gửi cho một máy khác. Chờ xong rồi lấy mã mới.");
                    // Only the PC that shows the PIN can answer this, so another one cannot pose as the host.
                    if (answer != PinTransferProtocol.Accepted || !PinKeys.Same(SecureChannel.ReadExactly(stream, PinHandshake.ProofBytes), keys.HostProof))
                        return OperationResult.Fail("Máy " + host + " không chứng minh được là máy đang hiện mã PIN. App đã dừng, chưa nhận gì.");

                    using (var channel = new SecureChannel(stream, keys, false))
                    {
                        var manifest = ReceiveManifest(channel);
                        string problem = PinTransferProtocol.Problem(manifest);
                        if (problem != null) return OperationResult.Fail("Không nhận được gói: " + problem);
                        SaveFiles(channel, manifest, folder, onPercent, cancel);
                        complete = true;
                        channel.Send(new byte[] { 1 }, 1);
                        DeleteOthers(root, folder);
                        long bytes = manifest.Files.Sum(f => f.Size);
                        return OperationResult.Ok("Đã nhận " + manifest.Files.Count + " file (" + SizeText(bytes) + ") từ Host " + manifest.HostName + ".",
                            Path.Combine(folder, manifest.Files.Single(f => f.Path.IndexOf('/') < 0).Path));
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is SocketException || ex is ObjectDisposedException || ex is InvalidOperationException
                    || ex is InvalidDataException || ex is ArgumentException || ex is UnauthorizedAccessException || ex is System.Security.Cryptography.CryptographicException
                    || ex is OperationCanceledException)
                {
                    if (cancel.IsCancellationRequested) return Cancelled();
                    if (complete) return OperationResult.Fail("Đã nhận đủ file nhưng mất kết nối ngay sau đó. Hãy nhận lại.");
                    return OperationResult.Fail("Việc nhận file bị ngắt giữa chừng, hãy thử lại. Mã PIN vẫn dùng được nếu Host còn hiện mã đó.", 0, ex.Message);
                }
                finally
                {
                    if (!complete) DeleteFolder(folder);
                }
            }
        }

        private static OperationResult Cancelled()
        {
            return OperationResult.Fail("Đã dừng nhận file.");
        }

        private bool Connect(TcpClient client, string host)
        {
            try
            {
                var connect = client.ConnectAsync(host, _port);
                connect.IgnoreError();
                return connect.Wait(ConnectMs) && client.Connected;
            }
            catch (AggregateException)
            {
                return false;
            }
        }

        private static PinTransferManifest ReceiveManifest(SecureChannel channel)
        {
            byte[] size = channel.Receive();
            int length = size.Length == 4 ? BitConverter.ToInt32(size, 0) : 0;
            if (length <= 0 || length > 4 * 1024 * 1024) throw new InvalidDataException("Bad file list.");
            var json = new MemoryStream();
            while (json.Length < length)
            {
                byte[] part = channel.Receive();
                if (part.Length == 0) throw new InvalidDataException("Bad file list.");
                json.Write(part, 0, part.Length);
            }
            return SimpleJson.Deserialize<PinTransferManifest>(Encoding.UTF8.GetString(json.ToArray()));
        }

        private static void SaveFiles(SecureChannel channel, PinTransferManifest manifest, string folder, Action<int> onPercent, CancellationToken cancel)
        {
            Directory.CreateDirectory(folder);
            long total = Math.Max(1, manifest.Files.Sum(f => f.Size)), done = 0;
            int shown = -1;
            foreach (var file in manifest.Files)
            {
                string target = Path.Combine(folder, file.Path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write))
                {
                    long left = file.Size;
                    while (left > 0)
                    {
                        cancel.ThrowIfCancellationRequested();
                        byte[] part = channel.Receive();
                        if (part.Length == 0 || part.Length > left) throw new InvalidDataException("Bad file size.");
                        output.Write(part, 0, part.Length);
                        left -= part.Length;
                        done += part.Length;
                        int percent = (int)(done * 100 / total);
                        if (percent == shown) continue;
                        shown = percent;
                        if (onPercent != null) onPercent(percent);
                    }
                }
            }
        }

        private static void DeleteOthers(string root, string keep)
        {
            foreach (string old in Directory.GetDirectories(root))
            {
                if (!string.Equals(old, keep, StringComparison.OrdinalIgnoreCase)) DeleteFolder(old);
            }
        }

        private static void DeleteFolder(string folder)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                AppLogBus.Emit("NHẬN PIN", "Chưa xóa được " + folder + ": " + ex.Message);
            }
        }

        private static string SizeText(long bytes)
        {
            return bytes < 1024 * 1024 ? Math.Max(1, bytes / 1024) + " KB" : (bytes / 1024 / 1024) + " MB";
        }
    }
}
