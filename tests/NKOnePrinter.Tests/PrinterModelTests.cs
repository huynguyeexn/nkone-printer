using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Services;
using Xunit;

namespace NKOnePrinter.Tests
{
    public class PrinterModelTests
    {
        [Theory]
        [InlineData("MFG:Brother;CMD:PJL,PCL;MDL:HL-L2350DW series;CLS:PRINTER;", "Brother HL-L2350DW series")]
        [InlineData("MANUFACTURER:HP;MODEL:HP LaserJet Pro MFP M125nw;", "HP LaserJet Pro MFP M125nw")]
        [InlineData("MDL:XP-80C\0;", "XP-80C")]
        [InlineData("MFG:Brother;", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void ModelFromDeviceId_JoinsMakerAndModel(string deviceId, string expected)
        {
            Assert.Equal(expected, PrinterModelService.ModelFromDeviceId(deviceId));
        }

        [Fact]
        public void SnmpGet_IsEncodedAsTheStandardSays()
        {
            byte[] expected =
            {
                0x30, 0x29, 0x02, 0x01, 0x00, 0x04, 0x06, 0x70, 0x75, 0x62, 0x6C, 0x69, 0x63,
                0xA0, 0x1C, 0x02, 0x01, 0x02, 0x02, 0x01, 0x00, 0x02, 0x01, 0x00,
                0x30, 0x11, 0x30, 0x0F, 0x06, 0x0B, 0x2B, 0x06, 0x01, 0x04, 0x01, 0x95, 0x0B, 0x01, 0x02, 0x01, 0x03, 0x05, 0x00
            };
            Assert.Equal(expected, SnmpMessage.BuildGet("1.3.6.1.4.1.2699.1.2.1.3", 2));
        }

        [Fact]
        public void SnmpResponse_CutShortAnywhere_IsRefused()
        {
            byte[] response = Answer(SnmpMessage.BuildGet("1.3.6.1.2.1.25.3.2.1.3.1", 1), "HP LaserJet");
            int id;
            string value;
            Assert.True(SnmpMessage.TryReadResponse(response, out id, out value));
            Assert.Equal(1, id);
            Assert.Equal("HP LaserJet", value);
            for (int length = 0; length < response.Length; length++)
                Assert.False(SnmpMessage.TryReadResponse(response.Take(length).ToArray(), out id, out value));
        }

        [Fact]
        public void IppResponse_GivesTheModel_AndSurvivesBrokenData()
        {
            var response = new List<byte> { 1, 1, 0, 0, 0, 0, 0, 1, 1 };
            AddIpp(response, 0x47, "attributes-charset", "utf-8");
            response.Add(4);
            AddIpp(response, 0x41, "printer-make-and-model", "Canon LBP6230dn");
            response.Add(3);
            Assert.Equal("Canon LBP6230dn", PrinterModelService.ModelFromIppResponse(response.ToArray()));
            Assert.Null(PrinterModelService.ModelFromIppResponse(response.Take(50).ToArray()));
            Assert.Null(PrinterModelService.ModelFromIppResponse(new byte[0]));
        }

        [Fact]
        public async Task GetModel_ReadsTheDeviceId_WhenTheFirstDeviceIsNotAPrinter()
        {
            using (var printer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            {
                var serving = Task.Run(async () =>
                {
                    for (int i = 0; i < 3; i++)
                    {
                        var question = await printer.ReceiveAsync();
                        byte[] answer = Answer(question.Buffer, "MFG:Xprinter;MDL:XP-80;");
                        await printer.SendAsync(answer, answer.Length, question.RemoteEndPoint);
                    }
                });
                int port = ((IPEndPoint)printer.Client.LocalEndPoint).Port;
                Assert.Equal("Xprinter XP-80", await new PrinterModelService(port, 1).GetModelAsync("127.0.0.1"));
                await serving;
            }
        }

        [Fact]
        public async Task GetModel_IsNull_WhenNothingAnswers()
        {
            using (var silent = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            {
                int port = ((IPEndPoint)silent.Client.LocalEndPoint).Port;
                Assert.Null(await new PrinterModelService(port, 1).GetModelAsync("127.0.0.1"));
            }
        }

        [Fact]
        public void Row_ShowsTheModel_AndMarksThisComputer()
        {
            var printer = new LanDiscoveredDevice { IpAddress = "192.168.5.231", HostName = "BRW405BD8CF43C2", SharedPrintersSummary = "RAW" };
            Assert.Equal("BRW405BD8CF43C2", printer.DisplayName);
            Assert.Equal("RAW", printer.DisplayDetail);
            printer.PrinterModel = "Brother HL-L2350DW series";
            Assert.Equal("Brother HL-L2350DW series", printer.DisplayName);
            Assert.Equal("BRW405BD8CF43C2 · RAW", printer.DisplayDetail);

            var own = new LanDiscoveredDevice { IpAddress = "192.168.5.126", HostName = "KETOAN", IsThisComputer = true };
            Assert.Equal("KETOAN (máy hiện tại)", own.DisplayName);
        }

        [Theory]
        [InlineData(@"\\192.168.5.126\Canon LBP2900", "Canon", true, "Canon")]
        [InlineData(@"\\192.168.5.126\Canon LBP2900", "Canon", false, "Canon LBP2900")]
        [InlineData(@"\\192.168.5.126\OneNote (Desktop)", "", false, "OneNote (Desktop)")]
        [InlineData("XP-80", "", false, "XP-80")]
        public void PrinterName_LeavesOutTheComputer(string name, string share, bool isShared, string expected)
        {
            Assert.Equal(expected, LanDiscoveryService.PrinterNameOf(new PrinterInfoModel { Name = name, ShareName = share, IsShared = isShared }));
        }

        [Fact]
        public void Row_NamesPrintersThatAreNotShared()
        {
            Assert.Null(new LanDiscoveredDevice { NotSharedPrintersSummary = "" }.DisplayNotShared);
            Assert.Equal("Chưa share: OneNote", new LanDiscoveredDevice { NotSharedPrintersSummary = "OneNote" }.DisplayNotShared);
        }

        /// <summary>Turns a question into its answer: same packet, with a text in place of the empty value.</summary>
        private static byte[] Answer(byte[] question, string text)
        {
            byte[] value = Encoding.ASCII.GetBytes(text);
            byte[] answer = question.Take(question.Length - 2).Concat(new byte[] { 4, (byte)value.Length }).Concat(value).ToArray();
            int get = 13;
            answer[get] = 0xA2;
            foreach (int lengthAt in new[] { 1, get + 1, get + 12, get + 14 }) answer[lengthAt] += (byte)value.Length;
            return answer;
        }

        private static void AddIpp(List<byte> body, byte tag, string name, string value)
        {
            body.Add(tag);
            foreach (string text in new[] { name, value })
            {
                body.Add(0);
                body.Add((byte)text.Length);
                body.AddRange(Encoding.ASCII.GetBytes(text));
            }
        }
    }
}
