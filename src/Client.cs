using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace So8uj.MouseShare
{
    /// <summary>Runs on the other PCs: connects to the Main PC and replays its input.</summary>
    internal sealed class Client : IDisposable
    {
        private readonly IDesktop desktop;
        private readonly string password, address, name;
        private readonly int port;
        private readonly Dictionary<int, KeyValuePair<int, bool>> keys = new Dictionary<int, KeyValuePair<int, bool>>();
        private readonly HashSet<uint> buttons = new HashSet<uint>();   // "down" flags currently held
        private bool active, hasLeft, hasRight;
        private Channel channel;
        private bool wasUp;
        private string described;
        private volatile bool stopped;

        public event Action<string> Log;
        public event Action<bool> Connected;
        /// <summary>The address that worked, to try again if the search finds nothing.</summary>
        public event Action<string> Found;
        public string LastAddress;

        /// <param name="address">Main PC's IP or name; empty = find it automatically.</param>
        public Client(IDesktop desktop, string password, string address, string name, int port = Net.TcpPort)
        {
            this.desktop = desktop;
            this.password = password;
            this.address = (address ?? "").Trim();
            this.name = name;
            this.port = port;
        }

        public void Start()
        {
            Thread t = new Thread(Run);
            t.IsBackground = true;
            t.Start();
        }

        private void Run()
        {
            string last = null;
            while (!stopped)
            {
                string problem = "Looking for the Main PC...";
                try
                {
                    List<string> hosts = new List<string>();
                    if (address.Length > 0) hosts.Add(address);
                    else
                    {
                        foreach (IPAddress ip in Discovery.Find()) hosts.Add(ip.ToString());
                        // Some routers drop the search broadcast.
                        if (hosts.Count == 0 && !string.IsNullOrEmpty(LastAddress)) hosts.Add(LastAddress);
                        if (hosts.Count == 0)
                            problem = "No Main PC found. On that PC: choose Main PC, press Start and allow the firewall.";
                    }

                    foreach (string h in hosts)
                    {
                        if (stopped) return;
                        wasUp = false;
                        try { Session(h); }
                        catch (UnauthorizedAccessException) { problem = "Wrong password for " + h + "."; }
                        catch (SocketException) { problem = "Cannot reach " + h + ". Is it started, and allowed in the firewall?"; }
                        catch (IOException e)
                        {
                            problem = wasUp
                                ? "Connection lost (" + e.Message.TrimEnd('.') + "). Reconnecting..."
                                : "Connection to " + h + " closed. Check the password on both PCs.";
                        }
                        if (wasUp) last = null;
                    }
                }
                catch (Exception e) { problem = e.Message; }
                if (!stopped && problem != last) { Say(problem); last = problem; }
                Thread.Sleep(1500);
            }
        }

        private void Session(string host)
        {
            TcpClient tcp = new TcpClient();
            Channel ch = null;
            bool up = false;
            try
            {
                IAsyncResult ar = tcp.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(3000)) throw new SocketException((int)SocketError.TimedOut);
                tcp.EndConnect(ar);
                ch = Channel.Open(tcp, password, false);
                channel = ch;
                ch.Send(Net.Pack(Msg.Auth, delegate(BinaryWriter w)
                {
                    w.Write(name);
                    w.Write(System.Windows.Forms.Application.ProductVersion);
                }));

                while (!stopped)
                {
                    Msg type;
                    BinaryReader r = Net.Unpack(ch.Receive(), out type);
                    if (type == Msg.Welcome)
                    {
                        up = wasUp = true;
                        LastAddress = host;
                        Say("Connected to " + host + ".");
                        desktop.Linked(true);
                        described = null;
                        Diagnose();
                        Raise(true);
                        Action<string> found = Found;
                        if (found != null) found(host);
                    }
                    else Handle(ch, type, r);
                }
            }
            finally
            {
                ReleaseAll();
                active = false;
                desktop.ForcePointer(false);
                desktop.Linked(false);
                if (ch != null) ch.Dispose();
                tcp.Close();
                if (up) Raise(false);
            }
        }

        private void Handle(Channel ch, Msg type, BinaryReader r)
        {
            switch (type)
            {
                case Msg.Ping:
                    // Answer the heartbeat, otherwise the Main PC thinks we are gone.
                    ch.Send(Net.Pack(Msg.Ping, null));
                    Diagnose();
                    break;
                case Msg.Neighbors:
                    hasLeft = r.ReadBoolean();
                    hasRight = r.ReadBoolean();
                    break;
                case Msg.Enter:
                {
                    int side = r.ReadInt32();
                    double y = r.ReadDouble();
                    Rectangle s = desktop.Screen;
                    active = true;
                    desktop.ForcePointer(true);   // before moving, so the pointer appears
                    Diagnose();
                    desktop.MoveMouse(side > 0 ? s.Left + 2 : s.Right - 3, s.Top + (int)(y * (s.Height - 1)));
                    break;
                }
                case Msg.Move:
                    if (active) Move(ch, r.ReadInt32(), r.ReadInt32());
                    break;
                case Msg.Button:
                {
                    if (!active) break;
                    uint flags = r.ReadUInt32();
                    int data = r.ReadInt32();
                    Track(flags, data);
                    desktop.Mouse(flags, data);
                    break;
                }
                case Msg.Key:
                {
                    if (!active) break;
                    int vk = r.ReadInt32(), scan = r.ReadInt32();
                    bool extended = r.ReadBoolean(), down = r.ReadBoolean();
                    if (down) keys[vk] = new KeyValuePair<int, bool>(scan, extended);
                    else keys.Remove(vk);
                    desktop.Key(vk, scan, extended, down);
                    break;
                }
                case Msg.Release:
                    ReleaseAll();
                    if (active) SendClipboard(ch);
                    active = false;
                    desktop.ForcePointer(false);
                    break;
                case Msg.Clipboard:
                    desktop.SetClipboard(r.ReadString());
                    break;
            }
        }

        private void Move(Channel ch, int dx, int dy)
        {
            Rectangle s = desktop.Screen;
            Point p = desktop.Cursor;
            int x = p.X + dx, y = p.Y + dy;
            int side = x < s.Left ? -1 : x >= s.Right ? 1 : 0;
            bool canLeave = buttons.Count == 0 && (side < 0 ? hasLeft : side > 0 && hasRight);
            y = Math.Max(s.Top, Math.Min(s.Bottom - 1, y));
            if (canLeave)
            {
                double ratio = (y - s.Top) / (double)Math.Max(1, s.Height - 1);
                // The Main PC answers with Release, which also sends the clipboard back.
                ch.Send(Net.Pack(Msg.Leave, delegate(BinaryWriter w) { w.Write(side); w.Write(ratio); }));
                return;
            }
            desktop.MoveMouse(Math.Max(s.Left, Math.Min(s.Right - 1, x)), y);
        }

        private void SendClipboard(Channel ch)
        {
            string text = desktop.GetClipboard();
            if (text != null) ch.Send(Net.Pack(Msg.Clipboard, delegate(BinaryWriter w) { w.Write(text); }));
        }

        private void Track(uint flags, int data)
        {
            // XButtons share one flag, so the button number is kept in the high bits.
            uint x = (uint)data << 16;
            if (flags == Native.MOUSEEVENTF_LEFTDOWN || flags == Native.MOUSEEVENTF_RIGHTDOWN ||
                flags == Native.MOUSEEVENTF_MIDDLEDOWN) buttons.Add(flags);
            else if (flags == Native.MOUSEEVENTF_XDOWN) buttons.Add(x | flags);
            else if (flags == Native.MOUSEEVENTF_LEFTUP) buttons.Remove(Native.MOUSEEVENTF_LEFTDOWN);
            else if (flags == Native.MOUSEEVENTF_RIGHTUP) buttons.Remove(Native.MOUSEEVENTF_RIGHTDOWN);
            else if (flags == Native.MOUSEEVENTF_MIDDLEUP) buttons.Remove(Native.MOUSEEVENTF_MIDDLEDOWN);
            else if (flags == Native.MOUSEEVENTF_XUP) buttons.Remove(x | Native.MOUSEEVENTF_XDOWN);
        }

        /// <summary>Never leave a key or button stuck down on this PC.</summary>
        private void ReleaseAll()
        {
            foreach (KeyValuePair<int, KeyValuePair<int, bool>> k in keys)
                desktop.Key(k.Key, k.Value.Key, k.Value.Value, false);
            keys.Clear();
            foreach (uint b in buttons) desktop.Mouse((b & 0xFFFF) << 1, (int)(b >> 16));  // "up" = "down" << 1
            buttons.Clear();
        }

        /// <summary>Logs the pointer state whenever it changes, e.g. after unplugging a mouse.</summary>
        private void Diagnose()
        {
            string now = desktop.Describe();
            if (now == described) return;
            described = now;
            Say(now + ".");
        }

        private void Say(string s) { Action<string> h = Log; if (h != null) h(s); }
        private void Raise(bool up) { Action<bool> h = Connected; if (h != null) h(up); }

        public void Dispose()
        {
            stopped = true;
            Channel ch = channel;
            if (ch != null) ch.Dispose();
        }
    }
}
