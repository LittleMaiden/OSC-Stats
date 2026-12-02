// The OSC Stats panel inside the SteamVR dashboard (icon in the apps bar). Drawn with GDI+,
// clicked with the controller laser (SteamVR sends mouse events). One tab per tab of the window:
// Stats, Overlay, Devices, Tracking, Discord, Options. Uses your colors (Options → Colors). (C# 5)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

namespace OscStats
{
    // Everything the panel shows; built by the engine.
    public class DashState
    {
        // colors
        public string ColAccent = Theme.DefAccent, ColBg = Theme.DefBg, ColCard = Theme.DefCard, ColText = Theme.DefText;
        // Stats
        public bool ChatboxOn, OverlayVisible, Paused, AutoLaunch, AutoLaunchKnown;
        public string OutputMode = "both", Attach = "hmd";
        public string ChatboxPreview = "", StatusLine = "";
        public List<string> ModuleTitles = new List<string>();
        public List<bool> ModuleEnabled = new List<bool>();
        // Overlay
        public bool OvFit; public int OvOpacity = 100; public double OvWidth = 0.17; public string OverlayPreview = "";
        // Devices
        public List<VrDevice> Devices = new List<VrDevice>();
        public bool BatShow, BatRight, BatLow; public int BatWarn = 20;
        // Tracking
        public bool SmoothOn; public int SmoothHmd, SmoothCtrl, SmoothTrk; public string SmoothStatus = "";
        public string CalStatus = "", CalRef = "", CalTarget = "";
        public bool CalBusy, CalEnabled, CalContinuous, CalHide;
        public int CalCheck = 5; public double CalMm = 5;
        public bool LossOn; public string LossStatus = ""; public int LossStrength = 100;
        // Discord
        public bool DcMuted, DcDeafened, DcPttActive, DcTalking, DcPtt, DcAutoPtt, DcPttFollowsSteamVr, DcPopups, DcEmotes, DcRpc;
        public string DcPopupStatus = "", DcVoiceStatus = "";
        // Chat
        public bool ChatListen, ChatToChatbox, ChatTranslate, StatusOn;
        public string ChatTo = "", ChatSpeechStatus = "", ChatPartial = "", StatusNow = "", ChatProvider = "", ChatMic = "";
        public List<string> ChatLines = new List<string>();
        public List<string> ChatMics = new List<string>();   // "Windows default" + every microphone
        public int StatusSeconds = 10, StatusCount, SpeechConf = 50;
        // Playspace
        public bool SpDrag, SpGravity, SpHideBoundary, SpCenter; public double SpSens = 1, SpGrav = 9.8, SpBedH = 0.6; public bool SpBed;
        public bool SpCalActive, SpTriggerDetected, SpStandPhase, SpAutoHeight; public int SpCalProgress;
        public string SpStatus = "", SpFloor = ""; public double SpMeasuredHeight = double.NaN;
        // VRChat
        public bool VcRelaunch, VcAvatar, VcLoggedIn, VcAutoInvite, VcReply, VcAccept; public double VcEye = double.NaN; public int VcWhitelistCount;
        public string VcRelaunchStatus = "", VcLastWorld = "", VcAvatarStatus = "", VcAccount = "", VcInviteStatus = "";
        public bool VcHeightOn; public double VcHeightMeters = 1.6;
        public List<string> VcFriends = new List<string>();   // "usr_...|Display name"
        public List<string> VcWhitelist = new List<string>();
        public string VcFriendsStatus = "";
        // Options
        public bool CheckUpdates, UpdatePrompt; public string Version = "", UpdateStatus = "", UpdateTag = "", UpdateNotes = "";

        public string Sig()
        {
            System.Text.StringBuilder b = new System.Text.StringBuilder();
            foreach (object o in new object[] { ColAccent, ColBg, ColCard, ColText, ChatboxOn, OverlayVisible, Paused, AutoLaunch, OutputMode, Attach,
                ChatboxPreview, StatusLine, string.Join(",", ModuleTitles.ToArray()), string.Join(",", ModuleEnabled.ConvertAll(x => x ? "1" : "0").ToArray()),
                OvFit, OvOpacity, OvWidth, OverlayPreview, BatShow, BatRight, BatLow, BatWarn,
                SmoothOn, SmoothHmd, SmoothCtrl, SmoothTrk, SmoothStatus, CalStatus, CalRef, CalTarget, CalBusy, CalEnabled, CalContinuous, CalHide,
                CalCheck, CalMm, LossOn, LossStatus, LossStrength, DcMuted, DcDeafened, DcPttActive, DcTalking, DcPtt, DcAutoPtt, DcPttFollowsSteamVr, DcPopups, DcEmotes, DcRpc, DcPopupStatus, DcVoiceStatus,
                CheckUpdates, Version, UpdateStatus, UpdatePrompt, UpdateTag, UpdateNotes, ChatListen, ChatToChatbox, ChatTranslate, StatusOn, ChatTo, ChatSpeechStatus, ChatPartial, StatusNow, ChatProvider, ChatMic,
                string.Join("¦", ChatLines.ToArray()), string.Join("¦", ChatMics.ToArray()), StatusSeconds, StatusCount, SpeechConf, SpDrag, SpGravity, SpHideBoundary, SpCenter, SpSens, SpGrav, SpStatus, SpFloor, SpMeasuredHeight, SpBed, SpBedH, SpCalActive, SpTriggerDetected, SpStandPhase, SpAutoHeight, SpCalProgress,
                VcRelaunch, VcAvatar, VcLoggedIn, VcAutoInvite, VcReply, VcAccept, VcEye, VcWhitelistCount, VcRelaunchStatus, VcLastWorld, VcAvatarStatus, VcAccount, VcInviteStatus, VcHeightOn, VcHeightMeters,
                string.Join("¦", VcFriends.ToArray()), string.Join("¦", VcWhitelist.ToArray()), VcFriendsStatus })
                b.Append(o).Append('|');
            foreach (VrDevice d in Devices) b.Append(d.Name).Append(d.Percent).Append(d.Charging).Append(d.Show).Append(';');
            return b.ToString();
        }
    }

    public class VrDashboard
    {
        public const int W = 1280, H = 812;
        const float ContentY = 52;   // pages are drawn 52 px lower than their layout coordinates (room for the tab row)
        readonly List<KeyValuePair<RectangleF, string>> hits = new List<KeyValuePair<RectangleF, string>>();
        float oy;                    // offset of what's being drawn right now (0 = header, ContentY = page)
        PointF mouse = new PointF(-1, -1);
        string pressed;
        public readonly Queue<string> Actions = new Queue<string>();
        public bool Dirty = true;
        DateTime quitArmedUntil = DateTime.MinValue, clearArmedUntil = DateTime.MinValue;
        bool wasArmed;
        bool spaceHelpOpen;

        public static readonly string[][] Pages = {
            new[] { "stats", "STATS" }, new[] { "overlay", "OVERLAY" }, new[] { "devices", "DEVICES" },
            new[] { "tracking", "TRACKING" }, new[] { "playspace", "PLAYSPACE" }, new[] { "chat", "CHAT" }, new[] { "vrchat", "VRCHAT" }, new[] { "discord", "DISCORD" }, new[] { "options", "OPTIONS" } };
        public string Page = "stats";

        // The close / clear buttons disarm themselves after 4 s; tells the engine to redraw when that happens.
        public void Tick()
        {
            bool armed = DateTime.Now < quitArmedUntil || DateTime.Now < clearArmedUntil;
            if (armed != wasArmed) { wasArmed = armed; Dirty = true; }
        }

        // colors: from your settings (same mix as the window)
        static Color Bg, Card, CardHover, Border, Accent, AccentDim, Text, Muted, Off;
        static readonly Color Warn = Color.FromArgb(251, 191, 36), Danger = Color.FromArgb(248, 113, 113);
        static string colorSig;
        static void UseColors(DashState s)
        {
            string sig = s.ColAccent + s.ColBg + s.ColCard + s.ColText;
            if (sig == colorSig) return;
            colorSig = sig;
            Accent = Theme.FromHex(s.ColAccent, Theme.FromHex(Theme.DefAccent, Color.Teal));
            Bg = Theme.FromHex(s.ColBg, Theme.FromHex(Theme.DefBg, Color.Black));
            Card = Theme.FromHex(s.ColCard, Theme.FromHex(Theme.DefCard, Color.DimGray));
            Text = Theme.FromHex(s.ColText, Theme.FromHex(Theme.DefText, Color.White));
            CardHover = Theme.Mix(Card, Text, 0.05);
            Border = Theme.Mix(Card, Text, 0.07);
            AccentDim = Theme.Mix(Card, Accent, 0.3);
            Muted = Theme.Mix(Card, Text, 0.55);
            Off = Theme.Mix(Card, Text, 0.15);
        }

        // ---- sliders (Tracking page): drag with the laser; the value shows right away, then follows the saved setting
        readonly Dictionary<string, RectangleF> sliderRects = new Dictionary<string, RectangleF>();
        readonly Dictionary<string, KeyValuePair<int, DateTime>> sliderOverride = new Dictionary<string, KeyValuePair<int, DateTime>>();
        string dragSlider;
        RectangleF colorWheelScreen;
        bool dragColorWheel;
        string wheelHex;
        DateTime wheelSentAt = DateTime.MinValue;
        static Bitmap colorWheel;

