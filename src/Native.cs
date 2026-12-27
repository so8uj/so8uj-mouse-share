using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace So8uj.MouseShare
{
    /// <summary>Win32 calls: low level hooks (capture) and SendInput (replay).</summary>
    internal static class Native
    {
        public const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;

        public const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
        public const int WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202,
            WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205, WM_MBUTTONDOWN = 0x207, WM_MBUTTONUP = 0x208,
            WM_MOUSEWHEEL = 0x20A, WM_XBUTTONDOWN = 0x20B, WM_XBUTTONUP = 0x20C, WM_MOUSEHWHEEL = 0x20E;

        public const uint MOUSEEVENTF_MOVE = 0x1, MOUSEEVENTF_LEFTDOWN = 0x2, MOUSEEVENTF_LEFTUP = 0x4,
            MOUSEEVENTF_RIGHTDOWN = 0x8, MOUSEEVENTF_RIGHTUP = 0x10, MOUSEEVENTF_MIDDLEDOWN = 0x20,
            MOUSEEVENTF_MIDDLEUP = 0x40, MOUSEEVENTF_XDOWN = 0x80, MOUSEEVENTF_XUP = 0x100,
            MOUSEEVENTF_WHEEL = 0x800, MOUSEEVENTF_HWHEEL = 0x1000,
            MOUSEEVENTF_VIRTUALDESK = 0x4000, MOUSEEVENTF_ABSOLUTE = 0x8000;

        public const uint KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2;
        public const uint LLKHF_EXTENDED = 0x1;

        /// <summary>Marks input created by this app, so our own hooks ignore it.</summary>
        public static readonly IntPtr Marker = new IntPtr(0x50BA);

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int x, y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT { public uint type; public InputUnion u; }

        public delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")]
        public static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr GetModuleHandle(string name);

        [DllImport("user32.dll")]
        public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, INPUT[] inputs, int size);
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        /// <summary>Colours the title bar like the header. Windows 11 only; older versions ignore it.</summary>
        public static void DarkTitleBar(IntPtr window, Color color)
        {
            int caption = ColorTranslator.ToWin32(color), text = 0xFFFFFF;
            DwmSetWindowAttribute(window, 35, ref caption, 4);
            DwmSetWindowAttribute(window, 36, ref text, 4);
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEKEYS
        {
            public uint cbSize, dwFlags, iMaxSpeed, iTimeToMaxSpeed, iCtrlSpeed, dwReserved1, dwReserved2;
        }

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfo")]
        public static extern bool MouseKeysInfo(uint action, uint size, ref MOUSEKEYS keys, uint update);

        private static MOUSEKEYS before;
        private static bool forced;
        private static readonly object pointerLock = new object();

        /// <summary>
        /// Windows hides the pointer on a PC with no mouse attached. It does draw it while
        /// "Mouse Keys" is on, so that is switched on while the PC is controlled and put back
        /// afterwards. The change is not saved to the user's profile.
        /// </summary>
        public static void ForcePointer(bool on)
        {
            const uint SPI_GETMOUSEKEYS = 0x36, SPI_SETMOUSEKEYS = 0x37;
            const uint MKF_MOUSEKEYSON = 0x1, MKF_AVAILABLE = 0x2;
            lock (pointerLock)
            {
                if (on == forced) return;
                uint size = (uint)Marshal.SizeOf(typeof(MOUSEKEYS));
                if (on)
                {
                    before = new MOUSEKEYS();
                    before.cbSize = size;
                    if (!MouseKeysInfo(SPI_GETMOUSEKEYS, size, ref before, 0)) return;
                    MOUSEKEYS keys = before;
                    keys.dwFlags |= MKF_MOUSEKEYSON | MKF_AVAILABLE;
                    if (keys.iMaxSpeed < 10) keys.iMaxSpeed = 40;
                    if (keys.iTimeToMaxSpeed < 1000) keys.iTimeToMaxSpeed = 3000;
                    forced = MouseKeysInfo(SPI_SETMOUSEKEYS, size, ref keys, 2 /* SPIF_SENDCHANGE */);
                }
                else
                {
                    MouseKeysInfo(SPI_SETMOUSEKEYS, size, ref before, 2);
                    forced = false;
                }
            }
        }

        public static bool MouseKeysOn()
        {
            MOUSEKEYS keys = new MOUSEKEYS();
            keys.cbSize = (uint)Marshal.SizeOf(typeof(MOUSEKEYS));
            return MouseKeysInfo(0x36 /* SPI_GETMOUSEKEYS */, keys.cbSize, ref keys, 0) && (keys.dwFlags & 1) != 0;
        }

        public static void MakeDpiAware()
        {
            // Per-monitor V2, so cursor coordinates are real pixels on scaled screens.
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; }
            catch (EntryPointNotFoundException) { }
            SetProcessDPIAware();
        }

        public static Rectangle VirtualScreen()
        {
            return new Rectangle(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));
        }

        public static Point CursorPosition()
        {
            POINT p;
            GetCursorPos(out p);
            return new Point(p.x, p.y);
        }

        public static void MoveTo(int x, int y)
        {
            Rectangle s = VirtualScreen();
            int nx = (int)(((x - s.Left) * 65536L + 32768) / Math.Max(1, s.Width));
            int ny = (int)(((y - s.Top) * 65536L + 32768) / Math.Max(1, s.Height));
            Mouse(MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK, 0, nx, ny);
        }

        public static void Mouse(uint flags, int data, int dx, int dy)
        {
            INPUT i = new INPUT();
            i.type = 0;
            i.u.mi.dx = dx;
            i.u.mi.dy = dy;
            i.u.mi.mouseData = unchecked((uint)data);
            i.u.mi.dwFlags = flags;
            i.u.mi.dwExtraInfo = Marker;
            SendInput(1, new[] { i }, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void Key(int vk, int scan, bool extended, bool down)
        {
            INPUT i = new INPUT();
            i.type = 1;
            i.u.ki.wVk = (ushort)vk;
            i.u.ki.wScan = (ushort)scan;
            i.u.ki.dwFlags = (extended ? KEYEVENTF_EXTENDEDKEY : 0) | (down ? 0 : KEYEVENTF_KEYUP);
            i.u.ki.dwExtraInfo = Marker;
            SendInput(1, new[] { i }, Marshal.SizeOf(typeof(INPUT)));
        }
    }
}
