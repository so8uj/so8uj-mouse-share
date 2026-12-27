using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Forms;
using Microsoft.Win32;

namespace So8uj.MouseShare
{
    internal sealed class MainForm : Form
    {
        private readonly Settings settings = Settings.Load();
        private readonly WindowsDesktop desktop;
        private Host host;
        private Hooks hooks;
        private Client client;
        private bool quitting, clientConnected;
        private readonly bool startHidden;

        private readonly FlatButton mainButton = new FlatButton(), otherButton = new FlatButton(),
            showButton = new FlatButton(), copyButton = new FlatButton(), startButton = new FlatButton();
        private readonly Input passwordInput = new Input(), addressInput = new Input();
        private readonly TextBox passwordBox, addressBox;
        private readonly CheckBox lockScreen = new CheckBox();
        private readonly Label firewallLabel = new Label();
        private readonly FlatButton allowButton = new FlatButton(), blockButton = new FlatButton(), logButton = new FlatButton();
        private readonly Timer serviceTimer = new Timer();
        private bool serviceMode = ServiceSetup.Installed, changingService;
        private readonly Label addressLabel = new Label(), hint = new Label(), layoutHint = new Label();
        private readonly StatusPill status = new StatusPill();
        private readonly ArrangeView screens = new ArrangeView();
        private readonly CheckBox autoStart = new CheckBox();
        private readonly ListBox log = new ListBox();
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly Timer copiedTimer = new Timer();

        public MainForm(bool startHidden)
        {
            this.startHidden = startHidden;
            desktop = new WindowsDesktop(this);
            passwordBox = passwordInput.Box;
            addressBox = addressInput.Box;
            BuildUi();
            SystemEvents.SessionSwitch += OnSessionSwitch;
        }

        // ---- UI -----------------------------------------------------------

