using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace So8uj.MouseShare
{
    /// <summary>
    /// Runs on the Main PC (the one with the real mouse and keyboard). Accepts the other
    /// PCs and decides which one currently receives input.
    /// </summary>
    internal sealed class Host : IDisposable
    {
        public const string Self = "*";
        private const int VK_HOME = 0x24, VK_CONTROL_L = 0xA2, VK_CONTROL_R = 0xA3, VK_ALT_L = 0xA4, VK_ALT_R = 0xA5;

        private sealed class Peer
        {
            public string Name;
            public Channel Channel;
        }

        private readonly IDesktop desktop;
        private readonly string password;
        private readonly int port;
        private readonly object sync = new object();
        private readonly Dictionary<string, Peer> peers = new Dictionary<string, Peer>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> order;              // left to right, "*" = this PC
        private readonly HashSet<int> sentKeys = new HashSet<int>();
        private readonly HashSet<uint> sentButtons = new HashSet<uint>();
        private readonly HashSet<int> localKeys = new HashSet<int>();
        private int localButtons;
        private Peer target;                              // null = controlling this PC
        private Point park;
        private TcpListener listener;
        private UdpClient responder;
        private Timer ping;
        private int pending;
        private volatile bool stopped;

        /// <summary>Raised when PCs connect/disconnect or control moves. May come from any thread.</summary>
        public event Action Changed;
        public event Action<string> Log;

        public Host(IDesktop desktop, string password, IEnumerable<string> savedOrder, int port = Net.TcpPort)
        {
            this.desktop = desktop;
            this.password = password;
            this.port = port;
            order = new List<string>(savedOrder ?? new string[0]);
            if (!order.Contains(Self)) order.Insert(0, Self);
        }

        public void Start()
        {
            listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
            try { responder = Discovery.StartResponder(); }
            catch (SocketException) { Say("Auto-discovery is unavailable; type this PC's IP on the other PCs."); }
            ping = new Timer(delegate { Broadcast(Net.Pack(Msg.Ping, null)); }, null, 1000, 1000);
            Thread t = new Thread(AcceptLoop);
            t.IsBackground = true;
            t.Start();
        }

        private void AcceptLoop()
        {
            while (!stopped)
            {
                TcpClient tcp;
                try { tcp = listener.AcceptTcpClient(); }
                catch (SocketException) { return; }
                catch (InvalidOperationException) { return; }
                if (Interlocked.Increment(ref pending) > 8) { Interlocked.Decrement(ref pending); tcp.Close(); continue; }
                Thread t = new Thread(delegate() { Serve(tcp); });
                t.IsBackground = true;
                t.Start();
            }
        }

        private void Serve(TcpClient tcp)
        {
            Peer peer = null;
            bool counted = true;
            try
            {
                Channel ch = Channel.Open(tcp, password, true);
                peer = new Peer();
                peer.Channel = ch;

                Msg type;
                BinaryReader r = Net.Unpack(ch.Receive(1024), out type);
                if (type != Msg.Auth) throw new IOException("Unexpected message.");
                string name = r.ReadString();
                // Older copies send only the name.
                string version = r.BaseStream.Position < r.BaseStream.Length ? "version " + r.ReadString() : "an old version";
                Interlocked.Decrement(ref pending);
                counted = false;

                lock (sync)
                {
                    if (stopped) return;
                    Peer old;
                    if (peers.TryGetValue(name, out old)) Drop(old);
                    if (peers.Count >= Net.MaxPcs - 1) { Say(name + " refused: " + Net.MaxPcs + " PCs is the maximum."); return; }
                    peer.Name = name;
                    peers[name] = peer;
                    if (!order.Exists(delegate(string n) { return Same(n, name); })) order.Add(name);
                    ch.Send(Net.Pack(Msg.Welcome, null));
                    SendNeighbors();
                }
                Say(name + " connected, running " + version + ".");
                Notify();

                while (!stopped)
                {
                    r = Net.Unpack(ch.Receive(), out type);
                    if (type == Msg.Leave)
                    {
                        int side = r.ReadInt32();
                        double y = r.ReadDouble();
                        lock (sync) if (target == peer) Cross(side, y);
                    }
                    else if (type == Msg.Clipboard)
                    {
                        desktop.SetClipboard(r.ReadString());
                    }
                }
            }
            catch (UnauthorizedAccessException) { Say("A PC tried to connect with the wrong password."); }
            catch (Exception e)
            {
                if (!stopped && peer != null && peer.Name != null) Say(peer.Name + ": " + e.Message);
            }
            finally
            {
                if (counted) Interlocked.Decrement(ref pending);
                if (peer != null)
                {
                    bool removed = false;
                    lock (sync)
                    {
                        Peer current;
                        if (peer.Name != null && peers.TryGetValue(peer.Name, out current) && current == peer)
                        {
                            Drop(peer);
                            removed = true;
                        }
                    }
                    peer.Channel.Dispose();
                    if (removed) { Say(peer.Name + " disconnected."); Notify(); }
                }
                else tcp.Close();
            }
        }

        private void Drop(Peer p)
        {
            if (target == p) ReturnHome(0.5, 0);
            peers.Remove(p.Name);
            p.Channel.Dispose();
            SendNeighbors();
        }

        // ---- layout -------------------------------------------------------

        public List<string> Order { get { lock (sync) return new List<string>(order); } }
        public bool IsOnline(string name) { lock (sync) return name == Self || peers.ContainsKey(name); }
        public string Target { get { lock (sync) return target == null ? Self : target.Name; } }

        /// <summary>Moves a screen to a new position, counted from the left.</summary>
        public void Place(string name, int index)
        {
            lock (sync)
            {
                if (!order.Remove(name)) return;
                order.Insert(Math.Max(0, Math.Min(order.Count, index)), name);
                SendNeighbors();
            }
            Notify();
        }

        public void Forget(string name)
        {
            lock (sync) if (name != Self && !peers.ContainsKey(name)) order.Remove(name);
            Notify();
        }

        private static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        /// <summary>Next online screen left (-1) or right (+1) of the given one, or null.</summary>
        private string Neighbor(string from, int side)
        {
            int i = order.FindIndex(delegate(string n) { return Same(n, from); });
            if (i < 0) return null;
            for (i += side; i >= 0 && i < order.Count; i += side)
                if (order[i] == Self || peers.ContainsKey(order[i])) return order[i];
            return null;
        }

        private void SendNeighbors()
        {
            foreach (Peer p in peers.Values)
            {
                bool left = Neighbor(p.Name, -1) != null, right = Neighbor(p.Name, 1) != null;
                p.Channel.Send(Net.Pack(Msg.Neighbors, delegate(BinaryWriter w) { w.Write(left); w.Write(right); }));
            }
        }

        private void Broadcast(byte[] m)
        {
            lock (sync) foreach (Peer p in peers.Values) p.Channel.Send(m);
        }

        // ---- switching ----------------------------------------------------

        /// <summary>The cursor left the current screen through one side.</summary>
        private void Cross(int side, double yRatio)
        {
            string next = Neighbor(target == null ? Self : target.Name, side);
            if (next == null) return;
            if (next == Self) { ReturnHome(yRatio, side); return; }

            bool fromHome = target == null;
            if (!fromHome) ReleaseRemote();
            target = peers[next];
            if (fromHome)
            {
                Rectangle s = desktop.Screen;
                park = new Point(s.Left + s.Width / 2, s.Top + s.Height / 2);
                desktop.SetShield(true);
                desktop.SetCursor(park.X, park.Y);
                string clip = desktop.GetClipboard();
                if (clip != null) target.Channel.Send(Net.Pack(Msg.Clipboard, delegate(BinaryWriter w) { w.Write(clip); }));
            }
            target.Channel.Send(Net.Pack(Msg.Enter, delegate(BinaryWriter w) { w.Write(side); w.Write(yRatio); }));
            Notify();
        }

        /// <param name="side">Travel direction used to get home, 0 = forced (hotkey or disconnect).</param>
        private void ReturnHome(double yRatio, int side)
        {
            if (target == null) return;
            ReleaseRemote();
            target = null;
            Rectangle s = desktop.Screen;
            int x = side < 0 ? s.Right - 3 : side > 0 ? s.Left + 2 : s.Left + s.Width / 2;
            desktop.SetShield(false);
            desktop.SetCursor(x, s.Top + (int)(yRatio * (s.Height - 1)));
            Notify();
        }

        private void ReleaseRemote()
        {
            target.Channel.Send(Net.Pack(Msg.Release, null));
            sentKeys.Clear();
            sentButtons.Clear();
        }

        public void ForceHome() { lock (sync) ReturnHome(0.5, 0); }

        // ---- input from the hooks ----------------------------------------
        // Each returns true when the event must be hidden from this PC.

        public bool MouseMove(int x, int y)
        {
            lock (sync)
            {
                if (target == null)
                {
                    if (localButtons > 0) return false;   // do not jump while dragging
                    Rectangle s = desktop.Screen;
                    int side = x < s.Left ? -1 : x >= s.Right ? 1 : 0;
                    if (side == 0) return false;
                    Cross(side, Math.Max(0, Math.Min(1, (y - s.Top) / (double)Math.Max(1, s.Height - 1))));
                    return target != null;
                }
                int dx = x - park.X, dy = y - park.Y;
                if (dx != 0 || dy != 0)
                    target.Channel.Send(Net.Pack(Msg.Move, delegate(BinaryWriter w) { w.Write(dx); w.Write(dy); }));
                return true;
            }
        }

        /// <param name="id">1 left, 2 right, 3 middle, 4 and 5 side buttons.</param>
        public bool MouseButton(uint id, bool down, uint flags, int data)
        {
            lock (sync)
            {
                if (target != null)
                {
                    if (down) sentButtons.Add(id);
                    else if (!sentButtons.Remove(id)) { if (localButtons > 0) localButtons--; return false; }
                    SendButton(flags, data);
                    return true;
                }
                if (down) localButtons++;
                else if (localButtons > 0) localButtons--;
                return false;
            }
        }

        public bool Wheel(uint flags, int delta)
        {
            lock (sync)
            {
                if (target == null) return false;
                SendButton(flags, delta);
                return true;
            }
        }

        private void SendButton(uint flags, int data)
        {
            target.Channel.Send(Net.Pack(Msg.Button, delegate(BinaryWriter w) { w.Write(flags); w.Write(data); }));
        }

        public bool Key(int vk, int scan, bool extended, bool down)
        {
            lock (sync)
            {
                if (target == null)
                {
                    if (down) localKeys.Add(vk); else localKeys.Remove(vk);
                    return false;
                }
                // Emergency return: Ctrl+Alt+Home.
                if (down && vk == VK_HOME && Held(VK_CONTROL_L, VK_CONTROL_R) && Held(VK_ALT_L, VK_ALT_R))
                {
                    ReturnHome(0.5, 0);
                    return true;
                }
                if (down) sentKeys.Add(vk);
                else if (!sentKeys.Remove(vk))
                {
                    // Pressed before we switched: let this PC see the release.
                    localKeys.Remove(vk);
                    return false;
                }
                target.Channel.Send(Net.Pack(Msg.Key, delegate(BinaryWriter w)
                {
                    w.Write(vk); w.Write(scan); w.Write(extended); w.Write(down);
                }));
                return true;
            }
        }

        private bool Held(int a, int b)
        {
            return sentKeys.Contains(a) || sentKeys.Contains(b) || localKeys.Contains(a) || localKeys.Contains(b);
        }

        private void Notify() { Action h = Changed; if (h != null) h(); }
        private void Say(string s) { Action<string> h = Log; if (h != null) h(s); }

        public void Dispose()
        {
            stopped = true;
            if (ping != null) ping.Dispose();
            if (listener != null) listener.Stop();
            if (responder != null) responder.Close();
            lock (sync)
            {
                ReturnHome(0.5, 0);
                foreach (Peer p in peers.Values) p.Channel.Dispose();
                peers.Clear();
            }
        }
    }
}