        void SliderAt(float x)
        {
            RectangleF r;
            if (dragSlider == null || !sliderRects.TryGetValue(dragSlider, out r)) return;
            int steps = dragSlider == "vrcheight" ? 995 : dragSlider == "calheight" ? 200 : 100;
            int v = (int)Math.Round(Math.Max(0, Math.Min(1, (x - r.X) / r.Width)) * steps);
            KeyValuePair<int, DateTime> cur;
            if (sliderOverride.TryGetValue(dragSlider, out cur) && cur.Key == v) return;
            sliderOverride[dragSlider] = new KeyValuePair<int, DateTime>(v, DateTime.Now);
            lock (Actions) Actions.Enqueue(dragSlider == "vrcheight" ? "dash:vrc:heightset:" + v : dragSlider == "calheight" ? "dash:cal:height:" + v : dragSlider == "lossstr" ? "dash:loss:strset:" + v : "dash:smooth:" + dragSlider + ":" + v);
            Dirty = true;
        }
        int SliderValue(string name, int saved)
        {
            KeyValuePair<int, DateTime> o;
            if (sliderOverride.TryGetValue(name, out o) && (DateTime.Now - o.Value).TotalSeconds < 3 && o.Key != saved) return o.Key;
            return saved;
        }

        // ---- input (pixel coordinates, origin top-left)
        // Only redraw when the laser moves onto a different control (redrawing on every move made it flicker).
        public void MouseMove(float x, float y)
        {
            string before = HitAt(mouse);
            mouse = new PointF(x, y);
            if (dragSlider != null) { SliderAt(x); return; }
            if (dragColorWheel) { ColorWheelAt(x, y, false); return; }
            if (HitAt(mouse) != before) Dirty = true;
        }
        public void MouseDown(float x, float y)
        {
            mouse = new PointF(x, y); pressed = HitAt(mouse); Dirty = true;
            if (pressed != null && pressed.StartsWith("slider:")) { dragSlider = pressed.Substring(7); SliderAt(x); }
            else if (pressed == "colorwheel") { dragColorWheel = true; ColorWheelAt(x, y, true); }
        }
        public void MouseUp(float x, float y)
        {
            mouse = new PointF(x, y);
            if (dragSlider != null) { SliderAt(x); dragSlider = null; pressed = null; Dirty = true; return; }
            if (dragColorWheel) { ColorWheelAt(x, y, true); dragColorWheel = false; pressed = null; Dirty = true; return; }
            string a = HitAt(mouse);
            if (a == "arm-quit" && a == pressed) quitArmedUntil = DateTime.Now.AddSeconds(4);   // handled here, no action
            else if (a == "arm-clear" && a == pressed) clearArmedUntil = DateTime.Now.AddSeconds(4);
            else if (a != null && a == pressed && a.StartsWith("page:")) { Page = a.Substring(5); openMenu = null; }
            else if (a != null && a == pressed && a.StartsWith("menu:"))
            {
                string menu = a.Substring(5);
                if (a == "menu:close" || openMenu == menu) openMenu = null;
                else { openMenu = menu; if (menu == "friends") { friendOffset = 0; friendScrollRemainder = 0; } }
            }
            else if (a == "friendpage:prev" && a == pressed) friendOffset = Math.Max(0, friendOffset - 5);
            else if (a == "friendpage:next" && a == pressed) friendOffset += 5;
            else if (a == "space-help" && a == pressed) spaceHelpOpen = true;
            else if (a == "space-help-close" && a == pressed) spaceHelpOpen = false;
            else if (a != null && a == pressed && a.StartsWith("dash:chat:mic:set:")) { openMenu = null; lock (Actions) Actions.Enqueue(a); }
            else if (a != null && a == pressed && a.StartsWith("dash:vrc:friend:")) { lock (Actions) Actions.Enqueue(a); }
            else if (a != null && a == pressed) { if (a == "cal:clear") clearArmedUntil = DateTime.MinValue; lock (Actions) Actions.Enqueue(a); }
            pressed = null; Dirty = true;
        }
        public void MouseLeave() { if (HitAt(mouse) != null) Dirty = true; mouse = new PointF(-1, -1); pressed = null; dragSlider = null; dragColorWheel = false; }

        void ColorWheelAt(float x, float y, bool force)
        {
            if (colorWheelScreen.Width <= 0) return;
            double dx = x - (colorWheelScreen.X + colorWheelScreen.Width / 2), dy = y - (colorWheelScreen.Y + colorWheelScreen.Height / 2);
            double radius = colorWheelScreen.Width / 2, distance = Math.Sqrt(dx * dx + dy * dy);
            double saturation = Math.Min(1, distance / radius);
            double hue = Math.Atan2(dy, dx) * 180 / Math.PI; if (hue < 0) hue += 360;
            Color c = FromHsv(hue, saturation, 1);
            string hex = string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
            wheelHex = hex; Dirty = true;
            if (!force && (DateTime.Now - wheelSentAt).TotalMilliseconds < 70) return;
            wheelSentAt = DateTime.Now;
            lock (Actions) Actions.Enqueue("dash:opt:accent:" + hex);
        }

        // SteamVR sends controller touchpad/thumbstick scrolling as overlay scroll events.
        // Move one friend per notch/gesture so the dropdown behaves like a normal scrolling list.
        public void MouseScroll(float delta, bool smooth)
        {
            if (openMenu != "friends" || delta == 0) return;
            int rows;
            if (smooth)
            {
                friendScrollRemainder += delta;
                rows = (int)(Math.Abs(friendScrollRemainder) / 0.25f);
                if (rows == 0) return;
                delta = friendScrollRemainder;
                friendScrollRemainder -= Math.Sign(friendScrollRemainder) * rows * 0.25f;
            }
            else rows = Math.Max(1, (int)Math.Round(Math.Abs(delta)));
            friendOffset = Math.Max(0, friendOffset + (delta > 0 ? -rows : rows));
            Dirty = true;
        }

        // Redraw only if something on the panel changed since the last draw.
        string lastSig;
        public bool Changed(DashState s)
        {
            string sig = Page + "|" + openMenu + "|" + friendOffset + "|" + s.Sig();
            if (sig == lastSig) return false;
            lastSig = sig;
            return true;
        }

        string HitAt(PointF p)
        {
            foreach (KeyValuePair<RectangleF, string> h in hits) if (h.Key.Contains(p)) return h.Value;
            return null;
        }
        RectangleF Screen(RectangleF r) { return new RectangleF(r.X, r.Y + oy, r.Width, r.Height); }
        void AddHit(RectangleF r, string action) { hits.Add(new KeyValuePair<RectangleF, string>(Screen(r), action)); }
        // a dropdown is drawn over the page, so its hits are checked first
        void AddHitTop(RectangleF r, string action) { hits.Insert(0, new KeyValuePair<RectangleF, string>(Screen(r), action)); }
        string openMenu;   // the dropdown that's open ("mic" / "friends"), or null
        int friendOffset;
        float friendScrollRemainder;
        public bool FriendsMenuOpen { get { return Page == "vrchat" && openMenu == "friends"; } }
        bool Hover(RectangleF r) { return Screen(r).Contains(mouse); }

        // ---- drawing
        public Bitmap Render(DashState s)
        {
            UseColors(s);
            hits.Clear();
            Bitmap bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            using (Font title = new Font("Segoe UI Semibold", 30f, GraphicsUnit.Pixel))
            using (Font section = new Font("Segoe UI Semibold", 22f, GraphicsUnit.Pixel))
            using (Font body = new Font("Segoe UI", 24f, GraphicsUnit.Pixel))
            using (Font small = new Font("Segoe UI", 19f, GraphicsUnit.Pixel))
            using (Font pill = new Font("Segoe UI Semibold", 19f, GraphicsUnit.Pixel))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Bg);
                oy = 0;

                // header
                DrawIcon(g, new RectangleF(36, 24, 52, 52));
                g.DrawString("OSC Stats", title, Brush(Text), 102, 28);
                // close button: first click arms it, second click (within 4 s) closes OSC Stats
                bool armed = DateTime.Now < quitArmedUntil;
                string qt = armed ? "CLICK AGAIN TO CLOSE" : "✕  CLOSE OSC STATS";
                float qw = g.MeasureString(qt, pill).Width + 36;
                RectangleF qr = new RectangleF(W - 40 - qw, 26, qw, 48);
                bool qh = Hover(qr);
                FillRound(g, qr, 12, armed ? Danger : (qh ? CardHover : Bg), armed || qh ? Danger : Border);
                Center(g, qt, pill, armed ? Text : Danger, qr);
                AddHit(qr, armed ? "quit" : "arm-quit");
                SizeF st = g.MeasureString(s.StatusLine, small);
                if (qr.X - 28 - st.Width > 300) g.DrawString(s.StatusLine, small, Brush(Muted), qr.X - 28 - st.Width, 40);

                // tab row: one per tab of the window
                float tw = (W - 72 - 10 * (Pages.Length - 1)) / (float)Pages.Length;
                for (int i = 0; i < Pages.Length; i++)
                {
                    RectangleF tr = new RectangleF(36 + i * (tw + 10), 92, tw, 46);
                    bool on = Page == Pages[i][0];
                    FillRound(g, tr, 12, on ? AccentDim : (Hover(tr) ? CardHover : Bg), on ? Accent : Border);
                    Center(g, Pages[i][1], pill, on ? Accent : Muted, tr);
                    AddHit(tr, "page:" + Pages[i][0]);
                }

