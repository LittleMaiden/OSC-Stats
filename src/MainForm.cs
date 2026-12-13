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
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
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
        public string DirectoryPath { get; private set; }
        const int MaxPendingLines = 1000;
        public override Encoding Encoding { get { return Encoding.UTF8; } }

        public UiLog(string directory)
        {
            DirectoryPath = directory;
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

    internal sealed class KeyColorSpectrum : ThemedControl
    {
        readonly Bitmap spectrum = VrDashboard.MakeColorWheel(280);
        Color value;
        double hue, saturation, brightness;
        bool adjustingBrightness;
        internal event Action<Color> ColorChanged;

        internal KeyColorSpectrum()
        {
            Height = Theme.S(155);
            Cursor = Cursors.Cross;
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            AccessibleName = "Key color spectrum";
        }

        internal void SetColor(Color color)
        {
            if (color.ToArgb() == value.ToArgb()) return;
            value = color;
            VrDashboard.ToHsv(color, out hue, out saturation, out brightness);
            Invalidate();
        }

        Rectangle Wheel { get { return new Rectangle(Theme.S(6), Theme.S(6), Theme.S(140), Theme.S(140)); } }
        Rectangle Brightness { get { return new Rectangle(Wheel.Right + Theme.S(14), Wheel.Top, Theme.S(24), Wheel.Height); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            Rectangle wheel = Wheel, strip = Brightness;
            g.DrawImage(spectrum, wheel);
            using (var brush = new LinearGradientBrush(strip, VrDashboard.FromHsv(hue, saturation, 1), Color.Black, 90f))
                g.FillRectangle(brush, strip);
            float angle = (float)(hue * Math.PI / 180);
            float radius = (float)(saturation * wheel.Width / 2);
            float x = wheel.Left + wheel.Width / 2f + (float)Math.Cos(angle) * radius;
            float y = wheel.Top + wheel.Height / 2f + (float)Math.Sin(angle) * radius;
            float indicator = strip.Top + (float)(1 - brightness) * strip.Height;
            using (var dark = new Pen(Color.Black, 4))
            using (var light = new Pen(Color.White, 2))
            {
                g.DrawEllipse(dark, x - 4, y - 4, 8, 8);
                g.DrawEllipse(light, x - 4, y - 4, 8, 8);
                g.DrawLine(dark, strip.Left - 2, indicator, strip.Right + 2, indicator);
                g.DrawLine(light, strip.Left - 2, indicator, strip.Right + 2, indicator);
            }
            if (Focused) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(Rectangle.Union(wheel, strip), 5, 5));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || (!Wheel.Contains(e.Location) && !Brightness.Contains(e.Location))) return;
            Focus();
            Capture = true;
            adjustingBrightness = Brightness.Contains(e.Location);
            Pick(e.Location);
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (Capture) Pick(e.Location); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (e.Button == MouseButtons.Left) Capture = false; }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        void Pick(Point point)
        {
            if (adjustingBrightness)
                brightness = Math.Max(0, Math.Min(1, 1 - (point.Y - Brightness.Top) / (double)Brightness.Height));
            else
            {
                Rectangle wheel = Wheel;
                double x = point.X - wheel.Left - wheel.Width / 2.0, y = point.Y - wheel.Top - wheel.Height / 2.0;
                hue = (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
                saturation = Math.Min(1, Math.Sqrt(x * x + y * y) / (wheel.Width / 2.0));
                brightness = 1;
            }
            UpdateColor();
        }

        protected override bool IsInputKey(Keys data)
        {
            Keys key = data & Keys.KeyCode;
            return key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down || base.IsInputKey(data);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)
            {
                double direction = e.KeyCode == Keys.Right ? 1 : -1;
                if (e.Shift) saturation = Math.Max(0, Math.Min(1, saturation + direction * 0.05));
                else hue = (hue + direction * 5 + 360) % 360;
            }
            else if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
                brightness = Math.Max(0, Math.Min(1, brightness + (e.KeyCode == Keys.Up ? 0.05 : -0.05)));
            else return;
            e.Handled = true;
            UpdateColor();
        }

        void UpdateColor()
        {
            Color color = VrDashboard.FromHsv(hue, saturation, brightness);
            if (color.ToArgb() != value.ToArgb())
            {
                value = color;
                if (ColorChanged != null) ColorChanged(color);
            }
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) spectrum.Dispose();
            base.Dispose(disposing);
        }
    }

    // Card with stacked "label ... control" rows. The rows are laid out again whenever the card's width changes
    // (the window is resized), so hints wrap before the controls on the right instead of running underneath them,
    // and a control that no longer fits beside its label moves onto its own line below it.
    public class SettingsSection
    {
        public Card Card = new Card();
        int y;
        int W { get { return Card.Width; } }
        bool finished, laying;
        int laidOutWidth;
        Label description;

        sealed class Item
        {
            internal int Kind;   // 0 row, 1 wide, 2 text
            internal Label Label, Hint;
            internal Control Control;
            internal int MaxWidth;   // a wide label's own wrap width (0: none)
        }
        readonly List<Item> items = new List<Item>();

        public SettingsSection(string title, string desc)
        {
            Card.Width = Theme.S(700);
            Label t = Ui.Label(title, Theme.Section, Theme.Text);
            t.Location = new Point(Theme.S(18), Theme.S(14));
            Card.Controls.Add(t);
            if (!string.IsNullOrEmpty(desc))
            {
                description = Ui.Label(desc, Theme.Small, Theme.Muted);
                Card.Controls.Add(description);
            }
            Card.Resize += delegate { if (finished && W != laidOutWidth) { Layout(); Card.Height = y + Theme.S(12); } };
            Layout();
        }

        public T Row<T>(string label, string hint, T ctrl) where T : Control
        {
            var item = new Item { Kind = 0, Label = Ui.Label(label, Theme.Body, Theme.Text), Control = ctrl };
            Card.Controls.Add(item.Label);
            if (!string.IsNullOrEmpty(hint))
            {
                item.Hint = Ui.Label(hint, Theme.Small, Theme.Muted);
                Card.Controls.Add(item.Hint);
            }
            if (ctrl is Label) { Label cl = (Label)(Control)ctrl; cl.AutoSize = false; cl.Size = cl.PreferredSize; }
            ctrl.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            Card.Controls.Add(ctrl);
            items.Add(item);
            y = Place(item, y);
            return ctrl;
        }

        public T Wide<T>(T ctrl) where T : Control
        {
            var item = new Item { Kind = 1, Control = ctrl };
            Label label = ctrl as Label;
            if (label != null && label.AutoSize) item.MaxWidth = label.MaximumSize.Width;
            ctrl.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            Card.Controls.Add(ctrl);
            items.Add(item);
            y = Place(item, y);
            return ctrl;
        }

        public Label Text(string text)
        {
            var item = new Item { Kind = 2, Label = Ui.Label(text, Theme.Body, Theme.Muted) };
            item.Label.AutoSize = true;
            Card.Controls.Add(item.Label);
            items.Add(item);
            y = Place(item, y);
            return item.Label;
        }

        public Card Finish() { finished = true; Layout(); Card.Height = y + Theme.S(12); return Card; }

        void Layout()
        {
            if (laying) return;
            laying = true;
            try
            {
                laidOutWidth = W;
                y = Theme.S(44);
                if (description != null)
                {
                    description.MaximumSize = new Size(Inner, 0);
                    description.Location = new Point(Theme.S(18), y - Theme.S(4));
                    y += description.GetPreferredSize(new Size(Inner, 0)).Height + Theme.S(6);
                }
                y += Theme.S(4);
                foreach (Item item in items) y = Place(item, y);
            }
            finally { laying = false; }
        }

        int Inner { get { return Math.Max(Theme.S(120), W - Theme.S(36)); } }

        int Place(Item item, int top)
        {
            int left = Theme.S(18);
            if (item.Kind == 2)
            {
                item.Label.MaximumSize = new Size(Inner, 0);
                item.Label.Location = new Point(left, top + Theme.S(2));
                return top + item.Label.GetPreferredSize(new Size(Inner, 0)).Height + Theme.S(8);
            }
            Control ctrl = item.Control;
            if (item.Kind == 1)
            {
                Label label = ctrl as Label;
                if (label != null && label.AutoSize)
                {
                    int wrap = item.MaxWidth > 0 ? Math.Min(item.MaxWidth, Inner) : Inner;
                    label.MaximumSize = new Size(wrap, 0);
                    label.Location = new Point(left, top + Theme.S(4));
                    return top + label.GetPreferredSize(new Size(wrap, 0)).Height + Theme.S(10);
                }
                ctrl.Location = new Point(left, top + Theme.S(4));
                ctrl.Width = Inner;
                return top + ctrl.Height + Theme.S(10);
            }

            bool hasHint = item.Hint != null;
            int labelWidth = item.Label.PreferredWidth;
            // beside the label when the label (and some hint) fit to its left, otherwise on its own line below
            bool beside = Inner - ctrl.Width - Theme.S(16) >= Math.Max(labelWidth, hasHint ? Theme.S(160) : 0);
            int textWidth = beside ? Inner - ctrl.Width - Theme.S(16) : Inner;
            int h = hasHint ? Theme.S(50) : Theme.S(40);
            int hintHeight = 0;
            if (hasHint)
            {
                item.Hint.MaximumSize = new Size(textWidth, 0);
                hintHeight = item.Hint.GetPreferredSize(new Size(textWidth, 0)).Height;
                h = Math.Max(h, Theme.S(27) + hintHeight + Theme.S(6));
            }
            item.Label.Location = new Point(left, top + (hasHint ? Theme.S(6) : (Theme.S(40) - Theme.S(20)) / 2));
            if (hasHint) item.Hint.Location = new Point(left, top + Theme.S(27));
            if (beside)
            {
                ctrl.Location = new Point(W - Theme.S(18) - ctrl.Width, top + (h - ctrl.Height) / 2);
                return top + h;
            }
            int textBottom = hasHint ? top + Theme.S(27) + hintHeight : top + Theme.S(30);
            ctrl.Location = new Point(left, textBottom + Theme.S(6));
            return ctrl.Bottom + Theme.S(10);
        }
    }

    internal sealed class InviteRequestPopup : Form
    {
        internal readonly VrcInviteRequest Request;
        readonly PictureBox avatar;
        readonly Label countdown;
        byte[] shownIcon;

        protected override bool ShowWithoutActivation { get { return true; } }

        internal InviteRequestPopup(VrcInviteRequest request, Action<bool> respond)
        {
            Request = request;
            var incoming = request as VrcInviteNotification;
            Text = incoming == null ? "VRChat invite request" : "VRChat invite";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = DecisionColors.Background;
            ClientSize = new Size(Theme.S(340), Theme.S(122));
            Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);

            avatar = new PictureBox { Size = new Size(Theme.S(55), Theme.S(55)), SizeMode = PictureBoxSizeMode.Zoom,
                Location = new Point(Theme.S(15), Theme.S(13)), Image = request.RenderIcon(null) };
            Controls.Add(avatar);
            var name = Ui.Label(request.DisplayName, Theme.Section, DecisionColors.Text);
            name.AutoSize = false;
            name.AutoEllipsis = true;
            name.Bounds = new Rectangle(Theme.S(83), Theme.S(11), Theme.S(241), Theme.S(28));
            Controls.Add(name);
            var detail = Ui.Label(incoming == null ? "Wants to join your instance" : "Invited you to " + incoming.WorldName, Theme.Body, DecisionColors.SecondaryText);
            detail.AutoSize = false;
            detail.AutoEllipsis = true;
            detail.Bounds = new Rectangle(Theme.S(83), Theme.S(43), Theme.S(241), Theme.S(24));
            Controls.Add(detail);

            var accept = new FlatButton(incoming == null ? "Accept" : "Join", true) { DecisionStyle = true, Width = Theme.S(100), Location = new Point(Theme.S(119), Theme.S(78)) };
            var deny = new FlatButton(incoming == null ? "Deny" : "Decline", false) { DecisionStyle = true, Width = Theme.S(100), Location = new Point(Theme.S(225), Theme.S(78)) };
            countdown = Ui.Label("", Theme.Small, DecisionColors.SecondaryText);
            countdown.Location = new Point(Theme.S(15), Theme.S(78));
            Controls.Add(countdown);
            accept.Click += delegate { respond(true); };
            deny.Click += delegate { respond(false); };
            Controls.Add(accept);
            Controls.Add(deny);
            RefreshContents();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(DecisionColors.Accent, 2)) e.Graphics.DrawRectangle(pen, 1, 1, Width - 2, Height - 2);
        }

        internal void RefreshContents()
        {
            countdown.Text = Math.Max(0, (int)Math.Ceiling((Request.Expires - DateTime.UtcNow).TotalSeconds)) + " s";
            byte[] data = Request.Icon;
            if (shownIcon == data) return;
            shownIcon = data;
            Image previous = avatar.Image;
            avatar.Image = Request.RenderIcon(data);
            previous.Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && avatar != null && avatar.Image != null)
            {
                avatar.Image.Dispose();
                avatar.Image = null;
            }
            base.Dispose(disposing);
        }
    }

    public class MainForm : Form
    {
        volatile bool lhmBusy;

        // Offers to install / start LibreHardwareMonitor when it isn't reachable.
        void CheckLhm()
        {
            if (lhmBusy) return;
            string url = store.GetStr("libreHardwareMonitor.url", "http://127.0.0.1:8085/data.json");
            string baseDir = engine.BaseDir;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                bool reachable = LhmSetup.IsReachable(url);
                bool running = LhmSetup.IsRunning();
                string exe = reachable ? null : LhmSetup.FindExe(baseDir);
                BeginInvoke((Action)delegate { LhmPrompt(url, reachable, running, exe); });
            });
        }

        void LhmPrompt(string url, bool reachable, bool running, string exe)
        {
            const string why = "OSC Stats uses LibreHardwareMonitor (free, open source) for CPU temperature, CPU power, clocks and other sensors. Everything else works without it.";
            if (reachable)
            {
                PromptDialog.Ask(this, "LibreHardwareMonitor is connected", "Sensors are being read from " + url + ".", "OK");
                return;
            }
            if (running)
            {
                PromptDialog.Ask(this, "Turn on LibreHardwareMonitor's web server",
                    "LibreHardwareMonitor is running, but OSC Stats can't reach it.\n\nIn LibreHardwareMonitor, open Options → Remote Web Server and tick “Run”. Use port " +
                    PortOf(url) + ".", "OK");
                return;
            }
            if (exe != null)
            {
                int r = PromptDialog.Ask(this, "Start LibreHardwareMonitor?",
                    why + "\n\nIt's installed but not running. Windows will ask for administrator permission, because it reads hardware sensors.",
                    "Start it", "Not now");
                if (r == 0) { try { LhmSetup.Configure(exe, url); } catch (Exception e) { Engine.Log("Couldn't configure LibreHardwareMonitor: " + e.Message); } LhmSetup.Start(exe); }
                return;
            }
            int c = PromptDialog.Ask(this, "Install LibreHardwareMonitor?",
                why + "\n\nOSC Stats can install it for you with winget (Windows Package Manager), turn on its web server and start it. Windows will ask for administrator permission.",
                "Install", "Not now");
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
                        : "The install didn't finish. Open the Options gear to see the winget log. You can also download LibreHardwareMonitor from its GitHub releases page.";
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
        FlatButton optionsGear;
        Form optionsPopup;
        ComboBox overlayAttachment;
        string lastSaveError;
        const int InputTab = 8, OptionsTab = 9, GamesTab = 11, RenderingTab = 12;
        const string NowPlayingKey = "overlay.nowPlaying";
        ValueSlider[] nowPlayingPosition, nowPlayingRotation;

        void OpenSteamVrBindings()
        {
            engine.OpenBindings(true);
            if (!engine.VrConnected)
                PromptDialog.Ask(this, "SteamVR isn't running", "Start SteamVR first; the keybinds open in SteamVR's Controller Bindings screen.", "OK");
        }

        // Sidebar "Keybinds" button: open Options at the Keybinds section.
        void ShowKeybinds()
        {
            ShowFromTray();
            ShowOptions(keybindsSection);
        }
        int autoLaunchGrace = 4;
        Label chatPreview, chatCount, overlayPreview, adminLabel;
        Label stVrchat, stSteamVr, stLhm, stFps, stVd, stOscStats, stOscTraffic;
        Pill[] modePills;
        TextBox logBox, lastFocused, oscAddressControl;
        NumericUpDown oscPortControl;
        ToggleSwitch oscQueryControl;
        NotifyIcon tray;
        InviteRequestPopup inviteRequestPopup;
        VrcInviteRequest lastInvitePopup;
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
            ClientSize = new Size(Theme.S(1440), Theme.S(800));
            MinimumSize = new Size(Theme.S(1060), Theme.S(600));
            DoubleBuffered = true;

            saveTimer.Interval = 400;
            saveTimer.Tick += delegate { saveTimer.Stop(); SaveNow(); };
            uiTimer.Interval = 250;
            uiTimer.Tick += delegate { RefreshLive(); };

            Panel content = new Panel(); content.Dock = DockStyle.Fill; content.BackColor = Theme.Bg;
            Controls.Add(content);
            Controls.Add(BuildSidebar());
            Control header = BuildHeader();   // also builds the tab rail (nav)
            Controls.Add(nav);       // docked after the header, so the rail runs down the left under it
            Controls.Add(header);

            pages = new FlowLayoutPanel[tabs.Length];
            for (int i = 0; i < pages.Length; i++) pages[i] = NewPage();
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
            BuildInputPage(pages[InputTab]);
            BuildOptionsPage(pages[OptionsTab]);
            BuildStreamingPage(pages[10]);
            BuildGamesPage(pages[GamesTab]);
            BuildOverlayRenderingPage(pages[RenderingTab]);
            BuildCameraPage(pages[CameraTab]);
            loading = false;
            ThemeNativeControls(this);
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
            DarkScrollbars(p);
            p.Resize += delegate { FitWidths(p); };
            p.ControlAdded += delegate { FitWidths(p); };
            return p;
        }

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string appName, string idList);

        // Windows' dark scrollbars (instead of the bright default) when the app theme is dark
        static void DarkScrollbars(Control c)
        {
            if (Theme.Bg.GetBrightness() >= 0.5f) return;
            EventHandler apply = delegate { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } };
            if (c.IsHandleCreated) apply(c, EventArgs.Empty); else c.HandleCreated += apply;
        }

        // Text boxes and lists are Windows controls with bright borders and scrollbars: give them Windows' dark look
        static void ThemeNativeControls(Control root)
        {
            foreach (Control c in root.Controls)
            {
                if (c is TextBoxBase) Ui.DarkNative(c, ((TextBoxBase)c).Multiline ? "DarkMode_Explorer" : "DarkMode_CFD");
                else if (c is ListBox) { ((ListBox)c).BorderStyle = BorderStyle.FixedSingle; Ui.DarkNative(c, "DarkMode_Explorer"); }
                ThemeNativeControls(c);
            }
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
            if (i == OptionsTab) { ShowOptions(null); return; }
            if (i == RenderingTab) RefreshKeyboardResolutionLabels();
            for (int k = 0; k < tabs.Length; k++)
            {
                if (tabs[k] == null) continue;
                tabs[k].Selected = k == i;
                tabs[k].Invalidate();
                pages[k].Visible = k == i;
            }
            FitWidths(pages[i]);
        }

        void ShowOptions(Control section)
        {
            if (optionsPopup != null)
            {
                if (section != null) pages[OptionsTab].ScrollControlIntoView(section);
                optionsPopup.Activate();
                return;
            }

            FlowLayoutPanel page = pages[OptionsTab];
            Control home = page.Parent;
            using (Form popup = new Form())
            {
                optionsPopup = popup;
                popup.Text = "Options";
                popup.BackColor = Theme.Bg;
                popup.ForeColor = Theme.Text;
                popup.Font = Theme.Body;
                popup.StartPosition = FormStartPosition.CenterParent;
                popup.ClientSize = new Size(Math.Min(ClientSize.Width - Theme.S(32), Theme.S(830)),
                    Math.Min(ClientSize.Height - Theme.S(24), Theme.S(680)));
                popup.MinimumSize = new Size(Theme.S(520), Theme.S(360));
                popup.ShowInTaskbar = false;
                popup.ShowIcon = false;
                popup.MinimizeBox = popup.MaximizeBox = false;
                popup.KeyPreview = true;
                popup.HandleCreated += delegate { DarkTitleBar(popup); };
                popup.KeyDown += delegate (object sender, KeyEventArgs e)
                {
                    if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; popup.Close(); }
                };
                popup.Controls.Add(page);
                page.Show();
                popup.Shown += delegate
                {
                    FitWidths(page);
                    if (section != null) page.ScrollControlIntoView(section);
                };
                try { popup.ShowDialog(this); }
                finally
                {
                    if (!home.IsDisposed && !page.IsDisposed)
                    {
                        page.Hide();
                        home.Controls.Add(page);
                    }
                    optionsPopup = null;
                }
            }
        }

        void ScheduleSave() { if (loading) return; saveTimer.Stop(); saveTimer.Start(); }

        bool SaveNow(bool retry = true)
        {
            try
            {
                store.Save();
                lastSaveError = null;
                return true;
            }
            catch (Exception e)
            {
                if (lastSaveError != e.Message) Engine.Log("Could not save config.json: " + e.Message);
                lastSaveError = e.Message;
                if (retry && !exiting) saveTimer.Start();
                return false;
            }
        }

        const string DiscordInvite = "https://discord.gg/BBH3CnzuBe";
        static readonly Random flagRandom = new Random();
        static readonly string[] prideNames = { "Rainbow", "Transgender", "Bisexual", "Lesbian", "Pansexual", "Nonbinary" };
        static readonly string[][] prideColors = {
            new[] { "#E40303", "#FF8C00", "#FFED00", "#008026", "#004DFF", "#750787" },
            new[] { "#5BCEFA", "#F5A9B8", "#FFFFFF", "#F5A9B8", "#5BCEFA" },
            new[] { "#D60270", "#D60270", "#9B4F96", "#0038A8", "#0038A8" },
            new[] { "#D52D00", "#EF7627", "#FF9A56", "#FFFFFF", "#D162A4", "#B55690", "#A30262" },
            new[] { "#FF218C", "#FFD800", "#21B1FF" },
            new[] { "#FCF434", "#FFFFFF", "#9C59D1", "#2C2C2C" }
        };
        Action relayoutHeader;
        Panel nav;
        static readonly string[] desktopTabKeys = { "stats", "overlay", "devices", "tracking", "playspace", "chat", "vrchat", "discord", "input", "", "streaming", "games", "rendering", "camera" };
        static readonly string[] desktopTabNames = { "Stats", "Overlay", "Devices", "Tracking", "Playspace", "Chat", "VRChat", "Discord", "Input", "Options", "Stream", "Games", "Overlay Rendering", "Body Tracking" };
        static readonly int[] desktopTabDefaults = { 0, 1, 2, 3, CameraTab, 4, 5, 6, GamesTab, 7, RenderingTab, InputTab, 10 };
        const int CameraTab = 13;

        string[] OrderedTabKeys()
        {
            return TabOrder.Resolve(store.Get("ui.tabOrder"), Array.ConvertAll(desktopTabDefaults, index => desktopTabKeys[index]));
        }

        void OpenCommunity()
        {
            try { using (Process.Start(new ProcessStartInfo(DiscordInvite) { UseShellExecute = true })) { } }
            catch (Exception e) { Engine.Log("Could not open the Discord invite: " + e.Message); }
        }

        Control CreatePrideButton()
        {
            var button = new FlatButton("", false);
            button.Size = new Size(Theme.S(34), Theme.S(32));
            button.AccessibleName = "OSC Stats pride flags";
            button.TabStop = true;
            using (Icon icon = Ui.MakeIcon(32)) button.Image = icon.ToBitmap();
            int current = -1;
            Action nextFlag = delegate
            {
                int index = flagRandom.Next(prideColors.Length - (current < 0 ? 0 : 1));
                if (current >= 0 && index >= current) index++;
                current = index;
                string[] bands = prideColors[index];
                var bitmap = new Bitmap(28, 21);
                using (var g = Graphics.FromImage(bitmap))
                    for (int i = 0; i < bands.Length; i++)
                    using (var brush = new SolidBrush(ColorTranslator.FromHtml(bands[i])))
                        g.FillRectangle(brush, 0, i * 21 / bands.Length, 28, (i + 1) * 21 / bands.Length - i * 21 / bands.Length);
                Image old = button.Image;
                button.Image = bitmap;
                if (old != null) old.Dispose();
                button.AccessibleName = prideNames[index] + " pride flag. Click for another flag.";
            };
            button.Click += delegate { nextFlag(); };
            button.KeyDown += (s, e) => { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; nextFlag(); } };
            button.Disposed += delegate { if (button.Image != null) button.Image.Dispose(); };
            return button;
        }

        // ------------------------------------------------------------ header
        Control BuildHeader()
        {
            Panel h = new Panel(); h.Dock = DockStyle.Top; h.Height = Theme.S(64); h.BackColor = Theme.Header;

            Label small = Ui.Label("VRCHAT OSC", Theme.SmallBold, Theme.Accent);
            small.Location = new Point(Theme.S(53), Theme.S(12));
            Label brand = Ui.Label("OSC Stats", Theme.Brand, Theme.Text);
            brand.Location = new Point(Theme.S(50), Theme.S(26));
            h.Controls.Add(small); h.Controls.Add(brand);
            Control pride = CreatePrideButton(); h.Controls.Add(pride);

            // the tabs live in a navigation rail down the left side (13 tabs don't fit one header row)
            string[] names = desktopTabNames;
            tabs = new TabButton[names.Length];
            string[] tabOrder = OrderedTabKeys();
            nav = new Panel { Dock = DockStyle.Left, Width = Theme.S(204), BackColor = Theme.Header, AutoScroll = true };
            DarkScrollbars(nav);
            nav.Paint += delegate (object o, PaintEventArgs e) { using (Pen p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, nav.Width - 1, 0, nav.Width - 1, nav.Height); };
            foreach (string key in tabOrder)
            {
                int i = Array.IndexOf(desktopTabKeys, key);
                TabButton t = new TabButton(names[i]) { Vertical = true };
                int idx = i;
                t.Click += delegate { SelectTab(idx); };
                nav.Controls.Add(t);
                tabs[i] = t;
            }

            Label sendLbl = Ui.Label("Send to VRChat", Theme.Body, Theme.Text);
            sendSwitch = new ToggleSwitch(); sendSwitch.Checked = store.GetBool("chatboxEnabled", true);
            sendSwitch.CheckedChanged += delegate { SetChatboxPreference(sendSwitch.Checked); };
            h.Controls.Add(sendLbl); h.Controls.Add(sendSwitch);
            FlatButton quitBtn = new FlatButton("✕  Quit", false);
            quitBtn.ForeColor = Theme.Danger;
            quitBtn.Click += delegate { QuitApp(); };
            h.Controls.Add(quitBtn);
            FlatButton community = new FlatButton("", false);
            community.Size = new Size(Theme.S(38), Theme.S(30));
            community.Image = Ui.LoadDiscordSymbol();
            community.AccessibleName = "Join the Discord server";
            community.AccessibleRole = AccessibleRole.PushButton;
            community.TabStop = true;
            community.Click += delegate { OpenCommunity(); };
            community.KeyDown += (sender, e) =>
            {
                if (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Space) return;
                e.SuppressKeyPress = true;
                OpenCommunity();
            };
            community.Disposed += delegate { community.Image.Dispose(); };
            h.Controls.Add(community);
            optionsGear = new FlatButton("⚙", false);
            optionsGear.Font = new Font("Segoe UI Symbol", 16f);
            optionsGear.Size = new Size(Theme.S(36), Theme.S(34));
            optionsGear.ForeColor = Theme.Accent;
            optionsGear.AccessibleName = "Options";
            optionsGear.AccessibleRole = AccessibleRole.PushButton;
            optionsGear.TabStop = true;
            optionsGear.Click += delegate { ShowOptions(null); };
            optionsGear.KeyDown += delegate (object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
                {
                    e.SuppressKeyPress = true;
                    ShowOptions(null);
                }
            };
            h.Controls.Add(optionsGear);
            relayoutHeader = delegate
            {
                int right = h.Width - Theme.S(20);
                int tabHeight = Theme.S(64);
                if (h.Height != tabHeight) h.Height = tabHeight;
                // the rail, in the chosen tab order
                string[] ordered = OrderedTabKeys();
                int ty = Theme.S(12);
                foreach (string key in ordered)
                {
                    TabButton tab = tabs[Array.IndexOf(desktopTabKeys, key)];
                    tab.Bounds = new Rectangle(Theme.S(10), ty - nav.VerticalScroll.Value, nav.ClientSize.Width - Theme.S(20), Theme.S(38));
                    ty += Theme.S(41);
                }
                optionsGear.Location = new Point(right - optionsGear.Width, (tabHeight - optionsGear.Height) / 2);
                sendSwitch.Location = new Point(optionsGear.Left - Theme.S(12) - sendSwitch.Width, (tabHeight - sendSwitch.Height) / 2);
                sendLbl.Location = new Point(sendSwitch.Left - Theme.S(10) - sendLbl.PreferredWidth, (tabHeight - sendLbl.PreferredHeight) / 2);
                quitBtn.Location = new Point(sendLbl.Left - Theme.S(24) - quitBtn.Width, (tabHeight - quitBtn.Height) / 2);
                community.Location = new Point(quitBtn.Left - Theme.S(8) - community.Width, (tabHeight - community.Height) / 2);
                pride.Location = new Point(Theme.S(12), (tabHeight - pride.Height) / 2);
                small.Top = Theme.S(12);
                brand.Top = Theme.S(26);
            };
            h.Resize += delegate { relayoutHeader(); };
            nav.Resize += delegate { relayoutHeader(); };
            relayoutHeader();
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
            Card ovCard = new Card();
            ovCard.Fill = Color.FromArgb(255, AppearanceColor("overlay.backgroundColor", Theme.LightOverlayBg, Theme.DarkOverlayBg));
            ovCard.BackColor = Theme.Side; ovCard.Height = Theme.S(124);
            overlayPreview = new Label(); overlayPreview.Dock = DockStyle.Fill; overlayPreview.BackColor = Color.Transparent;
            overlayPreview.ForeColor = AppearanceColor("overlay.textColor", Theme.LightOverlayText, Theme.DarkOverlayText);
            overlayPreview.Font = new Font("Segoe UI Semibold", 10f);
            ovCard.Padding = new Padding(Theme.S(14)); ovCard.Controls.Add(overlayPreview);

            Label showLbl = Ui.Label("Show overlay in VR", Theme.Body, Theme.Text);
            overlaySwitch = new ToggleSwitch();
            overlaySwitch.Checked = store.GetBool("overlay.startVisible", true);
            overlaySwitch.CheckedChanged += delegate { if (!loading) SetBooleanPreference("overlay.startVisible", overlaySwitch.Checked); };
            FlatButton move = new FlatButton("Move overlay  ▸", false);
            move.Click += delegate { CycleOverlayPreference(); };
            pauseBtn = new FlatButton("Pause for chatting", false);
            pauseBtn.Width = Theme.S(150);
            pauseBtn.Click += delegate { engine.TogglePauseForChat(); };
            s.Controls.Add(pauseBtn);
            FlatButton keysBtn = new FlatButton("⌨  Keybinds", false);
            keysBtn.Click += delegate { ShowKeybinds(); };
            s.Controls.Add(keysBtn);

            Card status = new Card(); status.Fill = Theme.CardAlt; status.BackColor = Theme.Side; status.Height = Theme.S(202);
            Label h3 = Ui.Label("STATUS", Theme.SmallBold, Theme.Muted);
            stVrchat = StatusLine(status, 0); stSteamVr = StatusLine(status, 1); stVd = StatusLine(status, 2); stLhm = StatusLine(status, 3); stFps = StatusLine(status, 4); stOscStats = StatusLine(status, 5); stOscTraffic = StatusLine(status, 6);
            stVd.AutoEllipsis = true;
            stOscStats.AutoEllipsis = true;
            stOscTraffic.AutoEllipsis = true;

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
            l.AutoSize = false;   // a fixed width, so long lines end in "…" instead of running past the card
            l.Location = new Point(Theme.S(14), Theme.S(12) + i * Theme.S(26));
            l.Width = Theme.S(266);
            l.Height = Theme.S(22);
            l.AutoEllipsis = true;
            c.Controls.Add(l);
            return l;
        }

        static string ValueText(double? value, bool memory)
        {
            if (!value.HasValue) return "—";
            return memory ? value.Value.ToString("0.0", CultureInfo.InvariantCulture) + " GB" : value.Value.ToString("0", CultureInfo.InvariantCulture) + "%";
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
            BoolSetting(a, "Show overlay in VR", null, "overlay.startVisible", true);
            NumSetting(a, "Update every", "Seconds between overlay refreshes", "overlay.updateSeconds", 1, 0.25, 10, 0.25, 2);
            ComboBox attach = Ui.Combo(AttachNames, Array.IndexOf(AttachKeys, store.GetStr("overlay.attachTo", "hmd")));
            overlayAttachment = attach;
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
            PlacementSliders(p, 0.15, out pos, out rot, out width, maxWidth: 2);
            statsPlacementTarget = which;
            statsOverlayWidth = width;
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

            SettingsSection music = new SettingsSection("Now Playing", "Set where the track popup appears when media changes.");
            ToggleSwitch showMusic = BoolSetting(music, "Show Now Playing overlay", null, NowPlayingKey + ".enabled", true);
            PlacementAxes(music, out nowPlayingPosition, out nowPlayingRotation);
            LoadPlacementAxes(NowPlayingKey, nowPlayingPosition, nowPlayingRotation);
            EventHandler saveMusic = delegate { SavePlacementAxes(NowPlayingKey, nowPlayingPosition, nowPlayingRotation); ScheduleSave(); };
            foreach (ValueSlider axis in nowPlayingPosition) axis.ValueChanged += saveMusic;
            foreach (ValueSlider axis in nowPlayingRotation) axis.ValueChanged += saveMusic;
            FlatButton previewMusic = new FlatButton("Preview in VR", false) { Enabled = showMusic.Checked };
            showMusic.CheckedChanged += delegate { previewMusic.Enabled = showMusic.Checked; };
            previewMusic.Click += delegate { PreviewNowPlaying(); };
            music.Row("Preview", null, previewMusic);
            page.Controls.Add(music.Finish());

            var popupTests = new SettingsSection("Popup tests", "Play sample notifications and prompts in SteamVR.");
            var testAll = new FlatButton("Test All Popups", false);
            testAll.Click += delegate { engine.EngineRequests.Enqueue(Engine.TestAllPopupsAction); };
            popupTests.Wide(testAll);
            page.Controls.Add(popupTests.Finish());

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
            overlayTextSwatch = l.Row("Text color", null, ColorSetting("overlay.textColor", Theme.LightOverlayText, Theme.DarkOverlayText, false));
            overlayBgSwatch = l.Row("Background color", null, ColorSetting("overlay.backgroundColor", Theme.LightOverlayBg, Theme.DarkOverlayBg, true));
            Color initialOverlayBackground = overlayBgSwatch.Value;
            overlayBackgroundAlpha = Ui.Number(Math.Round(initialOverlayBackground.A / 2.55), 0, 100, 5, 0);
            overlayBackgroundAlpha.ValueChanged += delegate
            {
                if (refreshingAppearance) return;
                Color current = AppearanceColor("overlay.backgroundColor", Theme.LightOverlayBg, Theme.DarkOverlayBg);
                Color next = Color.FromArgb((int)Math.Round((double)overlayBackgroundAlpha.Value * 2.55), current);
                store.Set(Theme.ColorPath("overlay.backgroundColor", LightTheme), ToHex(next, true));
                overlayBgSwatch.Value = next;
                overlayBgSwatch.Invalidate();
                ScheduleSave();
            };
            l.Row("Background opacity", "%", overlayBackgroundAlpha);
            NumericUpDown op = Ui.Number(store.GetNum("overlay.opacity", 1) * 100, 10, 100, 5, 0);
            statsOverlayOpacity = op;
            op.ValueChanged += delegate { store.Set("overlay.opacity", (double)op.Value / 100.0); ScheduleSave(); };
            l.Row("Overlay opacity", "% for the whole panel", op);
            BoolSetting(l, "Fit background to text", "Shrinks the background to the longest line", "overlay.fitToText", true);
            NumSetting(l, "Padding", "Space around the text, in pixels", "overlay.padding", 18, 0, 80, 2, 0);
            NumSetting(l, "Max texture width", "pixels; the background never gets wider than this", "overlay.pixelWidth", 640, 256, 2048, 32, 0);
            page.Controls.Add(l.Finish());

            SettingsSection k2 = new SettingsSection("Keybinds", null);
            k2.Text("Bind any controller button in SteamVR. With OSC Stats running, open SteamVR Settings → Controllers → Manage Controller Bindings and choose “OSC Stats”. Click, long press, double press and other options all work.");
            k2.Text("Actions:   • Show / hide stats overlay     • Turn chatbox stats on / off     • Move overlay (head → left hand → right hand)     • Pause stats (I'm chatting) / resume     • Show / hide battery overlay     • Open / close the desktop");
            page.Controls.Add(k2.Finish());
        }

        // ---- position / rotation / width sliders, shared by the stats overlay and the Discord popup
        static void PlacementSliders(SettingsSection s, double defWidth, out ValueSlider[] pos, out ValueSlider[] rot, out ValueSlider width, string widthLabel = "Width", double maxWidth = 1)
        {
            PlacementAxes(s, out pos, out rot);
            width = s.Row(widthLabel, "meters wide", new ValueSlider(0.03, maxWidth, 0.01, 2, defWidth));
        }

        static void PlacementAxes(SettingsSection s, out ValueSlider[] pos, out ValueSlider[] rot)
        {
            pos = new ValueSlider[3]; rot = new ValueSlider[3];
            string[] axes = { "X  (left − / right +)", "Y  (down − / up +)", "Z  (forward − / back +)" };
            string[] rots = { "Pitch  (tilt)", "Yaw  (turn)", "Roll" };
            for (int i = 0; i < 3; i++) pos[i] = s.Row(axes[i], "meters", new ValueSlider(-1, 1, 0.01, 2, 0));
            for (int i = 0; i < 3; i++) rot[i] = s.Row(rots[i], "degrees", new ValueSlider(-180, 180, 1, 0, 0));
        }

        void LoadPlacement(string key, double defWidth, ValueSlider[] pos, ValueSlider[] rot, ValueSlider width)
        {
            LoadPlacementAxes(key, pos, rot);
            width.SetSilently(store.GetNum(key + ".widthMeters", defWidth));
        }

        void LoadPlacementAxes(string key, ValueSlider[] pos, ValueSlider[] rot)
        {
            ArrayList pv = store.Get(key + ".position") as ArrayList, rv = store.Get(key + ".rotation") as ArrayList;
            for (int i = 0; i < 3; i++)
            {
                pos[i].SetSilently(pv != null && pv.Count == 3 ? Convert.ToDouble(pv[i], CultureInfo.InvariantCulture) : 0);
                rot[i].SetSilently(rv != null && rv.Count == 3 ? Convert.ToDouble(rv[i], CultureInfo.InvariantCulture) : 0);
            }
        }

        void PreviewNowPlaying()
        {
            if (!store.GetBool(NowPlayingKey + ".enabled", true)) return;
            SaveNow();
            engine.PreviewNowPlaying();
        }

        // ------------------------------------------------------------ Streaming
        ComboBox streamingAttach;
        ToggleSwitch streamingOverlay;
        ValueSlider[] streamingPosition, streamingRotation;
        ValueSlider streamingWidth, streamingHeight, streamingFontSize, streamingBackground;
        Label twitchStatus, twitchModerationStatus;
        FlatButton twitchAuthButton, twitchRedeemButton;
        TextBox twitchSearch, twitchChannelField;
        TwitchChatView twitchPreview;
        TwitchChatState shownTwitchChat;
        ToolStripDropDown twitchModerationMenu;
        Action refreshTwitchModerationMenu;

        void BuildStreamingPage(FlowLayoutPanel page)
        {
            SettingsSection twitch = new SettingsSection("Twitch", null);
            twitchChannelField = TextSetting(twitch, "Channel", "Leave blank to follow your own channel", "streaming.channel", "", 240);
            twitchChannelField.MaxLength = 26;
            twitchAuthButton = new FlatButton("Sign in to Twitch", true) { Width = Theme.S(164) };
            twitchAuthButton.Click += delegate { ToggleTwitchSignIn(); };
            twitch.Row("Twitch account", "Authorize chat and moderation access in your browser", twitchAuthButton);
            twitchRedeemButton = new FlatButton("Authorize Twitch", false);
            twitchRedeemButton.Click += delegate { StartTwitchSignIn(); };
            twitch.Row("Twitch permissions", "Channel activity and message moderation", twitchRedeemButton);
            twitchStatus = Ui.Label("", Theme.Body, Theme.Accent);
            twitchStatus.MaximumSize = new Size(Theme.S(620), 0);
            twitchStatus.Height = Theme.S(24);
            twitch.Wide(twitchStatus);
            page.Controls.Add(twitch.Finish());

            SettingsSection overlay = new SettingsSection("Chat overlay", "Position and rotation are relative to the selected device.");
            streamingOverlay = BoolSetting(overlay, "Show chat overlay", null, "streaming.chatOverlay", true);
            streamingAttach = Ui.Combo(AttachNames, Array.IndexOf(AttachKeys, store.GetStr("streaming.attachTo", "hmd")));
            overlay.Row("Attach to", null, streamingAttach);
            FlatButton font = new FlatButton(store.GetStr("streaming.fontName", "Segoe UI"), false) { Width = Theme.S(180) };
            font.Click += delegate
            {
                string family = store.GetStr("streaming.fontName", "Segoe UI");
                using (var selected = new Font(family, 11))
                using (var dialog = new FontDialog { Font = selected })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    font.Text = dialog.Font.Name;
                    store.Set("streaming.fontName", dialog.Font.Name);
                    ScheduleSave();
                }
            };
            overlay.Row("Font", null, font);
            streamingFontSize = new ValueSlider(16, 44, 1, 0, store.GetNum("streaming.fontSize", 29));
            streamingFontSize.ValueChanged += delegate { store.Set("streaming.fontSize", (int)streamingFontSize.Value); ScheduleSave(); };
            overlay.Row("Font size", "Pixels on the chat panel", streamingFontSize);
            streamingBackground = new ValueSlider(0, 100, 1, 0,
                store.GetNum("streaming.backgroundOpacity", Config.DefaultFloatingBackgroundOpacity));
            streamingBackground.ValueChanged += delegate
            {
                store.Set("streaming.backgroundOpacity", (int)streamingBackground.Value);
                ScheduleSave();
            };
            overlay.Row("Background opacity", "Percent. At 0%, only the chat content is visible.", streamingBackground);
            PlacementSliders(overlay, 0.34, out streamingPosition, out streamingRotation, out streamingWidth, "Width");
            streamingHeight = new ValueSlider(0.10, 1, 0.01, 2, store.GetNum("streaming.heightMeters", 0.24));
            streamingHeight.ValueChanged += delegate { store.Set("streaming.heightMeters", streamingHeight.Value); ScheduleSave(); };
            overlay.Row("Height", "meters tall", streamingHeight);
            streamingAttach.SelectedIndexChanged += delegate
            {
                if (streamingAttach.SelectedIndex < 0) return;
                store.Set("streaming.attachTo", AttachKeys[streamingAttach.SelectedIndex]);
                LoadStreamingPlacement();
                ScheduleSave();
            };
            EventHandler save = delegate
            {
                if (streamingAttach.SelectedIndex >= 0)
                    SavePlacement("streaming." + AttachKeys[streamingAttach.SelectedIndex], streamingPosition, streamingRotation, streamingWidth);
            };
            foreach (ValueSlider slider in streamingPosition) slider.ValueChanged += save;
            foreach (ValueSlider slider in streamingRotation) slider.ValueChanged += save;
            streamingWidth.ValueChanged += save;
            LoadStreamingPlacement();
            page.Controls.Add(overlay.Finish());
            var alerts = new SettingsSection("Twitch notification popups", null);
            for (int i = 0; i < TwitchStreaming.AlertKeys.Length; i++)
                BoolSetting(alerts, TwitchStreaming.AlertLabels[i], null, "streaming.popups." + TwitchStreaming.AlertKeys[i], false);
            page.Controls.Add(alerts.Finish());

            SettingsSection chat = new SettingsSection("Twitch chat", null);
            twitchSearch = Ui.TextBox("");
            twitchSearch.MaxLength = 100;
            twitchSearch.TextChanged += delegate { RefreshTwitchPreview(engine.Twitch.State); };
            chat.Row("Search chat", null, twitchSearch);
            twitchPreview = new TwitchChatView();
            chat.Wide(twitchPreview);
            Panel actions = new Panel { Size = new Size(Theme.S(274), Theme.S(30)) };
            FlatButton moderate = new FlatButton("Moderation ▾", false) { Width = Theme.S(132) };
            FlatButton modUsers = new FlatButton("Mod users", false) { Left = Theme.S(142), Width = Theme.S(132) };
            moderate.Click += delegate { ShowTwitchModeration(moderate); };
            modUsers.Click += delegate { ShowTwitchModUsers(); };
            actions.Controls.AddRange(new Control[] { moderate, modUsers });
            chat.Row("Channel tools", null, actions);
            twitchModerationStatus = Ui.Label("", Theme.Small, Theme.Muted);
            twitchModerationStatus.AutoSize = false;
            twitchModerationStatus.Height = Theme.S(42);
            chat.Wide(twitchModerationStatus);
            page.Controls.Add(chat.Finish());

            var tests = new SettingsSection("Twitch tests", "Chat samples appear locally. Test popups appear in SteamVR.");
            for (int i = 0; i < TwitchStreaming.Tests.Length; i++)
            {
                int index = i;
                var test = TwitchStreaming.Tests[i];
                var buttons = new Panel { Size = new Size(Theme.S(190), Theme.S(30)) };
                var chatTest = new FlatButton("Test chat", false) { Width = Theme.S(82) };
                chatTest.Click += delegate { RunTwitchTest(index, false); };
                buttons.Controls.Add(chatTest);
                if (test.PopupTitle.Length > 0)
                {
                    var popupTest = new FlatButton("Test popup", false) { Left = Theme.S(90), Width = Theme.S(100) };
                    popupTest.Click += delegate { RunTwitchTest(index, true); };
                    buttons.Controls.Add(popupTest);
                }
                tests.Row(test.Label, null, buttons);
            }
            page.Controls.Add(tests.Finish());
        }

        void RunTwitchTest(int index, bool popup)
        {
            engine.Twitch.RunTest(index, popup);
            if (!popup)
            {
                twitchSearch.Clear();
                RefreshTwitchPreview(engine.Twitch.State);
                pages[10].ScrollControlIntoView(twitchPreview.Parent);
            }
        }

        void LoadStreamingPlacement()
        {
            if (streamingAttach.SelectedIndex < 0) return;
            string attach = AttachKeys[streamingAttach.SelectedIndex];
            LoadPlacement("streaming." + attach, Config.DefaultTwitchPlacement(attach).Width, streamingPosition, streamingRotation, streamingWidth);
        }

        void ToggleTwitchSignIn()
        {
            TwitchChatState current = engine.Twitch.State;
            if (current.SigningIn || current.Login.Length > 0) { engine.Twitch.SignOut(); return; }
            StartTwitchSignIn();
        }

        void StartTwitchSignIn()
        {
            SaveNow();
            engine.Twitch.SignIn(store.GetStr("streaming.channel", "").Trim().TrimStart('#').ToLowerInvariant());
        }

        void RefreshStreaming()
        {
            if (twitchStatus == null) return;
            twitchRedeemButton.Enabled = engine.Twitch.NeedsRedeemPermission;
            twitchModerationStatus.Text = engine.Twitch.ModerationStatus;
            TwitchChatState current = engine.Twitch.State;
            if (ReferenceEquals(shownTwitchChat, current)) return;
            bool changedLines = shownTwitchChat == null || shownTwitchChat.Revision != current.Revision ||
                !System.Linq.Enumerable.SequenceEqual(shownTwitchChat.Lines, current.Lines);
            shownTwitchChat = current;
            twitchStatus.Text = current.Status;
            twitchAuthButton.Text = current.SigningIn ? "Cancel sign-in" : current.Login.Length > 0 ? "Sign out of Twitch" : "Sign in to Twitch";
            if (changedLines) RefreshTwitchPreview(current);
            if (refreshTwitchModerationMenu != null) refreshTwitchModerationMenu();
        }

        void RefreshTwitchPreview(TwitchChatState current)
        {
            TwitchChatEntry[] matches = Array.FindAll(current.Entries, line => line.Matches(twitchSearch.Text));
            twitchPreview.ShowEntries(matches, twitchSearch.Text.Trim().Length > 0 ? "No matching messages." : "");
        }

        void ShowTwitchModeration(Control under)
        {
            if (twitchModerationMenu != null) twitchModerationMenu.Dispose();
            var panel = new Panel { Size = new Size(Theme.S(320), Theme.S(315)), BackColor = Theme.Card, Padding = new Padding(Theme.S(10)) };
            TextBox search = Ui.TextBox(""); search.Dock = DockStyle.Top; search.MaxLength = 80;
            var list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, BackColor = Theme.Input, ForeColor = Theme.Text, Font = Theme.Body };
            var hint = new Label { Dock = DockStyle.Bottom, Height = Theme.S(28), ForeColor = Theme.Muted, Font = Theme.Small, TextAlign = ContentAlignment.MiddleLeft };
            panel.Controls.Add(list); panel.Controls.Add(hint); panel.Controls.Add(search);
            search.HandleCreated += delegate { SendMessage(search.Handle, 0x1501, (IntPtr)1, "Search Twitch chatters…"); };
            var dropdown = new ToolStripDropDown { Padding = Padding.Empty, BackColor = Theme.Card };
            twitchModerationMenu = dropdown;
            dropdown.Items.Add(new ToolStripControlHost(panel) { Padding = Padding.Empty, Margin = Padding.Empty, AutoSize = false, Size = panel.Size });
            Action fill = delegate
            {
                TwitchChatter[] chatters = engine.Twitch.State.Chatters;
                TwitchChatter[] choices = Array.FindAll(chatters, chatter => chatter.Matches(search.Text));
                Array.Sort(choices, (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
                if (choices.Length == list.Items.Count)
                {
                    bool same = true;
                    for (int i = 0; i < choices.Length && same; i++)
                    {
                        var previous = (TwitchChatter)list.Items[i];
                        same = previous.Id == choices[i].Id && previous.Name == choices[i].Name && previous.ChannelId == choices[i].ChannelId;
                    }
                    if (same && hint.Text.Length > 0 && choices.Length > 0) return;
                }
                int top = list.TopIndex;
                list.BeginUpdate(); list.Items.Clear(); list.Items.AddRange(choices);
                if (choices.Length > 0) list.TopIndex = Math.Min(top, choices.Length - 1);
                list.EndUpdate();
                hint.Text = choices.Length == 0 ? (chatters.Length == 0 ? "No recent chatters." : "No matching chatters.") : "Select a name to moderate";
            };
            Action open = delegate
            {
                var chatter = list.SelectedItem as TwitchChatter;
                if (chatter == null) return;
                dropdown.Close(ToolStripDropDownCloseReason.ItemClicked);
                ShowTwitchModerationPopup(chatter, engine.Twitch.State.Channel);
            };
            list.MouseClick += (sender, e) => { if (e.Button == MouseButtons.Left && list.IndexFromPoint(e.Location) >= 0) open(); };
            list.KeyDown += (sender, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; open(); } };
            search.TextChanged += delegate { fill(); if (list.Items.Count > 0) list.TopIndex = 0; };
            dropdown.Closing += (sender, e) =>
            {
                if (e.CloseReason == ToolStripDropDownCloseReason.AppClicked && dropdown.Bounds.Contains(Cursor.Position)) e.Cancel = true;
            };
            dropdown.Closed += delegate { refreshTwitchModerationMenu = null; };
            refreshTwitchModerationMenu = fill;
            fill(); dropdown.Show(under, new Point(0, under.Height + Theme.S(4))); search.Focus();
        }

        void ShowTwitchModerationPopup(TwitchChatter chatter, string channel)
        {
            using (var dialog = new Form { ClientSize = new Size(Theme.S(394), Theme.S(197)), StartPosition = FormStartPosition.CenterParent,
                Text = "Moderate " + chatter.Name + " in #" + channel, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false,
                MaximizeBox = false, ShowInTaskbar = false, BackColor = Theme.Card, ForeColor = Theme.Text, Font = Theme.Body })
            {
                Label label = Ui.Label("Timeout in seconds", Theme.Body, Theme.Text);
                TextBox duration = Ui.TextBox(TwitchStreaming.DefaultTimeout); duration.MaxLength = 7;
                Label error = Ui.Label("", Theme.Small, Theme.Muted);
                var timeout = new FlatButton("Timeout", true);
                var ban = new FlatButton("Ban", false) { ForeColor = Theme.DangerOn(Theme.Card) };
                var untimeout = new FlatButton("Untimeout / unban", false);
                var cancel = new FlatButton("Cancel", false);
                label.Location = new Point(Theme.S(16), Theme.S(12)); duration.SetBounds(Theme.S(16), Theme.S(37), Theme.S(360), Theme.S(30));
                error.Location = new Point(Theme.S(16), Theme.S(70));
                timeout.SetBounds(Theme.S(16), Theme.S(105), Theme.S(112), Theme.S(35));
                ban.SetBounds(Theme.S(140), Theme.S(105), Theme.S(112), Theme.S(35));
                untimeout.SetBounds(Theme.S(264), Theme.S(105), Theme.S(112), Theme.S(35));
                cancel.SetBounds(Theme.S(264), Theme.S(149), Theme.S(112), Theme.S(35));
                int seconds = 0;
                timeout.Click += delegate
                {
                    if (!TwitchStreaming.TryTimeout(duration.Text, out seconds)) { error.Text = "Enter 1–1,209,600 seconds."; duration.Focus(); return; }
                    dialog.DialogResult = DialogResult.OK;
                };
                ban.Click += delegate { seconds = 0; dialog.DialogResult = DialogResult.OK; };
                untimeout.Click += delegate { seconds = TwitchStreaming.Untimeout; dialog.DialogResult = DialogResult.OK; };
                cancel.Click += delegate { dialog.DialogResult = DialogResult.Cancel; };
                dialog.Controls.AddRange(new Control[] { label, duration, error, timeout, ban, untimeout, cancel });
                dialog.ActiveControl = duration;
                duration.SelectAll();
                if (dialog.ShowDialog(this) == DialogResult.OK) SendTwitchModeration(chatter.ChannelId, chatter.Id, seconds);
            }
        }

        async void SendTwitchModeration(string channelId, string userId, int seconds, string messageId = null)
        { await engine.Twitch.Moderate(channelId, userId, seconds, messageId); }

        void ShowTwitchModUsers()
        {
            TwitchRoleAccess access = engine.Twitch.RoleAccess;
            if (access == TwitchRoleAccess.Connect)
            {
                PromptDialog.Ask(this, "Mod users", TwitchStreaming.RoleConnectHint, "OK");
                return;
            }
            if (access == TwitchRoleAccess.Authorize)
            {
                if (PromptDialog.Ask(this, "Mod users", TwitchStreaming.RoleAuthorizeHint, "Authorize Twitch", "Cancel") == 0)
                    StartTwitchSignIn();
                return;
            }

            string channel = engine.Twitch.State.Channel;
            string login = "";
            using (var dialog = new Form { ClientSize = new Size(Theme.S(394), Theme.S(158)), StartPosition = FormStartPosition.CenterParent,
                Text = "Mod users in #" + channel, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false,
                MaximizeBox = false, ShowInTaskbar = false, BackColor = Theme.Card, ForeColor = Theme.Text, Font = Theme.Body })
            {
                var label = Ui.Label("Twitch username", Theme.Body, Theme.Text);
                var name = Ui.TextBox(""); name.MaxLength = 26;
                var error = Ui.Label("", Theme.Small, Theme.DangerOn(Theme.Card));
                var add = new FlatButton("Add moderator", true);
                var cancel = new FlatButton("Cancel", false);
                label.Location = new Point(Theme.S(16), Theme.S(12));
                name.SetBounds(Theme.S(16), Theme.S(37), Theme.S(362), Theme.S(30));
                error.Location = new Point(Theme.S(16), Theme.S(76));
                add.SetBounds(Theme.S(126), Theme.S(105), Theme.S(136), Theme.S(35));
                cancel.SetBounds(Theme.S(274), Theme.S(105), Theme.S(104), Theme.S(35));
                add.Click += delegate
                {
                    if (!TwitchStreaming.TryModeratorLogin(name.Text, out login))
                    { error.Text = "Enter a Twitch username."; name.Focus(); return; }
                    dialog.DialogResult = DialogResult.OK;
                };
                cancel.Click += delegate { dialog.DialogResult = DialogResult.Cancel; };
                dialog.Controls.AddRange(new Control[] { label, name, error, add, cancel });
                dialog.ActiveControl = name;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
            }
            SendTwitchModeratorGrant(channel, login);
        }

        async void SendTwitchModeratorGrant(string channel, string login)
        { await engine.Twitch.AddModerator(channel, login); }

        void SavePlacement(string key, ValueSlider[] pos, ValueSlider[] rot, ValueSlider width)
        {
            SavePlacementAxes(key, pos, rot);
            store.Set(key + ".widthMeters", width.Value);
            ScheduleSave();
        }

        void SavePlacementAxes(string key, ValueSlider[] pos, ValueSlider[] rot)
        {
            store.Set(key + ".position", new ArrayList { pos[0].Value, pos[1].Value, pos[2].Value });
            store.Set(key + ".rotation", new ArrayList { rot[0].Value, rot[1].Value, rot[2].Value });
        }

        ToggleSwitch lightMode;
        ColorSwatch accentSwatch, backgroundSwatch, panelSwatch, textSwatch, overlayTextSwatch, overlayBgSwatch;
        NumericUpDown overlayBackgroundAlpha;
        bool refreshingAppearance;
        bool LightTheme { get { return store.GetBool(Theme.LightModeSetting, true); } }

        Color AppearanceColor(string path, string lightDefault, string darkDefault)
        {
            bool light = LightTheme;
            return ParseHex(store.GetStr(Theme.ColorPath(path, light), light ? lightDefault : darkDefault));
        }

        ColorSwatch ColorSetting(string path, string lightDefault, string darkDefault, bool keepAlpha)
        {
            ColorSwatch sw = new ColorSwatch(AppearanceColor(path, lightDefault, darkDefault));
            sw.Click += delegate
            {
                using (ColorDialog cd = new ColorDialog())
                {
                    Color cur = AppearanceColor(path, lightDefault, darkDefault);
                    cd.Color = Color.FromArgb(255, cur); cd.FullOpen = true;
                    if (cd.ShowDialog(this) != DialogResult.OK) return;
                    Color nc = Color.FromArgb(keepAlpha ? cur.A : 255, cd.Color);
                    store.Set(Theme.ColorPath(path, LightTheme), ToHex(nc, keepAlpha));
                    RefreshAppearance();
                    ScheduleSave();
                }
            };
            return sw;
        }

        void RefreshAppearance()
        {
            Theme.Apply(store, this, optionsPopup);
            if (optionsGear != null) optionsGear.ForeColor = Theme.Accent;
            ApplyThemeIcons(Theme.Accent, Theme.Bg);
            if (lightMode != null) lightMode.SetSilently(LightTheme);
            UpdateSwatch(accentSwatch, Theme.Accent);
            UpdateSwatch(backgroundSwatch, Theme.Bg);
            UpdateSwatch(panelSwatch, Theme.Card);
            UpdateSwatch(textSwatch, Theme.Text);
            RefreshInputControls();
            Color overlayText = AppearanceColor("overlay.textColor", Theme.LightOverlayText, Theme.DarkOverlayText);
            Color overlayBackground = AppearanceColor("overlay.backgroundColor", Theme.LightOverlayBg, Theme.DarkOverlayBg);
            UpdateSwatch(overlayTextSwatch, overlayText);
            UpdateSwatch(overlayBgSwatch, overlayBackground);
            if (overlayPreview != null)
            {
                overlayPreview.ForeColor = overlayText;
                var card = (Card)overlayPreview.Parent;
                card.Fill = Color.FromArgb(255, overlayBackground);
                card.Invalidate();
            }
            if (overlayBackgroundAlpha != null)
            {
                refreshingAppearance = true;
                try { overlayBackgroundAlpha.Value = (decimal)Math.Round(overlayBackground.A / 2.55); }
                finally { refreshingAppearance = false; }
            }
        }

        static void UpdateSwatch(ColorSwatch swatch, Color color)
        {
            if (swatch == null) return;
            swatch.Value = color;
            swatch.Invalidate();
        }

        void ResetAppearanceColors()
        {
            bool light = LightTheme;
            store.Set(Theme.ColorPath("ui.colors.accent", light), light ? Theme.DefAccent : Theme.DarkAccent);
            store.Set(Theme.ColorPath("ui.colors.background", light), light ? Theme.DefBg : Theme.DarkBg);
            store.Set(Theme.ColorPath("ui.colors.panels", light), light ? Theme.DefCard : Theme.DarkCard);
            store.Set(Theme.ColorPath("ui.colors.text", light), light ? Theme.DefText : Theme.DarkText);
            RefreshAppearance();
            ScheduleSave();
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
        ComboBox popupSource;

        void SetPopupSource(string source)
        {
            if (store.GetStr("discord.popupSource", "none") != source) { store.Set("discord.popupSource", source); SaveNow(); }
            int index = PopupSources.Index(source);
            if (popupSource != null && popupSource.SelectedIndex != index) popupSource.SelectedIndex = index;
            nextVesktopCheck = DateTime.MinValue;
        }
        FlowLayoutPanel discordVoiceButtons;
        DateTime nextVesktopCheck = DateTime.MinValue;

        void BuildDiscordPage(FlowLayoutPanel page)
        {
            SettingsSection c = new SettingsSection("Discord",
                "Mute, deafen and push-to-talk through Discord Client Local RPC. The first connection asks for approval inside Discord.");
            ToggleSwitch connection = BoolSetting(c, "Connect to Discord voice", null, "discord.voiceRpcEnabled", false);
            connection.CheckedChanged += delegate { SaveNow(); };
            c.Text(DiscordControl.InviteRequired).ForeColor = Theme.Warn;
            discordStatus = Ui.Label("", Theme.Section, Theme.Text);
            // This always contains two lines (voice/PTT state + Local RPC state). Reserve both
            // lines up front so the live text cannot grow over the button row beneath it.
            discordStatus.AutoSize = false;
            discordStatus.Height = Theme.S(46);
            discordStatus.TextAlign = ContentAlignment.MiddleLeft;
            c.Wide(discordStatus);
            FlowLayoutPanel buttons = new FlowLayoutPanel(); buttons.BackColor = Color.Transparent; buttons.Height = Theme.S(44);
            discordVoiceButtons = buttons;
            buttons.Enabled = connection.Checked;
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
            c.Text("OSC Stats reads Discord's real mute/deafen state, so changes made directly in Discord stay in sync.");
            page.Controls.Add(c.Finish());

            SettingsSection p = new SettingsSection("Push-to-talk", null);
            BoolSetting(p, "Auto push-to-talk in VR", "When VRChat is running in VR, enables the hold-to-talk action without changing your current mute state", "discord.autoPushToTalk", true);
            BoolSetting(p, "Push-to-talk always on", "Use push-to-talk even outside VR", "discord.pushToTalk", false);
            BoolSetting(p, "Discord PTT follows SteamVR", "SteamVR opens: Discord Push to Talk. SteamVR closes: Discord Voice Activity", "discord.pushToTalkFollowsSteamVr", false);
            p.Text("Turning push-to-talk on keeps your current Discord mute state. Holding the action temporarily unmutes you, then restores the state you had before you held it.");
            page.Controls.Add(p.Finish());

            SettingsSection pp = new SettingsSection("Discord popups in VR",
                "Shows your Discord notifications (messages, calls) as a native SteamVR popup, from Vencord / Vesktop or the normal Discord app. XSOverlay is not required.");
            vesktopWarning = Ui.Label("", Theme.Body, Theme.Warn);
            vesktopWarning.MaximumSize = new Size(Theme.S(640), 0);
            pp.Wide(vesktopWarning);
            BoolSetting(pp, "Show Discord popups", null, "discord.popups", true);
            popupSource = Ui.Combo(PopupSources.Names, PopupSources.Index(store.GetStr("discord.popupSource", "none")));
            popupSource.Width = Theme.S(260);
            popupSource.SelectedIndexChanged += delegate { SetPopupSource(PopupSources.Key(popupSource.SelectedIndex)); };
            pp.Row("Popups from", "Where your Discord notifications come from", popupSource);
            pp.Text("Vencord / Vesktop: popups from its XSOverlay add-on. Discord app: popups from the normal Discord app (Discord asks you to approve OSC Stats once; your account must be an App Tester of the Discord application).");
            BoolSetting(pp, "Show custom emotes", "Found by name on Twitch / 7TV (Vesktop only sends the name)", "discord.customEmotes7tv", true);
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
            bool voiceEnabled = store.GetBool("discord.voiceRpcEnabled", false);
            discordVoiceButtons.Enabled = voiceEnabled;
            string s = !voiceEnabled ? DiscordControl.ConnectionOff : d.Enabled ? d.Status : "Connecting to Discord…";
            if (voiceEnabled && s == "Local RPC connected")
                s = (d.Deafened ? "Deafened" : d.Muted ? "Muted" : "Unmuted") +
                    (d.PttActive ? (d.Talking ? "   ·   Push-to-talk: TALKING" : "   ·   Push-to-talk on") : "   ·   Push-to-talk off") + "\n" + s;
            if (discordStatus.Text != s) discordStatus.Text = s;
            Color col = d.Talking ? Theme.Accent : (d.Muted || d.Deafened ? Theme.Warn : Theme.Text);
            if (discordStatus.ForeColor != col) discordStatus.ForeColor = col;

            // Vesktop add-on check (re-read every 5 s)
            if (vesktopWarning != null && DateTime.Now >= nextVesktopCheck)
            {
                nextVesktopCheck = DateTime.Now.AddSeconds(5);
                string source = store.GetStr("discord.popupSource", "none");
                bool fromApp = source == "app";
                string w = fromApp ? null : DiscordPopups.VesktopWarning((int)store.GetNum("discord.popupPort", 42070));
                string st = engine.Popups.Status;
                string appStatus = engine.AppPopups != null ? engine.AppPopups.Status : "starting…";
                string text = !store.GetBool("discord.popups", true) ? "Popups are off."
                            : source != "app" && source != "vesktop" ? "Popups are off. Pick where they come from below."
                            : fromApp ? (appStatus.StartsWith("connected") ? "✓  Ready: popups come from the Discord app." : "⚠  Discord app: " + appStatus)
                            : w != null ? "⚠  " + w
                            : st.StartsWith("listening") ? "✓  Ready: Vesktop's XSOverlay add-on sends to OSC Stats (" + st + "). XSOverlay isn't needed."
                            : st.StartsWith("XSOverlay") ? "⚠  " + st + ". Close XSOverlay to use OSC Stats' popups instead."
                            : "⚠  OSC Stats can't listen: " + st + ". Pick another port and click “Point Vesktop at OSC Stats”.";
                if (vesktopWarning.Text != text) vesktopWarning.Text = text;
                vesktopWarning.ForeColor = text.StartsWith("✓") ? Theme.Accent : Theme.Warn;
            }
        }

        // ------------------------------------------------------------ Options page
        FlatButton calibrationInstall, driversUninstall;

        ComboBox keyboardLayout;
        ValueSlider keyboardScale;
        readonly ValueSlider[] keyboardRotation = new ValueSlider[VrKeyboard.RotationAxes.Length];
        KeyColorSpectrum keyboardColor;
        bool refreshingInput;

        FlatButton steamVrRestart, vrChatLaunch, vrChatRestart;
        Label gamesStatus;

        void BuildGamesPage(FlowLayoutPanel page)
        {
            var runtime = new SettingsSection("SteamVR", "Reopens VRChat and rejoins its instance when available.");
            steamVrRestart = GameCommandButton("Restart SteamVR", VrGames.RestartSteamVr,
                "Restarting SteamVR may close VR apps. If VRChat is open, OSC Stats will reopen it.");
            runtime.Row("Runtime", null, steamVrRestart);
            gamesStatus = Ui.Label("", Theme.Small, Theme.Muted);
            gamesStatus.AutoSize = false;
            gamesStatus.Height = Theme.S(42);
            runtime.Wide(gamesStatus);
            runtime.Text("If Restart can't open SteamVR, set its install folder (the SteamVR folder in steamapps\\common). OSC Stats then closes SteamVR and opens vrstartup.exe directly.");
            GamePathSetting(runtime, "SteamVR install folder", "games.steamVrPath", "vrstartup.exe");
            page.Controls.Add(runtime.Finish());

            var games = new SettingsSection("Games", null);
            vrChatLaunch = games.Row("VRChat", null, GameCommandButton("Launch VRChat", VrGames.StartVrChat));
            vrChatRestart = games.Row("Rejoin the current instance when available", null,
                GameCommandButton("Restart VRChat", VrGames.RestartVrChat, "Restart VRChat and request a rejoin to its current instance?"));
            games.Text("If Launch can't open VRChat, set its install folder. Launch then opens its exe directly.");
            GamePathSetting(games, "VRChat install folder", "games.vrchatPath", "VRChat.exe");
            page.Controls.Add(games.Finish());
            RefreshGames();
        }

        readonly Dictionary<string, TextBox> gamePathBoxes = new Dictionary<string, TextBox>();

        void GamePathSetting(SettingsSection section, string label, string path, string exeName)
        {
            string hint = exeName == "vrstartup.exe"
                ? "Located in SteamVR/bin/win64 (the folder with vrstartup.exe)."
                : "Folder with " + exeName + ", or the exe itself";
            TextBox box = TextSetting(section, label, hint, path, "", 360);
            gamePathBoxes[path] = box;
            var browse = new FlatButton("Browse…", false) { Width = Theme.S(120) };
            browse.Click += delegate
            {
                using (var picker = new OpenFileDialog { Title = "Find " + exeName, Filter = exeName + "|" + exeName + "|Programs (*.exe)|*.exe", CheckFileExists = true })
                {
                    if (picker.ShowDialog(optionsPopup ?? (IWin32Window)this) != DialogResult.OK) return;
                    box.Text = Path.GetDirectoryName(picker.FileName);   // TextChanged saves it
                }
            };
            section.Row("", null, browse);
        }

        FlatButton GameCommandButton(string caption, string action, string confirm = null)
        {
            var button = new FlatButton(caption, confirm == null) { Width = Theme.S(180) };
            button.Click += delegate
            {
                if (confirm != null && PromptDialog.Ask(this, caption, confirm, "Restart", "Cancel") != 0) return;
                engine.Games.Request(action);
                RefreshGames();
            };
            return button;
        }

        void RefreshGames()
        {
            if (gamesStatus == null) return;
            VrGames games = engine.Games;
            bool ready = !games.Busy;
            steamVrRestart.Enabled = ready;
            vrChatLaunch.Enabled = ready && !games.VrChatRunning;
            vrChatRestart.Enabled = ready && games.VrChatRunning;
            gamesStatus.Text = games.Status;
        }

        void BuildInputPage(FlowLayoutPanel page)
        {
            SettingsSection input = new SettingsSection("OSC Stats keyboard",
                "Opens when you select a text field in the SteamVR dashboard.");
            keyboardLayout = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = Theme.S(190) };
            keyboardLayout.BackColor = Theme.Input; keyboardLayout.ForeColor = Theme.Text; Ui.DarkNative(keyboardLayout, "DarkMode_CFD");
            keyboardLayout.Items.AddRange(VrKeyboard.LayoutNames);
            keyboardLayout.SelectedIndexChanged += delegate
            {
                if (refreshingInput || keyboardLayout.SelectedIndex < 0) return;
                store.Set("input.keyboardLayout", VrKeyboard.Layouts[keyboardLayout.SelectedIndex]);
                ScheduleSave();
            };
            input.Row("Layout", null, keyboardLayout);
            keyboardScale = new ValueSlider(VrKeyboard.MinScale, VrKeyboard.MaxScale, 1, 0, VrKeyboard.DefaultScale);
            keyboardScale.Width = Theme.S(265);
            keyboardScale.ValueChanged += delegate
            {
                if (refreshingInput) return;
                store.Set("input.keyboardScale", (int)keyboardScale.Value);
                ScheduleSave();
            };
            input.Row("Display scale", "Percentage of the selected layout’s default size", keyboardScale);
            input.Text("Key color");
            keyboardColor = input.Wide(new KeyColorSpectrum());
            keyboardColor.ColorChanged += color => SetKeyboardColor(ToHex(color, false));
            page.Controls.Add(input.Finish());

            SettingsSection rotation = new SettingsSection("Keyboard rotation", "Tilt and roll the keyboard relative to your view.");
            for (int i = 0; i < keyboardRotation.Length; i++)
            {
                string axis = VrKeyboard.RotationAxes[i];
                int range = VrKeyboard.RotationRange(i);
                var angle = new ValueSlider(-range, range, 1, 0, 0);
                angle.ValueChanged += delegate
                {
                    if (refreshingInput) return;
                    store.Set("input.keyboard" + axis, (int)angle.Value);
                    ScheduleSave();
                };
                keyboardRotation[i] = rotation.Row(axis, "Degrees", angle);
            }
            FlatButton resetRotation = new FlatButton("Reset rotation", false);
            resetRotation.Click += delegate { SetKeyboardRotation(new VrKeyboard.Rotation()); };
            rotation.Row("Reset to 0°", null, resetRotation);
            page.Controls.Add(rotation.Finish());
            RefreshInputControls();
        }

        readonly ComboBox[,] renderingControls = new ComboBox[OverlayRenderProfile.Keys.Length, 4];
        bool refreshingRenderChoices;
        ValueSlider desktopFps;
        readonly ValueSlider[] desktopBudgetSliders = new ValueSlider[4];   // none on the page now; Options presets set the budgets
        ValueSlider desktopWidth, desktopCurve, desktopOpacity;
        ComboBox desktopOrigin;
        const string DesktopLookPath = "overlayRendering.desktop";

        // Overlay rendering > Desktop environment: how the VR desktop looks in game.
        void BuildDesktopLook(SettingsSection section)
        {
            desktopWidth = new ValueSlider(VrDesktop.MinWidth, VrDesktop.MaxWidth, .05, 2, store.GetNum(DesktopLookPath + ".widthMeters", VrDesktop.DefaultWidth));
            desktopWidth.ValueChanged += delegate { store.Set(DesktopLookPath + ".widthMeters", desktopWidth.Value); ScheduleSave(); };
            section.Row("Size in game (meters wide)", "The toolbar's − and + buttons change it too", desktopWidth);
            desktopCurve = new ValueSlider(0, 100, 1, 0, store.GetNum(DesktopLookPath + ".curvature", 0));
            desktopCurve.ValueChanged += delegate { store.Set(DesktopLookPath + ".curvature", desktopCurve.Value); ScheduleSave(); };
            section.Row("Curvature (%)", "Bends the desktop around you", desktopCurve);
            desktopOpacity = new ValueSlider(20, 100, 1, 0, store.GetNum(DesktopLookPath + ".opacity", 100));
            desktopOpacity.ValueChanged += delegate { store.Set(DesktopLookPath + ".opacity", desktopOpacity.Value); ScheduleSave(); };
            section.Row("Opacity (%)", null, desktopOpacity);
            desktopOrigin = Ui.Combo(DesktopOrigins.Names, DesktopOrigins.Index(store.GetStr(DesktopLookPath + ".origin", "room")));
            desktopOrigin.Width = Theme.S(190);
            desktopOrigin.SelectedIndexChanged += delegate
            {
                if (desktopOrigin.SelectedIndex < 0) return;
                store.Set(DesktopLookPath + ".origin", DesktopOrigins.Key(desktopOrigin.SelectedIndex));
                ScheduleSave();
            };
            section.Row("Position in game", "In the room where you open it, or on a hand", desktopOrigin);
            section.Text("Open the desktop in game with the Open desktop keybind, or in the SteamVR dashboard with the monitor icon next to the instance button. Each monitor is captured on the GPU at its own resolution.");
        }

        void RefreshKeyboardResolutionLabels()
        {
            ComboBox choice = renderingControls[OverlayRenderProfile.Keyboard, 0];
            if (choice == null) return;
            string[] labels = VrKeyboard.ResolutionLabels((int)store.GetNum("input.keyboardLayout", 100));
            if (choice.Items.Count == labels.Length && Equals(choice.Items[0], labels[0])) return;
            int selected = choice.SelectedIndex;
            refreshingRenderChoices = true;
            try
            {
                choice.Items.Clear();
                choice.Items.AddRange(labels);
                choice.SelectedIndex = selected;
            }
            finally { refreshingRenderChoices = false; }
        }

        void BuildOverlayRenderingPage(FlowLayoutPanel page)
        {
            for (int i = 0; i < OverlayRenderProfile.Keys.Length; i++)
            {
                string unavailable = i == OverlayRenderProfile.Desktop && !VrDesktop.Available ?
                    "Desktop capture is temporarily disabled in this build." : null;
                var section = new SettingsSection(OverlayRenderProfile.Labels[i], unavailable);
                string path = OverlayRenderProfile.Path(i);
                bool chat = i == OverlayRenderProfile.TwitchChat || i == OverlayRenderProfile.Desktop || i == OverlayRenderProfile.InstancePlayers || i == OverlayRenderProfile.Menu;
                bool desktop = i == OverlayRenderProfile.Desktop;
                string[] resolutions = i == OverlayRenderProfile.Keyboard ? VrKeyboard.ResolutionLabels((int)store.GetNum("input.keyboardLayout", 100)) : OverlayRenderProfile.PercentNames;
                if (!desktop)   // the desktop is sent at each monitor's own resolution: nothing to scale or smooth
                {
                    renderingControls[i, 0] = RenderChoice(section, "Resolution scale", path + ".resolutionPercent", resolutions,
                        VrKeyboard.RenderScales, VrKeyboard.RenderScale((int)store.GetNum(path + ".resolutionPercent",
                            chat ? 100 : store.GetNum("overlayRendering.resolutionPercent", 200))));
                    renderingControls[i, 1] = RenderChoice(section, "Antialiasing", path + ".antialiasing", VrKeyboard.AntialiasingNames,
                        VrKeyboard.AntialiasingLevels, VrKeyboard.Antialiasing((int)store.GetNum(path + ".antialiasing",
                            chat ? 0 : store.GetNum("overlayRendering.antialiasing", 0))));
                }
                if (i == OverlayRenderProfile.Menu)
                    BoolSetting(section, "Keybind menus at 60 FPS", "The OSC Stats menu and instance players menu opened by keybinds in game. Off runs them at 30 FPS", "overlayRendering.menu60fps", false);
                if (i == OverlayRenderProfile.Keyboard)
                    BoolSetting(section, "Latency reduction", "Polls keyboard input more often while it is open", "overlayRendering.lowLatency", false);
                if (i == OverlayRenderProfile.Desktop)
                {
                    desktopFps = new ValueSlider(30, Config.DesktopFpsLimit(engine.Vrc.Api.UserId), 1, 0, store.GetNum("overlayRendering.desktopFps", 60));
                    desktopFps.ValueChanged += delegate { store.Set("overlayRendering.desktopFps", desktopFps.Value); ScheduleSave(); };
                    section.Row("Desktop refresh rate", "Most frames per second; a frame is only sent when the screen changes", desktopFps);
                    BoolSetting(section, "Prioritize desktop rendering", "Uses more CPU time while visible for steadier frame pacing", "overlayRendering.desktopRenderBoost", false);
                    BoolSetting(section, "Open on desktop on startup", "The OSC Stats tab in the SteamVR dashboard starts on the desktop instead of the menu", "overlayRendering.desktopOpenOnStartup", true);
                    BuildDesktopLook(section);
                }
                if (!desktop) AddUpscalerControls(section, i, path);
                page.Controls.Add(section.Finish());
            }

            var providers = new SettingsSection("OptiScaler render types", null);
            var frameGen = Ui.Combo(new[] { "Off · unavailable" }, 0);
            frameGen.Width = Theme.S(190);
            frameGen.Enabled = false;
            providers.Row("Frame Gen", null, frameGen);
            providers.Text("Super Resolution · DLSS, XeSS, FidelityFX Super Resolution");
            providers.Text("Frame Gen · DLSS-FG, FSR Frame Generation, XeSS-FG");
            providers.Text("Latency reduction · Reflex, Anti-Lag 2, XeLL, LatencyFleX");
            providers.Text("Frame Gen is unavailable. OptiScaler requires game-rendered frame data.");
            providers.Text("DLSS Frame Generation in supported games requires Windows Hardware-accelerated GPU scheduling to be enabled.");
            page.Controls.Add(providers.Finish());
        }

        ComboBox RenderChoice(SettingsSection section, string label, string path, string[] names, int[] values, int selected)
        {
            ComboBox choice = Ui.Combo(names, Array.IndexOf(values, selected));
            choice.Width = Theme.S(190);
            choice.SelectedIndexChanged += delegate
            {
                if (refreshingRenderChoices || choice.SelectedIndex < 0) return;
                store.Set(path, values[choice.SelectedIndex]);
                ScheduleSave();
            };
            return section.Row(label, null, choice);
        }

        void AddUpscalerControls(SettingsSection section, int target, string path)
        {
            var provider = Ui.Combo(OverlayRenderProfile.UpscalerNames,
                OverlayRenderProfile.UpscalerIndex(store.GetStr(path + ".upscaler", "native")));
            var version = Ui.Combo(new string[0], -1);
            provider.Width = version.Width = Theme.S(190);
            bool loadingVersions = false;
            Action loadVersions = delegate
            {
                int index = provider.SelectedIndex;
                if (index < 0) return;
                loadingVersions = true;
                version.BeginUpdate();
                try
                {
                    version.Items.Clear();
                    version.Items.AddRange(OverlayRenderProfile.UpscalerVersions[index]);
                    version.SelectedIndex = OverlayRenderProfile.VersionIndex(index,
                        store.GetStr(path + "." + OverlayRenderProfile.VersionKey(index), ""));
                    version.Enabled = index != 0;
                }
                finally { version.EndUpdate(); loadingVersions = false; }
            };
            loadVersions();
            provider.SelectedIndexChanged += delegate
            {
                if (provider.SelectedIndex < 0) return;
                store.Set(path + ".upscaler", OverlayRenderProfile.UpscalerKeys[provider.SelectedIndex]);
                loadVersions();
                ScheduleSave();
            };
            version.SelectedIndexChanged += delegate
            {
                int index = provider.SelectedIndex;
                if (loadingVersions || index <= 0 || version.SelectedIndex < 0) return;
                store.Set(path + "." + OverlayRenderProfile.VersionKey(index),
                    OverlayRenderProfile.UpscalerVersions[index][version.SelectedIndex]);
                ScheduleSave();
            };
            renderingControls[target, 2] = section.Row("Upscaler preference", "Active renderer · Native overlay", provider);
            renderingControls[target, 3] = section.Row("Version", null, version);
        }

        void SetKeyboardRotation(VrKeyboard.Rotation rotation)
        {
            rotation = VrKeyboard.FacingTilt(rotation);
            for (int i = 0; i < keyboardRotation.Length; i++)
                store.Set("input.keyboard" + VrKeyboard.RotationAxes[i], rotation[i]);
            RefreshInputControls();
            ScheduleSave();
        }

        void SetKeyboardColor(string color)
        {
            store.Set("input.keyboardColor", color);
            RefreshInputControls();
            ScheduleSave();
        }

        void RefreshInputControls()
        {
            if (keyboardColor == null) return;
            refreshingInput = true;
            try
            {
                keyboardLayout.SelectedIndex = Array.IndexOf(VrKeyboard.Layouts, VrKeyboard.Layout((int)store.GetNum("input.keyboardLayout", 100)));
                keyboardScale.Value = VrKeyboard.Scale((int)store.GetNum("input.keyboardScale", VrKeyboard.DefaultScale));
                keyboardColor.SetColor(Theme.FromHex(store.GetStr("input.keyboardColor", ""), Theme.Bg));
                for (int i = 0; i < keyboardRotation.Length; i++)
                    keyboardRotation[i].SetSilently(VrKeyboard.Angle(store.GetNum("input.keyboard" + VrKeyboard.RotationAxes[i], 0)));
            }
            finally { refreshingInput = false; }
        }

        ComboBox resourcePreset;
        bool settingResourcePreset;

        // Options > Resource usage: Low / Medium / High / Ultra set the CPU, GPU, VRAM and RAM budgets together.
        void ApplyResourcePreset(int index)
        {
            if (index < 0 || index >= DesktopResourceBudgets.Presets.Length) return;
            DesktopResourceBudgets budgets = DesktopResourceBudgets.Presets[index];
            settingResourcePreset = true;
            try
            {
                for (int k = 0; k < DesktopResourceBudgets.Keys.Length; k++)
                {
                    store.Set("overlayRendering.desktopBudgets." + DesktopResourceBudgets.Keys[k], budgets[k]);
                    if (desktopBudgetSliders[k] != null) desktopBudgetSliders[k].SetSilently(budgets[k]);
                }
            }
            finally { settingResourcePreset = false; }
            engine.PreviewDesktopBudgets(budgets);
            SyncResourcePreset();
            ScheduleSave();
        }

        // From the VR menu (Rendering) or the desktop toolbar's − / + buttons.
        void SetDesktopLook(string what, string value)
        {
            double number;
            if (!double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out number)) return;
            if (what == "width")
            {
                number = Math.Max(VrDesktop.MinWidth, Math.Min(VrDesktop.MaxWidth, number));
                store.Set(DesktopLookPath + ".widthMeters", number);
                if (desktopWidth != null) desktopWidth.SetSilently(number);
            }
            else if (what == "curve")
            {
                store.Set(DesktopLookPath + ".curvature", Math.Max(0, Math.Min(100, number)));
                if (desktopCurve != null) desktopCurve.SetSilently(number);
            }
            else if (what == "opacity")
            {
                store.Set(DesktopLookPath + ".opacity", Math.Max(20, Math.Min(100, number)));
                if (desktopOpacity != null) desktopOpacity.SetSilently(number);
            }
            else if (what == "origin")
            {
                int index = (int)number;
                store.Set(DesktopLookPath + ".origin", DesktopOrigins.Key(index));
                if (desktopOrigin != null && index >= 0 && index < desktopOrigin.Items.Count) desktopOrigin.SelectedIndex = index;
            }
            else return;
            ScheduleSave();
        }

        void SyncResourcePreset()
        {
            if (resourcePreset == null) return;
            var current = new DesktopResourceBudgets(
                store.GetNum("overlayRendering.desktopBudgets.cpu", 100), store.GetNum("overlayRendering.desktopBudgets.gpu", 100),
                store.GetNum("overlayRendering.desktopBudgets.vram", 100), store.GetNum("overlayRendering.desktopBudgets.ram", 100));
            int index = DesktopResourceBudgets.PresetIndex(current);
            int want = index < 0 ? DesktopResourceBudgets.Presets.Length : index;   // last item = Custom
            if (resourcePreset.SelectedIndex == want) return;
            settingResourcePreset = true;
            try { resourcePreset.SelectedIndex = want; }
            finally { settingResourcePreset = false; }
        }

        void BuildOptionsPage(FlowLayoutPanel page)
        {
            var desktop = new SettingsSection("Desktop environment", "Restart OSC Stats to apply the administrator setting. Windows asks for approval at startup.");
            BoolSetting(desktop, "Run as administrator", "Interact with elevated Windows apps", "ui.desktopAdmin", false);
            page.Controls.Add(desktop.Finish());

            var order = new SettingsSection("Tab order", "Drag the tabs or use the buttons. Changes apply to desktop and SteamVR.");
            var list = new ListBox
            {
                Height = Theme.S(286),
                BorderStyle = BorderStyle.FixedSingle,
                IntegralHeight = false,
                BackColor = Theme.Input,
                ForeColor = Theme.Text,
                Font = Theme.Body,
                AllowDrop = true
            };

            Action populate = delegate
            {
                int selected = list.SelectedIndex;
                list.Items.Clear();
                string[] keys = OrderedTabKeys();
                for (int i = 0; i < keys.Length; i++)
                {
                    int index = Array.IndexOf(desktopTabKeys, keys[i]);
                    list.Items.Add((i + 1).ToString(CultureInfo.InvariantCulture) + ".  " + desktopTabNames[index]);
                }
                list.SelectedIndex = selected >= 0 && selected < list.Items.Count ? selected : 0;
            };

            Action<int, int> moveTo = (from, to) =>
            {
                string[] keys = OrderedTabKeys();
                if (from < 0 || to < 0 || from >= keys.Length || to >= keys.Length || from == to) return;
                string key = keys[from];
                if (from < to)
                    Array.Copy(keys, from + 1, keys, from, to - from);
                else
                    Array.Copy(keys, to, keys, to + 1, from - to);
                keys[to] = key;
                store.Set("ui.tabOrder", keys);
                populate();
                list.SelectedIndex = to;
                if (relayoutHeader != null) relayoutHeader();
                ScheduleSave();
            };

            populate();

            var moveUp = new FlatButton("Move up", false);
            var down = new FlatButton("Move down", false);
            var top = new FlatButton("Move to top", false);
            var bottom = new FlatButton("Move to bottom", false);
            var reset = new FlatButton("Reset order", false);
            moveUp.Width = Theme.S(110); down.Width = moveUp.Width; top.Width = moveUp.Width; bottom.Width = moveUp.Width; reset.Width = moveUp.Width;
            moveUp.Click += delegate { moveTo(list.SelectedIndex, list.SelectedIndex - 1); };
            down.Click += delegate { moveTo(list.SelectedIndex, list.SelectedIndex + 1); };
            top.Click += delegate { moveTo(list.SelectedIndex, 0); };
            bottom.Click += delegate { moveTo(list.SelectedIndex, OrderedTabKeys().Length - 1); };
            reset.Click += delegate
            {
                string[] keys = Array.ConvertAll(desktopTabDefaults, index => desktopTabKeys[index]);
                store.Set("ui.tabOrder", keys);
                populate();
                list.SelectedIndex = 0;
                if (relayoutHeader != null) relayoutHeader();
                ScheduleSave();
            };

            Point dragStart = Point.Empty;
            int dragIndex = -1;
            list.MouseDown += delegate(object sender, MouseEventArgs e)
            {
                dragIndex = e.Button == MouseButtons.Left ? list.IndexFromPoint(e.Location) : -1;
                if (dragIndex >= 0) { list.SelectedIndex = dragIndex; dragStart = e.Location; }
            };
            list.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left || dragIndex < 0) return;
                Size dragSize = SystemInformation.DragSize;
                Rectangle dragBounds = new Rectangle(dragStart.X - dragSize.Width / 2, dragStart.Y - dragSize.Height / 2, dragSize.Width, dragSize.Height);
                if (dragBounds.Contains(e.Location)) return;
                int from = dragIndex;
                dragIndex = -1;
                list.DoDragDrop(from, DragDropEffects.Move);
            };
            list.MouseUp += delegate { dragIndex = -1; };
            list.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Up && e.Control) { moveTo(list.SelectedIndex, list.SelectedIndex - 1); e.Handled = true; }
                else if (e.KeyCode == Keys.Down && e.Control) { moveTo(list.SelectedIndex, list.SelectedIndex + 1); e.Handled = true; }
            };
            list.DragOver += delegate(object sender, DragEventArgs e) { e.Effect = DragDropEffects.Move; };
            list.DragDrop += delegate(object sender, DragEventArgs e)
            {
                int from = e.Data.GetData(typeof(int)) is int ? (int)e.Data.GetData(typeof(int)) : list.SelectedIndex;
                Point point = list.PointToClient(new Point(e.X, e.Y));
                int to = list.IndexFromPoint(point);
                if (to < 0) to = list.Items.Count - 1;
                moveTo(from, to);
            };

            var editor = new Panel { Height = list.Height };
            list.Location = new Point(0, 0); list.Width = Theme.S(440); list.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Bottom;
            editor.Controls.Add(list);
            int bx = Theme.S(456);
            moveUp.Location = new Point(bx, 0); top.Location = new Point(bx, Theme.S(34));
            down.Location = new Point(bx, Theme.S(68)); bottom.Location = new Point(bx, Theme.S(102));
            reset.Location = new Point(bx, Theme.S(170));
            editor.Controls.Add(moveUp); editor.Controls.Add(top); editor.Controls.Add(down); editor.Controls.Add(bottom); editor.Controls.Add(reset);
            editor.Resize += delegate { list.Width = Math.Max(Theme.S(220), editor.Width - Theme.S(126)); bx = list.Right + Theme.S(16); moveUp.Left = bx; top.Left = bx; down.Left = bx; bottom.Left = bx; reset.Left = bx; };

            order.Wide(editor);
            page.Controls.Add(order.Finish());

            SettingsSection lg = new SettingsSection("Log", null);
            FlatButton openLogs = new FlatButton("Open logs folder", false);
            openLogs.Click += delegate { OpenLogsFolder(); };
            lg.Row("Log files", null, openLogs);
            logBox = new TextBox(); logBox.Multiline = true; logBox.ReadOnly = true; logBox.ScrollBars = ScrollBars.Vertical;
            logBox.Height = Theme.S(170); logBox.BorderStyle = BorderStyle.FixedSingle; logBox.BackColor = Theme.Input;
            logBox.ForeColor = Theme.Muted; logBox.Font = Theme.Mono;
            lg.Wide(logBox);
            page.Controls.Add(lg.Finish());

            SettingsSection o = new SettingsSection("VRChat chatbox (OSC)", "Turn OSC on in VRChat: Action Menu → Options → OSC → Enabled.");
            oscAddressControl = TextSetting(o, "OSC address", null, "oscIp", "127.0.0.1", 160);
            oscPortControl = NumSetting(o, "OSC port", "VRChat listens on 9000", "oscPort", 9000, 1, 65535, 1, 0);
            NumSetting(o, "Update every", "Seconds between chatbox messages (VRChat limits spam)", "chatboxUpdateSeconds", 2, 1.5, 30, 0.5, 1);
            BoolSetting(o, "Clear the chatbox when closing", null, "clearChatboxOnExit", true);
            BoolSetting(o, "Hide lines for things that aren't running", "e.g. FPS when VRChat is closed, music when nothing plays", "hideUnavailableLines", true);
            NumSetting(o, "Wait before hiding a line", "Seconds to keep the last value when something briefly isn't detected (stops flicker)", "keepMissingSeconds", 10, 0, 120, 1, 0);
            var syncOsc = new FlatButton("Sync all OSC ports to 9000", true);
            syncOsc.Click += delegate
            {
                oscAddressControl.Text = "127.0.0.1";
                oscPortControl.Value = 9000;
                store.Set("oscIp", "127.0.0.1");
                store.Set("oscPort", 9000);
                store.Set("vrchat.oscQuery", false);
                oscQueryControl.SetSilently(false);
                ScheduleSave();
            };
            o.Row("OSC ports", "Use 127.0.0.1:9000 and disable OSCQuery discovery", syncOsc);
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
            setupLhm.Click += delegate { CheckLhm(); };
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

            SettingsSection drivers = new SettingsSection("Tracking drivers", "Install or repair the calibration driver. Space Drag doesn't need a driver.");
            calibrationInstall = new FlatButton(CalibrationDriverButtonLabel(), false);
            calibrationInstall.Click += delegate { engine.InstallCalibrationDriver((error, status) => ShowDriverInstallResult("Calibration", error, status)); };
            drivers.Row("Space Calibrator", "Installs the Space Calibrator driver built into OSC Stats (based on pushrax's OpenVR Space Calibrator) for calibration and tracking estimation", calibrationInstall);
            driversUninstall = new FlatButton("Uninstall drivers", false);
            driversUninstall.Click += delegate
            {
                if (PromptDialog.Ask(this, "Uninstall drivers",
                    "Remove every SteamVR driver OSC Stats installed (its built-in Space Calibrator driver, and the Space Drag driver older versions used)? " +
                    "Calibration and tracking estimation stop working until you install the driver again. " +
                    "A separately installed Space Calibrator is not touched. Exit SteamVR first.",
                    "Uninstall", "Cancel") != 0) return;
                engine.UninstallDrivers((error, status) => ShowDriverInstallResult("Uninstall", error, status));
            };
            drivers.Row("Remove drivers", "Unregisters OSC Stats' drivers from SteamVR and deletes their files", driversUninstall);
            page.Controls.Add(drivers.Finish());

            SettingsSection a = new SettingsSection("App", null);
            BoolSetting(a, "Close to tray", "The X button keeps it running in the tray", "ui.closeToTray", true);
            BoolSetting(a, "Start minimized", null, "ui.startMinimized", false);
            BoolSetting(a, "Close with SteamVR", "When SteamVR closes, OSC Stats closes too (not when OSC Stats restarts SteamVR itself). Also on the VR panel.", "overlay.closeWithSteamVR", false);
            FlatButton folder = new FlatButton("Open folder", false);
            folder.Click += delegate { try { Process.Start("explorer.exe", "\"" + engine.BaseDir + "\""); } catch { } };
            a.Row("App folder", "config.json, actions.json and the exe live here", folder);
            page.Controls.Add(a.Finish());

            // ---- colors (this window + the SteamVR panel)
            SettingsSection col = new SettingsSection("Colors", "Theme for the desktop window and SteamVR panels.");
            lightMode = BoolSetting(col, "Light mode", "Switch between light and dark on desktop and in VR", Theme.LightModeSetting, true);
            lightMode.CheckedChanged += delegate { RefreshAppearance(); };
            accentSwatch = col.Row("Accent", "Switches, buttons, highlights", ColorSetting("ui.colors.accent", Theme.DefAccent, Theme.DarkAccent, false));
            backgroundSwatch = col.Row("Background", null, ColorSetting("ui.colors.background", Theme.DefBg, Theme.DarkBg, false));
            panelSwatch = col.Row("Panels", "The cards and sections", ColorSetting("ui.colors.panels", Theme.DefCard, Theme.DarkCard, false));
            textSwatch = col.Row("Text", null, ColorSetting("ui.colors.text", Theme.DefText, Theme.DarkText, false));
            FlatButton resetCol = new FlatButton("Reset colors", false);
            resetCol.Click += delegate { ResetAppearanceColors(); };
            col.Row("Reset", "Restore the active theme's colors", resetCol);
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

            var usage = new SettingsSection("Resource usage",
                "How much CPU, GPU, VRAM and RAM OSC Stats may use. Ultra has no limits. Custom means the budgets in Overlay rendering were set by hand.");
            var presetNames = new System.Collections.Generic.List<string>(DesktopResourceBudgets.PresetLabels()) { "Custom (set by hand)" };
            resourcePreset = Ui.Combo(presetNames.ToArray(), presetNames.Count - 1);
            resourcePreset.Width = Theme.S(420);
            resourcePreset.SelectedIndexChanged += delegate
            {
                if (settingResourcePreset) return;
                if (resourcePreset.SelectedIndex < DesktopResourceBudgets.Presets.Length) ApplyResourcePreset(resourcePreset.SelectedIndex);
                else SyncResourcePreset();   // Custom follows the budget sliders
            };
            usage.Row("Preset", "Each shows the most OSC Stats may use", resourcePreset);
            page.Controls.Add(usage.Finish());
            SyncResourcePreset();

            SettingsSection maintenance = new SettingsSection("App maintenance", null);
            foreach (MaintenanceAction action in Enum.GetValues(typeof(MaintenanceAction)))
            {
                MaintenanceAction selected = action;
                FlatButton button = new FlatButton(action.ToString(), false);
                button.Click += delegate { MaintainApp(selected, false); };
                string hint = action == MaintenanceAction.Reinstall ? "Replace the current version's application files" :
                    action == MaintenanceAction.Repair ? "Restore missing files and refresh the executable and OpenVR library" :
                    "Remove OSC Stats; choose whether to also delete settings, drivers and LibreHardwareMonitor";
                maintenance.Row(action.ToString() + " OSC Stats", hint, button);
            }
            var setup = new FlatButton("Choose setup file", false);
            setup.Click += delegate { InstallSelectedSetup(); };
            maintenance.Row("Install from setup file", "Install a version from an OSC Stats Setup .exe or OSC Stats .zip on this PC", setup);
            page.Controls.Add(maintenance.Finish());
            BuildPhoneNotifications(page);
        }

        Label phoneReceiverStatus;

        void BuildPhoneNotifications(FlowLayoutPanel page)
        {
            const string pairingPath = "phoneNotifications.pairingCode";
            var section = new SettingsSection("Phone notifications",
                "Connect the Android app over the same local network to show notifications in VR.");
            var enabled = BoolSetting(section, "Enable phone notifications", null, "phoneNotifications.enabled", false);
            NumSetting(section, "Receiver port", "Use the same UDP port in the phone app", "phoneNotifications.port",
                PhoneNotifications.DefaultPort, 1024, 65535, 1, 0);
            var address = new FlatButton("What is my IP?", false);
            address.Click += delegate { ShowPhoneAddresses(address); };
            section.Row("PC address", "Find the IPv4 address for your phone's network", address);

            Func<byte[]> ensureCode = delegate
            {
                string protectedValue = store.GetStr(pairingPath, "");
                byte[] key = PhoneNotifications.GetCode(protectedValue);
                if (key == null)
                {
                    protectedValue = PhoneNotifications.CreateCode();
                    store.Set(pairingPath, protectedValue);
                    key = PhoneNotifications.GetCode(protectedValue);
                    ScheduleSave();
                }
                return key;
            };
            enabled.CheckedChanged += delegate { if (enabled.Checked) ensureCode(); };
            var copy = new FlatButton("Copy pairing code", false);
            copy.Click += delegate
            {
                try { Clipboard.SetText(PhoneNotifications.DisplayCode(ensureCode())); }
                catch (Exception e) { phoneReceiverStatus.Text = e.Message; }
            };
            section.Row("Pairing code", "Paste it into OSC Stats Connect on your phone", copy);

            var replace = new FlatButton("Replace pairing code", false);
            replace.Click += delegate
            {
                if (PromptDialog.Ask(this, "Replace the phone pairing code?", "Your phone will need the new code.", "Replace", "Cancel") != 0) return;
                store.Set(pairingPath, PhoneNotifications.CreateCode());
                ScheduleSave();
            };
            section.Row("Reset pairing", null, replace);
            phoneReceiverStatus = section.Text("Off");
            page.Controls.Add(section.Finish());
        }

        internal static List<KeyValuePair<string, string>> PhoneAddresses()
        {
            var addresses = new List<KeyValuePair<string, string>>();
            foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                bool hotspot = adapter.Description.IndexOf("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    adapter.Description.IndexOf("Hosted Network", StringComparison.OrdinalIgnoreCase) >= 0;
                string name = hotspot ? "Hotspot / Wi-Fi Direct" : adapter.Name;
                foreach (UnicastIPAddressInformation entry in adapter.GetIPProperties().UnicastAddresses)
                {
                    IPAddress ip = entry.Address;
                    if (ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip) ||
                        entry.DuplicateAddressDetectionState != DuplicateAddressDetectionState.Preferred) continue;
                    byte[] value = ip.GetAddressBytes();
                    if (value[0] == 0 || (value[0] == 169 && value[1] == 254)) continue;
                    var address = new KeyValuePair<string, string>(name, ip.ToString());
                    if (hotspot) addresses.Insert(0, address);
                    else addresses.Add(address);
                }
            }
            return addresses;
        }

        void ShowPhoneAddresses(Control anchor)
        {
            List<KeyValuePair<string, string>> addresses;
            try { addresses = PhoneAddresses(); }
            catch (NetworkInformationException e) { phoneReceiverStatus.Text = e.Message; return; }

            var menu = new ContextMenuStrip { ShowImageMargin = false };
            menu.Items.Add(addresses.Count == 0 ? "No active IPv4 addresses found" : "Select an address to copy").Enabled = false;
            foreach (var entry in addresses)
            {
                string ip = entry.Value;
                menu.Items.Add(entry.Key + " · " + ip, null, delegate
                {
                    try
                    {
                        Clipboard.SetText(ip);
                        phoneReceiverStatus.Text = "Copied " + ip + " for OSC Stats Connect.";
                    }
                    catch (System.Runtime.InteropServices.ExternalException) { phoneReceiverStatus.Text = "Clipboard unavailable. Enter " + ip + " on your phone."; }
                });
            }
            menu.Closed += delegate { menu.Dispose(); };
            menu.Show(anchor, new Point(0, anchor.Height));
        }

        void InstallSelectedSetup()
        {
            if (updating || exiting) return;
            Form owner = optionsPopup ?? this;
            using (var picker = new OpenFileDialog
            {
                Title = "Choose an OSC Stats Setup .exe or OSC Stats .zip",
                Filter = "OSC Stats Setup or zip (*.exe;*.zip)|*.exe;*.zip|Setup executable (*.exe)|*.exe|Release zip (*.zip)|*.zip",
                CheckFileExists = true, DereferenceLinks = true
            })
            {
                if (picker.ShowDialog(owner) != DialogResult.OK) return;
                try
                {
                    Version version = AppMaintenance.SetupVersion(picker.FileName);
                    string message = AppMaintenance.IsZip(picker.FileName)
                        ? "Install OSC Stats " + version.ToString(3) + "?\n\nOSC Stats will close, replace its files with the ones in the zip you picked " +
                          "(your settings, bindings and shortcuts are kept), then start again."
                        : "Install OSC Stats " + version.ToString(3) + "?\n\nOSC Stats will close and uninstall this copy (your settings are kept), " +
                          "then open the setup you picked so you can install it like normal.";
                    if (PromptDialog.Ask(owner, "Install selected version", message, "Cancel", "Install") != 1) return;
                    if (!SaveNow()) throw new IOException("Could not save settings. " + lastSaveError);
                    AppMaintenance.StartSetup(picker.FileName, version);
                }
                catch (Exception e)
                {
                    PromptDialog.Ask(owner, "Setup could not start", e.Message, "OK");
                    return;
                }
            }
            updating = true;
            if (optionsPopup != null) optionsPopup.Close();
            QuitApp();
        }

        void MaintainApp(MaintenanceAction action, bool confirmed)
        {
            if (updating || exiting) return;
            UninstallExtras extras = UninstallExtras.None;
            if (action == MaintenanceAction.Uninstall)
            {
                bool[] chosen;
                if (PromptDialog.AskWithOptions(this, "Uninstall OSC Stats", AppMaintenance.Description(action),
                    new[] {
                        "Delete everything: the OSC Stats folder, settings, configs and logs",
                        "Uninstall the SteamVR drivers OSC Stats installed",
                        "Uninstall LibreHardwareMonitor and what OSC Stats set up for it (its startup task and settings)"
                    }, new bool[3], out chosen, "Cancel", "Uninstall") != 1) return;
                if (chosen.Length > 0 && chosen[0]) extras |= UninstallExtras.Everything;
                if (chosen.Length > 1 && chosen[1]) extras |= UninstallExtras.Drivers;
                if (chosen.Length > 2 && chosen[2]) extras |= UninstallExtras.HardwareMonitor;
            }
            else if (!confirmed && PromptDialog.Ask(this, action + " OSC Stats", AppMaintenance.Description(action),
                "Cancel", action.ToString()) != 1) return;
            if (updating || exiting) return;
            if (!SaveNow())
            {
                PromptDialog.Ask(optionsPopup ?? this, "Could not save settings", lastSaveError, "OK");
                return;
            }
            try { AppMaintenance.Start(action, extras); }
            catch (Exception e) { PromptDialog.Ask(this, action + " could not start", e.Message, "OK"); return; }
            updating = true;
            QuitApp();
        }

        void OpenLogsFolder()
        {
            try
            {
                Directory.CreateDirectory(log.DirectoryPath);
                using (Process.Start(new ProcessStartInfo(log.DirectoryPath) { UseShellExecute = true, Verb = "open" })) { }
            }
            catch (Exception e) { PromptDialog.Ask(this, "Couldn't open logs folder", e.Message, "OK"); }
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

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitleBar(this); RegisterHotkeys(); }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        // Windows' dark title bar to match a dark theme (attribute 20 on Windows 10 20H1+ and 11, 19 on older 10)
        internal static void DarkTitleBar(Form form)
        {
            if (Theme.Bg.GetBrightness() >= 0.5f) return;
            int on = 1;
            try { if (DwmSetWindowAttribute(form.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(form.Handle, 19, ref on, 4); } catch { }
        }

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
            if (a == "chatbox") SetChatboxPreference(!store.GetBool("chatboxEnabled", true));
            else if (a == "overlay") SetBooleanPreference("overlay.startVisible", !store.GetBool("overlay.startVisible", true));
            else if (a == "pause") engine.TogglePauseForChat();
            else if (a == "move") CycleOverlayPreference();
            else if (a == "presence") TogglePresence();
            else if (a.StartsWith("module:"))
            {
                string mid = a.Substring(7);
                ToggleCards(delegate (Dictionary<string, object> m) { return S(m, "id", "") == mid; });
            }
        }

        void SetChatboxPreference(bool enabled)
        {
            engine.ChatboxOn = enabled;
            SetBooleanPreference("chatboxEnabled", enabled);
        }

        void SetBooleanPreference(string path, bool value)
        {
            if (store.Get(path) is bool && store.GetBool(path, false) == value) return;
            store.Set(path, value);
            ToggleSwitch control;
            if (boolSwitches.TryGetValue(path, out control)) control.SetSilently(value);
            ScheduleSave();
        }

        void CycleOverlayPreference()
        {
            int index = Array.IndexOf(AttachKeys, store.GetStr("overlay.attachTo", "hmd"));
            overlayAttachment.SelectedIndex = (index + 1) % AttachKeys.Length;
        }

        void ApplyRuntimePreference(string request)
        {
            int separator = request.LastIndexOf(':');
            if (separator <= "preference:".Length) return;
            string path = request.Substring("preference:".Length, separator - "preference:".Length);
            string value = request.Substring(separator + 1);
            if (path == "overlay.attachTo")
            {
                int index = Array.IndexOf(AttachKeys, value);
                if (index >= 0) overlayAttachment.SelectedIndex = index;
            }
            else if ((value == "0" || value == "1") &&
                (path == "chatboxEnabled" || path == "overlay.startVisible" || path == "battery.overlay"))
                SetBooleanPreference(path, value == "1");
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
            if (!SaveNow())
            {
                PromptDialog.Ask(optionsPopup ?? this, "Could not save settings", lastSaveError, "OK");
                return;
            }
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
            if (!SaveNow())
            {
                PromptDialog.Ask(this, "Could not save settings", lastSaveError, "OK");
                return;
            }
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
        Label batteryState, trackerPowerState;

        void BuildDevicesPage(FlowLayoutPanel page)
        {
            SettingsSection d = new SettingsSection("SteamVR devices",
                "Rename devices, turn off supported hardware, or choose what appears on the battery overlay.");
            trackerPowerState = Ui.Label("", Theme.Small, Theme.Muted);
            trackerPowerState.Height = Theme.S(20);
            d.Wide(trackerPowerState);
            deviceView = d.Wide(new DeviceListView());
            deviceView.PowerOff = delegate (VrDevice v) { engine.RequestTrackerPowerOff(v.Serial); };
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
        Label spaceStatus, floorStatus, standingHeightStatus;
        ValueSlider floorOffset, calibratedHeight;
        FlatButton manualFloor, autoFloor;
        ValueSlider dragSens, gravSlider, bedHeight;

        // ------------------------------------------------------------ Body Tracking page: camera full-body tracking
        Label camStatus, camCalStatus, camDownloadStatus;
        Control camSkeleton;
        FlatButton camDownload;

        // the live camera picture with the body's skeleton drawn over it
        class SkeletonView : Control
        {
            public Func<CameraTracking> Source; public Func<bool> Knees;
            public SkeletonView()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                BackColor = Theme.Input;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(BackColor);
                CameraTracking c = Source != null ? Source() : null;
                if (c == null) return;
                float[] sk = c.Skeleton; Bitmap pv = c.Preview;
                RectangleF r = new RectangleF(0, 0, Width, Height);
                if (pv == null && sk == null)
                {
                    TextRenderer.DrawText(e.Graphics, "The camera picture and your skeleton show here while body tracking is on.", Theme.Small, Rectangle.Round(r), Theme.Muted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                    return;
                }
                CameraTracking.DrawSkeleton(e.Graphics, r, sk, pv, Theme.Accent, Theme.Text, Color.FromArgb(251, 191, 36), BackColor, Knees != null && Knees());
            }
        }

        void BuildCameraPage(FlowLayoutPanel page)
        {
            SettingsSection a = new SettingsSection("Camera full-body tracking",
                "A webcam watches your whole body and sends hip, feet and knee trackers to VRChat (VRChat's own OSC trackers: no SteamVR driver needed). Uses Google's BlazePose model, run by Windows on your graphics card. Stand back so your whole body is in view, with one person in the picture.");
            camDownload = new FlatButton(CameraTracking.ModelInstalled ? "Model installed ✓" : "Download pose model (12.8 MB)", !CameraTracking.ModelInstalled);
            camDownload.Enabled = !CameraTracking.ModelInstalled;
            camDownload.Click += delegate
            {
                camDownload.Enabled = false;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate { engine.Camera.DownloadModel(); });
            };
            a.Row("Pose model", "Google's BlazePose (full), converted to ONNX, Apache-2.0; checked after download. Saved in %LOCALAPPDATA%\\OSC Stats\\models", camDownload);
            camDownloadStatus = Ui.Label("", Theme.Small, Theme.Muted); a.Wide(camDownloadStatus);
            BoolSetting(a, "Body tracking", "Turns the camera on and starts following your body (also on the VR panel)", "tracking.camera.enabled", false);
            ComboBox cam = Ui.Combo(new string[0], 0); cam.Width = Theme.S(330);
            bool camFilling = false;
            Action fillCams = delegate
            {
                camFilling = true;
                try
                {
                    string want = store.GetStr("tracking.camera.device", "");
                    cam.Items.Clear(); cam.Items.Add("First camera found");
                    int sel = 0;
                    foreach (var c in CameraTracking.Cameras()) { cam.Items.Add(c.Value); if (c.Value == want) sel = cam.Items.Count - 1; }
                    cam.SelectedIndex = sel;
                }
                finally { camFilling = false; }
            };
            fillCams();
            cam.DropDown += delegate { fillCams(); };
            cam.SelectedIndexChanged += delegate { if (camFilling) return; store.Set("tracking.camera.device", cam.SelectedIndex <= 0 ? "" : (string)cam.SelectedItem); ScheduleSave(); };
            a.Row("Camera", "Put it about 2–3 m in front of you, around waist height", cam);
            camStatus = Ui.Label("", Theme.Body, Theme.Accent); camStatus.MaximumSize = new Size(Theme.S(760), 0); a.Wide(camStatus);
            page.Controls.Add(a.Finish());

            SettingsSection v = new SettingsSection("What the camera sees", "Your skeleton over the camera picture. The big yellow dots are the trackers sent to VRChat.");
            camSkeleton = new SkeletonView { Source = () => engine.Camera, Knees = () => store.GetBool("tracking.camera.knees", true), Height = Theme.S(360) };
            v.Wide(camSkeleton);
            Timer skTimer = new Timer { Interval = 66 };
            skTimer.Tick += delegate { if (camSkeleton.Visible && camSkeleton.FindForm() != null && WindowState != FormWindowState.Minimized) camSkeleton.Invalidate(); };
            skTimer.Start();
            page.Controls.Add(v.Finish());

            SettingsSection c2 = new SettingsSection("Calibration and trackers",
                "Calibrate once per camera position: face the camera in a T-pose with your headset on. It learns which way the camera points and your size, so the trackers line up with your headset.");
            FlatButton cal = new FlatButton("Calibrate (5 s, T-pose)", true);
            cal.Click += delegate { engine.Camera.RequestCalibrate(); };
            c2.Row("Calibrate", "Click, then stand in a T-pose facing the camera until it finishes", cal);
            camCalStatus = Ui.Label("", Theme.Small, Theme.Muted); c2.Wide(camCalStatus);
            BoolSetting(c2, "Send trackers to VRChat", "Off = only show the skeleton", "tracking.camera.sendToVrchat", true);
            BoolSetting(c2, "Knee trackers", "Hip and feet, plus both knees (5 trackers)", "tracking.camera.knees", true);
            ValueSlider sm = new ValueSlider(0, 95, 1, 0, store.GetNum("tracking.camera.smoothing", 50));
            sm.ValueChanged += delegate { store.Set("tracking.camera.smoothing", Math.Round(sm.Value)); ScheduleSave(); };
            c2.Row("Smoothing", "Higher = steadier but slower trackers (50 = default)", sm);
            c2.Text("In VRChat: turn OSC on, then in the Quick Menu → Settings → Tracking, use OSC trackers and calibrate full-body (T-pose) as usual.");
            page.Controls.Add(c2.Finish());
        }

        void RefreshCamera()
        {
            if (camStatus == null) return;
            CameraTracking c = engine.Camera;
            Action<Label, string> set = (l, t) => { if (l.Text != t) { l.Text = t; l.Size = l.PreferredSize; } };
            set(camStatus, c.Status);
            set(camCalStatus, c.CalibrationStatus);
            set(camDownloadStatus, c.DownloadStatus);
            if (CameraTracking.ModelInstalled && camDownload.Enabled == false && camDownload.Text != "Model installed ✓") camDownload.Text = "Model installed ✓";
            if (!CameraTracking.ModelInstalled && !camDownload.Enabled && c.DownloadStatus.StartsWith("Download") && !c.DownloadStatus.StartsWith("Downloading")) camDownload.Enabled = true;
            // a finished calibration: save it
            if (!double.IsNaN(c.CalYaw))
            {
                store.Set("tracking.camera.yaw", Math.Round(c.CalYaw, 2)); store.Set("tracking.camera.scale", Math.Round(c.CalScale, 3));
                store.Set("tracking.camera.calibrated", true);
                c.CalYaw = double.NaN; c.CalScale = double.NaN;
                ScheduleSave();
            }
        }

        void BuildPlayspacePage(FlowLayoutPanel page)
        {
            SettingsSection d = new SettingsSection("Space drag",
                "Press and hold your Space Drag button to pull the world with that hand. Release it to stop. Set your button under SteamVR keybinds.");
            spaceStatus = Ui.Label("", Theme.Body, Theme.Accent);
            spaceStatus.MaximumSize = new Size(Theme.S(640), 0);
            d.Wide(spaceStatus);
            BoolSetting(d, "Space drag", "Turns the drag buttons on", "playspace.drag", true);
            dragSens = new ValueSlider(Config.MinDragSensitivity, Config.MaxDragSensitivity, Config.DragSensitivityStep,
                2, store.GetNum("playspace.dragSensitivity", 1.0));
            dragSens.ValueChanged += delegate { store.Set("playspace.dragSensitivity", Math.Round(dragSens.Value, 2)); ScheduleSave(); };
            d.Row("Drag sensitivity", "1 = the world moves exactly with your hand; up to 20 = twenty times as far", dragSens);
            playspaceController = ControllerCombo("playspace.controller");
            d.Row("Controller", "For Space Drag and floor calibration. Auto detect uses whichever hand you press with; pick a controller or type to use only that one, even from another tracking system", playspaceController);
            FlatButton reset = new FlatButton("Reset space", true);
            reset.Click += delegate { engine.Space.RequestReset(); };
            d.Row("Reset", "Back to your real space (also a SteamVR keybind: “Playspace: reset the space”)", reset);
            FlatButton recenter = new FlatButton("Recenter playspace", false);
            recenter.Click += delegate { engine.Space.RequestRecenter(); };
            d.Row("Recenter", "Moves the saved playspace so where you're standing becomes its center", recenter);
            FlatButton goCenter = new FlatButton("Go to center", false);
            goCenter.Click += delegate { engine.Space.RequestGoToCenter(); };
            d.Row("Go to center", "Moves you to the center of your playspace, like a drag. Reset undoes it", goCenter);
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
            Panel modes = new Panel { Size = new Size(Theme.S(154), Theme.S(30)) };
            manualFloor = new FlatButton("Manual", false) { Width = Theme.S(74) };
            autoFloor = new FlatButton("Auto", false) { Width = Theme.S(74), Left = Theme.S(80) };
            manualFloor.Click += delegate { SetFloorMode(false); };
            autoFloor.Click += delegate { SetFloorMode(true); };
            modes.Controls.AddRange(new Control[] { manualFloor, autoFloor });
            f.Row("Floor height mode", "Auto uses the captured floor without a manual offset.", modes);
            floorOffset = new ValueSlider(-2, 2, 0.01, 2, -store.GetNum("playspace.height", 0)) { Width = Theme.S(260) };
            floorOffset.AccessibleName = "Floor height offset in meters";
            floorOffset.ValueChanged += delegate { SetFloorOffset(floorOffset.Value); };
            f.Row("Floor height offset", "Manual only · 0.01 m steps", floorOffset);
            RefreshFloorControls();
            FlatButton fix = new FlatButton("Fix floor", false);
            fix.Click += delegate { BeginFloorCalibration(false); };
            f.Row("Fix floor", "Capture the floor only.", fix);
            BoolSetting(f, "Restore floor on SteamVR start", "Your last Fix floor is saved and put back when SteamVR starts or resets the floor (like a headset re-detecting it). Room Setup clears it.", "playspace.restoreFloor", true);
            BoolSetting(f, "Use both controllers for the floor", "Place both flat and still. Two-controller tracking may be slightly inaccurate.", "playspace.floorUseBothControllers", false);
            FlatButton hcal = new FlatButton("Calibrate height", false);
            hcal.Click += delegate { BeginFloorCalibration(true); };
            f.Row("Height calibration", "Capture the floor, then stand upright for 3 seconds.", hcal);
            double savedHeight = store.GetNum("playspace.calibratedHeightCentimeters", -1) / 100;
            calibratedHeight = new ValueSlider(0.50, 2.50, 0.01, 2, savedHeight >= 0.50 ? savedHeight : 1.60);
            calibratedHeight.ValueChanged += delegate { SetStandingHeight(calibratedHeight.Value); };
            f.Row("Calibrated standing height", "Meters", calibratedHeight);
            standingHeightStatus = f.Text(savedHeight < 0.50 ? "Standing height hasn’t been measured." : " ");
            FlatButton floorHelp = new FlatButton("?", false); floorHelp.Width = Theme.S(36);
            floorHelp.Click += delegate
            {
                PromptDialog.Ask(this, "How floor calibration works",
                    "Click Fix Floor, then wait for the 2-second countdown.\n\nFor two-controller capture, place both controllers flat and still on the floor. Two-controller tracking may be slightly inaccurate. For single-controller capture, place the controller with the calibration binding on the floor and click its trigger.\n\nManual mode lets you adjust the floor offset in 0.01 m steps. Auto uses the captured floor. To measure standing height, choose Calibrate Height and stand upright for 3 seconds after the floor is captured.", "Got it");
            };
            f.Row("How to use", "Floor and height calibration instructions", floorHelp);
            floorStatus = Ui.Label("", Theme.Body, Theme.Text);
            floorStatus.AutoSize = false;
            floorStatus.Height = Theme.S(48);
            f.Wide(floorStatus);
            BoolSetting(f, "Hide the boundary", "Turns SteamVR's boundary (chaperone) walls off; turning this off brings them back", "playspace.hideBoundary", false);
            BoolSetting(f, "Mark the center of the playspace", "A ring on the floor at the real middle of your room", "playspace.markCenter", false);
            page.Controls.Add(f.Finish());
        }

        // ---- Drag / floor controller choices (ControllerCatalog ids; "" = auto detect)
        ComboBox playspaceController;
        readonly Dictionary<ComboBox, List<string>> controllerIds = new Dictionary<ComboBox, List<string>>();
        KeyValuePair<string, string>[] shownControllers;
        bool fillingControllers;

        ComboBox ControllerCombo(string path)
        {
            ComboBox c = Ui.Combo(new string[0], 0);
            c.Width = Theme.S(330);
            c.DropDownWidth = Theme.S(420);
            c.Tag = path;
            controllerIds[c] = new List<string>();
            c.SelectedIndexChanged += delegate
            {
                if (fillingControllers || c.SelectedIndex < 0 || c.SelectedIndex >= controllerIds[c].Count) return;
                store.Set(path, controllerIds[c][c.SelectedIndex]);
                ScheduleSave();
            };
            FillControllerCombo(c);
            return c;
        }

        void FillControllerCombo(ComboBox c)
        {
            string path = (string)c.Tag, saved = store.GetStr(path, store.GetStr("playspace.floorController", store.GetStr("playspace.dragController", "")));
            var items = new List<KeyValuePair<string, string>>(ControllerCatalog.Items);
            if (!items.Exists(i => i.Key == saved)) items.Add(new KeyValuePair<string, string>(saved, ControllerCatalog.Label(saved)));
            fillingControllers = true;
            try
            {
                c.BeginUpdate();
                c.Items.Clear(); controllerIds[c].Clear();
                foreach (KeyValuePair<string, string> i in items) { c.Items.Add(i.Value); controllerIds[c].Add(i.Key); }
                c.SelectedIndex = controllerIds[c].IndexOf(saved);
                c.EndUpdate();
            }
            finally { fillingControllers = false; }
        }

        void FillControllerCombos(bool force)
        {
            if (playspaceController == null) return;
            KeyValuePair<string, string>[] now = ControllerCatalog.Items;
            if (!force && ReferenceEquals(now, shownControllers)) return;
            shownControllers = now;
            if (!playspaceController.DroppedDown) FillControllerCombo(playspaceController);
        }

        void SetFloorMode(bool auto)
        {
            if (engine.Space.FloorCalibrationActive) return;
            store.Set("playspace.autoHeightCalibration", auto);
            RefreshFloorControls();
            ScheduleSave();
        }

        void SetFloorOffset(double meters)
        {
            if (engine.Space.FloorCalibrationActive || store.GetBool("playspace.autoHeightCalibration", false))
            {
                RefreshFloorControls();
                return;
            }
            double height = Math.Max(-2, Math.Min(2, Math.Round(-meters, 2)));
            store.Set("playspace.height", height);
            RefreshFloorControls();
            ScheduleSave();
        }

        void RefreshFloorControls()
        {
            bool auto = store.GetBool("playspace.autoHeightCalibration", false);
            manualFloor.Primary = !auto; autoFloor.Primary = auto;
            manualFloor.Invalidate(); autoFloor.Invalidate();
            floorOffset.SetSilently(auto ? 0 : -store.GetNum("playspace.height", 0));
            manualFloor.Enabled = autoFloor.Enabled = !engine.Space.FloorCalibrationActive;
            floorOffset.Enabled = !auto && manualFloor.Enabled;
        }

        void SetStandingHeight(double meters)
        {
            int centimeters = (int)Math.Round(Math.Max(0.50, Math.Min(2.50, meters)) * 100);
            if (!engine.Space.SetStandingHeight(centimeters)) return;
            store.Set("playspace.calibratedHeightCentimeters", centimeters);
            ScheduleSave();
        }

        void BeginFloorCalibration(bool measureHeight)
        {
            engine.Space.RequestFloorCalibration(measureHeight,
                store.GetBool("playspace.floorUseBothControllers", false));
            RefreshFloorControls();
        }

        void RefreshPlayspace()
        {
            if (spaceStatus == null) return;
            FillControllerCombos(false);
            string s = !engine.VrConnected ? "SteamVR isn't running" : engine.Space.Status;
            if (spaceStatus.Text != s) { spaceStatus.Text = s; spaceStatus.Size = spaceStatus.PreferredSize; }
            string fs = engine.Space.FixFloorStatus;
            if (floorStatus.Text != fs) floorStatus.Text = fs;
            bool canAdjust = !engine.Space.FloorCalibrationActive;
            manualFloor.Enabled = autoFloor.Enabled = calibratedHeight.Enabled = canAdjust;
            floorOffset.Enabled = canAdjust && !store.GetBool("playspace.autoHeightCalibration", false);
            int centimeters = engine.Space.CalibratedHeightCentimeters;
            if (centimeters >= 50 && calibratedHeight.Value != centimeters / 100.0)
                calibratedHeight.SetSilently(centimeters / 100.0);
            standingHeightStatus.Text = centimeters < 50 ? "Standing height hasn’t been measured." : " ";
            Playspace.FloorSave fsave = engine.Space.TakeFloorSave();   // a floor fix happened (or Room Setup cleared it): save it
            if (fsave != null)
            {
                store.Set("playspace.savedFloorHeight", double.IsNaN(fsave.Meters) ? null : (object)Math.Round(fsave.Meters, 4));
                store.Set("playspace.savedFloor", null); store.Set("playspace.savedFloorPose", null);   // the old relative save (wrong after a tracking reset)
                ScheduleSave();
            }
            double mb = engine.Space.MeasuredBed;   // a bed measurement finished: save it
            if (!double.IsNaN(mb))
            {
                engine.Space.MeasuredBed = double.NaN;
                store.Set("playspace.bedHeight", mb); if (bedHeight != null) bedHeight.SetSilently(mb);
                ScheduleSave();
            }
        }

        // ------------------------------------------------------------ VRChat page: crash relaunch, avatar height, invites
        Label vrcRelaunchStatus, vrcAvatarLabel, vrcAccountStatus, vrcInviteStatus, vrcReplyStatus, vrcHeightStatus, vrcFaceStatus, vrcAutomationStatus;
        ValueSlider vrcHeightSlider, vrcIdleDelay, vrcWakeDelay;
        ToggleSwitch vrcIrlHeight;
        FlatButton vrcApplyHeight;
        ValueSlider sleepVrResolution;
        TextBox vrcSleepStatusText;
        Label sleepVrResolutionValue;
        ComboBox vrcSleepColor;
        TextBox vrcExitAvatarField;
        ComboBox savedVrcAccounts;
        KeyValuePair<string, string>[] displayedAccounts = new KeyValuePair<string, string>[0];
        Action refreshWhitelist;
        string shownWhitelistAccount;
        int accountOperation;
        ListBox instancePlayerList;
        Label instanceName, instanceAvatar, instanceFeedback;
        TextBox instanceAbout, instanceSearch;
        readonly PlayerActionConfirmation instanceConfirmation = new PlayerActionConfirmation();
        InstanceInfo displayedRosterRoom;
        string displayedRosterAccount, displayedRosterQuery;
        InstancePlayer[] visibleRoster;
        FlatButton instanceFriend, instanceWhitelist, instanceModerate;
        ComboBox instanceModeration;
        InstancePlayer[] displayedRoster;
        string displayedRosterPlayer;
        bool loadingRoster;

        void RunAccountAction(Action action)
        {
            if (System.Threading.Interlocked.CompareExchange(ref accountOperation, 1, 0) != 0) return;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try { action(); }
                catch (Exception e) { engine.Vrc.Api.Status = "VRChat account operation failed: " + e.Message; }
                finally { System.Threading.Interlocked.Exchange(ref accountOperation, 0); }
            });
        }

        string SelectedVrcAccount()
        {
            int index = savedVrcAccounts.SelectedIndex;
            return index >= 0 && index < displayedAccounts.Length ? displayedAccounts[index].Key : null;
        }

        ToggleSwitch manualSleep;
        Label avatarSwitchFeedback;

        void BuildManualSleep(FlowLayoutPanel page)
        {
            var controls = new SettingsSection("Sleep mode", null);
            manualSleep = new ToggleSwitch { Enabled = false };
            manualSleep.CheckedChanged += delegate { engine.SetManualSleep(manualSleep.Checked); };
            controls.Row("Sleep mode now", "Start or end sleep manually while VRChat is running", manualSleep);
            page.Controls.Add(controls.Finish());
        }

        void BuildVrchatAutomation(FlowLayoutPanel page)
        {
            var sleep = new SettingsSection("Sleep detection", "After the headset stays still, a silent prompt asks if you are sleeping. Sleep Mode starts after 15 seconds without an answer.");
            BoolSetting(sleep, "Detect sleep", null, "vrchat.sleep.enabled", false);
            double legacyIdle = Math.Max(15, Math.Min(60, store.GetNum("vrchat.sleep.idleMinutes", 30)));
            var idle = new ValueSlider(Config.MinVrcIdleSeconds, Config.MaxVrcIdleSeconds, Config.VrcIdleStepSeconds, 0,
                Config.VrcIdleSeconds(store.GetNum("vrchat.sleep.idleSeconds", legacyIdle * 60)));
            var wake = new ValueSlider(5, 120, 1, 0, store.GetNum("vrchat.sleep.wakeSeconds", 30));
            vrcIdleDelay = idle; vrcWakeDelay = wake;
            idle.ValueChanged += delegate { store.Set("vrchat.sleep.idleSeconds", idle.Value); ScheduleSave(); };
            wake.ValueChanged += delegate { store.Set("vrchat.sleep.wakeSeconds", wake.Value); ScheduleSave(); };
            sleep.Row("Show prompt after", "Seconds without headset motion", idle);
            sleep.Row("Wake after", "Seconds of sustained headset motion", wake);
            BoolSetting(sleep, "Change VRChat status while asleep", "Requires VRChat sign-in below", "vrchat.sleep.autoStatus", false);
            var status = Ui.Combo(VrcSleepMonitor.StatusNames, VrcSleepMonitor.StatusIndex(store.GetStr("vrchat.sleep.status", "ask me")));
            vrcSleepColor = status;
            status.SelectedIndexChanged += delegate
            {
                if (status.SelectedIndex < 0) return;
                store.Set("vrchat.sleep.status", VrcSleepMonitor.StatusKeys[status.SelectedIndex]); ScheduleSave();
            };
            sleep.Row("Sleep status", null, status);
            vrcSleepStatusText = TextSetting(sleep, "Sleep status message", "Leave blank to keep your current message", "vrchat.sleep.text", "", 260);
            vrcSleepStatusText.MaxLength = VrcSleepMonitor.StatusMessageLimit;
            BoolSetting(sleep, "Mute microphone while asleep", "Mutes the default Windows communications microphone", "vrchat.sleep.muteMic", false);
            BoolSetting(sleep, "Change SteamVR resolution while asleep", "Restores the previous SteamVR resolution when you wake", "vrchat.sleep.changeResolution", false);
            sleepVrResolution = new ValueSlider(Config.MinSleepResolution, Config.MaxSleepResolution, 1, 0,
                Config.SleepResolutionPercent(store.GetNum("vrchat.sleep.resolutionPercent", Config.DefaultSleepResolution)));
            sleepVrResolution.AccessibleName = "Sleep resolution percentage";
            sleepVrResolution.ValueChanged += delegate { store.Set("vrchat.sleep.resolutionPercent", sleepVrResolution.Value); ScheduleSave(); };
            sleep.Row("Sleep resolution (%)", null, sleepVrResolution);
            sleepVrResolutionValue = sleep.Text("Current SteamVR resolution · Unavailable");
            vrcAutomationStatus = sleep.Text("");
            page.Controls.Add(sleep.Finish());

            var replies = new SettingsSection("Replies while asleep",
                "While Sleep Mode is on, OSC Stats answers invites and invite requests with your own messages. Requires VRChat sign-in. People on your auto invite whitelist still get invited.");
            Label replyStatus = Ui.Label("", Theme.Small, Theme.Muted);
            Action<string, string, Func<int, string, string>, TextBox> saveTo = (slotPath, kind, save, box) =>
            {
                string text = box.Text.Trim(); int slot = (int)store.GetNum(slotPath, 11);
                if (text.Length == 0) { replyStatus.Text = "Type a message first"; return; }
                replyStatus.Text = "Saving…";
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    string err = save(slot, text);
                    BeginInvoke((Action)delegate
                    {
                        replyStatus.Text = err == null ? "Saved your " + kind + " to slot " + slot : "Not saved: " + err + " (VRChat allows a change once an hour)";
                        replyStatus.Size = replyStatus.PreferredSize;
                    });
                });
            };
            BoolSetting(replies, "Reply to invites while asleep", "Instead of the Join or Decline prompt", "vrchat.sleep.replyInvites", false);
            TextBox inviteReply = TextSetting(replies, "Invite reply", "e.g. “Sleeping right now, catch you tomorrow!”", "vrchat.sleep.inviteReply", "", 320);
            NumSetting(replies, "Invite reply slot", "Which of your 12 VRChat invite reply slots it's saved in (0–11)", "vrchat.sleep.inviteReplySlot", 11, 0, 11, 1, 0);
            var saveInvite = new FlatButton("Save invite reply to VRChat", false);
            saveInvite.Click += delegate { saveTo("vrchat.sleep.inviteReplySlot", "invite reply", engine.Vrc.Api.SaveInviteReplyMessage, inviteReply); };
            replies.Row("", "Needed once after changing the message", saveInvite);
            BoolSetting(replies, "Reply to invite requests while asleep", "Instead of the prompt or your normal reply", "vrchat.sleep.replyRequests", false);
            TextBox requestReply = TextSetting(replies, "Invite request reply", "e.g. “I'm asleep, ask me again later!”", "vrchat.sleep.requestReply", "", 320);
            NumSetting(replies, "Request reply slot", "Which of your 12 VRChat “request invite” reply slots it's saved in (0–11)", "vrchat.sleep.requestReplySlot", 11, 0, 11, 1, 0);
            var saveRequest = new FlatButton("Save request reply to VRChat", false);
            saveRequest.Click += delegate { saveTo("vrchat.sleep.requestReplySlot", "invite request reply", engine.Vrc.Api.SaveReplyMessage, requestReply); };
            replies.Row("", "Needed once after changing the message. Use a different slot from Auto invite's reply message.", saveRequest);
            replies.Wide(replyStatus);
            page.Controls.Add(replies.Finish());

            var avatar = new SettingsSection("Exit avatar", "Select an avatar when leaving an instance or closing VRChat. Requires VRChat sign-in.");
            BoolSetting(avatar, "Switch avatar on exit", null, "vrchat.autoAvatar", false);
            var id = TextSetting(avatar, "Avatar ID", "Starts with avtr_", "vrchat.exitAvatar", "", 270);
            vrcExitAvatarField = id;
            var useCurrent = new FlatButton("Use current avatar", false);
            var avatarStatus = avatar.Text("");
            avatarSwitchFeedback = avatar.Text("");
            useCurrent.Click += delegate
            {
                string current = engine.Vrc.CurrentAvatar();
                if (!VrcFeatures.IsAvatarId(current)) { avatarStatus.Text = "Current avatar ID is unavailable."; return; }
                id.Text = current;
                avatarStatus.Text = "Current avatar saved.";
            };
            avatar.Row("Capture current avatar", null, useCurrent);
            page.Controls.Add(avatar.Finish());
        }

        void BuildInstancePlayers(FlowLayoutPanel page)
        {
            var section = new SettingsSection("Instance players", "Open in VR with the Instance player list action in SteamVR Controller Bindings.");
            instanceName = section.Text("Join a VRChat lobby to see its players.");
            instanceSearch = Ui.TextBox("");
            instanceSearch.MaxLength = 80;
            instanceSearch.HandleCreated += delegate { SendMessage(instanceSearch.Handle, 0x1501, IntPtr.Zero, "Search players"); };
            instanceSearch.TextChanged += delegate { instanceConfirmation.Clear(); RefreshInstancePlayers(); };
            section.Wide(instanceSearch);
            instancePlayerList = new ListBox { Height = Theme.S(164), Font = Theme.Body, BackColor = Theme.Input, ForeColor = Theme.Text };
            instancePlayerList.SelectedIndexChanged += delegate
            {
                var player = instancePlayerList.SelectedItem as InstancePlayer;
                if (loadingRoster) return;
                instanceConfirmation.Clear();
                engine.SelectRosterPlayer(player == null ? null : player.Id);
                RefreshInstancePlayers();
            };
            section.Wide(instancePlayerList);
            instanceAvatar = section.Text("");
            instanceAbout = Ui.TextBox("");
            instanceAbout.Multiline = instanceAbout.ReadOnly = true;
            instanceAbout.ScrollBars = ScrollBars.Vertical;
            instanceAbout.Height = Theme.S(98);
            section.Row("About", null, Ui.Label("", Theme.Small, Theme.Muted));
            section.Wide(instanceAbout);
            instanceWhitelist = new FlatButton("Toggle auto-accept", false);
            instanceWhitelist.Width = Theme.S(200);
            instanceWhitelist.Click += delegate
            {
                var player = instancePlayerList.SelectedItem as InstancePlayer;
                string account = engine.Vrc.Api.UserId;
                if (player != null && account != null)
                    DashTracking("vrc:roster:whitelist:" + account + ":" + Uri.EscapeDataString(player.Id + "|" + player.Name));
            };
            section.Row("Auto-accept list", "Uses the active account’s auto-invite list", instanceWhitelist);
            instanceFriend = new FlatButton("Send friend request", false);
            instanceFriend.Width = Theme.S(200);
            EventHandler clickFriend = delegate
            {
                InstanceProfile profile = engine.RosterProfile;
                var player = instancePlayerList.SelectedItem as InstancePlayer;
                if (profile != null && player != null && profile.Id == player.Id)
                    ConfirmInstanceAction(player, profile.Friend ? "unfriend" : "friend");
            };
            instanceFriend.Click += clickFriend;
            instanceFriend.DoubleClick += clickFriend;
            section.Row("Friends", null, instanceFriend);
            instanceModeration = Ui.Combo(VrDashboard.PlayerActionLabels, 0);
            section.Row("Player moderation", null, instanceModeration);
            instanceModerate = new FlatButton("Apply action", false) { Width = Theme.S(200) };
            instanceModeration.SelectedIndexChanged += delegate { instanceConfirmation.Clear(); RefreshInstancePlayers(); };
            EventHandler clickModeration = delegate
            {
                var player = instancePlayerList.SelectedItem as InstancePlayer;
                int index = instanceModeration.SelectedIndex;
                if (player != null && index >= 0) ConfirmInstanceAction(player, VrDashboard.PlayerActions[index]);
            };
            instanceModerate.Click += clickModeration;
            instanceModerate.DoubleClick += clickModeration;
            section.Row("Moderate selected player", null, instanceModerate);
            instanceFeedback = section.Text("");
            page.Controls.Add(section.Finish());
        }

        void ConfirmInstanceAction(InstancePlayer player, string action)
        {
            if (displayedRosterRoom != engine.CurrentInstance || displayedRosterAccount != engine.Vrc.Api.UserId ||
                player.Id != engine.RosterPlayerId)
            {
                instanceConfirmation.Clear();
            }
            else if (instanceConfirmation.Click(player.Id + ":" + action))
                engine.ApplyRosterAction(player.Id, action);
            RefreshInstancePlayers();
        }

        void RefreshInstancePlayers()
        {
            engine.DesktopRosterVisible = Visible && instancePlayerList.Visible;
            InstanceInfo room = engine.CurrentInstance;
            string account = engine.Vrc.Api.UserId;
            InstancePlayer[] players = engine.InstanceRoster();
            string selectedId = engine.RosterPlayerId;
            if (displayedRosterRoom != room || displayedRosterAccount != account || displayedRosterPlayer != selectedId)
                instanceConfirmation.Clear();
            displayedRosterRoom = room;
            displayedRosterAccount = account;
            string query = instanceSearch.Text.Trim();
            if (players != displayedRoster || displayedRosterQuery != query)
            {
                bool searchChanged = displayedRosterQuery != query;
                displayedRoster = players;
                displayedRosterQuery = query;
                visibleRoster = query.Length == 0 ? players : Array.FindAll(players, candidate => candidate.Matches(query));
                loadingRoster = true;
                int top = searchChanged ? 0 : instancePlayerList.TopIndex;
                instancePlayerList.BeginUpdate();
                instancePlayerList.Items.Clear();
                instancePlayerList.Items.AddRange(visibleRoster);
                instancePlayerList.SelectedIndex = Array.FindIndex(visibleRoster, p => p.Id == selectedId);
                if (visibleRoster.Length != 0) instancePlayerList.TopIndex = Math.Max(0, Math.Min(top, visibleRoster.Length - 1));
                instancePlayerList.EndUpdate();
                loadingRoster = false;
            }
            else if (selectedId != displayedRosterPlayer)
            {
                loadingRoster = true;
                instancePlayerList.SelectedIndex = Array.FindIndex(visibleRoster, p => p.Id == selectedId);
                loadingRoster = false;
            }
            displayedRosterPlayer = selectedId;
            instanceName.Text = room == null ? "Join a VRChat lobby to see its players." :
                (room.WorldName ?? "Current instance") + " · " + (query.Length == 0 ? players.Length + " players" :
                    visibleRoster.Length + " of " + players.Length + " players");
            var player = instancePlayerList.SelectedItem as InstancePlayer;
            InstanceProfile profile = engine.RosterProfile;
            if (player == null || (profile != null && profile.Id != player.Id)) profile = null;
            instanceAvatar.Text = player == null ? "" : "Avatar · " + (player.Avatar.Length != 0 ? player.Avatar :
                profile != null && profile.AvatarId.Length != 0 ? profile.AvatarId : "Unavailable");
            instanceAbout.Text = profile == null ? "" : profile.About;
            instanceFeedback.Text = player != null && engine.RosterStatus.Length != 0 ? engine.RosterStatus :
                account == null ? "Sign in to VRChat to use player actions." : "Signed in as " + engine.Vrc.Api.DisplayName;
            bool enabled = player != null && account != null && player.Id != account;
            bool listed = enabled && WhitelistEntries(account).Exists(e => EntryMatches(e, player.Id, player.Name));
            bool? friendship = enabled ? engine.RosterFriendship(account, player.Id) : null;
            instanceWhitelist.Enabled = enabled && (listed || friendship == true);
            instanceModerate.Enabled = enabled && !engine.RosterActionBusy;
            instanceFriend.Enabled = instanceModerate.Enabled && profile != null;
            string friendAction = profile != null && profile.Friend ? "unfriend" : "friend";
            instanceFriend.Text = enabled && instanceConfirmation.IsPending(player.Id + ":" + friendAction) ? "Click again to confirm" :
                friendAction == "unfriend" ? "Unfriend" : "Send friend request";
            int moderation = instanceModeration.SelectedIndex;
            instanceModerate.Text = enabled && moderation >= 0 &&
                instanceConfirmation.IsPending(player.Id + ":" + VrDashboard.PlayerActions[moderation]) ? "Click again to confirm" : "Apply action";
            instanceWhitelist.Text = listed ? "Remove from auto-accept" :
                friendship == false ? "Add as a friend first" : enabled && !friendship.HasValue ? "Friendship not verified" : "Add to auto-accept";
        }

        void BuildVrchatPage(FlowLayoutPanel page)
        {
            BuildManualSleep(page);
            BuildInstancePlayers(page);
            // ---- crash relaunch
            SettingsSection rl = new SettingsSection("Crash relaunch",
                "When VRChat crashes (it closes without its normal quit), OSC Stats starts it again in the same instance and prioritizes VR when SteamVR is running. Closing VRChat yourself never relaunches it. At most 3 relaunches in 10 minutes.");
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
                "Your avatar's eye height, as VRChat reports it over OSC. Add the “Avatar height” card on the Stats tab to show it.");
            av.Text("Use IRL height needs your height set up first: run Height calibration on the Playspace tab (stand up straight with your headset on).");
            vrcIrlHeight = BoolSetting(av, "Use IRL height", "Your calibrated height (Playspace) sets the avatar height; the slider is disabled", "vrchat.irlHeight", false);
            FlatButton irlHelp = new FlatButton("?", false); irlHelp.Width = Theme.S(36);
            irlHelp.Click += delegate { PromptDialog.Ask(this, "Use IRL height", "VRChat's height is based on your eye view, so it comes out slightly off from your real height. Use IRL height takes a set amount off your calibrated height to make up for it.", "Got it"); };
            av.Row("About IRL height", "Why it isn't exactly your calibrated height", irlHelp);
            vrcAvatarLabel = Ui.Label("", Theme.Body, Theme.Accent);
            av.Wide(vrcAvatarLabel);
            av.Text("Change your avatar's target eye height through VRChat's native OSC scaling endpoint. A world can still disable or enforce avatar scaling.");
            BoolSetting(av, "Set avatar height", "Also on the VR panel's VRCHAT tab", "vrchat.heightParamOn", false);
            vrcHeightSlider = new ValueSlider(Config.MinVrcHeight, Config.MaxVrcHeight, 0.01, 2, store.GetNum("vrchat.heightValueMeters", 1.6));
            vrcHeightSlider.ValueChanged += delegate { SetVrcHeight(vrcHeightSlider.Value); };
            av.Row("Target eye height", "0.03–10.00 m. Changing this enables height enforcement.", vrcHeightSlider);
            vrcApplyHeight = new FlatButton("Apply avatar height", true);
            vrcApplyHeight.Click += delegate { ApplyVrcHeight(vrcHeightSlider.Value); };
            av.Row("Apply", "Send the current target to VRChat", vrcApplyHeight);
            vrcHeightStatus = Ui.Label("", Theme.Small, Theme.Muted);
            av.Wide(vrcHeightStatus);
            page.Controls.Add(av.Finish());
            BuildVrchatAutomation(page);

            SettingsSection face = new SettingsSection("VRCFaceTracking",
                "Use your hardware module in VRCFaceTracking and enable OSC and a compatible avatar in VRChat.");
            oscQueryControl = BoolSetting(face, "Use OSCQuery", "Gives OSC Stats and VRCFaceTracking separate OSC receive ports", "vrchat.oscQuery", true);
            var launchFace = new FlatButton("Open in Steam", false);
            launchFace.Click += delegate { OpenFaceTracking(VrcFeatures.FaceTrackingSteam); };
            face.Row("VRCFaceTracking", null, launchFace);
            var downloads = new FlatButton("GitHub releases", false);
            downloads.Click += delegate { OpenFaceTracking(VrcFeatures.FaceTrackingDownloads); };
            face.Row("Portable downloads", null, downloads);
            vrcFaceStatus = face.Text("");
            page.Controls.Add(face.Finish());

            // ---- account
            SettingsSection ac = new SettingsSection("VRChat account",
                "Save up to three encrypted login sessions on this PC. Each account has its own auto-invite list.");
            vrcAccountStatus = Ui.Label("", Theme.Body, Theme.Accent);
            ac.Wide(vrcAccountStatus);
            savedVrcAccounts = Ui.Combo(new string[0], -1);
            savedVrcAccounts.Width = Theme.S(260);
            ac.Row("Saved accounts", null, savedVrcAccounts);
            var use = new FlatButton("Use selected account", false);
            use.Click += delegate
            {
                string id = SelectedVrcAccount();
                if (id != null) RunAccountAction(() => engine.Vrc.Api.UseAccount(id));
            };
            ac.Row("Switch account", null, use);
            var remove = new FlatButton("Remove selected account", false);
            remove.Click += delegate
            {
                string id = SelectedVrcAccount();
                if (id != null) RunAccountAction(() => engine.Vrc.Api.RemoveAccount(id));
            };
            ac.Row("Remove saved login", null, remove);
            TextBox user = Ui.TextBox(""); user.Width = Theme.S(260);
            ac.Row("Username or email", null, user);
            TextBox pass = Ui.TextBox(""); pass.Width = Theme.S(260); pass.UseSystemPasswordChar = true;
            ac.Row("Password", null, pass);
            FlatButton login = new FlatButton("Log in and save", true);
            login.Click += delegate
            {
                string u = user.Text, p = pass.Text;
                pass.Text = "";
                if (u.Trim().Length == 0 || p.Length == 0) { engine.Vrc.Api.Status = "Type your username and password first"; return; }
                engine.Vrc.Api.Status = "Logging in…";
                RunAccountAction(() => engine.Vrc.Api.Login(u, p));
            };
            ac.Row("", null, login);
            TextBox code = Ui.TextBox(""); code.Width = Theme.S(140);
            FlatButton verify = new FlatButton("Verify", false);
            verify.Click += delegate
            {
                string c0 = code.Text; code.Text = "";
                engine.Vrc.Api.Status = "Checking the code…";
                RunAccountAction(() => engine.Vrc.Api.Verify(c0));
            };
            ac.Row("2FA code", "From your authenticator app, or the email VRChat sends", code);
            ac.Row("", null, verify);
            FlatButton logout = new FlatButton("Log out", false);
            logout.Click += delegate { RunAccountAction(engine.Vrc.Api.Logout); };
            ac.Row("Log out", null, logout);
            page.Controls.Add(ac.Finish());

            // ---- auto invite
            SettingsSection ai = new SettingsSection("Auto invite",
                "People on your whitelist get an invite to your instance as soon as they send you an invite request. Others can get your own reply message instead. The switches are also on the VR panel's VRCHAT tab.");
            BoolSetting(ai, "Auto invite the whitelist", "When someone on the list requests an invite", "vrchat.autoInvite", false);
            BoolSetting(ai, "Ask about other invite requests", "While Auto Invite is on, choose whether to invite people outside the list", "vrchat.promptInviteRequests", false);
            BoolSetting(ai, "Show incoming invite prompts", "Choose Join or Decline when someone invites you", "vrchat.promptInvites", true);
            BoolSetting(ai, "Show reply popups", "A popup with their message when someone replies to your invite or invite request", "vrchat.replyPopups", true);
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
            refreshWhitelist = showPicked;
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
            vrcInviteStatus = Ui.Label("", Theme.Small, Theme.Muted);
            ai.Wide(vrcInviteStatus);
            page.Controls.Add(ai.Finish());
        }

        // ---- auto invite whitelist: entries are "usr_...|Display name" (older ones may be a bare name or ID)
        List<string> WhitelistEntries(string account = null)
        {
            List<string> l = new List<string>();
            account = account ?? engine.Vrc.Api.UserId;
            if (account == null) return l;
            ArrayList a = store.Get("vrchat.whitelists." + account) as ArrayList;
            if (a == null && account == engine.Vrc.Api.LegacyWhitelistOwner)
                a = store.Get("vrchat.whitelist") as ArrayList;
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
            string account = engine.Vrc.Api.UserId;
            if (account == null) { engine.Vrc.Api.Status = "Log in to load your auto-invite list."; return; }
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
                List<string> wl = WhitelistEntries(account);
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
                if (filling || engine.Vrc.Api.UserId != account) return;
                FriendItem f = (FriendItem)list.Items[e.Index];
                List<string> wl = WhitelistEntries(account);
                wl.RemoveAll(x => EntryMatches(x, f.Id, f.Name));
                if (e.NewValue == CheckState.Checked) wl.Add(f.Id.Length > 0 ? f.Id + "|" + f.Name : f.Name);
                store.Set("vrchat.whitelists." + account, new ArrayList(wl)); ScheduleSave();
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
                        if (dd.IsDisposed || engine.Vrc.Api.UserId != account) return;
                        foreach (KeyValuePair<string, string> f in friends) all.Add(new FriendItem { Id = f.Key, Name = f.Value });
                        // people on the list who aren't in your friends list (older entries, or not loaded): keep them visible
                        foreach (string e in WhitelistEntries(account))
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

        void SetVrcHeight(double metres)
        {
            if (store.GetBool("vrchat.irlHeight", false)) return;   // IRL height sets it; the slider is disabled
            double value = Math.Round(Math.Max(Config.MinVrcHeight, Math.Min(Config.MaxVrcHeight, metres)), 2);
            vrcHeightSlider.SetSilently(value);
            store.Set("vrchat.heightValueMeters", value);
            store.Set("vrchat.heightParamOn", true);
            ToggleSwitch enabled;
            if (boolSwitches.TryGetValue("vrchat.heightParamOn", out enabled)) enabled.SetSilently(true);
            ScheduleSave();
        }

        void ApplyVrcHeight(double metres)
        {
            SetVrcHeight(metres);
            engine.Vrc.RequestAvatarHeight(vrcHeightSlider.Value);
        }

        void RefreshVrchat()
        {
            manualSleep.Enabled = engine.Vrc.Running;
            manualSleep.SetSilently(engine.Vrc.Sleeping);
            avatarSwitchFeedback.Text = engine.Vrc.AvatarSwitchStatus;
            SteamVrResolution resolution = engine.VrResolution;
            string resolutionStatus = engine.SleepResolutionStatus;
            sleepVrResolutionValue.Text = "Current SteamVR resolution · " + resolution.Label +
                (string.IsNullOrEmpty(resolutionStatus) ? "" : "   |   " + resolutionStatus);
            if (vrcRelaunchStatus == null) return;
            VrcFeatures v = engine.Vrc;
            RefreshInstancePlayers();
            desktopFps.SetMaximum(Config.DesktopFpsLimit(v.Api.UserId), store.GetNum("overlayRendering.desktopFps", 60));
            KeyValuePair<string, string>[] saved = v.Api.SavedAccounts;
            bool accountChanged = shownWhitelistAccount != v.Api.UserId;
            if (accountChanged || !System.Linq.Enumerable.SequenceEqual(displayedAccounts, saved))
            {
                string selected = accountChanged ? v.Api.UserId : SelectedVrcAccount();
                displayedAccounts = saved;
                savedVrcAccounts.Items.Clear();
                foreach (var account in displayedAccounts) savedVrcAccounts.Items.Add(account.Value + (account.Key == v.Api.UserId ? " (active)" : ""));
                int position = Array.FindIndex(displayedAccounts, a => a.Key == selected);
                savedVrcAccounts.SelectedIndex = position >= 0 ? position : saved.Length == 0 ? -1 : 0;
            }
            if (accountChanged)
            {
                shownWhitelistAccount = v.Api.UserId;
                if (pickerDropDown != null && pickerDropDown.Visible) pickerDropDown.Close();
                if (refreshWhitelist != null) refreshWhitelist();
            }
            Action<Label, string> set = (l, t) => { if (l.Text != t) { l.Text = t; l.Size = l.PreferredSize; } };
            set(vrcRelaunchStatus, v.RelaunchStatus + (string.IsNullOrEmpty(v.LastWorld) ? "" : "   ·   last world: " + v.LastWorld + " (" + v.LastType + ")"));
            double eye = v.Avatar.EyeHeight;
            set(vrcAvatarLabel, (double.IsNaN(eye) ? "Eye height: --" : "Eye height: " + eye.ToString("0.00") + " m") + "   ·   " + v.Avatar.Status);
            set(vrcAccountStatus, v.Api.Status);
            set(vrcInviteStatus, v.Api.InviteStatus);
            set(vrcHeightStatus, v.HeightStatus);
            bool irl = store.GetBool("vrchat.irlHeight", false);
            if (vrcHeightSlider.Enabled == irl) vrcHeightSlider.Enabled = !irl;
            if (vrcApplyHeight.Enabled == irl) vrcApplyHeight.Enabled = !irl;
            if (irl)
            {
                double irlMetres = new Config { CalibratedHeightCentimeters = (int)store.GetNum("playspace.calibratedHeightCentimeters", -1) }.IrlAvatarHeight();
                if (!double.IsNaN(irlMetres) && Math.Abs(vrcHeightSlider.Value - irlMetres) > 0.001) vrcHeightSlider.SetSilently(irlMetres);
            }
            set(vrcFaceStatus, v.FaceTrackingStatus);
            if (vrcAutomationStatus.Text != v.AutomationStatus) vrcAutomationStatus.Text = v.AutomationStatus;
        }

        void OpenFaceTracking(string uri)
        {
            try { using (Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })) { } }
            catch (Exception e) { PromptDialog.Ask(this, "Couldn’t open VRCFaceTracking", e.Message, "OK"); }
        }

        // ------------------------------------------------------------ Chat page: composer, transcript and status messages
        Label statusNow;
        TextBox transcriptBox;
        int transcriptVersion = -1;

        void BuildChatPage(FlowLayoutPanel page)
        {
            var compose = new SettingsSection("Chat message", "Send a message to the VRChat chatbox.");
            TextBox typed = Ui.TextBox("");
            typed.MaxLength = 144;
            var send = new FlatButton("Send", true);
            Action submit = delegate { if (engine.ChatboxOn && engine.Chat.Say(typed.Text)) typed.Clear(); };
            send.Click += delegate { submit(); };
            typed.KeyDown += (sender, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; submit(); } };
            compose.Row("Type a message", "Enter sends it when Send to VRChat is on.", send);
            compose.Wide(typed);
            NumSetting(compose, "Keep message visible", "Seconds before stats return", "chat.holdSeconds", 8, 2, 60, 1, 0);
            page.Controls.Add(compose.Finish());
            var history = new SettingsSection("Transcript", null);
            transcriptBox = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Height = Theme.S(170),
                BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Input, ForeColor = Theme.Text, Font = Theme.Body };
            history.Wide(transcriptBox);
            page.Controls.Add(history.Finish());

            // ---- chatbox status
            SettingsSection st = new SettingsSection("Chatbox status",
                "Your own status messages. They take turns as the “Status message” line (a card on the Stats tab, like the other stats).");
            BoolSetting(st, "Show status messages", null, "chat.status.enabled", true);
            statusInterval = NumSetting(st, "Change every", "seconds", "chat.status.everySeconds", 10, 3, 600, 1, 0);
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
            if (statusNow == null) return;
            ChatFeatures ch = engine.Chat;
            string s4 = ch.CurrentStatus(CurrentConfigForStatus()) ?? "(nothing: add messages above, and keep the switch on)";
            if (statusNow.Text != s4) { statusNow.Text = s4; statusNow.Size = statusNow.PreferredSize; }
            if (ch.Version != transcriptVersion)
            {
                transcriptVersion = ch.Version;
                StringBuilder sb = new StringBuilder();
                foreach (ChatLine l in ch.History())
                    sb.Append("[").Append(l.Time.ToString("HH:mm")).Append("] ").AppendLine(l.Text);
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
                "Smooths tracking through the OpenVR-SmoothTracking driver. Higher values are smoother, with a little more lag. Changes apply live.");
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
                "When a tracker loses tracking, OSC Stats estimates where it is until tracking returns. Requires Space Calibrator's SteamVR driver.");
            lossSwitch = BoolSetting(lo, "Tracking Estimation", "If trackers lose tracking, OSC Stats estimates where they move until tracking returns", "tracking.estimateLostTrackers", false);
            lossStrength = new ValueSlider(0, 100, 1, 0, store.GetNum("tracking.lossStrength", 100));
            lossStrength.ValueChanged += delegate { store.Set("tracking.lossStrength", (int)Math.Round(lossStrength.Value)); ScheduleSave(); };
            lo.Row("Estimation strength", "% of your movement a lost tracker follows: 100 = fully with you, 50 = half way, 0 = stays where it lost tracking", lossStrength);
            lossStatus = Ui.Label("", Theme.Small, Theme.Muted);
            lo.Row("Right now", null, lossStatus);
            page.Controls.Add(lo.Finish());

            SettingsSection c = new SettingsSection("Space calibration",
                "Lines up devices from a second tracking system with your headset. Requires Space Calibrator's SteamVR driver.");
            calStatus = Ui.Label("", Theme.Body, Theme.Accent);
            calStatus.MaximumSize = new Size(Theme.S(640), 0);
            c.Wide(calStatus);
            calWarn = Ui.Label("", Theme.Small, Theme.Warn);
            calWarn.MaximumSize = new Size(Theme.S(640), 0);
            c.Wide(calWarn);
            calRef = Ui.Combo(new string[0], 0); calRef.Width = Theme.S(330);
            calRef.SelectedIndexChanged += delegate { SaveCalSelection(calRef, CalReferenceSetting); };
            c.Row("Reference device", "From the headset's system (headset or a controller)", calRef);
            calTarget = Ui.Combo(new string[0], 0); calTarget.Width = Theme.S(330);
            calTarget.SelectedIndexChanged += delegate { SaveCalSelection(calTarget, CalTargetSetting); };
            c.Row("Target device", "From the other system (a tracker or controller)", calTarget);
            calButton = new FlatButton("Calibrate (15 s)", true); calButton.Width = Theme.S(170);
            calButton.Click += delegate { ToggleCalibration(); };
            c.Row("Calibrate", "Hold the two devices tightly together, then slowly move and turn them in every direction", calButton);
            calQuickButton = new FlatButton("Select tracker", false) { Width = Theme.S(170) };
            calQuickButton.Click += delegate { SelectRecoveryTracker(); };
            c.Row("Align tracker set", "Place the controller top under one tracker. Hold the trigger for 3 seconds.", calQuickButton);
            calQuickContact = new ValueSlider(0, 20, 0.5, 1, store.GetNum("tracking.calibration.quickContactCentimeters", 6));
            calQuickContact.ValueChanged += delegate
            {
                store.Set("tracking.calibration.quickContactCentimeters", calQuickContact.Value);
                ScheduleSave();
            };
            c.Row("Contact offset", "cm from the controller’s tracked origin toward the tracker’s center", calQuickContact);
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
            calOffsetButton = new FlatButton("Edit offset", false);
            calOffsetButton.Click += delegate { EditCalibrationOffset(); };
            c.Row("Calibration offset", "Edit the target tracking system’s translation and rotation", calOffsetButton);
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

        const string CalReferenceSetting = "tracking.calibration.referenceDevice";
        const string CalTargetSetting = "tracking.calibration.targetDevice";
        ComboBox calRef, calTarget;
        FlatButton calButton, calQuickButton, calOffsetButton;
        ToggleSwitch calUse, calCont, calHide, smoothSwitch;
        ValueSlider[] smoothSliders;
        ValueSlider calCheck, calMm, calDeg, calQuickContact;
        ToggleSwitch lossSwitch; Label lossStatus; ValueSlider lossStrength;
        ComboBox battAttach; ValueSlider battWarn;
        NumericUpDown statusInterval, statsOverlayOpacity;
        ComboBox statsPlacementTarget;
        ValueSlider statsOverlayWidth;

        void ApplyDashboardNumber(string edit)
        {
            int separator = edit.LastIndexOf(':');
            double value;
            if (separator <= 0 || !double.TryParse(edit.Substring(separator + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                double.IsNaN(value) || double.IsInfinity(value)) return;
            string key = edit.Substring(0, separator);
            switch (key)
            {
                case "space:standingheight": SetStandingHeight(value); return;
                case "space:flooroffset": SetFloorOffset(value); return;
                case "space:sens": dragSens.Value = value; return;
                case "space:grav": gravSlider.Value = value; return;
                case "space:bedh": bedHeight.Value = value; return;
                case "vrc:height": SetVrcHeight(value); return;
                case "vrc:sleepresolution": sleepVrResolution.Value = Config.SleepResolutionPercent(value); return;
                case "chat:statussec": SetNumeric(statusInterval, value); return;
                case "ov:opacity": SetNumeric(statsOverlayOpacity, value); return;
                case "stream:background": streamingBackground.Value = value; return;
                case "bat:warn": battWarn.Value = value; return;
                case "loss:strset": lossStrength.Value = value; return;
                case "cal:check": calCheck.Value = value; return;
                case "cal:mm": calMm.Value = value; return;
                case "cal:contact": if (!engine.Calibration.QuickActive) calQuickContact.Value = value; return;
                case "input:scale": keyboardScale.Value = value; return;
                case "smooth:hmd": smoothSliders[0].Value = value; return;
                case "smooth:controllers": smoothSliders[1].Value = value; return;
                case "smooth:trackers": smoothSliders[2].Value = value; return;
            }

            if (key.StartsWith("ov:width:", StringComparison.Ordinal))
                SetStatsOverlayWidth(key.Substring(9), value / 100.0);
            else if (key.StartsWith("stream:", StringComparison.Ordinal))
            {
                int axis = Array.IndexOf(VrDashboard.StreamAxes, key.Substring(7));
                if (axis >= 0 && axis < 3) streamingPosition[axis].Value = value;
                else if (axis >= 3 && axis < 6) streamingRotation[axis - 3].Value = value;
                else if (axis == 6) streamingWidth.Value = value;
                else if (axis == 7) streamingFontSize.Value = value;
                else if (axis == 8) streamingHeight.Value = value;
            }
            else if (key.StartsWith("input:rotation:", StringComparison.Ordinal))
            {
                int axis;
                if (int.TryParse(key.Substring(15), out axis) && axis >= 0 && axis < keyboardRotation.Length)
                    keyboardRotation[axis].Value = value;
            }
            else if (key.StartsWith("nowplaying:step:", StringComparison.Ordinal))
            {
                int axis;
                if (int.TryParse(key.Substring(16), out axis) && axis >= 0 && axis < 6)
                {
                    ValueSlider slider = axis < 3 ? nowPlayingPosition[axis] : nowPlayingRotation[axis - 3];
                    slider.Value = value;
                }
            }
        }

        static void SetNumeric(NumericUpDown control, double value)
        {
            control.Value = (decimal)Math.Max((double)control.Minimum, Math.Min((double)control.Maximum, Math.Round(value, control.DecimalPlaces)));
        }

        void SetStatsOverlayWidth(string target, double meters)
        {
            if (Array.IndexOf(AttachKeys, target) < 0) return;
            double width = Math.Max(0.03, Math.Min(2, Math.Round(meters, 2)));
            store.Set("overlay." + target + ".widthMeters", width);
            if (AttachKeys[statsPlacementTarget.SelectedIndex] == target) statsOverlayWidth.SetSilently(width);
            ScheduleSave();
        }

        // a Tracking change made in the SteamVR dashboard panel: save it and show it here too
        void DashTracking(string a)
        {
            if (a == "community") { OpenCommunity(); return; }
            if (a.StartsWith("games:path:", StringComparison.Ordinal))
            {
                string[] parts = a.Split(new[] { ':' }, 4);
                if (parts.Length == 4)
                {
                    string setting = parts[2] == "vrchat" ? "games.vrchatPath" : parts[2] == "steamvr" ? "games.steamVrPath" : null;
                    if (setting != null)
                    {
                        string value = Uri.UnescapeDataString(parts[3]);
                        store.Set(setting, value);
                        TextBox box;
                        if (gamePathBoxes.TryGetValue(setting, out box) && box.Text != value) box.Text = value;
                        ScheduleSave();
                    }
                }
                return;
            }
            if (a.StartsWith("desktop:monitor:", StringComparison.Ordinal))
            {
                store.Set("ui.desktopMonitor", Uri.UnescapeDataString(a.Substring("desktop:monitor:".Length)));
                ScheduleSave();
                return;
            }
            if (a.StartsWith("desktop:width:", StringComparison.Ordinal) || a.StartsWith("render:desktop:", StringComparison.Ordinal))
            {
                SetDesktopLook(a.StartsWith("desktop:width:", StringComparison.Ordinal) ? "width" : a.Split(':')[2], a.Substring(a.LastIndexOf(':') + 1));
                return;
            }
            if (a.StartsWith("vrc:account:use:", StringComparison.Ordinal))
            {
                string id = Uri.UnescapeDataString(a.Substring("vrc:account:use:".Length));
                RunAccountAction(() => engine.Vrc.Api.UseAccount(id));
                return;
            }
            if (a.StartsWith("vrc:automation:", StringComparison.Ordinal))
            {
                string[] parts = a.Split(new[] { ':' }, 4);
                int number;
                if (parts[2] == "current")
                {
                    string current = engine.Vrc.CurrentAvatar();
                    if (VrcFeatures.IsAvatarId(current)) vrcExitAvatarField.Text = current;
                }
                else if (parts[2] == "avatar" && parts.Length == 4) vrcExitAvatarField.Text = Uri.UnescapeDataString(parts[3]);
                else if (parts[2] == "text" && parts.Length == 4) vrcSleepStatusText.Text = VrcSleepMonitor.StatusMessage(Uri.UnescapeDataString(parts[3]));
                else if (parts[2] == "color") vrcSleepColor.SelectedIndex = (vrcSleepColor.SelectedIndex + 1) % VrcSleepMonitor.StatusKeys.Length;
                else if (parts.Length == 4 && int.TryParse(parts[3], out number))
                {
                    if (parts[2] == "idle") vrcIdleDelay.Value = number;
                    else if (parts[2] == "wake") vrcWakeDelay.Value = number;
                    else if (parts[2] == "resolution") sleepVrResolution.Value = Config.SleepResolutionPercent(number);
                }
                return;
            }
            if (a.StartsWith("render:desktopfps:", StringComparison.Ordinal))
            {
                int fps;
                if (int.TryParse(a.Substring("render:desktopfps:".Length), out fps))
                    desktopFps.Value = Math.Max(30, Math.Min(Config.DesktopFpsLimit(engine.Vrc.Api.UserId), fps));
                return;
            }
            if (a == "desktop:startup")
            {
                const string path = "overlayRendering.desktopOpenOnStartup";
                bool enabled = !store.GetBool(path, true);
                store.Set(path, enabled);
                ToggleSwitch box;
                if (boolSwitches.TryGetValue(path, out box)) box.SetSilently(enabled);
                ScheduleSave();
                return;
            }
            if (a == "render:desktopboost")
            {
                const string path = "overlayRendering.desktopRenderBoost";
                bool enabled = !store.GetBool(path, false);
                store.Set(path, enabled);
                boolSwitches[path].SetSilently(enabled);
                ScheduleSave();
                return;
            }
            if (a.StartsWith("dc:source:", StringComparison.Ordinal))
            {
                int index; SetPopupSource(PopupSources.Key(int.TryParse(a.Substring("dc:source:".Length), out index) ? index : 0));
                return;
            }
            if (a.StartsWith("render:preset:", StringComparison.Ordinal))
            {
                int index;
                if (int.TryParse(a.Substring("render:preset:".Length), out index)) ApplyResourcePreset(index);
                return;
            }
            const string offsetAction = "cal:offset:apply:";
            if (a.StartsWith(offsetAction, StringComparison.Ordinal))
            {
                string[] parts = a.Substring(offsetAction.Length).Split(':');
                if (parts.Length != 7) return;
                var values = new double[6];
                for (int i = 0; i < values.Length; i++)
                    if (!double.TryParse(parts[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])) return;
                ApplyCalibrationOffset(Uri.UnescapeDataString(parts[0]), values);
                return;
            }
            if (a == "render:menu60")
            {
                const string setting = "overlayRendering.menu60fps";
                bool value = !store.GetBool(setting, false);
                store.Set(setting, value);
                ToggleSwitch sw; if (boolSwitches.TryGetValue(setting, out sw)) sw.SetSilently(value);
                ScheduleSave();
                return;
            }
            if (a == "render:latency")
            {
                const string setting = "overlayRendering.lowLatency";
                bool value = !store.GetBool(setting, false);
                store.Set(setting, value);
                boolSwitches[setting].SetSilently(value);
                ScheduleSave();
                return;
            }
            if (a.StartsWith("render:select:", StringComparison.Ordinal))
            {
                string[] parts = a.Split(':');
                int target, index;
                if ((parts.Length == 5 || parts.Length == 6) && int.TryParse(parts[3], out target) &&
                    target >= 0 && target < OverlayRenderProfile.Keys.Length && int.TryParse(parts[parts.Length - 1], out index))
                {
                    ComboBox control = null;
                    if (target == OverlayRenderProfile.Desktop) { }   // nothing to choose for the desktop
                    else if (parts.Length == 5)
                        control = parts[2] == "resolution" ? renderingControls[target, 0] : parts[2] == "aa" ? renderingControls[target, 1] :
                            parts[2] == "upscaler" ? renderingControls[target, 2] : null;
                    else if (parts[2] == "version")
                    {
                        int provider;
                        if (int.TryParse(parts[4], out provider) && provider > 0 && renderingControls[target, 2].SelectedIndex == provider)
                            control = renderingControls[target, 3];
                    }
                    if (control != null && index >= 0 && index < control.Items.Count) control.SelectedIndex = index;
                }
                return;
            }
            const string quickPrefix = "cal:quick:set:";
            if (a == "cal:quick:cancel") { engine.Calibration.RequestCancel(); return; }
            if (a == "cal:contact:lower" || a == "cal:contact:raise")
            {
                if (!engine.Calibration.QuickActive) calQuickContact.Value += a.EndsWith(":raise", StringComparison.Ordinal) ? 0.5 : -0.5;
                return;
            }
            if (a.StartsWith(quickPrefix, StringComparison.Ordinal))
            {
                StartTrackerSetCalibration(Uri.UnescapeDataString(a.Substring(quickPrefix.Length)));
                return;
            }
            if (a.StartsWith("number:", StringComparison.Ordinal)) { ApplyDashboardNumber(a.Substring(7)); return; }
            if (a.StartsWith("input:colorhex:", StringComparison.Ordinal))
            {
                string hex = a.Substring(15);
                int rgb;
                if (hex.Length == 7 && hex[0] == '#' && int.TryParse(hex.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb))
                    SetKeyboardColor(hex);
                return;
            }
            if (a == "stream:auth") { ToggleTwitchSignIn(); return; }
            if (a == "stream:redeemauth")
            {
                if (engine.Twitch.NeedsRedeemPermission) StartTwitchSignIn();
                return;
            }
            if (a == "vrc:facetracking") { OpenFaceTracking(VrcFeatures.FaceTrackingSteam); return; }
            if (a == "stream:modauth")
            {
                if (engine.Twitch.RoleAccess == TwitchRoleAccess.Authorize) StartTwitchSignIn();
                return;
            }
            if (a.StartsWith("stream:grantmod:", StringComparison.Ordinal))
            {
                string[] grant = a.Split(':');
                if (grant.Length == 4) SendTwitchModeratorGrant(grant[2], grant[3]);
                return;
            }
            const string channelPrefix = "stream:text:channel:";
            if (a.StartsWith(channelPrefix, StringComparison.Ordinal))
            {
                twitchChannelField.Text = Uri.UnescapeDataString(a.Substring(channelPrefix.Length));
                SaveNow();
                return;
            }
            if (a.StartsWith("stream:moderate:", StringComparison.Ordinal))
            {
                string[] parts = a.Split(':');
                int seconds;
                if (parts.Length == 5 && int.TryParse(parts[4], out seconds)) SendTwitchModeration(parts[2], parts[3], seconds);
                return;
            }
            if (a.StartsWith("stream:delete:", StringComparison.Ordinal))
            {
                string[] parts = a.Split(':');
                if (parts.Length == 5) SendTwitchModeration(parts[2], parts[3], 0, Uri.UnescapeDataString(parts[4]));
                return;
            }
            if (a.StartsWith("stream:alert:", StringComparison.Ordinal))
            {
                string key = a.Substring("stream:alert:".Length);
                if (Array.IndexOf(TwitchStreaming.AlertKeys, key) < 0) return;
                string path = "streaming.popups." + key;
                bool next = !store.GetBool(path, false);
                store.Set(path, next);
                boolSwitches[path].SetSilently(next);
                ScheduleSave();
                return;
            }
            if (a.StartsWith("stream:test:", StringComparison.Ordinal))
            {
                string[] parts = a.Split(':');
                int index;
                if (parts.Length == 4 && (parts[2] == "chat" || parts[2] == "popup") && int.TryParse(parts[3], out index))
                    engine.Twitch.RunTest(index, parts[2] == "popup");
                return;
            }
            if (a == "stream:overlay")
            {
                bool show = !store.GetBool("streaming.chatOverlay", true);
                store.Set("streaming.chatOverlay", show);
                streamingOverlay.SetSilently(show);
                ScheduleSave();
                return;
            }
            if (a.StartsWith("stream:attach:", StringComparison.Ordinal))
            {
                int index = Array.IndexOf(AttachKeys, a.Substring("stream:attach:".Length));
                if (index >= 0) streamingAttach.SelectedIndex = index;
                return;
            }
            if (a.StartsWith("stream:background:", StringComparison.Ordinal))
            {
                int step;
                if (int.TryParse(a.Substring("stream:background:".Length), out step)) streamingBackground.Value += step;
                return;
            }
            if (a.StartsWith("stream:", StringComparison.Ordinal))
            {
                string[] parts = a.Split(':');
                int step;
                if (parts.Length != 3 || !int.TryParse(parts[2], out step)) return;
                int axis = Array.IndexOf(VrDashboard.StreamAxes, parts[1]);
                if (axis < 0) return;
                step = Math.Max(0, Math.Min(VrDashboard.StreamSteps(axis), step));
                if (axis < 3) streamingPosition[axis].Value = step / 100.0 - 1;
                else if (axis < 6) streamingRotation[axis - 3].Value = step - 180;
                else if (axis == 6) streamingWidth.Value = (step + 3) / 100.0;
                else if (axis == 7) streamingFontSize.Value = step + 16;
                else streamingHeight.Value = (step + 10) / 100.0;
                return;
            }
            if (a == "cal:calibrate") { ToggleCalibration(); return; }
            if (a.StartsWith("space:controller:set:", StringComparison.Ordinal))
            {
                store.Set("playspace.controller", Uri.UnescapeDataString(a.Substring("space:controller:set:".Length)));
                ScheduleSave();
                FillControllerCombos(true);
                return;
            }
            string calPrefix = a.StartsWith("cal:ref:set:", StringComparison.Ordinal) ? "cal:ref:set:" :
                a.StartsWith("cal:target:set:", StringComparison.Ordinal) ? "cal:target:set:" : null;
            if (calPrefix != null)
            {
                SetCalSelection(calPrefix == "cal:ref:set:" ? CalReferenceSetting : CalTargetSetting,
                    Uri.UnescapeDataString(a.Substring(calPrefix.Length)));
                FillCalCombos();
                return;
            }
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
                new[] { "opt:desktopadmin", "ui.desktopAdmin", "0" },
                new[] { "opt:closewithsteamvr", "overlay.closeWithSteamVR", "0" },

                new[] { "chat:status", "chat.status.enabled", "1" },
                new[] { "space:drag", "playspace.drag", "1" }, new[] { "space:gravity", "playspace.gravity", "0" },
                new[] { "space:hideboundary", "playspace.hideBoundary", "0" }, new[] { "space:center", "playspace.markCenter", "0" },
                new[] { "space:bed", "playspace.bed", "0" },
                new[] { "space:restorefloor", "playspace.restoreFloor", "1" },
                new[] { "cam:on", "tracking.camera.enabled", "0" }, new[] { "cam:send", "tracking.camera.sendToVrchat", "1" }, new[] { "cam:knees", "tracking.camera.knees", "1" },
                new[] { "space:bothfloor", "playspace.floorUseBothControllers", "0" },
                new[] { "vrc:relaunch", "vrchat.relaunch", "1" }, new[] { "vrc:irlheight", "vrchat.irlHeight", "0" },
                new[] { "vrc:heighton", "vrchat.heightParamOn", "0" },
                new[] { "vrc:sleep", "vrchat.sleep.enabled", "0" }, new[] { "vrc:sleepstatus", "vrchat.sleep.autoStatus", "0" },
                new[] { "vrc:sleepmute", "vrchat.sleep.muteMic", "0" }, new[] { "vrc:sleepresolution", "vrchat.sleep.changeResolution", "0" }, new[] { "vrc:exitavatar", "vrchat.autoAvatar", "0" },
                new[] { "vrc:autoinvite", "vrchat.autoInvite", "0" }, new[] { "vrc:inviteprompt", "vrchat.promptInviteRequests", "0" }, new[] { "vrc:reply", "vrchat.replyOthers", "0" }, new[] { "vrc:invited", "vrchat.promptInvites", "1" } };
            if (a == "dc:voice")
            {
                flip(boolSwitches["discord.voiceRpcEnabled"], "discord.voiceRpcEnabled", false);
                SaveNow();
                return;
            }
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
            if (a == "space:fixfloor" || a == "space:heightcal") { BeginFloorCalibration(a == "space:heightcal"); return; }
            if (a == "opt:checknow") { CheckForUpdates(true); return; }
            if (a == "nowplaying:toggle")
            {
                ToggleSwitch music = boolSwitches[NowPlayingKey + ".enabled"];
                music.Checked = !music.Checked;
                return;
            }
            if (a == "nowplaying:preview") { PreviewNowPlaying(); return; }
            if (a.StartsWith("nowplaying:step:", StringComparison.Ordinal))
            {
                string[] parts = a.Split(':');
                int axis, direction;
                if (parts.Length == 4 && int.TryParse(parts[2], out axis) && axis >= 0 && axis < 6 &&
                    int.TryParse(parts[3], out direction) && (direction == -1 || direction == 1))
                {
                    ValueSlider slider = axis < 3 ? nowPlayingPosition[axis] : nowPlayingRotation[axis - 3];
                    slider.Value = Math.Round(slider.Value + (axis < 3 ? direction * 0.01 : direction), 2);
                }
                return;
            }
            if (a.StartsWith("opt:maintenance:", StringComparison.Ordinal))
            {
                MaintenanceAction action;
                if (Enum.TryParse(a.Substring(16), out action) && Enum.IsDefined(typeof(MaintenanceAction), action)) MaintainApp(action, true);
                return;
            }
            if (a == "opt:openlogs") { OpenLogsFolder(); return; }
            if (a == "input:pin:1" || a == "input:pin:0")
            {
                SetBooleanPreference("input.keyboardPinned", a.EndsWith(":1", StringComparison.Ordinal));
                return;
            }
            if (a.StartsWith("input:offset:", StringComparison.Ordinal))
            {
                string[] parts = a.Substring("input:offset:".Length).Split(':');
                var position = new ArrayList();
                foreach (string part in parts)
                {
                    float value;
                    if (!float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                        float.IsNaN(value) || float.IsInfinity(value)) return;
                    position.Add(value);
                }
                if (position.Count == 3) { store.Set("input.keyboardOffset", position); ScheduleSave(); }
                return;
            }
            if (a.StartsWith("input:rotation:", StringComparison.Ordinal))
            {
                string[] parts = a.Split(':');
                int axis, angle, pitch, yaw, roll;
                if (a == "input:rotation:reset") SetKeyboardRotation(new VrKeyboard.Rotation());
                else if (parts.Length == 6 && parts[2] == "pose" &&
                    int.TryParse(parts[3], out pitch) && int.TryParse(parts[4], out yaw) && int.TryParse(parts[5], out roll))
                    SetKeyboardRotation(new VrKeyboard.Rotation(pitch, yaw, roll));
                else if (parts.Length == 5 && parts[2] == "set" &&
                    int.TryParse(parts[3], out axis) && axis >= 0 && axis < keyboardRotation.Length &&
                    int.TryParse(parts[4], out angle))
                    keyboardRotation[axis].Value = VrKeyboard.Angle(angle);
                return;
            }
            if (a.StartsWith("input:", StringComparison.Ordinal))
            {
                int value;
                if (a.StartsWith("input:layout:", StringComparison.Ordinal) && int.TryParse(a.Substring(13), out value))
                    store.Set("input.keyboardLayout", VrKeyboard.Layout(value));
                else if (a == "input:scale:up" || a == "input:scale:down")
                    store.Set("input.keyboardScale", VrKeyboard.Scale((int)store.GetNum("input.keyboardScale", VrKeyboard.DefaultScale) +
                        (a == "input:scale:up" ? 5 : -5)));
                else if (a.StartsWith("input:scaleset:", StringComparison.Ordinal) && int.TryParse(a.Substring(15), out value))
                    store.Set("input.keyboardScale", VrKeyboard.Scale(value));
                RefreshInputControls();
                ScheduleSave();
                return;
            }
            if (a == "update:accept") { ResolveUpdate(true); return; }
            if (a == "update:decline") { ResolveUpdate(false); return; }
            if (a.StartsWith("device:toggle:"))
            {
                string key; try { key = Uri.UnescapeDataString(a.Substring(14)); } catch { return; }
                VrDevice d = engine.DeviceList.Find(x => x.Key == key);
                if (d == null) return;
                store.Set("battery.devices." + key + ".show", !d.Show); ScheduleSave(); return;
            }
            const string rosterWhitelist = "vrc:roster:whitelist:";
            bool fromRoster = a.StartsWith(rosterWhitelist, StringComparison.Ordinal);
            if (fromRoster || a.StartsWith("vrc:friend:", StringComparison.Ordinal))
            {
                string[] parts = a.Substring(fromRoster ? rosterWhitelist.Length : "vrc:friend:".Length).Split(new[] { ':' }, 2);
                if (parts.Length != 2 || engine.Vrc.Api.UserId == null || parts[0] != engine.Vrc.Api.UserId) return;
                string entry = Uri.UnescapeDataString(parts[1]);
                int bar = entry.IndexOf('|');
                string id = bar > 0 ? entry.Substring(0, bar) : (entry.StartsWith("usr_") ? entry : "");
                string name = bar > 0 ? entry.Substring(bar + 1) : entry;
                List<string> wl = WhitelistEntries(parts[0]);
                bool wasOn = wl.Exists(x => EntryMatches(x, id, name));
                if (!wasOn && fromRoster && engine.RosterFriendship(parts[0], id) != true) return;
                wl.RemoveAll(x => EntryMatches(x, id, name));
                if (!wasOn && entry.Trim().Length > 0) wl.Add(entry.Trim());
                store.Set("vrchat.whitelists." + parts[0], new ArrayList(wl));
                if (refreshWhitelist != null) refreshWhitelist();
                ScheduleSave(); return;
            }
            if (a == "space:floormode:manual" || a == "space:floormode:auto") { SetFloorMode(a.EndsWith(":auto", StringComparison.Ordinal)); return; }
            if (a.StartsWith("vrc:heightapply:", StringComparison.Ordinal))
            {
                double height;
                if (double.TryParse(a.Substring("vrc:heightapply:".Length), NumberStyles.Float, CultureInfo.InvariantCulture, out height) &&
                    !double.IsNaN(height) && !double.IsInfinity(height)) ApplyVrcHeight(height);
                return;
            }
            if (a.StartsWith("vrc:heightset:"))
            {
                int step; if (!int.TryParse(a.Substring(14), out step)) return;
                SetVrcHeight(Config.MinVrcHeight + Math.Max(0, Math.Min(Config.VrcHeightSteps, step)) * 0.01);
                return;
            }
            if (a.StartsWith("vrc:height:"))
            {
                double step; if (!double.TryParse(a.Substring(11), NumberStyles.Float, CultureInfo.InvariantCulture, out step)) return;
                if (!double.IsNaN(step) && !double.IsInfinity(step)) SetVrcHeight(store.GetNum("vrchat.heightValueMeters", 1.6) + step);
                return;
            }
            if (a.StartsWith("cam:smooth:"))
            {
                int step; if (!int.TryParse(a.Substring(11), out step)) return;
                store.Set("tracking.camera.smoothing", Math.Max(0, Math.Min(95, (int)store.GetNum("tracking.camera.smoothing", 50) + step)));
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
                v = sens ? Math.Max(Config.MinDragSensitivity, Math.Min(Config.MaxDragSensitivity, v)) : Math.Max(0.5, Math.Min(30, v));
                store.Set(path, v);
                ValueSlider vs = sens ? dragSens : gravSlider; if (vs != null) vs.SetSilently(v);
                ScheduleSave(); return;
            }
            if (a.StartsWith("chat:send:", StringComparison.Ordinal))
            {
                if (engine.ChatboxOn) engine.Chat.Say(Uri.UnescapeDataString(a.Substring("chat:send:".Length)));
                return;
            }
            if (a.StartsWith("chat:statussec:"))
            {
                int step; if (!int.TryParse(a.Substring(15), out step)) return;
                SetNumeric(statusInterval, (double)statusInterval.Value + step);
                return;
            }
            if (a.StartsWith("ov:opacity:"))
            {
                int step; if (!int.TryParse(a.Substring(11), out step)) return;
                double v = Math.Max(0.1, Math.Min(1, Math.Round(store.GetNum("overlay.opacity", 1) + step / 100.0, 2)));
                SetNumeric(statsOverlayOpacity, v * 100); return;
            }
            if (a.StartsWith("ov:width:"))
            {
                string[] p = a.Split(':');   // ov:width:hmd:1  (centimetres)
                int step; if (p.Length != 4 || Array.IndexOf(AttachKeys, p[2]) < 0 || !int.TryParse(p[3], out step)) return;
                string path = "overlay." + p[2] + ".widthMeters";
                SetStatsOverlayWidth(p[2], store.GetNum(path, 0.17) + step / 100.0);
                return;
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
            if (a == "opt:theme:light" || a == "opt:theme:dark")
            {
                store.Set(Theme.LightModeSetting, a == "opt:theme:light");
                RefreshAppearance();
                ScheduleSave(); return;
            }
            if (a.StartsWith("opt:accent:")) { store.Set(Theme.ColorPath("ui.colors.accent", LightTheme), a.Substring(11)); RefreshAppearance(); ScheduleSave(); return; }
            if (a == "opt:colors:reset") { ResetAppearanceColors(); return; }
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
        }
        Label calWarn;
        bool calFilling;
        string calDevSig;

        void ToggleCalibration()
        {
            if (engine.Calibration.Busy) { engine.Calibration.RequestCancel(); return; }
            FillCalCombos();
            SaveNow();
            engine.Calibration.RequestCalibrate(store.GetStr(CalReferenceSetting, ""), store.GetStr(CalTargetSetting, ""));
        }

        void SelectRecoveryTracker()
        {
            Calibrator cal = engine.Calibration;
            if (cal.QuickActive) { cal.RequestCancel(); return; }
            var menu = new ContextMenuStrip();
            foreach (CalDevice tracker in cal.Devices)
            {
                if (!tracker.IsTracker || string.IsNullOrEmpty(tracker.Serial)) continue;
                string serial = tracker.Serial;
                menu.Items.Add(tracker.DisplayName, null, (sender, args) => StartTrackerSetCalibration(serial));
            }
            if (menu.Items.Count == 0) menu.Items.Add("No connected trackers").Enabled = false;
            menu.Closed += delegate { menu.Dispose(); };
            menu.Show(calQuickButton, 0, calQuickButton.Height);
        }

        void StartTrackerSetCalibration(string serial)
        {
            engine.Calibration.RequestQuickCalibration(serial, calQuickContact.Value);
        }

        string OffsetEditorSystem()
        {
            return engine.Calibration.EditOffsetSystem(store.GetStr("tracking.calibration.targetSystem", ""),
                store.GetStr(CalTargetSetting, ""));
        }

        bool CanEditCalibrationOffset()
        {
            return !engine.Calibration.Busy && !engine.Calibration.QuickActive &&
                !store.GetBool("tracking.calibration.continuous", false) && OffsetEditorSystem().Length > 0;
        }

        double[] StoredCalibrationVector(string key, int size)
        {
            var items = store.Get("tracking.calibration." + key) as IList;
            if (items == null || items.Count != size) return null;
            var result = new double[size];
            for (int i = 0; i < size; i++)
                if (!double.TryParse(Convert.ToString(items[i], CultureInfo.InvariantCulture), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out result[i]) || double.IsNaN(result[i]) || double.IsInfinity(result[i])) return null;
            return result;
        }

        void EditCalibrationOffset()
        {
            if (!CanEditCalibrationOffset()) return;
            string system = OffsetEditorSystem();
            var current = M.CalibrationOffset(StoredCalibrationVector("translation", 3), StoredCalibrationVector("rotation", 4));
            using (var dialog = new Form { ClientSize = new Size(Theme.S(484), Theme.S(338)), Text = "Edit calibration offset",
                StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, BackColor = Theme.Card, ForeColor = Theme.Text })
            {
                var label = Ui.Label("Target tracking system · " + system, Theme.Body, Theme.Text);
                label.Location = new Point(Theme.S(18), Theme.S(16));
                dialog.Controls.Add(label);
                var controls = new ValueSlider[6];
                for (int i = 0; i < controls.Length; i++)
                {
                    int row = 48 + i * 37;
                    var axis = Ui.Label(Calibrator.OffsetAxes[i] + (i < 3 ? " (m)" : " (°)"), Theme.Body, Theme.Text);
                    axis.Location = new Point(Theme.S(18), Theme.S(row + 6));
                    double limit = Calibrator.OffsetLimit(i);
                    controls[i] = new ValueSlider(-limit, limit, i < 3 ? 0.01 : 1, i < 3 ? 2 : 0, current[i]);
                    controls[i].SetBounds(Theme.S(140), Theme.S(row), Theme.S(324), Theme.S(30));
                    dialog.Controls.AddRange(new Control[] { axis, controls[i] });
                }
                var apply = new FlatButton("Apply offset", true);
                apply.Click += delegate { dialog.DialogResult = DialogResult.OK; };
                apply.SetBounds(Theme.S(347), Theme.S(280), Theme.S(116), Theme.S(36));
                var cancel = new FlatButton("Cancel", false);
                cancel.Click += delegate { dialog.DialogResult = DialogResult.Cancel; };
                cancel.SetBounds(Theme.S(219), Theme.S(280), Theme.S(116), Theme.S(36));
                dialog.Controls.AddRange(new Control[] { apply, cancel });
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                var values = Array.ConvertAll(controls, control => control.Value);
                ApplyCalibrationOffset(system, values);
            }
        }

        void ApplyCalibrationOffset(string system, double[] values)
        {
            if (!CanEditCalibrationOffset() || system != OffsetEditorSystem() || values.Length != 6) return;
            for (int i = 0; i < values.Length; i++)
            {
                if (double.IsNaN(values[i]) || double.IsInfinity(values[i])) return;
                double limit = Calibrator.OffsetLimit(i);
                values[i] = Math.Max(-limit, Math.Min(limit, values[i]));
            }
            var translation = new ArrayList { values[0], values[1], values[2] };
            store.Set("tracking.calibration.translation", translation);
            store.Set("tracking.calibration.rotation", new ArrayList(M.CalibrationRotation(values)));
            store.Set("tracking.calibration.targetSystem", system);
            store.Set("tracking.calibration.enabled", true);
            store.Set("tracking.calibration.manualOffset", true);
            calUse.SetSilently(true);
            engine.Calibration.ManualOffsetSaved(system);
            SaveNow();
        }

        void SetCalSelection(string setting, string serial)
        {
            if (string.IsNullOrEmpty(serial) || store.GetStr(setting, "") == serial) return;
            store.Set(setting, serial);
            ScheduleSave();
        }

        void SaveCalSelection(ComboBox combo, string setting)
        {
            CalDevice device = combo.SelectedItem as CalDevice;
            if (calFilling || device == null) return;
            SetCalSelection(setting, device.Serial);
            int last = combo.Items.Count - 1;
            if (combo.Items[last] is string) combo.Items.RemoveAt(last);
        }

        void FillCalCombos()
        {
            Calibrator cal = engine.Calibration;
            List<CalDevice> devs = cal.Devices;
            string headsetSystem = cal.HmdSystem;
            string refSel = store.GetStr(CalReferenceSetting, ""), tgtSel = store.GetStr(CalTargetSetting, "");
            string refOffline = CalOfflineLabel(refSel), tgtOffline = CalOfflineLabel(tgtSel);
            string sig = headsetSystem + "|" + refSel + "|" + tgtSel + "|" + refOffline + "|" + tgtOffline + "|" +
                string.Join("|", devs.ConvertAll(d => d.Serial + ":" + d.System + ":" + d.DisplayName).ToArray());
            if (sig == calDevSig) return;
            calDevSig = sig;
            calFilling = true;
            try
            {
                calRef.Items.Clear(); calTarget.Items.Clear();
                foreach (CalDevice d in devs)
                {
                    if (d.CanCalibrate(headsetSystem, true)) calRef.Items.Add(d);
                    else if (d.CanCalibrate(headsetSystem, false)) calTarget.Items.Add(d);
                }
                RestoreCalSelection(calRef, CalReferenceSetting, refSel, refOffline, true);
                RestoreCalSelection(calTarget, CalTargetSetting, tgtSel, tgtOffline, false);
            }
            finally { calFilling = false; }
        }

        string CalOfflineLabel(string serial)
        {
            return CalDevice.OfflineName(serial, store.GetStr("battery.devices." + VrDevice.SettingsKey(serial) + ".name", "").Trim());
        }

        void RestoreCalSelection(ComboBox combo, string setting, string serial, string offlineLabel, bool preferHeadset)
        {
            if (!string.IsNullOrEmpty(serial))
            {
                for (int i = 0; i < combo.Items.Count; i++)
                {
                    if (((CalDevice)combo.Items[i]).Serial != serial) continue;
                    combo.SelectedIndex = i;
                    return;
                }
                combo.SelectedIndex = combo.Items.Add(offlineLabel);
                return;
            }
            if (combo.Items.Count == 0) return;
            int preferred = 0;
            if (preferHeadset)
                for (int i = 0; i < combo.Items.Count; i++)
                    if (((CalDevice)combo.Items[i]).IsHmd) { preferred = i; break; }
            combo.SelectedIndex = preferred;
            SetCalSelection(setting, ((CalDevice)combo.Items[preferred]).Serial);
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
            calButton.Enabled = !cal.QuickActive;
            calQuickButton.Enabled = !cal.Busy;
            calOffsetButton.Enabled = CanEditCalibrationOffset();
            calQuickContact.Enabled = !cal.QuickActive;
            string quickText = cal.QuickActive ? "Cancel alignment" : "Select tracker";
            if (calQuickButton.Text != quickText) { calQuickButton.Text = quickText; calQuickButton.Invalidate(); }
            if (DateTime.Now < nextCalCheck) return;
            nextCalCheck = DateTime.Now.AddSeconds(2);
            FillCalCombos();
            string w = SpaceCalibrator.Running ? "Close the Space Calibrator app while OSC Stats is applying offsets." :
                       (!SpaceCalibrator.Installed ? "Install the calibration driver from Options → Tracking drivers." : "");
            if (calWarn.Text != w) { calWarn.Text = w; calWarn.Size = calWarn.PreferredSize; }
        }
        DateTime nextCalCheck = DateTime.MinValue;

        void RefreshDevices()
        {
            if (deviceView == null) return;
            trackerPowerState.Text = engine.TrackerPowerStatus;
            if (deviceView.SetDevices(engine.DeviceList, engine.VrConnected))
                deviceCard.Height = deviceView.Bottom + Theme.S(12);
            string st = !engine.VrConnected ? "SteamVR isn't running" : engine.BatteryOverlayShown ? "Showing in your headset" : "Hidden";
            if (batteryState.Text != st) { batteryState.Text = st; batteryState.Size = batteryState.PreferredSize; batteryState.Left = batteryState.Parent.Width - Theme.S(18) - batteryState.Width; }
        }

        static string CalibrationDriverButtonLabel()
        {
            return !SpaceCalibrator.ManagedInstalled ? "Install driver" : SpaceCalibrator.UpToDate ? "Repair driver" : "Update driver";
        }

        void ShowDriverInstallResult(string name, string error, string status)
        {
            try
            {
                BeginInvoke((Action)delegate
                {
                    string title = name == "Uninstall"
                        ? (error != null ? "Driver uninstall failed" : "Drivers uninstalled")
                        : name + (error != null ? " driver installation failed" : " driver");
                    PromptDialog.Ask(this, title, status, "OK");
                });
            }
            catch (InvalidOperationException) { } // The window closed during installation.
        }

        static void RefreshDriverButton(FlatButton button, string idleLabel, Engine.DriverInstall installing, Engine.DriverInstall driver)
        {
            if (button == null) return;
            button.Enabled = installing == Engine.DriverInstall.None;
            string label = installing == driver ? "Working…" : idleLabel;
            if (button.Text != label) { button.Text = label; button.Invalidate(); }
        }

        void RefreshInviteRequest()
        {
            VrcInviteRequest request = engine.Vrc.Api.ActiveInviteRequest ?? engine.Vrc.Api.ActiveInviteNotification;
            if (request != lastInvitePopup)
            {
                lastInvitePopup = request;
                if (inviteRequestPopup != null) inviteRequestPopup.Dispose();
                inviteRequestPopup = null;
                if (request != null)
                {
                    inviteRequestPopup = new InviteRequestPopup(request, accept =>
                    {
                        var incoming = request as VrcInviteNotification;
                        if (incoming != null) engine.Vrc.Api.ResolveInviteNotification(incoming, accept);
                        else engine.Vrc.Api.ResolveInviteRequest(request, accept);
                    });
                    inviteRequestPopup.Show();
                }
            }
            if (inviteRequestPopup != null && !inviteRequestPopup.IsDisposed) inviteRequestPopup.RefreshContents();
        }

        void RefreshLive()
        {
            if (engine.QuitRequested) { QuitApp(); return; }
            RefreshInviteRequest();
            if (phoneReceiverStatus != null && phoneReceiverStatus.Tag as string != engine.PhoneBridge.Status)
            {
                phoneReceiverStatus.Tag = engine.PhoneBridge.Status;
                phoneReceiverStatus.Text = engine.PhoneBridge.Status;
            }
            RefreshDiscord();
            RefreshDevices();
            RefreshTracking();
            RefreshCamera();
            RefreshChat();
            RefreshPlayspace();
            RefreshVrchat();
            RefreshStreaming();
            RefreshGames();
            Engine.DriverInstall installing = engine.InstallingDriver;
            RefreshDriverButton(calibrationInstall, CalibrationDriverButtonLabel(), installing, Engine.DriverInstall.Calibration);
            RefreshDriverButton(driversUninstall, "Uninstall drivers", installing, Engine.DriverInstall.Uninstall);
            ApplyQueuedSettings();

            // "Start with SteamVR" follows SteamVR's own startup list
            SyncSteamVrLaunchPreference();

            RefreshPreviews();
        }

        void ApplyQueuedSettings()
        {
            string req;
            bool rebuild = false;
            while (engine.UiRequests.TryDequeue(out req))
            {
                if (req.StartsWith("preference:", StringComparison.Ordinal)) ApplyRuntimePreference(req);
                else if (req == "presence") TogglePresence();
                else if (req.StartsWith("playspace:calibratedHeight:"))
                {
                    int centimeters;
                    if (int.TryParse(req.Substring(req.LastIndexOf(':') + 1), out centimeters) && centimeters == engine.Space.CalibratedHeightCentimeters)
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
        }

        void SyncSteamVrLaunchPreference()
        {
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
        }

        void RefreshPreviews()
        {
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

            bool send = store.GetBool("chatboxEnabled", true), visible = store.GetBool("overlay.startVisible", true);
            if (sendSwitch.Checked != send) sendSwitch.SetSilently(send);
            if (overlaySwitch.Checked != visible) overlaySwitch.SetSilently(visible);
            traySend.Checked = sendSwitch.Checked; trayOverlay.Checked = overlaySwitch.Checked;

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
            SetStatus(stOscStats, "OSC Stats: CPU " + ValueText(engine.AppCpu, false) + " · GPU " + ValueText(engine.AppGpu, false) +
                " · VRAM " + ValueText(engine.AppVram, true) + " · RAM " + ValueText(engine.AppRam, true), true, false);
            SetStatus(stOscTraffic, engine.OscStatus, !engine.OscStatus.Contains("error") && !engine.OscStatus.Contains("unavailable"), engine.OscStatus.Contains("error") || engine.OscStatus.Contains("unavailable"));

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
            traySend = new ToolStripMenuItem("Send to VRChat"); traySend.Click += delegate { DoShortcut("chatbox"); };
            trayOverlay = new ToolStripMenuItem("Show overlay"); trayOverlay.Click += delegate { DoShortcut("overlay"); };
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
            uiTimer.Stop();
            if (inviteRequestPopup != null) { inviteRequestPopup.Dispose(); inviteRequestPopup = null; }
            if (updatePrompt != null && !updatePrompt.IsDisposed) { closingUpdatePrompt = true; updatePrompt.Close(); updatePrompt = null; }
            try { Hotkeys.UnregisterAll(Handle); } catch { }
            if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            if (themedTrayIcon != null) { themedTrayIcon.Dispose(); themedTrayIcon = null; }
            Hide();          // disappear right away; the engine may wait ~1.5 s to clear the chatbox
            engine.Stop();
            ApplyQueuedSettings();
            if (saveTimer.Enabled) { saveTimer.Stop(); SaveNow(false); }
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
