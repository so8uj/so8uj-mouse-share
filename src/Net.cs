using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace So8uj.MouseShare
{
    internal enum Msg : byte
    {
        Auth = 1, Welcome, Enter, Neighbors, Move, Button, Key, Release, Leave, Clipboard, Ping
    }

    internal static class Net
    {
        public const int TcpPort = 24821, UdpPort = 24822;
        public const int MaxPcs = 4;

        public static byte[] Pack(Msg type, Action<BinaryWriter> body)
        {
            MemoryStream ms = new MemoryStream();
            BinaryWriter w = new BinaryWriter(ms, Encoding.UTF8);
            w.Write((byte)type);
            if (body != null) body(w);
            w.Flush();
            return ms.ToArray();
        }

        public static byte[] JoinMoves(byte[] a, byte[] b)
        {
            int dx = BitConverter.ToInt32(a, 1) + BitConverter.ToInt32(b, 1);
            int dy = BitConverter.ToInt32(a, 5) + BitConverter.ToInt32(b, 5);
            return Pack(Msg.Move, delegate(BinaryWriter w) { w.Write(dx); w.Write(dy); });
        }

        public static BinaryReader Unpack(byte[] data, out Msg type)
        {
            BinaryReader r = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            type = (Msg)r.ReadByte();
            return r;
        }
    }

    /// <summary>
    /// Encrypted, authenticated message stream over TCP (AES-256-CBC + HMAC-SHA256).
    /// Keys come from the shared password plus fresh random numbers from both sides,
    /// with separate keys per direction and a sequence number against replay.
    /// </summary>
    internal sealed class Channel : IDisposable
    {
        private const int Iterations = 100000;
        private const int MaxFrame = 4 * 1024 * 1024;
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("SMS1");

        private readonly TcpClient tcp;
        private readonly NetworkStream stream;
        private byte[] sendEnc, sendMac, recvEnc, recvMac;
        private long sendSeq, recvSeq;
        private readonly RandomNumberGenerator rng = RandomNumberGenerator.Create();
        private readonly BlockingCollection<byte[]> queue = new BlockingCollection<byte[]>(4000);
        private Thread sender;
        private int closed;

        private Channel(TcpClient tcp)
        {
            this.tcp = tcp;
            tcp.NoDelay = true;
            stream = tcp.GetStream();
            stream.ReadTimeout = 6000;
            stream.WriteTimeout = 6000;
        }

        /// <summary>isMain = the side that accepted the connection.</summary>
        public static Channel Open(TcpClient tcp, string password, bool isMain)
        {
            Channel c = new Channel(tcp);
            try
            {
                byte[] mine = new byte[32];
                c.rng.GetBytes(mine);
                c.stream.Write(Magic, 0, 4);
                c.stream.Write(mine, 0, 32);
                byte[] magic = c.ReadExact(4);
                for (int i = 0; i < 4; i++)
                    if (magic[i] != Magic[i]) throw new IOException("Not a Mouse Share peer.");
                byte[] theirs = c.ReadExact(32);

                byte[] salt = new byte[64];
                Buffer.BlockCopy(isMain ? mine : theirs, 0, salt, 0, 32);
                Buffer.BlockCopy(isMain ? theirs : mine, 0, salt, 32, 32);
                byte[] master;
                using (Rfc2898DeriveBytes kdf = new Rfc2898DeriveBytes(
                    Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256))
                    master = kdf.GetBytes(32);

                byte[] mainEnc = Derive(master, "main-enc"), mainMac = Derive(master, "main-mac");
                byte[] otherEnc = Derive(master, "other-enc"), otherMac = Derive(master, "other-mac");
                c.sendEnc = isMain ? mainEnc : otherEnc;
                c.sendMac = isMain ? mainMac : otherMac;
                c.recvEnc = isMain ? otherEnc : mainEnc;
                c.recvMac = isMain ? otherMac : mainMac;

                c.sender = new Thread(c.SendLoop);
                c.sender.IsBackground = true;
                c.sender.Start();
                return c;
            }
            catch
            {
                c.Dispose();
                throw;
            }
        }

        private static byte[] Derive(byte[] key, string label)
        {
            using (HMACSHA256 h = new HMACSHA256(key))
                return h.ComputeHash(Encoding.ASCII.GetBytes(label));
        }

        /// <summary>Queues a message; never blocks the caller (safe inside input hooks).</summary>
        public void Send(byte[] plain)
        {
            if (closed != 0) return;
            try { if (!queue.TryAdd(plain)) Dispose(); }
            catch (InvalidOperationException) { }
        }

        private void SendLoop()
        {
            try
            {
                foreach (byte[] first in queue.GetConsumingEnumerable())
                {
                    // If Wi-Fi stalls, movements pile up. Join them so the cursor
                    // jumps to where the mouse is now instead of replaying the past.
                    byte[] plain = first, next;
                    while (IsMove(plain) && queue.TryTake(out next))
                    {
                        if (IsMove(next)) plain = Net.JoinMoves(plain, next);
                        else { Write(plain); plain = next; }
                    }
                    Write(plain);
                }
            }
            catch (Exception) { Dispose(); }
        }

        private static bool IsMove(byte[] m) { return m[0] == (byte)Msg.Move; }

        private void Write(byte[] plain)
        {
            byte[] frame = Seal(plain);
            stream.Write(frame, 0, frame.Length);
        }

        private byte[] Seal(byte[] plain)
        {
            byte[] iv = new byte[16];
            rng.GetBytes(iv);
            byte[] cipher;
            using (Aes aes = Aes.Create())
            using (ICryptoTransform t = aes.CreateEncryptor(sendEnc, iv))
                cipher = t.TransformFinalBlock(plain, 0, plain.Length);

            int bodyLen = 16 + cipher.Length + 32;
            byte[] frame = new byte[4 + bodyLen];
            Buffer.BlockCopy(BitConverter.GetBytes(bodyLen), 0, frame, 0, 4);
            Buffer.BlockCopy(iv, 0, frame, 4, 16);
            Buffer.BlockCopy(cipher, 0, frame, 20, cipher.Length);
            byte[] mac = Mac(sendMac, sendSeq++, frame, 4, 16 + cipher.Length);
            Buffer.BlockCopy(mac, 0, frame, 20 + cipher.Length, 32);
            return frame;
        }

        private static byte[] Mac(byte[] key, long seq, byte[] data, int offset, int count)
        {
            byte[] input = new byte[8 + count];
            Buffer.BlockCopy(BitConverter.GetBytes(seq), 0, input, 0, 8);
            Buffer.BlockCopy(data, offset, input, 8, count);
            using (HMACSHA256 h = new HMACSHA256(key))
                return h.ComputeHash(input);
        }

        /// <summary>Blocks until a message arrives. Throws on timeout, disconnect or bad password.</summary>
        public byte[] Receive(int maxLength = MaxFrame)
        {
            int len = BitConverter.ToInt32(ReadExact(4), 0);
            if (len < 64 || len > maxLength) throw new IOException("Bad message size.");
            byte[] body = ReadExact(len);
            byte[] mac = Mac(recvMac, recvSeq++, body, 0, len - 32);
            int diff = 0;
            for (int i = 0; i < 32; i++) diff |= mac[i] ^ body[len - 32 + i];
            if (diff != 0) throw new UnauthorizedAccessException("Wrong password.");
            byte[] iv = new byte[16];
            Buffer.BlockCopy(body, 0, iv, 0, 16);
            using (Aes aes = Aes.Create())
            using (ICryptoTransform t = aes.CreateDecryptor(recvEnc, iv))
                return t.TransformFinalBlock(body, 16, len - 48);
        }

        private byte[] ReadExact(int n)
        {
            byte[] b = new byte[n];
            int got = 0;
            while (got < n)
            {
                int r = stream.Read(b, got, n - got);
                if (r <= 0) throw new IOException("Disconnected.");
                got += r;
            }
            return b;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref closed, 1) != 0) return;
            queue.CompleteAdding();
            tcp.Close();
        }
    }

    /// <summary>Finds the Main PC on the local network with a UDP broadcast.</summary>
    internal static class Discovery
    {
        private static readonly byte[] Question = Encoding.ASCII.GetBytes("SMS1?");
        private static readonly byte[] Answer = Encoding.ASCII.GetBytes("SMS1!");

        public static UdpClient StartResponder()
        {
            UdpClient udp = new UdpClient(new IPEndPoint(IPAddress.Any, Net.UdpPort));
            Thread t = new Thread(delegate()
            {
                while (true)
                {
                    try
                    {
                        IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                        byte[] got = udp.Receive(ref from);
                        if (Encoding.ASCII.GetString(got) == "SMS1?") udp.Send(Answer, Answer.Length, from);
                    }
                    catch (ObjectDisposedException) { return; }
                    catch (SocketException) { if (udp.Client == null) return; }
                    catch (NullReferenceException) { return; }
                }
            });
            t.IsBackground = true;
            t.Start();
            return udp;
        }

        public static List<IPAddress> Find()
        {
            List<IPAddress> found = new List<IPAddress>();
            // One socket per local address so the broadcast leaves through Wi-Fi even
            // when virtual adapters (VPN, WSL, Hyper-V) are present.
            List<UdpClient> sockets = new List<UdpClient>();
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (UnicastIPAddressInformation a in nic.GetIPProperties().UnicastAddresses)
                {
                    if (a.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    try
                    {
                        UdpClient u = new UdpClient(new IPEndPoint(a.Address, 0));
                        u.EnableBroadcast = true;
                        u.Send(Question, Question.Length, new IPEndPoint(IPAddress.Broadcast, Net.UdpPort));
                        sockets.Add(u);
                    }
                    catch (SocketException) { }
                }
            }
            DateTime until = DateTime.UtcNow.AddMilliseconds(1200);
            while (DateTime.UtcNow < until)
            {
                foreach (UdpClient u in sockets)
                {
                    try
                    {
                        while (u.Available > 0)
                        {
                            IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                            byte[] got = u.Receive(ref from);
                            if (Encoding.ASCII.GetString(got) == "SMS1!" && !found.Contains(from.Address))
                                found.Add(from.Address);
                        }
                    }
                    catch (SocketException) { }
                }
                Thread.Sleep(30);
            }
            foreach (UdpClient u in sockets) u.Close();
            return found;
        }
    }
}
