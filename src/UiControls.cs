// Themed, custom-drawn WinForms controls for OSC Stats (C# 5).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OscStats
{
    public static class Theme
    {
        // Colors: four base colors you can customise (Options → Colors); every other shade is mixed from them.
        public const string DefAccent = "#08796C", DefBg = "#F0F4F7", DefCard = "#FFFFFF", DefText = "#192A33";
        public const string DarkAccent = "#2DD4BF", DarkBg = "#0E1316", DarkCard = "#19242C", DarkText = "#E6EEF2";
        public const string LightOverlayText = "#FFFFFF", LightOverlayBg = "#ED000000";
        public const string DarkOverlayText = "#FFFFFF", DarkOverlayBg = "#B4101018";
        public const string LightModeSetting = "ui.lightTheme";

        public static Color Bg, Header, Side, Card, CardAlt, Border, Input, Accent, AccentDim, AccentHover, Text, Muted, Off,
                            SwitchHover, ChipHover, ButtonHover, TabSelected, TabHover;
        public static Color Danger, Warn;

        static Theme() { Apply(DefAccent, DefBg, DefCard, DefText); }

        public static string ColorSection(bool light) { return light ? "lightColors" : "colors"; }
        public static string ColorPath(string path, bool light)
        {
            if (!light) return path;
            if (path.StartsWith("ui.colors.", StringComparison.Ordinal)) return "ui.lightColors." + path.Substring(10);
            if (path == "overlay.textColor") return "overlay.lightTextColor";
            if (path == "overlay.backgroundColor") return "overlay.lightBackgroundColor";
            return path;
        }

        public static Color DangerOn(Color background) { return background.GetBrightness() > 0.5f ? Color.FromArgb(170, 36, 52) : Color.FromArgb(248, 113, 113); }
        public static Color WarnOn(Color background) { return background.GetBrightness() > 0.5f ? Color.FromArgb(140, 78, 9) : Color.FromArgb(251, 191, 36); }

        public static void Apply(ConfigStore store, Control root = null, Control popup = null)
        {
            bool light = store.GetBool(LightModeSetting, true);
            Color[] old = root == null ? null : Palette();
            Apply(store.GetStr(ColorPath("ui.colors.accent", light), light ? DefAccent : DarkAccent),
                store.GetStr(ColorPath("ui.colors.background", light), light ? DefBg : DarkBg),
                store.GetStr(ColorPath("ui.colors.panels", light), light ? DefCard : DarkCard),
                store.GetStr(ColorPath("ui.colors.text", light), light ? DefText : DarkText));
            if (root != null)
            {
                Color[] current = Palette();
                Recolor(root, old, current);
                if (popup != null) Recolor(popup, old, current);
            }
        }

        static Color[] Palette()
        {
            return new[] { Bg, Header, Side, Card, CardAlt, Border, Input, Accent, AccentDim, AccentHover, Text, Muted, Off,
                SwitchHover, ChipHover, ButtonHover, TabSelected, TabHover, Danger, Warn };
        }

        static Color Replacement(Color color, Color[] old, Color[] current)
        {
            for (int i = 0; i < old.Length; i++)
                if (color.ToArgb() == old[i].ToArgb()) return current[i];
            return color;
        }

        static void Recolor(Control control, Color[] old, Color[] current)
        {
            foreach (Control child in control.Controls) Recolor(child, old, current);
            Color background = Replacement(control.BackColor, old, current);
            Color text = Replacement(control.ForeColor, old, current);
            if (background.ToArgb() != control.BackColor.ToArgb()) control.BackColor = background;
            if (text.ToArgb() != control.ForeColor.ToArgb()) control.ForeColor = text;
            Card card = control as Card;
            if (card != null) card.Fill = Replacement(card.Fill, old, current);
            control.Invalidate();
        }

        public static Color Mix(Color a, Color b, double t)
        {
            return Color.FromArgb((int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        public static Color FromHex(string s, Color def)
        {
            try
            {
                s = (s ?? "").Trim().TrimStart('#');
                if (s.Length == 8) s = s.Substring(2);
                if (s.Length != 6) return def;
                return Color.FromArgb(Convert.ToInt32(s.Substring(0, 2), 16), Convert.ToInt32(s.Substring(2, 2), 16), Convert.ToInt32(s.Substring(4, 2), 16));
            }
            catch { return def; }
        }
        public static string ToHex(Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }

        public static void Apply(string accent, string bg, string card, string text)
        {
            Accent = FromHex(accent, FromHex(DefAccent, Color.Teal));
            Bg = FromHex(bg, FromHex(DefBg, Color.Black));
            Card = FromHex(card, FromHex(DefCard, Color.DimGray));
            Text = FromHex(text, FromHex(DefText, Color.White));
            Header = Mix(Bg, Card, 0.28);
            Side = Mix(Bg, Card, 0.38);
            CardAlt = Mix(Bg, Card, 0.55);
            Border = Mix(Card, Text, 0.07);
            Input = Mix(Bg, Color.Black, 0.08);
            bool lightBackground = Bg.GetBrightness() > 0.5f;
            AccentDim = Mix(Card, Accent, lightBackground ? 0.15 : 0.30);
            AccentHover = lightBackground ? Mix(Accent, Color.Black, 0.18) : Mix(Accent, Color.White, 0.3);
            Muted = Mix(Card, Text, lightBackground ? 0.70 : 0.55);
            Off = Mix(Card, Text, 0.15);
            SwitchHover = Mix(Card, Text, 0.22);
            ChipHover = Mix(Card, Text, 0.05);
            ButtonHover = Border;
            TabSelected = Mix(Bg, Card, 0.62);
            TabHover = Mix(Bg, Card, 0.33);
            Danger = DangerOn(Bg);
            Warn = WarnOn(Bg);
        }

        public static float Scale = 1f;
        public static int S(int v) { return (int)Math.Round(v * Scale); }

        public static Font Body = new Font("Segoe UI", 9.5f);
        public static Font Small = new Font("Segoe UI", 8.5f);
        public static Font SmallBold = new Font("Segoe UI Semibold", 8f);
        public static Font Title = new Font("Segoe UI Semibold", 14f);
        public static Font Section = new Font("Segoe UI Semibold", 11.5f);
        public static Font Tab = new Font("Segoe UI Semibold", 12f);
        public static Font Brand = new Font("Segoe UI Semibold", 15f);
        public static Font Mono = new Font("Consolas", 9.5f);

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            GraphicsPath p = new GraphicsPath();
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Smooth(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        }
    }

    // Rounded card; children should use BackColor = Fill.
    public class Card : Panel
    {
        public Color Fill = Theme.Card;
        public bool Outline = true;
        public Card()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Smooth(e.Graphics);
            using (GraphicsPath p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Theme.S(10)))
            {
                using (SolidBrush b = new SolidBrush(Fill)) e.Graphics.FillPath(b, p);
                if (Outline) using (Pen pen = new Pen(Theme.Border)) e.Graphics.DrawPath(pen, p);
            }
        }
    }

    public abstract class ThemedControl : Control
    {
        protected bool hover;
        protected ThemedControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
            ForeColor = Theme.Text;
            Font = Theme.Body;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    }

    public class ToggleSwitch : ThemedControl
    {
        bool on;
        public event EventHandler CheckedChanged;
        public ToggleSwitch() { Size = new Size(Theme.S(46), Theme.S(24)); }
        public bool Checked
        {
            get { return on; }
            set { if (on == value) return; on = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); }
        }
        public void SetSilently(bool v) { on = v; Invalidate(); }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Theme.Smooth(g);
            RectangleF r = new RectangleF(1, 1, Width - 3, Height - 3);
            Color track = on ? Theme.Accent : (hover ? Theme.SwitchHover : Theme.Off);
            if (!Enabled) track = Theme.CardAlt;
            using (GraphicsPath p = Theme.Round(r, r.Height / 2)) using (SolidBrush b = new SolidBrush(track)) g.FillPath(b, p);
            float k = r.Height - Theme.S(6);
            float x = on ? r.Right - k - Theme.S(3) : r.X + Theme.S(3);
            using (SolidBrush b = new SolidBrush(on ? Theme.Bg : Theme.Text)) g.FillEllipse(b, x, r.Y + Theme.S(3), k, k);
        }
    }

    // Small toggleable chip ("CHATBOX", "OVERLAY", segmented choices).
    public class Pill : ThemedControl
    {
        bool on;
        public event EventHandler CheckedChanged;
        public bool Toggles = true;
        public Pill(string text)
        {
            Text = text; Font = Theme.SmallBold;
            Size = new Size(TextRenderer.MeasureText(text, Font).Width + Theme.S(20), Theme.S(24));
        }
        public bool Checked
        {
            get { return on; }
            set { if (on == value) return; on = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); }
        }
        protected override void OnClick(EventArgs e) { if (Toggles) Checked = !Checked; base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Theme.Smooth(g);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath p = Theme.Round(r, Theme.S(6)))
            {
                Color fill = on ? Theme.AccentDim : (hover ? Theme.ChipHover : Theme.CardAlt);
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                using (Pen pen = new Pen(on ? Theme.Accent : Theme.Border)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, on ? Theme.Accent : (ForeColor != Theme.Text ? ForeColor : Theme.Muted),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    public class FlatButton : ThemedControl
    {
        public bool Primary;
        internal bool DecisionStyle;
        Image image;
        public Image Image { get { return image; } set { image = value; Invalidate(); } }
        public FlatButton(string text, bool primary)
        {
            Text = text; Primary = primary; Font = primary ? Theme.SmallBold : Theme.Small;
            Size = new Size(TextRenderer.MeasureText(text, Font).Width + Theme.S(24), Theme.S(28));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Theme.Smooth(g);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color fill = Primary ? (hover ? Theme.AccentHover : Theme.Accent) : (hover ? Theme.ButtonHover : Theme.CardAlt);
            if (DecisionStyle)
            {
                fill = Primary ? DecisionColors.Accent : DecisionColors.Button;
                if (hover) fill = Theme.Mix(fill, Color.White, .12);
            }
            using (GraphicsPath p = Theme.Round(r, Theme.S(6)))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                if (!Primary) using (Pen pen = new Pen(DecisionStyle ? DecisionColors.Border : Theme.Border)) g.DrawPath(pen, p);
            }
            if (image != null)
            {
                int side = Math.Min(Width, Height) - Theme.S(6);
                int height = side * image.Height / image.Width;
                g.DrawImage(image, (Width - side) / 2, (Height - height) / 2, side, height);
                return;
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, DecisionStyle ? DecisionColors.Text : Primary ? Theme.Bg : (Enabled ? ForeColor : Theme.Muted),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    // Slider with a number box for exact values. When the range goes below and above zero, zero sits in
    // the middle (marked), and the fill runs from zero to the handle. Drag, click, mouse wheel or
    // arrow keys (one step); double-click puts it back to zero.
    public class ValueSlider : ThemedControl
    {
        readonly NumericUpDown box;
        double min, max, step, val;
        bool dragging, syncing;
        public event EventHandler ValueChanged;

        public ValueSlider(double min, double max, double step, int decimals, double value)
        {
            this.min = min; this.max = max; this.step = step;
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            Size = new Size(Theme.S(360), Theme.S(30));
            box = Ui.Number(value, min, max, step, decimals);
            box.Width = Theme.S(76);
            box.Location = new Point(Width - box.Width, (Height - box.Height) / 2);
            box.Anchor = AnchorStyles.Right;
            box.Cursor = Cursors.IBeam;
            box.ValueChanged += delegate { if (!syncing) SetValue((double)box.Value, true); };
            Controls.Add(box);
            val = Clip(value);
        }

        public double Value { get { return val; } set { SetValue(value, true); } }
        public void SetSilently(double v) { SetValue(v, false); }
        internal void SetMaximum(double maximum, double value)
        {
            if (max == maximum) return;
            max = maximum;
            syncing = true;
            try { box.Maximum = (decimal)maximum; } finally { syncing = false; }
            SetSilently(value);
        }

        double Clip(double v) { return Math.Max(min, Math.Min(max, v)); }

        void SetValue(double v, bool notify)
        {
            v = Clip(v);
            if (step > 0) v = Math.Round(v / step) * step;
            v = Clip(Math.Round(v, 6));
            bool changed = v != val;
            val = v;
            syncing = true;
            try { decimal d = (decimal)v; if (box.Value != d) box.Value = Math.Max(box.Minimum, Math.Min(box.Maximum, d)); } finally { syncing = false; }
            Invalidate();
            if (changed && notify && ValueChanged != null) ValueChanged(this, EventArgs.Empty);
        }

        RectangleF Track
        {
            get
            {
                float k = Theme.S(9);
                return new RectangleF(k, Height / 2f - Theme.S(3), Math.Max(10, box.Left - Theme.S(14) - k * 2), Theme.S(6));
            }
        }
        float XFor(double v) { RectangleF t = Track; return t.X + (float)((v - min) / (max - min)) * t.Width; }
        double ValueAt(int x) { RectangleF t = Track; return min + (max - min) * Math.Max(0, Math.Min(1, (x - t.X) / t.Width)); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button == MouseButtons.Left && e.X < box.Left - Theme.S(4)) { dragging = true; Capture = true; SetValue(ValueAt(e.X), true); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseMove(MouseEventArgs e) { if (dragging) SetValue(ValueAt(e.X), true); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; Capture = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            if (e.X < box.Left - Theme.S(4)) SetValue(min <= 0 && max >= 0 ? 0 : min, true);
            base.OnMouseDoubleClick(e);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (!Focused) { base.OnMouseWheel(e); return; }   // only after clicking it; otherwise the page scrolls
            SetValue(val + (e.Delta > 0 ? step : -step), true);
            HandledMouseEventArgs h = e as HandledMouseEventArgs; if (h != null) h.Handled = true;   // don't scroll the page too
        }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) { SetValue(val - step, true); e.Handled = true; }
            if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) { SetValue(val + step, true); e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Theme.Smooth(g);
            RectangleF t = Track;
            using (GraphicsPath p = Theme.Round(t, t.Height / 2)) using (SolidBrush b = new SolidBrush(Theme.Off)) g.FillPath(b, p);
            bool centred = min < 0 && max > 0;
            float from = XFor(centred ? 0 : min), to = XFor(val);
            RectangleF fill = new RectangleF(Math.Min(from, to), t.Y, Math.Abs(to - from), t.Height);
            if (fill.Width > 0.5f)
                using (GraphicsPath p = Theme.Round(fill, t.Height / 2)) using (SolidBrush b = new SolidBrush(Enabled ? Theme.Accent : Theme.Muted)) g.FillPath(b, p);
            if (centred)
                using (Pen pen = new Pen(Theme.Muted, Math.Max(1, Theme.S(2))))
                    g.DrawLine(pen, XFor(0), t.Y - Theme.S(5), XFor(0), t.Bottom + Theme.S(5));
            float r = Theme.S(dragging || hover || Focused ? 9 : 8);
            using (SolidBrush b = new SolidBrush(Theme.Text)) g.FillEllipse(b, to - r, t.Y + t.Height / 2 - r, r * 2, r * 2);
            if (Focused) using (Pen pen = new Pen(Theme.Accent, Math.Max(1, Theme.S(2)))) g.DrawEllipse(pen, to - r, t.Y + t.Height / 2 - r, r * 2, r * 2);
        }
    }

    // Live list of SteamVR devices (Devices tab): per row a type tag, a name box (your own name; empty = SteamVR's
    // name, shown greyed), the battery bar and %, and a switch for showing it on the battery overlay.
    public class DeviceListView : Control
    {
        System.Collections.Generic.List<VrDevice> devs = new System.Collections.Generic.List<VrDevice>();
        string empty = "SteamVR isn't running.";
        string sig = "", keys = null;
        sealed class DeviceRow
        {
            public TextBox Name;
            public ToggleSwitch Show;
            public FlatButton Power;
        }
        readonly System.Collections.Generic.List<DeviceRow> rows = new System.Collections.Generic.List<DeviceRow>();
        bool powerColumn;
        public int RowH { get { return Theme.S(46); } }

        // the window supplies these: saved name / on-off per device key, and saves changes
        public Func<VrDevice, string> GetName;
        public Func<VrDevice, bool> GetShow;
        public Action<VrDevice, string> NameChanged;
        public Action<VrDevice, bool> ShowChanged;
        public Action<VrDevice> PowerOff;

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        public DeviceListView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card; Font = Theme.Body; Height = RowH;
        }

        const int PowerWidth = 84;
        int ToggleX { get { return Width - Theme.S(46); } }
        int PowerX { get { return ToggleX - Theme.S(PowerWidth + 12); } }
        int PctW { get { return Theme.S(54); } }
        int BarW { get { return Math.Min(Theme.S(150), Math.Max(Theme.S(56), Width / 6)); } }
        int BarX { get { return (powerColumn ? PowerX : ToggleX) - Theme.S(26) - PctW - BarW; } }

        // returns true when the height changed
        public bool SetDevices(System.Collections.Generic.List<VrDevice> list, bool steamVr)
        {
            // rebuild the name boxes / switches only when the set of devices changes (not while you type)
            System.Text.StringBuilder k = new System.Text.StringBuilder(steamVr ? "1" : "0");
            foreach (VrDevice d in list) k.Append('|').Append(d.Key).Append(':').Append(d.CanPowerOff);
            bool rebuild = k.ToString() != keys;
            System.Text.StringBuilder s = new System.Text.StringBuilder(k.ToString());
            foreach (VrDevice d in list) s.Append('|').Append(d.Percent).Append(d.Charging).Append(d.Show);
            if (!rebuild && s.ToString() == sig) return false;
            sig = s.ToString();
            devs = list;
            powerColumn = list.Exists(d => d.CanPowerOff);
            empty = steamVr ? "No devices with a battery are connected." : "SteamVR isn't running.";
            int h = Math.Max(1, devs.Count) * RowH;
            bool changed = h != Height;
            Height = h;
            if (rebuild) { keys = k.ToString(); BuildRows(); }
            else
                for (int i = 0; i < devs.Count; i++)
                    rows[i].Show.SetSilently(GetShow != null ? GetShow(devs[i]) : devs[i].Show);
            Invalidate();
            return changed;
        }

        void BuildRows()
        {
            SuspendLayout();
            foreach (DeviceRow row in rows)
            {
                row.Name.Dispose(); row.Show.Dispose();
                if (row.Power != null) row.Power.Dispose();
            }
            rows.Clear();
            for (int i = 0; i < devs.Count; i++)
            {
                VrDevice d = devs[i];
                int y = i * RowH;
                TextBox name = Ui.TextBox(GetName != null ? GetName(d) : "");
                name.Width = Math.Max(Theme.S(64), BarX - Theme.S(70));
                name.Location = new Point(Theme.S(56), y + (RowH - name.Height) / 2);
                name.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                Controls.Add(name);
                name.HandleCreated += delegate { SendMessage(name.Handle, 0x1501, (IntPtr)1, d.DefaultName ?? d.Name); };   // greyed hint: SteamVR's name
                if (name.IsHandleCreated) SendMessage(name.Handle, 0x1501, (IntPtr)1, d.DefaultName ?? d.Name);
                name.TextChanged += delegate { if (NameChanged != null) NameChanged(d, name.Text.Trim()); };
                ToggleSwitch sw = new ToggleSwitch();
                sw.SetSilently(GetShow != null ? GetShow(d) : d.Show);
                sw.Location = new Point(ToggleX, y + (RowH - sw.Height) / 2);
                sw.CheckedChanged += delegate { if (ShowChanged != null) ShowChanged(d, sw.Checked); };
                sw.AccessibleName = "Show " + d.Name + " on the battery overlay";
                FlatButton power = null;
                if (d.CanPowerOff)
                {
                    power = new FlatButton("Turn off", false) { Width = Theme.S(PowerWidth), Height = Theme.S(30), AccessibleName = "Turn off " + d.Name };
                    power.Location = new Point(PowerX, y + (RowH - power.Height) / 2);
                    power.Click += delegate { if (PowerOff != null) PowerOff(d); };
                    Controls.Add(power);
                }
                Controls.Add(sw);
                rows.Add(new DeviceRow { Name = name, Show = sw, Power = power });
            }
            ResumeLayout();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // keep the switches on the right edge and the name boxes up to the bar
            foreach (DeviceRow row in rows)
            {
                row.Name.Width = Math.Max(Theme.S(64), BarX - Theme.S(70));
                row.Show.Left = ToggleX;
                if (row.Power != null) row.Power.Left = PowerX;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Theme.Smooth(g);
            g.Clear(BackColor);
            if (devs.Count == 0) { TextRenderer.DrawText(g, empty, Font, new Point(0, Theme.S(10)), Theme.Muted); return; }
            for (int i = 0; i < devs.Count; i++)
            {
                VrDevice d = devs[i];
                int y = i * RowH;
                if (i > 0) using (Pen p = new Pen(Theme.Border)) g.DrawLine(p, 0, y, Width, y);
                string kind = d.Kind == "headset" ? "HMD" : d.Kind == "left" ? "L" : d.Kind == "right" ? "R" : d.Kind == "tracker" ? "TRK" : "DEV";
                Rectangle tag = new Rectangle(0, y + (RowH - Theme.S(26)) / 2, Theme.S(44), Theme.S(26));
                using (GraphicsPath p = Theme.Round(new RectangleF(tag.X + 0.5f, tag.Y + 0.5f, tag.Width - 1.5f, tag.Height - 1.5f), Theme.S(6)))
                {
                    using (SolidBrush b = new SolidBrush(Theme.CardAlt)) g.FillPath(b, p);
                    using (Pen pen = new Pen(Theme.Border)) g.DrawPath(pen, p);
                }
                TextRenderer.DrawText(g, kind, Theme.SmallBold, tag, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                // (the name box sits between the tag and the bar)
                // bar + percent, then the overlay switch on the right
                RectangleF bar = new RectangleF(BarX, y + RowH / 2f - Theme.S(5), BarW, Theme.S(10));
                using (GraphicsPath p = Theme.Round(bar, bar.Height / 2)) using (SolidBrush b = new SolidBrush(Theme.Off)) g.FillPath(b, p);
                if (d.HasBattery && d.Battery > 0.01f)
                {
                    RectangleF f = new RectangleF(bar.X, bar.Y, Math.Max(bar.Height, bar.Width * d.Battery), bar.Height);
                    using (GraphicsPath p = Theme.Round(f, bar.Height / 2)) using (SolidBrush b = new SolidBrush(Devices.LevelColor(d))) g.FillPath(b, p);
                }
                if (d.Charging) TextRenderer.DrawText(g, "⚡", Theme.SmallBold, new Rectangle((int)bar.X, y + Theme.S(2), (int)bar.Width, Theme.S(14)), Devices.LevelColor(d), TextFormatFlags.HorizontalCenter);
                TextRenderer.DrawText(g, d.HasBattery ? d.Percent + "%" : "—", Theme.Body, new Rectangle((int)bar.Right + Theme.S(4), y, PctW, RowH),
                    d.HasBattery ? Devices.LevelColor(d) : Theme.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
        }
    }

    // Header tab with an accent underline when selected.
    public class TabButton : ThemedControl
    {
        public bool Selected;
        public bool Vertical;   // a row in the left navigation rail instead of a tab in the header
        public TabButton(string text)
        {
            Text = text; Font = Theme.Tab;
            Size = new Size(TextRenderer.MeasureText(text, Font).Width + Theme.S(26), Theme.S(64));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Theme.Smooth(g);
            if (Vertical)
            {
                g.Clear(Parent != null ? Parent.BackColor : Theme.Side);
                if (Selected || hover)
                    using (GraphicsPath p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Theme.S(8)))
                    using (SolidBrush b = new SolidBrush(Selected ? Theme.TabSelected : Theme.TabHover))
                        g.FillPath(b, p);
                if (Selected)
                    using (GraphicsPath p = Theme.Round(new RectangleF(Theme.S(4), Theme.S(10), Theme.S(4), Height - Theme.S(20)), Theme.S(2)))
                    using (SolidBrush b = new SolidBrush(Theme.Accent))
                        g.FillPath(b, p);
                TextRenderer.DrawText(g, Text, Font, new Rectangle(Theme.S(18), 0, Width - Theme.S(22), Height), Selected ? Theme.Text : Theme.Muted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                return;
            }
            if (Selected || hover)
                using (SolidBrush b = new SolidBrush(Selected ? Theme.TabSelected : Theme.TabHover))
                    g.FillRectangle(b, ClientRectangle);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Selected ? Theme.Text : Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (Selected)
                using (SolidBrush b = new SolidBrush(Theme.Accent))
                    g.FillRectangle(b, Theme.S(14), Height - Theme.S(3), Width - Theme.S(28), Theme.S(3));
        }
    }

    // Rounded colored tile with a short glyph (e.g. "CPU").
    public class IconTile : Control
    {
        public Color Tint;
        public IconTile(string text, Color tint)
        {
            Text = text; Tint = tint;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(Theme.S(46), Theme.S(46));
            Font = new Font("Segoe UI Semibold", 9f);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Theme.Smooth(g);
            g.Clear(Parent != null ? ((Parent is Card) ? ((Card)Parent).Fill : Parent.BackColor) : Theme.Card);
            using (GraphicsPath p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Theme.S(10)))
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(40, Tint))) g.FillPath(b, p);
                using (Pen pen = new Pen(Color.FromArgb(120, Tint))) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Tint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    public static class Ui
    {
        internal static Bitmap LoadDiscordSymbol()
        {
            using (Stream stream = typeof(Ui).Assembly.GetManifestResourceStream("OscStats.discord-symbol.png"))
            using (Image image = Image.FromStream(stream))
                return new Bitmap(image);
        }

        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);
        public static Label Label(string text, Font font, Color color)
        {
            Label l = new Label();
            l.Text = text; l.Font = font; l.ForeColor = color; l.AutoSize = true; l.BackColor = Color.Transparent;
            return l;
        }

        public static TextBox TextBox(string text)
        {
            TextBox t = new TextBox();
            t.Text = text; t.BorderStyle = BorderStyle.FixedSingle; t.BackColor = Theme.Input; t.ForeColor = Theme.Text; t.Font = Theme.Body;
            return t;
        }

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string appName, string idList);

        // Windows' own dark look for a native control (dropdowns, spin arrows) when the app theme is dark
        public static void DarkNative(Control c, string theme)
        {
            if (Theme.Bg.GetBrightness() >= 0.5f) return;
            EventHandler apply = delegate { try { SetWindowTheme(c.Handle, theme, null); } catch { } };
            if (c.IsHandleCreated) apply(c, EventArgs.Empty); else c.HandleCreated += apply;
        }

        public static NumericUpDown Number(double value, double min, double max, double step, int decimals)
        {
            NumericUpDown n = new NumericUpDown();
            n.DecimalPlaces = decimals; n.Increment = (decimal)step;
            n.Minimum = (decimal)min; n.Maximum = (decimal)max;
            n.Value = (decimal)Math.Max(min, Math.Min(max, value));
            n.BorderStyle = BorderStyle.FixedSingle; n.BackColor = Theme.Input; n.ForeColor = Theme.Text; n.Font = Theme.Body;
            n.Width = Theme.S(90); n.TextAlign = HorizontalAlignment.Right;
            n.BorderStyle = BorderStyle.None;
            DarkNative(n, "DarkMode_Explorer");
            if (n.Controls.Count > 0) DarkNative(n.Controls[0], "DarkMode_Explorer");   // the up / down arrows
            return n;
        }

        public static ComboBox Combo(string[] items, int selected)
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList; c.FlatStyle = FlatStyle.Standard;
            DarkNative(c, "DarkMode_CFD");
            c.BackColor = Theme.Input; c.ForeColor = Theme.Text; c.Font = Theme.Body;
            c.Items.AddRange(items);
            if (items.Length > 0) c.SelectedIndex = Math.Max(0, Math.Min(items.Length - 1, selected));
            c.Width = Theme.S(160);
            return c;
        }

        public static Icon MakeIcon(int size)
        {
            return MakeIcon(size, Theme.Accent, Theme.Bg);
        }

        // Window/taskbar and notification-area icons use the user's colors, rather than the
        // executable's fixed fallback icon. Clone before destroying the temporary native HICON.
        public static Icon MakeIcon(int size, Color accent, Color background)
        {
            using (Bitmap bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    Theme.Smooth(g); g.Clear(Color.Transparent);
                    using (GraphicsPath p = Theme.Round(new RectangleF(0, 0, size - 1, size - 1), size * 0.22f))
                    using (SolidBrush b = new SolidBrush(accent)) g.FillPath(b, p);
                    float w = size * 0.14f, gap = size * 0.07f, x = size * 0.2f, bottom = size * 0.8f;
                    float[] h = { 0.3f, 0.5f, 0.42f };
                    using (SolidBrush b = new SolidBrush(background))
                        for (int i = 0; i < 3; i++) g.FillRectangle(b, x + i * (w + gap), bottom - size * h[i], w, size * h[i]);
                }
                IntPtr hicon = bmp.GetHicon();
                try { using (Icon borrowed = Icon.FromHandle(hicon)) return (Icon)borrowed.Clone(); }
                finally { DestroyIcon(hicon); }
            }
        }
    }
}
