// OSC Stats main window (C# 5, WinForms).
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace OscStats
{
    public class UiLog : TextWriter
    {
        public readonly ConcurrentQueue<string> Lines = new ConcurrentQueue<string>();
        StringBuilder buf = new StringBuilder();
        StreamWriter file;
        public string FileError;
        const int MaxPendingLines = 1000;
        public override Encoding Encoding { get { return Encoding.UTF8; } }

        public UiLog(string directory)
        {
            try
            {
                Directory.CreateDirectory(directory);
                string current = Path.Combine(directory, "log.txt"), old = Path.Combine(directory, "log_old.txt");
                if (File.Exists(old)) File.Delete(old);
                if (File.Exists(current)) File.Move(current, old);
                file = new StreamWriter(new FileStream(current, FileMode.Create, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false));
                file.AutoFlush = true;
                file.WriteLine("OSC Stats log started " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            }
            catch (Exception e) { FileError = e.Message; try { if (file != null) file.Dispose(); } catch { } file = null; }
        }

        void Enqueue(string line)
        {
            Lines.Enqueue(line);
            while (Lines.Count > MaxPendingLines) { string drop; if (!Lines.TryDequeue(out drop)) break; }
            if (file != null) try { file.WriteLine(line); } catch (Exception e) { FileError = e.Message; try { file.Dispose(); } catch { } file = null; }
        }
        public override void Write(char c)
        {
            lock (buf)
            {
                if (c == '\n') { Enqueue(buf.ToString().TrimEnd('\r')); buf.Length = 0; }
                else buf.Append(c);
            }
        }
        public override void WriteLine(string s) { lock (buf) { buf.Append(s); Enqueue(buf.ToString()); buf.Length = 0; } }
        protected override void Dispose(bool disposing)
        {
            if (disposing) lock (buf)
            {
                if (buf.Length > 0) { Enqueue(buf.ToString()); buf.Length = 0; }
                if (file != null) { try { file.Dispose(); } catch { } file = null; }
            }
            base.Dispose(disposing);
        }
    }

    public class ColorSwatch : ThemedControl
    {
        public Color Value;
        public ColorSwatch(Color c) { Value = c; Size = new Size(Theme.S(90), Theme.S(28)); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Theme.Smooth(g);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath p = Theme.Round(r, Theme.S(6)))
            {
                using (HatchBrush hb = new HatchBrush(HatchStyle.LargeCheckerBoard, Color.FromArgb(60, 60, 60), Color.FromArgb(90, 90, 90))) g.FillPath(hb, p);
                using (SolidBrush b = new SolidBrush(Value)) g.FillPath(b, p);
                using (Pen pen = new Pen(hover ? Theme.Accent : Theme.Border)) g.DrawPath(pen, p);
            }
        }
    }

    // Card with stacked "label ... control" rows.
    public class SettingsSection
    {
        public Card Card = new Card();
        int y;
        int W { get { return Card.Width; } }

        public SettingsSection(string title, string desc)
        {
            Card.Width = Theme.S(700);
            Label t = Ui.Label(title, Theme.Section, Theme.Text);
            t.Location = new Point(Theme.S(18), Theme.S(14));
            Card.Controls.Add(t);
            y = Theme.S(44);
            if (!string.IsNullOrEmpty(desc))
            {
                Label d = Ui.Label(desc, Theme.Small, Theme.Muted);
                d.MaximumSize = new Size(W - Theme.S(36), 0);
                d.Location = new Point(Theme.S(18), y - Theme.S(4));
                Card.Controls.Add(d);
                y += d.PreferredHeight + Theme.S(6);
            }
            y += Theme.S(4);
        }

        public T Row<T>(string label, string hint, T ctrl) where T : Control
        {
            int h = string.IsNullOrEmpty(hint) ? Theme.S(40) : Theme.S(50);
            Label l = Ui.Label(label, Theme.Body, Theme.Text);
            l.Location = new Point(Theme.S(18), y + (string.IsNullOrEmpty(hint) ? (h - Theme.S(20)) / 2 : Theme.S(6)));
            Card.Controls.Add(l);
            if (!string.IsNullOrEmpty(hint))
            {
                Label hl = Ui.Label(hint, Theme.Small, Theme.Muted);
                hl.Location = new Point(Theme.S(18), y + Theme.S(27));
                Card.Controls.Add(hl);
            }
            if (ctrl is Label) { Label cl = (Label)(Control)ctrl; cl.AutoSize = false; cl.Size = cl.PreferredSize; }
            ctrl.Location = new Point(W - Theme.S(18) - ctrl.Width, y + (h - ctrl.Height) / 2);
            ctrl.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            Card.Controls.Add(ctrl);
            y += h;
            return ctrl;
        }

        public T Wide<T>(T ctrl) where T : Control
        {
            ctrl.Location = new Point(Theme.S(18), y + Theme.S(4));
            ctrl.Width = W - Theme.S(36);
            ctrl.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Card.Controls.Add(ctrl);
            y += ctrl.Height + Theme.S(10);
            return ctrl;
        }

        public Label Text(string text)
        {
            Label l = Ui.Label(text, Theme.Body, Theme.Muted);
            l.AutoSize = true; l.MaximumSize = new Size(W - Theme.S(36), 0);
            l.Location = new Point(Theme.S(18), y + Theme.S(2));
            Card.Controls.Add(l);
            y += l.PreferredHeight + Theme.S(8);
            return l;
        }

        public Card Finish() { Card.Height = y + Theme.S(12); return Card; }
    }

    // Small themed dialog with up to three buttons; returns the clicked index (or -1).
    public class PromptDialog : Form
    {
        public int Choice = -1;
        public PromptDialog(string title, string message, string[] buttons)
        {
            Text = "OSC Stats"; Icon = Ui.MakeIcon(32);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; TopMost = true; ShowInTaskbar = true;
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = Theme.Body;
            int w = Theme.S(480), pad = Theme.S(22);
            Label t = Ui.Label(title, Theme.Section, Theme.Text); t.Location = new Point(pad, pad);
            Label m = Ui.Label(message, Theme.Body, Theme.Muted);
            m.MaximumSize = new Size(w - pad * 2, 0); m.Location = new Point(pad, pad + Theme.S(34));
            t.BackColor = Theme.Bg; m.BackColor = Theme.Bg;
            Controls.Add(t); Controls.Add(m);
            int y = m.Top + m.PreferredHeight + Theme.S(22);
            int x = w - pad;
            for (int i = buttons.Length - 1; i >= 0; i--)
            {
                FlatButton b = new FlatButton(buttons[i], i == 0);
                b.Height = Theme.S(32);
                x -= b.Width; b.Location = new Point(x, y); x -= Theme.S(8);
                int idx = i;
                b.Click += delegate { Choice = idx; Close(); };
                Controls.Add(b);
            }
            ClientSize = new Size(w, y + Theme.S(32) + pad);
        }

        public static int Ask(IWin32Window owner, string title, string message, params string[] buttons)
        {
            using (PromptDialog d = new PromptDialog(title, message, buttons))
            {
                if (owner != null && ((Form)owner).Visible) d.ShowDialog(owner); else d.ShowDialog();
                return d.Choice;
            }
        }
    }

    public class MainForm : Form
    {
        volatile bool lhmBusy;

        // Offers to install / start LibreHardwareMonitor when it isn't reachable.
        // manual = from the Options button (always asks, even if "don't ask again" was chosen).
        void CheckLhm(bool manual)
        {
            if (lhmBusy) return;
            if (!manual && (!store.GetBool("libreHardwareMonitor.enabled", true) || !store.GetBool("ui.askInstallLhm", true))) return;
            string url = store.GetStr("libreHardwareMonitor.url", "http://127.0.0.1:8085/data.json");
            string baseDir = engine.BaseDir;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                bool reachable = LhmSetup.IsReachable(url);
                bool running = LhmSetup.IsRunning();
                string exe = reachable ? null : LhmSetup.FindExe(baseDir);
                BeginInvoke((Action)delegate { LhmPrompt(manual, url, reachable, running, exe); });
            });
        }

        void DontAskLhm() { store.Set("ui.askInstallLhm", false); ScheduleSave(); }

        void LhmPrompt(bool manual, string url, bool reachable, bool running, string exe)
        {
            const string why = "OSC Stats uses LibreHardwareMonitor (free, open source) for CPU temperature, CPU power, clocks and other sensors. Everything else works without it.";
            if (reachable)
            {
                if (manual) PromptDialog.Ask(this, "LibreHardwareMonitor is connected", "Sensors are being read from " + url + ".", "OK");
                return;
            }
            if (running)
            {
                int r = PromptDialog.Ask(this, "Turn on LibreHardwareMonitor's web server",
                    "LibreHardwareMonitor is running, but OSC Stats can't reach it.\n\nIn LibreHardwareMonitor, open Options → Remote Web Server and tick “Run”. Use port " +
                    PortOf(url) + ".", "OK", "Don't ask again");
                if (r == 1) DontAskLhm();
                return;
            }
            if (exe != null)
            {
                int r = PromptDialog.Ask(this, "Start LibreHardwareMonitor?",
                    why + "\n\nIt's installed but not running. Windows will ask for administrator permission, because it reads hardware sensors.",
                    "Start it", "Not now", "Don't ask again");
                if (r == 0) { try { LhmSetup.Configure(exe, url); } catch (Exception e) { Engine.Log("Couldn't configure LibreHardwareMonitor: " + e.Message); } LhmSetup.Start(exe); }
                if (r == 2) DontAskLhm();
                return;
            }
            int c = PromptDialog.Ask(this, "Install LibreHardwareMonitor?",
                why + "\n\nOSC Stats can install it for you with winget (Windows Package Manager), turn on its web server and start it. Windows will ask for administrator permission.",
                "Install", "Not now", "Don't ask again");
            if (c == 2) { DontAskLhm(); return; }
            if (c != 0) return;

            lhmBusy = true;
            Engine.Log("Installing LibreHardwareMonitor with winget…");
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string result = null;
                try
                {
                    if (!LhmSetup.HasWinget()) result = "nowinget";
                    else if (!LhmSetup.Install()) result = "failed";
                    else
                    {
                        string found = LhmSetup.FindExe(engine.BaseDir);
                        if (found == null) result = "notfound";
                        else
                        {
                            LhmSetup.Configure(found, url);
                            Engine.Log("LibreHardwareMonitor installed. Starting it…");
                            LhmSetup.Start(found);
                            result = "ok";
                        }
                    }
                }
                catch (Exception e) { Engine.Log("Install error: " + e.Message); result = "failed"; }
                lhmBusy = false;
                BeginInvoke((Action)delegate
                {
                    if (result == "ok") return;
                    string msg = result == "nowinget"
                        ? "winget (Windows Package Manager) isn't available on this PC. You can download LibreHardwareMonitor from its GitHub releases page instead. Then start it and turn on Options → Remote Web Server."
                        : "The install didn't finish. The log on the Options tab shows what winget said. You can also download LibreHardwareMonitor from its GitHub releases page.";
                    if (PromptDialog.Ask(this, "Couldn't install LibreHardwareMonitor", msg, "Open download page", "Close") == 0)
                        try { Process.Start(LhmSetup.ReleasesUrl); } catch { }
                });
            });
        }

        static int PortOf(string url) { try { return new Uri(url).Port; } catch { return 8085; } }

        Engine engine;
        ConfigStore store;
        UiLog log;
        Timer saveTimer = new Timer(), uiTimer = new Timer();
        bool exiting, loading;

        TabButton[] tabs;
        FlowLayoutPanel[] pages;
        FlowLayoutPanel statsPage;
        ToggleSwitch sendSwitch, overlaySwitch;
        FlatButton pauseBtn;
        ToggleSwitch autoLaunchSwitch;
        Control keybindsSection;

        void OpenSteamVrBindings()
        {
            engine.OpenBindings(true);
            if (!engine.VrConnected)
                PromptDialog.Ask(this, "SteamVR isn't running", "Start SteamVR first; the keybinds open in SteamVR's Controller Bindings screen.", "OK");
        }

        // Sidebar "Keybinds" button: jump to the Keybinds section on the Options tab.
        void ShowKeybinds()
        {
            ShowFromTray();
            SelectTab(8);
            if (keybindsSection != null) pages[8].ScrollControlIntoView(keybindsSection);
        }
        int autoLaunchGrace = 4;
        Label chatPreview, chatCount, overlayPreview, adminLabel;
        Label stVrchat, stSteamVr, stLhm, stFps, stVd;
        Pill[] modePills;
        TextBox logBox, lastFocused;
        NotifyIcon tray;
        Icon themedWindowIcon, themedTrayIcon;
        ToolStripMenuItem traySend, trayOverlay;
        HashSet<string> expanded = new HashSet<string>();

        public MainForm(Engine engine, ConfigStore store, UiLog log)
        {
            this.engine = engine; this.store = store; this.log = log;
            Text = "OSC Stats";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = Theme.Body;
            ApplyThemeIcons(Theme.Accent, Theme.Bg);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Theme.S(1260), Theme.S(760));
            MinimumSize = new Size(Theme.S(900), Theme.S(560));
            DoubleBuffered = true;

            saveTimer.Interval = 400;
            saveTimer.Tick += delegate { saveTimer.Stop(); SaveNow(); };
            uiTimer.Interval = 250;
            uiTimer.Tick += delegate { RefreshLive(); };

            Panel content = new Panel(); content.Dock = DockStyle.Fill; content.BackColor = Theme.Bg;
            Controls.Add(content);
            Controls.Add(BuildSidebar());
            Controls.Add(BuildHeader());

            pages = new FlowLayoutPanel[] { NewPage(), NewPage(), NewPage(), NewPage(), NewPage(), NewPage(), NewPage(), NewPage(), NewPage() };
            foreach (FlowLayoutPanel p in pages) content.Controls.Add(p);
            statsPage = pages[0];
            loading = true;
            BuildStatsPage();
            BuildOverlayPage(pages[1]);
            BuildDevicesPage(pages[2]);
            BuildTrackingPage(pages[3]);
            BuildPlayspacePage(pages[4]);
            BuildChatPage(pages[5]);
            BuildVrchatPage(pages[6]);
            BuildDiscordPage(pages[7]);
            BuildOptionsPage(pages[8]);
            loading = false;
            SelectTab(0);

            BuildTray();
            uiTimer.Start();
        }

        // ------------------------------------------------------------ layout helpers
        FlowLayoutPanel NewPage()
        {
            FlowLayoutPanel p = new FlowLayoutPanel();
            p.Dock = DockStyle.Fill; p.FlowDirection = FlowDirection.TopDown; p.WrapContents = false;
            p.AutoScroll = true; p.BackColor = Theme.Bg; p.Padding = new Padding(Theme.S(18), Theme.S(16), Theme.S(10), Theme.S(16));
            p.Visible = false;
            p.Resize += delegate { FitWidths(p); };
            p.ControlAdded += delegate { FitWidths(p); };
            return p;
        }

        static void FitWidths(FlowLayoutPanel p)
        {
            int w = p.ClientSize.Width - p.Padding.Horizontal - Theme.S(4);
            if (w < 200) return;
            p.SuspendLayout();
            foreach (Control c in p.Controls) { c.Width = w; c.Margin = new Padding(0, 0, 0, Theme.S(10)); }
            p.ResumeLayout();
        }

        void SelectTab(int i)
        {
            for (int k = 0; k < tabs.Length; k++) { tabs[k].Selected = k == i; tabs[k].Invalidate(); pages[k].Visible = k == i; }
            FitWidths(pages[i]);
        }

        void ScheduleSave() { if (loading) return; saveTimer.Stop(); saveTimer.Start(); }

        void SaveNow()
        {
            try { store.Save(); }
            catch (Exception e) { Engine.Log("Could not save config.json: " + e.Message); }
        }

        // ------------------------------------------------------------ header
        Control BuildHeader()
        {
            Panel h = new Panel(); h.Dock = DockStyle.Top; h.Height = Theme.S(64); h.BackColor = Theme.Header;

            Label small = Ui.Label("VRCHAT OSC", Theme.SmallBold, Theme.Accent);
            small.Location = new Point(Theme.S(20), Theme.S(12));
            Label brand = Ui.Label("OSC Stats", Theme.Brand, Theme.Text);
            brand.Location = new Point(Theme.S(17), Theme.S(26));
            h.Controls.Add(small); h.Controls.Add(brand);

            string[] names = { "Stats", "Overlay", "Devices", "Tracking", "Playspace", "Chat", "VRChat", "Discord", "Options" };
            tabs = new TabButton[names.Length];
            int x = Theme.S(170);
            for (int i = 0; i < names.Length; i++)
            {
                TabButton t = new TabButton(names[i]);
                t.Location = new Point(x, 0);
                int idx = i;
                t.Click += delegate { SelectTab(idx); };
                h.Controls.Add(t);
                tabs[i] = t;
                x += t.Width;
            }

            Label sendLbl = Ui.Label("Send to VRChat", Theme.Body, Theme.Text);
            sendSwitch = new ToggleSwitch(); sendSwitch.Checked = true;
            sendSwitch.CheckedChanged += delegate { engine.ChatboxOn = sendSwitch.Checked; };
            h.Controls.Add(sendLbl); h.Controls.Add(sendSwitch);
            FlatButton quitBtn = new FlatButton("✕  Quit", false);
            quitBtn.ForeColor = Theme.Danger;
            quitBtn.Click += delegate { QuitApp(); };
            h.Controls.Add(quitBtn);
            h.Resize += delegate
            {
                sendSwitch.Location = new Point(h.Width - Theme.S(20) - sendSwitch.Width, (h.Height - sendSwitch.Height) / 2);
                sendLbl.Location = new Point(sendSwitch.Left - Theme.S(10) - sendLbl.PreferredWidth, (h.Height - sendLbl.PreferredHeight) / 2);
                quitBtn.Location = new Point(sendLbl.Left - Theme.S(24) - quitBtn.Width, (h.Height - quitBtn.Height) / 2);
            };
            h.Paint += delegate (object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, 0, h.Height - 1, h.Width, h.Height - 1);
            };
            return h;
        }

        // ------------------------------------------------------------ sidebar (preview + status)
        Control BuildSidebar()
        {
            Panel s = new Panel(); s.Dock = DockStyle.Right; s.Width = Theme.S(330); s.BackColor = Theme.Side;
            s.Paint += delegate (object o, PaintEventArgs e) { using (Pen p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, 0, 0, 0, s.Height); };

            Label h1 = Ui.Label("CHATBOX PREVIEW", Theme.SmallBold, Theme.Muted);
            chatCount = Ui.Label("0/144", Theme.SmallBold, Theme.Muted);
            Card chatCard = new Card(); chatCard.Fill = Theme.CardAlt; chatCard.BackColor = Theme.Side; chatCard.Height = Theme.S(136);
            chatPreview = new Label(); chatPreview.Dock = DockStyle.Fill; chatPreview.BackColor = Color.Transparent;
            chatPreview.ForeColor = Theme.Text; chatPreview.Font = new Font("Segoe UI", 10.5f); chatPreview.TextAlign = ContentAlignment.MiddleCenter;
            chatCard.Padding = new Padding(Theme.S(12)); chatCard.Controls.Add(chatPreview);

            Label h2 = Ui.Label("OVERLAY PREVIEW", Theme.SmallBold, Theme.Muted);
            Card ovCard = new Card(); ovCard.Fill = Color.FromArgb(16, 16, 24); ovCard.BackColor = Theme.Side; ovCard.Height = Theme.S(124);
            overlayPreview = new Label(); overlayPreview.Dock = DockStyle.Fill; overlayPreview.BackColor = Color.Transparent;
            overlayPreview.ForeColor = Color.White; overlayPreview.Font = new Font("Segoe UI Semibold", 10f);
            ovCard.Padding = new Padding(Theme.S(14)); ovCard.Controls.Add(overlayPreview);

            Label showLbl = Ui.Label("Show overlay in VR", Theme.Body, Theme.Text);
            overlaySwitch = new ToggleSwitch();
            overlaySwitch.CheckedChanged += delegate { if (!loading) engine.SetOverlayVisible(overlaySwitch.Checked); };
            FlatButton move = new FlatButton("Move overlay  ▸", false);
            move.Click += delegate { engine.CycleOverlayPosition(); };
            pauseBtn = new FlatButton("Pause for chatting", false);
            pauseBtn.Width = Theme.S(150);
            pauseBtn.Click += delegate { engine.TogglePauseForChat(); };
            s.Controls.Add(pauseBtn);
            FlatButton keysBtn = new FlatButton("⌨  Keybinds", false);
            keysBtn.Click += delegate { ShowKeybinds(); };
            s.Controls.Add(keysBtn);

            Card status = new Card(); status.Fill = Theme.CardAlt; status.BackColor = Theme.Side; status.Height = Theme.S(150);
            Label h3 = Ui.Label("STATUS", Theme.SmallBold, Theme.Muted);
            stVrchat = StatusLine(status, 0); stSteamVr = StatusLine(status, 1); stVd = StatusLine(status, 2); stLhm = StatusLine(status, 3); stFps = StatusLine(status, 4);

            adminLabel = Ui.Label("", Theme.Small, Theme.Muted);
            FlatButton admin = new FlatButton("Restart as administrator", false);
            admin.Click += delegate { RestartAsAdmin(); };
            admin.Visible = !Engine.IsAdmin();

            Control[] all = { h1, chatCount, chatCard, h2, ovCard, showLbl, overlaySwitch, move, h3, status, admin };
            foreach (Control c in all) s.Controls.Add(c);

            s.Resize += delegate
            {
                int pad = Theme.S(18), w = s.Width - pad * 2, y = Theme.S(18);
                h1.Location = new Point(pad, y);
                chatCount.Location = new Point(s.Width - pad - chatCount.PreferredWidth - Theme.S(4), y);
                y += Theme.S(24);
                chatCard.SetBounds(pad, y, w, chatCard.Height); y += chatCard.Height + Theme.S(16);
                h2.Location = new Point(pad, y); y += Theme.S(24);
                ovCard.SetBounds(pad, y, w, ovCard.Height); y += ovCard.Height + Theme.S(12);
                showLbl.Location = new Point(pad, y + Theme.S(3));
                overlaySwitch.Location = new Point(s.Width - pad - overlaySwitch.Width, y); y += Theme.S(34);
                move.Location = new Point(pad, y);
                pauseBtn.Location = new Point(s.Width - pad - pauseBtn.Width, y); y += move.Height + Theme.S(8);
                keysBtn.Location = new Point(pad, y); keysBtn.Width = s.Width - pad * 2; y += keysBtn.Height + Theme.S(14);
                h3.Location = new Point(pad, y); y += Theme.S(24);
                status.SetBounds(pad, y, w, status.Height); y += status.Height + Theme.S(12);
                admin.Location = new Point(pad, y);
            };
            return s;
        }

        static Label StatusLine(Card c, int i)
        {
            Label l = Ui.Label("…", Theme.Body, Theme.Muted);
            l.Location = new Point(Theme.S(14), Theme.S(12) + i * Theme.S(26));
            c.Controls.Add(l);
            return l;
        }

        static void SetStatus(Label l, string text, bool ok, bool warn)
        {
            string t = "●  " + text;
            if (l.Text != t) l.Text = t;
            Color c = ok ? Theme.Accent : (warn ? Theme.Warn : Theme.Muted);
            if (l.ForeColor != c) l.ForeColor = c;
        }

        // ------------------------------------------------------------ Stats page (module cards)
        void BuildStatsPage()
        {
            statsPage.SuspendLayout();
            statsPage.Controls.Clear();

            // where to show
            Card mode = new Card(); mode.Width = Theme.S(700); mode.Height = Theme.S(72);
            Label t = Ui.Label("Where to show stats", Theme.Section, Theme.Text); t.Location = new Point(Theme.S(18), Theme.S(12));
            Label d = Ui.Label("Send to the VRChat chatbox, draw a SteamVR overlay in your headset, or both.", Theme.Small, Theme.Muted);
            d.Location = new Point(Theme.S(18), Theme.S(40));
            mode.Controls.Add(t); mode.Controls.Add(d);
            string[] modes = { "chatbox", "overlay", "both" };
            string[] labels = { "CHATBOX", "OVERLAY", "BOTH" };
            modePills = new Pill[3];
            int x = mode.Width - Theme.S(18);
            for (int i = 2; i >= 0; i--)
            {
                Pill p = new Pill(labels[i]); p.Toggles = false;
                p.Height = Theme.S(30);
                x -= p.Width; p.Location = new Point(x, Theme.S(21)); x -= Theme.S(6);
                p.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                string m = modes[i];
                p.Click += delegate { store.Set("outputMode", m); SyncModePills(); ScheduleSave(); };
                mode.Controls.Add(p);
                modePills[i] = p;
            }
            SyncModePills();
            statsPage.Controls.Add(mode);

            ArrayList mods = store.Modules;
            for (int i = 0; i < mods.Count; i++)
            {
                Dictionary<string, object> m = mods[i] as Dictionary<string, object>;
                if (m != null) statsPage.Controls.Add(ModuleCard(m, i, mods.Count));
            }

            Panel addRow = new Panel(); addRow.Height = Theme.S(40); addRow.BackColor = Theme.Bg;
            FlatButton add = new FlatButton("+  Add custom line", false);
            add.Location = new Point(0, Theme.S(4));
            add.Click += delegate
            {
                Dictionary<string, object> m = new Dictionary<string, object>();
                string id = "custom-" + DateTime.Now.Ticks.ToString(CultureInfo.InvariantCulture);
                m["id"] = id; m["title"] = "Custom line"; m["enabled"] = true; m["chatbox"] = false; m["overlay"] = true;
                m["format"] = "Hello from OSC Stats!"; m["overlayFormat"] = "";
                store.Modules.Add(m);
                expanded.Add(id);
                ScheduleSave();
                RebuildStats();
            };
            addRow.Controls.Add(add);
            statsPage.Controls.Add(addRow);
            statsPage.ResumeLayout();
            FitWidths(statsPage);
        }

        void RebuildStats()
        {
            int scroll = statsPage.VerticalScroll.Value;
            bool l = loading; loading = true;
            BuildStatsPage();
            loading = l;
            try { statsPage.AutoScrollPosition = new Point(0, scroll); } catch { }
        }

        void SyncModePills()
        {
            string m = store.GetStr("outputMode", "both").ToLowerInvariant();
            modePills[0].Checked = m == "chatbox"; modePills[1].Checked = m == "overlay"; modePills[2].Checked = m == "both";
        }

        static string GlyphFor(string id)
        {
            switch (id) { case "fps": return "FPS"; case "cpu": return "CPU"; case "gpu": return "GPU"; case "ram": return "RAM"; case "vram": return "VRAM"; case "time": return "TIME"; case "steamvr": return "VR"; case "vd": return "VD"; case "vrchat": return "VRC"; case "vrctime": return "UP"; case "spotify": return "♫"; case "youtube": return "▶"; case "soundcloud": return "SC"; case "vrcvideo": return "TV"; case "instance": return "INST"; case "othermusic": return "♪"; }
            return "TXT";
        }
        static Color TintFor(string id)
        {
            switch (id)
            {
                case "fps": return Color.FromArgb(74, 222, 128);
                case "cpu": return Color.FromArgb(96, 165, 250);
                case "gpu": return Color.FromArgb(244, 114, 182);
                case "ram": return Color.FromArgb(251, 191, 36);
                case "vram": return Color.FromArgb(251, 146, 60);
                case "time": return Color.FromArgb(45, 212, 191);
                case "steamvr": return Color.FromArgb(56, 189, 248);
                case "vd": return Color.FromArgb(167, 139, 250);
                case "vrchat": return Color.FromArgb(52, 211, 153);
                case "vrctime": return Color.FromArgb(129, 140, 248);
                case "spotify": return Color.FromArgb(30, 215, 96);
                case "youtube": return Color.FromArgb(255, 78, 69);
                case "soundcloud": return Color.FromArgb(255, 136, 0);
                case "vrcvideo": return Color.FromArgb(232, 121, 249);
                case "instance": return Color.FromArgb(56, 189, 248);
                case "othermusic": return Color.FromArgb(203, 213, 225);
            }
            return Color.FromArgb(148, 163, 184);
        }

        static string S(Dictionary<string, object> m, string k, string def)
        { object o; return m.TryGetValue(k, out o) && o != null ? Convert.ToString(o, CultureInfo.InvariantCulture) : def; }
        static bool B(Dictionary<string, object> m, string k, bool def)
        { object o; return m.TryGetValue(k, out o) && o is bool ? (bool)o : def; }

        Control ModuleCard(Dictionary<string, object> m, int index, int count)
        {
            string id = S(m, "id", "custom");
            ModuleInfo info = ConfigStore.InfoFor(id);
            bool custom = !Array.Exists(ConfigStore.Known, delegate (ModuleInfo k) { return k.Id == id; });
            int collapsedH = Theme.S(84);

            Card c = new Card(); c.Width = Theme.S(760); c.Height = collapsedH;
            IconTile icon = new IconTile(GlyphFor(id), TintFor(id)); icon.Location = new Point(Theme.S(16), Theme.S(19));
            if (GlyphFor(id).Length > 3) icon.Font = new Font("Segoe UI Semibold", 7.5f);
            string title = custom ? S(m, "title", "Custom line") : info.Title;
            Label t = Ui.Label(title, Theme.Title, Theme.Text); t.Location = new Point(Theme.S(74), Theme.S(12));
            Label d = new Label(); d.Text = info.Description; d.Font = Theme.Small; d.ForeColor = Theme.Muted; d.BackColor = Color.Transparent;
            d.AutoEllipsis = true; d.AutoSize = false; d.Location = new Point(Theme.S(76), Theme.S(48)); d.Height = Theme.S(20);
            d.Width = c.Width - Theme.S(76) - Theme.S(320);
            d.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            c.Controls.Add(icon); c.Controls.Add(t); c.Controls.Add(d);

            // right side: pills + switch
            ToggleSwitch sw = new ToggleSwitch(); sw.SetSilently(B(m, "enabled", true));
            sw.Location = new Point(c.Width - Theme.S(18) - sw.Width, Theme.S(16));
            Pill pOv = new Pill("OVERLAY"); pOv.Checked = B(m, "overlay", true);
            pOv.Location = new Point(sw.Left - Theme.S(12) - pOv.Width, Theme.S(16));
            Pill pCb = new Pill("CHATBOX"); pCb.Checked = B(m, "chatbox", false);
            pCb.Location = new Point(pOv.Left - Theme.S(6) - pCb.Width, Theme.S(16));
            FlatButton cust = new FlatButton(expanded.Contains(id) ? "CUSTOMIZE  ▾" : "CUSTOMIZE  ▸", false);
            cust.Font = Theme.SmallBold; cust.Height = Theme.S(24);
            cust.Location = new Point(c.Width - Theme.S(18) - cust.Width, Theme.S(48));
            FlatButton down = new FlatButton("▼", false); down.Size = new Size(Theme.S(28), Theme.S(24));
            down.Location = new Point(cust.Left - Theme.S(6) - down.Width, Theme.S(48));
            FlatButton up = new FlatButton("▲", false); up.Size = new Size(Theme.S(28), Theme.S(24));
            up.Location = new Point(down.Left - Theme.S(4) - up.Width, Theme.S(48));
            up.Enabled = index > 0; down.Enabled = index < count - 1;
            foreach (Control x in new Control[] { sw, pOv, pCb, cust, down, up }) { x.Anchor = AnchorStyles.Top | AnchorStyles.Right; c.Controls.Add(x); }

            Action paintState = delegate
            {
                t.ForeColor = sw.Checked ? Theme.Text : Theme.Muted;
                icon.Tint = sw.Checked ? TintFor(id) : Theme.Off; icon.Invalidate();
            };
            paintState();
            sw.CheckedChanged += delegate { m["enabled"] = sw.Checked; paintState(); ScheduleSave(); };
            pCb.CheckedChanged += delegate { m["chatbox"] = pCb.Checked; ScheduleSave(); };
            pOv.CheckedChanged += delegate { m["overlay"] = pOv.Checked; ScheduleSave(); };
            up.Click += delegate { if (up.Enabled) MoveModule(index, -1); };
            down.Click += delegate { if (down.Enabled) MoveModule(index, 1); };

            // customize panel
            Panel ex = new Panel(); ex.BackColor = Color.Transparent;
            ex.Location = new Point(Theme.S(74), collapsedH - Theme.S(4));
            ex.Width = c.Width - Theme.S(74) - Theme.S(18);
            ex.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            int y = 0;
            int labelW = Theme.S(120);

            Func<string, string, TextBox> field = delegate (string label, string value)
            {
                Label l = Ui.Label(label, Theme.Body, Theme.Muted); l.Location = new Point(0, y + Theme.S(4));
                TextBox tb = Ui.TextBox(value); tb.Location = new Point(labelW, y); tb.Width = ex.Width - labelW;
                tb.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                tb.Enter += delegate { lastFocused = tb; };
                ex.Controls.Add(l); ex.Controls.Add(tb);
                y += tb.Height + Theme.S(10);
                return tb;
            };

            if (custom)
            {
                TextBox tt = field("Title", S(m, "title", "Custom line"));
                tt.TextChanged += delegate { m["title"] = tt.Text; t.Text = tt.Text; ScheduleSave(); };
            }
            else if (info.NameKey != null)
            {
                string nk = info.NameKey;
                TextBox nb = field(id == "fps" ? "FPS label" : "Name", store.GetStr("names." + nk, ""));
                nb.TextChanged += delegate { store.Set("names." + nk, nb.Text); ScheduleSave(); };
                Label hint = Ui.Label(info.NameHint, Theme.Small, Theme.Muted);
                hint.Location = new Point(labelW, y - Theme.S(6)); ex.Controls.Add(hint); y += Theme.S(16);
            }
            TextBox fb = field("Chatbox line", S(m, "format", ""));
            fb.TextChanged += delegate { m["format"] = fb.Text; ScheduleSave(); };
            TextBox ob = field("Overlay line", S(m, "overlayFormat", ""));
            ob.TextChanged += delegate { m["overlayFormat"] = ob.Text; ScheduleSave(); };
            Label oh = Ui.Label("Leave the overlay line empty to use the chatbox line.", Theme.Small, Theme.Muted);
            oh.Location = new Point(labelW, y - Theme.S(6)); ex.Controls.Add(oh); y += Theme.S(18);

            // switch this card on/off with a keyboard shortcut and/or a SteamVR "Custom toggle" button
            Label kl = Ui.Label("SteamVR button", Theme.Body, Theme.Muted); kl.Location = new Point(0, y + Theme.S(4)); ex.Controls.Add(kl);
            string[] vrOpts = { "None", "Custom toggle 1", "Custom toggle 2", "Custom toggle 3",
                                "Custom toggle 4", "Custom toggle 5", "Custom toggle 6" };
            object sv; int svIdx = m.TryGetValue("steamvrToggle", out sv) && sv != null ? Convert.ToInt32(sv) : 0;
            ComboBox vrCombo = Ui.Combo(vrOpts, Math.Max(0, Math.Min(6, svIdx)));
            vrCombo.Width = Theme.S(220); vrCombo.Location = new Point(labelW, y);
            vrCombo.SelectedIndexChanged += delegate { m["steamvrToggle"] = vrCombo.SelectedIndex; ScheduleSave(); };
            ex.Controls.Add(vrCombo);
            y += vrCombo.Height + Theme.S(4);
            Label khint = Ui.Label("Switches this card on / off. Bind that Custom toggle to a button in SteamVR's keybinds.", Theme.Small, Theme.Muted);
            khint.Location = new Point(labelW, y); ex.Controls.Add(khint); y += Theme.S(24);

            Label il = Ui.Label("Insert", Theme.Body, Theme.Muted); il.Location = new Point(0, y + Theme.S(4)); ex.Controls.Add(il);
            FlowLayoutPanel chips = new FlowLayoutPanel(); chips.BackColor = Color.Transparent;
            chips.Location = new Point(labelW, y); chips.Width = ex.Width - labelW; chips.Height = Theme.S(60);
            chips.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            foreach (string chip in info.Chips)
            {
                Pill p = new Pill(chip); p.Toggles = false; p.Margin = new Padding(0, 0, Theme.S(6), Theme.S(6));
                string ins = chip;
                p.Click += delegate
                {
                    TextBox target = (lastFocused == ob) ? ob : fb;
                    int at = target.SelectionStart;
                    target.Text = target.Text.Insert(at, ins);
                    target.SelectionStart = at + ins.Length;
                    target.Focus();
                };
                chips.Controls.Add(p);
            }
            ex.Controls.Add(chips);
            y += Theme.S(64);
            if (custom)
            {
                FlatButton rm = new FlatButton("Remove line", false);
                rm.ForeColor = Theme.Danger;
                rm.Location = new Point(labelW, y);
                rm.Click += delegate { store.Modules.Remove(m); ScheduleSave(); RebuildStats(); };
                ex.Controls.Add(rm);
                y += rm.Height + Theme.S(8);
            }
            ex.Height = y;
            ex.Visible = expanded.Contains(id);
            c.Controls.Add(ex);
            int expandedH = collapsedH + ex.Height + Theme.S(10);
            c.Height = ex.Visible ? expandedH : collapsedH;

            cust.Click += delegate
            {
                ex.Visible = !ex.Visible;
                if (ex.Visible) expanded.Add(id); else expanded.Remove(id);
                cust.Text = ex.Visible ? "CUSTOMIZE  ▾" : "CUSTOMIZE  ▸";
                c.Height = ex.Visible ? expandedH : collapsedH;
                if (ex.Visible) fb.Focus();
            };
            return c;
        }

        void MoveModule(int index, int dir)
        {
            ArrayList mods = store.Modules;
            int j = index + dir;
            if (j < 0 || j >= mods.Count) return;
            object tmp = mods[index]; mods[index] = mods[j]; mods[j] = tmp;
            ScheduleSave();
            RebuildStats();
        }

        // ------------------------------------------------------------ Overlay page
        static readonly string[] AttachKeys = { "hmd", "leftHand", "rightHand" };
        static readonly string[] AttachNames = { "Head", "Left hand", "Right hand" };

        readonly Dictionary<string, ToggleSwitch> boolSwitches = new Dictionary<string, ToggleSwitch>();

        ToggleSwitch BoolSetting(SettingsSection s, string label, string hint, string path, bool def)
        {
            ToggleSwitch sw = new ToggleSwitch(); sw.SetSilently(store.GetBool(path, def));
            sw.CheckedChanged += delegate { store.Set(path, sw.Checked); ScheduleSave(); };
            boolSwitches[path] = sw;   // so a change made in the VR panel shows here too
            return s.Row(label, hint, sw);
        }

        NumericUpDown NumSetting(SettingsSection s, string label, string hint, string path, double def, double min, double max, double step, int dec)
        {
            NumericUpDown n = Ui.Number(store.GetNum(path, def), min, max, step, dec);
            n.ValueChanged += delegate { store.Set(path, dec == 0 ? (object)(int)n.Value : (object)(double)n.Value); ScheduleSave(); };
            return s.Row(label, hint, n);
        }

        TextBox TextSetting(SettingsSection s, string label, string hint, string path, string def, int width)
        {
            TextBox t = Ui.TextBox(store.GetStr(path, def)); t.Width = Theme.S(width);
            t.TextChanged += delegate { store.Set(path, t.Text); ScheduleSave(); };
            return s.Row(label, hint, t);
        }

        void BuildOverlayPage(FlowLayoutPanel page)
        {
            SettingsSection a = new SettingsSection("SteamVR overlay", "A floating stats panel inside your headset. It appears as soon as SteamVR is running.");
            BoolSetting(a, "Visible when the app starts", null, "overlay.startVisible", true);
            NumSetting(a, "Update every", "Seconds between overlay refreshes", "overlay.updateSeconds", 1, 0.25, 10, 0.25, 2);
            ComboBox attach = Ui.Combo(AttachNames, Array.IndexOf(AttachKeys, store.GetStr("overlay.attachTo", "hmd")));
            attach.SelectedIndexChanged += delegate { store.Set("overlay.attachTo", AttachKeys[attach.SelectedIndex]); ScheduleSave(); };
            a.Row("Attach to", "Where the overlay sits by default", attach);
            autoLaunchSwitch = BoolSetting(a, "Start with SteamVR", "Same as SteamVR Settings → Startup → Choose startup overlay apps", "overlay.autoLaunchWithSteamVR", false);
            page.Controls.Add(a.Finish());

            // position editor
            SettingsSection p = new SettingsSection("Position and size", "Changes apply live in your headset. Meters are relative to the head or controller: -Z is forward, +Y is up. Double-click a slider to put it back to 0.");
            ComboBox which = Ui.Combo(AttachNames, Array.IndexOf(AttachKeys, store.GetStr("overlay.attachTo", "hmd")));
            p.Row("Editing", null, which);
            bool quietMirror = false;
            ValueSlider[] pos, rot; ValueSlider width;
            PlacementSliders(p, 0.15, out pos, out rot, out width);
            Action loadPos = delegate { LoadPlacement("overlay." + AttachKeys[which.SelectedIndex], 0.15, pos, rot, width); };
            Action<string, string> mirrorHand = null;   // set below
            EventHandler savePos = delegate
            {
                SavePlacement("overlay." + AttachKeys[which.SelectedIndex], pos, rot, width);
                // "Keep hands mirrored": copy this hand's change to the other hand, mirrored
                string edited = AttachKeys[which.SelectedIndex];
                if (store.GetBool("overlay.mirrorHands", false) && edited != "hmd" && mirrorHand != null)
                {
                    quietMirror = true;
                    try { mirrorHand(edited, edited == "leftHand" ? "rightHand" : "leftHand"); } finally { quietMirror = false; }
                }
            };
            for (int i = 0; i < 3; i++) { pos[i].ValueChanged += savePos; rot[i].ValueChanged += savePos; }
            width.ValueChanged += savePos;
            which.SelectedIndexChanged += delegate { loadPos(); };
            loadPos();

            // one hand = the other hand mirrored (side-to-side position, yaw and roll flip; the text stays readable)
            mirrorHand = delegate (string from, string to)
            {
                ArrayList fp = store.Get("overlay." + from + ".position") as ArrayList, fr = store.Get("overlay." + from + ".rotation") as ArrayList;
                if (fp == null || fr == null || fp.Count != 3 || fr.Count != 3) return;
                Func<object, double> num = delegate (object o) { return Convert.ToDouble(o, CultureInfo.InvariantCulture); };
                store.Set("overlay." + to + ".position", new ArrayList { -num(fp[0]), num(fp[1]), num(fp[2]) });
                store.Set("overlay." + to + ".rotation", new ArrayList { num(fr[0]), -num(fr[1]), -num(fr[2]) });
                store.Set("overlay." + to + ".widthMeters", store.GetNum("overlay." + from + ".widthMeters", 0.12));
                ScheduleSave();
                if (AttachKeys[which.SelectedIndex] == to) loadPos();
                if (quietMirror) return;   // live "keep mirrored" while dragging: no log line per step
                Engine.Log((to == "leftHand" ? "Left" : "Right") + "-hand position set to the mirror of the " + (from == "leftHand" ? "left" : "right") + " hand.");
            };
            FlatButton mirrorRL = new FlatButton("Right hand → left hand", false);
            mirrorRL.Click += delegate { mirrorHand("rightHand", "leftHand"); };
            p.Row("Mirror to left", "Copy the right-hand position to the left, mirrored", mirrorRL);
            FlatButton mirrorLR = new FlatButton("Left hand → right hand", false);
            mirrorLR.Click += delegate { mirrorHand("leftHand", "rightHand"); };
            p.Row("Mirror to right", "Copy the left-hand position to the right, mirrored", mirrorLR);
            BoolSetting(p, "Keep hands mirrored", "Changing one hand changes the other, mirrored", "overlay.mirrorHands", false);

            // reset the position being edited (position, rotation, width) to the built-in default
            FlatButton reset = new FlatButton("Reset Head to default", false);
            reset.Width = Theme.S(230);
            Action resetLabel = delegate { reset.Text = "Reset " + AttachNames[which.SelectedIndex] + " to default"; };
            which.SelectedIndexChanged += delegate { resetLabel(); };
            resetLabel();
            reset.Click += delegate
            {
                string key = AttachKeys[which.SelectedIndex];
                Dictionary<string, object> defs = new System.Web.Script.Serialization.JavaScriptSerializer()
                    .Deserialize<Dictionary<string, object>>(ConfigStore.DefaultJson);
                Dictionary<string, object> d = ((Dictionary<string, object>)defs["overlay"])[key] as Dictionary<string, object>;
                if (d == null) return;
                store.Set("overlay." + key + ".position", d["position"]);
                store.Set("overlay." + key + ".rotation", d["rotation"]);
                store.Set("overlay." + key + ".widthMeters", d["widthMeters"]);
                ScheduleSave();
                loadPos();
                if (key != "hmd" && store.GetBool("overlay.mirrorHands", false) && mirrorHand != null)
                    mirrorHand(key, key == "leftHand" ? "rightHand" : "leftHand");
                Engine.Log(AttachNames[which.SelectedIndex] + " position reset to default.");
            };
            p.Row("Reset", "Back to the original position, rotation and size", reset);
            page.Controls.Add(p.Finish());

            // look
            SettingsSection l = new SettingsSection("Look", null);
            FlatButton font = new FlatButton(store.GetStr("overlay.fontName", "Segoe UI"), false); font.Width = Theme.S(160);
            font.Click += delegate
            {
                using (FontDialog fd = new FontDialog())
                {
                    try { fd.Font = new Font(store.GetStr("overlay.fontName", "Segoe UI"), 12f); } catch { }
                    fd.ShowEffects = false; fd.AllowVerticalFonts = false;
                    if (fd.ShowDialog(this) == DialogResult.OK) { store.Set("overlay.fontName", fd.Font.Name); font.Text = fd.Font.Name; ScheduleSave(); }
                }
            };
            l.Row("Font", null, font);
            NumSetting(l, "Font size", "pixels on the overlay texture", "overlay.fontSize", 30, 10, 96, 1, 0);
            BoolSetting(l, "Bold text", null, "overlay.fontBold", true);
            l.Row("Text color", null, ColorSetting("overlay.textColor", "#FFFFFF", false));
            l.Row("Background color", null, ColorSetting("overlay.backgroundColor", "#B4101018", true));
            NumericUpDown bgA = Ui.Number(Math.Round(ParseHex(store.GetStr("overlay.backgroundColor", "#B4101018")).A / 2.55), 0, 100, 5, 0);
            bgA.ValueChanged += delegate
            {
                Color c0 = ParseHex(store.GetStr("overlay.backgroundColor", "#B4101018"));
                store.Set("overlay.backgroundColor", ToHex(Color.FromArgb((int)Math.Round((double)bgA.Value * 2.55), c0), true));
                ScheduleSave();
            };
            l.Row("Background opacity", "%", bgA);
            NumericUpDown op = Ui.Number(store.GetNum("overlay.opacity", 1) * 100, 10, 100, 5, 0);
            op.ValueChanged += delegate { store.Set("overlay.opacity", (double)op.Value / 100.0); ScheduleSave(); };
            l.Row("Overlay opacity", "% for the whole panel", op);
            BoolSetting(l, "Fit background to text", "Shrinks the background to the longest line", "overlay.fitToText", true);
            NumSetting(l, "Padding", "Space around the text, in pixels", "overlay.padding", 18, 0, 80, 2, 0);
            NumSetting(l, "Max texture width", "pixels; the background never gets wider than this", "overlay.pixelWidth", 640, 256, 2048, 32, 0);
            page.Controls.Add(l.Finish());

            SettingsSection k2 = new SettingsSection("Keybinds", null);
            k2.Text("Bind any controller button in SteamVR. With OSC Stats running, open SteamVR Settings → Controllers → Manage Controller Bindings and choose “OSC Stats”. Click, long press, double press and other options all work.");
            k2.Text("Actions:   • Show / hide stats overlay     • Turn chatbox stats on / off     • Move overlay (head → left hand → right hand)     • Pause stats (I'm chatting) / resume     • Show / hide battery overlay");
            page.Controls.Add(k2.Finish());
        }

        // ---- position / rotation / width sliders, shared by the stats overlay and the Discord popup
        static void PlacementSliders(SettingsSection s, double defWidth, out ValueSlider[] pos, out ValueSlider[] rot, out ValueSlider width)
        {
            pos = new ValueSlider[3]; rot = new ValueSlider[3];
            string[] axes = { "X  (left − / right +)", "Y  (down − / up +)", "Z  (forward − / back +)" };
            string[] rots = { "Pitch  (tilt)", "Yaw  (turn)", "Roll" };
            for (int i = 0; i < 3; i++) pos[i] = s.Row(axes[i], "meters", new ValueSlider(-1, 1, 0.01, 2, 0));
            for (int i = 0; i < 3; i++) rot[i] = s.Row(rots[i], "degrees", new ValueSlider(-180, 180, 1, 0, 0));
            width = s.Row("Width", "meters", new ValueSlider(0.03, 1, 0.01, 2, defWidth));
        }

        void LoadPlacement(string key, double defWidth, ValueSlider[] pos, ValueSlider[] rot, ValueSlider width)
        {
            ArrayList pv = store.Get(key + ".position") as ArrayList, rv = store.Get(key + ".rotation") as ArrayList;
            for (int i = 0; i < 3; i++)
            {
                pos[i].SetSilently(pv != null && pv.Count == 3 ? Convert.ToDouble(pv[i], CultureInfo.InvariantCulture) : 0);
                rot[i].SetSilently(rv != null && rv.Count == 3 ? Convert.ToDouble(rv[i], CultureInfo.InvariantCulture) : 0);
            }
            width.SetSilently(store.GetNum(key + ".widthMeters", defWidth));
        }

        void SavePlacement(string key, ValueSlider[] pos, ValueSlider[] rot, ValueSlider width)
        {
            store.Set(key + ".position", new ArrayList { pos[0].Value, pos[1].Value, pos[2].Value });
            store.Set(key + ".rotation", new ArrayList { rot[0].Value, rot[1].Value, rot[2].Value });
            store.Set(key + ".widthMeters", width.Value);
            ScheduleSave();
        }

        ColorSwatch ColorSetting(string path, string def, bool keepAlpha)
        {
            ColorSwatch sw = new ColorSwatch(ParseHex(store.GetStr(path, def)));
            sw.Click += delegate
            {
                using (ColorDialog cd = new ColorDialog())
                {
                    Color cur = ParseHex(store.GetStr(path, def));
                    cd.Color = Color.FromArgb(255, cur); cd.FullOpen = true;
                    if (cd.ShowDialog(this) != DialogResult.OK) return;
                    Color nc = Color.FromArgb(keepAlpha ? cur.A : 255, cd.Color);
                    store.Set(path, ToHex(nc, keepAlpha));
                    sw.Value = nc; sw.Invalidate();
                    if (path == "ui.colors.accent" || path == "ui.colors.background") RefreshThemeIcons();
                    ScheduleSave();
                }
            };
            return sw;
        }

        void RefreshThemeIcons()
        {
            ApplyThemeIcons(ParseHex(store.GetStr("ui.colors.accent", Theme.DefAccent)),
                            ParseHex(store.GetStr("ui.colors.background", Theme.DefBg)));
        }

        void ApplyThemeIcons(Color accent, Color background)
        {
            Icon nextWindow = Ui.MakeIcon(64, accent, background), oldWindow = themedWindowIcon;
            themedWindowIcon = nextWindow; Icon = themedWindowIcon;
            if (oldWindow != null) oldWindow.Dispose();
            if (tray != null)
            {
                Icon nextTray = Ui.MakeIcon(32, accent, background), oldTray = themedTrayIcon;
                themedTrayIcon = nextTray; tray.Icon = themedTrayIcon;
                if (oldTray != null) oldTray.Dispose();
            }
        }

        static Color ParseHex(string s)
        {
            try
            {
                s = s.TrimStart('#');
                uint v = uint.Parse(s, NumberStyles.HexNumber);
                if (s.Length == 6) return Color.FromArgb(255, (int)(v >> 16) & 255, (int)(v >> 8) & 255, (int)v & 255);
                if (s.Length == 8) return Color.FromArgb((int)(v >> 24) & 255, (int)(v >> 16) & 255, (int)(v >> 8) & 255, (int)v & 255);
            }
            catch { }
            return Color.White;
        }
        static string ToHex(Color c, bool alpha)
        {
            return alpha ? string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", c.A, c.R, c.G, c.B) : string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
        }

        // ------------------------------------------------------------ Discord page
        Label discordStatus, vesktopWarning;
        DateTime nextVesktopCheck = DateTime.MinValue;

        void BuildDiscordPage(FlowLayoutPanel page)
        {
            SettingsSection c = new SettingsSection("Discord",
                "Mute, deafen and push-to-talk through Discord Client Local RPC. The first connection asks for approval inside Discord.");
            discordStatus = Ui.Label("", Theme.Section, Theme.Text);
            // This always contains two lines (voice/PTT state + Local RPC state). Reserve both
            // lines up front so the live text cannot grow over the button row beneath it.
            discordStatus.AutoSize = false;
            discordStatus.Height = Theme.S(46);
            discordStatus.TextAlign = ContentAlignment.MiddleLeft;
            c.Wide(discordStatus);
            FlowLayoutPanel buttons = new FlowLayoutPanel(); buttons.BackColor = Color.Transparent; buttons.Height = Theme.S(44);
            FlatButton mute = new FlatButton("Mute / unmute", true);
            mute.Click += delegate { engine.EngineRequests.Enqueue("discord:mute"); };
            FlatButton deafen = new FlatButton("Deafen / undeafen", false);
            deafen.Click += delegate { engine.EngineRequests.Enqueue("discord:deafen"); };
            FlatButton ptt = new FlatButton("Hold to talk", false);
            ptt.MouseDown += delegate { engine.EngineRequests.Enqueue("discord:ptt:1"); };
            ptt.MouseUp += delegate { engine.EngineRequests.Enqueue("discord:ptt:0"); };
            FlatButton reconnect = new FlatButton("Reconnect / authorize", false);
            reconnect.Click += delegate { engine.EngineRequests.Enqueue("discord:reset"); };
            foreach (FlatButton b in new FlatButton[] { mute, deafen, ptt, reconnect }) { b.Height = Theme.S(34); b.Margin = new Padding(0, 0, Theme.S(8), 0); buttons.Controls.Add(b); }
            c.Wide(buttons);
            TextSetting(c, "Application ID", "Local RPC app; also used by Rich Presence", "discord.applicationId", DiscordControl.DefaultAppId, 220);
            c.Text("OSC Stats reads Discord's real mute/deafen state, so changes made directly in Discord stay in sync.");
            page.Controls.Add(c.Finish());

            SettingsSection p = new SettingsSection("Push-to-talk", null);
            BoolSetting(p, "Auto push-to-talk in VR", "When VRChat is running in VR, enables the hold-to-talk action without changing your current mute state", "discord.autoPushToTalk", true);
            BoolSetting(p, "Push-to-talk always on", "Use push-to-talk even outside VR", "discord.pushToTalk", false);
            BoolSetting(p, "Discord PTT follows SteamVR", "SteamVR opens: Discord Push to Talk. SteamVR closes: Discord Voice Activity", "discord.pushToTalkFollowsSteamVr", false);
            p.Text("Turning push-to-talk on keeps your current Discord mute state. Holding the action temporarily unmutes you, then restores the state you had before you held it.");
            page.Controls.Add(p.Finish());

            SettingsSection pp = new SettingsSection("Discord popups in VR",
                "Shows your Discord notifications (messages, calls) as a popup in SteamVR. Uses Vesktop's “XSOverlay” add-on to get them; the XSOverlay app itself is not needed.");
            vesktopWarning = Ui.Label("", Theme.Body, Theme.Warn);
            vesktopWarning.MaximumSize = new Size(Theme.S(640), 0);
            pp.Wide(vesktopWarning);
            BoolSetting(pp, "Show Discord popups", null, "discord.popups", true);
            BoolSetting(pp, "Show custom emotes", "Found by name on Twitch / 7TV (Vesktop only sends the name)", "discord.customEmotes7tv", true);
            BoolSetting(pp, "Also send them to XSOverlay", "Only if you also run XSOverlay on another port", "discord.forwardToXsOverlay", false);
            NumSetting(pp, "Port", "42070 = the add-on's default (no Vesktop changes needed)", "discord.popupPort", 42070, 1024, 65535, 1, 0);
            FlatButton point = new FlatButton("Point Vesktop at OSC Stats", true);
            point.Click += delegate
            {
                string r = DiscordPopups.PointVesktopAt((int)store.GetNum("discord.popupPort", 42070));
                PromptDialog.Ask(this, "Vesktop", r, "OK");
                nextVesktopCheck = DateTime.MinValue;
            };
            pp.Row("Vesktop", "Only needed if you change the port above (Vesktop must be closed)", point);
            FlatButton test = new FlatButton("Send a test popup", false);
            test.Click += delegate
            {
                engine.Popups.Handle("{\"command\":\"SendNotification\",\"jsonData\":\"{\\\"title\\\":\\\"OSC Stats\\\",\\\"content\\\":\\\"This is how Discord messages will pop up in VR.\\\",\\\"timeout\\\":5}\"}", false);
            };
            pp.Row("Test", "Shows a sample popup in your headset (SteamVR must be running)", test);
            page.Controls.Add(pp.Finish());

            // where the popup appears
            SettingsSection pl = new SettingsSection("Popup position",
                "Changes apply live in your headset. Meters are relative to the head or controller. Double-click a slider to put it back to 0.");
            ComboBox pAttach = Ui.Combo(AttachNames, Array.IndexOf(AttachKeys, store.GetStr("discord.popupPlacement.attachTo", "hmd")));
            pAttach.SelectedIndexChanged += delegate { store.Set("discord.popupPlacement.attachTo", AttachKeys[pAttach.SelectedIndex]); ScheduleSave(); };
            pl.Row("Attach to", "What the popup follows", pAttach);
            ValueSlider[] ppos, prot; ValueSlider pwidth;
            PlacementSliders(pl, 0.42, out ppos, out prot, out pwidth);
            LoadPlacement("discord.popupPlacement", 0.42, ppos, prot, pwidth);
            EventHandler savePopup = delegate { SavePlacement("discord.popupPlacement", ppos, prot, pwidth); };
            for (int i = 0; i < 3; i++) { ppos[i].ValueChanged += savePopup; prot[i].ValueChanged += savePopup; }
            pwidth.ValueChanged += savePopup;
            FlatButton hold = new FlatButton("Show a popup for 20 s", false);
            hold.Click += delegate
            {
                engine.Popups.Handle("{\"command\":\"SendNotification\",\"jsonData\":\"{\\\"title\\\":\\\"OSC Stats\\\",\\\"content\\\":\\\"Move the sliders to place this popup. 👍\\\",\\\"timeout\\\":20}\"}", false);
            };
            pl.Row("Preview", "Keeps a sample popup up while you move it", hold);
            FlatButton pReset = new FlatButton("Reset popup position", false);
            pReset.Click += delegate
            {
                Dictionary<string, object> defs = new System.Web.Script.Serialization.JavaScriptSerializer()
                    .Deserialize<Dictionary<string, object>>(ConfigStore.DefaultJson);
                Dictionary<string, object> d = (Dictionary<string, object>)((Dictionary<string, object>)defs["discord"])["popupPlacement"];
                foreach (KeyValuePair<string, object> kv in d) store.Set("discord.popupPlacement." + kv.Key, kv.Value);
                ScheduleSave();
                LoadPlacement("discord.popupPlacement", 0.42, ppos, prot, pwidth);
                pAttach.SelectedIndex = 0;
                Engine.Log("Discord popup position reset to default.");
            };
            pl.Row("Reset", "In front of you, a little below eye level", pReset);
            page.Controls.Add(pl.Finish());

            BuildPresenceSection(page);

            SettingsSection v = new SettingsSection("SteamVR buttons", null);
            v.Text("Bind these in SteamVR's keybinds: “Discord: mute / unmute”, “Discord: deafen / undeafen”, “Discord: push to talk (hold)” and “Discord: Rich Presence on / off”.");
            FlatButton binds = new FlatButton("Open SteamVR keybinds", true);
            binds.Click += delegate { OpenSteamVrBindings(); };
            v.Row("Controller buttons", "SteamVR must be running", binds);
            page.Controls.Add(v.Finish());
        }

        ToggleSwitch presenceSwitch;
        Label presenceStatus;

        // keybind / SteamVR button / tab switch
        void TogglePresence()
        {
            bool on = !store.GetBool("discord.richPresence", false);
            store.Set("discord.richPresence", on);
            if (presenceSwitch != null) presenceSwitch.SetSilently(on);
            ScheduleSave();
            Engine.Log("Discord Rich Presence " + (on ? "on" : "off"));
        }

        void BuildPresenceSection(FlowLayoutPanel page)
        {
            SettingsSection r = new SettingsSection("Discord Rich Presence",
                "While VRChat runs, your Discord profile shows what you're doing, e.g. “Popcorn Palace · Friends+ · 4/32 · 90 fps”. Works with the Discord app, or Vesktop with arRPC on.");
            presenceStatus = Ui.Label("", Theme.Body, Theme.Muted);
            presenceStatus.MaximumSize = new Size(Theme.S(640), 0);
            r.Wide(presenceStatus);
            presenceSwitch = BoolSetting(r, "Show VRChat on my Discord profile", "SteamVR button: “Discord Rich Presence on / off”", "discord.richPresence", false);
            FlatButton portal = new FlatButton("Open Discord developer site", false);
            portal.Click += delegate { try { Process.Start("https://discord.com/developers/applications"); } catch { } };
            r.Row("Get an Application ID", "Create an app (name it e.g. “VRChat”), copy its Application ID here", portal);
            TextSetting(r, "Line 1", "Any {placeholder}, e.g. {worldName}", "discord.presenceLine1", "{worldName}", 320);
            TextSetting(r, "Line 2", "e.g. {instanceType} · {players}/{playersMax} · {fps} fps", "discord.presenceLine2", "{instanceType} · {players}/{playersMax} · {fps} fps", 320);
            page.Controls.Add(r.Finish());
        }

        void RefreshDiscord()
        {
            if (discordStatus == null) return;
            if (presenceStatus != null)
            {
                string st = engine.Presence.Status, warn = RichPresence.VesktopWarning();
                string text = "Status: " + st + (warn != null && !st.StartsWith("showing") ? "\n⚠  " + warn : "");
                if (presenceStatus.Text != text) presenceStatus.Text = text;
                presenceStatus.ForeColor = st.StartsWith("showing") || st.StartsWith("connected") ? Theme.Accent : (st == "off" ? Theme.Muted : Theme.Warn);
            }
            DiscordControl d = engine.Discord;
            string s = (d.Deafened ? "Deafened" : (d.Muted ? "Muted" : "Unmuted")) +
                       (d.PttActive ? (d.Talking ? "   ·   Push-to-talk: TALKING" : "   ·   Push-to-talk on") : "   ·   Push-to-talk off") +
                       "\n" + d.Status;
            if (discordStatus.Text != s) discordStatus.Text = s;
            Color col = d.Talking ? Theme.Accent : (d.Muted || d.Deafened ? Theme.Warn : Theme.Text);
            if (discordStatus.ForeColor != col) discordStatus.ForeColor = col;

            // Vesktop add-on check (re-read every 5 s)
            if (vesktopWarning != null && DateTime.Now >= nextVesktopCheck)
            {
                nextVesktopCheck = DateTime.Now.AddSeconds(5);
                string w = DiscordPopups.VesktopWarning((int)store.GetNum("discord.popupPort", 42070));
                string st = engine.Popups.Status;
                string text = !store.GetBool("discord.popups", true) ? "Popups are off."
                            : w != null ? "⚠  " + w
                            : st.StartsWith("listening") ? "✓  Ready: Vesktop's XSOverlay add-on sends to OSC Stats (" + st + "). XSOverlay isn't needed."
                            : st.StartsWith("XSOverlay") ? "⚠  " + st + ". Close XSOverlay to use OSC Stats' popups instead."
                            : "⚠  OSC Stats can't listen: " + st + ". Pick another port and click “Point Vesktop at OSC Stats”.";
                if (vesktopWarning.Text != text) vesktopWarning.Text = text;
                vesktopWarning.ForeColor = text.StartsWith("✓") ? Theme.Accent : Theme.Warn;
            }
        }

        // ------------------------------------------------------------ Options page
        void BuildOptionsPage(FlowLayoutPanel page)
        {
            SettingsSection o = new SettingsSection("VRChat chatbox (OSC)", "Turn OSC on in VRChat: Action Menu → Options → OSC → Enabled.");
            TextSetting(o, "OSC address", null, "oscIp", "127.0.0.1", 160);
            NumSetting(o, "OSC port", "VRChat listens on 9000", "oscPort", 9000, 1, 65535, 1, 0);
            NumSetting(o, "Update every", "Seconds between chatbox messages (VRChat limits spam)", "chatboxUpdateSeconds", 2, 1.5, 30, 0.5, 1);
            BoolSetting(o, "Clear the chatbox when closing", null, "clearChatboxOnExit", true);
            BoolSetting(o, "Hide lines for things that aren't running", "e.g. FPS when VRChat is closed, music when nothing plays", "hideUnavailableLines", true);
            NumSetting(o, "Wait before hiding a line", "Seconds to keep the last value when something briefly isn't detected (stops flicker)", "keepMissingSeconds", 10, 0, 120, 1, 0);
            page.Controls.Add(o.Finish());

            SettingsSection cp = new SettingsSection("When you type in the chatbox",
                "Stats pause so they don't replace your own message. Desktop: detected from VRChat's chatbox key, Enter and Esc. VR: use the “Pause stats (I'm chatting)” SteamVR keybind.");
            BoolSetting(cp, "Pause stats while I chat", null, "chatPause.enabled", true);
            TextSetting(cp, "Chatbox key (desktop)", "VRChat's default is Y", "chatPause.openKey", "Y", 90);
            NumSetting(cp, "Keep my message for", "Seconds after you press Enter", "chatPause.keepMessageSeconds", 15, 0, 300, 1, 0);
            NumSetting(cp, "Resume after at most", "Seconds, in case Enter/Esc is missed", "chatPause.maxPauseSeconds", 120, 5, 900, 5, 0);
            page.Controls.Add(cp.Finish());

            SettingsSection kb = new SettingsSection("Keybinds (SteamVR)",
                "Controller buttons are set in SteamVR's keybinds. Stat cards can also be switched with a SteamVR “Custom toggle” (pick it in the card's Customize panel).");
            kb.Text("Actions: show / hide overlay · chatbox stats on / off · move overlay · pause for chatting · Custom toggle 1–6 · " +
                    "Discord mute · Discord deafen · Discord push to talk (hold) · Discord Rich Presence on / off");
            FlatButton vrBinds = new FlatButton("Open SteamVR keybinds", true);
            vrBinds.Click += delegate { OpenSteamVrBindings(); };
            kb.Row("Controller buttons", "Bind buttons in SteamVR (SteamVR must be running)", vrBinds);
            keybindsSection = kb.Finish();
            page.Controls.Add(keybindsSection);

            SettingsSection f = new SettingsSection("FPS", "In VR, FPS comes from SteamVR. In desktop mode it needs administrator rights.");
            TextSetting(f, "Game process", "Process name to measure", "fpsProcess", "VRChat", 160);
            adminLabel = Ui.Label(Engine.IsAdmin() ? "Running as administrator" : "Not administrator", Theme.Body, Engine.IsAdmin() ? Theme.Accent : Theme.Warn);
            f.Row("Desktop FPS", null, adminLabel);
            if (!Engine.IsAdmin())
            {
                FlatButton ra = new FlatButton("Restart as administrator", true);
                ra.Click += delegate { RestartAsAdmin(); };
                f.Row("", null, ra);
            }
            page.Controls.Add(f.Finish());

            SettingsSection h = new SettingsSection("Hardware", null);
            NumSetting(h, "GPU number", "0 = first graphics card", "gpuIndex", 0, 0, 8, 1, 0);
            TextSetting(h, "Clock format", "e.g. HH:mm, h:mm tt", "timeFormat", "HH:mm", 160);
            BoolSetting(h, "Use Virtual Desktop", "Optional: VD latency, Wi-Fi ping, codec and headset name while VD streams", "virtualDesktop.enabled", true);
            BoolSetting(h, "Use LibreHardwareMonitor", "CPU temperature, power, clocks and more", "libreHardwareMonitor.enabled", true);
            TextSetting(h, "LibreHardwareMonitor address", null, "libreHardwareMonitor.url", "http://127.0.0.1:8085/data.json", 280);
            FlatButton setupLhm = new FlatButton("Install / start", false);
            setupLhm.Click += delegate { CheckLhm(true); };
            h.Row("Set up LibreHardwareMonitor", "Installs it with winget, or starts it if it's installed", setupLhm);
            FlatButton openLhm = new FlatButton("Open sensor list", false);
            openLhm.Click += delegate
            {
                string u = store.GetStr("libreHardwareMonitor.url", "http://127.0.0.1:8085/data.json");
                try { Process.Start(u.Replace("/data.json", "/")); } catch { }
            };
            h.Row("Sensors", "One per line:  placeholder = auto  or  placeholder = SensorId", openLhm);
            TextBox sensors = new TextBox();
            sensors.Multiline = true; sensors.ScrollBars = ScrollBars.Vertical; sensors.Height = Theme.S(110);
            sensors.BorderStyle = BorderStyle.FixedSingle; sensors.BackColor = Theme.Input; sensors.ForeColor = Theme.Text; sensors.Font = Theme.Mono;
            StringBuilder sb = new StringBuilder();
            Dictionary<string, object> sec = store.Section("libreHardwareMonitor.sensors");
            foreach (KeyValuePair<string, object> kv in sec) sb.Append(kv.Key).Append(" = ").Append(kv.Value).Append("\r\n");
            sensors.Text = sb.ToString();
            sensors.TextChanged += delegate
            {
                Dictionary<string, object> nd = new Dictionary<string, object>();
                foreach (string line in sensors.Text.Split('\n'))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().Trim('{', '}'), v = line.Substring(eq + 1).Trim();
                    if (k.Length > 0 && v.Length > 0) nd[k] = v;
                }
                store.Section("libreHardwareMonitor")["sensors"] = nd;
                ScheduleSave();
            };
            h.Wide(sensors);
            page.Controls.Add(h.Finish());

            SettingsSection a = new SettingsSection("App", null);
            BoolSetting(a, "Close to tray", "The X button keeps it running in the tray", "ui.closeToTray", true);
            BoolSetting(a, "Start minimized", null, "ui.startMinimized", false);
            FlatButton folder = new FlatButton("Open folder", false);
            folder.Click += delegate { try { Process.Start("explorer.exe", "\"" + engine.BaseDir + "\""); } catch { } };
            a.Row("App folder", "config.json, actions.json and the exe live here", folder);
            page.Controls.Add(a.Finish());

            // ---- colors (this window + the SteamVR panel)
            SettingsSection col = new SettingsSection("Colors",
                "Your own colors for this window and the OSC Stats panel in SteamVR. The VR panel changes right away; this window after a restart.");
            ColorSwatch swA = col.Row("Accent", "Switches, buttons, highlights", ColorSetting("ui.colors.accent", Theme.DefAccent, false));
            ColorSwatch swB = col.Row("Background", null, ColorSetting("ui.colors.background", Theme.DefBg, false));
            ColorSwatch swP = col.Row("Panels", "The cards and sections", ColorSetting("ui.colors.panels", Theme.DefCard, false));
            ColorSwatch swT = col.Row("Text", null, ColorSetting("ui.colors.text", Theme.DefText, false));
            col.Text("Click the Accent swatch to choose any color from the full rainbow color picker.");
            FlatButton resetCol = new FlatButton("Reset colors", false);
            resetCol.Click += delegate
            {
                store.Set("ui.colors.accent", Theme.DefAccent); store.Set("ui.colors.background", Theme.DefBg);
                store.Set("ui.colors.panels", Theme.DefCard); store.Set("ui.colors.text", Theme.DefText);
                ScheduleSave();
                swA.Value = Theme.FromHex(Theme.DefAccent, swA.Value); swB.Value = Theme.FromHex(Theme.DefBg, swB.Value);
                swP.Value = Theme.FromHex(Theme.DefCard, swP.Value); swT.Value = Theme.FromHex(Theme.DefText, swT.Value);
                foreach (ColorSwatch s0 in new[] { swA, swB, swP, swT }) s0.Invalidate();
                RefreshThemeIcons();
                Engine.Log("Colors reset. Restart to see it in this window.");
            };
            col.Row("Reset", "Back to the original teal look", resetCol);
            FlatButton restart = new FlatButton("Restart OSC Stats", true);
            restart.Click += delegate { RestartApp(); };
            col.Row("Apply here", "Restarts this window with the new colors", restart);
            page.Controls.Add(col.Finish());

            SettingsSection up = new SettingsSection("Updates",
                "New versions come from the GitHub Releases of " + Updater.Repo + ". You're always asked first; nothing is downloaded unless you choose Update. Your settings are kept.");
            up.Row("Version", null, Ui.Label(Updater.CurrentText, Theme.Body, Theme.Muted));
            BoolSetting(up, "Automatic updates", "Checks automatically and prompts in both desktop and VR before installing", "ui.autoUpdates", store.GetBool("ui.checkUpdates", true));
            updateStatus = Ui.Label("", Theme.Small, Theme.Muted);
            up.Row("Status", null, updateStatus);
            FlatButton checkNow = new FlatButton("Check now", false);
            checkNow.Click += delegate { CheckForUpdates(true); };
            up.Row("Check for updates", "Looks for a newer release now", checkNow);
            page.Controls.Add(up.Finish());

            SettingsSection lg = new SettingsSection("Log", null);
            logBox = new TextBox(); logBox.Multiline = true; logBox.ReadOnly = true; logBox.ScrollBars = ScrollBars.Vertical;
            logBox.Height = Theme.S(170); logBox.BorderStyle = BorderStyle.FixedSingle; logBox.BackColor = Theme.Input;
            logBox.ForeColor = Theme.Muted; logBox.Font = Theme.Mono;
            lg.Wide(logBox);
            page.Controls.Add(lg.Finish());
        }

        // ------------------------------------------------------------ live refresh
        // ------------------------------------------------------------ keyboard shortcuts
        readonly Dictionary<int, string> hotkeyActions = new Dictionary<int, string>();
        readonly Dictionary<string, HotkeyBox> hotkeyBoxes = new Dictionary<string, HotkeyBox>();
        static readonly string[] MainActions = { "chatbox", "overlay", "pause", "move", "presence" };

        // Desktop keyboard shortcuts were removed (controller buttons are set in SteamVR); this only clears any old ones.
        void RegisterHotkeys()
        {
            if (!IsHandleCreated) return;
            Hotkeys.UnregisterAll(Handle);
            hotkeyActions.Clear();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); RegisterHotkeys(); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Hotkeys.WM_HOTKEY)
            {
                string a;
                if (hotkeyActions.TryGetValue(m.WParam.ToInt32(), out a)) DoShortcut(a);
                return;
            }
            base.WndProc(ref m);
        }

        void DoShortcut(string a)
        {
            if (a == "chatbox") engine.ChatboxOn = !engine.ChatboxOn;
            else if (a == "overlay") engine.SetOverlayVisible(!engine.OverlayVisible);
            else if (a == "pause") engine.TogglePauseForChat();
            else if (a == "move") engine.CycleOverlayPosition();
            else if (a == "presence") TogglePresence();
            else if (a.StartsWith("module:"))
            {
                string mid = a.Substring(7);
                ToggleCards(delegate (Dictionary<string, object> m) { return S(m, "id", "") == mid; });
            }
        }

        // Switches matching stat cards on/off (keyboard shortcut or a SteamVR "Custom toggle").
        void ToggleCards(Predicate<Dictionary<string, object>> match)
        {
            bool any = false;
            foreach (object o in store.Modules)
            {
                Dictionary<string, object> m = o as Dictionary<string, object>;
                if (m == null || !match(m)) continue;
                bool on = !B(m, "enabled", true);
                m["enabled"] = on; any = true;
                Engine.Log(ConfigStore.InfoFor(S(m, "id", "")).Title + (S(m, "title", "").Length > 0 && S(m, "id", "").StartsWith("custom") ? " (" + S(m, "title", "") + ")" : "") + (on ? " on" : " off"));
            }
            if (any) { RebuildStats(); ScheduleSave(); }
        }

        // Really exit (the window's X only hides to the tray). The engine clears the chatbox on its way out.
        // ------------------------------------------------------------ updates (GitHub Releases)
        Label updateStatus;
        UpdateInfo pendingUpdate;
        PromptDialog updatePrompt;
        bool closingUpdatePrompt;
        bool checkingUpdates, updating;

        void SetUpdateStatus(string s)
        {
            engine.UpdateStatus = s;
            if (updateStatus == null) return;
            updateStatus.Text = s; updateStatus.Size = updateStatus.PreferredSize;
            if (updateStatus.Parent != null) updateStatus.Left = updateStatus.Parent.Width - Theme.S(18) - updateStatus.Width;
        }

        // manual = the "Check now" button (always answers, and ignores "Skip this version")
        void CheckForUpdates(bool manual)
        {
            if (checkingUpdates || updating) return;
            checkingUpdates = true;
            SetUpdateStatus("Checking…");
            System.Threading.Thread t = new System.Threading.Thread(delegate ()
            {
                string err;
                UpdateInfo u = Updater.Check(out err);
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        checkingUpdates = false;
                        if (u == null)
                        {
                            SetUpdateStatus(err == null ? "Up to date (" + Updater.CurrentText + ")" : "Couldn't check: " + err);
                            if (manual) PromptDialog.Ask(this, "Updates", err == null ? "You have the latest version (" + Updater.CurrentText + ")." : "Couldn't check for updates: " + err + ".", "OK");
                            return;
                        }
                        SetUpdateStatus(u.Tag + " is available");
                        if (!manual && store.GetStr("ui.skipVersion", "") == u.Tag) return;   // they chose "Skip this version"
                        pendingUpdate = u;
                        ShowUpdatePrompt();
                    });
                }
                catch { }
            });
            t.IsBackground = true; t.Start();
        }

        // One non-modal decision shared by the desktop popup and the SteamVR dashboard popup.
        void ShowUpdatePrompt()
        {
            UpdateInfo u = pendingUpdate;
            if (u == null || updating) return;
            string notes = System.Text.RegularExpressions.Regex.Replace(u.Notes ?? "", @"(?m)^#+\s*|\*\*|`", "").Trim();
            if (notes.Length > 600) notes = notes.Substring(0, 600).TrimEnd() + "…";
            engine.UpdatePromptTag = u.Tag; engine.UpdatePromptNotes = notes; engine.UpdatePromptVisible = true;
            if (updatePrompt != null && !updatePrompt.IsDisposed) return;
            PromptDialog d = new PromptDialog("Update available",
                "OSC Stats " + u.Tag + " is out (you have " + Updater.CurrentText + ")." + (notes.Length > 0 ? "\n\nWhat's new:\n" + notes : "") +
                "\n\nUpdate now? OSC Stats closes, installs it and starts again. Your settings are kept.", new[] { "Update now", "Decline" });
            updatePrompt = d;
            d.FormClosed += delegate
            {
                if (updatePrompt == d) updatePrompt = null;
                if (!closingUpdatePrompt) ResolveUpdate(d.Choice == 0);
            };
            d.Show(); d.Activate();
        }

        void ResolveUpdate(bool accept)
        {
            UpdateInfo u = pendingUpdate;
            pendingUpdate = null;
            engine.UpdatePromptVisible = false; engine.UpdatePromptTag = engine.UpdatePromptNotes = "";
            if (updatePrompt != null && !updatePrompt.IsDisposed)
            {
                closingUpdatePrompt = true; updatePrompt.Close(); closingUpdatePrompt = false; updatePrompt = null;
            }
            if (u == null || updating) return;
            if (!accept)
            {
                store.Set("ui.skipVersion", u.Tag); ScheduleSave();
                SetUpdateStatus(u.Tag + " declined"); Engine.Log("Update " + u.Tag + " declined.");
                return;
            }
            StartUpdate(u);
        }

        void StartUpdate(UpdateInfo u)
        {
            updating = true;
            Engine.Log("Updating to " + u.Tag + "…");
            System.Threading.Thread t = new System.Threading.Thread(delegate ()
            {
                string err = Updater.Prepare(u, engine.BaseDir, delegate (string s) { try { BeginInvoke((Action)delegate { SetUpdateStatus(s); Engine.Log(s); }); } catch { } });
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        if (err == null) { QuitApp(); return; }   // the helper copies the files once we're closed, then restarts
                        updating = false;
                        SetUpdateStatus("Update failed");
                        Engine.Log("Update failed: " + err);
                        PromptDialog.Ask(this, "Update failed", "OSC Stats couldn't update: " + err + "\n\nYou can download it yourself from " + u.PageUrl, "OK");
                    });
                }
                catch { }
            });
            t.IsBackground = true; t.Start();
        }

        // closes and starts again (the new copy waits for this one to let go)
        void RestartApp()
        {
            SaveNow();
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--wait") { WorkingDirectory = engine.BaseDir }); } catch (Exception e) { Engine.Log("Couldn't restart: " + e.Message); return; }
            QuitApp();
        }

        void QuitApp()
        {
            if (exiting) return;
            exiting = true;
            Close();
        }

        // ------------------------------------------------------------ Devices page
        DeviceListView deviceView;
        Card deviceCard;
        Label batteryState;

        void BuildDevicesPage(FlowLayoutPanel page)
        {
            SettingsSection d = new SettingsSection("SteamVR devices",
                "Battery of everything connected in SteamVR (headset, controllers, trackers), live. Type a name to rename a device on the battery overlay (leave it empty for SteamVR's name). The switch shows or hides it on the overlay.");
            deviceView = d.Wide(new DeviceListView());
            deviceView.GetName = delegate (VrDevice v) { return store.GetStr("battery.devices." + v.Key + ".name", ""); };
            deviceView.GetShow = delegate (VrDevice v)
            {
                object sv = store.Get("battery.devices." + v.Key + ".show");
                return sv is bool ? (bool)sv : (store.GetBool("battery.showHeadset", true) || v.Kind != "headset");
            };
            deviceView.NameChanged = delegate (VrDevice v, string n) { store.Set("battery.devices." + v.Key + ".name", n); ScheduleSave(); };
            deviceView.ShowChanged = delegate (VrDevice v, bool on) { store.Set("battery.devices." + v.Key + ".show", on); ScheduleSave(); };
            deviceCard = d.Finish();
            page.Controls.Add(deviceCard);

            SettingsSection o = new SettingsSection("Battery overlay",
                "A separate panel in your headset with each device's battery. It has its own position, below.");
            BoolSetting(o, "Show battery overlay", "Also a SteamVR keybind: “Show / hide battery overlay”", "battery.overlay", true);
            batteryState = Ui.Label("", Theme.Small, Theme.Muted);
            o.Row("Right now", null, batteryState);
            NumSetting(o, "Update every", "seconds", "battery.updateSeconds", 5, 1, 60, 1, 0);
            BoolSetting(o, "Low battery popup", "A popup in your headset, once per device until it's charged", "battery.lowWarning", true);
            ValueSlider low = new ValueSlider(5, 25, 1, 0, Math.Max(5, Math.Min(25, store.GetNum("battery.lowWarningPercent", 20))));
            low.ValueChanged += delegate { store.Set("battery.lowWarningPercent", (int)low.Value); ScheduleSave(); };
            o.Row("Warn at", "% battery (5–25)", low);
            battWarn = low;
            page.Controls.Add(o.Finish());

            SettingsSection pl = new SettingsSection("Battery overlay position",
                "Changes apply live in your headset. Meters are relative to the head or controller. Double-click a slider to put it back to 0.");
            // hands only: a wrist watch on the left or right controller
            string[] handKeys = { "leftHand", "rightHand" }, handNames = { "Left hand", "Right hand" };
            if (Array.IndexOf(handKeys, store.GetStr("battery.attachTo", "leftHand")) < 0) store.Set("battery.attachTo", "leftHand");
            // One position is stored, for the LEFT hand; on the right hand it's always used mirrored, so switching
            // hands (either way) gives the same spot on the other wrist. Older configs stored the right hand's numbers.
            if (store.GetStr("battery.placementHand", "") == "")
            {
                if (store.GetStr("battery.attachTo", "leftHand") == "rightHand") MirrorStoredBattery();
                store.Set("battery.placementHand", "left");
            }
            ComboBox attach = Ui.Combo(handNames, Math.Max(0, Array.IndexOf(handKeys, store.GetStr("battery.attachTo", "leftHand"))));
            pl.Row("Attach to", "The wrist it sits on (the right hand mirrors the left)", attach);
            battAttach = attach;
            ValueSlider[] pos, rot; ValueSlider width;
            PlacementSliders(pl, 0.2, out pos, out rot, out width);
            Action show = delegate
            {
                // the sliders show the numbers for the hand it's on
                mirroringBattery = true;
                try
                {
                    LoadPlacement("battery", 0.2, pos, rot, width);
                    if (attach.SelectedIndex == 1)
                    {
                        pos[0].SetSilently(-pos[0].Value);
                        rot[1].SetSilently(-rot[1].Value);
                        rot[2].SetSilently(Config.WrapDeg((float)-rot[2].Value));
                    }
                }
                finally { mirroringBattery = false; }
            };
            show();
            EventHandler save = delegate
            {
                if (mirroringBattery) return;
                bool right = attach.SelectedIndex == 1;
                store.Set("battery.position", new ArrayList { right ? -pos[0].Value : pos[0].Value, pos[1].Value, pos[2].Value });
                store.Set("battery.rotation", new ArrayList { rot[0].Value, right ? -rot[1].Value : rot[1].Value, right ? (double)Config.WrapDeg((float)-rot[2].Value) : rot[2].Value });
                store.Set("battery.widthMeters", width.Value);
                store.Set("battery.placementHand", "left");
                ScheduleSave();
            };
            for (int i = 0; i < 3; i++) { pos[i].ValueChanged += save; rot[i].ValueChanged += save; }
            width.ValueChanged += save;
            attach.SelectedIndexChanged += delegate { store.Set("battery.attachTo", handKeys[attach.SelectedIndex]); ScheduleSave(); show(); };
            FlatButton reset = new FlatButton("Reset battery overlay position", false);
            reset.Click += delegate
            {
                Dictionary<string, object> defs = new System.Web.Script.Serialization.JavaScriptSerializer()
                    .Deserialize<Dictionary<string, object>>(ConfigStore.DefaultJson);
                Dictionary<string, object> def = (Dictionary<string, object>)defs["battery"];
                foreach (string k in new[] { "position", "rotation", "widthMeters" }) store.Set("battery." + k, def[k]);
                store.Set("battery.placementHand", "left");
                ScheduleSave();
                if (attach.SelectedIndex == 0) show(); else attach.SelectedIndex = 0;
                Engine.Log("Battery overlay position reset to default (left wrist).");
            };
            pl.Row("Reset", "Back to the default spot on the left wrist", reset);

            // move it to the other wrist: the same spot, mirrored
            FlatButton flip = new FlatButton("Left hand → right hand", false);
            flip.Width = Theme.S(230);
            Action flipLabel = delegate { flip.Text = attach.SelectedIndex == 1 ? "Right hand → left hand" : "Left hand → right hand"; };
            attach.SelectedIndexChanged += delegate { flipLabel(); };
            flipLabel();
            flip.Click += delegate
            {
                attach.SelectedIndex = attach.SelectedIndex == 0 ? 1 : 0;   // saves + shows the mirrored numbers
                Engine.Log("Battery overlay moved to the " + handNames[attach.SelectedIndex].ToLowerInvariant() + " (mirrored).");
            };
            pl.Row("Other hand", "Same spot on the other wrist, mirrored", flip);
            page.Controls.Add(pl.Finish());
        }

        // stored right-hand numbers -> the left hand's (mirror)
        void MirrorStoredBattery()
        {
            ArrayList p = store.Get("battery.position") as ArrayList, r = store.Get("battery.rotation") as ArrayList;
            if (p == null || r == null || p.Count != 3 || r.Count != 3) return;
            Func<object, double> n = delegate (object o) { return Convert.ToDouble(o, CultureInfo.InvariantCulture); };
            store.Set("battery.position", new ArrayList { -n(p[0]), n(p[1]), n(p[2]) });
            store.Set("battery.rotation", new ArrayList { n(r[0]), -n(r[1]), (double)Config.WrapDeg((float)-n(r[2])) });
        }

        bool mirroringBattery;

        // ------------------------------------------------------------ Playspace page
        Label spaceStatus, floorStatus;
        ValueSlider dragSens, gravSlider, spaceHeight, bedHeight;

        void BuildPlayspacePage(FlowLayoutPanel page)
        {
            SettingsSection d = new SettingsSection("Space drag",
                "Hold a button and pull the world around you: move up, down or anywhere in the room without walking. Your real boundary stays where it really is. Bind the buttons in SteamVR: “Playspace: drag the space (hold, left / right hand)”.");
            spaceStatus = Ui.Label("", Theme.Body, Theme.Accent);
            d.Wide(spaceStatus);
            BoolSetting(d, "Space drag", "Turns the drag buttons on", "playspace.drag", true);
            dragSens = new ValueSlider(0.1, 12, 0.05, 2, store.GetNum("playspace.dragSensitivity", 1.0));
            dragSens.ValueChanged += delegate { store.Set("playspace.dragSensitivity", Math.Round(dragSens.Value, 2)); ScheduleSave(); };
            d.Row("Drag sensitivity", "1 = the world moves exactly with your hand; up to 12 = twelve times as far", dragSens);
            FlatButton reset = new FlatButton("Reset space", true);
            reset.Click += delegate { engine.Space.RequestReset(); };
            d.Row("Reset", "Back to your real space (also a SteamVR keybind: “Playspace: reset the space”)", reset);
            FlatButton binds = new FlatButton("SteamVR keybinds", false);
            binds.Click += delegate { OpenSteamVrBindings(); };
            d.Row("Keybinds", "Bind the drag buttons (e.g. the grip on each hand)", binds);
            page.Controls.Add(d.Finish());

            SettingsSection g = new SettingsSection("Gravity",
                "After you drag yourself up, gravity pulls you back down to the floor (you never fall below it).");
            BoolSetting(g, "Gravity", "Off by default; when enabled, pulls an elevated playspace back toward its floor", "playspace.gravity", false);
            gravSlider = new ValueSlider(0.5, 30, 0.1, 1, store.GetNum("playspace.gravityStrength", 9.8));
            gravSlider.ValueChanged += delegate { store.Set("playspace.gravityStrength", Math.Round(gravSlider.Value, 1)); ScheduleSave(); };
            g.Row("Gravity strength", "m/s² (Earth = 9.8; lower = floatier)", gravSlider);
            page.Controls.Add(g.Finish());

            SettingsSection h = new SettingsSection("Height",
                "Raise or lower yourself in the game world, in meters (e.g. to be taller or shorter). Gravity treats this height as your floor.");
            spaceHeight = new ValueSlider(-2, 2, 0.01, 2, store.GetNum("playspace.height", 0));
            spaceHeight.ValueChanged += delegate { store.Set("playspace.height", Math.Round(spaceHeight.Value, 2)); ScheduleSave(); };
            h.Row("Height adjustment", "meters up (+) or down (−); 0 = your real height; double-click for 0", spaceHeight);
            page.Controls.Add(h.Finish());

            SettingsSection bed = new SettingsSection("Bed Height",
                "Sets your game floor to the height of your bed by lowering the playspace by the mattress height. Turn it off when you get up.");
            BoolSetting(bed, "Use bed height", "Sets your floor height to your bed height; also on the VR PLAYSPACE tab", "playspace.bed", false);
            bedHeight = new ValueSlider(0, 1.5, 0.01, 2, store.GetNum("playspace.bedHeight", 0.6));
            bedHeight.ValueChanged += delegate { store.Set("playspace.bedHeight", Math.Round(bedHeight.Value, 2)); ScheduleSave(); };
            bed.Row("Bed height", "meters from the floor to the top of your mattress", bedHeight);
            FlatButton bedMeasure = new FlatButton("Measure bed", false);
            bedMeasure.Click += delegate { engine.Space.RequestBedMeasure(); };
            bed.Row("Measure", "Click and lay a controller flat on the bed for 3 s: the bed height is set from it", bedMeasure);
            page.Controls.Add(bed.Finish());

            SettingsSection f = new SettingsSection("Space fix", null);
            FlatButton fix = new FlatButton("Fix floor", false);
            fix.Click += delegate { engine.Space.RequestFixFloor(); };
            f.Row("Fix floor", "Click, wait 2 seconds, put a controller on the floor, then click its trigger once", fix);
            FlatButton hcal = new FlatButton("Calibrate height", false);
            hcal.Click += delegate { engine.Space.RequestHeightCal(); };
            f.Row("Height calibration", "Click, wait 2 seconds, click the floor controller's trigger once, then stand straight for 3 seconds", hcal);
            BoolSetting(f, "Automatic height calibration", "After Fix Floor captures the floor, automatically continue into the 3-second stand-up height phase", "playspace.autoHeightCalibration", false);
            FlatButton floorHelp = new FlatButton("?", false); floorHelp.Width = Theme.S(36);
            floorHelp.Click += delegate
            {
                PromptDialog.Ask(this, "How floor calibration works",
                    "Fix Floor:\n1. Click Fix floor.\n2. Wait for the 2-second arming countdown so the UI click is ignored.\n3. Put either controller on the real floor and click its trigger once. The floor is captured immediately from that controller.\n\nTrigger is the default Playspace calibration keybind and can be remapped in SteamVR Controller Bindings. This works whether the dashboard is open or closed.\n\nCalibrate Height uses the same single-click floor capture, then asks you to stand upright for 3 seconds. Automatic height calibration makes Fix Floor continue into that stand-up phase too.", "Got it");
            };
            f.Row("How to use", "Floor and height calibration instructions", floorHelp);
            floorStatus = Ui.Label("", Theme.Small, Theme.Muted);
            floorStatus.MaximumSize = new Size(Theme.S(760), 0);
            f.Wide(floorStatus);
            BoolSetting(f, "Hide the boundary", "Turns SteamVR's boundary (chaperone) walls off; turning this off brings them back", "playspace.hideBoundary", false);
            BoolSetting(f, "Mark the center of the playspace", "A ring on the floor at the real middle of your room", "playspace.markCenter", false);
            page.Controls.Add(f.Finish());
        }

        void RefreshPlayspace()
        {
            if (spaceStatus == null) return;
            string s = !engine.VrConnected ? "SteamVR isn't running" : engine.Space.Status;
            if (spaceStatus.Text != s) { spaceStatus.Text = s; spaceStatus.Size = spaceStatus.PreferredSize; }
            string fs = engine.Space.FixFloorStatus;
            if (floorStatus.Text != fs) { floorStatus.Text = fs; floorStatus.Size = floorStatus.PreferredSize; }
            double mb = engine.Space.MeasuredBed;   // a bed measurement finished: save it
            if (!double.IsNaN(mb))
            {
                engine.Space.MeasuredBed = double.NaN;
                store.Set("playspace.bedHeight", mb); if (bedHeight != null) bedHeight.SetSilently(mb);
                ScheduleSave();
            }
        }

        // ------------------------------------------------------------ VRChat page: crash relaunch, avatar height, invites
        Label vrcRelaunchStatus, vrcAvatarLabel, vrcAccountStatus, vrcInviteStatus, vrcReplyStatus, vrcHeightStatus;
        ValueSlider vrcHeightSlider;

        void BuildVrchatPage(FlowLayoutPanel page)
        {
            // ---- crash relaunch
            SettingsSection rl = new SettingsSection("Crash relaunch",
                "When VRChat crashes (it closes without its normal quit), OSC Stats starts it again straight into the instance you were in, in VR or desktop like before. Closing VRChat yourself never relaunches it. At most 3 relaunches in 10 minutes.");
            BoolSetting(rl, "Relaunch after a crash", "Also on the VR panel's VRCHAT tab", "vrchat.relaunch", true);
            NumSetting(rl, "Wait before relaunching", "seconds", "vrchat.relaunchDelaySeconds", 5, 0, 60, 1, 0);
            FlatButton rejoin = new FlatButton("Rejoin last instance", false);
            rejoin.Click += delegate { engine.Vrc.RequestRejoin(); };
            rl.Row("Rejoin", "VRChat closed: starts it into the last instance you were in. VRChat open: sends you an invite back to the instance before this one (needs your VRChat login)", rejoin);
            vrcRelaunchStatus = Ui.Label("", Theme.Small, Theme.Muted);
            rl.Wide(vrcRelaunchStatus);
            page.Controls.Add(rl.Finish());

            // ---- avatar height
            SettingsSection av = new SettingsSection("Avatar height",
                "Your avatar's eye height, as VRChat reports it over OSC (port 9001). Add the “Avatar height” card on the Stats tab to show it in the chatbox or overlay.");
            BoolSetting(av, "Read avatar height", "Listens on port 9001 (only if no other OSC app uses it)", "vrchat.avatarHeight", true);
            vrcAvatarLabel = Ui.Label("", Theme.Body, Theme.Accent);
            av.Wide(vrcAvatarLabel);
            av.Text("Change your avatar's target eye height through VRChat's native OSC scaling endpoint. A world can still disable or enforce avatar scaling.");
            BoolSetting(av, "Set avatar height", "Also on the VR panel's VRCHAT tab", "vrchat.heightParamOn", false);
            vrcHeightSlider = new ValueSlider(0.05, 10, 0.01, 2, store.GetNum("vrchat.heightValueMeters", 1.6));
            vrcHeightSlider.ValueChanged += delegate { store.Set("vrchat.heightValueMeters", Math.Round(vrcHeightSlider.Value, 2)); ScheduleSave(); };
            av.Row("Target eye height", "metres (0.05 m minimum, 10.00 m maximum)", vrcHeightSlider);
            vrcHeightStatus = Ui.Label("", Theme.Small, Theme.Muted);
            av.Wide(vrcHeightStatus);
            page.Controls.Add(av.Finish());

            // ---- account
            SettingsSection ac = new SettingsSection("VRChat account",
                "Needed for auto invite. Your password is only sent to VRChat to log in and is never saved; OSC Stats keeps the login session encrypted on this PC (like VRCX does). Log out removes it.");
            vrcAccountStatus = Ui.Label("", Theme.Body, Theme.Accent);
            ac.Wide(vrcAccountStatus);
            TextBox user = Ui.TextBox(""); user.Width = Theme.S(260);
            ac.Row("Username or email", null, user);
            TextBox pass = Ui.TextBox(""); pass.Width = Theme.S(260); pass.UseSystemPasswordChar = true;
            ac.Row("Password", null, pass);
            FlatButton login = new FlatButton("Log in", true);
            login.Click += delegate
            {
                string u = user.Text, p = pass.Text;
                pass.Text = "";
                if (u.Trim().Length == 0 || p.Length == 0) { engine.Vrc.Api.Status = "Type your username and password first"; return; }
                engine.Vrc.Api.Status = "Logging in…";
                System.Threading.ThreadPool.QueueUserWorkItem(delegate { try { engine.Vrc.Api.Login(u, p); } catch (Exception ex) { engine.Vrc.Api.Status = "Login failed: " + ex.Message; } });
            };
            ac.Row("", null, login);
            TextBox code = Ui.TextBox(""); code.Width = Theme.S(140);
            FlatButton verify = new FlatButton("Verify", false);
            verify.Click += delegate
            {
                string c0 = code.Text; code.Text = "";
                engine.Vrc.Api.Status = "Checking the code…";
                System.Threading.ThreadPool.QueueUserWorkItem(delegate { try { engine.Vrc.Api.Verify(c0); } catch (Exception ex) { engine.Vrc.Api.Status = "Code check failed: " + ex.Message; } });
            };
            ac.Row("2FA code", "From your authenticator app, or the email VRChat sends", code);
            ac.Row("", null, verify);
            FlatButton logout = new FlatButton("Log out", false);
            logout.Click += delegate { System.Threading.ThreadPool.QueueUserWorkItem(delegate { engine.Vrc.Api.Logout(); }); };
            ac.Row("Log out", null, logout);
            page.Controls.Add(ac.Finish());

            // ---- auto invite
            SettingsSection ai = new SettingsSection("Auto invite",
                "People on your whitelist get an invite to your instance as soon as they send you an invite request. Others can get your own reply message instead. The switches are also on the VR panel's VRCHAT tab.");
            BoolSetting(ai, "Auto invite the whitelist", "When someone on the list requests an invite", "vrchat.autoInvite", false);
            FlatButton pick = new FlatButton("Choose people  ▾", false);
            ai.Row("Whitelist", "Tick your friends in the list (with search); they get auto invited", pick);
            Label picked = Ui.Label("", Theme.Small, Theme.Muted); picked.MaximumSize = new Size(Theme.S(760), 0);
            ai.Wide(picked);
            Action showPicked = delegate
            {
                List<string> l = WhitelistEntries();
                picked.Text = l.Count == 0 ? "Nobody on the list yet" :
                    l.Count + " on the list: " + string.Join(", ", l.ConvertAll(e => e.Contains("|") ? e.Substring(e.IndexOf('|') + 1) : e).ToArray());
                picked.Size = picked.PreferredSize;
            };
            showPicked();
            pick.Click += delegate { ShowWhitelistPicker(pick, showPicked); };
            BoolSetting(ai, "Reply to everyone else", "People not on the list get your reply message (optional)", "vrchat.replyOthers", false);
            TextBox reply = TextSetting(ai, "Reply message", "e.g. “Sorry, I'm busy right now!”", "vrchat.replyMessage", "", 320);
            NumSetting(ai, "Message slot", "Which of your 12 VRChat “request invite” reply slots it's saved in (0–11)", "vrchat.replySlot", 0, 0, 11, 1, 0);
            FlatButton saveReply = new FlatButton("Save message to VRChat", false);
            saveReply.Click += delegate
            {
                string text = reply.Text.Trim(); int slot = (int)store.GetNum("vrchat.replySlot", 0);
                if (text.Length == 0) { vrcReplyStatus.Text = "Type a message first"; return; }
                vrcReplyStatus.Text = "Saving…";
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    string err = engine.Vrc.Api.SaveReplyMessage(slot, text);
                    BeginInvoke((Action)delegate { vrcReplyStatus.Text = err == null ? "Saved to slot " + slot : "Not saved: " + err + " (VRChat allows a change once an hour)"; vrcReplyStatus.Size = vrcReplyStatus.PreferredSize; });
                });
            };
            ai.Row("Save", "Sends the message to VRChat (needed once after changing it)", saveReply);
            vrcReplyStatus = Ui.Label("", Theme.Small, Theme.Muted);
            ai.Wide(vrcReplyStatus);
            BoolSetting(ai, "Accept invites from the whitelist", "If VRChat is closed it starts straight into their instance; while it's running you get a popup (VRChat can't be moved from outside)", "vrchat.acceptInvites", false);
            vrcInviteStatus = Ui.Label("", Theme.Small, Theme.Muted);
            ai.Wide(vrcInviteStatus);
            page.Controls.Add(ai.Finish());
        }

        // ---- auto invite whitelist: entries are "usr_...|Display name" (older ones may be a bare name or ID)
        List<string> WhitelistEntries()
        {
            List<string> l = new List<string>();
            ArrayList a = store.Get("vrchat.whitelist") as ArrayList;
            if (a != null) foreach (object x in a) { string s = Convert.ToString(x).Trim(); if (s.Length > 0) l.Add(s); }
            return l;
        }

        static bool EntryMatches(string entry, string id, string name)
        {
            foreach (string part in entry.Split('|'))
            {
                string p = part.Trim();
                if (p.Length > 0 && (string.Equals(p, id, StringComparison.OrdinalIgnoreCase) || string.Equals(p, name, StringComparison.OrdinalIgnoreCase))) return true;
            }
            return false;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);   // EM_SETCUEBANNER: greyed hint text

        class FriendItem
        {
            public string Id, Name;
            public override string ToString() { return Name; }
        }

        ToolStripDropDown pickerDropDown;

        // a dropdown with a search box and a check mark per friend
        void ShowWhitelistPicker(Control under, Action changed)
        {
            Panel p = new Panel { Size = new Size(Theme.S(380), Theme.S(440)), BackColor = Theme.Card, Padding = new Padding(Theme.S(10)) };
            TextBox search = Ui.TextBox(""); search.Dock = DockStyle.Top;
            Label info = new Label { Dock = DockStyle.Bottom, Height = Theme.S(42), ForeColor = Theme.Muted, Font = Theme.Small, Text = "Loading your friends…", TextAlign = ContentAlignment.MiddleLeft };
            CheckedListBox list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, BorderStyle = BorderStyle.None, BackColor = Theme.Input, ForeColor = Theme.Text, Font = Theme.Body, IntegralHeight = false };
            Panel gap = new Panel { Dock = DockStyle.Top, Height = Theme.S(8), BackColor = Theme.Card };
            p.Controls.Add(list); p.Controls.Add(info); p.Controls.Add(gap); p.Controls.Add(search);
            search.HandleCreated += delegate { SendMessage(search.Handle, 0x1501, (IntPtr)1, "Search friends…"); };

            List<FriendItem> all = new List<FriendItem>();
            bool filling = false;
            Action fill = delegate
            {
                filling = true;
                list.BeginUpdate(); list.Items.Clear();
                string q = search.Text.Trim();
                List<string> wl = WhitelistEntries();
                foreach (FriendItem f in all)
                {
                    if (q.Length > 0 && f.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    int i = list.Items.Add(f);
                    list.SetItemChecked(i, wl.Exists(e => EntryMatches(e, f.Id, f.Name)));
                }
                list.EndUpdate();
                filling = false;
            };
            list.ItemCheck += (s, e) =>
            {
                if (filling) return;
                FriendItem f = (FriendItem)list.Items[e.Index];
                List<string> wl = WhitelistEntries();
                wl.RemoveAll(x => EntryMatches(x, f.Id, f.Name));
                if (e.NewValue == CheckState.Checked) wl.Add(f.Id.Length > 0 ? f.Id + "|" + f.Name : f.Name);
                store.Set("vrchat.whitelist", new ArrayList(wl)); ScheduleSave();
                changed();
            };
            search.TextChanged += delegate { fill(); };

            // the previous picker is only disposed now, never while Windows Forms may still be closing it
            if (pickerDropDown != null && !pickerDropDown.Visible) { try { pickerDropDown.Dispose(); } catch { } }
            ToolStripDropDown dd = new ToolStripDropDown { Padding = Padding.Empty, BackColor = Theme.Card };
            pickerDropDown = dd;
            ToolStripControlHost host = new ToolStripControlHost(p) { Padding = Padding.Empty, Margin = Padding.Empty, AutoSize = false, Size = p.Size };
            dd.Items.Add(host);
            // clicks inside the picker (ticking someone, the scrollbar, the search box) don't close it
            dd.Closing += (s, e) =>
            {
                if (e.CloseReason == ToolStripDropDownCloseReason.AppClicked && dd.Bounds.Contains(Cursor.Position)) e.Cancel = true;
            };
            dd.Show(under, new Point(under.Width - p.Width, under.Height + Theme.S(4)));
            search.Focus();

            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string err; List<KeyValuePair<string, string>> friends;
                try { friends = engine.Vrc.Api.Friends(out err); } catch (Exception ex) { friends = new List<KeyValuePair<string, string>>(); err = ex.Message; }
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        if (dd.IsDisposed) return;
                        foreach (KeyValuePair<string, string> f in friends) all.Add(new FriendItem { Id = f.Key, Name = f.Value });
                        // people on the list who aren't in your friends list (older entries, or not loaded): keep them visible
                        foreach (string e in WhitelistEntries())
                            if (!all.Exists(f => EntryMatches(e, f.Id, f.Name)))
                            {
                                int bar = e.IndexOf('|');
                                all.Add(new FriendItem { Id = bar > 0 ? e.Substring(0, bar) : (e.StartsWith("usr_") ? e : ""), Name = bar > 0 ? e.Substring(bar + 1) : e });
                            }
                        info.Text = err ?? (friends.Count + " friends · tick who gets auto invited");
                        fill();
                    });
                }
                catch { }
            });
        }

        void RefreshVrchat()
        {
            if (vrcRelaunchStatus == null) return;
            VrcFeatures v = engine.Vrc;
            Action<Label, string> set = (l, t) => { if (l.Text != t) { l.Text = t; l.Size = l.PreferredSize; } };
            set(vrcRelaunchStatus, v.RelaunchStatus + (string.IsNullOrEmpty(v.LastWorld) ? "" : "   ·   last world: " + v.LastWorld + " (" + v.LastType + ")"));
            double eye = v.Avatar.EyeHeight;
            set(vrcAvatarLabel, (double.IsNaN(eye) ? "Eye height: --" : "Eye height: " + eye.ToString("0.00") + " m") + "   ·   " + v.Avatar.Status);
            set(vrcAccountStatus, v.Api.Status);
            set(vrcInviteStatus, v.Api.InviteStatus);
            set(vrcHeightStatus, v.HeightStatus);        }

        // ------------------------------------------------------------ Chat page: speech to text, translator, status messages
        Label speechStatus, speechNow, transStatus, statusNow, speechRejected;
        ValueSlider speechConfSlider;
        TextBox transcriptBox;
        ComboBox chatToCombo, chatMicCombo; Action chatFillMics;
        int transcriptVersion = -1;

        void BuildChatPage(FlowLayoutPanel page)
        {
            // ---- speech to text
            SettingsSection sp = new SettingsSection("Speech to text",
                "Turns what you say into text for the VRChat chatbox (and the translator). Uses Windows' speech recognition and your default microphone (in VR: set the headset's mic as Windows' default).");
            BoolSetting(sp, "Listen", "Turn it on while you want your speech shown", "chat.listen", false);
            speechStatus = Ui.Label("", Theme.Small, Theme.Muted);
            speechStatus.MaximumSize = new Size(Theme.S(640), 0);
            sp.Wide(speechStatus);
            string[] engKeys = { "online", "auto", "offline" }, engNames = { "Microsoft online (best quality)", "Microsoft online, then offline", "Windows offline (no internet)" };
            ComboBox eng = Ui.Combo(engNames, Math.Max(0, Array.IndexOf(engKeys, store.GetStr("chat.engine", "online")))); eng.Width = Theme.S(260);
            eng.SelectedIndexChanged += delegate { store.Set("chat.engine", engKeys[eng.SelectedIndex]); ScheduleSave(); };
            sp.Row("Speech engine", "Online needs Settings → Privacy & security → Speech → Online speech recognition", eng);
            // microphone: Windows' default, or a specific one (re-scanned whenever the list opens)
            ComboBox micBox = Ui.Combo(new string[0], 0); micBox.Width = Theme.S(330);
            bool micFilling = false;
            Action fillMics = delegate
            {
                micFilling = true;
                try
                {
                    string want = store.GetStr("chat.microphone", "");
                    micBox.Items.Clear();
                    micBox.Items.Add("Windows default microphone");
                    foreach (MicInfo m in Mics.List()) micBox.Items.Add(m.Name);
                    int sel = 0;
                    for (int i = 1; i < micBox.Items.Count; i++) if ((string)micBox.Items[i] == want) sel = i;
                    if (want.Length > 0 && sel == 0) { micBox.Items.Add(want + "  (not connected)"); sel = micBox.Items.Count - 1; }
                    micBox.SelectedIndex = sel;
                }
                finally { micFilling = false; }
            };
            fillMics();
            micBox.DropDown += delegate { fillMics(); };
            micBox.SelectedIndexChanged += delegate
            {
                if (micFilling) return;
                string item = (string)micBox.SelectedItem;
                if (item.EndsWith("  (not connected)")) return;
                store.Set("chat.microphone", micBox.SelectedIndex == 0 ? "" : item); ScheduleSave();
            };
            sp.Row("Microphone", "A specific mic uses the offline engine (online always uses Windows' default)", micBox);
            chatMicCombo = micBox; chatFillMics = fillMics;
            List<string> langs = Transcriber.OnlineLanguages();
            foreach (string l in Transcriber.OfflineLanguages()) if (!langs.Contains(l)) langs.Add(l);
            if (langs.Count == 0) langs.Add("en-US");
            langs.Sort(StringComparer.OrdinalIgnoreCase);
            string[] langNames = langs.ConvertAll(l => { try { return new CultureInfo(l).DisplayName + "  (" + l + ")"; } catch { return l; } }).ToArray();
            ComboBox lang = Ui.Combo(langNames, Math.Max(0, langs.IndexOf(store.GetStr("chat.language", "en-US")))); lang.Width = Theme.S(260);
            lang.SelectedIndexChanged += delegate { store.Set("chat.language", langs[lang.SelectedIndex]); ScheduleSave(); };
            sp.Row("Language you speak", null, lang);
            BoolSetting(sp, "Send to chatbox", "What you say appears in the chatbox (stats pause meanwhile)", "chat.toChatbox", true);
            NumSetting(sp, "Keep it in the chatbox for", "seconds before your stats come back", "chat.holdSeconds", 8, 2, 60, 1, 0);
            speechNow = Ui.Label("", Theme.Body, Theme.Accent);
            speechNow.MaximumSize = new Size(Theme.S(640), 0);
            sp.Wide(speechNow);
            page.Controls.Add(sp.Finish());

            // ---- offline engine accuracy
            SettingsSection acc = new SettingsSection("Offline accuracy",
                "Windows' offline engine (used for a chosen microphone) is less accurate than online dictation. These help it hear you right.");
            ValueSlider conf = new ValueSlider(0, 90, 1, 0, store.GetNum("chat.minConfidence", 0.5) * 100);
            speechConfSlider = conf;
            conf.ValueChanged += delegate { store.Set("chat.minConfidence", Math.Round(conf.Value) / 100.0); ScheduleSave(); };
            acc.Row("Accuracy filter", "% sure it must be before sending; higher = fewer wrong words, but quiet / unclear speech is skipped (50 = default)", conf);
            speechRejected = Ui.Label("", Theme.Small, Theme.Muted); speechRejected.MaximumSize = new Size(Theme.S(640), 0);
            acc.Wide(speechRejected);
            BoolSetting(acc, "Boost a quiet microphone", "Raises the chosen mic to a steady speech level (e.g. Virtual Desktop's mic)", "chat.autoGain", true);
            acc.Text("Your words and phrases (one per line): names, greetings, things you say a lot. They're recognised exactly when you say them.");
            TextBox phrases = new TextBox(); phrases.Multiline = true; phrases.ScrollBars = ScrollBars.Vertical; phrases.AcceptsReturn = true;
            phrases.Height = Theme.S(90); phrases.BorderStyle = BorderStyle.FixedSingle; phrases.BackColor = Theme.Input; phrases.ForeColor = Theme.Text; phrases.Font = Theme.Body;
            ArrayList savedPh = store.Get("chat.phrases") as ArrayList;
            if (savedPh != null) phrases.Text = string.Join("\r\n", Array.ConvertAll(savedPh.ToArray(), x => Convert.ToString(x)));
            phrases.TextChanged += delegate
            {
                ArrayList list = new ArrayList();
                foreach (string line in phrases.Text.Replace("\r", "").Split('\n')) if (line.Trim().Length > 0) list.Add(line.Trim());
                store.Set("chat.phrases", list); ScheduleSave();
            };
            acc.Wide(phrases);
            FlatButton train = new FlatButton("Train to my voice", false);
            train.Click += delegate
            {
                try { System.Diagnostics.Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"Speech\SpeechUX\SpeechUXWiz.exe"), "UserTraining"); }
                catch (Exception ex) { Engine.Log("Couldn't open Windows' speech training: " + ex.Message); }
            };
            acc.Row("Voice training", "Opens Windows' speech training: read a few sentences and the offline engine learns your voice (the biggest improvement)", train);
            page.Controls.Add(acc.Finish());

            // ---- translator
            SettingsSection tr = new SettingsSection("Translator",
                "Translates what you say (or type below) before it goes to the chatbox. MyMemory is free with no key (about 5000 characters a day); DeepL and LibreTranslate use your own key / server.");
            BoolSetting(tr, "Translate", null, "chat.translate", false);
            string[] provKeys = Array.ConvertAll(Translator.Providers, p => p[0]), provNames = Array.ConvertAll(Translator.Providers, p => p[1]);
            ComboBox prov = Ui.Combo(provNames, Math.Max(0, Array.IndexOf(provKeys, store.GetStr("chat.provider", "mymemory")))); prov.Width = Theme.S(260);
            prov.SelectedIndexChanged += delegate { store.Set("chat.provider", provKeys[prov.SelectedIndex]); ScheduleSave(); };
            tr.Row("Service", null, prov);
            TextBox key = TextSetting(tr, "API key", "DeepL (free keys end in :fx) or LibreTranslate", "chat.apiKey", "", 260);
            key.UseSystemPasswordChar = true;
            TextSetting(tr, "LibreTranslate server", "e.g. https://libretranslate.com or your own (empty = libretranslate.com)", "chat.server", "", 260);
            string[] fromKeys = new string[Langs.List.Length + 1], fromNames = new string[Langs.List.Length + 1];
            fromKeys[0] = "auto"; fromNames[0] = "Detect automatically";
            for (int i = 0; i < Langs.List.Length; i++) { fromKeys[i + 1] = Langs.List[i][0]; fromNames[i + 1] = Langs.List[i][1]; }
            ComboBox from = Ui.Combo(fromNames, Math.Max(0, Array.IndexOf(fromKeys, store.GetStr("chat.from", "auto"))));
            from.SelectedIndexChanged += delegate { store.Set("chat.from", fromKeys[from.SelectedIndex]); ScheduleSave(); };
            tr.Row("From", null, from);
            string[] toKeys = Array.ConvertAll(Langs.List, l => l[0]), toNames = Array.ConvertAll(Langs.List, l => l[1]);
            ComboBox to = Ui.Combo(toNames, Math.Max(0, Array.IndexOf(toKeys, store.GetStr("chat.to", "en"))));
            to.SelectedIndexChanged += delegate { store.Set("chat.to", toKeys[to.SelectedIndex]); ScheduleSave(); };
            tr.Row("To", null, to);
            chatToCombo = to;
            string[] outKeys = { "both", "translation", "original" }, outNames = { "Original + translation", "Translation only", "Original only" };
            ComboBox outp = Ui.Combo(outNames, Math.Max(0, Array.IndexOf(outKeys, store.GetStr("chat.output", "both")))); outp.Width = Theme.S(220);
            outp.SelectedIndexChanged += delegate { store.Set("chat.output", outKeys[outp.SelectedIndex]); ScheduleSave(); };
            tr.Row("In the chatbox", null, outp);
            transStatus = Ui.Label("", Theme.Small, Theme.Muted);
            tr.Row("Status", null, transStatus);
            // type instead of talking
            TextBox typed = Ui.TextBox(""); typed.Width = Theme.S(420);
            FlatButton send = new FlatButton("Send", true);
            Action doSend = delegate
            {
                string t0 = typed.Text.Trim();
                if (t0.Length == 0) return;
                engine.Chat.Said(t0, true);
                typed.Text = "";
            };
            send.Click += delegate { doSend(); };
            typed.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; doSend(); } };
            tr.Row("Type a message", "Enter sends it (translated if Translate is on)", send);
            tr.Wide(typed);
            page.Controls.Add(tr.Finish());

            // ---- transcript
            SettingsSection ts = new SettingsSection("Transcript", "Everything you've said or typed this session, with its translation.");
            transcriptBox = new TextBox(); transcriptBox.Multiline = true; transcriptBox.ReadOnly = true; transcriptBox.ScrollBars = ScrollBars.Vertical;
            transcriptBox.Height = Theme.S(170); transcriptBox.BorderStyle = BorderStyle.FixedSingle; transcriptBox.BackColor = Theme.Input;
            transcriptBox.ForeColor = Theme.Text; transcriptBox.Font = Theme.Body;
            ts.Wide(transcriptBox);
            page.Controls.Add(ts.Finish());

            // ---- chatbox status
            SettingsSection st = new SettingsSection("Chatbox status",
                "Your own status messages. They take turns as the “Status message” line (a card on the Stats tab, like the other stats).");
            BoolSetting(st, "Show status messages", null, "chat.status.enabled", true);
            NumSetting(st, "Change every", "seconds", "chat.status.everySeconds", 10, 3, 600, 1, 0);
            st.Text("Messages (one per line):");
            TextBox msgs = new TextBox(); msgs.Multiline = true; msgs.ScrollBars = ScrollBars.Vertical; msgs.AcceptsReturn = true;
            msgs.Height = Theme.S(120); msgs.BorderStyle = BorderStyle.FixedSingle; msgs.BackColor = Theme.Input; msgs.ForeColor = Theme.Text; msgs.Font = Theme.Body;
            ArrayList saved = store.Get("chat.status.messages") as ArrayList;
            if (saved != null) msgs.Text = string.Join("\r\n", Array.ConvertAll(saved.ToArray(), x => Convert.ToString(x)));
            msgs.TextChanged += delegate
            {
                ArrayList list = new ArrayList();
                foreach (string line in msgs.Text.Replace("\r", "").Split('\n')) if (line.Trim().Length > 0) list.Add(line.Trim());
                store.Set("chat.status.messages", list); ScheduleSave();
            };
            st.Wide(msgs);
            statusNow = Ui.Label("", Theme.Body, Theme.Accent);
            statusNow.MaximumSize = new Size(Theme.S(500), 0);
            FlatButton next = new FlatButton("Next message", false);
            next.Click += delegate { engine.Chat.NextStatus(); };
            st.Row("Now showing", null, next);
            st.Wide(statusNow);
            page.Controls.Add(st.Finish());
        }

        void RefreshChat()
        {
            if (speechStatus == null) return;
            ChatFeatures ch = engine.Chat;
            string s1 = "Status: " + ch.Speech.Status;
            if (speechStatus.Text != s1) { speechStatus.Text = s1; speechStatus.Size = speechStatus.PreferredSize; }
            string rj = ch.Speech.LastRejected;
            string s5 = string.IsNullOrEmpty(rj) ? "" : "Last thing skipped by the filter: “" + rj + "”";
            if (speechRejected != null && speechRejected.Text != s5) { speechRejected.Text = s5; speechRejected.Size = speechRejected.PreferredSize; }
            string s2 = ch.Partial.Length > 0 ? "🎤 " + ch.Partial : "";
            if (speechNow.Text != s2) { speechNow.Text = s2; speechNow.Size = speechNow.PreferredSize; }
            string s3 = ch.TranslateStatus;
            if (transStatus.Text != s3) { transStatus.Text = s3; transStatus.Size = transStatus.PreferredSize; transStatus.Left = transStatus.Parent.Width - Theme.S(18) - transStatus.Width; }
            string s4 = ch.CurrentStatus(CurrentConfigForStatus()) ?? "(nothing: add messages above, and keep the switch on)";
            if (statusNow.Text != s4) { statusNow.Text = s4; statusNow.Size = statusNow.PreferredSize; }
            if (ch.Version != transcriptVersion)
            {
                transcriptVersion = ch.Version;
                StringBuilder sb = new StringBuilder();
                foreach (ChatLine l in ch.History())
                {
                    sb.Append("[").Append(l.Time.ToString("HH:mm")).Append("] ").Append(l.Typed ? "⌨ " : "").Append(l.Text);
                    if (!string.IsNullOrEmpty(l.Translation)) sb.Append("  →  ").Append(l.Translation);
                    if (!string.IsNullOrEmpty(l.Error)) sb.Append("  (").Append(l.Error).Append(")");
                    sb.Append("\r\n");
                }
                transcriptBox.Text = sb.ToString();
                transcriptBox.SelectionStart = transcriptBox.TextLength; transcriptBox.ScrollToCaret();
            }
        }

        // the status preview reads the settings as they are in the window right now
        Config CurrentConfigForStatus()
        {
            Config c = new Config();
            c.StatusOn = store.GetBool("chat.status.enabled", true);
            c.StatusSeconds = Math.Max(3, (int)store.GetNum("chat.status.everySeconds", 10));
            ArrayList m = store.Get("chat.status.messages") as ArrayList;
            c.StatusMessages = new List<string>();
            if (m != null) foreach (object o in m) c.StatusMessages.Add(Convert.ToString(o));
            return c;
        }

        // ------------------------------------------------------------ Tracking page
        Label smoothStatus, calStatus;

        void BuildTrackingPage(FlowLayoutPanel page)
        {
            SettingsSection s = new SettingsSection("Smooth tracking",
                "Smooths out shaky tracking in SteamVR, using the OpenVR-SmoothTracking driver. Higher = smoother, but movement lags a little more. Changes apply live.");
            smoothSwitch = BoolSetting(s, "Smoothing from OSC Stats", "Off = OSC Stats leaves the smoothing alone (e.g. to use the SmoothTracking app instead)", "tracking.smoothing", true);
            smoothStatus = Ui.Label("", Theme.Small, Theme.Muted);
            s.Row("Status", null, smoothStatus);
            string[] keys = { "hmd", "controllers", "trackers" };
            string[] names = { "Headset (HMD)", "Controllers", "Trackers" };
            string[] hints = { "High values can cause VR sickness. Keep it low", "Hands", "Full-body trackers" };
            int[] defs = { 10, 10, 30 };
            ValueSlider[] sl = new ValueSlider[3];
            for (int i = 0; i < 3; i++)
            {
                string path = "tracking." + keys[i];
                ValueSlider v = new ValueSlider(0, 100, 1, 0, store.GetNum(path, defs[i]));
                v.ValueChanged += delegate { store.Set(path, (int)v.Value); ScheduleSave(); };
                sl[i] = s.Row(names[i], hints[i], v);
            }
            smoothSliders = sl;
            FlatButton reset = new FlatButton("Reset to defaults (10 / 10 / 30)", false);
            reset.Click += delegate { for (int i = 0; i < 3; i++) sl[i].Value = defs[i]; };
            s.Row("Reset", "Headset 10, controllers 10, trackers 30", reset);
            page.Controls.Add(s.Finish());

            SettingsSection lo = new SettingsSection("Tracking Estimation",
                "When a tracker loses tracking (blocked from the base stations), OSC Stats estimates where it is: it keeps it in the same spot relative to you (it turns with your body) and uses the tracker's own rotation if that still works, instead of letting it freeze or fly off. Needs Space Calibrator's SteamVR driver.");
            lossSwitch = BoolSetting(lo, "Tracking Estimation", "If trackers lose tracking, OSC Stats estimates where they move until tracking returns", "tracking.estimateLostTrackers", false);
            lossStrength = new ValueSlider(0, 100, 1, 0, store.GetNum("tracking.lossStrength", 100));
            lossStrength.ValueChanged += delegate { store.Set("tracking.lossStrength", (int)Math.Round(lossStrength.Value)); ScheduleSave(); };
            lo.Row("Estimation strength", "% of your movement a lost tracker follows: 100 = fully with you, 50 = half way, 0 = stays where it lost tracking", lossStrength);
            lossStatus = Ui.Label("", Theme.Small, Theme.Muted);
            lo.Row("Right now", null, lossStatus);
            page.Controls.Add(lo.Finish());

            SettingsSection c = new SettingsSection("Space calibration",
                "Lines up devices from a second tracking system (e.g. Lighthouse / Tundra trackers) with your headset's system (e.g. Quest). OSC Stats does the calibration itself; it only needs the SteamVR driver that comes with Space Calibrator (free on Steam).");
            calStatus = Ui.Label("", Theme.Body, Theme.Accent);
            calStatus.MaximumSize = new Size(Theme.S(640), 0);
            c.Wide(calStatus);
            calWarn = Ui.Label("", Theme.Small, Theme.Warn);
            calWarn.MaximumSize = new Size(Theme.S(640), 0);
            c.Wide(calWarn);
            calRef = Ui.Combo(new string[0], 0); calRef.Width = Theme.S(330);
            calRef.SelectedIndexChanged += delegate { if (!calFilling && calRef.SelectedItem is CalDevice) { store.Set("tracking.calibration.referenceDevice", ((CalDevice)calRef.SelectedItem).Serial); ScheduleSave(); } };
            c.Row("Reference device", "From the headset's system (headset or a controller)", calRef);
            calTarget = Ui.Combo(new string[0], 0); calTarget.Width = Theme.S(330);
            calTarget.SelectedIndexChanged += delegate { if (!calFilling && calTarget.SelectedItem is CalDevice) { store.Set("tracking.calibration.targetDevice", ((CalDevice)calTarget.SelectedItem).Serial); ScheduleSave(); } };
            c.Row("Target device", "From the other system (a tracker or controller)", calTarget);
            calButton = new FlatButton("Calibrate (15 s)", true); calButton.Width = Theme.S(170);
            calButton.Click += delegate
            {
                if (engine.Calibration.Busy) { engine.Calibration.RequestCancel(); return; }
                SaveNow();   // the engine reads the chosen devices from config.json
                engine.Calibration.RequestCalibrate();
            };
            c.Row("Calibrate", "Hold the two devices tightly together, then slowly move and turn them in every direction", calButton);
            calUse = BoolSetting(c, "Use calibration", "Applies the offset to every device of the target system", "tracking.calibration.enabled", false);
            calCont = BoolSetting(c, "Continuous calibration", "For a tracker fixed to the headset or a controller: keeps re-aligning while you play", "tracking.calibration.continuous", false);
            calCheck = new ValueSlider(1, 60, 1, 0, store.GetNum("tracking.calibration.checkEverySeconds", 5));
            calCheck.ValueChanged += delegate { store.Set("tracking.calibration.checkEverySeconds", (int)calCheck.Value); ScheduleSave(); };
            c.Row("Check every", "Continuous: seconds between alignment checks", calCheck);
            calMm = new ValueSlider(1, 50, 1, 0, store.GetNum("tracking.calibration.recalibrateAboveMm", 5));
            calMm.ValueChanged += delegate { store.Set("tracking.calibration.recalibrateAboveMm", (int)calMm.Value); ScheduleSave(); };
            c.Row("Recalibrate when off by", "Continuous: millimetres of drift before it re-aligns", calMm);
            calDeg = new ValueSlider(0.1, 5, 0.1, 1, store.GetNum("tracking.calibration.recalibrateAboveDegrees", 1.0));
            calDeg.ValueChanged += delegate { store.Set("tracking.calibration.recalibrateAboveDegrees", Math.Round(calDeg.Value, 1)); ScheduleSave(); };
            c.Row("…or turned by", "Continuous: degrees of drift before it re-aligns", calDeg);
            calHide = BoolSetting(c, "Hide that tracker from games", "VRChat and other games can't see it or use it in full-body calibration (T-pose)", "tracking.calibration.hideTargetFromGames", true);
            FlatButton clear = new FlatButton("Clear calibration", false);
            clear.Click += delegate
            {
                if (PromptDialog.Ask(this, "Clear calibration", "Remove the calibration? Devices of the other tracking system go back to their own positions.", "Clear", "Cancel") == 0)
                    engine.Calibration.RequestClear();
            };
            c.Row("Clear", "Removes the offset from all devices", clear);
            page.Controls.Add(c.Finish());
        }

        ComboBox calRef, calTarget;
        FlatButton calButton;
        ToggleSwitch calUse, calCont, calHide, smoothSwitch;
        ValueSlider[] smoothSliders;
        ValueSlider calCheck, calMm, calDeg;
        ToggleSwitch lossSwitch; Label lossStatus; ValueSlider lossStrength;
        ComboBox battAttach; ValueSlider battWarn;

        // a Tracking change made in the SteamVR dashboard panel: save it and show it here too
        void DashTracking(string a)
        {
            Action<ToggleSwitch, string, bool> flip = delegate (ToggleSwitch sw, string path, bool def)
            {
                bool v = !store.GetBool(path, def);
                store.Set(path, v); if (sw != null) sw.SetSilently(v);
                ScheduleSave();
            };
            string[] keys = { "hmd", "controllers", "trackers" };
            int[] defs = { 10, 10, 30 };
            // on/off settings from the other VR tabs
            string[][] flips = {
                new[] { "ov:fit", "overlay.fitToText", "1" },
                new[] { "bat:show", "battery.overlay", "1" }, new[] { "bat:low", "battery.lowWarning", "1" },
                new[] { "dc:ptt", "discord.pushToTalk", "0" }, new[] { "dc:autoptt", "discord.autoPushToTalk", "1" },
                new[] { "dc:pttfollowsvr", "discord.pushToTalkFollowsSteamVr", "0" },
                new[] { "dc:popups", "discord.popups", "1" }, new[] { "dc:emotes", "discord.customEmotes7tv", "1" },
                new[] { "opt:updates", "ui.autoUpdates", "1" },
                new[] { "chat:listen", "chat.listen", "0" }, new[] { "chat:tochat", "chat.toChatbox", "1" },
                new[] { "chat:translate", "chat.translate", "0" }, new[] { "chat:status", "chat.status.enabled", "1" },
                new[] { "space:drag", "playspace.drag", "1" }, new[] { "space:gravity", "playspace.gravity", "0" },
                new[] { "space:hideboundary", "playspace.hideBoundary", "0" }, new[] { "space:center", "playspace.markCenter", "0" },
                new[] { "space:bed", "playspace.bed", "0" }, new[] { "space:autoheight", "playspace.autoHeightCalibration", "0" },
                new[] { "vrc:relaunch", "vrchat.relaunch", "1" }, new[] { "vrc:avatar", "vrchat.avatarHeight", "1" },
                new[] { "vrc:heighton", "vrchat.heightParamOn", "0" },
                new[] { "vrc:autoinvite", "vrchat.autoInvite", "0" }, new[] { "vrc:reply", "vrchat.replyOthers", "0" }, new[] { "vrc:accept", "vrchat.acceptInvites", "0" } };
            if (a == "dc:ptt")
            {
                bool enabled = !store.GetBool("discord.pushToTalk", false);
                ToggleSwitch sw0; boolSwitches.TryGetValue("discord.pushToTalk", out sw0);
                store.Set("discord.pushToTalk", enabled); if (sw0 != null) sw0.SetSilently(enabled);
                ScheduleSave();
                engine.EngineRequests.Enqueue(enabled ? "discord:ptt:set:1" : "discord:ptt:set:0");
                return;
            }
            foreach (string[] f in flips)
                if (a == f[0])
                {
                    ToggleSwitch sw0; boolSwitches.TryGetValue(f[1], out sw0);
                    flip(sw0, f[1], f[2] == "1");
                    return;
                }
            if (a == "dc:rpc") { TogglePresence(); return; }
            if (a == "opt:checknow") { CheckForUpdates(true); return; }
            if (a == "update:accept") { ResolveUpdate(true); return; }
            if (a == "update:decline") { ResolveUpdate(false); return; }
            if (a.StartsWith("device:toggle:"))
            {
                string key; try { key = Uri.UnescapeDataString(a.Substring(14)); } catch { return; }
                VrDevice d = engine.DeviceList.Find(x => x.Key == key);
                if (d == null) return;
                store.Set("battery.devices." + key + ".show", !d.Show); ScheduleSave(); return;
            }
            if (a.StartsWith("vrc:friend:"))
            {
                string entry;
                try { entry = Uri.UnescapeDataString(a.Substring(11)); } catch { return; }
                int bar = entry.IndexOf('|');
                string id = bar > 0 ? entry.Substring(0, bar) : (entry.StartsWith("usr_") ? entry : "");
                string name = bar > 0 ? entry.Substring(bar + 1) : entry;
                List<string> wl = WhitelistEntries();
                bool wasOn = wl.Exists(x => EntryMatches(x, id, name));
                wl.RemoveAll(x => EntryMatches(x, id, name));
                if (!wasOn && entry.Trim().Length > 0) wl.Add(entry.Trim());
                store.Set("vrchat.whitelist", new ArrayList(wl));
                ScheduleSave(); return;
            }
            if (a.StartsWith("space:height:"))
            {
                double step; if (!double.TryParse(a.Substring(13), NumberStyles.Float, CultureInfo.InvariantCulture, out step)) return;
                double v = Math.Max(-2, Math.Min(2, Math.Round(store.GetNum("playspace.height", 0) + step, 2)));
                store.Set("playspace.height", v); if (spaceHeight != null) spaceHeight.SetSilently(v);
                ScheduleSave(); return;
            }
            if (a.StartsWith("vrc:heightset:"))   // the VR panel's slider: 0..995 => 0.05..10.00 m in 0.01 m steps
            {
                int step; if (!int.TryParse(a.Substring(14), out step)) return;
                double v = Math.Round(0.05 + Math.Max(0, Math.Min(995, step)) * 0.01, 2);
                store.Set("vrchat.heightValueMeters", v); if (vrcHeightSlider != null) vrcHeightSlider.SetSilently(v);
                ScheduleSave(); return;
            }
            if (a.StartsWith("vrc:height:"))
            {
                double step; if (!double.TryParse(a.Substring(11), NumberStyles.Float, CultureInfo.InvariantCulture, out step)) return;
                double v = Math.Max(0.05, Math.Min(10, Math.Round(store.GetNum("vrchat.heightValueMeters", 1.6) + step, 2)));
                store.Set("vrchat.heightValueMeters", v); if (vrcHeightSlider != null) vrcHeightSlider.SetSilently(v);
                ScheduleSave(); return;
            }
            if (a.StartsWith("space:bedh:"))
            {
                double step; if (!double.TryParse(a.Substring(11), NumberStyles.Float, CultureInfo.InvariantCulture, out step)) return;
                double v = Math.Max(0, Math.Min(1.5, Math.Round(store.GetNum("playspace.bedHeight", 0.6) + step, 2)));
                store.Set("playspace.bedHeight", v); if (bedHeight != null) bedHeight.SetSilently(v);
                ScheduleSave(); return;
            }
            if (a.StartsWith("space:sens:") || a.StartsWith("space:grav:"))
            {
                bool sens = a.StartsWith("space:sens:");
                double step; if (!double.TryParse(a.Substring(11), NumberStyles.Float, CultureInfo.InvariantCulture, out step)) return;
                string path = sens ? "playspace.dragSensitivity" : "playspace.gravityStrength";
                double v = Math.Round(store.GetNum(path, sens ? 1.0 : 9.8) + step, sens ? 2 : 1);
                v = sens ? Math.Max(0.1, Math.Min(12, v)) : Math.Max(0.5, Math.Min(30, v));
                store.Set(path, v);
                ValueSlider vs = sens ? dragSens : gravSlider; if (vs != null) vs.SetSilently(v);
                ScheduleSave(); return;
            }
            if (a.StartsWith("chat:mic:set:"))   // picked in the VR panel's mic dropdown
            {
                string name = a.Substring(13);
                if (chatMicCombo == null) { store.Set("chat.microphone", name == "Windows default" ? "" : name); ScheduleSave(); return; }
                if (chatFillMics != null) chatFillMics();
                if (name == "Windows default") { chatMicCombo.SelectedIndex = 0; return; }
                for (int i = 1; i < chatMicCombo.Items.Count; i++)
                    if ((string)chatMicCombo.Items[i] == name) { chatMicCombo.SelectedIndex = i; return; }
                return;
            }
            if (a == "chat:mic:next")
            {
                if (chatMicCombo == null) return;
                if (chatFillMics != null) chatFillMics();
                int n = chatMicCombo.Items.Count, i = chatMicCombo.SelectedIndex;
                for (int k = 1; k <= n; k++)   // next connected mic (skip a "not connected" entry)
                {
                    int j = (i + k) % n;
                    if (!((string)chatMicCombo.Items[j]).EndsWith("  (not connected)")) { chatMicCombo.SelectedIndex = j; break; }
                }
                return;
            }
            if (a == "chat:to:next")
            {
                if (chatToCombo != null && chatToCombo.Items.Count > 0) chatToCombo.SelectedIndex = (chatToCombo.SelectedIndex + 1) % chatToCombo.Items.Count;   // saves
                return;
            }
            if (a.StartsWith("chat:conf:"))
            {
                int step; if (!int.TryParse(a.Substring(10), out step)) return;
                int v = Math.Max(0, Math.Min(90, (int)Math.Round(store.GetNum("chat.minConfidence", 0.5) * 100) + step));
                store.Set("chat.minConfidence", v / 100.0); if (speechConfSlider != null) speechConfSlider.SetSilently(v);
                ScheduleSave(); return;
            }
            if (a.StartsWith("chat:statussec:"))
            {
                int step; if (!int.TryParse(a.Substring(15), out step)) return;
                store.Set("chat.status.everySeconds", Math.Max(3, Math.Min(600, (int)store.GetNum("chat.status.everySeconds", 10) + step)));
                ScheduleSave(); return;
            }
            if (a.StartsWith("ov:opacity:"))
            {
                int step; if (!int.TryParse(a.Substring(11), out step)) return;
                double v = Math.Max(0.1, Math.Min(1, Math.Round(store.GetNum("overlay.opacity", 1) + step / 100.0, 2)));
                store.Set("overlay.opacity", v); ScheduleSave(); return;
            }
            if (a.StartsWith("ov:width:"))
            {
                string[] p = a.Split(':');   // ov:width:hmd:1  (centimetres)
                int step; if (p.Length != 4 || Array.IndexOf(AttachKeys, p[2]) < 0 || !int.TryParse(p[3], out step)) return;
                string path = "overlay." + p[2] + ".widthMeters";
                store.Set(path, Math.Max(0.03, Math.Min(2, Math.Round(store.GetNum(path, 0.17) + step / 100.0, 2)))); ScheduleSave(); return;
            }
            if (a == "bat:hand:left" || a == "bat:hand:right")
            {
                if (battAttach != null) battAttach.SelectedIndex = a.EndsWith("right") ? 1 : 0;   // saves + mirrors
                return;
            }
            if (a.StartsWith("bat:warn:"))
            {
                int step; if (!int.TryParse(a.Substring(9), out step)) return;
                int v = Math.Max(5, Math.Min(25, (int)store.GetNum("battery.lowWarningPercent", 20) + step));
                store.Set("battery.lowWarningPercent", v); if (battWarn != null) battWarn.SetSilently(v);
                ScheduleSave(); return;
            }
            if (a.StartsWith("opt:accent:")) { store.Set("ui.colors.accent", a.Substring(11)); RefreshThemeIcons(); ScheduleSave(); return; }
            if (a == "opt:colors:reset")
            {
                store.Set("ui.colors.accent", Theme.DefAccent); store.Set("ui.colors.background", Theme.DefBg);
                store.Set("ui.colors.panels", Theme.DefCard); store.Set("ui.colors.text", Theme.DefText);
                RefreshThemeIcons();
                ScheduleSave(); return;
            }
            if (a == "smooth:on") flip(smoothSwitch, "tracking.smoothing", true);
            else if (a == "smooth:reset") { for (int i = 0; i < 3; i++) { store.Set("tracking." + keys[i], defs[i]); if (smoothSliders != null) smoothSliders[i].SetSilently(defs[i]); } ScheduleSave(); }
            else if (a.StartsWith("smooth:"))
            {
                string[] p = a.Split(':');   // smooth:hmd:35
                int v, i = Array.IndexOf(keys, p.Length == 3 ? p[1] : "");
                if (i >= 0 && int.TryParse(p[2], out v))
                {
                    v = Math.Max(0, Math.Min(100, v));
                    store.Set("tracking." + keys[i], v); if (smoothSliders != null) smoothSliders[i].SetSilently(v);
                    ScheduleSave();
                }
            }
            else if (a == "loss") flip(lossSwitch, "tracking.estimateLostTrackers", false);
            else if (a == "cal:use") flip(calUse, "tracking.calibration.enabled", false);
            else if (a == "cal:cont") flip(calCont, "tracking.calibration.continuous", false);
            else if (a == "cal:hide") flip(calHide, "tracking.calibration.hideTargetFromGames", true);
            else if (a.StartsWith("loss:strset:"))   // the VR panel's strength slider: 0..100
            {
                int v; if (!int.TryParse(a.Substring(12), out v)) return;
                v = Math.Max(0, Math.Min(100, v));
                store.Set("tracking.lossStrength", v); if (lossStrength != null) lossStrength.SetSilently(v);
                ScheduleSave();
            }
            else if (a.StartsWith("loss:str:"))
            {
                int step; if (!int.TryParse(a.Substring(9), out step)) return;
                int v = Math.Max(0, Math.Min(100, (int)store.GetNum("tracking.lossStrength", 100) + step));
                store.Set("tracking.lossStrength", v); if (lossStrength != null) lossStrength.SetSilently(v);
                ScheduleSave();
            }
            else if (a.StartsWith("cal:check:") || a.StartsWith("cal:mm:"))
            {
                bool check = a.StartsWith("cal:check:");
                int step; if (!int.TryParse(a.Substring(check ? 10 : 7), out step)) return;
                string path = check ? "tracking.calibration.checkEverySeconds" : "tracking.calibration.recalibrateAboveMm";
                int v = (int)store.GetNum(path, 5) + step;
                v = check ? Math.Max(1, Math.Min(60, v)) : Math.Max(1, Math.Min(50, v));
                store.Set(path, v);
                ValueSlider vs = check ? calCheck : calMm; if (vs != null) vs.SetSilently(v);
                ScheduleSave();
            }
            else if (a == "cal:ref:next" || a == "cal:target:next")
            {
                calDevSig = null; FillCalCombos();   // make sure the lists are current
                ComboBox cb = a == "cal:ref:next" ? calRef : calTarget;
                if (cb.Items.Count > 0) cb.SelectedIndex = (cb.SelectedIndex + 1) % cb.Items.Count;   // saves via its handler
                if (cb.Items.Count == 1)   // same item: still make sure it's saved
                { store.Set(a == "cal:ref:next" ? "tracking.calibration.referenceDevice" : "tracking.calibration.targetDevice", ((CalDevice)cb.Items[0]).Serial); ScheduleSave(); }
            }
        }
        Label calWarn;
        bool calFilling;
        string calDevSig;

        void FillCalCombos()
        {
            Calibrator cal = engine.Calibration;
            List<CalDevice> devs = cal.Devices;
            string sig = cal.HmdSystem + "|" + string.Join("|", devs.ConvertAll(d => d.Serial + d.Name).ToArray());
            if (sig == calDevSig) return;
            calDevSig = sig;
            calFilling = true;
            try
            {
                string refSel = store.GetStr("tracking.calibration.referenceDevice", ""), tgtSel = store.GetStr("tracking.calibration.targetDevice", "");
                calRef.Items.Clear(); calTarget.Items.Clear();
                foreach (CalDevice d in devs)
                {
                    if (d.System == cal.HmdSystem) calRef.Items.Add(d); else calTarget.Items.Add(d);
                }
                for (int i = 0; i < calRef.Items.Count; i++) if (((CalDevice)calRef.Items[i]).Serial == refSel) calRef.SelectedIndex = i;
                for (int i = 0; i < calTarget.Items.Count; i++) if (((CalDevice)calTarget.Items[i]).Serial == tgtSel) calTarget.SelectedIndex = i;
                // sensible picks when nothing is chosen yet: the headset, and the first other-system device
                if (calRef.SelectedIndex < 0 && calRef.Items.Count > 0)
                {
                    int h = 0; for (int i = 0; i < calRef.Items.Count; i++) if (((CalDevice)calRef.Items[i]).IsHmd) h = i;
                    calRef.SelectedIndex = h; store.Set("tracking.calibration.referenceDevice", ((CalDevice)calRef.Items[h]).Serial); ScheduleSave();
                }
                if (calTarget.SelectedIndex < 0 && calTarget.Items.Count > 0)
                { calTarget.SelectedIndex = 0; store.Set("tracking.calibration.targetDevice", ((CalDevice)calTarget.Items[0]).Serial); ScheduleSave(); }
            }
            finally { calFilling = false; }
        }

        // a calibration result from the engine -> config.json
        void SaveCalibration(string json)
        {
            try
            {
                Dictionary<string, object> d = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                foreach (KeyValuePair<string, object> kv in d) store.Set("tracking.calibration." + kv.Key, kv.Value);
                if (calUse != null && d.ContainsKey("enabled") && d["enabled"] is bool) calUse.SetSilently((bool)d["enabled"]);
                ScheduleSave();
            }
            catch (Exception e) { Engine.Log("Couldn't save the calibration: " + e.Message); }
        }

        void RefreshTracking()
        {
            if (smoothStatus == null) return;
            string s = engine.SmoothingStatus ?? "";
            if (smoothStatus.Text != s) { smoothStatus.Text = s; smoothStatus.Size = smoothStatus.PreferredSize; smoothStatus.Left = smoothStatus.Parent.Width - Theme.S(18) - smoothStatus.Width; }
            Calibrator cal = engine.Calibration;
            string ls = !engine.VrConnected ? "SteamVR isn't running" : (!cal.DriverFound ? "Needs Space Calibrator's driver" : cal.LossStatus);
            if (lossStatus.Text != ls) { lossStatus.Text = ls; lossStatus.Size = lossStatus.PreferredSize; lossStatus.Left = lossStatus.Parent.Width - Theme.S(18) - lossStatus.Width; }
            string st = !engine.VrConnected ? "SteamVR isn't running" : (cal.Status.Length > 0 ? cal.Status : "Starting…");
            if (calStatus.Text != st) { calStatus.Text = st; calStatus.Size = calStatus.PreferredSize; }
            string bt = cal.Busy ? "Cancel" : "Calibrate (15 s)";
            if (calButton.Text != bt) { calButton.Text = bt; calButton.Invalidate(); }
            if (DateTime.Now < nextCalCheck) return;
            nextCalCheck = DateTime.Now.AddSeconds(2);
            FillCalCombos();
            string w = SpaceCalibrator.Running ? "⚠  Space Calibrator's own app is running. Close it, or it and OSC Stats will fight over the offsets." :
                       (!SpaceCalibrator.Installed ? "⚠  Space Calibrator isn't installed. Its SteamVR driver is needed (get it free on Steam)." : "");
            if (calWarn.Text != w) { calWarn.Text = w; calWarn.Size = calWarn.PreferredSize; }
        }
        DateTime nextCalCheck = DateTime.MinValue;

        void RefreshDevices()
        {
            if (deviceView == null) return;
            if (deviceView.SetDevices(engine.DeviceList, engine.VrConnected))
                deviceCard.Height = deviceView.Bottom + Theme.S(12);
            string st = !engine.VrConnected ? "SteamVR isn't running" : engine.BatteryOverlayShown ? "Showing in your headset" : "Hidden";
            if (batteryState.Text != st) { batteryState.Text = st; batteryState.Size = batteryState.PreferredSize; batteryState.Left = batteryState.Parent.Width - Theme.S(18) - batteryState.Width; }
        }

        void RefreshLive()
        {
            if (engine.QuitRequested) { QuitApp(); return; }
            RefreshDiscord();
            RefreshDevices();
            RefreshTracking();
            RefreshChat();
            RefreshPlayspace();
            RefreshVrchat();
            // settings changed from the SteamVR dashboard panel
            string req;
            bool rebuild = false;
            while (engine.UiRequests.TryDequeue(out req))
            {
                if (req == "presence") TogglePresence();
                else if (req.StartsWith("playspace:calibratedHeight:"))
                {
                    int centimeters;
                    if (int.TryParse(req.Substring(req.LastIndexOf(':') + 1), out centimeters))
                    { store.Set("playspace.calibratedHeightCentimeters", centimeters); ScheduleSave(); }
                }
                else if (req.StartsWith("calibration:")) SaveCalibration(req.Substring(12));
                else if (req.StartsWith("dash:")) DashTracking(req.Substring(5));
                else if (req.StartsWith("boundaryFadeBefore:"))
                {
                    double v; if (double.TryParse(req.Substring(19), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) { store.Set("playspace.boundaryFadeBefore", v); ScheduleSave(); }
                }
                else if (req.StartsWith("mode:")) { store.Set("outputMode", req.Substring(5)); SyncModePills(); ScheduleSave(); }
                else if (req.StartsWith("custom:"))
                {
                    int n;
                    if (int.TryParse(req.Substring(7), out n))
                        ToggleCards(delegate (Dictionary<string, object> m) { object v; return m.TryGetValue("steamvrToggle", out v) && v != null && Convert.ToInt32(v) == n; });
                }
                else if (req.StartsWith("module:"))
                {
                    int i;
                    if (int.TryParse(req.Substring(7), out i) && i >= 0 && i < store.Modules.Count)
                    {
                        Dictionary<string, object> m = store.Modules[i] as Dictionary<string, object>;
                        if (m != null) { m["enabled"] = !B(m, "enabled", true); rebuild = true; ScheduleSave(); }
                    }
                }
            }
            if (rebuild) RebuildStats();

            // "Start with SteamVR" follows SteamVR's own startup list
            int al = engine.SteamVrAutoLaunch;
            if (al >= 0 && autoLaunchGrace-- <= 0)
            {
                bool changed = false;
                if ((al == 1) != store.GetBool("overlay.autoLaunchWithSteamVR", false))
                {
                    store.Set("overlay.autoLaunchWithSteamVR", al == 1);
                    if (autoLaunchSwitch != null) autoLaunchSwitch.SetSilently(al == 1);
                    changed = true;
                }
                object seen = store.Get("overlay.autoLaunchSynced");
                if (!(seen is bool) || (bool)seen != (al == 1)) { store.Set("overlay.autoLaunchSynced", al == 1); changed = true; }
                if (changed) ScheduleSave();
            }
            else if (al < 0) autoLaunchGrace = 4; // after (re)connecting, give the engine ~1 s to push the app's setting first

            string cp = engine.ChatboxPreview ?? "";
            bool chatOut = engine.ChatboxOn && store.GetStr("outputMode", "both") != "overlay";
            string paused = engine.ChatPauseStatus;
            string shown = paused != null ? "⏸  " + paused + "\n\nYour own message stays in the chatbox." : (cp.Length == 0 ? "Nothing to send yet" : cp);
            if (chatPreview.Text != shown) chatPreview.Text = shown;
            chatPreview.ForeColor = paused != null ? Theme.Warn : (chatOut && cp.Length > 0 ? Theme.Text : Theme.Muted);
            string pb = paused != null ? "Resume stats" : "Pause for chatting";
            if (pauseBtn.Text != pb) pauseBtn.Text = pb;
            pauseBtn.Primary = paused != null;
            string cnt = cp.Length + "/144";
            if (chatCount.Text != cnt) { chatCount.Text = cnt; chatCount.Left = chatCount.Parent.Width - Theme.S(22) - chatCount.PreferredWidth; }
            string op = engine.OverlayPreview ?? "";
            if (overlayPreview.Text != op) overlayPreview.Text = op;

            if (sendSwitch.Checked != engine.ChatboxOn) sendSwitch.SetSilently(engine.ChatboxOn);
            if (overlaySwitch.Checked != engine.OverlayVisible) overlaySwitch.SetSilently(engine.OverlayVisible);
            traySend.Checked = engine.ChatboxOn; trayOverlay.Checked = engine.OverlayVisible;

            string vs = engine.VrchatStatus;
            SetStatus(stVrchat, "VRChat: " + vs, vs.StartsWith("Running"), false);
            bool ovOn = store.GetStr("outputMode", "both") != "chatbox";
            string svr = engine.VrConnected ? (engine.SteamVrFps != null ? "connected · " + engine.SteamVrFps : "connected") : "not running";
            SetStatus(stSteamVr, "SteamVR: " + svr, engine.VrConnected, false);
            string vds = engine.VdStatus;
            bool vdLive = vds != null && vds != "not streaming";
            SetStatus(stVd, "VD: " + (vds ?? "off"), vdLive && vds.Contains("latency"), vdLive && !vds.Contains("latency"));
            bool lhmOn = store.GetBool("libreHardwareMonitor.enabled", true);
            SetStatus(stLhm, "LibreHardwareMonitor: " + (engine.LhmConnected ? "connected" : (lhmOn ? "not found" : "off")), engine.LhmConnected, lhmOn && !engine.LhmConnected);
            SetStatus(stFps, "Desktop FPS: " + (engine.DesktopFpsOn ? "on" : "needs admin"), engine.DesktopFpsOn, false);

            string line; int added = 0;
            while (log.Lines.TryDequeue(out line))
            {
                logBox.AppendText(line + "\r\n"); added++;
            }
            if (added > 0 && logBox.TextLength > 60000) logBox.Text = logBox.Text.Substring(logBox.TextLength - 40000);
        }

        // ------------------------------------------------------------ tray + lifetime
        void BuildTray()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Open OSC Stats", null, delegate { ShowFromTray(); });
            traySend = new ToolStripMenuItem("Send to VRChat"); traySend.Click += delegate { engine.ChatboxOn = !engine.ChatboxOn; };
            trayOverlay = new ToolStripMenuItem("Show overlay"); trayOverlay.Click += delegate { engine.SetOverlayVisible(!engine.OverlayVisible); };
            menu.Items.Add(traySend); menu.Items.Add(trayOverlay);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Quit OSC Stats", null, delegate { QuitApp(); });
            tray = new NotifyIcon();
            themedTrayIcon = Ui.MakeIcon(32); tray.Icon = themedTrayIcon; tray.Text = "OSC Stats"; tray.ContextMenuStrip = menu; tray.Visible = true;
            tray.DoubleClick += delegate { ShowFromTray(); };
            tray.BalloonTipClicked += delegate { ShowFromTray(); };
        }

        void ShowFromTray()
        {
            Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate();
            if (pendingUpdate != null) BeginInvoke((Action)ShowUpdatePrompt);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ActiveControl = null;
            string[] args = Environment.GetCommandLineArgs();
            int ti = Array.IndexOf(args, "--tab");
            int tab;
            if (ti >= 0 && ti + 1 < args.Length && int.TryParse(args[ti + 1], out tab) && tab >= 0 && tab < tabs.Length) SelectTab(tab);
            foreach (FlowLayoutPanel p in pages) p.AutoScrollPosition = new Point(0, 0);
            // started by SteamVR ("--vr") or set to start minimized: go straight to the tray
            if (store.GetBool("ui.startMinimized", false) || Array.IndexOf(Environment.GetCommandLineArgs(), "--vr") >= 0)
                BeginInvoke((Action)delegate { Hide(); });
            Timer lhmCheck = new Timer(); lhmCheck.Interval = 2500;
            lhmCheck.Tick += delegate { lhmCheck.Stop(); lhmCheck.Dispose(); CheckLhm(false); };
            lhmCheck.Start();
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--updated") >= 0) Engine.Log("Updated to " + Updater.CurrentText + ".");
            if (store.GetBool("ui.autoUpdates", store.GetBool("ui.checkUpdates", true)))
            {
                Timer upCheck = new Timer(); upCheck.Interval = 6000;   // a few seconds after start, so it doesn't slow startup
                upCheck.Tick += delegate { upCheck.Stop(); upCheck.Dispose(); CheckForUpdates(false); };
                upCheck.Start();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing && store.GetBool("ui.closeToTray", true))
            {
                e.Cancel = true;
                Hide();
                return;
            }
            if (saveTimer.Enabled) { saveTimer.Stop(); SaveNow(); }
            uiTimer.Stop();
            if (updatePrompt != null && !updatePrompt.IsDisposed) { closingUpdatePrompt = true; updatePrompt.Close(); updatePrompt = null; }
            try { Hotkeys.UnregisterAll(Handle); } catch { }
            if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            if (themedTrayIcon != null) { themedTrayIcon.Dispose(); themedTrayIcon = null; }
            Hide();          // disappear right away; the engine may wait ~1.5 s to clear the chatbox
            engine.Stop();
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (themedWindowIcon != null) { themedWindowIcon.Dispose(); themedWindowIcon = null; }
        }

        void RestartAsAdmin()
        {
            if (saveTimer.Enabled) { saveTimer.Stop(); SaveNow(); }
            string exe = Program.UncPath(Application.ExecutablePath);
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, "--wait");
                psi.Verb = "runas"; psi.UseShellExecute = true; psi.WorkingDirectory = Path.GetDirectoryName(exe);
                Process.Start(psi);
            }
            catch (Exception ex) { Engine.Log("Restart as administrator cancelled: " + ex.Message); return; }
            exiting = true;
            Close();
        }
    }
}
