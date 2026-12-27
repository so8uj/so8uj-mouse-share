using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;

namespace So8uj.MouseShare
{
    /// <summary>Runs a real Host and Client over localhost with fake screens (no real input is touched).</summary>
    internal static class Tests
    {
        private sealed class Fake : IDesktop
        {
            public Rectangle Bounds;
            public Point Position;
            public string Clip;
            public bool Shielded, Pointer;
            public void ForcePointer(bool on) { Pointer = on; }
            public void Linked(bool on) { }
            public string Describe() { return "test screen"; }
            public readonly List<string> Events = new List<string>();

            public Rectangle Screen { get { return Bounds; } }
            public Point Cursor { get { lock (Events) return Position; } }
            public void SetCursor(int x, int y) { lock (Events) Position = new Point(x, y); }
            public void MoveMouse(int x, int y) { SetCursor(x, y); }
            public void Mouse(uint flags, int data) { Record("mouse " + flags + " " + data); }
            public void Key(int vk, int scan, bool ext, bool down) { Record("key " + vk + (down ? " down" : " up")); }
            public void SetShield(bool on) { Shielded = on; }
            public string GetClipboard() { return Clip; }
            public void SetClipboard(string text) { Clip = text; }
            private void Record(string s) { lock (Events) Events.Add(s); }
            public bool Saw(string s) { lock (Events) return Events.Contains(s); }
        }

        private static int failures;

        private static void Check(string what, Func<bool> ok)
        {
            DateTime until = DateTime.UtcNow.AddSeconds(5);
            bool passed;
            while (!(passed = ok()) && DateTime.UtcNow < until) Thread.Sleep(10);
            Console.WriteLine((passed ? "PASS  " : "FAIL  ") + what);
            if (!passed) failures++;
        }

        private static int Main()
        {
            const int port = 24899;
            Fake main = new Fake { Bounds = new Rectangle(0, 0, 1920, 1080), Clip = "from main" };
            Fake other = new Fake { Bounds = new Rectangle(0, 0, 1280, 720) };

            using (Host host = new Host(main, "secret-password", null, port))
            {
                host.Start();

                using (Client bad = new Client(other, "wrong-password", "127.0.0.1", "INTRUDER", port))
                {
                    bad.Start();
                    Thread.Sleep(1500);
                    Check("wrong password is rejected", () => !host.IsOnline("INTRUDER"));
                }

                using (Client client = new Client(other, "secret-password", "127.0.0.1", "PC2", port))
                {
                    client.Start();
                    Check("client connects", () => host.IsOnline("PC2"));
                    Check("new PC is placed on the right", () => host.Order.Count == 2 && host.Order[1] == "PC2");
                    int drops = 0;
                    client.Connected += up => { if (!up) drops++; };
                    Thread.Sleep(15000);
                    Check("idle connection stays up for 15 seconds", () => drops == 0 && host.IsOnline("PC2"));

                    Check("left edge has no neighbor", () => !host.MouseMove(-5, 500) && host.Target == Host.Self);

                    Check("right edge switches to PC2", () => host.MouseMove(1925, 540) && host.Target == "PC2" && main.Shielded);
                    Check("PC2 cursor enters at its left edge", () => other.Cursor.X == 2 && other.Cursor.Y > 350 && other.Cursor.Y < 370);
                    Check("PC2 pointer is made visible", () => other.Pointer);
                    Check("clipboard goes to PC2", () => other.Clip == "from main");

                    host.MouseMove(960 + 100, 540 + 50);   // relative to the parked centre
                    Check("mouse movement is replayed", () => other.Cursor.X == 102 && other.Cursor.Y > 400);

                    int startX = other.Cursor.X;
                    for (int i = 0; i < 500; i++) host.MouseMove(961, 540);
                    Check("a burst of 500 movements all arrives", () => other.Cursor.X == startX + 500);

                    Check("key is hidden from Main", () => host.Key(65, 30, false, true));
                    Check("key reaches PC2", () => other.Saw("key 65 down"));
                    host.MouseButton(1, true, Native.MOUSEEVENTF_LEFTDOWN, 0);
                    Check("click reaches PC2", () => other.Saw("mouse 2 0"));
                    host.MouseButton(1, false, Native.MOUSEEVENTF_LEFTUP, 0);

                    other.Clip = "from pc2";
                    host.MouseMove(960 - 900, 540);
                    Check("left edge of PC2 returns to Main", () => host.Target == Host.Self && !main.Shielded);
                    Check("cursor re-enters Main at its right edge", () => main.Cursor.X == 1917);
                    Check("held key is released on PC2", () => other.Saw("key 65 up"));
                    Check("PC2 pointer setting is restored", () => !other.Pointer);
                    Check("clipboard comes back", () => main.Clip == "from pc2");

                    host.Place("PC2", 0);
                    Check("PC2 can be arranged on the left", () => host.Order[0] == "PC2");
                    Check("left edge now switches", () => host.MouseMove(-5, 100) && host.Target == "PC2");
                    host.Key(0xA2, 29, false, true);
                    host.Key(0xA4, 56, false, true);
                    host.Key(0x24, 71, true, true);
                    Check("Ctrl+Alt+Home returns", () => host.Target == Host.Self);
                    Check("Ctrl is not left stuck", () => other.Saw("key 162 up"));

                    host.MouseMove(-5, 100);
                }
                Check("disconnect returns control to Main", () => host.Target == Host.Self && !main.Shielded && !host.IsOnline("PC2"));
            }

            Console.WriteLine(failures == 0 ? "All tests passed." : failures + " test(s) failed.");
            return failures;
        }
    }
}
