using System;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("so8uj Mouse Share")]
[assembly: AssemblyProduct("so8uj Mouse Share")]
[assembly: AssemblyDescription("Share one keyboard and mouse between PCs - https://so8uj.com")]
[assembly: AssemblyCompany("Sobuj (so8uj)")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Sobuj")]
[assembly: AssemblyVersion("1.4.1.0")]
[assembly: AssemblyFileVersion("1.4.1.0")]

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
            using (new Mutex(true, "so8uj.MouseShare", out first))
            {
                if (!first)
                {
                    MessageBox.Show("Mouse Share is already running. Look in the system tray.", Title);
                    return 0;
                }
                Native.MakeDpiAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                MainForm form = new MainForm(Array.IndexOf(args, "--minimized") >= 0);
                Application.Run(new ApplicationContext(form));
            }
            return 0;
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
