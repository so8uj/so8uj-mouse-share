using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace So8uj.MouseShare
{
    /*
     * Lock screen support for an "Other PC".
     *
     * The lock and sign-in screens live on a protected desktop that only the SYSTEM account
     * can type into. So a Windows service (--service) starts a copy of this program as SYSTEM
     * inside the visible session (--agent), and that copy runs the Client.
     *
     * Everything the service runs or reads is kept in Program Files, where only
     * administrators can change it.
     */
    internal static class ServiceSetup
    {
        public const string Name = "so8ujMouseShare";

        private static string Folder
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "so8uj Mouse Share");
            }
        }
        private static string Exe { get { return Path.Combine(Folder, "so8ujMouseShare.exe"); } }
        private static string Config { get { return Path.Combine(Folder, "service.txt"); } }
        public static string LogFile { get { return Path.Combine(Folder, "service.log"); } }

        public static bool Installed
        {
            get
            {
                foreach (ServiceController s in ServiceController.GetServices())
                    if (s.ServiceName == Name) return true;
                return false;
            }
        }

        /// <summary>Version of the copy the service runs, or null if it cannot be read.</summary>
        public static string InstalledVersion
        {
            get { return File.Exists(Exe) ? FileVersionInfo.GetVersionInfo(Exe).FileVersion : null; }
        }

        /// <summary>Runs this program as administrator. False if refused or failed.</summary>
        public static bool Elevate(string arguments)
        {
            try
            {
                ProcessStartInfo info = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, arguments);
                info.UseShellExecute = true;
                info.Verb = "runas";
                using (Process p = Process.Start(info))
                {
                    p.WaitForExit();
                    return p.ExitCode == 0;
                }
            }
            catch (Win32Exception) { return false; }   // the user pressed "No"
        }

        public static bool RequestInstall(string password, string address)
        {
            // Hand the settings over in a file, never on the command line.
            string temp = Path.GetTempFileName();
            try
            {
                File.WriteAllText(temp, Encode(password, address));
                return Elevate("--install \"" + temp + "\"");
            }
            finally { File.Delete(temp); }
        }

        private static string Encode(string password, string address)
        {
            return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null,
                DataProtectionScope.LocalMachine)) + "\n" + address;
        }

        public static void Install(string handover)
        {
            string config = File.ReadAllText(handover);
            Remove();
            Directory.CreateDirectory(Folder);
            Retry(delegate { File.Copy(Assembly.GetExecutingAssembly().Location, Exe, true); });
            File.WriteAllText(Config, config);

            // The password file is readable by SYSTEM and administrators only.
            FileSecurity security = new FileSecurity();
            security.SetAccessRuleProtection(true, false);
            foreach (WellKnownSidType who in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
                security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(who, null),
                    FileSystemRights.FullControl, AccessControlType.Allow));
            File.SetAccessControl(Config, security);

            Sc("create " + Name + " binPath= \"\\\"" + Exe + "\\\" --service\" start= auto DisplayName= \"so8uj Mouse Share\"");
            Sc("failure " + Name + " reset= 60 actions= restart/5000/restart/5000/restart/5000");
            Sc("start " + Name);
        }

        public static void Remove()
        {
            if (!Installed) return;
            using (ServiceController s = new ServiceController(Name))
            {
                if (s.Status != ServiceControllerStatus.Stopped)
                {
                    s.Stop();
                    s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
                }
            }
            Sc("delete " + Name);
        }

        public static void Uninstall()
        {
            Remove();
            if (Directory.Exists(Folder)) Retry(delegate { Directory.Delete(Folder, true); });
        }

        private static void Retry(Action action)
        {
            for (int i = 0; ; i++)
            {
                try { action(); return; }
                catch (Exception)
                {
                    if (i >= 20) throw;
                    Thread.Sleep(250);   // the old process may still be closing
                }
            }
        }

        private static void Sc(string arguments)
        {
            Run(Path.Combine(Environment.SystemDirectory, "sc.exe"), arguments);
        }

        private static string Run(string file, string arguments)
        {
            ProcessStartInfo info = new ProcessStartInfo(file, arguments);
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = true;
            using (Process p = Process.Start(info))
            {
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                return output;
            }
        }

        // ---- firewall -----------------------------------------------------

        public enum Firewall { NotSet, Allowed, Blocked, Unknown }

        /// <summary>What Windows Firewall says about incoming connections to this exe.</summary>
        public static Firewall FirewallState()
        {
            try
            {
                string exe = Assembly.GetExecutingAssembly().Location;
                dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
                Firewall state = Firewall.NotSet;
                foreach (dynamic rule in policy.Rules)
                {
                    string program = rule.ApplicationName as string;
                    if (!string.Equals(program, exe, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!(bool)rule.Enabled || (int)rule.Direction != 1 /* incoming */) continue;
                    if ((int)rule.Action == 0) return Firewall.Blocked;   // block beats allow
                    state = Firewall.Allowed;
                }
                return state;
            }
            catch (Exception) { return Firewall.Unknown; }
        }

        /// <summary>Needs administrator. Replaces every rule for this exe.</summary>
        public static void SetFirewall(bool allow)
        {
            string netsh = Path.Combine(Environment.SystemDirectory, "netsh.exe");
            string program = "program=\"" + Assembly.GetExecutingAssembly().Location + "\"";
            Run(netsh, "advfirewall firewall delete rule name=all " + program);
            Run(netsh, "advfirewall firewall add rule name=\"so8uj Mouse Share\" dir=in " + program +
                       " enable=yes profile=any " + (allow ? "action=allow remoteip=localsubnet" : "action=block"));
        }

        // ---- the agent ----------------------------------------------------

        public static void RunAgent()
        {
            string[] lines = File.ReadAllText(Config).Split('\n');
            string password = Encoding.UTF8.GetString(ProtectedData.Unprotect(
                Convert.FromBase64String(lines[0]), null, DataProtectionScope.LocalMachine));
            Native.MakeDpiAware();
            using (Client client = new Client(new ServiceDesktop(), password,
                lines.Length > 1 ? lines[1].Trim() : "", Environment.MachineName))
            {
                client.Log += WriteLog;
                client.Start();
                Thread.Sleep(Timeout.Infinite);
            }
        }

        private static void WriteLog(string text)
        {
            try
            {
                if (File.Exists(LogFile) && new FileInfo(LogFile).Length > 200000) File.Delete(LogFile);
                File.AppendAllText(LogFile, DateTime.Now.ToString("HH:mm:ss") + "  " + text + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Keeps one SYSTEM agent running in whichever session is on the screen.</summary>
    internal sealed class Service : ServiceBase
    {
        private readonly ManualResetEvent stopping = new ManualResetEvent(false);
        private Thread worker;
        private Process agent;

        public Service() { ServiceName = ServiceSetup.Name; }

        protected override void OnStart(string[] args)
        {
            worker = new Thread(Watch);
            worker.Start();
        }

        protected override void OnStop()
        {
            stopping.Set();
            worker.Join(5000);
        }

        private void Watch()
        {
            uint session = 0;
            do
            {
                try
                {
                    uint current = WTSGetActiveConsoleSessionId();
                    if (current != 0xFFFFFFFF && (agent == null || agent.HasExited || current != session))
                    {
                        Kill();
                        agent = Launch(current);
                        session = current;
                    }
                }
                catch (Exception e) { EventLog.WriteEntry(e.Message, EventLogEntryType.Warning); }
            }
            while (!stopping.WaitOne(2000));
            Kill();
        }

        private void Kill()
        {
            if (agent == null) return;
            try { if (!agent.HasExited) agent.Kill(); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
            agent = null;
        }

        private static Process Launch(uint session)
        {
            IntPtr mine = IntPtr.Zero, copy = IntPtr.Zero;
            try
            {
                Check(OpenProcessToken(Process.GetCurrentProcess().Handle, 0xF01FF, out mine));
                Check(DuplicateTokenEx(mine, 0xF01FF, IntPtr.Zero, 2, 1, out copy));
                Check(SetTokenInformation(copy, 12 /* TokenSessionId */, ref session, 4));

                STARTUPINFO si = new STARTUPINFO();
                si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
                si.lpDesktop = @"winsta0\default";
                PROCESS_INFORMATION pi;
                string exe = Assembly.GetExecutingAssembly().Location;
                Check(CreateProcessAsUser(copy, exe, "\"" + exe + "\" --agent", IntPtr.Zero, IntPtr.Zero, false,
                    0x08000000 /* CREATE_NO_WINDOW */, IntPtr.Zero, Path.GetDirectoryName(exe), ref si, out pi));
                Process p = Process.GetProcessById(pi.dwProcessId);
                CloseHandle(pi.hThread);
                CloseHandle(pi.hProcess);
                return p;
            }
            finally
            {
                if (mine != IntPtr.Zero) CloseHandle(mine);
                if (copy != IntPtr.Zero) CloseHandle(copy);
            }
        }

        private static void Check(bool ok)
        {
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

        [DllImport("kernel32.dll")]
        private static extern uint WTSGetActiveConsoleSessionId();
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attributes, int level, int type, out IntPtr copy);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool SetTokenInformation(IntPtr token, int infoClass, ref uint info, int length);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcessAsUser(IntPtr token, string application, string commandLine,
            IntPtr processAttributes, IntPtr threadAttributes, bool inherit, uint flags, IntPtr environment,
            string directory, ref STARTUPINFO startup, out PROCESS_INFORMATION info);
    }

    /// <summary>Like WindowsDesktop, but follows whichever desktop has input (normal or lock screen).</summary>
    internal sealed class ServiceDesktop : IDesktop
    {
        [ThreadStatic]
        private static IntPtr desktop;

        [DllImport("user32.dll")]
        private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")]
        private static extern bool SetThreadDesktop(IntPtr handle);
        [DllImport("user32.dll")]
        private static extern bool CloseDesktop(IntPtr handle);

        private static void Attach()
        {
            IntPtr now = OpenInputDesktop(0, false, 0x10000000 /* GENERIC_ALL */);
            if (now == IntPtr.Zero) return;
            if (SetThreadDesktop(now))
            {
                if (desktop != IntPtr.Zero) CloseDesktop(desktop);
                desktop = now;
            }
            else CloseDesktop(now);
        }

        public Rectangle Screen { get { Attach(); return Native.VirtualScreen(); } }
        public Point Cursor { get { Attach(); return Native.CursorPosition(); } }
        public void SetCursor(int x, int y) { Attach(); Native.SetCursorPos(x, y); }
        public void MoveMouse(int x, int y) { Attach(); Native.MoveTo(x, y); }
        public void Mouse(uint flags, int data) { Attach(); Native.Mouse(flags, data, 0, 0); }
        public void Key(int vk, int scan, bool extended, bool down) { Attach(); Native.Key(vk, scan, extended, down); }
        public void SetShield(bool on) { }   // only the Main PC needs it
        private bool linked, controlled;

        public void Linked(bool on)
        {
            linked = on;
            PointerOverlay.Set(linked, controlled);
        }

        public void ForcePointer(bool on)
        {
            controlled = on;
            Attach();
            Native.ForcePointer(on);
            PointerOverlay.Set(linked, controlled);
        }

        public string Describe()
        {
            Attach();
            return "Version " + Application.ProductVersion + " (service)" + (controlled ? ", controlled" : ", waiting") +
                ", " + PointerOverlay.Describe() + ", Mouse Keys " + (Native.MouseKeysOn() ? "on" : "off");
        }

        public string GetClipboard()
        {
            string text = null;
            Sta(delegate { if (Clipboard.ContainsText()) text = Clipboard.GetText(); });
            return text != null && text.Length <= 500000 ? text : null;
        }

        public void SetClipboard(string text)
        {
            if (!string.IsNullOrEmpty(text)) Sta(delegate { Clipboard.SetText(text); });
        }

        private static void Sta(Action action)
        {
            Thread t = new Thread(delegate()
            {
                try { action(); }
                catch (ExternalException) { }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            t.Join(1000);
        }
    }
}