                // the page (laid out as 104..724, drawn 52 px lower)
                oy = ContentY;
                g.TranslateTransform(0, ContentY);
                switch (Page)
                {
                    case "overlay": RenderOverlay(g, s, section, body, small, pill); break;
                    case "devices": RenderDevices(g, s, section, body, small, pill); break;
                    case "tracking": RenderTracking(g, s, section, body, small, pill); break;
                    case "playspace": RenderPlayspace(g, s, section, body, small, pill); break;
                    case "chat": RenderChat(g, s, section, body, small, pill); break;
                    case "vrchat": RenderVrchat(g, s, section, body, small, pill); break;
                    case "discord": RenderDiscord(g, s, section, body, small, pill); break;
                    case "options": RenderOptions(g, s, section, body, small, pill); break;
                    default: RenderStats(g, s, section, body, small, pill); break;
                }
                g.ResetTransform();
                oy = 0;
                if (spaceHelpOpen) RenderSpaceHelp(g, section, body, small, pill);
                if (s.UpdatePrompt) RenderUpdatePrompt(g, s, section, body, small, pill);
            }
            Dirty = false;
            return bmp;
        }

        static RectangleF LeftCard { get { return new RectangleF(36, 104, 600, 620); } }
        static RectangleF RightCard { get { return new RectangleF(660, 104, 584, 620); } }

        void RenderSpaceHelp(Graphics g, Font section, Font body, Font small, Font pill)
        {
            using (SolidBrush shade = new SolidBrush(Color.FromArgb(210, 0, 0, 0))) g.FillRectangle(shade, 0, 0, W, H);
            RectangleF panel = new RectangleF(230, 150, 820, 510);
            FillRound(g, panel, 22, Card, Accent);
            Center(g, "HOW FLOOR CALIBRATION WORKS", section, Accent, new RectangleF(panel.X + 30, panel.Y + 28, panel.Width - 60, 36));
            string help = "FIX FLOOR\n1. Click Fix Floor.\n2. Wait for the 2-second arming countdown so the UI click is ignored.\n3. Put either controller on the real floor and click its trigger once. The floor is captured immediately.\n\nTrigger is the default calibration keybind and can be remapped in SteamVR Controller Bindings. This works with the dashboard open or closed.\n\nCALIBRATE HEIGHT\nUse the same single-click floor capture, then stand upright during the 3-second countdown. Automatic height makes Fix Floor continue into this phase.";
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(help, small, Brush(Text), new RectangleF(panel.X + 48, panel.Y + 92, panel.Width - 96, 315), wrap);
            RectangleF close = new RectangleF(panel.X + 210, panel.Bottom - 78, panel.Width - 420, 54);
            Button(g, pill, close, "GOT IT", true, "space-help-close");
            AddHitTop(new RectangleF(0, 0, W, H), "space-help-block"); AddHitTop(close, "space-help-close");
        }

        void RenderUpdatePrompt(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            using (SolidBrush shade = new SolidBrush(Color.FromArgb(210, 0, 0, 0))) g.FillRectangle(shade, 0, 0, W, H);
            RectangleF panel = new RectangleF(230, 150, 820, 510);
            FillRound(g, panel, 22, Card, Accent);
            Center(g, "UPDATE AVAILABLE", section, Accent, new RectangleF(panel.X + 30, panel.Y + 28, panel.Width - 60, 36));
            Center(g, "OSC Stats " + s.UpdateTag + " is ready", body, Text, new RectangleF(panel.X + 30, panel.Y + 78, panel.Width - 60, 42));
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(string.IsNullOrWhiteSpace(s.UpdateNotes) ? "A newer version is available." : s.UpdateNotes, small, Brush(Muted),
                    new RectangleF(panel.X + 48, panel.Y + 140, panel.Width - 96, 205), wrap);
            g.DrawString("Updating closes OSC Stats, installs the new version, and starts it again. Your settings are kept.", small, Brush(Text),
                new RectangleF(panel.X + 48, panel.Y + 356, panel.Width - 96, 58));
            RectangleF no = new RectangleF(panel.X + 48, panel.Bottom - 78, 300, 54);
            RectangleF yes = new RectangleF(panel.Right - 348, panel.Bottom - 78, 300, 54);
            Button(g, pill, no, "DECLINE", false, "dash:update:decline");
            Button(g, pill, yes, "UPDATE NOW", true, "dash:update:accept");
            AddHitTop(new RectangleF(0, 0, W, H), "dash:update:block");
            AddHitTop(no, "dash:update:decline"); AddHitTop(yes, "dash:update:accept");
        }

        // ---- STATS: chatbox controls + preview (left), each stat on/off (right)
        void RenderStats(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            RectangleF left = LeftCard;
            FillRound(g, left, 18, Card, Border);
            float y = left.Y + 18;
            g.DrawString("CHATBOX", section, Brush(Muted), left.X + 24, y); y += 44;
            y = SwitchRow(g, body, left, y, "Send to VRChat chatbox", s.ChatboxOn, "chatbox");
            g.DrawString("Show stats in", body, Brush(Text), left.X + 24, y + 14);
            string[] modes = { "chatbox", "overlay", "both" }, labels = { "CHATBOX", "OVERLAY", "BOTH" };
            float px = left.Right - 24;
            for (int i = 2; i >= 0; i--)
            {
                float w = g.MeasureString(labels[i], pill).Width + 28;
                px -= w;
                RectangleF r = new RectangleF(px, y + 8, w, 44);
                Chip(g, pill, r, labels[i], s.OutputMode == modes[i], "mode:" + modes[i]);
                px -= 8;
            }
            y += 72;
            Button(g, pill, new RectangleF(left.X + 24, y + 4, left.Width - 48, 58), s.Paused ? "RESUME STATS" : "PAUSE STATS (I'M CHATTING)", s.Paused, "pause");
            y += 80;
            g.DrawString("CHATBOX PREVIEW", section, Brush(Muted), left.X + 24, y); y += 34;
            RectangleF pv = new RectangleF(left.X + 24, y, left.Width - 48, left.Bottom - y - 20);
            FillRound(g, pv, 12, Bg, Border);
            string preview = s.Paused ? "Paused: your own message stays in the chatbox." : (s.ChatboxPreview.Length == 0 ? "Nothing to send yet" : s.ChatboxPreview);
            using (Font pf = new Font("Segoe UI", 18f, GraphicsUnit.Pixel))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisWord })
                g.DrawString(preview, pf, Brush(s.Paused ? Warn : Text), new RectangleF(pv.X + 12, pv.Y + 8, pv.Width - 24, pv.Height - 16), sf);

            RectangleF right = RightCard;
            FillRound(g, right, 18, Card, Border);
            g.DrawString("STATS", section, Brush(Muted), right.X + 24, right.Y + 18);
            // every card gets a row: one column up to 8 cards, two columns after that
            float top = right.Y + 62, avail = right.Bottom - top - 12;
            int n = s.ModuleTitles.Count;
            int cols = n > 8 ? 2 : 1;
            int perCol = Math.Max(1, (n + cols - 1) / cols);
            float rowH = Math.Min(64, avail / perCol);
            float colW = (right.Width - 24) / cols;
            float sh = Math.Max(18, Math.Min(36, rowH - 16)), sw = sh * 2;
            using (Font rowFont = new Font("Segoe UI", cols == 2 ? Math.Min(21f, rowH * 0.42f) : Math.Min(24f, rowH * 0.42f), GraphicsUnit.Pixel))
            using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
            {
                for (int i = 0; i < n; i++)
                {
                    int col = i / perCol, r = i % perCol;
                    RectangleF row = new RectangleF(right.X + 12 + col * colW, top + r * rowH, colW - (cols == 2 ? 6 : 0), rowH - 6);
                    if (Hover(row)) FillRound(g, row, 10, CardHover, CardHover);
                    RectangleF label = new RectangleF(row.X + 12, row.Y, row.Width - sw - 30, row.Height);
                    g.DrawString(s.ModuleTitles[i], rowFont, Brush(s.ModuleEnabled[i] ? Text : Muted), label, one);
                    DrawSwitch(g, new RectangleF(row.Right - sw - 12, row.Y + (row.Height - sh) / 2, sw, sh), s.ModuleEnabled[i]);
                    AddHit(row, "module:" + i);
                }
            }
        }

        // ---- OVERLAY: stats overlay settings (left), what it shows (right)
        void RenderOverlay(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            RectangleF left = LeftCard;
            FillRound(g, left, 18, Card, Border);
            float y = left.Y + 18;
            g.DrawString("STATS OVERLAY", section, Brush(Muted), left.X + 24, y); y += 44;
            y = SwitchRow(g, body, left, y, "Show stats overlay", s.OverlayVisible, "overlay");
            g.DrawString("Position", body, Brush(Text), left.X + 24, y + 14);
            string[] keys = { "hmd", "leftHand", "rightHand" }, labels = { "HEAD", "L HAND", "R HAND" };
            float px = left.Right - 24;
            for (int i = 2; i >= 0; i--)
            {
                float w = g.MeasureString(labels[i], pill).Width + 28;
                px -= w;
                Chip(g, pill, new RectangleF(px, y + 8, w, 44), labels[i], s.Attach == keys[i], "attach:" + keys[i]);
                px -= 8;
            }
            y += 72;
            y = SwitchRow(g, body, left, y, "Fit background to text", s.OvFit, "dash:ov:fit");
            float half = (left.Width - 48 - 12) / 2;
            Stepper(g, small, pill, new RectangleF(left.X + 24, y + 6, half, 52), "OPACITY", s.OvOpacity + " %", "dash:ov:opacity:-10", "dash:ov:opacity:10");
            Stepper(g, small, pill, new RectangleF(left.X + 36 + half, y + 6, half, 52), "SIZE", (s.OvWidth * 100).ToString("0") + " cm", "dash:ov:width:" + s.Attach + ":-1", "dash:ov:width:" + s.Attach + ":1");
            y += 72;
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString("Size and opacity are for the current position. Exact placement (sliders): desktop window → Overlay.", small, Brush(Muted),
                    new RectangleF(left.X + 24, y, left.Width - 48, left.Bottom - y - 12), wrap);

            RectangleF right = RightCard;
            FillRound(g, right, 18, Card, Border);
            g.DrawString("WHAT IT SHOWS", section, Brush(Muted), right.X + 24, right.Y + 18);
            RectangleF pv = new RectangleF(right.X + 24, right.Y + 62, right.Width - 48, right.Height - 86);
            FillRound(g, pv, 12, Color.FromArgb(16, 16, 24), Border);
            string text = s.OverlayPreview.Length == 0 ? "Nothing to show yet" : s.OverlayPreview;
            using (Font pf = new Font("Segoe UI Semibold", 20f, GraphicsUnit.Pixel))
            using (StringFormat sf = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(text, pf, Brush(Color.White), new RectangleF(pv.X + 18, pv.Y + 16, pv.Width - 36, pv.Height - 32), sf);
        }

        // ---- DEVICES: batteries (left), battery overlay settings (right)
        void RenderDevices(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            RectangleF left = LeftCard;
            FillRound(g, left, 18, Card, Border);
            g.DrawString("BATTERIES", section, Brush(Muted), left.X + 24, left.Y + 18);
            float y = left.Y + 62;
            if (s.Devices.Count == 0) g.DrawString("No devices with a battery are connected.", body, Brush(Muted), left.X + 24, y + 8);
            float rowH = Math.Min(64, (left.Bottom - y - 12) / Math.Max(1, s.Devices.Count));
            using (Font nf = new Font("Segoe UI", Math.Min(24f, rowH * 0.42f), GraphicsUnit.Pixel))
            using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
                foreach (VrDevice d in s.Devices)
                {
                    RectangleF row = new RectangleF(left.X + 24, y, left.Width - 48, rowH - 6);
                    if (Hover(row)) FillRound(g, row, 8, CardHover, CardHover);
                    g.DrawString(d.Name, nf, Brush(d.Show ? Text : Muted), new RectangleF(row.X, row.Y, 220, row.Height), one);
                    Color lc = Devices.LevelColor(d);
                    RectangleF bar = new RectangleF(row.X + 230, row.Y + row.Height / 2 - 7, 120, 14);
                    FillRound(g, bar, 7, Off, Off);
                    if (d.HasBattery && d.Battery > 0.01f) FillRound(g, new RectangleF(bar.X, bar.Y, Math.Max(14, bar.Width * d.Battery), bar.Height), 7, lc, lc);
                    string pct = d.HasBattery ? d.Percent + "%" + (d.Charging ? " ⚡" : "") : "—";
                    using (StringFormat rt = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                        g.DrawString(pct, nf, Brush(d.HasBattery ? lc : Muted), new RectangleF(bar.Right + 6, row.Y, row.Right - bar.Right - 82, row.Height), rt);
                    DrawSwitch(g, new RectangleF(row.Right - 66, row.Y + (row.Height - 32) / 2, 58, 32), d.Show);
                    AddHit(row, "dash:device:toggle:" + Uri.EscapeDataString(d.Key));
                    y += rowH;
                }

            RectangleF right = RightCard;
            FillRound(g, right, 18, Card, Border);
            float ry = right.Y + 18;
            g.DrawString("BATTERY OVERLAY", section, Brush(Muted), right.X + 24, ry); ry += 44;
            ry = SwitchRow(g, body, right, ry, "Show battery overlay", s.BatShow, "dash:bat:show");
            g.DrawString("Wrist", body, Brush(Text), right.X + 24, ry + 14);
            float half = 110;
            Chip(g, pill, new RectangleF(right.Right - 24 - half * 2 - 8, ry + 8, half, 44), "LEFT", !s.BatRight, "dash:bat:hand:left");
            Chip(g, pill, new RectangleF(right.Right - 24 - half, ry + 8, half, 44), "RIGHT", s.BatRight, "dash:bat:hand:right");
            ry += 72;
            ry = SwitchRow(g, body, right, ry, "Low battery popup", s.BatLow, "dash:bat:low");
            Stepper(g, small, pill, new RectangleF(right.X + 24, ry + 6, right.Width - 48, 52), "WARN AT", s.BatWarn + " %", "dash:bat:warn:-1", "dash:bat:warn:1");
            ry += 72;
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString("Click any device on the left to show or hide it. Rename devices in the desktop window.", small, Brush(Muted),
                    new RectangleF(right.X + 24, ry, right.Width - 48, right.Bottom - ry - 12), wrap);
        }

        // ---- TRACKING: smoothing sliders + tracking loss (left), space calibration (right)
        void RenderTracking(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            sliderRects.Clear();
            RectangleF left = LeftCard;
            FillRound(g, left, 18, Card, Border);
            float y = left.Y + 18;
            g.DrawString("SMOOTH TRACKING", section, Brush(Muted), left.X + 24, y); y += 44;
            y = SwitchRow(g, body, left, y, "Smoothing from OSC Stats", s.SmoothOn, "dash:smooth:on");
            string[] keys = { "hmd", "controllers", "trackers" }, names = { "Headset", "Controllers", "Trackers" };
            int[] saved = { s.SmoothHmd, s.SmoothCtrl, s.SmoothTrk };
            for (int i = 0; i < 3; i++)
            {
                int v = SliderValue(keys[i], saved[i]);
                g.DrawString(names[i], body, Brush(s.SmoothOn ? Text : Muted), left.X + 24, y + 4);
                string vt = v.ToString();
                SizeF vs = g.MeasureString(vt, body);
                g.DrawString(vt, body, Brush(s.SmoothOn ? Accent : Muted), left.Right - 24 - vs.Width, y + 4);
                RectangleF hit = new RectangleF(left.X + 24, y + 40, left.Width - 48, 48);
                RectangleF track = new RectangleF(hit.X + 14, hit.Y + hit.Height / 2 - 6, hit.Width - 28, 12);
                FillRound(g, track, 6, Off, Off);
                float fx = track.X + track.Width * v / 100f;
                if (v > 0) FillRound(g, new RectangleF(track.X, track.Y, Math.Max(12, fx - track.X), track.Height), 6, s.SmoothOn ? Accent : Muted, s.SmoothOn ? Accent : Muted);
                float k = Hover(hit) || dragSlider == keys[i] ? 34 : 30;
                using (SolidBrush b = new SolidBrush(Text)) g.FillEllipse(b, fx - k / 2, track.Y + track.Height / 2 - k / 2, k, k);
                sliderRects[keys[i]] = track;
                AddHit(hit, "slider:" + keys[i]);
                y += 88;
            }
            Button(g, pill, new RectangleF(left.X + 24, y + 4, 300, 52), "RESET  10 / 10 / 30", false, "dash:smooth:reset");
            y += 62;
            int lv = SliderValue("lossstr", s.LossStrength);
            float lossRowY = y;
            y = SwitchRow(g, body, left, y, "Tracking Estimation  " + lv + "%", s.LossOn, "dash:loss", 52);
            RectangleF lossInfo = new RectangleF(left.X + 400, lossRowY + 10, 32, 32);
            using (Pen ip = new Pen(Muted, 2)) g.DrawEllipse(ip, lossInfo);
            Center(g, "?", pill, Muted, lossInfo);
            // estimation strength: drag slider, like the smoothing ones
            {
                RectangleF hit = new RectangleF(left.X + 24, y - 6, left.Width - 48, 44);
                RectangleF track = new RectangleF(hit.X + 14, hit.Y + hit.Height / 2 - 6, hit.Width - 28, 12);
                FillRound(g, track, 6, Off, Off);
                float fx = track.X + track.Width * lv / 100f;
                Color lc = s.LossOn ? Accent : Muted;
                if (lv > 0) FillRound(g, new RectangleF(track.X, track.Y, Math.Max(12, fx - track.X), track.Height), 6, lc, lc);
                float kk = Hover(hit) || dragSlider == "lossstr" ? 34 : 30;
                using (SolidBrush b = new SolidBrush(Text)) g.FillEllipse(b, fx - kk / 2, track.Y + track.Height / 2 - kk / 2, kk, kk);
                sliderRects["lossstr"] = track;
                AddHit(hit, "slider:lossstr");
            }
            y += 46;
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(Hover(lossInfo) ? "If trackers lose tracking, OSC Stats estimates where they move until tracking returns." : s.LossStatus, small,
                    Brush(s.LossStatus.StartsWith("Estimating") ? Warn : Muted), new RectangleF(left.X + 24, y, left.Width - 48, left.Bottom - y - 8), wrap);

            RectangleF right = RightCard;
            FillRound(g, right, 18, Card, Border);
            float ry = right.Y + 18;
            g.DrawString("SPACE CALIBRATION", section, Brush(Muted), right.X + 24, ry); ry += 40;
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(s.CalStatus, small, Brush(s.CalBusy ? Warn : Accent), new RectangleF(right.X + 24, ry, right.Width - 48, 50), wrap);
            ry += 54;
            ry = DeviceRow(g, small, pill, right, ry, "REFERENCE", s.CalRef, "dash:cal:ref:next");
            ry = DeviceRow(g, small, pill, right, ry, "TARGET", s.CalTarget, "dash:cal:target:next");
            Button(g, pill, new RectangleF(right.X + 24, ry + 2, right.Width - 48, 52), s.CalBusy ? "CANCEL" : "CALIBRATE (15 S)", !s.CalBusy, "cal:calibrate");
            ry += 60;
            ry = SwitchRow(g, body, right, ry, "Use calibration", s.CalEnabled, "dash:cal:use", 56);
            ry = SwitchRow(g, body, right, ry, "Continuous calibration", s.CalContinuous, "dash:cal:cont", 56);
            ry = SwitchRow(g, body, right, ry, "Hide that tracker from games", s.CalHide, "dash:cal:hide", 56);
            float half = (right.Width - 48 - 12) / 2;
            Stepper(g, small, pill, new RectangleF(right.X + 24, ry + 2, half, 48), "CHECK", s.CalCheck + " s", "dash:cal:check:-1", "dash:cal:check:1");
            Stepper(g, small, pill, new RectangleF(right.X + 36 + half, ry + 2, half, 48), "LIMIT", s.CalMm.ToString("0") + " mm", "dash:cal:mm:-1", "dash:cal:mm:1");
            ry += 58;
            bool armed = DateTime.Now < clearArmedUntil;
            RectangleF clr = new RectangleF(right.X + 24, ry + 2, right.Width - 48, 48);
            bool ch = Hover(clr);
            FillRound(g, clr, 12, armed ? Danger : (ch ? CardHover : Bg), armed || ch ? Danger : Border);
            Center(g, armed ? "CLICK AGAIN TO CLEAR" : "CLEAR CALIBRATION", pill, armed ? Text : Danger, clr);
            AddHit(clr, armed ? "cal:clear" : "arm-clear");
        }

        // ---- PLAYSPACE: space drag (left), gravity + space fix (right)
        void RenderPlayspace(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            sliderRects.Clear();
            RectangleF left = LeftCard;
            FillRound(g, left, 18, Card, Border);
            float y = left.Y + 18;
            g.DrawString("SPACE DRAG", section, Brush(Muted), left.X + 24, y); y += 40;
            g.DrawString(s.SpStatus, body, Brush(s.SpStatus.StartsWith("Dragging") || s.SpStatus.StartsWith("Falling") ? Warn : Accent), left.X + 24, y); y += 48;
            y = SwitchRow(g, body, left, y, "Space drag", s.SpDrag, "dash:space:drag");
            Stepper(g, small, pill, new RectangleF(left.X + 24, y + 6, left.Width - 48, 52), "SENSITIVITY", s.SpSens.ToString("0.##") + "×", "dash:space:sens:-0.25", "dash:space:sens:0.25");
            y += 72;
            Button(g, pill, new RectangleF(left.X + 24, y + 4, left.Width - 48, 64), "RESET SPACE", true, "space:reset");
            y += 84;
            Button(g, pill, new RectangleF(left.X + 24, y, left.Width - 48, 52), "STEAMVR KEYBINDS", false, "bindings");
            y += 70;
            // bed: lowered by the bed's height so lying on it puts you on the game's floor
            g.DrawString("BED HEIGHT", section, Brush(Muted), left.X + 24, y); y += 40;
            y = SwitchRow(g, body, left, y, "Use bed height", s.SpBed, "dash:space:bed", 56);
            float bh = (left.Width - 48 - 12) / 2;
            Stepper(g, small, pill, new RectangleF(left.X + 24, y + 4, bh + 40, 52), "FLOOR AT", s.SpBedH.ToString("0.00") + " m", "dash:space:bedh:-0.01", "dash:space:bedh:0.01");
            Button(g, pill, new RectangleF(left.X + 24 + bh + 52, y + 4, bh - 40, 52), "MEASURE", false, "space:bedmeasure");
            y += 62;

            RectangleF right = RightCard;
            FillRound(g, right, 18, Card, Border);
            float ry = right.Y + 18;
            g.DrawString("GRAVITY", section, Brush(Muted), right.X + 24, ry); ry += 44;
            ry = SwitchRow(g, body, right, ry, "Gravity", s.SpGravity, "dash:space:gravity");
            Stepper(g, small, pill, new RectangleF(right.X + 24, ry + 6, right.Width - 48, 52), "STRENGTH", s.SpGrav.ToString("0.0") + " m/s²", "dash:space:grav:-0.5", "dash:space:grav:0.5");
            ry += 80;
            g.DrawString("SPACE FIX", section, Brush(Muted), right.X + 24, ry);
            Button(g, pill, new RectangleF(right.Right - 66, ry - 5, 42, 38), "?", false, "space-help");
            ry += 40;
            float half = (right.Width - 48 - 12) / 2;
            Button(g, pill, new RectangleF(right.X + 24, ry, half, 56), "FIX FLOOR", false, "space:fixfloor");
            Button(g, pill, new RectangleF(right.X + 24 + half + 12, ry, half, 56), "CALIBRATE HEIGHT", false, "space:heightcal");
            ry += 62;
            string floorText = s.SpFloor.Length > 0 ? s.SpFloor : "Click, wait 2 seconds, then click the floor controller's trigger once";
            bool floorBusy = floorText.StartsWith("Get") || floorText.StartsWith("Put") || floorText.StartsWith("Controller") || floorText.StartsWith("Floor captured") || floorText.StartsWith("Hold still");
            bool floorError = floorText.StartsWith("Headset") || floorText.StartsWith("No controller") || floorText.StartsWith("SteamVR rejected") || floorText.StartsWith("That's");
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(floorText, small, Brush(floorBusy ? Warn : floorError ? Danger : Muted), new RectangleF(right.X + 24, ry, right.Width - 48, 50), wrap);
            ry += 54;
            if (s.SpCalActive)
            {
                string progressLabel = s.SpStandPhase ? "STAND STRAIGHT" : s.SpTriggerDetected ? "TRIGGER CLICK DETECTED" : floorText.StartsWith("Get") ? "ARMING TRIGGER" : "WAITING FOR TRIGGER CLICK";
                g.DrawString(progressLabel, small, Brush(s.SpTriggerDetected || s.SpStandPhase ? Warn : Muted), right.X + 24, ry);
                string pct = Math.Max(0, Math.Min(100, s.SpCalProgress)) + "%";
                SizeF ps = g.MeasureString(pct, small); g.DrawString(pct, small, Brush(Text), right.Right - 24 - ps.Width, ry);
                RectangleF progress = new RectangleF(right.X + 24, ry + 27, right.Width - 48, 12);
                FillRound(g, progress, 6, Off, Off);
                float fill = progress.Width * Math.Max(0, Math.Min(100, s.SpCalProgress)) / 100f;
                if (fill > 0) FillRound(g, new RectangleF(progress.X, progress.Y, Math.Max(12, fill), progress.Height), 6, Warn, Warn);
                ry += 48;
            }
            ry = SwitchRow(g, body, right, ry, "Hide the boundary", s.SpHideBoundary, "dash:space:hideboundary", 56);
            ry = SwitchRow(g, body, right, ry, "Mark the center", s.SpCenter, "dash:space:center", 56);
            ry = SwitchRow(g, body, right, ry, "Automatic height calibration", s.SpAutoHeight, "dash:space:autoheight", 56);
            double measured = s.SpMeasuredHeight;
            g.DrawString("CALIBRATED HEIGHT", small, Brush(Muted), right.X + 24, ry + 2);
            string sv = double.IsNaN(measured) ? "--" : measured.ToString("0.00", CultureInfo.InvariantCulture) + " m";
            SizeF svs = g.MeasureString(sv, body); g.DrawString(sv, body, Brush(double.IsNaN(measured) ? Muted : Accent), right.Right - 24 - svs.Width, ry - 2);
            RectangleF shHit = new RectangleF(right.X + 24, ry + 30, right.Width - 48, 42);
            RectangleF strack = new RectangleF(shHit.X + 14, shHit.Y + shHit.Height / 2 - 6, shHit.Width - 28, 12);
            if (!s.SpAutoHeight)
            {
                sliderRects["calheight"] = strack;
                AddHit(shHit, "slider:calheight");
            }
            FillRound(g, strack, 6, Off, Off);
            double shownMeasured = double.IsNaN(measured) ? 1.60 : measured;
            if (!s.SpAutoHeight)
            {
                KeyValuePair<int, DateTime> overrideValue;
                if (sliderOverride.TryGetValue("calheight", out overrideValue) && (DateTime.Now - overrideValue.Value).TotalSeconds < 3)
                    shownMeasured = (overrideValue.Key + 50) / 100.0;
            }
            {
                float ratio = (float)Math.Max(0, Math.Min(1, (shownMeasured - 0.5) / 2.0));
                float sfx = strack.X + strack.Width * ratio;
                if (ratio > 0) FillRound(g, new RectangleF(strack.X, strack.Y, Math.Max(12, sfx - strack.X), strack.Height), 6, Accent, Accent);
                using (SolidBrush sb = new SolidBrush(Text)) g.FillEllipse(sb, sfx - 12, strack.Y + strack.Height / 2 - 12, 24, 24);
            }
        }

        // ---- CHAT: speech to text + translator (left), status messages (right)
        void RenderChat(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            RectangleF left = LeftCard;
            FillRound(g, left, 18, Card, Border);
            float y = left.Y + 18;
            g.DrawString("SPEECH TO TEXT", section, Brush(Muted), left.X + 24, y); y += 40;
            y = SwitchRow(g, body, left, y, "Listen", s.ChatListen, "dash:chat:listen", 50);
            // microphone: a dropdown (the list opens over the page, below)
            RectangleF micField;
            using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
            {
                g.DrawString("MIC", small, Brush(Muted), left.X + 24, y + 12);
                micField = new RectangleF(left.X + 74, y + 2, left.Right - 24 - (left.X + 74), 40);
                bool open = openMenu == "mic";
                FillRound(g, micField, 10, Hover(micField) || open ? CardHover : Bg, open ? Accent : Border);
                g.DrawString(s.ChatMic, small, Brush(Text), new RectangleF(micField.X + 12, micField.Y, micField.Width - 52, micField.Height), one);
                Center(g, open ? "▴" : "▾", pill, open ? Accent : Muted, new RectangleF(micField.Right - 40, micField.Y, 36, micField.Height));
                AddHit(micField, "menu:mic");
            }
            y += 48;
            y = SwitchRow(g, body, left, y, "Send to chatbox", s.ChatToChatbox, "dash:chat:tochat", 50);
            y = SwitchRow(g, body, left, y, "Translate (" + s.ChatProvider + ")", s.ChatTranslate, "dash:chat:translate", 50);
            g.DrawString("TO", small, Brush(Muted), left.X + 24, y + 12);
            RectangleF change = new RectangleF(left.Right - 24 - 120, y + 2, 120, 40);
            g.DrawString(s.ChatTo, body, Brush(s.ChatTranslate ? Text : Muted), left.X + 74, y + 6);
            Button(g, pill, change, "CHANGE", false, "dash:chat:to:next");
            y += 48;
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
            {
                g.DrawString(s.ChatSpeechStatus, small, Brush(Muted), new RectangleF(left.X + 24, y, left.Width - 48, 48), wrap);
                y += 52;
                RectangleF box = new RectangleF(left.X + 24, y, left.Width - 48, left.Bottom - y - 20);
                FillRound(g, box, 12, Bg, Border);
                float ly = box.Y + 10;
                // (emoji drawn as pictures, like the Discord popups)
                if (s.ChatPartial.Length > 0) { ly += VrOverlay.RichText(g, "🎤 " + s.ChatPartial, small, Brush(Accent), new RectangleF(box.X + 14, ly, box.Width - 28, 60), 2, true) + 6; }
                for (int i = s.ChatLines.Count - 1; i >= 0 && ly < box.Bottom - 30; i--)
                    ly += VrOverlay.RichText(g, s.ChatLines[i], small, Brush(Text), new RectangleF(box.X + 14, ly, box.Width - 28, box.Bottom - ly - 8), 2, true) + 6;
                if (s.ChatLines.Count == 0 && s.ChatPartial.Length == 0)
                    g.DrawString("What you say shows up here.", small, Brush(Muted), box.X + 14, box.Y + 10);
            }

            RectangleF right = RightCard;
            FillRound(g, right, 18, Card, Border);
            float ry = right.Y + 18;
            g.DrawString("CHATBOX STATUS", section, Brush(Muted), right.X + 24, ry); ry += 44;
            ry = SwitchRow(g, body, right, ry, "Show status messages", s.StatusOn, "dash:chat:status");
            g.DrawString("NOW SHOWING", small, Brush(Muted), right.X + 24, ry + 4); ry += 32;
            RectangleF now = new RectangleF(right.X + 24, ry, right.Width - 48, 150);
            FillRound(g, now, 12, Bg, Border);
            if (s.StatusNow.Length == 0) Center(g, "No status messages yet", body, Muted, now);
            else
            {
                // centred vertically; emoji drawn as pictures
                RectangleF tr = new RectangleF(now.X + 18, now.Y, now.Width - 36, now.Height);
                float th = VrOverlay.RichText(g, s.StatusNow, body, Brush(Accent), tr, 4, false);
                VrOverlay.RichText(g, s.StatusNow, body, Brush(Accent), new RectangleF(tr.X, now.Y + Math.Max(8, (now.Height - th) / 2), tr.Width, tr.Height), 4, true);
            }
            ry += 166;
            Button(g, pill, new RectangleF(right.X + 24, ry, right.Width - 48, 56), "NEXT MESSAGE", false, "chat:status:next");
            ry += 70;
            Stepper(g, small, pill, new RectangleF(right.X + 24, ry, right.Width - 48, 52), "CHANGE EVERY", s.StatusSeconds + " s", "dash:chat:statussec:-5", "dash:chat:statussec:5");
            ry += 66;
            g.DrawString(s.StatusCount + " message" + (s.StatusCount == 1 ? "" : "s") + " · write them on the desktop window's Chat tab", small, Brush(Muted), right.X + 24, ry);
            ry += 40;
            // offline speech: how sure it must be before sending (fewer wrong words when higher)
            Stepper(g, small, pill, new RectangleF(right.X + 24, ry, right.Width - 48, 52), "SPEECH ACCURACY FILTER", s.SpeechConf + "%", "dash:chat:conf:-10", "dash:chat:conf:10");

            // the open mic dropdown, drawn last so it's on top
            if (openMenu == "mic")
            {
                AddHitTop(new RectangleF(0, -ContentY, W, H), "menu:close");   // a click anywhere else closes it
                const float rowH = 50;
                int count = Math.Max(1, s.ChatMics.Count);
                float maxH = H - ContentY - (micField.Bottom + 6) - 16;
                int visible = Math.Max(1, Math.Min(count, (int)(maxH / rowH)));
                RectangleF list = new RectangleF(micField.X, micField.Bottom + 6, Math.Max(micField.Width, 520), visible * rowH + 12);
                using (SolidBrush shadow = new SolidBrush(Color.FromArgb(120, 0, 0, 0))) g.FillRectangle(shadow, list.X + 6, list.Y + 8, list.Width, list.Height);
                FillRound(g, list, 12, Card, Accent);
                using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
                    for (int i = 0; i < visible && i < s.ChatMics.Count; i++)
                    {
                        string name = s.ChatMics[i];
                        RectangleF row = new RectangleF(list.X + 6, list.Y + 6 + i * rowH, list.Width - 12, rowH - 4);
                        bool cur = name == s.ChatMic;
                        if (Screen(row).Contains(mouse) || cur) FillRound(g, row, 8, cur ? AccentDim : CardHover, cur ? AccentDim : CardHover);
                        g.DrawString((cur ? "✓  " : "     ") + name, small, Brush(cur ? Accent : Text), new RectangleF(row.X + 10, row.Y, row.Width - 20, row.Height), one);
                        AddHitTop(row, "dash:chat:mic:set:" + name);
                    }
            }
        }

        // ---- DISCORD: mute / deafen / push-to-talk (left), popups + presence (right)
        void RenderDiscord(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            RectangleF left = LeftCard;
            FillRound(g, left, 18, Card, Border);
            float y = left.Y + 18;
            g.DrawString("VOICE", section, Brush(Muted), left.X + 24, y); y += 44;
            string st = (s.DcDeafened ? "Deafened" : s.DcMuted ? "Muted" : "Unmuted") + (s.DcPttActive ? (s.DcTalking ? "  ·  TALKING" : "  ·  push-to-talk on") : "");
            g.DrawString(st, body, Brush(s.DcDeafened || s.DcMuted ? Warn : Accent), left.X + 24, y); y += 50;
            float half = (left.Width - 48 - 12) / 2;
            Button(g, pill, new RectangleF(left.X + 24, y, half, 72), s.DcMuted ? "UNMUTE" : "MUTE", s.DcMuted, "discord:mute");
            Button(g, pill, new RectangleF(left.X + 36 + half, y, half, 72), s.DcDeafened ? "UNDEAFEN" : "DEAFEN", s.DcDeafened, "discord:deafen");
            y += 92;
            y = SwitchRow(g, body, left, y, "Push-to-talk", s.DcPtt, "dash:dc:ptt");
            y = SwitchRow(g, body, left, y, "Auto push-to-talk in VR", s.DcAutoPtt, "dash:dc:autoptt");
            y = SwitchRow(g, body, left, y, "Discord PTT follows SteamVR", s.DcPttFollowsSteamVr, "dash:dc:pttfollowsvr");
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString("Discord Local RPC: " + s.DcVoiceStatus, small, Brush(s.DcVoiceStatus.StartsWith("Local RPC connected") ? Accent : Warn),
                    new RectangleF(left.X + 24, y + 6, left.Width - 48, left.Bottom - y - 14), wrap);

            RectangleF right = RightCard;
            FillRound(g, right, 18, Card, Border);
            float ry = right.Y + 18;
            g.DrawString("POPUPS & PRESENCE", section, Brush(Muted), right.X + 24, ry); ry += 44;
            ry = SwitchRow(g, body, right, ry, "Discord popups in VR", s.DcPopups, "dash:dc:popups");
            ry = SwitchRow(g, body, right, ry, "Show custom emotes", s.DcEmotes, "dash:dc:emotes");
            ry = SwitchRow(g, body, right, ry, "Rich Presence", s.DcRpc, "dash:dc:rpc");
            float actionHalf = (right.Width - 48 - 12) / 2;
            Button(g, pill, new RectangleF(right.X + 24, ry + 6, actionHalf, 58), "TEST POPUP", false, "test-popup");
            Button(g, pill, new RectangleF(right.X + 36 + actionHalf, ry + 6, actionHalf, 58), "RECONNECT RPC", false, "discord:reset");
            ry += 80;
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(s.DcPopupStatus, small, Brush(Muted), new RectangleF(right.X + 24, ry, right.Width - 48, right.Bottom - ry - 12), wrap);
        }

        // ---- VRCHAT: crash relaunch + avatar height (left), invites (right)
        void RenderVrchat(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            RectangleF left = LeftCard;
            FillRound(g, left, 18, Card, Border);
            float y = left.Y + 18;
            g.DrawString("CRASH RELAUNCH", section, Brush(Muted), left.X + 24, y); y += 44;
            y = SwitchRow(g, body, left, y, "Relaunch after a crash", s.VcRelaunch, "dash:vrc:relaunch");
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(s.VcRelaunchStatus + (s.VcLastWorld.Length > 0 ? "\nLast world: " + s.VcLastWorld : ""), small,
                    Brush(s.VcRelaunchStatus.StartsWith("VRChat crashed") || s.VcRelaunchStatus.StartsWith("Relaunching") ? Warn : Muted), new RectangleF(left.X + 24, y, left.Width - 48, 56), wrap);
            y += 62;
            Button(g, pill, new RectangleF(left.X + 24, y, left.Width - 48, 56), "REJOIN LAST INSTANCE", false, "vrc:rejoin");
            y += 80;
            g.DrawString("AVATAR HEIGHT", section, Brush(Muted), left.X + 24, y); y += 44;
            y = SwitchRow(g, body, left, y, "Read avatar height", s.VcAvatar, "dash:vrc:avatar");
            using (Font big = new Font("Segoe UI Semibold", 40f, GraphicsUnit.Pixel))
                g.DrawString(double.IsNaN(s.VcEye) ? "--" : s.VcEye.ToString("0.00") + " m", big, Brush(Accent), left.X + 24, y);
            using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString("eye height · " + s.VcAvatarStatus, small, Brush(Muted), new RectangleF(left.X + 24, y + 58, left.Width - 48, 26), one);
            y += 92;
            // VRChat's native OSC endpoint uses target eye height in metres.
            int hv = SliderValue("vrcheight", (int)Math.Round((s.VcHeightMeters - 0.05) / 0.01));
            double shownMetres = Math.Round(0.05 + Math.Max(0, Math.Min(995, hv)) * 0.01, 2);
            y = SwitchRow(g, body, left, y, "Set avatar height  " + shownMetres.ToString("0.00") + " m", s.VcHeightOn, "dash:vrc:heighton", 52);
            // drag slider, like the Tracking page's
            RectangleF hit = new RectangleF(left.X + 24, y - 4, left.Width - 48, 48);
            RectangleF track = new RectangleF(hit.X + 14, hit.Y + hit.Height / 2 - 6, hit.Width - 28, 12);
            FillRound(g, track, 6, Off, Off);
            float fx = track.X + track.Width * hv / 995f;
            Color hc = s.VcHeightOn ? Accent : Muted;
            if (hv > 0) FillRound(g, new RectangleF(track.X, track.Y, Math.Max(12, fx - track.X), track.Height), 6, hc, hc);
            float kk = Hover(hit) || dragSlider == "vrcheight" ? 34 : 30;
            using (SolidBrush b = new SolidBrush(Text)) g.FillEllipse(b, fx - kk / 2, track.Y + track.Height / 2 - kk / 2, kk, kk);
            sliderRects["vrcheight"] = track;
            AddHit(hit, "slider:vrcheight");

            RectangleF right = RightCard;
            FillRound(g, right, 18, Card, Border);
            float ry = right.Y + 18;
            g.DrawString("INVITES", section, Brush(Muted), right.X + 24, ry); ry += 40;
            using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(s.VcAccount, small, Brush(s.VcLoggedIn ? Accent : Warn), new RectangleF(right.X + 24, ry, right.Width - 48, 28), one);
            ry += 34;
            ry = SwitchRow(g, body, right, ry, "Auto invite (" + s.VcWhitelistCount + " on the list)", s.VcAutoInvite, "dash:vrc:autoinvite", 58);
            ry = SwitchRow(g, body, right, ry, "Reply to others", s.VcReply, "dash:vrc:reply", 58);
            ry = SwitchRow(g, body, right, ry, "Accept whitelist invites", s.VcAccept, "dash:vrc:accept", 58);
            RectangleF friendField = new RectangleF(right.X + 24, ry + 2, right.Width - 48, 48);
            bool friendsOpen = openMenu == "friends";
            FillRound(g, friendField, 10, Hover(friendField) || friendsOpen ? CardHover : Bg, friendsOpen ? Accent : Border);
            g.DrawString("EDIT INVITE LIST  (" + s.VcWhitelistCount + ")", pill, Brush(Text), friendField.X + 14, friendField.Y + 11);
            Center(g, friendsOpen ? "▴" : "▾", pill, friendsOpen ? Accent : Muted, new RectangleF(friendField.Right - 44, friendField.Y, 40, friendField.Height));
            AddHit(friendField, "menu:friends");
            ry += 60;
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(s.VcInviteStatus.Length > 0 ? s.VcInviteStatus : s.VcFriendsStatus, small, Brush(Muted),
                    new RectangleF(right.X + 24, ry, right.Width - 48, 48), wrap);

            // Draw the editable friend list last so it sits above the rest of the page.
            if (friendsOpen)
            {
                AddHitTop(new RectangleF(0, -ContentY, W, H), "menu:close");
                const float rowH = 48;
                const int perPage = 5;
                int maxStart = Math.Max(0, s.VcFriends.Count - perPage);
                friendOffset = Math.Max(0, Math.Min(maxStart, friendOffset));
                int start = friendOffset;
                int visible = Math.Min(perPage, Math.Max(0, s.VcFriends.Count - start));
                float footerH = s.VcFriends.Count > perPage ? 50 : 0;
                RectangleF list = new RectangleF(friendField.X, friendField.Bottom + 6, friendField.Width, Math.Max(rowH + 12, visible * rowH + 12 + footerH));
                using (SolidBrush shadow = new SolidBrush(Color.FromArgb(120, 0, 0, 0))) g.FillRectangle(shadow, list.X + 6, list.Y + 8, list.Width, list.Height);
                FillRound(g, list, 12, Card, Accent);
                if (s.VcFriends.Count == 0)
                    g.DrawString(s.VcFriendsStatus, small, Brush(Muted), new RectangleF(list.X + 16, list.Y + 12, list.Width - 32, rowH), new StringFormat { Trimming = StringTrimming.EllipsisCharacter });
                else
                    using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
                        for (int i = 0; i < visible; i++)
                        {
                            string entry = s.VcFriends[start + i];
                            int bar = entry.IndexOf('|');
                            string id = bar > 0 ? entry.Substring(0, bar) : (entry.StartsWith("usr_") ? entry : "");
                            string name = bar > 0 ? entry.Substring(bar + 1) : entry;
                            bool on = s.VcWhitelist.Exists(w => EntryMatches(w, id, name));
                            RectangleF row = new RectangleF(list.X + 6, list.Y + 6 + i * rowH, list.Width - 12, rowH - 3);
                            if (Screen(row).Contains(mouse) || on) FillRound(g, row, 8, on ? AccentDim : CardHover, on ? AccentDim : CardHover);
                            g.DrawString((on ? "✓  " : "     ") + name, small, Brush(on ? Accent : Text), new RectangleF(row.X + 10, row.Y, row.Width - 20, row.Height), one);
                            AddHitTop(row, "dash:vrc:friend:" + Uri.EscapeDataString(entry));
                        }
                if (s.VcFriends.Count > perPage)
                {
                    float fy = list.Bottom - 46;
                    RectangleF prev = new RectangleF(list.X + 8, fy, 120, 38);
                    RectangleF next = new RectangleF(list.Right - 128, fy, 120, 38);
                    if (friendOffset > 0) { FillRound(g, prev, 8, CardHover, Border); Center(g, "‹ PREV", pill, Text, prev); AddHitTop(prev, "friendpage:prev"); }
                    if (friendOffset < maxStart) { FillRound(g, next, 8, CardHover, Border); Center(g, "NEXT ›", pill, Text, next); AddHitTop(next, "friendpage:next"); }
                    Center(g, (start + 1) + "–" + (start + visible) + " / " + s.VcFriends.Count, small, Muted, new RectangleF(prev.Right, fy, next.X - prev.Right, 38));
                }
            }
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

        // ---- OPTIONS: app (left), colors (right)
        void RenderOptions(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            RectangleF left = LeftCard;
            FillRound(g, left, 18, Card, Border);
            float y = left.Y + 18;
            g.DrawString("APP", section, Brush(Muted), left.X + 24, y); y += 44;
            y = SwitchRow(g, body, left, y, "Start with SteamVR", s.AutoLaunch, "autolaunch");
            y = SwitchRow(g, body, left, y, "Automatic updates", s.CheckUpdates, "dash:opt:updates");
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString("Automatically checks for new versions and prompts in desktop and VR. Nothing installs until you accept.", small, Brush(Muted), new RectangleF(left.X + 24, y, left.Width - 48, 48), wrap);
            y += 52;
            Button(g, pill, new RectangleF(left.X + 24, y, left.Width - 48, 54), "CHECK FOR UPDATES NOW", false, "dash:opt:checknow");
            y += 64;
            g.DrawString(s.UpdateStatus, small, Brush(Muted), new RectangleF(left.X + 24, y, left.Width - 48, 30)); y += 36;
            Button(g, pill, new RectangleF(left.X + 24, y, left.Width - 48, 54), "STEAMVR KEYBINDS", false, "bindings");
            y += 70;
            g.DrawString("OSC Stats " + s.Version, body, Brush(Text), left.X + 24, y + 4);
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString("Everything else (OSC, FPS, sensors, the log) is on the desktop window's Options tab.", small, Brush(Muted),
                    new RectangleF(left.X + 24, y + 44, left.Width - 48, left.Bottom - y - 52), wrap);

            RectangleF right = RightCard;
            FillRound(g, right, 18, Card, Border);
            float ry = right.Y + 18;
            g.DrawString("ACCENT COLOR", section, Brush(Muted), right.X + 24, ry); ry += 50;
            if (!dragColorWheel && wheelHex != null && (string.Equals(s.ColAccent, wheelHex, StringComparison.OrdinalIgnoreCase) || (DateTime.Now - wheelSentAt).TotalSeconds > 1)) wheelHex = null;
            if (colorWheel == null) colorWheel = MakeColorWheel(300);
            RectangleF wheel = new RectangleF(right.X + (right.Width - 300) / 2, ry, 300, 300);
            g.DrawImage(colorWheel, wheel);
            colorWheelScreen = Screen(wheel); AddHit(wheel, "colorwheel");
            Color selected = Theme.FromHex(wheelHex ?? s.ColAccent, Accent);
            double hue, sat, val; ToHsv(selected, out hue, out sat, out val);
            double rad = hue * Math.PI / 180, rr = sat * wheel.Width / 2;
            float mx = wheel.X + wheel.Width / 2 + (float)(Math.Cos(rad) * rr), my = wheel.Y + wheel.Height / 2 + (float)(Math.Sin(rad) * rr);
            using (Pen dark = new Pen(Color.FromArgb(220, 0, 0, 0), 7)) g.DrawEllipse(dark, mx - 12, my - 12, 24, 24);
            using (Pen light = new Pen(Color.White, 3)) g.DrawEllipse(light, mx - 12, my - 12, 24, 24);
            ry += 314;
            Center(g, wheelHex ?? s.ColAccent.ToUpperInvariant(), pill, selected, new RectangleF(right.X + 24, ry, right.Width - 48, 34));
            ry += 42;
            Button(g, pill, new RectangleF(right.X + 24, ry, right.Width - 48, 56), "RESET COLORS", false, "dash:opt:colors:reset");
            ry += 72;
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString("Changes this panel right away. Background, panel and text colors, and the desktop window: Options → Colors.", small, Brush(Muted),
                    new RectangleF(right.X + 24, ry, right.Width - 48, right.Bottom - ry - 12), wrap);
        }

        // ---- building blocks
        float SwitchRow(Graphics g, Font body, RectangleF card, float y, string label, bool on, string action, float h = 62)
        {
            RectangleF row = new RectangleF(card.X + 12, y, card.Width - 24, h);
            if (Hover(row)) FillRound(g, row, 10, CardHover, CardHover);
            g.DrawString(label, body, Brush(Text), row.X + 12, row.Y + (h - body.Height) / 2);
            DrawSwitch(g, new RectangleF(row.Right - 86, row.Y + (h - 36) / 2, 72, 36), on);
            AddHit(row, action);
            return y + h + 6;
        }

        void Button(Graphics g, Font f, RectangleF r, string text, bool primary, string action)
        {
            bool hov = Hover(r);
            FillRound(g, r, 12, primary ? Accent : (hov ? CardHover : Bg), primary ? Accent : (hov ? Accent : Border));
            Center(g, text, f, primary ? Bg : Text, r);
            AddHit(r, action);
        }

        void Chip(Graphics g, Font f, RectangleF r, string text, bool on, string action)
        {
            FillRound(g, r, 10, on ? AccentDim : (Hover(r) ? CardHover : Bg), on ? Accent : Border);
            Center(g, text, f, on ? Accent : Muted, r);
            AddHit(r, action);
        }

        // "LABEL  [-]  value  [+]"
        void Stepper(Graphics g, Font small, Font pill, RectangleF r, string label, string value, string minus, string plus)
        {
            FillRound(g, r, 12, Bg, Border);
            g.DrawString(label, small, Brush(Muted), r.X + 12, r.Y + (r.Height - small.Height) / 2);
            RectangleF p = new RectangleF(r.Right - 44, r.Y + 4, 40, r.Height - 8), m = new RectangleF(p.X - 124, p.Y, 40, p.Height);
            Button(g, pill, m, "−", false, minus);
            Button(g, pill, p, "+", false, plus);
            Center(g, value, pill, Accent, new RectangleF(m.Right, r.Y, p.X - m.Right, r.Height));
        }

        float DeviceRow(Graphics g, Font small, Font pill, RectangleF card, float y, string label, string device, string action)
        {
            g.DrawString(label, small, Brush(Muted), card.X + 24, y);
            RectangleF change = new RectangleF(card.Right - 24 - 120, y + 22, 120, 40);
            using (Font df = new Font("Segoe UI", 19f, GraphicsUnit.Pixel))
            using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
                g.DrawString(device.Length > 0 ? device : "none", df, Brush(device.Length > 0 ? Text : Muted), new RectangleF(card.X + 24, y + 22, change.X - card.X - 34, 44), one);
            Button(g, pill, change, "CHANGE", false, action);
            return y + 68;
        }

        void DrawSwitch(Graphics g, RectangleF r, bool on)
        {
            FillRound(g, r, r.Height / 2, on ? Accent : Off, on ? Accent : Off);
            float k = r.Height - 10;
            using (SolidBrush b = new SolidBrush(on ? Bg : Text))
                g.FillEllipse(b, on ? r.Right - k - 5 : r.X + 5, r.Y + 5, k, k);
        }

        static Bitmap MakeColorWheel(int size)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            double radius = size / 2.0;
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            {
                double dx = x + 0.5 - radius, dy = y + 0.5 - radius, d = Math.Sqrt(dx * dx + dy * dy);
                if (d > radius) continue;
                double h = Math.Atan2(dy, dx) * 180 / Math.PI; if (h < 0) h += 360;
                bmp.SetPixel(x, y, FromHsv(h, Math.Min(1, d / radius), 1));
            }
            return bmp;
        }

        static Color FromHsv(double h, double s, double v)
        {
            double c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c, r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; } else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; } else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
            return Color.FromArgb(255, (int)Math.Round((r + m) * 255), (int)Math.Round((g + m) * 255), (int)Math.Round((b + m) * 255));
        }

        static void ToHsv(Color c, out double h, out double s, out double v)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            h = 0; if (d > 0) { if (max == r) h = 60 * (((g - b) / d) % 6); else if (max == g) h = 60 * ((b - r) / d + 2); else h = 60 * ((r - g) / d + 4); if (h < 0) h += 360; }
            s = max == 0 ? 0 : d / max; v = max;
        }

        static void DrawIcon(Graphics g, RectangleF r)
        {
            Color acc = Accent.IsEmpty ? Theme.FromHex(Theme.DefAccent, Color.Teal) : Accent, bg = Bg.IsEmpty ? Theme.FromHex(Theme.DefBg, Color.Black) : Bg;
            DrawIcon(g, r, acc, bg);
        }

        static void DrawIcon(Graphics g, RectangleF r, Color acc, Color bg)
        {
            FillRound(g, r, r.Width * 0.22f, acc, acc);
            float w = r.Width * 0.14f, gap = r.Width * 0.07f, x = r.X + r.Width * 0.2f, bottom = r.Y + r.Height * 0.8f;
            float[] h = { 0.3f, 0.5f, 0.42f };
            using (SolidBrush b = new SolidBrush(bg))
                for (int i = 0; i < 3; i++) g.FillRectangle(b, x + i * (w + gap), bottom - r.Height * h[i], w, r.Height * h[i]);
        }

        // 256x256 icon for the dashboard's apps bar
        public static Bitmap Thumbnail(Color accent, Color background)
        {
            Bitmap bmp = new Bitmap(256, 256, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                DrawIcon(g, new RectangleF(16, 16, 224, 224), accent, background);
            }
            return bmp;
        }

        static void Center(Graphics g, string s, Font f, Color c, RectangleF r)
        {
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(s, f, Brush(c), r, sf);
        }

        static Dictionary<int, SolidBrush> brushes = new Dictionary<int, SolidBrush>();
        static SolidBrush Brush(Color c)
        {
            SolidBrush b;
            if (!brushes.TryGetValue(c.ToArgb(), out b)) { b = new SolidBrush(c); brushes[c.ToArgb()] = b; }
            return b;
        }

        static void FillRound(Graphics g, RectangleF r, float radius, Color fill, Color border)
        {
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddArc(r.X, r.Y, d, d, 180, 90);
                p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                p.CloseFigure();
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                if (border != fill) using (Pen pen = new Pen(border, 2)) g.DrawPath(pen, p);
            }
        }
    }
}
