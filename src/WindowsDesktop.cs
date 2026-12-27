using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace So8uj.MouseShare
{
    /// <summary>The real Windows implementation of IDesktop.</summary>
    internal sealed class WindowsDesktop : IDesktop, IDisposable
    {
        private const int MaxClipboard = 500000;   // characters
        private readonly Control ui;
        private Shield shield;
        private string lastClipboard;

        public WindowsDesktop(Control ui) { this.ui = ui; }

        public Rectangle Screen { get { return Native.VirtualScreen(); } }
        public Point Cursor { get { return Native.CursorPosition(); } }
        public void SetCursor(int x, int y) { Native.SetCursorPos(x, y); }
        public void MoveMouse(int x, int y) { Native.MoveTo(x, y); }
        public void Mouse(uint flags, int data) { Native.Mouse(flags, data, 0, 0); }
        public void Key(int vk, int scan, bool extended, bool down) { Native.Key(vk, scan, extended, down); }

        private bool linked, controlled;

        public void Linked(bool on)
        {
            linked = on;
            PointerOverlay.Set(linked, controlled);
        }

        public void ForcePointer(bool on)
        {
            controlled = on;
            Native.ForcePointer(on);
            PointerOverlay.Set(linked, controlled);
        }

        public string Describe()
        {
            return "Version " + Application.ProductVersion + (controlled ? ", controlled" : ", waiting") +
                ", " + PointerOverlay.Describe() + ", Mouse Keys " + (Native.MouseKeysOn() ? "on" : "off");
        }

        public void SetShield(bool on)
        {
            Post(delegate
            {
                if (shield == null) shield = new Shield();
                if (on)
                {
                    shield.Bounds = Native.VirtualScreen();
                    shield.Show();
                }
                else shield.Hide();
            });
        }

        // The clipboard may only be used from the UI thread.
        public string GetClipboard()
        {
            return (string)Call(delegate
            {
                try
                {
                    if (!Clipboard.ContainsText()) return null;
                    string s = Clipboard.GetText();
                    if (s.Length > MaxClipboard || s == lastClipboard) return null;
                    lastClipboard = s;
                    return s;
                }
                catch (ExternalException) { return null; }
            });
        }

        public void SetClipboard(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > MaxClipboard) return;
            Post(delegate
            {
                try { Clipboard.SetText(text); lastClipboard = text; }
                catch (ExternalException) { }
            });
        }

        private void Post(MethodInvoker a)
        {
            if (ui.IsDisposed || !ui.IsHandleCreated) return;
            if (ui.InvokeRequired) ui.BeginInvoke(a); else a();
        }

        private object Call(Func<object> f)
        {
            if (ui.IsDisposed || !ui.IsHandleCreated) return null;
            // Network threads wait for the UI; the UI thread (hooks) calls directly.
            return ui.InvokeRequired ? ui.Invoke(f) : f();
        }

        public void Dispose()
        {
            Native.ForcePointer(false);
            PointerOverlay.Set(false, false);
            if (shield != null) shield.Dispose();
        }

        /// <summary>Almost invisible full screen window with an empty cursor. Never takes focus.</summary>
        private sealed class Shield : Form
        {
            public Shield()
            {
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                TopMost = true;
                BackColor = Color.Black;
                Opacity = 0.01;
                using (Bitmap b = new Bitmap(32, 32))
                    Cursor = new Cursor(b.GetHicon());
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams p = base.CreateParams;
                    p.ExStyle |= 0x08000000 | 0x80;   // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                    return p;
                }
            }
        }
    }

    /// <summary>Global mouse and keyboard hooks; feeds a Host on the UI thread.</summary>
    internal sealed class Hooks : IDisposable
    {
        private readonly Host host;
        private readonly Native.HookProc mouseProc, keyProc;   // kept so they are not garbage collected
        private readonly IntPtr mouseHook, keyHook;

        public Hooks(Host host)
        {
            this.host = host;
            mouseProc = OnMouse;
            keyProc = OnKey;
            IntPtr module = Native.GetModuleHandle(null);
            mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, mouseProc, module, 0);
            keyHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, keyProc, module, 0);
            if (mouseHook == IntPtr.Zero || keyHook == IntPtr.Zero)
            {
                Dispose();
                throw new InvalidOperationException("Windows refused to install the input hooks.");
            }
        }

        private IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                Native.MSLLHOOKSTRUCT m = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                if (m.dwExtraInfo != Native.Marker && Handle(wParam.ToInt32(), m)) return new IntPtr(1);
            }
            return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        private bool Handle(int msg, Native.MSLLHOOKSTRUCT m)
        {
            int high = (short)(m.mouseData >> 16);
            switch (msg)
            {
                case Native.WM_MOUSEMOVE: return host.MouseMove(m.pt.x, m.pt.y);
                case Native.WM_LBUTTONDOWN: return host.MouseButton(1, true, Native.MOUSEEVENTF_LEFTDOWN, 0);
                case Native.WM_LBUTTONUP: return host.MouseButton(1, false, Native.MOUSEEVENTF_LEFTUP, 0);
                case Native.WM_RBUTTONDOWN: return host.MouseButton(2, true, Native.MOUSEEVENTF_RIGHTDOWN, 0);
                case Native.WM_RBUTTONUP: return host.MouseButton(2, false, Native.MOUSEEVENTF_RIGHTUP, 0);
                case Native.WM_MBUTTONDOWN: return host.MouseButton(3, true, Native.MOUSEEVENTF_MIDDLEDOWN, 0);
                case Native.WM_MBUTTONUP: return host.MouseButton(3, false, Native.MOUSEEVENTF_MIDDLEUP, 0);
                case Native.WM_XBUTTONDOWN: return host.MouseButton((uint)(3 + high), true, Native.MOUSEEVENTF_XDOWN, high);
                case Native.WM_XBUTTONUP: return host.MouseButton((uint)(3 + high), false, Native.MOUSEEVENTF_XUP, high);
                case Native.WM_MOUSEWHEEL: return host.Wheel(Native.MOUSEEVENTF_WHEEL, high);
                case Native.WM_MOUSEHWHEEL: return host.Wheel(Native.MOUSEEVENTF_HWHEEL, high);
                default: return false;
            }
        }

        private IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                Native.KBDLLHOOKSTRUCT k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                bool down = wParam.ToInt32() == Native.WM_KEYDOWN || wParam.ToInt32() == Native.WM_SYSKEYDOWN;
                if (k.dwExtraInfo != Native.Marker &&
                    host.Key((int)k.vkCode, (int)k.scanCode, (k.flags & Native.LLKHF_EXTENDED) != 0, down))
                    return new IntPtr(1);
            }
            return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        public void Dispose()
        {
            if (mouseHook != IntPtr.Zero) Native.UnhookWindowsHookEx(mouseHook);
            if (keyHook != IntPtr.Zero) Native.UnhookWindowsHookEx(keyHook);
        }
    }
}
