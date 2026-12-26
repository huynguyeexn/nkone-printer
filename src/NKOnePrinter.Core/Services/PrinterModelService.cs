using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace NKOnePrinter.Core.Services
{
    /// <summary>
    /// Asks a printer with an address of its own for its model name, over SNMP and then over IPP.
    /// Never sends anything to port 9100: receipt and label printers would print the question.
    /// </summary>
    public class PrinterModelService
    {
        private const string DeviceTypeOid = "1.3.6.1.2.1.25.3.2.1.2.1";
        private const string DeviceDescriptionOid = "1.3.6.1.2.1.25.3.2.1.3.1";
        private const string DeviceIdOid = "1.3.6.1.4.1.2699.1.2.1.2.1.1.3.1";
        private const string PrinterDeviceType = "1.3.6.1.2.1.25.3.1.5";
        private const int SnmpWaitMs = 700;
        private const int SnmpAttempts = 2;

        private readonly int _snmpPort;
        private readonly int _ippPort;

        public PrinterModelService(int snmpPort = 161, int ippPort = 631)
        {
            _snmpPort = snmpPort;
            _ippPort = ippPort;
        }

        /// <summary>The model name, or null when the printer does not tell.</summary>
        public async Task<string> GetModelAsync(string ip)
        {
            return await TryAskAsync(AskSnmpAsync, ip).ConfigureAwait(false) ?? await TryAskAsync(AskIppAsync, ip).ConfigureAwait(false);
        }

        /// <summary>The name is only an extra: whatever goes wrong here must not hide the printer from the scan.</summary>
        private static async Task<string> TryAskAsync(Func<string, Task<string>> ask, string ip)
        {
            try
            {
                return await ask(ip).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                AppLogBus.Emit("TÊN MÁY IN", ip + ": " + ex.Message);
                return null;
            }
        }

        private async Task<string> AskSnmpAsync(string ip)
        {
            // One question per packet: SNMP v1 rejects the whole packet when one of its answers is missing.
            string[] oids = { DeviceTypeOid, DeviceDescriptionOid, DeviceIdOid };
            var answers = new Dictionary<int, string>();
            try
            {
                using (var udp = new UdpClient(AddressFamily.InterNetwork))
                {
                    udp.Connect(IPAddress.Parse(ip), _snmpPort);
                    var receive = udp.ReceiveAsync();
                    receive.IgnoreError();
                    for (int attempt = 0; attempt < SnmpAttempts && answers.Count < oids.Length; attempt++)
                    {
                        for (int id = 0; id < oids.Length; id++)
                        {
                            if (answers.ContainsKey(id)) continue;
                            byte[] question = SnmpMessage.BuildGet(oids[id], id);
                            await udp.SendAsync(question, question.Length).ConfigureAwait(false);
                        }

                        var timeout = Task.Delay(SnmpWaitMs);
                        while (answers.Count < oids.Length && await Task.WhenAny(receive, timeout).ConfigureAwait(false) == receive)
                        {
                            int id;
                            string value;
                            if (SnmpMessage.TryReadResponse((await receive.ConfigureAwait(false)).Buffer, out id, out value)) answers[id] = value;
                            receive = udp.ReceiveAsync();
                            receive.IgnoreError();
                        }
                    }
                }
            }
            catch (SocketException)
            {
                // Nothing listens there. What was answered before still counts.
            }

            string type, description, deviceId;
            answers.TryGetValue(0, out type);
            answers.TryGetValue(1, out description);
            answers.TryGetValue(2, out deviceId);
            // On a computer the first device is its processor, not a printer.
            return (type == PrinterDeviceType ? Clean(description) : null) ?? ModelFromDeviceId(deviceId);
        }

        private async Task<string> AskIppAsync(string ip)
        {
            if (!await LanDiscoveryService.ProbeTcpAsync(ip, _ippPort, 350).ConfigureAwait(false)) return null;
            using (var handler = new HttpClientHandler { UseProxy = false })
            using (var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2), MaxResponseContentBufferSize = 1 << 20 })
            {
                http.DefaultRequestHeaders.ExpectContinue = false;
                var content = new ByteArrayContent(BuildIppRequest("ipp://" + ip + ":" + _ippPort + "/ipp/print"));
                content.Headers.ContentType = new MediaTypeHeaderValue("application/ipp");
                using (var response = await http.PostAsync("http://" + ip + ":" + _ippPort + "/ipp/print", content).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode) return null;
                    return ModelFromIppResponse(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
                }
            }
        }

        /// <summary>Reads maker and model from an IEEE 1284 text such as "MFG:Brother;CMD:PJL;MDL:HL-L2350DW series;".</summary>
        public static string ModelFromDeviceId(string deviceId)
        {
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string field in (deviceId ?? string.Empty).Split(';'))
            {
                int colon = field.IndexOf(':');
                if (colon > 0) fields[field.Substring(0, colon).Trim()] = field.Substring(colon + 1).Trim();
            }

            string maker, model;
            if (!fields.TryGetValue("MDL", out model)) fields.TryGetValue("MODEL", out model);
            if (!fields.TryGetValue("MFG", out maker)) fields.TryGetValue("MANUFACTURER", out maker);
            model = Clean(model);
            maker = Clean(maker);
            if (model == null || maker == null || model.StartsWith(maker, StringComparison.OrdinalIgnoreCase)) return model;
            return maker + " " + model;
        }

        private static byte[] BuildIppRequest(string printerUri)
        {
            var body = new List<byte> { 1, 1, 0, 0x0B, 0, 0, 0, 1, 1 }; // IPP 1.1, Get-Printer-Attributes, request 1, operation attributes
            AddIppAttribute(body, 0x47, "attributes-charset", "utf-8");
            AddIppAttribute(body, 0x48, "attributes-natural-language", "en");
            AddIppAttribute(body, 0x45, "printer-uri", printerUri);
            AddIppAttribute(body, 0x44, "requested-attributes", "printer-make-and-model");
            body.Add(3); // End
            return body.ToArray();
        }

        private static void AddIppAttribute(List<byte> body, byte tag, string name, string value)
        {
            body.Add(tag);
            foreach (string text in new[] { name, value })
            {
                body.Add((byte)(text.Length >> 8));
                body.Add((byte)text.Length);
                body.AddRange(Encoding.ASCII.GetBytes(text));
            }
        }

        public static string ModelFromIppResponse(byte[] response)
        {
            int position = 8; // Version, status and request number
            while (position < response.Length)
            {
                byte tag = response[position++];
                if (tag == 3) break;
                if (tag < 0x10) continue; // Start of a group
                string name = ReadIppText(response, ref position);
                string value = name == null ? null : ReadIppText(response, ref position);
                if (value == null) break;
                if (name == "printer-make-and-model") return Clean(value);
            }
            return null;
        }

        private static string ReadIppText(byte[] data, ref int position)
        {
            if (position + 2 > data.Length) return null;
            int length = data[position] << 8 | data[position + 1];
            position += 2;
            if (position + length > data.Length) return null;
            string text = Encoding.UTF8.GetString(data, position, length);
            position += length;
            return text;
        }

        private static string Clean(string text)
        {
            if (text == null) return null;
            string clean = string.Join(" ", new string(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray())
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            return clean.Length == 0 ? null : clean;
        }
    }

    /// <summary>The little of SNMP v1 that is needed to read one value.</summary>
    public static class SnmpMessage
    {
        private const byte IntegerTag = 0x02, TextTag = 0x04, NullTag = 0x05, OidTag = 0x06, SequenceTag = 0x30, GetTag = 0xA0, ResponseTag = 0xA2;

        public static byte[] BuildGet(string oid, int requestId)
        {
            byte[] variable = Wrap(SequenceTag, Wrap(OidTag, EncodeOid(oid)), Wrap(NullTag));
            byte[] get = Wrap(GetTag, Wrap(IntegerTag, new[] { (byte)requestId }), Wrap(IntegerTag, new byte[] { 0 }), Wrap(IntegerTag, new byte[] { 0 }),
                Wrap(SequenceTag, variable));
            return Wrap(SequenceTag, Wrap(IntegerTag, new byte[] { 0 }), Wrap(TextTag, Encoding.ASCII.GetBytes("public")), get);
        }

        /// <summary>False when the packet is not an answer. The value is null when the device does not have it.</summary>
        public static bool TryReadResponse(byte[] packet, out int requestId, out string value)
        {
            requestId = 0;
            value = null;
            try
            {
                var message = new Reader(packet).Enter(SequenceTag);
                message.Read(IntegerTag);
                message.Read(TextTag);
                var response = message.Enter(ResponseTag);
                requestId = response.Read(IntegerTag).Aggregate(0, (sum, b) => sum << 8 | b);
                bool failed = response.Read(IntegerTag).Any(b => b != 0);
                response.Read(IntegerTag);
                if (failed) return true;

                var variable = response.Enter(SequenceTag).Enter(SequenceTag);
                variable.Read(OidTag);
                byte tag;
                byte[] content = variable.ReadAny(out tag);
                if (tag == TextTag) value = Encoding.UTF8.GetString(content);
                else if (tag == OidTag) value = DecodeOid(content);
                return true;
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }

        private static byte[] Wrap(byte tag, params byte[][] parts)
        {
            byte[] content = parts.SelectMany(p => p).ToArray(); // Always shorter than 128 bytes here, so the length fits in one byte.
            return new[] { tag, (byte)content.Length }.Concat(content).ToArray();
        }

        private static byte[] EncodeOid(string oid)
        {
            int[] numbers = oid.Split('.').Select(int.Parse).ToArray();
            var bytes = new List<byte> { (byte)(numbers[0] * 40 + numbers[1]) };
            foreach (int number in numbers.Skip(2))
            {
                int shift = 28;
                while (shift > 0 && number >> shift == 0) shift -= 7;
                for (; shift > 0; shift -= 7) bytes.Add((byte)(number >> shift & 0x7F | 0x80));
                bytes.Add((byte)(number & 0x7F));
            }
            return bytes.ToArray();
        }

        private static string DecodeOid(byte[] bytes)
        {
            if (bytes.Length == 0) return string.Empty;
            var numbers = new List<long> { bytes[0] / 40, bytes[0] % 40 };
            long number = 0;
            foreach (byte b in bytes.Skip(1))
            {
                number = number << 7 | (long)(b & 0x7F);
                if ((b & 0x80) != 0) continue;
                numbers.Add(number);
                number = 0;
            }
            return string.Join(".", numbers);
        }

        private class Reader
        {
            private readonly byte[] _data;
            private int _position;

            public Reader(byte[] data)
            {
                _data = data;
            }

            public Reader Enter(byte tag)
            {
                return new Reader(Read(tag));
            }

            public byte[] Read(byte expectedTag)
            {
                byte tag;
                byte[] content = ReadAny(out tag);
                if (tag != expectedTag) throw new InvalidDataException();
                return content;
            }

            public byte[] ReadAny(out byte tag)
            {
                tag = Next();
                int length = Next();
                if (length > 0x80)
                {
                    int count = length & 0x7F;
                    if (count > 3) throw new InvalidDataException();
                    length = 0;
                    while (count-- > 0) length = length << 8 | Next();
                }
                if (length > _data.Length - _position) throw new InvalidDataException();
                var content = new byte[length];
                Array.Copy(_data, _position, content, 0, length);
                _position += length;
                return content;
            }

            private byte Next()
            {
                if (_position >= _data.Length) throw new InvalidDataException();
                return _data[_position++];
            }
        }
    }
}
