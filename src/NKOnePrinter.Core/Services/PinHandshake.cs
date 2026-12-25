using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace NKOnePrinter.Core.Services
{
    /// <summary>
    /// The arithmetic of SRP-6a (RFC 5054, 2048-bit group, SHA-256). Two PCs that know the same short PIN get the same strong
    /// key. The PIN never travels, and whoever listens in cannot try all million PINs afterwards: each guess costs one try
    /// against the host, which stops after a few.
    /// </summary>
    internal static class PinHandshake
    {
        public const int NumberBytes = 256;
        public const int SaltBytes = 16;
        public const int ProofBytes = 32;
        private const string Identity = "NKOnePrinterDoctor";

        private static readonly BigInteger N = Number(FromHex(
            "AC6BDB41324A9A9BF166DE5E1389582FAF72B6651987EE07FC3192943DB56050A37329CBB4A099ED8193E0757767A13DD52312AB4B03310DCD7F48A9DA04FD50" +
            "E8083969EDB767B0CF6095179A163AB3661A05FBD5FAAAE82918A9962F0B93B855F97993EC975EEAA80D740ADBF4FF747359D041D5C33EA71D281E446B14773B" +
            "CA97B43A23FB801676BD207A436C6481F1D2B9078717461A5B9D32E688F87748544523B524B0D57D5EA77A2775D2ECFA032CFBDBF52FB3786160279004E57AE6" +
            "AF874E7303CE53299CCC041C7BC308D82A5698F3A8D0C38271AE35F8E9DBFBB694B5C803D89F7AE435DE236D525F54759B65E372FCD68EF20FA7111F9E4AFF73"));
        private static readonly BigInteger G = 2;
        private static readonly BigInteger K = Number(Hash(Bytes(N), Bytes(G)));

        /// <summary>The host's half. One instance serves one connection.</summary>
        public class Host
        {
            private readonly BigInteger _secret = Number(RandomBytes(32));
            private readonly BigInteger _verifier;

            public Host(string pin)
            {
                Salt = RandomBytes(SaltBytes);
                _verifier = BigInteger.ModPow(G, PinNumber(Salt, pin), N);
                Public = Bytes((K * _verifier + BigInteger.ModPow(G, _secret, N)) % N);
            }

            public byte[] Salt { get; private set; }
            public byte[] Public { get; private set; }

            public PinKeys Finish(byte[] clientPublic)
            {
                BigInteger a = CheckedPublic(clientPublic);
                BigInteger shared = BigInteger.ModPow(a * BigInteger.ModPow(_verifier, Scramble(clientPublic, Public), N) % N, _secret, N);
                return new PinKeys(shared, Salt, clientPublic, Public);
            }
        }

        /// <summary>The client's half.</summary>
        public class Client
        {
            private readonly BigInteger _secret = Number(RandomBytes(32));

            public Client()
            {
                Public = Bytes(BigInteger.ModPow(G, _secret, N));
            }

            public byte[] Public { get; private set; }

            public PinKeys Finish(string pin, byte[] salt, byte[] hostPublic)
            {
                BigInteger b = CheckedPublic(hostPublic);
                BigInteger x = PinNumber(salt, pin);
                BigInteger start = (b - K * BigInteger.ModPow(G, x, N) % N + N) % N;
                BigInteger shared = BigInteger.ModPow(start, _secret + Scramble(Public, hostPublic) * x, N);
                return new PinKeys(shared, salt, Public, hostPublic);
            }
        }

        public static string NewPin()
        {
            uint value;
            do { value = BitConverter.ToUInt32(RandomBytes(4), 0); }
            while (value >= 4294000000); // Keeps every PIN equally likely.
            return (value % 1000000).ToString("D6");
        }

        public static byte[] RandomBytes(int count)
        {
            var data = new byte[count];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(data);
            return data;
        }

        public static byte[] Hash(params byte[][] parts)
        {
            using (var sha = SHA256.Create()) return sha.ComputeHash(parts.SelectMany(p => p).ToArray());
        }

        public static byte[] Bytes(BigInteger number)
        {
            byte[] little = number.ToByteArray();
            var big = new byte[NumberBytes];
            for (int i = 0; i < little.Length && i < big.Length; i++) big[big.Length - 1 - i] = little[i];
            return big;
        }

        private static BigInteger Number(byte[] big)
        {
            return new BigInteger(big.Reverse().Concat(new byte[] { 0 }).ToArray()); // The zero keeps it positive.
        }

        private static BigInteger PinNumber(byte[] salt, string pin)
        {
            return Number(Hash(salt, Hash(Encoding.UTF8.GetBytes(Identity + ":" + pin))));
        }

        private static BigInteger Scramble(byte[] clientPublic, byte[] hostPublic)
        {
            BigInteger u = Number(Hash(clientPublic, hostPublic));
            if (u.IsZero) throw new InvalidDataException("Bad key exchange.");
            return u;
        }

        /// <summary>Zero would make the key the same for every PIN.</summary>
        private static BigInteger CheckedPublic(byte[] data)
        {
            BigInteger number = Number(data);
            if ((number % N).IsZero) throw new InvalidDataException("Bad key exchange.");
            return number;
        }

        private static byte[] FromHex(string hex)
        {
            return Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray();
        }
    }

    /// <summary>What both PCs derive from the shared number: a proof for each side, and separate keys for each direction.</summary>
    internal class PinKeys
    {
        private readonly byte[] _key;
        private readonly byte[] _transcript;

        public PinKeys(BigInteger shared, byte[] salt, byte[] clientPublic, byte[] hostPublic)
        {
            _key = PinHandshake.Hash(PinHandshake.Bytes(shared));
            _transcript = PinHandshake.Hash(salt, clientPublic, hostPublic);
        }

        public byte[] ClientProof { get { return Derive("client proof"); } }
        public byte[] HostProof { get { return Derive("host proof"); } }

        public byte[] Derive(string purpose)
        {
            using (var hmac = new HMACSHA256(_key)) return hmac.ComputeHash(Encoding.ASCII.GetBytes(purpose).Concat(_transcript).ToArray());
        }

        public static bool Same(byte[] a, byte[] b)
        {
            int difference = a.Length ^ b.Length;
            for (int i = 0; i < a.Length && i < b.Length; i++) difference |= a[i] ^ b[i];
            return difference == 0;
        }
    }

    /// <summary>Encrypted records over a stream. A record that was changed, dropped, repeated or reordered is refused.</summary>
    internal class SecureChannel : IDisposable
    {
        public const int MaxRecord = 64 * 1024;
        private const int IvBytes = 16;
        private const int MacBytes = 32;

        private readonly Stream _stream;
        private readonly Aes _sendAes, _receiveAes;
        private readonly HMACSHA256 _sendMac, _receiveMac;
        private long _sent, _received;

        public SecureChannel(Stream stream, PinKeys keys, bool isHost)
        {
            _stream = stream;
            string send = isHost ? "host" : "client", receive = isHost ? "client" : "host";
            _sendAes = NewAes(keys.Derive(send + " encryption"));
            _receiveAes = NewAes(keys.Derive(receive + " encryption"));
            _sendMac = new HMACSHA256(keys.Derive(send + " integrity"));
            _receiveMac = new HMACSHA256(keys.Derive(receive + " integrity"));
        }

        private static Aes NewAes(byte[] key)
        {
            var aes = Aes.Create();
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = key;
            return aes;
        }

        public void Send(byte[] data, int count)
        {
            byte[] iv = PinHandshake.RandomBytes(IvBytes);
            byte[] cipher;
            using (var encryptor = _sendAes.CreateEncryptor(_sendAes.Key, iv)) cipher = encryptor.TransformFinalBlock(data, 0, count);
            byte[] body = iv.Concat(cipher).ToArray();
            byte[] mac = Mac(_sendMac, _sent++, body);
            _stream.Write(BitConverter.GetBytes(body.Length), 0, 4);
            _stream.Write(body, 0, body.Length);
            _stream.Write(mac, 0, mac.Length);
        }

        public byte[] Receive()
        {
            int length = BitConverter.ToInt32(ReadExactly(_stream, 4), 0);
            if (length < IvBytes * 2 || length > MaxRecord + IvBytes * 2 || length % IvBytes != 0) throw new InvalidDataException("Bad record.");
            byte[] body = ReadExactly(_stream, length);
            // Check before decrypting, so that nothing unproven is ever processed.
            if (!PinKeys.Same(Mac(_receiveMac, _received++, body), ReadExactly(_stream, MacBytes))) throw new InvalidDataException("Bad record.");
            using (var decryptor = _receiveAes.CreateDecryptor(_receiveAes.Key, body.Take(IvBytes).ToArray()))
                return decryptor.TransformFinalBlock(body, IvBytes, length - IvBytes);
        }

        private static byte[] Mac(HMACSHA256 hmac, long number, byte[] body)
        {
            hmac.Initialize();
            byte[] counter = BitConverter.GetBytes(number);
            hmac.TransformBlock(counter, 0, counter.Length, null, 0);
            hmac.TransformFinalBlock(body, 0, body.Length);
            return hmac.Hash;
        }

        public static byte[] ReadExactly(Stream stream, int count)
        {
            var data = new byte[count];
            int done = 0;
            while (done < count)
            {
                int read = stream.Read(data, done, count - done);
                if (read <= 0) throw new EndOfStreamException();
                done += read;
            }
            return data;
        }

        public void Dispose()
        {
            _sendAes.Dispose();
            _receiveAes.Dispose();
            _sendMac.Dispose();
            _receiveMac.Dispose();
        }
    }
}
