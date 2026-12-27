using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("so8uj Mouse Share")]
[assembly: AssemblyProduct("so8uj Mouse Share")]
[assembly: AssemblyDescription("Share one keyboard and mouse between PCs - https://so8uj.com")]
[assembly: AssemblyCompany("Sobuj (so8uj)")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Sobuj")]
[assembly: AssemblyVersion("1.4.6.0")]
[assembly: AssemblyFileVersion("1.4.6.0")]

namespace So8uj.MouseShare
{
    internal static class Program
    {
        public const string Title = "so8uj Mouse Share";

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] != "--minimized") return Background(args);
            bool first;
            using (Mutex mutex = new Mutex(true, "so8uj.MouseShare", out first))
            {
                if (!first && !ReplaceRunningCopy(mutex)) return 0;
                Native.MakeDpiAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                MainForm form = new MainForm(Array.IndexOf(args, "--minimized") >= 0);
                Application.Run(new ApplicationContext(form));
            }
            return 0;
        }

        /// <summary>
        /// The app stays in the tray when its window is closed, so starting a newer copy
        /// would otherwise leave the old one running without anyone noticing.
        /// </summary>
        private static bool ReplaceRunningCopy(Mutex mutex)
        {
            if (MessageBox.Show("Mouse Share is already running in the system tray (it may be an older version).\n\n" +
                    "Close it and open this version " + Application.ProductVersion + " instead?",
                    Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;

            Process me = Process.GetCurrentProcess();
            foreach (Process other in Process.GetProcesses())
            {
                if (other.Id == me.Id || other.SessionId != me.SessionId ||
                    !other.ProcessName.StartsWith("so8ujMouseShare", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    other.Kill();
                    other.WaitForExit(5000);
                }
                catch (Win32Exception) { }               // the service's copy: not ours to close
                catch (InvalidOperationException) { }    // already gone
            }
            try { if (mutex.WaitOne(3000)) return true; }
            catch (AbandonedMutexException) { return true; }
            MessageBox.Show("The other copy could not be closed. End it in Task Manager, then try again.", Title);
            return false;
        }

        /// <summary>The windowless modes: the service, its agent and the administrator tasks.</summary>
        private static int Background(string[] args)
        {
            try
            {
                if (args[0] == "--service") System.ServiceProcess.ServiceBase.Run(new Service());
                else if (args[0] == "--agent") ServiceSetup.RunAgent();
                else if (args[0] == "--install" && args.Length > 1) ServiceSetup.Install(args[1]);
                else if (args[0] == "--uninstall") ServiceSetup.Uninstall();
                else if (args[0] == "--firewall" && args.Length > 1) ServiceSetup.SetFirewall(args[1] == "allow");
                else return 2;
                return 0;
            }
            catch (Exception e)
            {
                if (args[0] == "--install" || args[0] == "--uninstall") MessageBox.Show(e.Message, Title);
                return 1;
            }
        }
    }
}
