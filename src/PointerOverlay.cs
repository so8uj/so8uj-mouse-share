using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace So8uj.MouseShare
{
    /// <summary>
    /// Draws the pointer in a small click-through window for PCs where Windows does not
    /// draw it, which happens when no mouse is plugged in. It runs on its own thread and
    /// follows the input desktop, so it also works for the lock screen service.
    /// </summary>
    internal static class PointerOverlay
    {
        private static readonly object sync = new object();
        private static volatile bool wanted, controlled;
        private static Thread thread;
        private static volatile string state = "off";

        /// <param name="linked">Connected to the Main PC: draw if Windows seems not to.</param>
        /// <param name="beingControlled">The Main PC's mouse is here now: always draw.</param>
        public static void Set(bool linked, bool beingControlled)
        {
            lock (sync)
            {
                wanted = linked || beingControlled;
                controlled = beingControlled;
                if (!wanted || thread != null) return;
                thread = new Thread(Run);
                thread.IsBackground = true;
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
        }

        private static void Run()
        {
            while (true)
            {
                // A thread cannot change desktop once it has windows, so each desktop
                // (normal, lock screen) gets a fresh one.
                Thread view = new Thread(Show);
                view.IsBackground = true;
                view.SetApartmentState(ApartmentState.STA);
                view.Start();
                view.Join();
                lock (sync)
                {
                    if (!wanted) { thread = null; return; }
                }
                Thread.Sleep(200);
            }
        }

        private static void Show()
        {
            IntPtr desktop = OpenInputDesktop(0, false, 0x10000000 /* GENERIC_ALL */);
            if (desktop != IntPtr.Zero) SetThreadDesktop(desktop);
            string name = NameOf(desktop);
            try
            {
                state = "starting";
                using (PointerForm form = new PointerForm(name))
                    Application.Run(form);
                state = "off";
            }
            catch (Exception e) { state = "error: " + e.Message; }
            if (desktop != IntPtr.Zero) CloseDesktop(desktop);
        }

        /// <summary>True when Windows is not drawing the pointer, or has no mouse to draw it for.</summary>
        public static bool Needed()
        {
            CURSORINFO info = new CURSORINFO();
            info.cbSize = Marshal.SizeOf(typeof(CURSORINFO));
            if (!GetCursorInfo(ref info)) return false;
            return info.flags != 1 /* CURSOR_SHOWING */ || MouseCount() == 0;
        }

        /// <summary>One line for the activity log, to diagnose pointer problems.</summary>
        public static string Describe()
        {
            CURSORINFO info = new CURSORINFO();
            info.cbSize = Marshal.SizeOf(typeof(CURSORINFO));
            GetCursorInfo(ref info);
            return "mice: " + MouseCount() + " (Windows says " + (GetSystemMetrics(19) != 0 ? "present" : "none") +
                "), pointer state: " + info.flags + ", pointer shape: " + (info.hCursor == IntPtr.Zero ? "none" : "ok") +
                ", drawn pointer: " + state;
        }

        private static int MouseCount()
        {
            uint count = 0, size = (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST));
            GetRawInputDeviceList(null, ref count, size);
            if (count == 0) return 0;
            RAWINPUTDEVICELIST[] list = new RAWINPUTDEVICELIST[count];
            uint got = GetRawInputDeviceList(list, ref count, size);
            int mice = 0;
            for (int i = 0; got != uint.MaxValue && i < got; i++)
                if (list[i].dwType == 0 /* RIM_TYPEMOUSE */) mice++;
            return mice;
        }

        private static string NameOf(IntPtr desktop)
        {
            StringBuilder name = new StringBuilder(128);
            int needed;
            GetUserObjectInformation(desktop, 2 /* UOI_NAME */, name, name.Capacity * 2, out needed);
            return name.ToString();
        }

        private static bool StillOn(string name)
        {
            IntPtr now = OpenInputDesktop(0, false, 1 /* DESKTOP_READOBJECTS */);
            if (now == IntPtr.Zero) return true;   // no access: stay put
            bool same = NameOf(now) == name;
            CloseDesktop(now);
            return same;
        }

        private sealed class PointerForm : Form
        {
            private static readonly Color Clear = Color.FromArgb(1, 2, 3);
            private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
            private IntPtr cursor;
            private bool drawFailed;
            private Point hotspot;

            public PointerForm(string desktopName)
            {
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                TopMost = true;
                BackColor = Clear;
                TransparencyKey = Clear;
                Size = new Size(64, 64);
                Location = new Point(-200, -200);
                DoubleBuffered = true;

                timer.Interval = 10;
                timer.Tick += delegate
                {
                    if (!wanted || !StillOn(desktopName)) { Close(); return; }
                    Follow();
                };
                timer.Start();
            }

            private void Follow()
            {
                // While controlled do not try to guess: some keyboards and receivers look like
                // a mouse to Windows. Over a real pointer this one is drawn in the same place.
                if (!controlled && !Needed())
                {
                    Location = new Point(-32000, -32000);
                    state = "hidden, not needed";
                    return;
                }
                CURSORINFO info = new CURSORINFO();
                info.cbSize = Marshal.SizeOf(typeof(CURSORINFO));
                GetCursorInfo(ref info);
                IntPtr shape = info.hCursor != IntPtr.Zero ? info.hCursor : Cursors.Arrow.Handle;
                if (shape != cursor)
                {
                    cursor = shape;
                    hotspot = Point.Empty;
                    ICONINFO icon;
                    if (GetIconInfo(shape, out icon))
                    {
                        hotspot = new Point(icon.xHotspot, icon.yHotspot);
                        if (icon.hbmMask != IntPtr.Zero) DeleteObject(icon.hbmMask);
                        if (icon.hbmColor != IntPtr.Zero) DeleteObject(icon.hbmColor);
                    }
                    Invalidate();
                }
                // Raise above menus and the taskbar without taking focus.
                SetWindowPos(Handle, new IntPtr(-1), info.x - hotspot.X, info.y - hotspot.Y, 0, 0,
                    0x0001 /* NOSIZE */ | 0x0010 /* NOACTIVATE */);
                if (!drawFailed) state = IsWindowVisible(Handle) ? "showing" : "window not visible";
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (cursor == IntPtr.Zero) return;
                IntPtr dc = e.Graphics.GetHdc();
                drawFailed = !DrawIconEx(dc, 0, 0, cursor, 0, 0, 0, IntPtr.Zero, 3 /* DI_NORMAL */);
                if (drawFailed) state = "drawing failed";
                e.Graphics.ReleaseHdc(dc);
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams p = base.CreateParams;
                    // NOACTIVATE, TOOLWINDOW, LAYERED, TRANSPARENT (clicks pass through)
                    p.ExStyle |= 0x08000000 | 0x80 | 0x80000 | 0x20;
                    return p;
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) timer.Dispose();
                base.Dispose(disposing);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public int x, y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct ICONINFO
        {
            [MarshalAs(UnmanagedType.Bool)] public bool fIcon;
            public int xHotspot, yHotspot;
            public IntPtr hbmMask, hbmColor;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTDEVICELIST { public IntPtr hDevice; public uint dwType; }

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool GetCursorInfo(ref CURSORINFO info);
        [DllImport("user32.dll")]
        private static extern bool GetIconInfo(IntPtr icon, out ICONINFO info);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr handle);
        [DllImport("user32.dll")]
        private static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int width, int height, int step, IntPtr brush, int flags);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, int flags);
        [DllImport("user32.dll")]
        private static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[] list, ref uint count, uint size);
        [DllImport("user32.dll")]
        private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")]
        private static extern bool SetThreadDesktop(IntPtr desktop);
        [DllImport("user32.dll")]
        private static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder info, int length, out int needed);
    }
}
