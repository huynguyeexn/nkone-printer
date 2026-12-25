using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Services;
using Xunit;

namespace NKOnePrinter.Tests
{
    public class PinTransferTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "nk_" + Guid.NewGuid().ToString("N"));
        private PinTransferHost _host;

        public void Dispose()
        {
            if (_host != null) _host.Dispose();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        private string Received { get { return Path.Combine(_folder, "in"); } }

        private string Package(int driverBytes = 300000)
        {
            string folder = Path.Combine(_folder, "out");
            Directory.CreateDirectory(Path.Combine(folder, "drivers", "oem1"));
            File.WriteAllText(Path.Combine(folder, "KETOAN-PC.nkprinter"), "máy in");
            var data = new byte[driverBytes];
            new Random(1).NextBytes(data);
            File.WriteAllBytes(Path.Combine(folder, "drivers", "oem1", "hp.dll"), data);
            File.WriteAllBytes(Path.Combine(folder, "drivers", "oem1", "empty.inf"), new byte[0]);
            return folder;
        }

        private PinTransferClient Offer(TimeSpan? lifetime = null, int driverBytes = 300000)
        {
            _host = new PinTransferHost(0, lifetime, false);
            var res = _host.Start(Package(driverBytes));
            Assert.True(res.Success, res.Message);
            return new PinTransferClient(_host.Port);
        }

        private OperationResult Receive(PinTransferClient client, string pin)
        {
            return client.ReceiveAsync("127.0.0.1", pin, Received, null, CancellationToken.None).Result;
        }

        private string WrongPin() { return _host.Pin == "000000" ? "000001" : "000000"; }

        private static void WaitFor(Func<bool> done)
        {
            Assert.True(SpinWait.SpinUntil(done, 10000), "Timed out.");
        }

        [Fact]
        public void RightPin_BringsEveryFile_AndWorksOnce()
        {
            var client = Offer();
            string pin = _host.Pin;
            byte[] sent = File.ReadAllBytes(Path.Combine(_folder, "out", "drivers", "oem1", "hp.dll"));
            Directory.CreateDirectory(Path.Combine(Received, "older"));

            var res = Receive(client, pin.Substring(0, 3) + " " + pin.Substring(3));

            Assert.True(res.Success, res.Message + " " + res.Details);
            Assert.Equal("máy in", File.ReadAllText(res.Details));
            string drivers = Path.Combine(Path.GetDirectoryName(res.Details), "drivers", "oem1");
            Assert.Equal(sent, File.ReadAllBytes(Path.Combine(drivers, "hp.dll")));
            Assert.True(File.Exists(Path.Combine(drivers, "empty.inf")));
            Assert.Single(Directory.GetDirectories(Received));
            WaitFor(() => _host.State == PinTransferState.Done && !Directory.Exists(Path.Combine(_folder, "out")));
            Assert.Null(_host.Pin);
            Assert.False(Receive(client, pin).Success);
        }

        [Fact]
        public void FiveWrongPins_CloseTheHost()
        {
            var client = Offer();
            string right = _host.Pin, wrong = WrongPin();
            for (int left = PinTransferHost.MaxWrongPins - 1; left > 0; left--) Assert.Contains("Còn " + left + " lần", Receive(client, wrong).Message);
            Assert.Contains("đã khóa", Receive(client, wrong).Message);
            WaitFor(() => _host.State == PinTransferState.Locked);
            Assert.False(Receive(client, right).Success);
            Assert.False(Directory.Exists(Received) && Directory.GetFileSystemEntries(Received).Any());
        }

        [Fact]
        public async Task ManyWrongPinsAtOnce_GetNoExtraTries()
        {
            var client = Offer();
            string wrong = WrongPin();
            await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => client.ReceiveAsync("127.0.0.1", wrong, Received, null, CancellationToken.None)));
            Assert.True(_host.WrongPins <= PinTransferHost.MaxWrongPins);
        }

        [Fact]
        public void PortScan_DoesNotCountAsATry()
        {
            var client = Offer();
            for (int i = 0; i < 12; i++) using (var scan = new TcpClient()) scan.Connect("127.0.0.1", _host.Port);
            Thread.Sleep(200);
            Assert.Equal(0, _host.WrongPins);
            Assert.True(Receive(client, _host.Pin).Success);
        }

        [Fact]
        public void Offer_Expires()
        {
            var client = Offer(TimeSpan.FromMilliseconds(100));
            string pin = _host.Pin;
            WaitFor(() => _host.State == PinTransferState.Expired);
            Assert.False(Receive(client, pin).Success);
        }

        [Fact]
        public async Task CancelledTransfer_KeepsNothing_AndThePinStillWorks()
        {
            var client = Offer(null, 30000000);
            string pin = _host.Pin;
            var cancel = new CancellationTokenSource();
            var res = await client.ReceiveAsync("127.0.0.1", pin, Received, percent => { if (percent >= 10) cancel.Cancel(); }, cancel.Token);
            Assert.False(res.Success);
            Assert.Empty(Directory.GetDirectories(Received));
            WaitFor(() => _host.State == PinTransferState.Waiting);
            Assert.True(Receive(client, pin).Success);
        }

        /// <summary>Stands between the two PCs and flips one bit of what the host sends.</summary>
        [Theory]
        [InlineData(5000)]   // In the files.
        [InlineData(300)]    // The proof of the host.
        public void ChangedBytes_AreRefused(int position)
        {
            Offer();
            var proxy = new TcpListener(System.Net.IPAddress.Loopback, 0);
            proxy.Start();
            var relay = Task.Run(() =>
            {
                using (var near = proxy.AcceptTcpClient())
                using (var far = new TcpClient("127.0.0.1", _host.Port))
                {
                    var up = Task.Run(() => { try { near.GetStream().CopyTo(far.GetStream()); } catch (IOException) { } });
                    var buffer = new byte[4096];
                    int seen = 0, read;
                    try
                    {
                        while ((read = far.GetStream().Read(buffer, 0, buffer.Length)) > 0)
                        {
                            if (position >= seen && position < seen + read) buffer[position - seen] ^= 1;
                            seen += read;
                            near.GetStream().Write(buffer, 0, read);
                        }
                    }
                    catch (IOException) { }
                }
            });
            var res = Receive(new PinTransferClient(((System.Net.IPEndPoint)proxy.LocalEndpoint).Port), _host.Pin);
            proxy.Stop();
            Assert.False(res.Success);
            Assert.False(Directory.Exists(Received) && Directory.GetFileSystemEntries(Received).Any());
        }

        [Theory]
        [InlineData("123 456", "123456")]
        [InlineData(" 012345 ", "012345")]
        [InlineData("12345", null)]
        [InlineData("12345a", null)]
        [InlineData(null, null)]
        public void CleanPin_TakesSixDigits(string typed, string expected)
        {
            Assert.Equal(expected, PinTransferClient.CleanPin(typed));
        }

        [Theory]
        [InlineData("notes.txt")]
        [InlineData("drivers/../../evil.inf")]
        [InlineData("../evil.nkprinter")]
        [InlineData("other/evil.dll")]
        [InlineData("drivers//evil.dll")]
        [InlineData("drivers/evil.dll:stream")]
        [InlineData("drivers\\evil.dll")]
        [InlineData("drivers/evil.dll.")]
        [InlineData("C:/evil.nkprinter")]
        public void Host_RefusesNamesThatLeaveTheFolder(string path)
        {
            var manifest = new PinTransferManifest { Files = { new PinTransferFile { Path = "HOST.nkprinter" }, new PinTransferFile { Path = path } } };
            Assert.NotNull(PinTransferProtocol.Problem(manifest));
        }
    }
}