        private void BuildUi()
        {
            SuspendLayout();
            Text = Program.Title + " " + Application.ProductVersion;
            Font = new Font("Segoe UI", 9.5f);
            ClientSize = new Size(700, 640);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            Icon = AppIcon();

            Header header = new Header();
            header.SetBounds(0, 0, 700, 84);
            status.SetBounds(484, 27, 198, 30);
            header.Controls.Add(status);
            Controls.Add(header);

            // Card 1: how this PC takes part.
            Card setup = NewCard(16, 96, 668, 188);
            mainButton.Text = "Main PC  (has the keyboard and mouse)";
            mainButton.SetBounds(16, 14, 316, 36);
            mainButton.Click += delegate { SetRole(true); };
            otherButton.Text = "Other PC  (controlled by Main)";
            otherButton.SetBounds(336, 14, 316, 36);
            otherButton.Click += delegate { SetRole(false); };

            setup.Controls.Add(Text_("Password (same on every PC)", 16, 62, 250, 20, Font, Theme.Muted));
            passwordInput.SetBounds(16, 83, 232, 33);
            passwordBox.Text = settings.Password;
            passwordBox.UseSystemPasswordChar = true;

            showButton.Text = "Show";
            showButton.SetBounds(254, 83, 62, 33);
            showButton.Click += delegate
            {
                passwordBox.UseSystemPasswordChar = !passwordBox.UseSystemPasswordChar;
                showButton.Text = passwordBox.UseSystemPasswordChar ? "Show" : "Hide";
            };
            copyButton.Text = "Copy";
            copyButton.SetBounds(320, 83, 70, 33);
            copyButton.Click += delegate { CopyPassword(); };
            copiedTimer.Interval = 1500;
            copiedTimer.Tick += delegate { copiedTimer.Stop(); copyButton.Text = "Copy"; };

            addressLabel.Text = "Main PC IP (optional)";
            addressLabel.ForeColor = Theme.Muted;
            addressLabel.SetBounds(406, 62, 180, 18);
            addressInput.SetBounds(406, 83, 140, 33);
            addressBox.Text = settings.Address;

            startButton.SetBounds(560, 82, 92, 34);
            startButton.Font = new Font("Segoe UI Semibold", 10f);
            startButton.Click += delegate { if (Running) StopSharing(); else StartSharing(); };

            hint.SetBounds(16, 128, 636, 46);
            hint.ForeColor = Theme.Muted;
            setup.Controls.AddRange(new Control[] { mainButton, otherButton, passwordInput, showButton, copyButton,
                addressLabel, addressInput, startButton, hint });

            // Card 2: screen arrangement.
            Card arrange = NewCard(16, 296, 668, 180);
            arrange.Controls.Add(Text_("Screen arrangement", 16, 12, 200, 22, new Font("Segoe UI Semibold", 10.5f), Theme.Text));
            layoutHint.SetBounds(230, 14, 422, 20);
            layoutHint.TextAlign = ContentAlignment.TopRight;
            layoutHint.ForeColor = Theme.Muted;
            screens.SetBounds(8, 44, 652, 124);
            screens.Moved += delegate(string name, int index)
            {
                if (host != null) { host.Place(name, index); return; }
                List<string> order = SavedOrder();
                order.Remove(name);
                order.Insert(index, name);
                settings.Order = order;
                settings.Save();
            };
            screens.Removed += delegate(string name)
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (host != null) host.Forget(name);
                    else { settings.Order.Remove(name); settings.Save(); RefreshScreens(); }
                });
            };
            arrange.Controls.Add(layoutHint);
            arrange.Controls.Add(screens);

            // Card 3: what happened.
            Card activity = NewCard(16, 488, 668, 108);
            activity.Controls.Add(Text_("Activity", 16, 10, 70, 22, new Font("Segoe UI Semibold", 10.5f), Theme.Text));
            log.SetBounds(16, 36, 636, 64);
            log.IntegralHeight = false;
            log.BorderStyle = BorderStyle.None;
            log.ForeColor = Theme.Muted;
            log.HorizontalScrollbar = true;
            activity.Controls.Add(log);

            firewallLabel.SetBounds(230, 11, 260, 20);
            firewallLabel.TextAlign = ContentAlignment.TopRight;
            allowButton.Text = "Allow";
            allowButton.SetBounds(500, 6, 74, 28);
            allowButton.Click += delegate { ChangeFirewall(true); };
            blockButton.Text = "Block";
            blockButton.SetBounds(578, 6, 74, 28);
            blockButton.Click += delegate { ChangeFirewall(false); };
            logButton.Text = "Copy log";
            logButton.SetBounds(92, 6, 86, 28);
            logButton.Click += delegate
            {
                string[] lines = new string[log.Items.Count];
                for (int i = 0; i < lines.Length; i++) lines[i] = log.Items[i].ToString();
                if (lines.Length == 0) return;
                try { Clipboard.SetText(string.Join(Environment.NewLine, lines)); AddLog("Log copied."); }
                catch (System.Runtime.InteropServices.ExternalException) { AddLog("Clipboard is busy, try again."); }
            };
            activity.Controls.AddRange(new Control[] { logButton, firewallLabel, allowButton, blockButton });

            autoStart.Text = "Start with Windows";
            autoStart.SetBounds(20, 606, 160, 24);
            autoStart.Checked = Settings.StartsWithWindows;
            autoStart.CheckedChanged += delegate
            {
                Settings.StartsWithWindows = autoStart.Checked;
                settings.Save();
            };
            Controls.Add(autoStart);
            lockScreen.Text = "Work on lock screen";
            lockScreen.SetBounds(180, 606, 170, 24);
            lockScreen.Checked = serviceMode;
            lockScreen.CheckedChanged += delegate { ChangeService(); };
            Controls.Add(lockScreen);
            serviceTimer.Interval = 2000;
            serviceTimer.Tick += delegate { ShowServiceLog(); };
            serviceTimer.Enabled = serviceMode;
            Controls.Add(Text_("by Sobuj", 388, 609, 70, 20, Font, Theme.Muted));
            Link("so8uj.com", "https://so8uj.com", 468);
            Link("GitHub", "https://github.com/so8uj", 556);
            Link("Facebook", "https://facebook.com/so8uj", 618);

            ContextMenu menu = new ContextMenu();
            menu.MenuItems.Add("Open", delegate { Restore(); });
            menu.MenuItems.Add("Exit", delegate { quitting = true; Close(); });
            tray.ContextMenu = menu;
            tray.Icon = Icon;
            tray.Text = Program.Title;
            tray.Visible = true;
            tray.DoubleClick += delegate { Restore(); };

            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            RefreshUi();
        }

        private Card NewCard(int x, int y, int w, int h)
        {
            Card c = new Card();
            c.SetBounds(x, y, w, h);
            Controls.Add(c);
            return c;
        }

        private static Label Text_(string text, int x, int y, int w, int h, Font font, Color color)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = font;
            l.ForeColor = color;
            l.SetBounds(x, y, w, h);
            return l;
        }

        private void Link(string text, string url, int x)
        {
            LinkLabel l = new LinkLabel();
            l.Text = text;
            l.LinkColor = Theme.Accent;
            l.LinkBehavior = LinkBehavior.HoverUnderline;
            l.AutoSize = true;
            l.Location = new Point(x, 609);
            l.LinkClicked += delegate { Process.Start(url); };
            Controls.Add(l);
        }

        private void CopyPassword()
        {
            if (passwordBox.Text.Length == 0) return;
            try
            {
                Clipboard.SetText(passwordBox.Text);
                copyButton.Text = "Copied";
            }
            catch (System.Runtime.InteropServices.ExternalException) { copyButton.Text = "Busy"; }
            copiedTimer.Stop();
            copiedTimer.Start();
        }

        /// <summary>The service runs its own copy of the app, which a new download does not replace.</summary>
        private void CheckServiceVersion()
        {
            if (!serviceMode || ServiceSetup.InstalledVersion == Application.ProductVersion) return;
            string old = ServiceSetup.InstalledVersion ?? "unknown";
            AddLog("The background service still runs version " + old + ".");
            if (MessageBox.Show(this, "The lock screen service still runs version " + old + ".\n\n" +
                    "Update it to " + Application.ProductVersion + " now? Windows will ask for administrator permission.",
                    Program.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            if (ServiceSetup.RequestInstall(settings.Password, settings.Address)) AddLog("Background service updated.");
            else AddLog("Service not updated (administrator permission is needed).");
            serviceMode = ServiceSetup.Installed;
            RefreshUi();
        }

        private ServiceSetup.Firewall ShowFirewall()
        {
            ServiceSetup.Firewall state = ServiceSetup.FirewallState();
            bool allowed = state == ServiceSetup.Firewall.Allowed, blocked = state == ServiceSetup.Firewall.Blocked;
            firewallLabel.Text = "Firewall: " + (allowed ? "Allowed" : blocked ? "Blocked"
                : state == ServiceSetup.Firewall.NotSet ? "Not set" : "Unknown");
            firewallLabel.ForeColor = allowed ? Theme.Green : blocked ? Theme.Red : Theme.Amber;
            return state;
        }

        private void ChangeFirewall(bool allow)
        {
            bool done = ServiceSetup.Elevate("--firewall " + (allow ? "allow" : "block"));
            ServiceSetup.Firewall now = ShowFirewall();
            if (!done) AddLog("Firewall not changed (administrator permission is needed).");
            else if (allow && now == ServiceSetup.Firewall.Allowed) AddLog("Firewall now allows the other PCs.");
            else if (!allow && now == ServiceSetup.Firewall.Blocked) AddLog("Firewall now blocks incoming connections.");
            else AddLog("Windows did not apply the change. An antivirus or company policy may control the firewall.");
        }

        /// <summary>Installs or removes the service that also works on the lock screen.</summary>
        private void ChangeService()
        {
            if (changingService) return;
            bool wanted = lockScreen.Checked;
            if (wanted && passwordBox.Text.Trim().Length < 8)
                MessageBox.Show(this, "Type the Main PC's password first.", Program.Title);
            else if (wanted)
            {
                if (Running) StopSharing();
                settings.Password = passwordBox.Text.Trim();
                settings.Address = addressBox.Text.Trim();
                settings.Save();
                string address = settings.Address.Length > 0 ? settings.Address : "";
                if (ServiceSetup.RequestInstall(settings.Password, address)) AddLog("Background service installed.");
                else AddLog("Service not installed (administrator permission is needed).");
            }
            else if (ServiceSetup.Elevate("--uninstall")) AddLog("Background service removed.");

            serviceMode = ServiceSetup.Installed;
            changingService = true;
            lockScreen.Checked = serviceMode;
            changingService = false;
            serviceTimer.Enabled = serviceMode;
            RefreshUi();
        }

        private string serviceLog = "";

        private void ShowServiceLog()
        {
            try
            {
                string[] lines = File.ReadAllLines(ServiceSetup.LogFile);
                string all = string.Join("\n", lines);
                if (all == serviceLog) return;
                serviceLog = all;
                log.Items.Clear();
                for (int i = Math.Max(0, lines.Length - 50); i < lines.Length; i++) log.Items.Add(lines[i]);
                if (log.Items.Count > 0) log.TopIndex = log.Items.Count - 1;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void SetRole(bool main)
        {
            settings.IsMain = main;
            RefreshUi();
        }

        private static Icon AppIcon()
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                return new Icon(s, SystemInformation.IconSize);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.DarkTitleBar(Handle, Brand.Ink);
        }

        private void RefreshUi()
        {
            bool main = settings.IsMain;
            mainButton.Kind = main ? ButtonKind.Selected : ButtonKind.Secondary;
            otherButton.Kind = main ? ButtonKind.Secondary : ButtonKind.Selected;
            mainButton.Enabled = otherButton.Enabled = !Running;
            passwordBox.ReadOnly = addressBox.ReadOnly = Running;
            addressLabel.Visible = addressInput.Visible = !main;
            startButton.Text = Running ? "Stop" : "Start";
            startButton.Kind = Running ? ButtonKind.Danger : ButtonKind.Primary;
            lockScreen.Visible = !main || serviceMode;
            if (serviceMode)
            {
                mainButton.Enabled = otherButton.Enabled = startButton.Enabled = false;
                passwordBox.ReadOnly = addressBox.ReadOnly = true;
            }
            else startButton.Enabled = true;
            hint.Text = main
                ? "Press Start here first, then on the other PCs with the same password. This PC's IP: " + LocalAddresses() +
                  "\nCtrl+Alt+Home brings the mouse back at any time."
                : serviceMode
                    ? "The background service is running this PC, also on the lock screen.\nUntick \"Work on lock screen\" to change settings."
                    : "Start the Main PC first. Type its password here, then press Start.";
            layoutHint.Text = main ? "Drag a screen to move it left or right" : "";
            RefreshScreens();
            RefreshStatus();
        }

        private List<string> SavedOrder()
        {
            List<string> order = host != null ? host.Order : new List<string>(settings.Order);
            if (!order.Contains(Host.Self)) order.Insert(0, Host.Self);
            return order;
        }

        private void RefreshScreens()
        {
            List<ScreenItem> items = new List<ScreenItem>();
            if (settings.IsMain)
                foreach (string name in SavedOrder())
                {
                    ScreenItem item = new ScreenItem();
                    item.Key = name;
                    item.Self = name == Host.Self;
                    item.Title = item.Self ? Environment.MachineName : name;
                    item.Online = item.Self || (host != null && host.IsOnline(name));
                    item.Active = host != null && host.Target == name;
                    item.State = item.Self ? "This PC (Main)" : item.Active ? "Controlling" : item.Online ? "Connected" : "Offline";
                    items.Add(item);
                }
            screens.Text = "The arrangement is set on the Main PC.";
            screens.SetItems(items);
        }

        private void RefreshStatus()
        {
            if (serviceMode) status.Set("Background service", Theme.Green);
            else if (!Running) status.Set("Stopped", Theme.Muted);
            else if (host != null)
                status.Set(host.Target == Host.Self ? "Sharing" : "Controlling " + host.Target, Theme.Green);
            else if (clientConnected) status.Set("Connected", Theme.Green);
            else status.Set("Connecting...", Theme.Amber);
        }

        private static string LocalAddresses()
        {
            List<string> ips = new List<string>();
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.GetIPProperties().GatewayAddresses.Count == 0) continue;
                foreach (UnicastIPAddressInformation a in nic.GetIPProperties().UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork) ips.Add(a.Address.ToString());
            }
            return ips.Count == 0 ? "not connected to a network" : string.Join(", ", ips.ToArray());
        }

        private void AddLog(string text)
        {
            OnUi(delegate
            {
                log.Items.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + text);
                if (log.Items.Count > 200) log.Items.RemoveAt(0);
                log.TopIndex = log.Items.Count - 1;
                Settings.WriteLog(text);
            });
        }

        private void OnUi(MethodInvoker a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(a);
        }

        // ---- start / stop -------------------------------------------------

        private bool Running { get { return host != null || client != null; } }

        private void StartSharing()
        {
            if (serviceMode) return;   // the service is already connected
            string password = passwordBox.Text.Trim();
            if (password.Length < 8)
            {
                MessageBox.Show(this, "Use a password of at least 8 characters.", Program.Title);
                return;
            }
            settings.Password = password;
            settings.Address = addressBox.Text.Trim();
            try
            {
                if (settings.IsMain)
                {
                    ServiceSetup.Firewall firewall = ShowFirewall();
                    if (firewall == ServiceSetup.Firewall.NotSet) ChangeFirewall(true);
                    else if (firewall == ServiceSetup.Firewall.Blocked)
                        AddLog("The firewall BLOCKS other PCs. Press Allow to fix it.");
                    host = new Host(desktop, password, settings.Order);
                    host.Log += AddLog;
                    host.Changed += delegate
                    {
                        OnUi(delegate
                        {
                            if (host == null) return;
                            settings.Order = host.Order;
                            settings.Save();
                            RefreshScreens();
                            RefreshStatus();
                        });
                    };
                    host.Start();
                    hooks = new Hooks(host);
                    AddLog("Waiting for other PCs. If Windows Firewall asks, allow Private networks.");
                }
                else
                {
                    client = new Client(desktop, password, settings.Address, Environment.MachineName);
                    client.Log += AddLog;
                    client.LastAddress = settings.LastAddress;
                    client.Found += delegate(string ip)
                    {
                        OnUi(delegate { settings.LastAddress = ip; settings.Save(); });
                    };
                    client.Connected += delegate(bool up)
                    {
                        OnUi(delegate
                        {
                            clientConnected = up;
                            RefreshStatus();
                        });
                    };
                    client.Start();
                    AddLog("Started.");
                }
            }
            catch (Exception e)
            {
                StopSharing();
                MessageBox.Show(this, "Could not start: " + e.Message, Program.Title);
                return;
            }
            settings.Running = true;
            settings.Save();
            RefreshUi();
        }

        private void StopSharing()
        {
            Shutdown();
            settings.Running = false;
            settings.Save();
            AddLog("Stopped.");
            RefreshUi();
        }

        private void Shutdown()
        {
            if (hooks != null) hooks.Dispose();
            hooks = null;
            Host h = host;
            host = null;
            if (h != null) { settings.Order = h.Order; h.Dispose(); }
            if (client != null) client.Dispose();
            client = null;
            clientConnected = false;
            Native.ForcePointer(false);
            PointerOverlay.Set(false, false);
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            // Locking the Main PC (Win+L) must not leave input pointed at another PC.
            if (e.Reason == SessionSwitchReason.SessionLock && host != null) host.ForceHome();
        }

        // ---- window / tray ------------------------------------------------

        protected override void SetVisibleCore(bool value)
        {
            if (!IsHandleCreated)
            {
                CreateHandle();
                BeginInvoke((MethodInvoker)delegate { ShowFirewall(); });
                BeginInvoke((MethodInvoker)CheckServiceVersion);
                // Started by Windows (hidden) means: start sharing right away.
                if (settings.Running || startHidden) BeginInvoke((MethodInvoker)StartSharing);
                if (startHidden) value = false;
            }
            base.SetVisibleCore(value);
        }

        private void Restore()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // The close button only hides; "Exit" is in the tray menu.
            if (!quitting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                tray.ShowBalloonTip(2000, Program.Title, "Still running here. Right-click for Exit.", ToolTipIcon.Info);
                return;
            }
            Shutdown();
            settings.Save();
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            tray.Dispose();
            desktop.Dispose();
            base.OnFormClosing(e);
            Application.ExitThread();
        }
    }
}
