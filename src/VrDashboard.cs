// The OSC Stats panel inside the SteamVR dashboard (icon in the apps bar). Drawn with GDI+,
// clicked with the controller laser (SteamVR sends mouse events). One tab per tab of the window:
// SteamVR dashboard and Options popup. Uses your colors. (C# 5)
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
        internal string[] PreferredTabs = new string[0];
        internal int DesktopFps = 60, DesktopMaxFps = 144;
        internal bool DesktopRenderBoost, DesktopOpenOnStartup = true;
        internal DesktopResourceBudgets DesktopBudgets = DesktopResourceBudgets.Unlimited;
        internal double DesktopWidth = VrDesktop.DefaultWidth, DesktopCurvature, DesktopOpacity = 100;
        internal int DesktopOrigin;
        internal bool DesktopAdmin;
        internal int IdleSeconds = 1800, WakeSeconds = 30, SleepColor = 2;
        internal SteamVrResolution VrResolution;
        internal bool SleepEnabled, SleepStatusEnabled, SleepMute, SleepChangeResolution, AutoAvatar;
        internal int SleepResolution = Config.DefaultSleepResolution;
        internal bool Sleeping, SleepGameRunning;
        internal string ExitAvatarStatus = "";
        internal string SleepText = "", SleepResolutionStatus = "", ExitAvatar = "", VrcAutomationStatus = "";
        // colors
        public string ColAccent = Theme.DefAccent, ColBg = Theme.DefBg, ColCard = Theme.DefCard, ColText = Theme.DefText;
        public bool LightTheme = true;
        // Stats
        public bool ChatboxOn, OverlayVisible, Paused, AutoLaunch, AutoLaunchKnown;
        public string OutputMode = "both", Attach = "hmd";
        public string ChatboxPreview = "", StatusLine = "";
        internal string OscStatus = "";
        internal double? AppCpu, AppGpu, AppVram, AppRam;
        public List<string> ModuleTitles = new List<string>();
        public List<bool> ModuleEnabled = new List<bool>();
        // Overlay
        public bool OvFit; public int OvOpacity = 100; public double OvWidth = 0.17; public string OverlayPreview = "";
        public bool NowPlayingOverlay = true;
        public Config.Placement NowPlayingPlacement = Config.DefaultPopupPlacement();
        public TwitchChatState Twitch = new TwitchChatState("Sign in to Twitch.", "", "", false, new string[0]);
        public bool StreamOverlay;
        public string StreamAttach = "hmd", StreamFont = "Segoe UI", StreamChannel = "", StreamModerationStatus = "";
        internal TwitchRoleAccess StreamRoleAccess;
        internal bool StreamRedeemAuthorization;
        public int StreamFontSize = 29;
        public double StreamHeight = 0.24;
        internal TwitchActivity StreamAlertPopups;
        public int StreamBackgroundOpacity = Config.DefaultFloatingBackgroundOpacity;
        public Config.Placement StreamPlacement = Config.DefaultTwitchPlacement("hmd");
        // Devices
        public List<VrDevice> Devices = new List<VrDevice>();
        public string TrackerPowerStatus = "";
        public bool BatShow, BatRight, BatLow; public int BatWarn = 20;
        // Tracking
        public bool SmoothOn; public int SmoothHmd, SmoothCtrl, SmoothTrk; public string SmoothStatus = "";
        public string CalStatus = "", CalRef = "", CalTarget = "";
        public string CalRefSerial = "", CalTargetSerial = "";
        public bool CalQuick;
        public string CalOffsetSystem = "";
        public double[] CalOffset = new double[6];
        public readonly List<CalDevice> CalReferences = new List<CalDevice>(), CalTargets = new List<CalDevice>(), CalTrackers = new List<CalDevice>();
        public bool CalBusy, CalEnabled, CalContinuous, CalHide;
        public int CalCheck = 5; public double CalMm = 5, CalQuickContactCm = 6;
        public bool LossOn; public string LossStatus = ""; public int LossStrength = 100;
        // Body (camera full-body tracking)
        public bool CamOn, CamKnees, CamSend, CamModel; public string CamStatus = "", CamCal = ""; public float[] CamSkeleton; public Bitmap CamPreview;
        public int CamSmoothing = 50;
        // Discord
        public bool DcVoiceEnabled, DcMuted, DcDeafened, DcPttActive, DcTalking, DcPtt, DcAutoPtt, DcPttFollowsSteamVr, DcPopups, DcEmotes, DcRpc;
        public string DcPopupStatus = "", DcVoiceStatus = "";
        public int DcPopupSource;   // index into PopupSources
        // Chat
        public bool StatusOn;
        public string StatusNow = "";
        public List<string> ChatLines = new List<string>();
        public int StatusSeconds = 10;
        // Playspace
        public bool SpDrag, SpGravity, SpHideBoundary, SpCenter; public bool SpRestoreFloor = true, CloseWithSteamVr; public double SpSens = 1, SpGrav = 9.8, SpBedH = 0.6; public bool SpBed;
        public bool SpCalActive, SpTriggerDetected, SpStandPhase, SpAutoHeight, SpBothFloor, SpCapturingBoth; public int SpCalProgress;
        public string SpStatus = "", SpFloor = "";
        internal string SpController = "";
        internal readonly List<CalDevice> SpControllers = new List<CalDevice>(); public double SpMeasuredHeight = double.NaN, SpHeightOffset;
        // VRChat
        public bool VcRelaunch, VcAvatar, VcLoggedIn, VcAutoInvite, VcPromptInviteRequests, VcReply, VcPromptInvites; public double VcEye = double.NaN; public int VcWhitelistCount;
        public string VcRelaunchStatus = "", VcLastWorld = "", VcAvatarStatus = "", VcAccount = "", VcInviteStatus = "";
        internal string VcUserId = "";
        internal KeyValuePair<string, string>[] VcSavedAccounts = new KeyValuePair<string, string>[0];
        internal InstancePlayer[] RosterPlayers = new InstancePlayer[0];
        internal InstanceInfo RosterRoom;
        internal bool RosterActionBusy;
        internal bool? RosterFriendship;
        internal string RosterAccountName = "";
        internal InstanceProfile RosterPlayer;
        internal string RosterWorld = "", RosterPlayerId, RosterStatus = "";
        public bool GamesBusy, GameSteamVrRunning, GameVrChatRunning;
        internal string GamesVrChatPath = "", GamesSteamVrPath = "";
        public string GamesStatus = "";
        public string VrcFaceStatus = "";
        public bool VcHeightOn; public double VcHeightMeters = 1.6;
        public bool VcIrlHeight; public double VcIrlMeters = double.NaN;
        internal string VcHeightStatus = "";
        public List<string> VcFriends = new List<string>();   // "usr_...|Display name"
        public List<string> VcWhitelist = new List<string>();
        public string VcFriendsStatus = "";
        // Options
        public bool CheckUpdates, UpdatePrompt; public string Version = "", UpdateStatus = "", UpdateTag = "", UpdateNotes = "";
        public int KeyboardLayout = 100, KeyboardScale = VrKeyboard.DefaultScale;
        internal float[] KeyboardOffset = new float[3];
        internal bool KeyboardSavedPin;
        public string KeyboardColor = "";
        internal int OverlayRenderScale = 200, OverlayAntialiasing;
        internal bool OverlayLowLatency, MenuPanels60Fps;
        internal OverlayRenderProfile[] OverlayProfiles = OverlayRenderProfile.Defaults();
        internal VrKeyboard.Rotation KeyboardRotation;
        public bool CalibrationDriverInstalled, CalibrationDriverOutdated;
        internal Engine.DriverInstall InstallingDriver;
        public string DriverInstallStatus = "";

        public string Sig()
        {
            System.Text.StringBuilder b = new System.Text.StringBuilder();
            foreach (object o in new object[] { ColAccent, ColBg, ColCard, ColText, LightTheme, ChatboxOn, OverlayVisible, Paused, AutoLaunch, OutputMode, Attach,
                ChatboxPreview, StatusLine, OscStatus, ResourceValue(AppCpu, false), ResourceValue(AppGpu, false), ResourceValue(AppVram, true), ResourceValue(AppRam, true),
                string.Join(",", ModuleTitles.ToArray()), string.Join(",", ModuleEnabled.ConvertAll(x => x ? "1" : "0").ToArray()),
                OvFit, OvOpacity, OvWidth, OverlayPreview, BatShow, BatRight, BatLow, BatWarn, TrackerPowerStatus,
                NowPlayingOverlay, NowPlayingPlacement.X, NowPlayingPlacement.Y, NowPlayingPlacement.Z, NowPlayingPlacement.Pitch, NowPlayingPlacement.Yaw, NowPlayingPlacement.Roll,
                Twitch.Status, Twitch.Login, Twitch.Channel, Twitch.SigningIn, string.Join("¦", Twitch.Lines), StreamOverlay, StreamAttach, StreamFont, StreamFontSize, StreamBackgroundOpacity,
                StreamChannel, StreamModerationStatus, StreamRoleAccess, StreamRedeemAuthorization, StreamHeight, StreamAlertPopups, Twitch.Chatters.Length, Twitch.Revision,
                StreamPlacement.X, StreamPlacement.Y, StreamPlacement.Z, StreamPlacement.Pitch, StreamPlacement.Yaw, StreamPlacement.Roll, StreamPlacement.Width,
                SmoothOn, SmoothHmd, SmoothCtrl, SmoothTrk, SmoothStatus, CalStatus, CalRef, CalTarget, CalRefSerial, CalTargetSerial, CalBusy, CalQuick, CalEnabled, CalContinuous, CalHide,
                CalCheck, CalMm, CalQuickContactCm, CalOffsetSystem, string.Join(",", CalOffset), LossOn, LossStatus, LossStrength, CamOn, CamKnees, CamSend, CamModel, CamStatus, CamCal, CamSmoothing,
                CamSkeleton == null ? "" : CamSkeleton[46].ToString("0.00") + CamSkeleton[47].ToString("0.00") + CamSkeleton[54].ToString("0.00") + CamSkeleton[55].ToString("0.00"),
                DcVoiceEnabled, DcMuted, DcDeafened, DcPttActive, DcTalking, DcPtt, DcAutoPtt, DcPttFollowsSteamVr, DcPopups, DcPopupSource, DcEmotes, DcRpc, DcPopupStatus, DcVoiceStatus,
                CheckUpdates, Version, UpdateStatus, UpdatePrompt, UpdateTag, UpdateNotes, KeyboardLayout, KeyboardScale, KeyboardColor, KeyboardRotation,
                string.Join(",", KeyboardOffset), KeyboardSavedPin,
                OverlayRenderScale, OverlayAntialiasing, OverlayLowLatency, MenuPanels60Fps, DesktopFps, DesktopMaxFps, DesktopAdmin, DesktopRenderBoost, string.Join(",", OverlayProfiles), CalibrationDriverInstalled, CalibrationDriverOutdated, InstallingDriver, DriverInstallStatus,
                StatusOn, StatusNow, string.Join("¦", ChatLines.ToArray()), StatusSeconds, SpDrag, SpGravity, SpHideBoundary, SpCenter, SpSens, SpGrav, SpStatus, SpFloor, SpMeasuredHeight, SpHeightOffset, SpBed, SpBedH, SpRestoreFloor, CloseWithSteamVr, SpCalActive, SpTriggerDetected, SpStandPhase, SpAutoHeight, SpBothFloor, SpCapturingBoth, SpCalProgress,
                VcRelaunch, VcAvatar, VcLoggedIn, VcAutoInvite, VcPromptInviteRequests, VcReply, VcPromptInvites, VcEye, VcWhitelistCount, VcRelaunchStatus, VcLastWorld, VcAvatarStatus, VcAccount, VcInviteStatus, VcHeightOn, VcHeightMeters, VcHeightStatus, VcIrlHeight, VcIrlMeters,
                VcUserId, string.Join("¦", Array.ConvertAll(VcSavedAccounts, a => a.Key + ":" + a.Value)),
                string.Join("¦", Array.ConvertAll(RosterPlayers, p => p.Id + ":" + p.Name + ":" + p.Avatar)),
                RosterWorld, RosterAccountName, RosterActionBusy, RosterFriendship, RosterPlayerId, RosterStatus, RosterPlayer == null ? "" : RosterPlayer.About + RosterPlayer.AvatarId + RosterPlayer.Friend,
                SleepEnabled, SleepStatusEnabled, SleepMute, Sleeping, SleepGameRunning, IdleSeconds, WakeSeconds, SleepColor, SleepText, SleepChangeResolution, SleepResolution, SleepResolutionStatus, VrResolution.Label, AutoAvatar, ExitAvatar, ExitAvatarStatus, VrcAutomationStatus,
                GamesBusy, GamesStatus, GameSteamVrRunning, GameVrChatRunning, GamesVrChatPath, GamesSteamVrPath,
                string.Join("¦", VcFriends.ToArray()), string.Join("¦", VcWhitelist.ToArray()), VcFriendsStatus, VrcFaceStatus })
                b.Append(o).Append('|');
            foreach (VrDevice d in Devices) b.Append(d.Serial).Append('|').Append(d.Name).Append(d.Percent).Append(d.Charging).Append(d.Show).Append(d.CanPowerOff).Append(';');
            foreach (CalDevice d in CalReferences) b.Append('|').Append(d.Serial).Append(':').Append(d.DisplayName);
            b.Append('|');
            foreach (CalDevice d in CalTargets) b.Append('|').Append(d.Serial).Append(':').Append(d.DisplayName);
            foreach (CalDevice d in CalTrackers) b.Append('|').Append(d.Serial).Append(':').Append(d.DisplayName);
            for (int i = 0; i < DesktopResourceBudgets.Keys.Length; i++) b.Append('|').Append(DesktopBudgets[i]);
            b.Append('|').Append(DesktopWidth).Append('|').Append(DesktopCurvature).Append('|').Append(DesktopOpacity).Append('|').Append(DesktopOrigin);
            b.Append('|').Append(DesktopOpenOnStartup);
            b.Append('|').Append(SpController);
            foreach (CalDevice d in SpControllers) b.Append('|').Append(d.Serial).Append(':').Append(d.Name);
            return b.ToString();
        }

        internal static string ResourceValue(double? value, bool memory)
        {
            if (!value.HasValue) return "—";
            return memory ? (value.Value * 1024).ToString("0", CultureInfo.CurrentCulture) + " MiB" :
                value.Value.ToString("0.0", CultureInfo.CurrentCulture) + "%";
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
        internal sealed class TextField
        {
            public string Id, Label, Value;
            public int Limit;
            public RectangleF Bounds;
            public Action<string> Change, Commit;
            public bool SelectExisting;
        }
        readonly Dictionary<string, TextField> textFields = new Dictionary<string, TextField>();
        readonly Dictionary<string, VrKeyboard.Key> keyboardKeys = new Dictionary<string, VrKeyboard.Key>();
        readonly List<KeyValuePair<RectangleF, string>> spatialKeys = new List<KeyValuePair<RectangleF, string>>();
        internal bool SpatialKeyboard;
        internal bool KeyboardFocused { get { return focusedText != null; } }
        internal bool DesktopKeyboardFocused { get { return desktopTyping != null; } }
        Action<string, bool> desktopTyping;
        sealed class KeyboardPointer
        {
            public PointF Position = new PointF(-1, -1);
            public string Pressed;
            public string Modifier;
            public VrKeyboard.Key Repeat;
            public string RepeatText;
            public DateTime RepeatAt;
        }
        readonly KeyboardPointer[] keyboardPointers = { new KeyboardPointer(), new KeyboardPointer() };
        internal bool KeyboardPinned;
        TextField focusedText;
        bool keyboardShift, keyboardCaps, keyboardCtrl, selectAll;
        int caret;
        string keyboardPreview = "";
        public readonly Queue<string> Actions = new Queue<string>();
        public bool Dirty = true;
        DateTime quitArmedUntil = DateTime.MinValue, clearArmedUntil = DateTime.MinValue;
        bool wasArmed;
        bool spaceHelpOpen;
        bool optionsOpen;
        int renderTarget;
        string gameRestartPending;
        DateTime gameRestartUntil;

        public static readonly string[][] Pages = {
            new[] { "stats", "STATS" }, new[] { "overlay", "OVERLAY" }, new[] { "devices", "DEVICES" },
            new[] { "tracking", "TRACKING" }, new[] { "camera", "BODY" }, new[] { "playspace", "PLAYSPACE" }, new[] { "chat", "CHAT" }, new[] { "vrchat", "VRCHAT" }, new[] { "games", "GAMES" }, new[] { "discord", "DISCORD" }, new[] { "streaming", "STREAM" }, new[] { "desktop", "DESKTOP" },
            new[] { "rendering", "OVERLAY RENDERING" }, new[] { "input", "INPUT" } };
        static readonly string[] AllPageKeys = Array.ConvertAll(Pages, page => page[0]);
        public string Page = "stats";
        internal const string RosterSelectAction = "dash:vrc:roster:select:";
        internal const string RosterPlayerAction = "dash:vrc:roster:action:";
        internal bool RosterOpen { get { return Page == "vrchat" && openMenu == "roster"; } }
        internal const string GameMenuCloseAction = "gamemenu:close";

        internal void CloseRoster()
        {
            if (!RosterOpen) return;
            BlurText();
            ResetPanelInput();
            openMenu = null; menuOffset = 0; menuScrollRemainder = 0;
            rosterConfirmation.Clear();
            Dirty = true;
        }

        internal void OpenRoster()
        {
            BlurText();
            ResetPanelInput();
            optionsOpen = false;
            Page = "vrchat"; openMenu = "roster"; menuOffset = 0; menuScrollRemainder = 0;
            rosterConfirmation.Clear();
            Dirty = true;
        }

        // The close / clear buttons disarm themselves after 4 s; tells the engine to redraw when that happens.
        public void Tick()
        {
            bool armed = DateTime.Now < quitArmedUntil || DateTime.Now < clearArmedUntil;
            if (armed != wasArmed) { wasArmed = armed; Dirty = true; }
            if (gameRestartPending != null && DateTime.UtcNow >= gameRestartUntil) { gameRestartPending = null; Dirty = true; }
            if (rosterConfirmation.Expire()) Dirty = true;
            RepeatKeyboard(DateTime.UtcNow);
        }

        // colors: from your settings (same mix as the window)
        static Color Bg, Card, CardHover, Border, Accent, AccentDim, Text, Muted, Off;
        static Color Warn, Danger;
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
            bool lightBackground = Bg.GetBrightness() > 0.5f;
            AccentDim = Theme.Mix(Card, Accent, lightBackground ? 0.15 : 0.30);
            Muted = Theme.Mix(Card, Text, lightBackground ? 0.70 : 0.55);
            Off = Theme.Mix(Card, Text, 0.15);
            Warn = Theme.WarnOn(Bg);
            Danger = Theme.DangerOn(Bg);
        }

        // ---- sliders (Tracking page): drag with the laser; the value shows right away, then follows the saved setting
        readonly Dictionary<string, RectangleF> sliderRects = new Dictionary<string, RectangleF>();
        readonly Dictionary<string, KeyValuePair<int, DateTime>> sliderOverride = new Dictionary<string, KeyValuePair<int, DateTime>>();
        string dragSlider;
        RectangleF colorWheelScreen, brightnessScreen;
        bool dragColorWheel;
        string wheelHex, wheelAction;
        double keyboardHue, keyboardSaturation;
        DateTime wheelSentAt = DateTime.MinValue;
        static Bitmap colorWheel;
        internal static readonly string[] StreamAxes = { "x", "y", "z", "pitch", "yaw", "roll", "width", "font", "height" };
        internal static int StreamSteps(int axis) { return axis < 3 ? 200 : axis < 6 ? 360 : axis == 6 ? 97 : axis == 7 ? 28 : 90; }
        string streamSliderAttach;
        MaintenanceAction? maintenancePrompt;
        const string RotationSliderPrefix = "input:rotation:set:";

        void SliderAt(float x)
        {
            RectangleF r;
            if (dragSlider == null || !sliderRects.TryGetValue(dragSlider, out r)) return;
            bool streaming = dragSlider.StartsWith("stream:", StringComparison.Ordinal);
            bool rotation = dragSlider.StartsWith(RotationSliderPrefix, StringComparison.Ordinal);
            int rotationRange = rotation ? VrKeyboard.RotationRange(dragSlider[RotationSliderPrefix.Length] - '0') : 0;
            int steps = streaming ? StreamSteps(Array.IndexOf(StreamAxes, dragSlider.Substring(7))) :
                rotation ? rotationRange * 2 : dragSlider == "vrcheight" ? Config.VrcHeightSteps : dragSlider == "standingheight" ? 200 :
                dragSlider == "flooroffset" ? 400 : dragSlider == "input:scale" ? VrKeyboard.MaxScale - VrKeyboard.MinScale :
                dragSlider == "space:sens" ? Config.DragSensitivitySteps : dragSlider == "desktopfps" ? desktopFpsSteps :
                dragSlider == "vrcidle" ? VrcIdleSteps : dragSlider == "vrcwake" ? 115 : dragSlider == "vrcresolution" ? SleepResolutionSteps :
                dragSlider == "desktopwidth" ? DesktopWidthSteps : dragSlider == "desktopopacity" || dragSlider == "desktoptransparency" ? 80 : 100;
            int v = (int)Math.Round(Math.Max(0, Math.Min(1, (x - r.X) / r.Width)) * steps);
            KeyValuePair<int, DateTime> cur;
            if (sliderOverride.TryGetValue(dragSlider, out cur) && cur.Key == v) return;
            sliderOverride[dragSlider] = new KeyValuePair<int, DateTime>(v, DateTime.Now);
            lock (Actions) Actions.Enqueue(rotation ? "dash:" + dragSlider + ":" + (v - rotationRange) :
                streaming ? "dash:" + dragSlider + ":" + v :
                dragSlider == "standingheight" ? "dash:number:space:standingheight:" + ((v + 50) / 100.0).ToString("0.00", CultureInfo.InvariantCulture) :
                dragSlider == "flooroffset" ? "dash:number:space:flooroffset:" + ((v - 200) / 100.0).ToString("0.00", CultureInfo.InvariantCulture) :
                dragSlider == "input:scale" ? "dash:input:scaleset:" + (VrKeyboard.MinScale + v) :
                dragSlider == "space:sens" ? "dash:number:space:sens:" + (Config.MinDragSensitivity + v * Config.DragSensitivityStep).ToString("0.00", CultureInfo.InvariantCulture) :
                dragSlider == "desktopfps" ? "dash:render:desktopfps:" + (v + 30) :
                dragSlider == "desktopwidth" ? "dash:render:desktop:width:" + DesktopWidthAt(v).ToString("0.00", CultureInfo.InvariantCulture) :
                dragSlider == "desktopcurve" ? "dash:render:desktop:curve:" + v :
                dragSlider == "desktopopacity" ? "dash:render:desktop:opacity:" + (v + 20) :
                dragSlider == "desktoptransparency" ? "dash:render:desktop:opacity:" + (100 - v) :
                dragSlider == "vrcidle" ? "dash:vrc:automation:idle:" + (Config.MinVrcIdleSeconds + v * Config.VrcIdleStepSeconds) :
                dragSlider == "vrcwake" ? "dash:vrc:automation:wake:" + (v + 5) :
                dragSlider == "vrcresolution" ? "dash:vrc:automation:resolution:" + (Config.MinSleepResolution + v) :
                dragSlider == "vrcheight" ? "dash:vrc:heightset:" + v : dragSlider == "lossstr" ? "dash:loss:strset:" + v : "dash:smooth:" + dragSlider + ":" + v);
            Dirty = true;
        }
        int SliderValue(string name, int saved)
        {
            KeyValuePair<int, DateTime> o;
            if (sliderOverride.TryGetValue(name, out o))
            {
                if ((DateTime.Now - o.Value).TotalSeconds < 3 && o.Key != saved) return o.Key;
                if (dragSlider != name) sliderOverride.Remove(name);
            }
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
            if (focusedText != null && pressed != focusedText.Id &&
                (pressed == null || (!pressed.StartsWith("keyboard:", StringComparison.Ordinal) &&
                    pressed != "dash:input:rotation:reset" &&
                    (Page != "input" || (pressed != "colorwheel" && pressed != "keybrightness")) &&
                    !pressed.StartsWith("slider:" + RotationSliderPrefix, StringComparison.Ordinal)))) BlurText();
            if (pressed != null && pressed.StartsWith("slider:"))
            {
                dragSlider = pressed.Substring(7);
                if (dragSlider.StartsWith(RotationSliderPrefix, StringComparison.Ordinal)) sliderOverride.Remove(dragSlider);
                SliderAt(x);
            }
            else if (pressed == "colorwheel" || pressed == "keybrightness") { dragColorWheel = true; ColorWheelAt(x, y, true); }
        }
        public void MouseUp(float x, float y)
        {
            mouse = new PointF(x, y);
            if (dragSlider != null) { SliderAt(x); dragSlider = null; pressed = null; Dirty = true; return; }
            if (dragColorWheel) { ColorWheelAt(x, y, true); dragColorWheel = false; pressed = null; Dirty = true; return; }
            string a = HitAt(mouse);
            if (a == "dash:input:rotation:reset" && a == pressed) ClearRotationPreview();
            TextField field;
            VrKeyboard.Key key;
            if (a == "keyboard:done" && a == pressed) BlurText();
            else if (a != null && a == pressed && keyboardKeys.TryGetValue(a, out key)) PressKey(key);
            else if (a == "keyboard:panel" && a == pressed) { }
            else if (a != null && a == pressed && textFields.TryGetValue(a, out field)) FocusText(field);
            else if (a == "arm-quit" && a == pressed) quitArmedUntil = DateTime.Now.AddSeconds(4);   // handled here, no action
            else if (a == "arm-clear" && a == pressed) clearArmedUntil = DateTime.Now.AddSeconds(4);
            else if (a == pressed && (a == "options:toggle" || a == "options:close"))
            {
                optionsOpen = a == "options:toggle" && !optionsOpen;
                openMenu = null;
                BlurText();
            }
            else if (a == "roster:open" && a == pressed) OpenRoster();
            else if (a == pressed && (a == "roster:bio-up" || a == "roster:bio-down"))
                ScrollRosterBio(a == "roster:bio-up" ? -85 : 85);
            else if (a == "chat:submit" && a == pressed)
            {
                if (chatDraft.Trim().Length != 0)
                {
                    lock (Actions) Actions.Enqueue("dash:chat:send:" + Uri.EscapeDataString(chatDraft.Trim()));
                    chatDraft = "";
                }
            }
            else if (a == "options:panel" && a == pressed) { }
            else if (a == "streamtests:inside" && a == pressed) { }
            else if (a != null && a == pressed && a.StartsWith("dash:stream:test:", StringComparison.Ordinal))
            {
                if (a.StartsWith("dash:stream:test:chat:", StringComparison.Ordinal)) streamQuery = "";
                openMenu = null;
                lock (Actions) Actions.Enqueue(a);
            }
            else if (a != null && a == pressed && a.StartsWith("page:", StringComparison.Ordinal))
            {
                Page = a.Substring(5);
                openMenu = null;
                gameRestartPending = null;
            }
            else if (a != null && a == pressed && (a.StartsWith("dash:render:select:", StringComparison.Ordinal) ||
                a.StartsWith("dash:render:desktop:origin:", StringComparison.Ordinal)))
            {
                openMenu = null;
                lock (Actions) Actions.Enqueue(a);
            }
            else if (a != null && a == pressed && a.StartsWith("renderTarget:", StringComparison.Ordinal))
            {
                renderTarget = int.Parse(a.Substring("renderTarget:".Length), CultureInfo.InvariantCulture);
                openMenu = null;
            }
            else if (a != null && a == pressed && VrGames.IsGameRestart(a))
            {
                if (gameRestartPending == a && DateTime.UtcNow < gameRestartUntil)
                {
                    gameRestartPending = null;
                    lock (Actions) Actions.Enqueue(a);
                }
                else
                {
                    gameRestartPending = a;
                    gameRestartUntil = DateTime.UtcNow.AddSeconds(8);
                }
            }
            else if (a != null && a == pressed && a.StartsWith("menu:"))
            {
                string menu = a.Substring(5);
                if (a == "menu:close" || openMenu == menu) openMenu = null;
                else
                {
                    openMenu = menu;
                    if (menu == "caloffset") calibrationOffsetDraft = null;
                    if (menu == "grantmod") { grantUsername = grantChannel = grantError = ""; }
                    menuOffset = CalibrationMenuOpen ? -1 : 0;
                    menuScrollRemainder = 0;
                }
            }
            else if (a == "caloffset:apply" && a == pressed && calibrationOffsetDraft != null)
            {
                lock (Actions) Actions.Enqueue("dash:cal:offset:apply:" + Uri.EscapeDataString(calibrationOffsetSystem) + ":" +
                    string.Join(":", Array.ConvertAll(calibrationOffsetDraft, n => n.ToString("R", CultureInfo.InvariantCulture))));
                openMenu = null;
            }
            else if (a == "menupage:prev" && a == pressed) menuOffset = Math.Max(0, menuOffset - MenuPageSize);
            else if (a == "menupage:next" && a == pressed) menuOffset += MenuPageSize;
            else if (a != null && a == pressed && a.StartsWith("dash:vrc:account:use:", StringComparison.Ordinal))
            { openMenu = null; lock (Actions) Actions.Enqueue(a); }
            else if (a != null && a == pressed && a.StartsWith(RosterSelectAction, StringComparison.Ordinal))
            { rosterConfirmation.Clear(); lock (Actions) Actions.Enqueue(a); }
            else if (a != null && a == pressed && a.StartsWith(RosterPlayerAction, StringComparison.Ordinal))
            {
                if (rosterConfirmation.Click(a)) lock (Actions) Actions.Enqueue(a);
            }
            else if (a != null && a == pressed && a.StartsWith("moduser:", StringComparison.Ordinal)) OpenModeration(a.Substring(8));
            else if (a != null && a == pressed && a.StartsWith("modmsg:", StringComparison.Ordinal)) OpenMessageModeration(a.Substring(7));
            else if (a == "mod:close" && a == pressed) moderationTarget = null;
            else if (a == "mod:timeout" && a == pressed) SendModeration(false);
            else if (a == "mod:ban" && a == pressed) SendModeration(true);
            else if (a == "mod:untimeout" && a == pressed) SendUserModeration(TwitchStreaming.Untimeout);
            else if (a == "mod:delete" && a == pressed && moderationTarget != null && moderationMessageId.Length > 0)
            {
                lock (Actions) Actions.Enqueue("dash:stream:delete:" + moderationTarget.ChannelId + ":" + moderationTarget.Id + ":" +
                    Uri.EscapeDataString(moderationMessageId));
                moderationTarget = null;
            }
            else if (a == "grantmod:authorize" && a == pressed)
            {
                openMenu = null;
                lock (Actions) Actions.Enqueue("dash:stream:modauth");
            }
            else if (a == "grantmod:add" && a == pressed)
            {
                string login;
                if (!TwitchStreaming.TryModeratorLogin(grantUsername, out login)) grantError = "Enter a Twitch username.";
                else
                {
                    openMenu = null;
                    lock (Actions) Actions.Enqueue("dash:stream:grantmod:" + grantChannel + ":" + login);
                }
            }
            else if (a == "space-help" && a == pressed) spaceHelpOpen = true;
            else if (a == "space-help-close" && a == pressed) spaceHelpOpen = false;
            else if (a != null && a == pressed && a.StartsWith("maintenance:", StringComparison.Ordinal))
            {
                string choice = a.Substring(12);
                if (choice == "confirm" && maintenancePrompt.HasValue)
                    lock (Actions) Actions.Enqueue("dash:opt:maintenance:" + maintenancePrompt.Value);
                MaintenanceAction action;
                maintenancePrompt = Enum.TryParse(choice, out action) ? (MaintenanceAction?)action : null;
            }
            else if (a != null && a == pressed && (a.StartsWith("dash:cal:ref:set:") || a.StartsWith("dash:cal:target:set:") || a.StartsWith("dash:cal:quick:set:") ||
                a.StartsWith("dash:space:controller:set:")))
            { openMenu = null; lock (Actions) Actions.Enqueue(a); }
            else if (a != null && a == pressed && a.StartsWith("dash:vrc:friend:")) { lock (Actions) Actions.Enqueue(a); }
            else if (a != null && a == pressed) { if (a == "cal:clear") clearArmedUntil = DateTime.MinValue; lock (Actions) Actions.Enqueue(a); }
            pressed = null; Dirty = true;
        }
        public void MouseLeave() { if (HitAt(mouse) != null) Dirty = true; mouse = new PointF(-1, -1); pressed = null; dragSlider = null; dragColorWheel = false; }
        internal void ResetPanelInput() { MouseLeave(); hits.Clear(); Dirty = true; }

        void FocusText(TextField field)
        {
            if (focusedText != null && focusedText.Id == field.Id) return;
            BlurText();
            focusedText = field;
            caret = field.Value.Length;
            keyboardShift = keyboardCaps = keyboardCtrl = selectAll = false;
            selectAll = field.SelectExisting;
            Dirty = true;
        }

        internal void BlurText()
        {
            TextField field = focusedText;
            if (field == null) return;
            focusedText = null;
            desktopTyping = null;
            ClearKeyboardPointers();
            Dirty = true;
            if (field.Commit != null) field.Commit(field.Value);
        }

        internal void FocusDesktopKeyboard(Action<string, bool> type)
        {
            if (desktopTyping != null) return;
            FocusText(new TextField { Id = "desktop-keyboard", Label = "Desktop keyboard", Value = "" });
            desktopTyping = type;
        }

        void PressKey(VrKeyboard.Key key, string repeatText = null)
        {
            if (focusedText == null) return;
            string text = focusedText.Value;
            string value = key.Input;
            if (desktopTyping != null && value != "shift" && value != "caps" && value != "ctrl")
            {
                if (value == "esc") BlurText();
                else
                {
                    bool control = keyboardCtrl || KeyboardModifierDown("ctrl");
                    desktopTyping(repeatText ?? (value == "character" ? key.Display(keyboardShift || KeyboardModifierDown("shift"), keyboardCaps) : value), control);
                    keyboardShift = keyboardCtrl = false;
                }
                Dirty = true;
                return;
            }
            switch (value)
            {
                case "esc":
                    if (focusedText.SelectExisting) focusedText.Commit = null;
                    BlurText(); return;
                case "enter": BlurText(); return;
                case "win": return;   // only types into Windows (the VR desktop)
                case "tab":
                    TextField next = null, first = null;
                    foreach (TextField field in textFields.Values)
                    {
                        if (field.Id == focusedText.Id) continue;
                        if (first == null || FieldOrder(field, first) < 0) first = field;
                        if (FieldOrder(field, focusedText) > 0 && (next == null || FieldOrder(field, next) < 0)) next = field;
                    }
                    if ((next ?? first) == null) BlurText(); else FocusText(next ?? first);
                    return;
                case "shift": keyboardShift = !keyboardShift; break;
                case "caps": keyboardCaps = !keyboardCaps; break;
                case "ctrl": keyboardCtrl = !keyboardCtrl; break;
                case "home": caret = 0; selectAll = false; break;
                case "end": caret = text.Length; selectAll = false; break;
                case "left": caret = selectAll ? 0 : PreviousCharacter(text, caret); selectAll = false; break;
                case "right": caret = selectAll ? text.Length : NextCharacter(text, caret); selectAll = false; break;
                case "backspace": case "delete":
                    int start = selectAll ? 0 : value == "backspace" ? PreviousCharacter(text, caret) : caret;
                    int end = selectAll ? text.Length : value == "delete" ? NextCharacter(text, caret) : caret;
                    SetKeyboardValue(text.Remove(start, end - start), start);
                    selectAll = false;
                    break;
                default:
                    if (repeatText == null && (keyboardCtrl || KeyboardModifierDown("ctrl")))
                    {
                        string shortcut = (key.Label ?? "").ToLowerInvariant();
                        if (shortcut == "a") selectAll = true;
                        // Windows clipboard: copy / cut the whole field (there's no partial selection), paste at the caret
                        else if (shortcut == "c" || shortcut == "x")
                        {
                            if (text.Length > 0 && WindowsClipboard.SetText(text) && shortcut == "x")
                                SetKeyboardValue("", 0);
                            selectAll = false;
                        }
                        else if (shortcut == "v")
                        {
                            string pasted = WindowsClipboard.GetText();
                            if (!string.IsNullOrEmpty(pasted))
                            {
                                pasted = pasted.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ');
                                int at = selectAll ? 0 : caret;
                                string before = selectAll ? "" : text.Substring(0, caret), after = selectAll ? "" : text.Substring(caret);
                                int room = Math.Max(0, focusedText.Limit - before.Length - after.Length);
                                if (pasted.Length > room) pasted = pasted.Substring(0, room);
                                SetKeyboardValue(before + pasted + after, at + pasted.Length);
                                selectAll = false;
                            }
                        }
                        keyboardCtrl = false;
                        break;
                    }
                    string insert = repeatText ?? (value == "character" ? key.Display(keyboardShift || KeyboardModifierDown("shift"), keyboardCaps) : value);
                    int index = selectAll ? 0 : caret;
                    string result = selectAll ? insert : text.Insert(caret, insert);
                    if (result.Length <= focusedText.Limit)
                    {
                        SetKeyboardValue(result, index + insert.Length);
                        selectAll = false;
                    }
                    keyboardShift = false;
                    break;
            }
            Dirty = true;
        }

        static int FieldOrder(TextField a, TextField b)
        {
            int y = a.Bounds.Y.CompareTo(b.Bounds.Y);
            return y != 0 ? y : a.Bounds.X.CompareTo(b.Bounds.X);
        }

        static int PreviousCharacter(string value, int index)
        {
            return index == 0 ? 0 : index - (index > 1 && char.IsSurrogatePair(value, index - 2) ? 2 : 1);
        }

        static int NextCharacter(string value, int index)
        {
            return index == value.Length ? index : index + (char.IsSurrogatePair(value, index) ? 2 : 1);
        }

        void SetKeyboardValue(string value, int index)
        {
            caret = index;
            if (focusedText.Value == value) return;
            focusedText.Value = value;
            if (focusedText.Change != null) focusedText.Change(value);
        }

        void DrawTextField(Graphics g, Font font, RectangleF bounds, string id, string label, string value, int limit,
            Action<string> change, Action<string> commit = null, bool top = false, string display = null)
        {
            bool focused = focusedText != null && focusedText.Id == id;
            if (focused) value = focusedText.Value;
            textFields[id] = new TextField { Id = id, Label = label, Value = value, Limit = limit, Bounds = Screen(bounds), Change = change, Commit = commit, SelectExisting = display != null };
            FillRound(g, bounds, 8, CardHover, focused ? Accent : Border);
            int margin = display == null ? 12 : 4;
            using (var format = new StringFormat { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter,
                LineAlignment = StringAlignment.Center, Alignment = display == null ? StringAlignment.Near : StringAlignment.Center })
                g.DrawString(!focused && display != null ? display : value.Length == 0 ? label : value + (selectAll && display != null ? "" : focused ? "│" : ""),
                    font, Brush(focused && selectAll && display != null ? Accent : value.Length == 0 ? Muted : Text),
                    new RectangleF(bounds.X + margin, bounds.Y, bounds.Width - margin * 2, bounds.Height), format);
            if (top) AddHitTop(bounds, id); else AddHit(bounds, id);
        }

        void DrawNumberField(Graphics g, Font font, RectangleF bounds, string key, double value, string display, bool top = false)
        {
            string original = double.IsNaN(value) ? "" : value.ToString("0.####", CultureInfo.InvariantCulture);
            DrawTextField(g, font, bounds, "number:" + key, "", original, 12, null, entry =>
            {
                double number;
                if (key == "vrc:sleepresolution") entry = entry.Trim().TrimEnd('%').TrimEnd();
                if (entry == original ||
                    (!double.TryParse(entry, NumberStyles.Float, CultureInfo.InvariantCulture, out number) &&
                     !double.TryParse(entry, NumberStyles.Float, CultureInfo.CurrentCulture, out number)) ||
                    double.IsNaN(number) || double.IsInfinity(number)) return;
                lock (Actions) Actions.Enqueue("dash:number:" + key + ":" + number.ToString("R", CultureInfo.InvariantCulture));
            }, top, display);
        }

        void ColorWheelAt(float x, float y, bool force)
        {
            if (wheelAction == null || colorWheelScreen.Width <= 0) return;
            double dx = x - (colorWheelScreen.X + colorWheelScreen.Width / 2), dy = y - (colorWheelScreen.Y + colorWheelScreen.Height / 2);
            double radius = colorWheelScreen.Width / 2, distance = Math.Sqrt(dx * dx + dy * dy);
            double saturation = Math.Min(1, distance / radius);
            double hue = Math.Atan2(dy, dx) * 180 / Math.PI; if (hue < 0) hue += 360;
            double value = 1;
            if (pressed == "keybrightness")
            {
                hue = keyboardHue;
                saturation = keyboardSaturation;
                value = Math.Max(0, Math.Min(1, 1 - (y - brightnessScreen.Top) / brightnessScreen.Height));
            }
            else if (Page == "input")
            {
                keyboardHue = hue;
                keyboardSaturation = saturation;
            }
            Color c = FromHsv(hue, saturation, value);
            string hex = string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
            wheelHex = hex; Dirty = true;
            if (!force && (DateTime.Now - wheelSentAt).TotalMilliseconds < 70) return;
            wheelSentAt = DateTime.Now;
            lock (Actions) Actions.Enqueue(wheelAction + hex);
        }

        // SteamVR sends controller touchpad/thumbstick scrolling as overlay scroll events.
        // Move one row per notch or gesture when a scrollable dropdown is open.
        public void MouseScroll(float delta, bool smooth)
        {
            if ((openMenu != "friends" && !RosterOpen && (openMenu != "moderation" || moderationTarget != null) && !CalibrationMenuOpen) || delta == 0) return;
            if (RosterOpen && rosterBioScreen.Contains(mouse))
            {
                if (rosterBioMax > 0) ScrollRosterBio(-delta * (smooth ? 100 : 68));
                return;
            }
            int rows;
            if (smooth)
            {
                menuScrollRemainder += delta;
                rows = (int)(Math.Abs(menuScrollRemainder) / 0.25f);
                if (rows == 0) return;
                delta = menuScrollRemainder;
                menuScrollRemainder -= Math.Sign(menuScrollRemainder) * rows * 0.25f;
            }
            else rows = Math.Max(1, (int)Math.Round(Math.Abs(delta)));
            menuOffset = Math.Max(0, menuOffset + (delta > 0 ? -rows : rows));
            Dirty = true;
        }

        // Redraw only if something on the panel changed since the last draw.
        string lastSig;
        public bool Changed(DashState s)
        {
            string sig = Page + "|" + optionsOpen + "|" + openMenu + "|" + menuOffset + "|" + string.Join(",", s.PreferredTabs) + "|" + s.Sig();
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
        string openMenu;
        const int MenuPageSize = 5;
        int menuOffset;
        float menuScrollRemainder;
        bool CalibrationMenuOpen { get { return openMenu == "cal:ref" || openMenu == "cal:target" || openMenu == "cal:quick" || openMenu == "space:controller"; } }
        public bool FriendsMenuOpen { get { return Page == "vrchat" && openMenu == "friends"; } }
        string friendQuery = "", streamQuery = "", moderationQuery = "", timeoutText = TwitchStreaming.DefaultTimeout, moderationError = "";
        string grantUsername = "", grantChannel = "", grantError = "";
        TwitchChatter[] moderationChoices = new TwitchChatter[0];
        TwitchChatter moderationTarget;
        bool Hover(RectangleF r) { return Screen(r).Contains(mouse); }
        static readonly RectangleF OptionsGear = new RectangleF(W - 88, 26, 48, 48);
        static readonly Bitmap discordSymbol = Ui.LoadDiscordSymbol();

        void DrawOptionsGear(Graphics g, Font font)
        {
            FillRound(g, OptionsGear, 12, optionsOpen ? AccentDim : Hover(OptionsGear) ? CardHover : Bg, Accent);
            Center(g, "⚙", font, Accent, OptionsGear);
            AddHit(OptionsGear, "options:toggle");
        }

        // ---- drawing
        internal Bitmap RenderInGameRoster(DashState s)
        {
            UseColors(s);
            hits.Clear();
            textFields.Clear();
            if (!SpatialKeyboard) keyboardKeys.Clear();
            // Overlay rendering → "Instance players menu": resolution scale and antialiasing.
            // Hit areas stay in W × H units (the overlay's mouse scale), only the texture changes size.
            OverlayRenderProfile rendering = s.OverlayProfiles != null && s.OverlayProfiles.Length > OverlayRenderProfile.InstancePlayers
                ? s.OverlayProfiles[OverlayRenderProfile.InstancePlayers] : new OverlayRenderProfile(100, 0);
            Bitmap bmp = OverlayTexture.RenderRaster(W, H, rendering.Resolution, rendering.Samples, g => PaintInGameRoster(g, s));
            Dirty = false;
            return bmp;
        }

        void PaintInGameRoster(Graphics g, DashState s)
        {
            using (var section = new Font("Segoe UI Semibold", 22f, GraphicsUnit.Pixel))
            using (var body = new Font("Segoe UI", 24f, GraphicsUnit.Pixel))
            using (var small = new Font("Segoe UI", 19f, GraphicsUnit.Pixel))
            using (var pill = new Font("Segoe UI Semibold", 19f, GraphicsUnit.Pixel))
            using (var outline = Theme.Round(new RectangleF(3, 3, W - 6, H - 6), 34))
            using (var edge = new Pen(Theme.Mix(Card, Accent, 0.70), 4))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.FillPath(Brush(Bg), outline);
                DrawIcon(g, new RectangleF(36, 36, 48, 48));
                g.DrawString("VRChat", section, Brush(Text), 102, 48);
                oy = 0;
                RenderRoster(g, s, section, body, small, pill, true);
                if (focusedText != null && !SpatialKeyboard) RenderKeyboard(g, s, small, pill);
                g.DrawPath(edge, outline);
            }
        }

        internal Bitmap Render(DashState s, OverlayRenderProfile? profile = null)
        {
            UseColors(s);
            hits.Clear();
            textFields.Clear();
            if (!SpatialKeyboard) keyboardKeys.Clear();
            // A render profile (Overlay rendering → "OSC Stats menu panel") scales the texture and adds antialiasing.
            // Hit areas stay in W × H units, which is the overlay's mouse scale.
            Bitmap bmp = profile.HasValue && (profile.Value.Resolution != 100 || profile.Value.Samples > 1)
                ? OverlayTexture.RenderRaster(W, H, profile.Value.Resolution, profile.Value.Samples, g => PaintDashboard(g, s))
                : PaintNative(s);
            Dirty = false;
            return bmp;
        }

        Bitmap PaintNative(DashState s)
        {
            Bitmap bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp)) PaintDashboard(g, s);
            return bmp;
        }

        void PaintDashboard(Graphics g, DashState s)
        {
            Matrix baseTransform = g.Transform;   // keeps the render scale when sections reset their offset
            using (Font title = new Font("Segoe UI Semibold", 30f, GraphicsUnit.Pixel))
            using (Font section = new Font("Segoe UI Semibold", 22f, GraphicsUnit.Pixel))
            using (Font body = new Font("Segoe UI", 24f, GraphicsUnit.Pixel))
            using (Font small = new Font("Segoe UI", 19f, GraphicsUnit.Pixel))
            using (Font pill = new Font("Segoe UI Semibold", 19f, GraphicsUnit.Pixel))
            using (Font gear = new Font("Segoe UI Symbol", 29f, GraphicsUnit.Pixel))
            using (GraphicsPath outline = Theme.Round(new RectangleF(3, 3, W - 6, H - 6), 34))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                g.FillPath(Brush(Bg), outline);
                g.SetClip(outline);
                oy = 0;

                // header
                DrawIcon(g, new RectangleF(36, 34, 48, 48));
                g.DrawString("OSC Stats", title, Brush(Text), 102, 43);
                // close button: first click arms it, second click (within 4 s) closes OSC Stats
                bool armed = DateTime.Now < quitArmedUntil;
                // a red X in a circle; filled red once armed
                RectangleF qr = new RectangleF(OptionsGear.Left - 12 - 48, 26, 48, 48);
                bool qh = Hover(qr);
                RectangleF ring = RectangleF.Inflate(qr, -4, -4);
                using (var fill = new SolidBrush(armed ? Danger : qh ? Color.FromArgb(60, Danger) : Bg)) g.FillEllipse(fill, ring);
                using (var pen = new Pen(armed ? Text : Danger, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawEllipse(pen, ring);
                    float cx = ring.X + ring.Width / 2, cy = ring.Y + ring.Height / 2, a = ring.Width * 0.2f;
                    g.DrawLine(pen, cx - a, cy - a, cx + a, cy + a);
                    g.DrawLine(pen, cx - a, cy + a, cx + a, cy - a);
                }
                AddHit(qr, armed ? "quit" : "arm-quit");
                float headerRight = qr.Left;
                if (armed)
                {
                    // second click within 4 s closes OSC Stats
                    const string hint = "CLICK AGAIN TO CLOSE";
                    float hw = g.MeasureString(hint, pill).Width;
                    g.DrawString(hint, pill, Brush(Danger), qr.Left - 8 - hw, qr.Top + (qr.Height - pill.Height) / 2);
                    headerRight = qr.Left - 8 - hw;
                }
                DrawOptionsGear(g, gear);
                var discord = new RectangleF(107, 11, 40, 29);
                FillRound(g, discord, 8, Hover(discord) ? CardHover : Card, Hover(discord) ? Accent : Border);
                g.DrawImage(discordSymbol, new RectangleF(discord.X + 9, discord.Y + 6, 22, 22f * discordSymbol.Height / discordSymbol.Width));
                AddHit(discord, "dash:community");
                var world = new RectangleF(155, 11, 40, 29);
                FillRound(g, world, 8, RosterOpen ? AccentDim : Hover(world) ? CardHover : Card, Hover(world) || RosterOpen ? Accent : Border);
                var globe = new RectangleF(world.X + 11, world.Y + 5, 18, 18);
                using (var outlinePen = new Pen(Accent, 1.6f))
                {
                    g.DrawEllipse(outlinePen, globe);
                    g.DrawEllipse(outlinePen, globe.X + 5, globe.Y, globe.Width - 10, globe.Height);
                    g.DrawLine(outlinePen, globe.Left + 1, globe.Y + globe.Height / 2, globe.Right - 1, globe.Y + globe.Height / 2);
                }
                AddHit(world, "roster:open");
                if (VrDesktop.Available)
                {
                    // Monitor icon next to Instance Players: swaps this panel to the VR desktop and back
                    // (the desktop toolbar shows the same icon, lit, as its "Menu" button).
                    var screenButton = new RectangleF(world.Right + 8, world.Y, 40, 29);
                    bool screenHover = Hover(screenButton);
                    FillRound(g, screenButton, 8, screenHover ? CardHover : Card, screenHover ? Accent : Border);
                    VrDesktop.DrawMonitorGlyph(g, new RectangleF(screenButton.X + 10, screenButton.Y + 5, 20, 18), Accent);
                    AddHit(screenButton, "desktop:view");
                }
                const float headerInfoX = 326;
                float headerInfoWidth = headerRight - headerInfoX - 18;
                using (var singleLine = new StringFormat { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter })
                {
                    string usage = "CPU " + DashState.ResourceValue(s.AppCpu, false) + "   ·   GPU " + DashState.ResourceValue(s.AppGpu, false) +
                        "   ·   VRAM " + DashState.ResourceValue(s.AppVram, true) + "   ·   RAM " + DashState.ResourceValue(s.AppRam, true);
                    g.DrawString(usage, pill, Brush(Text), new RectangleF(headerInfoX, 25, headerInfoWidth, 25), singleLine);
                    string status = s.OscStatus.Length == 0 ? s.StatusLine : s.StatusLine.Length == 0 ? s.OscStatus :
                        s.OscStatus + "   ·   " + s.StatusLine;
                    g.DrawString(status, small, Brush(Muted), new RectangleF(headerInfoX, 51, headerInfoWidth, 25), singleLine);
                }

                // Keep the saved order as game-specific tabs appear or disappear.
                string[] keys = TabOrder.Resolve(s.PreferredTabs, AllPageKeys);
                string[][] pages = Array.ConvertAll(keys, key => Array.Find(Pages, page => page[0] == key));
                const float tabGap = 6;
                using (var tabFont = new Font(pill.FontFamily, 14, pill.Style, GraphicsUnit.Pixel))
                using (var tabFormat = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
                    FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter })
                {
                    float[] tabWidths = new float[pages.Length];
                    float extraWidth = W - 72 - tabGap * (pages.Length - 1);
                    for (int i = 0; i < pages.Length; i++)
                    {
                        tabWidths[i] = g.MeasureString(pages[i][1], tabFont).Width;
                        extraWidth -= tabWidths[i];
                    }
                    float tabX = 36;
                    for (int i = 0; i < pages.Length; i++)
                    {
                        float width = tabWidths[i] + extraWidth / pages.Length;
                        RectangleF tr = new RectangleF(tabX, 92, width, 46);
                        bool on = Page == pages[i][0];
                        FillRound(g, tr, 12, on ? AccentDim : (Hover(tr) ? CardHover : Bg), on ? Accent : Border);
                        g.DrawString(pages[i][1], tabFont, Brush(on ? Accent : Muted), tr, tabFormat);
                        AddHit(tr, "page:" + pages[i][0]);
                        tabX += width + tabGap;
                    }
                }

                // The Options popup covers the page content.
                if (!optionsOpen)
                {
                    oy = ContentY;
                    g.TranslateTransform(0, ContentY);
                    switch (Page)
                    {
                        case "overlay": RenderOverlay(g, s, section, body, small, pill); break;
                        case "rendering": RenderOverlayRendering(g, s, section, body, small, pill); break;
                        case "devices": RenderDevices(g, s, section, body, small, pill); break;
                        case "tracking": RenderTracking(g, s, section, body, small, pill); break;
                        case "camera": RenderCamera(g, s, section, body, small, pill); break;
                        case "playspace": RenderPlayspace(g, s, section, body, small, pill); break;
                        case "chat": RenderChat(g, s, section, body, small, pill); break;
                        case "vrchat": RenderVrchat(g, s, section, body, small, pill); break;
                        case "games": RenderGames(g, s, section, body, small, pill); break;
                        case "discord": RenderDiscord(g, s, section, body, small, pill); break;
                        case "input": RenderInput(g, s, section, body, small, pill); break;
                        case "streaming": RenderStreaming(g, s, section, body, small, pill); break;
                        case "desktop": RenderDesktopTab(g, s, section, body, small, pill); break;
                        default: RenderStats(g, s, section, body, small, pill); break;
                    }
                    g.Transform = baseTransform;
                    oy = 0;
                }
                if (focusedText != null)
                {
                    if (!textFields.ContainsKey(focusedText.Id) || optionsOpen || spaceHelpOpen || maintenancePrompt.HasValue || s.UpdatePrompt) BlurText();
                    else if (!SpatialKeyboard) RenderKeyboard(g, s, small, pill);
                }
                if (spaceHelpOpen) RenderSpaceHelp(g, section, body, small, pill);
                if (optionsOpen)
                {
                    hits.Clear();
                    using (var shade = new SolidBrush(Color.FromArgb(155, Color.Black))) g.FillRectangle(shade, 0, 0, W, H);
                    DrawOptionsGear(g, gear);
                    var dialog = new RectangleF(22, 84, W - 44, H - 102);
                    FillRound(g, dialog, 24, Bg, Accent);
                    g.DrawString("Options", title, Brush(Text), 42, 96);
                    Button(g, pill, new RectangleF(W - 138, 94, 96, 42), "DONE", false, "options:close");
                    oy = ContentY;
                    g.TranslateTransform(0, ContentY);
                    RenderOptions(g, s, section, body, small, pill);
                    g.Transform = baseTransform;
                    oy = 0;
                    AddHit(dialog, "options:panel");
                    AddHit(new RectangleF(0, 0, W, H), "options:close");
                }
                if (maintenancePrompt.HasValue) RenderMaintenancePrompt(g, section, body, pill, maintenancePrompt.Value);
                if (s.UpdatePrompt) RenderUpdatePrompt(g, s, section, body, small, pill);
                g.ResetClip();
                using (var edge = new Pen(Theme.Mix(Card, Accent, 0.70), 4))
                    g.DrawPath(edge, outline);
            }
            baseTransform.Dispose();
        }

        static RectangleF LeftCard { get { return new RectangleF(36, 104, 600, 620); } }
        static RectangleF RightCard { get { return new RectangleF(660, 104, 584, 620); } }

        int desktopFpsSteps = 114;
        void RenderOverlayRendering(Graphics g, DashState s, Font title, Font body, Font small, Font pill)
        {
            RectangleF card = LeftCard, reference = RightCard;
            FillRound(g, card, 18, Card, Border);
            FillRound(g, reference, 18, Card, Border);
            float x = card.X + 24, y = card.Y + 22, width = card.Width - 48;
            g.DrawString("OVERLAY", title, Brush(Text), x, y);
            RectangleF targetField = new RectangleF(x, y + 38, width, 42);
            Button(g, pill, targetField, OverlayRenderProfile.Labels[renderTarget] + " ▾", false, "menu:rendertarget");
            bool keyboard = renderTarget == OverlayRenderProfile.Keyboard;
            bool desktop = renderTarget == OverlayRenderProfile.Desktop;
            OverlayRenderProfile profile = s.OverlayProfiles[renderTarget];
            string[] resolutions = keyboard ? VrKeyboard.ResolutionLabels(s.KeyboardLayout) : OverlayRenderProfile.PercentNames;
            int resolution = Array.IndexOf(VrKeyboard.RenderScales, keyboard ? s.OverlayRenderScale : profile.Resolution);
            int samples = Array.IndexOf(VrKeyboard.AntialiasingLevels, keyboard ? s.OverlayAntialiasing : profile.Samples);
            RectangleF resolutionField = new RectangleF(x, y + 129, width, 42);
            RectangleF aaField = new RectangleF(x, y + 213, width, 42);
            g.DrawString(desktop ? "RESOLUTION" :
                keyboard ? "RENDER RESOLUTION · CURRENT KEYBOARD LAYOUT" : "RESOLUTION SCALE · % OF BASE TEXTURE", small, Brush(Muted), x, y + 105);
            g.DrawString("ANTIALIASING", small, Brush(Muted), x, y + 189);
            if (desktop)
            {
                // the desktop goes to SteamVR as captured: each monitor at its own resolution, no rescaling
                Button(g, pill, resolutionField, "NATIVE · CAPTURED ON THE GPU", false, "", false);
                Button(g, pill, aaField, "OFF · NOT NEEDED AT NATIVE SIZE", false, "", false);
            }
            else
            {
                Button(g, pill, resolutionField, resolutions[resolution] + " ▾", false, "menu:renderresolution");
                Button(g, pill, aaField, VrKeyboard.AntialiasingNames[samples] + " ▾", false, "menu:renderaa");
            }
            if (keyboard)
            {
                SwitchRow(g, body, card, y + 269, "Latency reduction", s.OverlayLowLatency, "dash:render:latency", 54);
                g.DrawString("Polls keyboard input more often while it is open.", small, Brush(Muted), x, y + 327);
            }
            bool keybindMenu = renderTarget == OverlayRenderProfile.Menu || renderTarget == OverlayRenderProfile.InstancePlayers;
            if (keybindMenu)
            {
                SwitchRow(g, body, card, y + 269, "Keybind menus at 60 FPS", s.MenuPanels60Fps, "dash:render:menu60", 54);
                g.DrawString(s.MenuPanels60Fps ? "Menus opened by keybinds run at 60 FPS." : "Menus opened by keybinds run at 30 FPS.", small, Brush(Muted), x, y + 327);
            }
            if (desktop)
            {
                desktopFpsSteps = s.DesktopMaxFps - 30;
                int fps = Math.Min(desktopFpsSteps, SliderValue("desktopfps", Math.Max(0, s.DesktopFps - 30)));
                g.DrawString("DESKTOP REFRESH RATE · " + (fps + 30) + " FPS", small, Brush(Text), x, y + 276);
                DrawHeightRail(g, new RectangleF(x, y + 306, width, 34), "desktopfps", fps / (float)desktopFpsSteps, true, 0);
                SwitchRow(g, body, card, y + 354, "Prioritize desktop rendering", s.DesktopRenderBoost, "dash:render:desktopboost", 52);
            }
            float frameGenY = y + (desktop ? 420 : keyboard || keybindMenu ? 381 : 280);
            g.DrawString("FRAME GEN", small, Brush(Muted), x, frameGenY);
            Button(g, pill, new RectangleF(x, frameGenY + 24, width, 42), "OFF · UNAVAILABLE ON THIS OVERLAY", false, "", false);
            x = reference.X + 24;
            float referenceWidth = reference.Width - 48;
            if (desktop)
            {
                RenderDesktopLook(g, s, title, small, pill, x, y, referenceWidth);
                if (openMenu == "rendertarget") RenderOverlayChoices(g, pill, targetField, OverlayRenderProfile.Labels, renderTarget, "renderTarget:");
                return;
            }
            float providerY = y;
            g.DrawString("UPSCALER PREFERENCE", title, Brush(Text), x, providerY);
            RectangleF providerField = new RectangleF(x, providerY + 42, referenceWidth, 42);
            RectangleF versionField = new RectangleF(x, providerY + 125, referenceWidth, 42);
            bool hasVersion = profile.Upscaler != 0;
            string[] versions = OverlayRenderProfile.UpscalerVersions[profile.Upscaler];
            Button(g, pill, providerField, OverlayRenderProfile.UpscalerNames[profile.Upscaler] + " ▾", false, "menu:renderupscaler");
            g.DrawString("VERSION", small, Brush(Muted), x, providerY + 101);
            Button(g, pill, versionField, versions[profile.UpscalerVersion] + (hasVersion ? " ▾" : ""),
                false, "menu:renderversion", hasVersion);
            g.DrawString("ACTIVE RENDERER · NATIVE OVERLAY", small, Brush(Text), x, providerY + 184);
            string rendererNote = profile.Upscaler == 1
                ? "DLSS Frame Generation in games requires Windows Hardware-accelerated GPU scheduling to be enabled."
                : "DLSS and FSR require game frame data. The overlay saves your choice for future support.";
            g.DrawString(rendererNote, small, Brush(Muted), new RectangleF(x, providerY + 214, referenceWidth, 67));

            {
                g.DrawString("OPTISCALER RENDER TYPES", title, Brush(Text), x, y + 291);
                string[] headings = { "SUPER RESOLUTION", "FRAME GEN", "LATENCY REDUCTION" };
                string[] types = { "DLSS, XeSS, FidelityFX Super Resolution", "DLSS-FG, FSR Frame Generation, XeSS-FG", "Reflex, Anti-Lag 2, XeLL, LatencyFleX" };
                for (int i = 0; i < types.Length; i++)
                {
                    g.DrawString(headings[i], small, Brush(Muted), x, y + 337 + i * 72);
                    g.DrawString(types[i], body, Brush(Text), new RectangleF(x, y + 363 + i * 72, referenceWidth, 48));
                }
            }

            if (openMenu == "rendertarget") RenderOverlayChoices(g, pill, targetField, OverlayRenderProfile.Labels, renderTarget, "renderTarget:");
            else if (openMenu == "renderresolution") RenderOverlayChoices(g, pill, resolutionField, resolutions, resolution, "dash:render:select:resolution:" + renderTarget + ":");
            else if (openMenu == "renderaa") RenderOverlayChoices(g, pill, aaField, VrKeyboard.AntialiasingNames, samples, "dash:render:select:aa:" + renderTarget + ":");
            else if (openMenu == "renderupscaler") RenderOverlayChoices(g, pill, providerField, OverlayRenderProfile.UpscalerNames, profile.Upscaler, "dash:render:select:upscaler:" + renderTarget + ":");
            else if (openMenu == "renderversion" && hasVersion) RenderOverlayChoices(g, pill, versionField, versions, profile.UpscalerVersion,
                "dash:render:select:version:" + renderTarget + ":" + profile.Upscaler + ":");
        }

        internal const int DesktopWidthSteps = 72;   // 0.40 m to 4.00 m in 5 cm steps
        internal static double DesktopWidthAt(int step) { return VrDesktop.MinWidth + step * 0.05; }

        // Rendering > Desktop environment: how the desktop looks in game (size, curve, opacity, position).
        void RenderDesktopLook(Graphics g, DashState s, Font title, Font small, Font pill, float x, float y, float width)
        {
            g.DrawString("LOOK", title, Brush(Text), x, y);
            int widthStep = SliderValue("desktopwidth", (int)Math.Round((s.DesktopWidth - VrDesktop.MinWidth) / 0.05));
            int curve = SliderValue("desktopcurve", (int)Math.Round(s.DesktopCurvature));
            int transparency = SliderValue("desktoptransparency", 100 - (int)Math.Round(s.DesktopOpacity));
            g.DrawString("SIZE · " + DesktopWidthAt(widthStep).ToString("0.00", CultureInfo.InvariantCulture) + " M WIDE", small, Brush(Text), x, y + 46);
            DrawHeightRail(g, new RectangleF(x, y + 72, width, 34), "desktopwidth", widthStep / (float)DesktopWidthSteps, true, 0);
            g.DrawString("CURVATURE · " + curve + "%", small, Brush(Text), x, y + 126);
            DrawHeightRail(g, new RectangleF(x, y + 152, width, 34), "desktopcurve", curve / 100f, true, 0);
            g.DrawString("TRANSPARENCY · " + transparency + "%", small, Brush(Text), x, y + 206);
            DrawHeightRail(g, new RectangleF(x, y + 232, width, 34), "desktoptransparency", transparency / 80f, true, 0);
            g.DrawString("POSITION", small, Brush(Muted), x, y + 290);
            var originField = new RectangleF(x, y + 314, width, 42);
            int origin = Math.Max(0, Math.Min(DesktopOrigins.Names.Length - 1, s.DesktopOrigin));
            Button(g, pill, originField, DesktopOrigins.Names[origin] + " ▾", false, "menu:desktoporigin");
            g.DrawString("Open it in game with the Open desktop keybind. Here in the dashboard, the monitor icon next to " +
                "the instance button swaps this tab between the menu and the desktop. Point and pull the trigger to click; " +
                "the toolbar switches monitors, opens the keyboard and moves or resizes the desktop.",
                small, Brush(Muted), new RectangleF(x, y + 376, width, 140));
            if (openMenu == "desktoporigin")
                RenderOverlayChoices(g, pill, originField, DesktopOrigins.Names, origin, "dash:render:desktop:origin:");
        }

        // Desktop tab: everything about the VR desktop in one place.
        void RenderDesktopTab(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            sliderRects.Clear();
            RectangleF card = LeftCard, right = RightCard;
            FillRound(g, card, 18, Card, Border);
            FillRound(g, right, 18, Card, Border);
            float x = card.X + 24, y = card.Y + 22, width = card.Width - 48;
            g.DrawString("DESKTOP", section, Brush(Text), x, y);
            y += 48;
            Button(g, pill, new RectangleF(x, y, width, 48), "SHOW THE DESKTOP HERE", true, "desktop:view");
            y += 66;
            desktopFpsSteps = DesktopTabMaxFps - 30;
            int fps = Math.Min(desktopFpsSteps, SliderValue("desktopfps", Math.Max(0, Math.Min(DesktopTabMaxFps, s.DesktopFps) - 30)));
            g.DrawString("FRAME RATE · " + (fps + 30) + " FPS", small, Brush(Text), x, y);
            DrawHeightRail(g, new RectangleF(x, y + 26, width, 34), "desktopfps", fps / (float)desktopFpsSteps, true, 0);
            g.DrawString("Most frames per second (30 to " + DesktopTabMaxFps + "); a frame is only sent when the screen changes.",
                small, Brush(Muted), new RectangleF(x, y + 66, width, 54));
            y += 126;
            y = SwitchRow(g, body, card, y, "Open on desktop on startup", s.DesktopOpenOnStartup, "dash:desktop:startup", 52);
            g.DrawString("The OSC Stats dashboard tab starts on the desktop instead of this menu.", small, Brush(Muted),
                new RectangleF(x, y, width, 54));
            y += 60;
            SwitchRow(g, body, card, y, "Prioritize desktop rendering", s.DesktopRenderBoost, "dash:render:desktopboost", 52);
            RenderDesktopLook(g, s, section, small, pill, right.X + 24, right.Y + 22, right.Width - 48);
        }

        const int DesktopTabMaxFps = 240;

        void RenderOverlayChoices(Graphics g, Font font, RectangleF field, string[] choices, int selected, string actionPrefix, int[] values = null)
        {
            AddHitTop(new RectangleF(0, -ContentY, W, H), "menu:close");
            float height = 12 + 44 * choices.Length;
            float top = field.Bottom + 4 + height <= H - ContentY - 12 ? field.Bottom + 4 : field.Top - height - 4;
            var list = new RectangleF(field.X, top, field.Width, height);
            FillRound(g, list, 12, Card, Accent);
            for (int i = 0; i < choices.Length; i++)
                MenuButton(g, font, new RectangleF(list.X + 6, list.Y + 6 + 44 * i, list.Width - 12, 40),
                    (i == selected ? "✓  " : "") + choices[i], actionPrefix + (values == null ? i : values[i]));
        }

        void RenderGames(Graphics g, DashState state, Font section, Font body, Font small, Font pill)
        {
            RectangleF left = LeftCard, right = RightCard;
            FillRound(g, left, 18, Card, Border);
            FillRound(g, right, 18, Card, Border);
            float lx = left.X + 24, rx = right.X + 24, y = left.Y + 24;
            g.DrawString("STEAMVR", section, Brush(Text), lx, y);
            g.DrawString(state.GameSteamVrRunning ? "Running" : "Stopped", small, Brush(Muted), lx, y + 34);
            GameRestartButton(g, pill, new RectangleF(lx, y + 70, left.Width - 48, 50), "RESTART STEAMVR",
                VrGames.RestartSteamVr, !state.GamesBusy);
            RectangleF steamVrInfo = new RectangleF(left.Right - 24 - 32, y + 222, 32, 32);
            bool steamVrTip = Hover(steamVrInfo);
            g.DrawString(steamVrTip
                    ? "Located in SteamVR/bin/win64 (the folder with vrstartup.exe)."
                    : "If VRChat is open, OSC Stats reopens it and requests a rejoin to the current instance when available.",
                small, Brush(steamVrTip ? Text : Muted), new RectangleF(lx, y + 137, left.Width - 48, 78));
            GamePathField(g, small, new RectangleF(lx, y + 218, left.Width - 48 - 44, 40), "steamvr", "SteamVR install folder (only if Restart can't open it)", state.GamesSteamVrPath);
            using (Pen ip = new Pen(steamVrTip ? Accent : Muted, 2)) g.DrawEllipse(ip, steamVrInfo);
            Center(g, "?", pill, steamVrTip ? Accent : Muted, steamVrInfo);
            g.DrawString(state.GamesStatus, body, Brush(state.GamesBusy ? Accent : Text),
                new RectangleF(lx, y + 278, left.Width - 48, 160));

            float width = (right.Width - 60) / 2;
            g.DrawString("VRCHAT", section, Brush(Text), rx, y);
            g.DrawString(state.GameVrChatRunning ? "Running" : "Stopped", small, Brush(Muted), rx, y + 34);
            Button(g, pill, new RectangleF(rx, y + 70, width, 50), "LAUNCH", true, VrGames.StartVrChat, !state.GamesBusy && !state.GameVrChatRunning);
            GameRestartButton(g, pill, new RectangleF(rx + width + 12, y + 70, width, 50), "RESTART", VrGames.RestartVrChat,
                !state.GamesBusy && state.GameVrChatRunning);
            GamePathField(g, small, new RectangleF(rx, y + 130, right.Width - 48, 40), "vrchat", "VRChat install folder (only if Launch can't open it)", state.GamesVrChatPath);
        }

        void GamePathField(Graphics g, Font font, RectangleF bounds, string game, string label, string value)
        {
            DrawTextField(g, font, bounds, "text:gamepath-" + game, label, value, 260, null, typed =>
            {
                lock (Actions) Actions.Enqueue("dash:games:path:" + game + ":" + Uri.EscapeDataString(typed.Trim()));
            });
        }

        void GameRestartButton(Graphics g, Font font, RectangleF bounds, string caption, string action, bool enabled)
        {
            bool armed = gameRestartPending == action && DateTime.UtcNow < gameRestartUntil;
            Button(g, font, bounds, armed ? "CONFIRM RESTART" : caption, armed, action, enabled);
        }

        void RenderInput(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            sliderRects.Clear();
            RectangleF card = LeftCard;
            FillRound(g, card, 18, Card, Border);
            float x = card.X + 24, width = card.Width - 48, y = card.Y + 22;
            g.DrawString("OSC STATS KEYBOARD", section, Brush(Muted), x, y);
            y += 50;
            float chipWidth = (width - 16) / 3;
            for (int i = 0; i < VrKeyboard.Layouts.Length; i++)
            {
                int layout = VrKeyboard.Layouts[i];
                Chip(g, small, new RectangleF(x + i * (chipWidth + 8), y, chipWidth, 46),
                    VrKeyboard.LayoutNames[i], s.KeyboardLayout == layout, "dash:input:layout:" + layout);
            }
            y += 66;
            int scaleSteps = VrKeyboard.MaxScale - VrKeyboard.MinScale;
            int scaleStep = SliderValue("input:scale", s.KeyboardScale - VrKeyboard.MinScale);
            int displayScale = VrKeyboard.MinScale + scaleStep;
            g.DrawString("DISPLAY SCALE", small, Brush(Muted), x, y);
            DrawNumberField(g, pill, new RectangleF(x + width - 96, y - 5, 96, 28), "input:scale", displayScale, displayScale + "%");
            DrawHeightRail(g, new RectangleF(x, y + 24, width, 32), "input:scale", (float)scaleStep / scaleSteps, true, 0);
            g.DrawString("While gripping, push or pull to move, slide sideways to resize, and turn your controller to rotate.",
                small, Brush(Muted), new RectangleF(x, y + 62, width, 52));
            y += 126;
            DrawTextField(g, body, new RectangleF(x, y, width, 50), "text:keyboardpreview", "Try the keyboard", keyboardPreview, 100,
                value => keyboardPreview = value);
            y += 66;
            g.DrawString("KEY COLOR", small, Brush(Muted), x, y);
            y += 35;
            const int wheelSize = 200;
            RectangleF wheel = new RectangleF(x + 24, y, wheelSize, wheelSize);
            string color = DrawColorWheel(g, wheel, s.KeyboardColor, "dash:input:colorhex:", Bg);
            Color keyPreview = Theme.FromHex(color, Bg);
            DrawKeyBrightness(g, new RectangleF(wheel.Right + 24, y, 34, wheelSize), keyPreview);
            RectangleF colorPreview = new RectangleF(wheel.Right + 92, y + (wheelSize - 54) / 2f, 120, 54);
            FillRound(g, colorPreview, 8, keyPreview, Border);
            Center(g, "Aa", section, KeyTextColor(keyPreview), colorPreview);
            card = RightCard;
            FillRound(g, card, 18, Card, Border);
            x = card.X + 24; width = card.Width - 48; y = card.Y + 22;
            g.DrawString("KEYBOARD ROTATION", section, Brush(Muted), x, y);
            y += 50;
            VrKeyboard.Rotation rotation = PreviewRotation(s.KeyboardRotation);
            for (int i = 0; i < VrKeyboard.RotationAxes.Length; i++, y += 62)
            {
                string key = RotationSliderPrefix + i;
                string value = rotation[i] + "°";
                g.DrawString(VrKeyboard.RotationAxes[i], small, Brush(Text), x, y);
                DrawNumberField(g, pill, new RectangleF(x + width - 96, y - 5, 96, 28), "input:rotation:" + i, rotation[i], value);
                RectangleF hit = new RectangleF(x, y + 23, width, 35);
                RectangleF rail = new RectangleF(hit.X + 12, hit.Y + 13, hit.Width - 24, 10);
                FillRound(g, rail, 5, Off, Off);
                float zero = rail.X + rail.Width / 2;
                float knobX = zero + rotation[i] * (rail.Width / (2 * VrKeyboard.RotationRange(i)));
                if (Math.Abs(zero - knobX) >= 2)
                    FillRound(g, new RectangleF(Math.Min(zero, knobX), rail.Y, Math.Abs(zero - knobX), rail.Height), 5, Accent, Accent);
                using (var marker = new Pen(Muted, 2)) g.DrawLine(marker, zero, rail.Y - 4, zero, rail.Bottom + 4);
                float radius = Hover(hit) || dragSlider == key ? 12 : 10;
                g.FillEllipse(Brush(Text), knobX - radius, rail.Y + rail.Height / 2 - radius, radius * 2, radius * 2);
                sliderRects[key] = rail;
                AddHit(hit, "slider:" + key);
            }
            Button(g, pill, new RectangleF(x, y + 6, width, 44), "RESET ROTATION", false, "dash:input:rotation:reset");
        }

        internal VrKeyboard.Rotation PreviewRotation(VrKeyboard.Rotation saved)
        {
            saved = VrKeyboard.FacingTilt(saved);
            if (Page != "input") return saved;
            return new VrKeyboard.Rotation(PreviewAngle(0, saved.Pitch), PreviewAngle(1, saved.Yaw), PreviewAngle(2, saved.Roll));
        }

        int PreviewAngle(int axis, int saved)
        {
            string key = RotationSliderPrefix + axis;
            int limit = VrKeyboard.RotationRange(axis);
            KeyValuePair<int, DateTime> current;
            if (dragSlider != key && sliderOverride.TryGetValue(key, out current) && current.Key == saved + limit) sliderOverride.Remove(key);
            return SliderValue(key, saved + limit) - limit;
        }

        internal void ClearRotationPreview()
        {
            for (int i = 0; i < VrKeyboard.RotationAxes.Length; i++) sliderOverride.Remove(RotationSliderPrefix + i);
        }

        static Color KeyTextColor(Color key)
        {
            double luminance = 0.2126 * LinearChannel(key.R) + 0.7152 * LinearChannel(key.G) + 0.0722 * LinearChannel(key.B);
            return luminance > 0.179 ? Color.Black : Color.White;
        }

        static double LinearChannel(byte channel)
        {
            double value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        void RenderKeyboard(Graphics g, DashState s, Font small, Font pill)
        {
            TextField current;
            if (!textFields.TryGetValue(focusedText.Id, out current)) { BlurText(); return; }
            int layout = s.KeyboardLayout;
            float scale = s.KeyboardScale / 100f, unit = 42 * scale, row = 39 * scale;
            float width = VrKeyboard.Width(layout) * unit + 24, height = VrKeyboard.Rows(layout) * row + 65;
            float below = current.Bounds.Bottom + 14;
            float y = below + height <= H - 14 ? below : Math.Max(14, current.Bounds.Top - height - 14);
            RectangleF panel = new RectangleF((W - width) / 2, y, width, height);
            PaintKeyboard(g, s, small, pill, panel, scale, false);
        }

        internal Bitmap RenderKeyboardOverlay(DashState s)
        {
            if (!KeyboardFocused) return null;
            keyboardKeys.Clear();
            spatialKeys.Clear();
            int width = VrKeyboard.LogicalWidth(s.KeyboardLayout), height = VrKeyboard.LogicalHeight(s.KeyboardLayout);
            spatialKeys.Add(new KeyValuePair<RectangleF, string>(new RectangleF(0, 0, width, height), "keyboard:panel"));
            using (Font small = new Font("Segoe UI", 21f, GraphicsUnit.Pixel))
            using (Font pill = new Font("Segoe UI", 20f, FontStyle.Bold, GraphicsUnit.Pixel))
                return OverlayTexture.RenderRaster(width, height, s.OverlayRenderScale, s.OverlayAntialiasing, g =>
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    PaintKeyboard(g, s, small, pill, new RectangleF(1, 1, width - 2, height - 2), 1f, true);
                });
        }

        internal string KeyboardTextureState(DashState s)
        {
            if (focusedText == null) return null;
            return string.Join("|", s.KeyboardLayout, s.KeyboardColor, s.ColBg, s.ColCard, s.ColAccent, s.ColText,
                s.OverlayRenderScale, s.OverlayAntialiasing, KeyboardPinned, caret, selectAll, keyboardCaps,
                keyboardShift || KeyboardModifierDown("shift"), keyboardCtrl || KeyboardModifierDown("ctrl"),
                KeyboardHit(keyboardPointers[0].Position.X, keyboardPointers[0].Position.Y),
                KeyboardHit(keyboardPointers[1].Position.X, keyboardPointers[1].Position.Y), focusedText.Value);
        }

        internal string KeyboardHit(float x, float y)
        {
            foreach (var hit in spatialKeys) if (hit.Key.Contains(x, y)) return hit.Value;
            return null;
        }

        internal string KeyboardPointerHit { get { return KeyboardHit(keyboardPointers[0].Position.X, keyboardPointers[0].Position.Y); } }

        internal void KeyboardMove(float x, float y, uint cursor = 0)
        {
            if (cursor >= keyboardPointers.Length) return;
            KeyboardPointer pointer = keyboardPointers[cursor];
            if (KeyboardHit(pointer.Position.X, pointer.Position.Y) != KeyboardHit(x, y)) Dirty = true;
            pointer.Position = new PointF(x, y);
        }

        internal void KeyboardDown(float x, float y, uint cursor = 0)
        {
            if (cursor >= keyboardPointers.Length) return;
            KeyboardMove(x, y, cursor);
            var pointer = keyboardPointers[cursor];
            pointer.Pressed = KeyboardHit(x, y);
            pointer.Modifier = null;
            pointer.Repeat = null;
            pointer.RepeatText = null;
            VrKeyboard.Key key;
            if (pointer.Pressed == null || !keyboardKeys.TryGetValue(pointer.Pressed, out key)) return;
            string input = key.Input;
            if (input == "shift" || input == "ctrl") pointer.Modifier = input;
            if (input == "character" && !keyboardCtrl && !KeyboardModifierDown("ctrl"))
                pointer.RepeatText = key.Display(keyboardShift || KeyboardModifierDown("shift"), keyboardCaps);
            if (pointer.RepeatText != null || input.Length == 1 || input == "backspace" || input == "delete" || input == "left" || input == "right")
            {
                pointer.Repeat = key;
                pointer.RepeatAt = DateTime.UtcNow.AddMilliseconds(500);
            }
            PressKey(key);
        }

        bool KeyboardModifierDown(string modifier)
        {
            foreach (KeyboardPointer pointer in keyboardPointers) if (pointer.Modifier == modifier) return true;
            return false;
        }

        internal string KeyboardUp(float x, float y, uint cursor = 0)
        {
            if (cursor >= keyboardPointers.Length) return null;
            var pointer = keyboardPointers[cursor];
            string pressed = pointer.Pressed == KeyboardHit(x, y) ? pointer.Pressed : null;
            pointer.Pressed = null;
            pointer.Modifier = null;
            pointer.Repeat = null;
            KeyboardMove(x, y, cursor);
            if (pressed == "keyboard:done") BlurText();
            return pressed;
        }

        internal void KeyboardLeave(uint cursor)
        {
            if (cursor >= keyboardPointers.Length) return;
            var pointer = keyboardPointers[cursor];
            pointer.Pressed = null;
            pointer.Modifier = null;
            pointer.Repeat = null;
            KeyboardMove(-1, -1, cursor);
        }

        internal void ClearKeyboardPointers()
        {
            for (uint i = 0; i < keyboardPointers.Length; i++) KeyboardLeave(i);
        }

        void RepeatKeyboard(DateTime now)
        {
            foreach (KeyboardPointer pointer in keyboardPointers)
            {
                if (pointer.Repeat == null || now < pointer.RepeatAt || pointer.Pressed != KeyboardHit(pointer.Position.X, pointer.Position.Y)) continue;
                pointer.RepeatAt = now.AddMilliseconds(45);
                PressKey(pointer.Repeat, pointer.RepeatText);
            }
        }

        void PaintKeyboard(Graphics g, DashState s, Font small, Font pill, RectangleF panel, float scale, bool spatial)
        {
            float unit = 42 * scale, row = 39 * scale, header = spatial ? 26 : 0;
            Action<RectangleF, string> hit = spatial
                ? (Action<RectangleF, string>)((bounds, id) => spatialKeys.Insert(0, new KeyValuePair<RectangleF, string>(bounds, id)))
                : AddHitTop;
            FillRound(g, panel, 14, Card, Accent);
            if (!spatial) hit(panel, "keyboard:panel");
            if (spatial)
            {
                var handle = new RectangleF(panel.X + 12, panel.Y + 5, panel.Width - 122, 25);
                Center(g, "···", pill, Accent, handle);
                hit(handle, "keyboard:move");
                var resize = new RectangleF(panel.Right - 35, panel.Y + 3, 34, 29);
                Center(g, "↔", small, Accent, resize);
                hit(resize, "keyboard:resize");
                var pin = new RectangleF(panel.Right - 112, panel.Y + 3, 74, 29);
                Center(g, KeyboardPinned ? "UNPIN" : "PIN", small, KeyboardPinned ? Accent : Muted, pin);
                hit(pin, "keyboard:pin");
            }

            RectangleF done = new RectangleF(panel.Right - 104, panel.Y + 12 + header, 92, 36);
            RectangleF entry = new RectangleF(panel.X + 12, done.Y, done.X - panel.X - 22, done.Height);
            FillRound(g, entry, 8, selectAll ? AccentDim : Bg, Border);
            string value = focusedText.Value;
            string visual = selectAll ? value : value.Insert(caret, "│");
            while (caret > 0 && g.MeasureString(visual, small).Width > entry.Width - 20 && visual.IndexOf('│') > 0)
                visual = visual.Substring(NextCharacter(visual, 0));
            using (StringFormat one = new StringFormat { FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
                g.DrawString(visual, small, Brush(Text), new RectangleF(entry.X + 8, entry.Y, entry.Width - 16, entry.Height), one);
            FillRound(g, done, 10, Accent, Accent);
            Center(g, "DONE", pill, Bg, done);
            hit(done, "keyboard:done");

            Color keyColor = Theme.FromHex(s.KeyboardColor, Bg);
            bool shift = keyboardShift || KeyboardModifierDown("shift"), ctrl = keyboardCtrl || KeyboardModifierDown("ctrl");
            using (Font font = new Font("Segoe UI", 19 * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font medium = new Font("Segoe UI", 15 * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font narrow = new Font("Segoe UI", 12 * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var labelFormat = new StringFormat(StringFormat.GenericTypographic) {
                Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip })
            {
                int i = 0;
                foreach (VrKeyboard.Key key in VrKeyboard.Keys(s.KeyboardLayout))
                {
                    RectangleF b = key.Bounds;
                    RectangleF rect = new RectangleF(panel.X + 12 + b.X * unit, panel.Y + 55 + header + b.Y * row,
                        b.Width * unit - 4 * scale, b.Height * row - 4 * scale);
                    string id = "keyboard:key:" + i++;
                    bool enabled = key.Input != null && (key.Input != "win" || desktopTyping != null);
                    bool active = (key.Input == "shift" && shift) || (key.Input == "caps" && keyboardCaps) || (key.Input == "ctrl" && ctrl);
                    Color fill = active ? Accent : enabled ? keyColor : CardHover;
                    FillRound(g, rect, 5 * scale, fill, enabled && (spatial ?
                        rect.Contains(keyboardPointers[0].Position) || rect.Contains(keyboardPointers[1].Position) : Hover(rect)) ? Accent : Border);
                    string label = key.Display(shift, keyboardCaps);
                    float labelWidth = rect.Width - 5 * scale;
                    Font labelFont = g.MeasureString(label, font, PointF.Empty, labelFormat).Width <= labelWidth ? font :
                        g.MeasureString(label, medium, PointF.Empty, labelFormat).Width <= labelWidth ? medium : narrow;
                    g.DrawString(label, labelFont, Brush(enabled ? KeyTextColor(fill) : Muted), rect, labelFormat);
                    if (enabled) { keyboardKeys.Add(id, key); hit(rect, id); }
                }
            }
        }

        void RenderSpaceHelp(Graphics g, Font section, Font body, Font small, Font pill)
        {
            using (SolidBrush shade = new SolidBrush(Color.FromArgb(210, 0, 0, 0))) g.FillRectangle(shade, 0, 0, W, H);
            RectangleF panel = new RectangleF(230, 150, 820, 510);
            FillRound(g, panel, 22, Card, Accent);
            Center(g, "HOW FLOOR CALIBRATION WORKS", section, Accent, new RectangleF(panel.X + 30, panel.Y + 28, panel.Width - 60, 36));
            string help = "FIX FLOOR\nAfter the countdown, place both controllers flat and still for two-controller capture. Tracking may be slightly inaccurate. For single-controller capture, place the controller with the calibration binding on the floor and click its trigger.\n\nFLOOR HEIGHT MODE\nManual lets you adjust the floor offset in 0.01 m steps. Auto uses the captured floor.\n\nCALIBRATE HEIGHT\nCapture the floor, then stand upright for 3 seconds to measure standing height.";
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(help, small, Brush(Text), new RectangleF(panel.X + 48, panel.Y + 92, panel.Width - 96, 315), wrap);
            RectangleF close = new RectangleF(panel.X + 210, panel.Bottom - 78, panel.Width - 420, 54);
            Button(g, pill, close, "GOT IT", true, "space-help-close");
            AddHitTop(new RectangleF(0, 0, W, H), "space-help-block"); AddHitTop(close, "space-help-close");
        }

        void DecisionButton(Graphics g, Font font, RectangleF bounds, string label, string action, bool primary)
        {
            Color fill = primary ? DecisionColors.Accent : DecisionColors.Button;
            if (Hover(bounds)) fill = Theme.Mix(fill, Color.White, .12);
            FillRound(g, bounds, 12, fill, primary ? DecisionColors.Accent : DecisionColors.Border);
            Center(g, label, font, DecisionColors.Text, bounds);
            AddHitTop(bounds, action);
        }

        void RenderMaintenancePrompt(Graphics g, Font section, Font body, Font pill, MaintenanceAction action)
        {
            using (SolidBrush shade = new SolidBrush(Color.FromArgb(210, 0, 0, 0))) g.FillRectangle(shade, 0, 0, W, H);
            RectangleF panel = new RectangleF(270, (H - 300) / 2, 740, 300);
            VrOverlay.PaintPopupBackground(g, Rectangle.Round(panel), DecisionColors.Accent);
            Center(g, action.ToString().ToUpperInvariant() + " OSC STATS", section, DecisionColors.Text, new RectangleF(panel.X + 30, panel.Y + 26, panel.Width - 60, 42));
            g.DrawString(AppMaintenance.Description(action), body, Brush(DecisionColors.SecondaryText),
                new RectangleF(panel.X + 42, panel.Y + 88, panel.Width - 84, 126));
            RectangleF cancel = new RectangleF(panel.X + 42, panel.Bottom - 76, 320, 50);
            RectangleF confirm = new RectangleF(panel.Right - 362, cancel.Y, cancel.Width, cancel.Height);
            AddHitTop(new RectangleF(0, 0, W, H), "modal-block");
            DecisionButton(g, pill, cancel, "CANCEL", "maintenance:cancel", true);
            DecisionButton(g, pill, confirm, action.ToString().ToUpperInvariant(), "maintenance:confirm", false);
        }

        void RenderUpdatePrompt(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            using (SolidBrush shade = new SolidBrush(Color.FromArgb(210, 0, 0, 0))) g.FillRectangle(shade, 0, 0, W, H);
            RectangleF panel = new RectangleF(230, (H - 510) / 2, 820, 510);
            VrOverlay.PaintPopupBackground(g, Rectangle.Round(panel), DecisionColors.Accent);
            Center(g, "UPDATE AVAILABLE", section, DecisionColors.Text, new RectangleF(panel.X + 30, panel.Y + 28, panel.Width - 60, 36));
            Center(g, "OSC Stats " + s.UpdateTag + " is ready", body, DecisionColors.Text, new RectangleF(panel.X + 30, panel.Y + 78, panel.Width - 60, 42));
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(string.IsNullOrWhiteSpace(s.UpdateNotes) ? "A newer version is available." : s.UpdateNotes, small, Brush(DecisionColors.SecondaryText),
                    new RectangleF(panel.X + 48, panel.Y + 140, panel.Width - 96, 205), wrap);
            g.DrawString("Updating closes OSC Stats, installs the new version, and starts it again. Your settings are kept.", small, Brush(DecisionColors.SecondaryText),
                new RectangleF(panel.X + 48, panel.Y + 356, panel.Width - 96, 58));
            RectangleF no = new RectangleF(panel.X + 48, panel.Bottom - 78, 300, 54);
            RectangleF yes = new RectangleF(panel.Right - 348, panel.Bottom - 78, 300, 54);
            AddHitTop(new RectangleF(0, 0, W, H), "dash:update:block");
            DecisionButton(g, pill, no, "DECLINE", "dash:update:decline", false);
            DecisionButton(g, pill, yes, "UPDATE NOW", "dash:update:accept", true);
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
            if (openMenu == "nowplaying") RenderNowPlayingSettings(g, s, left, section, body, small, pill);
            else RenderOverlaySettings(g, s, left, section, body, small, pill);

            RectangleF right = RightCard;
            FillRound(g, right, 18, Card, Border);
            g.DrawString("WHAT IT SHOWS", section, Brush(Muted), right.X + 24, right.Y + 18);
            RectangleF pv = new RectangleF(right.X + 24, right.Y + 62, right.Width - 48, right.Height - 150);
            Button(g, pill, new RectangleF(pv.X, right.Bottom - 68, pv.Width, 44), "TEST ALL POPUPS", false, Engine.TestAllPopupsAction);
            FillRound(g, pv, 12, Color.FromArgb(16, 16, 24), Border);
            string text = s.OverlayPreview.Length == 0 ? "Nothing to show yet" : s.OverlayPreview;
            using (Font pf = new Font("Segoe UI Semibold", 20f, GraphicsUnit.Pixel))
            using (StringFormat sf = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(text, pf, Brush(Color.White), new RectangleF(pv.X + 18, pv.Y + 16, pv.Width - 36, pv.Height - 32), sf);
        }

        void RenderOverlaySettings(Graphics g, DashState s, RectangleF left, Font section, Font body, Font small, Font pill)
        {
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
            Stepper(g, small, pill, new RectangleF(left.X + 24, y + 6, half, 52), "OPACITY", s.OvOpacity, s.OvOpacity + " %", "dash:ov:opacity:-10", "dash:ov:opacity:10");
            Stepper(g, small, pill, new RectangleF(left.X + 36 + half, y + 6, half, 52), "SIZE", s.OvWidth * 100, (s.OvWidth * 100).ToString("0") + " cm", "dash:ov:width:" + s.Attach + ":-1", "dash:ov:width:" + s.Attach + ":1");
            y += 72;
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString("Size and opacity are for the current position. Exact placement (sliders): desktop window → Overlay.", small, Brush(Muted),
                    new RectangleF(left.X + 24, y, left.Width - 48, 56), wrap);
            y += 66;
            y = SwitchRow(g, body, left, y, "Show Now Playing overlay", s.NowPlayingOverlay, "dash:nowplaying:toggle", 44);
            Button(g, pill, new RectangleF(left.X + 24, y + 8, left.Width - 48, 44), "NOW PLAYING POSITION & ROTATION", false, "menu:nowplaying");
        }

        void RenderNowPlayingSettings(Graphics g, DashState s, RectangleF card, Font section, Font body, Font small, Font pill)
        {
            float x = card.X + 24, width = card.Width - 48, y = card.Y + 18;
            g.DrawString("NOW PLAYING", section, Brush(Muted), x, y + 6);
            Button(g, pill, new RectangleF(card.Right - 136, y, 112, 40), "BACK", false, "menu:close");
            y += 53;
            y = SwitchRow(g, body, card, y, "Show Now Playing overlay", s.NowPlayingOverlay, "dash:nowplaying:toggle", 44);
            Config.Placement p = s.NowPlayingPlacement;
            string[] labels = { "X (LEFT / RIGHT)", "Y (DOWN / UP)", "Z (FORWARD / BACK)", "PITCH", "YAW", "ROLL" };
            float[] values = { p.X, p.Y, p.Z, p.Pitch, p.Yaw, p.Roll };
            for (int i = 0; i < values.Length; i++)
            {
                string value = i < 3 ? values[i].ToString("0.00") + " m" : values[i].ToString("0") + "°";
                string action = "dash:nowplaying:step:" + i + ":";
                Stepper(g, small, pill, new RectangleF(x, y, width, 44), labels[i], values[i], value, action + "-1", action + "1");
                y += 51;
            }
            Button(g, pill, new RectangleF(x, y + 10, width, 46), "PREVIEW NOW PLAYING", false, "dash:nowplaying:preview", s.NowPlayingOverlay);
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
            bool powerColumn = s.Devices.Exists(d => d.CanPowerOff);
            float nameWidth = powerColumn ? 190 : 220;
            float barWidth = powerColumn ? 94 : 120;
            using (Font nf = new Font("Segoe UI", Math.Min(24f, rowH * 0.42f), GraphicsUnit.Pixel))
            using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
                foreach (VrDevice d in s.Devices)
                {
                    RectangleF row = new RectangleF(left.X + 24, y, left.Width - 48, rowH - 6);
                    if (Hover(row)) FillRound(g, row, 8, CardHover, CardHover);
                    g.DrawString(d.Name, nf, Brush(d.Show ? Text : Muted), new RectangleF(row.X, row.Y, nameWidth, row.Height), one);
                    Color lc = Devices.LevelColor(d);
                    RectangleF bar = new RectangleF(row.X + nameWidth + 8, row.Y + row.Height / 2 - 7, barWidth, 14);
                    FillRound(g, bar, 7, Off, Off);
                    if (d.HasBattery && d.Battery > 0.01f) FillRound(g, new RectangleF(bar.X, bar.Y, Math.Max(14, bar.Width * d.Battery), bar.Height), 7, lc, lc);
                    string pct = d.HasBattery ? d.Percent + "%" + (d.Charging ? " ⚡" : "") : "—";
                    using (StringFormat rt = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                        g.DrawString(pct, nf, Brush(d.HasBattery ? lc : Muted), new RectangleF(bar.Right + 6, row.Y, powerColumn ? 62 : row.Right - bar.Right - 74, row.Height), rt);
                    float controlHeight = Math.Max(10, Math.Min(36, row.Height));
                    float controlY = row.Y + (row.Height - controlHeight) / 2;
                    if (d.CanPowerOff)
                        Button(g, nf, new RectangleF(row.Right - 186, controlY, 116, controlHeight), "Turn off", false, Engine.TrackerPowerOffAction + d.Serial);
                    RectangleF toggle = new RectangleF(row.Right - 58, controlY, 58, controlHeight);
                    DrawSwitch(g, toggle, d.Show);
                    AddHit(toggle, "dash:device:toggle:" + Uri.EscapeDataString(d.Key));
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
            Stepper(g, small, pill, new RectangleF(right.X + 24, ry + 6, right.Width - 48, 52), "WARN AT", s.BatWarn, s.BatWarn + " %", "dash:bat:warn:-1", "dash:bat:warn:1");
            ry += 72;
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString((s.TrackerPowerStatus.Length > 0 ? s.TrackerPowerStatus + "\n\n" : "") + "The rightmost switch shows or hides each device on the battery overlay.", small, Brush(Muted),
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
                DrawNumberField(g, pill, new RectangleF(left.Right - 126, y + 4, 102, 34), "smooth:" + keys[i], v, v.ToString());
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
            y = SwitchRow(g, body, left, y, "Tracking Estimation", s.LossOn, "dash:loss", 52);
            RectangleF lossInfo = new RectangleF(left.X + 275, lossRowY + 10, 32, 32);
            DrawNumberField(g, pill, new RectangleF(left.Right - 218, lossRowY + 7, 96, 38), "loss:strset", lv, lv + "%", true);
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
            g.DrawString("SPACE CALIBRATION", section, Brush(Muted), right.X + 24, ry);
            ry += 40;
            DrawCalibrationStatus(g, s.CalStatus, new RectangleF(right.X + 24, ry, right.Width - 48, 50), small, pill,
                s.CalBusy || s.CalQuick, Accent);
            ry += 54;
            RectangleF referenceField = DeviceDropdown(g, small, pill, right, ry, "REFERENCE", s.CalRef, "cal:ref");
            ry += 62;
            RectangleF targetField = DeviceDropdown(g, small, pill, right, ry, "TARGET", s.CalTarget, "cal:target");
            ry += 62;
            float half = (right.Width - 48 - 12) / 2;
            RectangleF quickField = new RectangleF(right.X + 36 + half, ry + 2, half, 52);
            Button(g, pill, new RectangleF(right.X + 24, ry + 2, half, 52), s.CalBusy ? "CANCEL" : "CALIBRATE (15 S)", !s.CalBusy && !s.CalQuick, "cal:calibrate", !s.CalQuick);
            Button(g, pill, quickField, s.CalQuick ? "CANCEL ALIGNMENT" : "ALIGN TRACKER SET (3 S)", false,
                s.CalQuick ? "dash:cal:quick:cancel" : "menu:cal:quick", !s.CalBusy);
            ry += 60;
            ry = SwitchRow(g, body, right, ry, "Use calibration", s.CalEnabled, "dash:cal:use", 46);
            ry = SwitchRow(g, body, right, ry, "Continuous calibration", s.CalContinuous, "dash:cal:cont", 46);
            ry = SwitchRow(g, body, right, ry, "Hide that tracker from games", s.CalHide, "dash:cal:hide", 46);
            Stepper(g, small, pill, new RectangleF(right.X + 24, ry + 2, half, 48), "CHECK", s.CalCheck, s.CalCheck + " s", "dash:cal:check:-1", "dash:cal:check:1");
            Stepper(g, small, pill, new RectangleF(right.X + 36 + half, ry + 2, half, 48), "LIMIT", s.CalMm, s.CalMm.ToString("0") + " mm", "dash:cal:mm:-1", "dash:cal:mm:1");
            ry += 58;
            Stepper(g, small, pill, new RectangleF(right.X + 24, ry, right.Width - 48, 42),
                "3-SECOND CONTACT OFFSET", s.CalQuickContactCm, s.CalQuickContactCm.ToString("0.#") + " cm",
                "dash:cal:contact:lower", "dash:cal:contact:raise", !s.CalQuick);
            ry += 48;
            bool armed = DateTime.Now < clearArmedUntil;
            bool canEditOffset = !s.CalBusy && !s.CalQuick && !s.CalContinuous && s.CalOffsetSystem.Length > 0;
            Button(g, pill, new RectangleF(right.X + 24, ry + 2, half, 48), "EDIT OFFSET", false, "menu:caloffset", canEditOffset);
            RectangleF clr = new RectangleF(right.X + 36 + half, ry + 2, half, 48);
            bool ch = Hover(clr);
            FillRound(g, clr, 12, armed ? Danger : (ch ? CardHover : Bg), armed || ch ? Danger : Border);
            Center(g, armed ? "CLICK AGAIN TO CLEAR" : "CLEAR CALIBRATION", pill, armed ? Text : Danger, clr);
            AddHit(clr, armed ? "cal:clear" : "arm-clear");

            if (openMenu == "cal:ref") RenderCalibrationMenu(g, small, pill, referenceField, s.CalReferences, s.CalRefSerial);
            else if (openMenu == "cal:target") RenderCalibrationMenu(g, small, pill, targetField, s.CalTargets, s.CalTargetSerial);
            else if (openMenu == "cal:quick") RenderCalibrationMenu(g, small, pill,
                new RectangleF(right.X + 24, quickField.Y, right.Width - 48, quickField.Height), s.CalTrackers, "");
            else if (openMenu == "caloffset")
            {
                if (canEditOffset) RenderCalibrationOffset(g, s, section, small, pill);
                else openMenu = null;
            }
        }

        double[] calibrationOffsetDraft;
        string calibrationOffsetSystem;

        void RenderCalibrationOffset(Graphics g, DashState s, Font title, Font small, Font pill)
        {
            if (calibrationOffsetDraft == null)
            {
                calibrationOffsetDraft = (double[])s.CalOffset.Clone();
                calibrationOffsetSystem = s.CalOffsetSystem;
            }
            var screen = new RectangleF(0, -ContentY, W, H);
            using (var shade = new SolidBrush(Color.FromArgb(135, Color.Black))) g.FillRectangle(shade, screen);
            AddHitTop(screen, "menu:close");
            var popup = new RectangleF(295, 205, 690, 322);
            FillRound(g, popup, 14, Card, Accent);
            AddHitTop(popup, "caloffset:inside");
            g.DrawString("EDIT CALIBRATION OFFSET", title, Brush(Text), popup.X + 22, popup.Y + 18);
            g.DrawString("Target tracking system · " + calibrationOffsetSystem, small, Brush(Muted), popup.X + 22, popup.Y + 52);
            for (int i = 0; i < calibrationOffsetDraft.Length; i++)
            {
                int axis = i;
                float x = popup.X + 22 + i / 3 * 330, y = popup.Y + 90 + i % 3 * 52;
                g.DrawString(Calibrator.OffsetAxes[i] + (i < 3 ? " (m)" : " (°)"), small, Brush(Text), x, y + 8);
                string value = calibrationOffsetDraft[i].ToString(i < 3 ? "0.00" : "0.#", CultureInfo.InvariantCulture);
                DrawTextField(g, pill, new RectangleF(x + 106, y, 184, 40), "caloffset:value:" + i, "", value, 12, null, input =>
                {
                    double number;
                    if ((double.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out number) ||
                         double.TryParse(input, NumberStyles.Float, CultureInfo.CurrentCulture, out number)) &&
                        !double.IsNaN(number) && !double.IsInfinity(number))
                    {
                        double limit = Calibrator.OffsetLimit(axis);
                        calibrationOffsetDraft[axis] = Math.Max(-limit, Math.Min(limit, number));
                    }
                }, top: true, display: value);
            }
            MenuButton(g, pill, new RectangleF(popup.Right - 379, popup.Bottom - 59, 148, 42), "CANCEL", "menu:close");
            MenuButton(g, pill, new RectangleF(popup.Right - 212, popup.Bottom - 59, 190, 42), "APPLY OFFSET", "caloffset:apply");
        }

        void RenderCalibrationMenu(Graphics g, Font small, Font pill, RectangleF field, List<CalDevice> choices, string selected)
        {
            AddHitTop(new RectangleF(0, -ContentY, W, H), "menu:close");
            const float rowHeight = 42;
            int maxStart = Math.Max(0, choices.Count - MenuPageSize);
            if (menuOffset < 0) menuOffset = choices.FindIndex(d => d.Serial == selected) - MenuPageSize / 2;
            menuOffset = Math.Max(0, Math.Min(maxStart, menuOffset));
            int visible = Math.Min(MenuPageSize, choices.Count - menuOffset);
            float footer = choices.Count > MenuPageSize ? 50 : 0;
            RectangleF list = new RectangleF(field.X, field.Bottom + 6, field.Width, Math.Max(1, visible) * rowHeight + 12 + footer);
            if (list.Bottom > H - ContentY - 8 && field.Y - 6 - list.Height >= -ContentY + 8) list.Y = field.Y - 6 - list.Height;   // no room below: open upward
            using (SolidBrush shadow = new SolidBrush(Color.FromArgb(120, 0, 0, 0))) g.FillRectangle(shadow, list.X + 6, list.Y + 8, list.Width, list.Height);
            FillRound(g, list, 12, Card, Accent);
            if (choices.Count == 0)
            {
                Center(g, "No connected devices for this selection", small, Muted, list);
                return;
            }

            using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
                for (int i = 0; i < visible; i++)
                {
                    CalDevice device = choices[menuOffset + i];
                    bool on = device.Serial == selected;
                    RectangleF row = new RectangleF(list.X + 6, list.Y + 6 + i * rowHeight, list.Width - 12, rowHeight - 3);
                    if (on || Hover(row)) FillRound(g, row, 8, on ? AccentDim : CardHover, on ? AccentDim : CardHover);
                    if (on) Center(g, "✓", pill, Accent, new RectangleF(row.X + 4, row.Y, 30, row.Height));
                    g.DrawString(device.DisplayName, small, Brush(on ? Accent : Text), new RectangleF(row.X + 38, row.Y, row.Width - 48, row.Height), one);
                    AddHitTop(row, "dash:" + openMenu + ":set:" + Uri.EscapeDataString(device.Serial));
                }
            if (choices.Count > MenuPageSize) RenderMenuPages(g, small, pill, list, visible, choices.Count);
        }

        // ---- PLAYSPACE: space drag (left), gravity + space fix (right)
        // ---- BODY: what the camera sees (left), camera tracking switches + calibration (right)
        void RenderCamera(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            RectangleF left = LeftCard;
            FillRound(g, left, 18, Card, Border);
            g.DrawString("WHAT THE CAMERA SEES", section, Brush(Muted), left.X + 24, left.Y + 18);
            RectangleF view = new RectangleF(left.X + 24, left.Y + 62, left.Width - 48, left.Height - 86);
            FillRound(g, view, 12, Bg, Border);
            if (s.CamSkeleton == null && s.CamPreview == null)
                using (StringFormat c = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(s.CamOn ? "Looking for you: stand fully in view of the camera" : "Body tracking is off", body, Brush(Muted), view, c);
            else CameraTracking.DrawSkeleton(g, new RectangleF(view.X + 6, view.Y + 6, view.Width - 12, view.Height - 12), s.CamSkeleton, s.CamPreview,
                Accent, Text, Warn, Bg, s.CamKnees);

            RectangleF right = RightCard;
            FillRound(g, right, 18, Card, Border);
            float ry = right.Y + 18;
            g.DrawString("CAMERA BODY TRACKING", section, Brush(Muted), right.X + 24, ry); ry += 44;
            ry = SwitchRow(g, body, right, ry, "Body tracking", s.CamOn, "dash:cam:on", 56);
            ry = SwitchRow(g, body, right, ry, "Send trackers to VRChat", s.CamSend, "dash:cam:send", 56);
            ry = SwitchRow(g, body, right, ry, "Knee trackers", s.CamKnees, "dash:cam:knees", 56);
            Stepper(g, small, pill, new RectangleF(right.X + 24, ry + 4, right.Width - 48, 52), "SMOOTHING", s.CamSmoothing, s.CamSmoothing + "", "dash:cam:smooth:-10", "dash:cam:smooth:10");
            ry += 70;
            Button(g, pill, new RectangleF(right.X + 24, ry, right.Width - 48, 60), "CALIBRATE (5 S, T-POSE FACING THE CAMERA)", true, "cam:calibrate");
            ry += 74;
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
            {
                g.DrawString(s.CamCal.Length > 0 ? s.CamCal : "Calibrate once per camera position.", small, Brush(s.CamCal.StartsWith("T-pose") ? Warn : Muted),
                    new RectangleF(right.X + 24, ry, right.Width - 48, 48), wrap);
                ry += 54;
                g.DrawString(s.CamModel ? s.CamStatus : "Download the pose model on the desktop window's Body Tracking tab first.", small, Brush(s.CamStatus.StartsWith("Tracking") ? Accent : Muted),
                    new RectangleF(right.X + 24, ry, right.Width - 48, right.Bottom - ry - 12), wrap);
            }
        }

        void RenderPlayspace(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            sliderRects.Clear();
            RectangleF left = LeftCard;
            FillRound(g, left, 18, Card, Border);
            float y = left.Y + 18;
            g.DrawString("SPACE DRAG", section, Brush(Muted), left.X + 24, y);
            y += 40;
            g.DrawString(s.SpStatus, s.SpStatus.Length > 40 ? small : body, Brush(s.SpStatus.StartsWith("Dragging") || s.SpStatus.StartsWith("Falling") ? Warn : Accent),
                         new RectangleF(left.X + 24, y, left.Width - 48, 48)); y += 48;
            y = SwitchRow(g, body, left, y, "Space drag", s.SpDrag, "dash:space:drag");
            int sensitivityStep = SliderValue("space:sens", (int)Math.Round((s.SpSens - Config.MinDragSensitivity) / Config.DragSensitivityStep));
            double sensitivity = Config.MinDragSensitivity + sensitivityStep * Config.DragSensitivityStep;
            g.DrawString("SENSITIVITY", small, Brush(Muted), left.X + 24, y + 6);
            DrawNumberField(g, pill, new RectangleF(left.Right - 120, y + 2, 96, 28), "space:sens", sensitivity, sensitivity.ToString("0.##") + "×");
            DrawHeightRail(g, new RectangleF(left.X + 24, y + 32, left.Width - 48, 32), "space:sens",
                (float)sensitivityStep / Config.DragSensitivitySteps, true, 0);
            y += 72;
            float quarter = (left.Width - 48 - 24) / 4;
            Button(g, pill, new RectangleF(left.X + 24, y + 4, quarter, 52), "RESET", true, "space:reset");
            Button(g, pill, new RectangleF(left.X + 32 + quarter, y + 4, quarter, 52), "RECENTER", false, "space:recenter");
            Button(g, pill, new RectangleF(left.X + 40 + quarter * 2, y + 4, quarter, 52), "GO TO CENTER", false, "space:gocenter");
            Button(g, pill, new RectangleF(left.X + 48 + quarter * 3, y + 4, quarter, 52), "KEYBINDS", false, "bindings");
            RectangleF controllerField = InlineDropdown(g, small, pill, left, y + 64, "CONTROLLER", ControllerName(s, s.SpController), "space:controller");
            y += 110;
            y = SwitchRow(g, body, left, y, "Hide the boundary", s.SpHideBoundary, "dash:space:hideboundary", 40);
            y = SwitchRow(g, body, left, y, "Mark the center", s.SpCenter, "dash:space:center", 40);
            // bed: lowered by the bed's height so lying on it puts you on the game's floor
            g.DrawString("BED HEIGHT", section, Brush(Muted), left.X + 24, y); y += 36;
            y = SwitchRow(g, body, left, y, "Use bed height", s.SpBed, "dash:space:bed", 48);
            float bh = (left.Width - 48 - 12) / 2;
            Stepper(g, small, pill, new RectangleF(left.X + 24, y + 4, bh + 40, 52), "FLOOR AT", s.SpBedH, s.SpBedH.ToString("0.00") + " m", "dash:space:bedh:-0.01", "dash:space:bedh:0.01");
            Button(g, pill, new RectangleF(left.X + 24 + bh + 52, y + 4, bh - 40, 52), "MEASURE", false, "space:bedmeasure");
            y += 58;
            y = SwitchRow(g, body, left, y, "Restore floor on SteamVR start", s.SpRestoreFloor, "dash:space:restorefloor", 42);

            RectangleF right = RightCard;
            FillRound(g, right, 18, Card, Border);
            float ry = right.Y + 18;
            g.DrawString("GRAVITY", section, Brush(Muted), right.X + 24, ry); ry += 36;
            ry = SwitchRow(g, body, right, ry, "Gravity", s.SpGravity, "dash:space:gravity", 46);
            Stepper(g, small, pill, new RectangleF(right.X + 24, ry + 2, right.Width - 48, 48), "STRENGTH (m/s²)", s.SpGrav, s.SpGrav.ToString("0.0"), "dash:space:grav:-0.5", "dash:space:grav:0.5");
            ry += 61;
            g.DrawString("SPACE FIX", section, Brush(Muted), right.X + 24, ry);
            Button(g, pill, new RectangleF(right.Right - 66, ry - 5, 42, 38), "?", false, "space-help");
            ry += 34;
            ry = SwitchRow(g, body, right, ry, "Use both controllers for the floor", s.SpBothFloor, "dash:space:bothfloor", 48);
            g.DrawString("Two-controller tracking may be slightly inaccurate.", small, Brush(Muted), right.X + 24, ry - 2);
            ry += 29;
            float half = (right.Width - 48 - 12) / 2;
            Button(g, pill, new RectangleF(right.X + 24, ry, half, 48), "FIX FLOOR", false, "space:fixfloor");
            Button(g, pill, new RectangleF(right.X + 24 + half + 12, ry, half, 48), "CALIBRATE HEIGHT", false, "space:heightcal");
            ry += 54;
            string floorText = s.SpFloor.Length > 0 ? s.SpFloor : s.SpBothFloor ? "Start Fix Floor, then place both controllers flat on the real floor." :
                "After the countdown, click the trigger on the controller you placed on the floor.";
            bool floorError = floorText.StartsWith("Headset") || floorText.StartsWith("No controller") || floorText.StartsWith("SteamVR rejected") ||
                floorText.StartsWith("That's") || floorText.StartsWith("Both controllers were not");
            DrawCalibrationStatus(g, floorText, new RectangleF(right.X + 24, ry, right.Width - 48, 50), small, pill,
                s.SpCalActive || floorError, floorError ? Danger : Muted);
            ry += 54;
            if (s.SpCalActive)
            {
                string progressLabel = s.SpStandPhase ? "STAND STRAIGHT" : s.SpCapturingBoth ? "CONTROLLER FLOOR CAPTURE" :
                    s.SpTriggerDetected ? "TRIGGER CLICK DETECTED" : floorText.Contains("ready in") ? "ARMING TRIGGER" : "WAITING FOR TRIGGER CLICK";
                g.DrawString(progressLabel, small, Brush(s.SpTriggerDetected || s.SpStandPhase || s.SpCapturingBoth ? Warn : Muted), right.X + 24, ry);
                string pct = Math.Max(0, Math.Min(100, s.SpCalProgress)) + "%";
                SizeF ps = g.MeasureString(pct, small); g.DrawString(pct, small, Brush(Text), right.Right - 24 - ps.Width, ry);
                RectangleF progress = new RectangleF(right.X + 24, ry + 27, right.Width - 48, 12);
                FillRound(g, progress, 6, Off, Off);
                float fill = progress.Width * Math.Max(0, Math.Min(100, s.SpCalProgress)) / 100f;
                if (fill > 0) FillRound(g, new RectangleF(progress.X, progress.Y, Math.Max(12, fill), progress.Height), 6, Warn, Warn);
            }
            ry += 44; // Keep the height controls in place when the progress bar appears.
            g.DrawString("FLOOR HEIGHT MODE", small, Brush(Muted), right.X + 24, ry + 10);
            Chip(g, pill, new RectangleF(right.Right - 226, ry, 100, 38), "MANUAL", !s.SpAutoHeight, "dash:space:floormode:manual", !s.SpCalActive);
            Chip(g, pill, new RectangleF(right.Right - 124, ry, 100, 38), "AUTO", s.SpAutoHeight, "dash:space:floormode:auto", !s.SpCalActive);
            ry += 47;
            bool canSetOffset = !s.SpAutoHeight && !s.SpCalActive;
            int offsetStep = s.SpAutoHeight ? 200 : 200 - (int)Math.Round(s.SpHeightOffset * 100);
            if (canSetOffset) offsetStep = SliderValue("flooroffset", offsetStep);
            else sliderOverride.Remove("flooroffset");
            double offset = (offsetStep - 200) / 100.0;
            string offsetLabel = s.SpAutoHeight ? "FLOOR OFFSET · MANUAL ONLY" : "FLOOR OFFSET (0.01 m)";
            g.DrawString(offsetLabel, small, Brush(Muted), right.X + 24, ry + 5);
            var offsetField = new RectangleF(right.Right - 126, ry, 102, 28);
            if (canSetOffset) DrawNumberField(g, pill, offsetField, "space:flooroffset", offset, Playspace.FormatFloorOffset(-offset));
            else Center(g, s.SpAutoHeight ? "—" : Playspace.FormatFloorOffset(-offset), pill, Muted, offsetField);
            DrawHeightRail(g, new RectangleF(right.X + 24, ry + 27, right.Width - 48, 23), "flooroffset",
                offsetStep / 400f, canSetOffset, 0.5f);
            ry += 54;
            double measured = s.SpMeasuredHeight;
            int savedHeight = double.IsNaN(measured) ? -1 : (int)Math.Round(measured * 100) - 50;
            int step = s.SpCalActive ? savedHeight : SliderValue("standingheight", savedHeight);
            double standing = step < 0 ? double.NaN : (step + 50) / 100.0;
            g.DrawString("CALIBRATED STANDING HEIGHT", small, Brush(Muted), right.X + 24, ry + 5);
            string sv = step < 0 ? "—" : standing.ToString("0.00") + " m";
            RectangleF field = new RectangleF(right.Right - 126, ry, 102, 30);
            if (s.SpCalActive) Center(g, sv, pill, Muted, field);
            else DrawNumberField(g, pill, field, "space:standingheight", standing, sv);
            DrawHeightRail(g, new RectangleF(right.X + 24, ry + 31, right.Width - 48, 28), "standingheight",
                (step < 0 ? 110 : step) / 200f, !s.SpCalActive, 0);
            if (openMenu == "space:controller") RenderCalibrationMenu(g, small, pill, new RectangleF(left.X + 24, controllerField.Y, left.Width - 48, controllerField.Height), s.SpControllers, s.SpController);
        }

        static string ControllerName(DashState s, string id)
        {
            CalDevice d = s.SpControllers.Find(c => c.Serial == (id ?? ""));
            return d == null ? "Auto detect" : d.Name;
        }

        // A label on the left and a drop-down field filling the rest of the row (38 px high)
        RectangleF InlineDropdown(Graphics g, Font small, Font pill, RectangleF card, float y, string label, string text, string menu)
        {
            SizeF size = g.MeasureString(label, small);
            g.DrawString(label, small, Brush(Muted), card.X + 24, y + (38 - size.Height) / 2);
            float x = card.X + 24 + size.Width + 12;
            RectangleF field = new RectangleF(x, y, card.Right - 24 - x, 38);
            bool open = openMenu == menu;
            FillRound(g, field, 10, open || Hover(field) ? CardHover : Bg, open ? Accent : Border);
            using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
                g.DrawString(text, small, Brush(Text), new RectangleF(field.X + 12, field.Y, field.Width - 50, field.Height), one);
            Center(g, open ? "▴" : "▾", pill, open ? Accent : Muted, new RectangleF(field.Right - 38, field.Y, 34, field.Height));
            AddHit(field, "menu:" + menu);
            return field;
        }

        void DrawHeightRail(Graphics g, RectangleF hit, string key, float value, bool enabled, float baseline)
        {
            RectangleF track = new RectangleF(hit.X + 12, hit.Y + 10, hit.Width - 24, 8);
            FillRound(g, track, 4, Off, Off);
            if (float.IsNaN(value)) return;
            float origin = track.X + track.Width * baseline, end = track.X + track.Width * value;
            Color color = enabled ? Accent : Muted;
            if (Math.Abs(end - origin) >= 2)
                FillRound(g, new RectangleF(Math.Min(end, origin), track.Y, Math.Abs(end - origin), track.Height), 4, color, color);
            g.FillEllipse(Brush(enabled ? Text : Muted), end - 9, track.Y - 5, 18, 18);
            if (enabled)
            {
                sliderRects[key] = track;
                AddHit(hit, "slider:" + key);
            }
        }

        void DrawCalibrationStatus(Graphics g, string text, RectangleF bounds, Font small, Font bold, bool emphasize, Color resting)
        {
            if (emphasize)
            {
                Color accent = resting == Danger ? Danger : Warn;
                FillRound(g, bounds, 8, Theme.Mix(Card, accent, 0.10), accent);
                bounds.Inflate(-9, -2);
            }
            using (var format = new StringFormat { Trimming = StringTrimming.EllipsisWord, LineAlignment = StringAlignment.Center })
                g.DrawString(text, emphasize ? bold : small, Brush(emphasize ? Text : resting), bounds, format);
        }

        // ---- CHAT: composer and transcript (left), status messages (right)
        string chatDraft = "";

        void RenderChat(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            RectangleF left = LeftCard, right = RightCard;
            FillRound(g, left, 18, Card, Border);
            FillRound(g, right, 18, Card, Border);
            g.DrawString("CHAT MESSAGE", section, Brush(Muted), left.X + 24, left.Y + 20);
            float y = left.Y + 65, width = left.Width - 48;
            DrawTextField(g, body, new RectangleF(left.X + 24, y, width, 52), "text:chatmessage", "Type a message", chatDraft, 144,
                value => chatDraft = value);
            Button(g, pill, new RectangleF(left.X + 24, y + 66, width, 46), "SEND TO VRCHAT", true, "chat:submit", s.ChatboxOn);
            g.DrawString("TRANSCRIPT", section, Brush(Muted), left.X + 24, y + 134);
            var box = new RectangleF(left.X + 24, y + 172, width, left.Bottom - y - 196);
            FillRound(g, box, 12, Bg, Border);
            float line = box.Y + 12;
            for (int i = s.ChatLines.Count - 1; i >= 0 && line < box.Bottom - 25; i--)
                line += VrOverlay.RichText(g, s.ChatLines[i], small, Brush(Text),
                    new RectangleF(box.X + 12, line, box.Width - 24, box.Bottom - line), 2, true) + 6;

            g.DrawString("CHATBOX STATUS", section, Brush(Muted), right.X + 24, right.Y + 20);
            float ry = SwitchRow(g, body, right, right.Y + 62, "Show status messages", s.StatusOn, "dash:chat:status", 50);
            g.DrawString(s.StatusNow, small, Brush(Text), new RectangleF(right.X + 24, ry + 4, right.Width - 48, 64));
            Button(g, pill, new RectangleF(right.X + 24, ry + 76, right.Width - 48, 44), "NEXT MESSAGE", false, "chat:status:next");
            Stepper(g, small, pill, new RectangleF(right.X + 24, ry + 134, right.Width - 48, 52), "CHANGE EVERY", s.StatusSeconds,
                s.StatusSeconds + " s", "dash:chat:statussec:-5", "dash:chat:statussec:5");
        }

        void RenderDiscord(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            RectangleF left = LeftCard;
            FillRound(g, left, 18, Card, Border);
            float y = left.Y + 18;
            g.DrawString("VOICE", section, Brush(Muted), left.X + 24, y); y += 44;
            y = SwitchRow(g, body, left, y, "Connect to Discord voice", s.DcVoiceEnabled, "dash:dc:voice", 52);
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(DiscordControl.InviteRequired, small, Brush(Warn), new RectangleF(left.X + 24, y, left.Width - 48, 55), wrap);
            y += 58;
            bool connected = s.DcVoiceEnabled && s.DcVoiceStatus == "Local RPC connected";
            string st = (s.DcDeafened ? "Deafened" : s.DcMuted ? "Muted" : "Unmuted") + (s.DcPttActive ? (s.DcTalking ? "  ·  TALKING" : "  ·  push-to-talk on") : "");
            if (connected) g.DrawString(st, body, Brush(s.DcDeafened || s.DcMuted ? Warn : Accent), left.X + 24, y);
            else using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(s.DcVoiceStatus, small, Brush(Muted), new RectangleF(left.X + 24, y, left.Width - 48, 56), wrap);
            y += 62;
            float half = (left.Width - 48 - 12) / 2;
            Button(g, pill, new RectangleF(left.X + 24, y, half, 58), s.DcMuted ? "UNMUTE" : "MUTE", s.DcMuted, "discord:mute", connected);
            Button(g, pill, new RectangleF(left.X + 36 + half, y, half, 58), s.DcDeafened ? "UNDEAFEN" : "DEAFEN", s.DcDeafened, "discord:deafen", connected);
            y += 72;
            y = SwitchRow(g, body, left, y, "Push-to-talk", s.DcPtt, "dash:dc:ptt");
            y = SwitchRow(g, body, left, y, "Auto push-to-talk in VR", s.DcAutoPtt, "dash:dc:autoptt");
            SwitchRow(g, body, left, y, "Discord PTT follows SteamVR", s.DcPttFollowsSteamVr, "dash:dc:pttfollowsvr");

            RectangleF right = RightCard;
            FillRound(g, right, 18, Card, Border);
            float ry = right.Y + 18;
            g.DrawString("POPUPS & PRESENCE", section, Brush(Muted), right.X + 24, ry); ry += 44;
            ry = SwitchRow(g, body, right, ry, "Discord popups in VR", s.DcPopups, "dash:dc:popups");
            g.DrawString("POPUPS FROM", small, Brush(Muted), right.X + 24, ry + 12);
            RectangleF sourceField = new RectangleF(right.X + 200, ry + 2, right.Width - 224, 40);
            Button(g, pill, sourceField, PopupSources.Names[s.DcPopupSource].ToUpperInvariant() + " ▾", false, "menu:popupsource");
            ry += 52;
            ry = SwitchRow(g, body, right, ry, "Show custom emotes", s.DcEmotes, "dash:dc:emotes");
            ry = SwitchRow(g, body, right, ry, "Rich Presence", s.DcRpc, "dash:dc:rpc");
            float actionHalf = (right.Width - 48 - 12) / 2;
            Button(g, pill, new RectangleF(right.X + 24, ry + 6, actionHalf, 58), "TEST POPUP", false, "test-popup");
            Button(g, pill, new RectangleF(right.X + 36 + actionHalf, ry + 6, actionHalf, 58), "RECONNECT RPC", false, "discord:reset", s.DcVoiceEnabled || s.DcPopupSource == 2);
            ry += 80;
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(s.DcPopupStatus, small, Brush(Muted), new RectangleF(right.X + 24, ry, right.Width - 48, right.Bottom - ry - 12), wrap);
            if (openMenu == "popupsource")
                RenderOverlayChoices(g, small, sourceField, PopupSources.Names, s.DcPopupSource, "dash:dc:source:");
        }

        // ---- VRCHAT: crash relaunch + avatar height (left), invites (right)
        void RenderVrchat(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            if (RosterOpen)
            {
                RenderRoster(g, s, section, body, small, pill);
                return;
            }
            if (openMenu == "vrcautomation")
            {
                RenderVrcAutomation(g, s, section, body, small, pill);
                return;
            }
            RectangleF left = LeftCard;
            FillRound(g, left, 18, Card, Border);
            float y = left.Y + 18;
            g.DrawString("CRASH RELAUNCH", section, Brush(Muted), left.X + 24, y); y += 44;
            y = SwitchRow(g, body, left, y, "Relaunch after a crash", s.VcRelaunch, "dash:vrc:relaunch", 46);
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(s.VcRelaunchStatus + (s.VcLastWorld.Length > 0 ? "\nLast world: " + s.VcLastWorld : ""), small,
                    Brush(s.VcRelaunchStatus.StartsWith("VRChat crashed") || s.VcRelaunchStatus.StartsWith("Relaunching") ? Warn : Muted), new RectangleF(left.X + 24, y, left.Width - 48, 56), wrap);
            y += 57;
            Button(g, pill, new RectangleF(left.X + 24, y, left.Width - 48, 44), "REJOIN LAST INSTANCE", false, "vrc:rejoin");
            y += 62;
            g.DrawString("AVATAR HEIGHT", section, Brush(Muted), left.X + 24, y); y += 34;
            float irlRow = y;
            y = SwitchRow(g, body, left, y, "Use IRL height", s.VcIrlHeight, "dash:vrc:irlheight", 46);
            RectangleF irlInfo = new RectangleF(left.X + 24 + g.MeasureString("Use IRL height", body).Width + 8, irlRow + 4, 32, 32);
            using (Pen ip = new Pen(Muted, 2)) g.DrawEllipse(ip, irlInfo);
            Center(g, "?", pill, Muted, irlInfo);
            if (Hover(irlInfo))
            {
                using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                    g.DrawString("VRChat's height is based on your eye view, so it comes out slightly off from your real height. Use IRL height takes a set amount off your calibrated height to make up for it.", small, Brush(Text), new RectangleF(left.X + 24, y, left.Width - 48, 70), wrap);
            }
            else
            {
                using (Font big = new Font("Segoe UI Semibold", 33f, GraphicsUnit.Pixel))
                    g.DrawString(double.IsNaN(s.VcEye) ? "--" : s.VcEye.ToString("0.00") + " m", big, Brush(Accent), left.X + 24, y);
                using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                    g.DrawString("eye height · " + s.VcAvatarStatus, small, Brush(Muted), new RectangleF(left.X + 24, y + 45, left.Width - 48, 26), one);
            }
            y += 73;
            // VRChat's native OSC endpoint uses target eye height in metres.
            bool irl = s.VcIrlHeight;   // IRL height drives the target: the slider is disabled
            double baseMetres = irl && !double.IsNaN(s.VcIrlMeters) ? s.VcIrlMeters : s.VcHeightMeters;
            int hv = irl ? (int)Math.Round((baseMetres - Config.MinVrcHeight) / 0.01) : SliderValue("vrcheight", (int)Math.Round((baseMetres - Config.MinVrcHeight) / 0.01));
            double shownMetres = Math.Round(Config.MinVrcHeight + Math.Max(0, Math.Min(Config.VrcHeightSteps, hv)) * 0.01, 2);
            float heightRow = y;
            y = SwitchRow(g, body, left, y, "Enforce avatar height", s.VcHeightOn || irl, irl ? null : "dash:vrc:heighton", 52);
            if (irl)
                using (StringFormat alignRight = new StringFormat { Alignment = StringAlignment.Far })
                    g.DrawString(double.IsNaN(s.VcIrlMeters) ? "Needs height calibration" : shownMetres.ToString("0.00") + " m", pill, Brush(double.IsNaN(s.VcIrlMeters) ? Warn : Muted), new RectangleF(left.Right - 418, heightRow + 13, 296, 30), alignRight);
            else
                DrawNumberField(g, pill, new RectangleF(left.Right - 218, heightRow + 7, 96, 34), "vrc:height", shownMetres, shownMetres.ToString("0.00") + " m", true);
            // drag slider, like the Tracking page's
            RectangleF hit = new RectangleF(left.X + 24, y - 4, left.Width - 48, 48);
            RectangleF track = new RectangleF(hit.X + 14, hit.Y + hit.Height / 2 - 6, hit.Width - 28, 12);
            FillRound(g, track, 6, Off, Off);
            float fx = track.X + track.Width * hv / Config.VrcHeightSteps;
            Color hc = s.VcHeightOn && !irl ? Accent : Muted;
            if (hv > 0) FillRound(g, new RectangleF(track.X, track.Y, Math.Max(12, fx - track.X), track.Height), 6, hc, hc);
            float kk = !irl && (Hover(hit) || dragSlider == "vrcheight") ? 34 : 30;
            using (SolidBrush b = new SolidBrush(irl ? Muted : Text)) g.FillEllipse(b, fx - kk / 2, track.Y + track.Height / 2 - kk / 2, kk, kk);
            if (!irl)
            {
                sliderRects["vrcheight"] = track;
                AddHit(hit, "slider:vrcheight");
            }
            y += 55;
            float heightActionWidth = (left.Width - 60) / 2;
            Button(g, pill, new RectangleF(left.X + 24, y, heightActionWidth, 44), "APPLY AVATAR HEIGHT", true,
                "dash:vrc:heightapply:" + shownMetres.ToString("0.00", CultureInfo.InvariantCulture), !irl);
            Button(g, pill, new RectangleF(left.X + 36 + heightActionWidth, y, heightActionWidth, 44), "OPEN VRCFACETRACKING", false, "dash:vrc:facetracking");
            g.DrawString(s.VcHeightStatus, small, Brush(Muted), new RectangleF(left.X + 24, y + 49, left.Width - 48, 28));
            g.DrawString(s.VrcFaceStatus, small, Brush(Muted), new RectangleF(left.X + 24, y + 77, left.Width - 48, 42));

            RectangleF right = RightCard;
            FillRound(g, right, 18, Card, Border);
            float ry = right.Y + 18;
            g.DrawString("INVITES", section, Brush(Muted), right.X + 24, ry); ry += 40;
            using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(s.VcAccount, small, Brush(s.VcLoggedIn ? Accent : Warn), new RectangleF(right.X + 24, ry, right.Width - 48, 28), one);
            ry += 34;
            ry = SwitchRow(g, body, right, ry, "Auto invite (" + s.VcWhitelistCount + " on the list)", s.VcAutoInvite, "dash:vrc:autoinvite", 58);
            ry = SwitchRow(g, body, right, ry, "Ask for other invite requests", s.VcPromptInviteRequests, s.VcAutoInvite ? "dash:vrc:inviteprompt" : null, 48);
            ry = SwitchRow(g, body, right, ry, "Reply to others", s.VcReply, "dash:vrc:reply", 58);
            ry = SwitchRow(g, body, right, ry, "Show incoming invite prompts", s.VcPromptInvites, "dash:vrc:invited", 46);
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
            float sleepButtonWidth = (right.Width - 60) / 2;
            Button(g, pill, new RectangleF(right.X + 24, ry + 62, sleepButtonWidth, 44), s.Sleeping ? "WAKE NOW" : "SLEEP NOW",
                true, "dash:vrc:sleepmanual:" + (s.Sleeping ? "off" : "on"), s.SleepGameRunning);
            Button(g, pill, new RectangleF(right.X + 36 + sleepButtonWidth, ry + 62, sleepButtonWidth, 44),
                "SLEEP AND EXIT AVATAR", false, "menu:vrcautomation");
            var accountMenu = new RectangleF(right.X + 24, ry + 118, right.Width - 48, 44);
            Button(g, pill, accountMenu, "SWITCH SAVED ACCOUNT", false, "menu:vrcaccounts", s.VcSavedAccounts.Length > 0);
            // INSTANCE PLAYERS with SWITCH TO DESKTOP beside it (the VR desktop; its toolbar's Menu button comes back here)
            float instanceWidth = VrDesktop.Available ? (right.Width - 60) / 2 : right.Width - 48;
            Button(g, pill, new RectangleF(right.X + 24, ry + 174, instanceWidth, 44), "INSTANCE PLAYERS", true, "menu:roster");
            if (VrDesktop.Available)
                Button(g, pill, new RectangleF(right.X + 36 + instanceWidth, ry + 174, instanceWidth, 44), "SWITCH TO DESKTOP", false, "desktop:view");
            if (openMenu == "vrcaccounts")
            {
                AddHitTop(new RectangleF(0, -ContentY, W, H), "menu:close");
                var list = new RectangleF(accountMenu.X, accountMenu.Y - s.VcSavedAccounts.Length * 44 - 18, accountMenu.Width, s.VcSavedAccounts.Length * 44 + 12);
                FillRound(g, list, 12, Card, Accent);
                for (int i = 0; i < s.VcSavedAccounts.Length; i++)
                {
                    var account = s.VcSavedAccounts[i];
                    MenuButton(g, pill, new RectangleF(list.X + 6, list.Y + 6 + i * 44, list.Width - 12, 40),
                        (account.Key == s.VcUserId ? "✓  " : "") + account.Value, "dash:vrc:account:use:" + Uri.EscapeDataString(account.Key));
                }
            }

            // Draw the editable friend list last so it sits above the rest of the page.
            if (friendsOpen)
            {
                AddHitTop(new RectangleF(0, -ContentY, W, H), "menu:close");
                const float rowH = 37, searchH = 47;
                List<string> friends = s.VcFriends.FindAll(entry => TwitchStreaming.Matches(entry, friendQuery));
                int maxStart = Math.Max(0, friends.Count - MenuPageSize);
                menuOffset = Math.Max(0, Math.Min(maxStart, menuOffset));
                int start = menuOffset;
                int visible = Math.Min(MenuPageSize, friends.Count - start);
                float footerH = friends.Count > MenuPageSize ? 50 : 0;
                RectangleF list = new RectangleF(friendField.X, friendField.Bottom + 6, friendField.Width, searchH + Math.Max(rowH + 12, visible * rowH + 12 + footerH));
                using (SolidBrush shadow = new SolidBrush(Color.FromArgb(120, 0, 0, 0))) g.FillRectangle(shadow, list.X + 6, list.Y + 8, list.Width, list.Height);
                FillRound(g, list, 12, Card, Accent);
                DrawTextField(g, small, new RectangleF(list.X + 8, list.Y + 7, list.Width - 16, 38), "text:friends", "Search VRChat friends",
                    friendQuery, 80, value => { friendQuery = value; menuOffset = 0; }, top: true);
                if (friends.Count == 0)
                    g.DrawString(s.VcFriends.Count == 0 ? s.VcFriendsStatus : "No matching friends.", small, Brush(Muted), list.X + 16, list.Y + searchH + 12);
                else
                    using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
                        for (int i = 0; i < visible; i++)
                        {
                            string entry = friends[start + i];
                            int bar = entry.IndexOf('|');
                            string id = bar > 0 ? entry.Substring(0, bar) : (entry.StartsWith("usr_") ? entry : "");
                            string name = bar > 0 ? entry.Substring(bar + 1) : entry;
                            bool on = s.VcWhitelist.Exists(w => EntryMatches(w, id, name));
                            RectangleF row = new RectangleF(list.X + 6, list.Y + searchH + 6 + i * rowH, list.Width - 12, rowH - 3);
                            if (Screen(row).Contains(mouse) || on) FillRound(g, row, 8, on ? AccentDim : CardHover, on ? AccentDim : CardHover);
                            g.DrawString((on ? "✓  " : "     ") + name, small, Brush(on ? Accent : Text), new RectangleF(row.X + 10, row.Y, row.Width - 20, row.Height), one);
                            AddHitTop(row, "dash:vrc:friend:" + s.VcUserId + ":" + Uri.EscapeDataString(entry));
                        }
                if (friends.Count > MenuPageSize) RenderMenuPages(g, small, pill, list, visible, friends.Count);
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
        internal static readonly string[] PlayerActions = { "mute", "unmute", "hideAvatar", "showAvatar", "block", "unblock" };
        internal static readonly string[] PlayerActionLabels = { "Mute", "Unmute", "Hide avatar", "Show avatar", "Block", "Unblock" };
        readonly PlayerActionConfirmation rosterConfirmation = new PlayerActionConfirmation();
        InstanceInfo displayedRosterRoom;
        string displayedRosterAccount, displayedRosterSelection;
        string rosterQuery = "", filteredRosterQuery;
        RectangleF rosterBioScreen;
        float rosterBioScroll, rosterBioMax;
        InstancePlayer[] unfilteredRoster, filteredRoster;

        void RenderRoster(Graphics g, DashState s, Font section, Font body, Font small, Font pill, bool inGame = false)
        {
            if (displayedRosterRoom != s.RosterRoom || displayedRosterAccount != s.VcUserId || displayedRosterSelection != s.RosterPlayerId)
            {
                rosterConfirmation.Clear();
                if (displayedRosterRoom != s.RosterRoom) menuOffset = 0;
                displayedRosterRoom = s.RosterRoom;
                displayedRosterAccount = s.VcUserId;
                displayedRosterSelection = s.RosterPlayerId;
                rosterBioScroll = 0;
            }
            string query = rosterQuery.Trim();
            if (unfilteredRoster != s.RosterPlayers || filteredRosterQuery != query)
            {
                unfilteredRoster = s.RosterPlayers;
                filteredRosterQuery = query;
                filteredRoster = query.Length == 0 ? unfilteredRoster : Array.FindAll(unfilteredRoster, player => player.Matches(query));
            }
            InstancePlayer[] players = filteredRoster;
            rosterBioScreen = RectangleF.Empty;
            RectangleF left = LeftCard, right = RightCard;
            FillRound(g, left, 18, Card, Border);
            FillRound(g, right, 18, Card, Border);
            float x = left.X + 24, width = left.Width - 48, y = left.Y + 20;
            g.DrawString("INSTANCE PLAYERS · " + s.RosterPlayers.Length, section, Brush(Text), x, y);
            g.DrawString(s.RosterWorld.Length == 0 ? "Current VRChat lobby" : s.RosterWorld, small, Brush(Muted), x, y + 34);
            DrawTextField(g, small, new RectangleF(x, y + 68, width, 40), "text:roster-search", "Search players", rosterQuery, 80,
                value => { rosterQuery = value; menuOffset = 0; rosterConfirmation.Clear(); });
            const int rows = 8;
            int start = Math.Max(0, Math.Min(menuOffset, players.Length - rows));
            menuOffset = start;
            y += 119;
            if (players.Length == 0)
            {
                string empty = query.Length > 0 ? "No matching players." :
                    s.RosterRoom == null ? "Join an instance to see its players." : "Waiting for players…";
                g.DrawString(empty, body, Brush(Muted), x, y);
            }
            for (int i = start; i < Math.Min(players.Length, start + rows); i++)
            {
                InstancePlayer player = players[i];
                var row = new RectangleF(x, y + (i - start) * 46, width, 40);
                bool selected = s.RosterPlayerId == player.Id;
                FillRound(g, row, 8, selected ? AccentDim : Hover(row) ? CardHover : Bg, selected ? Accent : Border);
                g.DrawString(player.Name, body, Brush(selected ? Accent : Text), row.X + 12, row.Y + 7);
                AddHit(row, RosterSelectAction + Uri.EscapeDataString(player.Id));
            }
            if (players.Length > rows)
            {
                var track = new RectangleF(left.Right - 17, y, 5, rows * 46 - 6);
                float height = track.Height * rows / players.Length;
                FillRound(g, track, 2, Bg, Bg);
                FillRound(g, new RectangleF(track.X, track.Y + (track.Height - height) * start / (players.Length - rows),
                    track.Width, height), 2, Accent, Accent);
                Button(g, pill, new RectangleF(x, left.Bottom - 83, 120, 34), "Previous", false, "menupage:prev", start > 0);
                Button(g, pill, new RectangleF(x + width - 120, left.Bottom - 83, 120, 34), "Next", false, "menupage:next", start + rows < players.Length);
            }
            Button(g, pill, new RectangleF(x, left.Bottom - 43, width, 32), inGame ? "CLOSE PLAYER LIST" : "BACK TO VRCHAT",
                false, inGame ? "roster:close" : "menu:close");

            x = right.X + 24; width = right.Width - 48; y = right.Y + 20;
            InstancePlayer selectedPlayer = Array.Find(s.RosterPlayers, p => p.Id == s.RosterPlayerId);
            g.DrawString(selectedPlayer == null ? "PLAYER PROFILE" : selectedPlayer.Name, section, Brush(Text), x, y);
            g.DrawString(s.VcLoggedIn ? "Signed in as " + s.RosterAccountName : "Sign in on the VRChat tab to use player actions.",
                small, Brush(Muted), new RectangleF(x, y + (selectedPlayer == null ? 52 : 73), width, 24));
            if (selectedPlayer == null)
            {
                g.DrawString("Select a player to view their profile.", body, Brush(Muted), x, y + 89);
                return;
            }
            InstanceProfile profile = s.RosterPlayer;
            string avatar = selectedPlayer.Avatar.Length != 0 ? selectedPlayer.Avatar : profile == null ? "" : profile.AvatarId;
            g.DrawString("Avatar · " + (avatar.Length == 0 ? "Unavailable" : avatar), small, Brush(Muted),
                new RectangleF(x, y + 41, width, 37));
            g.DrawString("ABOUT", small, Brush(Muted), x, y + 103);
            string about = profile == null ? s.RosterStatus : profile.About.Length == 0 ? "No bio shared." : profile.About;
            DrawRosterBio(g, body, new RectangleF(x, y + 130, width, 160), about);
            bool canAct = s.VcLoggedIn && s.VcUserId != selectedPlayer.Id;
            bool canSubmit = canAct && !s.RosterActionBusy;
            string prefix = RosterPlayerAction + Uri.EscapeDataString(selectedPlayer.Id) + ":";
            bool listed = s.VcWhitelist.Exists(e => EntryMatches(e, selectedPlayer.Id, selectedPlayer.Name));
            string whitelistLabel = listed ? "REMOVE FROM AUTO-ACCEPT LIST" : s.RosterFriendship == true ? "ADD TO AUTO-ACCEPT LIST" :
                s.RosterFriendship == false ? "ADD AS A FRIEND FIRST" : "FRIENDSHIP NOT VERIFIED";
            Button(g, pill, new RectangleF(x, y + 305, width, 40), whitelistLabel,
                false, "dash:vrc:roster:whitelist:" + s.VcUserId + ":" + Uri.EscapeDataString(selectedPlayer.Id + "|" + selectedPlayer.Name),
                canAct && (listed || s.RosterFriendship == true));
            string friendAction = profile != null && profile.Friend ? "unfriend" : "friend";
            Button(g, pill, new RectangleF(x, y + 355, width, 40), ConfirmLabel(prefix + friendAction, friendAction == "unfriend" ? "UNFRIEND" : "SEND FRIEND REQUEST"),
                false, prefix + friendAction, canSubmit && profile != null);
            float cellWidth = (width - 12) / 2;
            for (int i = 0; i < PlayerActions.Length; i++)
            {
                string command = prefix + PlayerActions[i];
                Button(g, pill, new RectangleF(x + (i % 2) * (cellWidth + 12), y + 407 + (i / 2) * 43, cellWidth, 36),
                    ConfirmLabel(command, PlayerActionLabels[i]), false, command, canSubmit);
            }
            g.DrawString(s.RosterStatus, small, Brush(Muted), new RectangleF(x, y + 546, width, 48));
        }

        void ScrollRosterBio(float pixels)
        {
            rosterBioScroll = Math.Max(0, Math.Min(rosterBioMax, rosterBioScroll + pixels));
            Dirty = true;
        }

        void DrawRosterBio(Graphics g, Font font, RectangleF box, string bio)
        {
            rosterBioScreen = Screen(box);
            FillRound(g, box, 8, Bg, Border);
            var text = new RectangleF(box.X + 12, box.Y + 8, box.Width - 58, box.Height - 16);
            float height = (float)Math.Ceiling(g.MeasureString(bio, font, (int)text.Width).Height);
            rosterBioMax = Math.Max(0, height - text.Height);
            rosterBioScroll = Math.Min(rosterBioScroll, rosterBioMax);
            GraphicsState clip = g.Save();
            g.SetClip(text, CombineMode.Intersect);
            g.DrawString(bio, font, Brush(Text), new RectangleF(text.X, text.Y - rosterBioScroll, text.Width, height + font.Height));
            g.Restore(clip);
            if (rosterBioMax <= 0) return;
            var track = new RectangleF(box.Right - 22, box.Y + 36, 5, box.Height - 72);
            float thumb = Math.Max(12, track.Height * text.Height / height);
            FillRound(g, track, 2, Off, Off);
            FillRound(g, new RectangleF(track.X, track.Y + (track.Height - thumb) * rosterBioScroll / rosterBioMax,
                track.Width, thumb), 2, Accent, Accent);
            Button(g, font, new RectangleF(box.Right - 36, box.Y + 4, 32, 30), "▴", false, "roster:bio-up", rosterBioScroll > 0);
            Button(g, font, new RectangleF(box.Right - 36, box.Bottom - 34, 32, 30), "▾", false, "roster:bio-down", rosterBioScroll < rosterBioMax);
        }

        string ConfirmLabel(string command, string label)
        {
            return rosterConfirmation.IsPending(command) ? "Click again to confirm" : label;
        }

        const int VrcIdleSteps = (Config.MaxVrcIdleSeconds - Config.MinVrcIdleSeconds) / Config.VrcIdleStepSeconds;
        const int SleepResolutionSteps = Config.MaxSleepResolution - Config.MinSleepResolution;

        void RenderVrcAutomation(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            RectangleF left = LeftCard, right = RightCard;
            FillRound(g, left, 18, Card, Border);
            FillRound(g, right, 18, Card, Border);
            float x = left.X + 24, y = left.Y + 20, width = left.Width - 48;
            g.DrawString("SLEEP DETECTION", section, Brush(Text), x, y);
            y = SwitchRow(g, body, left, y + 48, "Sleep mode now", s.Sleeping,
                s.SleepGameRunning ? "dash:vrc:sleepmanual:" + (s.Sleeping ? "off" : "on") : null, 51);
            y = SwitchRow(g, body, left, y, "Detect sleep", s.SleepEnabled, "dash:vrc:sleep", 51);
            int idle = SliderValue("vrcidle", (s.IdleSeconds - Config.MinVrcIdleSeconds) / Config.VrcIdleStepSeconds);
            int wake = SliderValue("vrcwake", s.WakeSeconds - 5);
            int idleSeconds = Config.MinVrcIdleSeconds + idle * Config.VrcIdleStepSeconds;
            string idleLabel = idleSeconds < 60 ? idleSeconds + " sec" :
                (idleSeconds / 60) + " min" + (idleSeconds % 60 == 0 ? "" : " " + (idleSeconds % 60) + " sec");
            g.DrawString("Show silent prompt after " + idleLabel, small, Brush(Text), x, y);
            DrawHeightRail(g, new RectangleF(x, y + 26, width, 35), "vrcidle", idle / (float)VrcIdleSteps, true, 0);
            y += 76;
            g.DrawString("Wake after " + (wake + 5) + " sec of movement", small, Brush(Text), x, y);
            DrawHeightRail(g, new RectangleF(x, y + 26, width, 35), "vrcwake", wake / 115f, true, 0);
            y = SwitchRow(g, body, left, y + 76, "Change VRChat status", s.SleepStatusEnabled, "dash:vrc:sleepstatus", 52);
            Button(g, pill, new RectangleF(x, y + 4, width, 42), VrcSleepMonitor.StatusNames[s.SleepColor], false, "dash:vrc:automation:color");
            DrawTextField(g, small, new RectangleF(x, y + 56, width, 44), "text:sleepstatus", "Sleep status message", s.SleepText,
                VrcSleepMonitor.StatusMessageLimit, null, value =>
                {
                    if (value != s.SleepText) lock (Actions)
                        Actions.Enqueue("dash:vrc:automation:text:" + Uri.EscapeDataString(value));
                });
            y = SwitchRow(g, body, left, y + 116, "Mute microphone while asleep", s.SleepMute, "dash:vrc:sleepmute", 54);
            g.DrawString(s.VrcAutomationStatus, small, Brush(Muted), new RectangleF(x, y + 8, width, 48));

            x = right.X + 24; y = right.Y + 20; width = right.Width - 48;
            g.DrawString("EXIT AVATAR", section, Brush(Text), x, y);
            y = SwitchRow(g, body, right, y + 48, "Switch avatar on exit", s.AutoAvatar, "dash:vrc:exitavatar", 51);
            DrawTextField(g, small, new RectangleF(x, y + 4, width, 45), "exit-avatar", "Avatar ID", s.ExitAvatar, 42, null,
                value => { if (value != s.ExitAvatar) lock (Actions) Actions.Enqueue("dash:vrc:automation:avatar:" + Uri.EscapeDataString(value)); });
            Button(g, pill, new RectangleF(x, y + 67, width, 42), "USE CURRENT AVATAR", false, "dash:vrc:automation:current");
            g.DrawString(s.ExitAvatarStatus.Length == 0 ? "VRChat sign-in is required for status and avatar changes." : s.ExitAvatarStatus,
                small, Brush(Muted), new RectangleF(x, y + 117, width, 48));
            y += 185;
            g.DrawString("STEAMVR SLEEP RESOLUTION", section, Brush(Text), x, y);
            g.DrawString("Current · " + s.VrResolution.Label, small, Brush(Muted), x, y + 37);
            y = SwitchRow(g, body, right, y + 69, "Change resolution while asleep", s.SleepChangeResolution, "dash:vrc:sleepresolution", 54);
            int resolution = SliderValue("vrcresolution", s.SleepResolution - Config.MinSleepResolution);
            int percent = Config.MinSleepResolution + resolution;
            g.DrawString("Sleep resolution", small, Brush(Text), x, y + 4);
            DrawNumberField(g, small, new RectangleF(x + width - 116, y - 4, 116, 32), "vrc:sleepresolution", percent, percent + "%");
            DrawHeightRail(g, new RectangleF(x, y + 30, width, 35), "vrcresolution", resolution / (float)SleepResolutionSteps, true, 0);
            g.DrawString(s.SleepResolutionStatus.Length == 0 ? "Restores your previous resolution on wake." : s.SleepResolutionStatus,
                small, Brush(Muted), new RectangleF(x, y + 70, width, 48));
            Button(g, pill, new RectangleF(x, right.Bottom - 59, width, 42), "BACK TO VRCHAT", false, "menu:close");
        }

        void RenderOptions(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            RectangleF left = LeftCard;
            FillRound(g, left, 18, Card, Border);
            float y = left.Y + 18;
            g.DrawString("APP", section, Brush(Muted), left.X + 24, y); y += 44;
            y = SwitchRow(g, body, left, y, "Start with SteamVR", s.AutoLaunch, "autolaunch", 46);
            y = SwitchRow(g, body, left, y, "Close with SteamVR", s.CloseWithSteamVr, "dash:opt:closewithsteamvr", 46);
            y = SwitchRow(g, body, left, y, "Automatic updates", s.CheckUpdates, "dash:opt:updates", 46);
            y = SwitchRow(g, body, left, y, "Desktop administrator mode", s.DesktopAdmin, "dash:opt:desktopadmin", 46);
            g.DrawString("Restart OSC Stats to apply", small, Brush(Muted), left.X + 24, y);
            y += 30;
            Button(g, pill, new RectangleF(left.X + 24, y, left.Width - 48, 48), "CHECK FOR UPDATES NOW", false, "dash:opt:checknow");
            y += 54;
            g.DrawString(s.UpdateStatus, small, Brush(Muted), new RectangleF(left.X + 24, y, left.Width - 48, 30)); y += 36;
            float actionWidth = (left.Width - 48 - 12) / 2;
            Button(g, pill, new RectangleF(left.X + 24, y, actionWidth, 48), "STEAMVR KEYBINDS", false, "bindings");
            Button(g, pill, new RectangleF(left.Right - 24 - actionWidth, y, actionWidth, 48), "OPEN LOGS FOLDER", false, "dash:opt:openlogs");
            y += 60;
            g.DrawString("TRACKING DRIVERS", small, Brush(Muted), left.X + 24, y); y += 32;
            bool driversIdle = s.InstallingDriver == Engine.DriverInstall.None;
            string calibration = s.InstallingDriver == Engine.DriverInstall.Calibration ? "INSTALLING CALIBRATION DRIVER…" :
                !s.CalibrationDriverInstalled ? "INSTALL CALIBRATION DRIVER" : s.CalibrationDriverOutdated ? "UPDATE CALIBRATION DRIVER" : "REPAIR CALIBRATION DRIVER";
            Button(g, pill, new RectangleF(left.X + 24, y, left.Width - 48, 48), calibration, false, "tracking:space:install", driversIdle);
            y += 54;
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(s.DriverInstallStatus, small, Brush(Muted), new RectangleF(left.X + 24, y, left.Width - 48, 46), wrap);
            g.DrawString("OSC Stats " + s.Version, small, Brush(Text), left.X + 24, left.Bottom - 32);

            RectangleF right = RightCard;
            FillRound(g, right, 18, Card, Border);
            float ry = right.Y + 18;
            g.DrawString("APPEARANCE", section, Brush(Muted), right.X + 24, ry); ry += 44;
            ry = SwitchRow(g, body, right, ry, "Light mode", s.LightTheme, s.LightTheme ? "dash:opt:theme:dark" : "dash:opt:theme:light");
            const int wheelSize = 180;   // smaller so app maintenance and resource usage fit on the card
            RectangleF wheel = new RectangleF(right.X + (right.Width - wheelSize) / 2, ry, wheelSize, wheelSize);
            string accent = DrawColorWheel(g, wheel, s.ColAccent, "dash:opt:accent:", Accent);
            ry += wheelSize + 8;
            // the hex code is a text field: type #RRGGBB (or RGB) and press Enter
            DrawTextField(g, pill, new RectangleF(right.X + (right.Width - 170) / 2, ry - 2, 170, 34), "text:accent-hex", "#RRGGBB",
                accent.ToUpperInvariant(), 7, null, typed =>
                {
                    string hex = NormalizeHex(typed);
                    if (hex != null) lock (Actions) Actions.Enqueue("dash:opt:accent:" + hex);
                });
            ry += 36;
            Button(g, pill, new RectangleF(right.X + 24, ry, right.Width - 48, 44), "RESET COLORS", false, "dash:opt:colors:reset");
            ry += 58;
            g.DrawString("APP MAINTENANCE", small, Brush(Muted), right.X + 24, ry);
            ry += 26;
            float width = (right.Width - 48 - 24) / 3;
            Button(g, pill, new RectangleF(right.X + 24, ry, width, 44), "REINSTALL", false, "maintenance:Reinstall");
            Button(g, pill, new RectangleF(right.X + 36 + width, ry, width, 44), "REPAIR", false, "maintenance:Repair");
            Button(g, pill, new RectangleF(right.X + 48 + width * 2, ry, width, 44), "UNINSTALL", false, "maintenance:Uninstall");
            ry += 58;
            g.DrawString("RESOURCE USAGE", small, Brush(Muted), right.X + 24, ry + 12);
            int preset = DesktopResourceBudgets.PresetIndex(s.DesktopBudgets);
            RectangleF presetField = new RectangleF(right.X + 220, ry, right.Width - 244, 44);
            Button(g, pill, presetField, (preset < 0 ? "CUSTOM" : DesktopResourceBudgets.PresetNames[preset].ToUpperInvariant()) + " ▾", false, "menu:resourcepreset");
            ry += 50;
            using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(preset < 0 ? "Budgets set by hand in Overlay rendering" : "Max · " + DesktopResourceBudgets.PresetLimits(preset),
                    small, Brush(Muted), new RectangleF(right.X + 24, ry, right.Width - 48, 26), one);
            if (openMenu == "resourcepreset")
                RenderOverlayChoices(g, small, new RectangleF(right.X + 24, presetField.Y, right.Width - 48, presetField.Height),
                    DesktopResourceBudgets.PresetLabels(), preset, "dash:render:preset:");
        }

        void RenderStreaming(Graphics g, DashState s, Font section, Font body, Font small, Font pill)
        {
            sliderRects.Clear();
            if (s.StreamAttach != streamSliderAttach)
            {
                streamSliderAttach = s.StreamAttach;
                foreach (string axis in StreamAxes) sliderOverride.Remove("stream:" + axis);
            }
            RectangleF left = LeftCard, right = RightCard;
            FillRound(g, left, 18, Card, Border);
            FillRound(g, right, 18, Card, Border);
            float y = left.Y + 18;
            g.DrawString("TWITCH CHAT", section, Brush(Muted), left.X + 24, y);
            y += 32;
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                g.DrawString(s.Twitch.Status, small, Brush(Text), new RectangleF(left.X + 24, y, left.Width - 48, 45), wrap);
            y += 46;
            string auth = s.Twitch.SigningIn ? "CANCEL SIGN-IN" : s.Twitch.Login.Length > 0 ? "SIGN OUT OF TWITCH" : "SIGN IN TO TWITCH";
            float authWidth = s.StreamRedeemAuthorization ? (left.Width - 60) / 2 : left.Width - 48;
            Button(g, pill, new RectangleF(left.X + 24, y, authWidth, 40), auth, true, "dash:stream:auth");
            if (s.StreamRedeemAuthorization)
                Button(g, pill, new RectangleF(left.X + 36 + authWidth, y, authWidth, 40), "AUTHORIZE TWITCH", false, "dash:stream:redeemauth");
            y += 44;
            y = SwitchRow(g, body, left, y, "Show Twitch chat overlay", s.StreamOverlay, "dash:stream:overlay", 45);
            float leftX = left.X + 24, width = left.Width - 48;
            DrawTextField(g, small, new RectangleF(leftX, y, width, 39), "text:channel", "Twitch channel", s.StreamChannel, 26,
                null, value =>
                {
                    if (value != s.StreamChannel)
                        lock (Actions) Actions.Enqueue("dash:stream:text:channel:" + Uri.EscapeDataString(value));
                });
            y += 46;
            DrawTextField(g, small, new RectangleF(leftX, y, width, 39), "text:chat", "Search Twitch chat", streamQuery, 100, value => streamQuery = value);
            y += 46;
            RectangleF modButton = new RectangleF(leftX, y, 164, 42);
            float toolWidth = (width - modButton.Width - 24) / 3;
            Button(g, pill, modButton, "MODERATION ▾", false, "menu:moderation");
            Button(g, pill, new RectangleF(modButton.Right + 8, y, toolWidth, 42), "MOD USERS", false, "menu:grantmod");
            Button(g, pill, new RectangleF(modButton.Right + 16 + toolWidth, y, toolWidth, 42), "ALERTS", false, "menu:streamalerts");
            Button(g, pill, new RectangleF(modButton.Right + 24 + 2 * toolWidth, y, toolWidth, 42), "TESTS", false, "menu:streamtests");
            y += 48;
            if (s.StreamModerationStatus.Length > 0)
            {
                g.DrawString(s.StreamModerationStatus, small, Brush(Muted), new RectangleF(leftX, y, width, 42));
                y += 42;
            }
            TwitchChatEntry[] chat = Array.FindAll(s.Twitch.Entries, line => line.Matches(streamQuery));
            messageModerationTargets.Clear();
            FillRound(g, new RectangleF(leftX, y, width, left.Bottom - y - 10), 10, TwitchChatPaint.Panel, Border);
            for (int i = Math.Max(0, chat.Length - (int)((left.Bottom - y - 12) / 43)); i < chat.Length; i++, y += 43)
            {
                var entry = chat[i];
                var row = new RectangleF(leftX + 3, y + 2, width - 6, 40);
                TwitchChatter target = entry.MessageId.Length == 0 ? null : Array.Find(s.Twitch.Chatters, chatter => chatter.Id == entry.User);
                if (target != null)
                {
                    messageModerationTargets[entry.MessageId] = target;
                    AddHit(row, "modmsg:" + entry.MessageId);
                    if (Hover(row)) FillRound(g, row, 6, Theme.Mix(TwitchChatPaint.Panel, Color.White, 0.13), Border);
                }
                TwitchChatPaint.Draw(g, row, entry, small);
            }
            if (chat.Length == 0 && streamQuery.Trim().Length != 0) g.DrawString("No matching messages.", small, Brush(Muted), leftX, y);

            y = right.Y + 18;
            g.DrawString("CHAT OVERLAY", section, Brush(Muted), right.X + 24, y);
            using (var fontLabel = new StringFormat { Alignment = StringAlignment.Far, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter })
                g.DrawString(s.StreamFont, small, Brush(Muted), new RectangleF(right.X + 230, y + 2, right.Width - 254, 28), fontLabel);
            y += 43;
            float attachWidth = (right.Width - 64) / 3;
            string[] targets = { "hmd", "leftHand", "rightHand" };
            string[] targetLabels = { "HEADSET", "LEFT HAND", "RIGHT HAND" };
            for (int i = 0; i < targets.Length; i++)
                Chip(g, pill, new RectangleF(right.X + 24 + i * (attachWidth + 8), y, attachWidth, 39),
                    targetLabels[i], s.StreamAttach == targets[i], "dash:stream:attach:" + targets[i]);
            y += 49;
            Config.Placement p = s.StreamPlacement;
            int[] values = { (int)Math.Round((p.X + 1) * 100), (int)Math.Round((p.Y + 1) * 100), (int)Math.Round((p.Z + 1) * 100),
                (int)Math.Round(p.Pitch + 180), (int)Math.Round(p.Yaw + 180), (int)Math.Round(p.Roll + 180),
                (int)Math.Round(p.Width * 100) - 3, s.StreamFontSize - 16, (int)Math.Round(s.StreamHeight * 100) - 10 };
            string[] labels = { "X · Side", "Y · Position", "Z · Distance", "Pitch", "Yaw", "Roll", "Width", "Font size", "Height" };
            for (int i = 0; i < labels.Length; i++, y += 49)
            {
                string key = "stream:" + StreamAxes[i];
                int steps = StreamSteps(i);
                int value = Math.Max(0, Math.Min(steps, SliderValue(key, values[i])));
                double number = i < 3 ? value / 100.0 - 1 : i < 6 ? value - 180 : i == 6 ? (value + 3) / 100.0 :
                    i == 7 ? value + 16 : (value + 10) / 100.0;
                string display = i < 3 || i == 6 || i == 8 ? number.ToString("0.00") + " m" : i < 6 ? number + "°" : number + " px";
                g.DrawString(labels[i], small, Brush(Text), right.X + 24, y);
                DrawNumberField(g, pill, new RectangleF(right.Right - 126, y - 5, 102, 28), key, number, display);
                RectangleF hit = new RectangleF(right.X + 24, y + 23, right.Width - 48, 25);
                RectangleF rail = new RectangleF(hit.X + 11, hit.Y + 10, hit.Width - 22, 9);
                FillRound(g, rail, 4.5f, Off, Off);
                float end = rail.X + rail.Width * value / steps;
                if (value > 0) FillRound(g, new RectangleF(rail.X, rail.Y, Math.Max(9, end - rail.X), rail.Height), 4.5f, Accent, Accent);
                using (var knob = new SolidBrush(Text)) g.FillEllipse(knob, end - 10, hit.Y + 4, 20, 20);
                sliderRects[key] = rail;
                AddHit(hit, "slider:" + key);
            }
            Stepper(g, small, pill, new RectangleF(right.X + 24, y + 8, right.Width - 48, 46), "BACKGROUND OPACITY",
                s.StreamBackgroundOpacity, s.StreamBackgroundOpacity + "%", "dash:stream:background:-5", "dash:stream:background:5");
            if (openMenu == "moderation") RenderModeration(g, s, new RectangleF(modButton.X, modButton.Y, width, modButton.Height), small, pill);
            if (openMenu == "grantmod") RenderGrantModerator(g, s, section, small, pill);
            if (openMenu == "streamalerts") RenderStreamAlerts(g, s, section, body, pill);
            if (openMenu == "streamtests") RenderStreamTests(g, section, small, pill);
            if (moderationTarget != null) RenderModerationPopup(g, s, section, small, pill);
        }

        void RenderStreamTests(Graphics g, Font title, Font small, Font pill)
        {
            var screen = new RectangleF(0, -ContentY, W, H);
            using (var shade = new SolidBrush(Color.FromArgb(135, Color.Black))) g.FillRectangle(shade, screen);
            AddHitTop(screen, "menu:close");
            var popup = new RectangleF(348, 151, 584, 516);
            FillRound(g, popup, 14, Card, Accent);
            AddHitTop(popup, "streamtests:inside");
            g.DrawString("TWITCH TESTS", title, Brush(Text), popup.X + 24, popup.Y + 18);
            for (int i = 0; i < TwitchStreaming.Tests.Length; i++)
            {
                var test = TwitchStreaming.Tests[i];
                float y = popup.Y + 57 + 44 * i;
                g.DrawString(test.Label, small, Brush(Text), popup.X + 24, y + 8);
                MenuButton(g, pill, new RectangleF(popup.Right - 280, y, 124, 36), "TEST CHAT", "dash:stream:test:chat:" + i);
                if (test.PopupTitle.Length > 0)
                    MenuButton(g, pill, new RectangleF(popup.Right - 146, y, 122, 36), "TEST POPUP", "dash:stream:test:popup:" + i);
            }
            MenuButton(g, pill, new RectangleF(popup.Right - 146, popup.Bottom - 49, 122, 36), "DONE", "menu:close");
        }

        void RenderStreamAlerts(Graphics g, DashState s, Font title, Font body, Font pill)
        {
            var screen = new RectangleF(0, -ContentY, W, H);
            using (var shade = new SolidBrush(Color.FromArgb(135, Color.Black))) g.FillRectangle(shade, screen);
            AddHitTop(screen, "menu:close");
            var popup = new RectangleF(374, 224, 532, 333);
            FillRound(g, popup, 14, Card, Accent);
            AddHitTop(popup, "streamalerts:inside");
            g.DrawString("TWITCH NOTIFICATION POPUPS", title, Brush(Text), popup.X + 24, popup.Y + 18);
            for (int i = 0; i < TwitchStreaming.AlertKeys.Length; i++)
            {
                var row = new RectangleF(popup.X + 18, popup.Y + 58 + 51 * i, popup.Width - 36, 45);
                g.DrawString(TwitchStreaming.AlertLabels[i], body, Brush(Text), row.X + 8, row.Y + 8);
                DrawSwitch(g, new RectangleF(row.Right - 78, row.Y + 4, 72, 36),
                    (s.StreamAlertPopups & (TwitchActivity)(1 << i)) != 0);
                AddHitTop(row, "dash:stream:alert:" + TwitchStreaming.AlertKeys[i]);
            }
            MenuButton(g, pill, new RectangleF(popup.Right - 152, popup.Bottom - 58, 128, 42), "DONE", "menu:close");
        }

        void RenderGrantModerator(Graphics g, DashState s, Font title, Font small, Font pill)
        {
            var screen = new RectangleF(0, -ContentY, W, H);
            using (var shadow = new SolidBrush(Color.FromArgb(135, Color.Black))) g.FillRectangle(shadow, screen);
            AddHitTop(screen, "menu:close");
            var popup = new RectangleF(374, 270, 532, 230);
            FillRound(g, popup, 14, Card, Accent);
            AddHitTop(popup, "grantmod:inside");
            float x = popup.X + 18;
            g.DrawString("MOD USERS", title, Brush(Text), x, popup.Y + 16);
            if (s.StreamRoleAccess == TwitchRoleAccess.Ready && grantChannel.Length == 0) grantChannel = s.Twitch.Channel;
            if (s.StreamRoleAccess == TwitchRoleAccess.Ready && grantChannel == s.Twitch.Channel && grantChannel.Length > 0)
            {
                g.DrawString("Add a moderator to #" + grantChannel, small, Brush(Muted), x, popup.Y + 53);
                DrawTextField(g, small, new RectangleF(x, popup.Y + 84, popup.Width - 36, 40), "text:grantmod", "Twitch username",
                    grantUsername, 26, value => { grantUsername = value; grantError = ""; }, top: true);
                g.DrawString(grantError, small, Brush(Danger), x, popup.Y + 132);
                MenuButton(g, pill, new RectangleF(x, popup.Bottom - 60, 245, 42), "ADD MODERATOR", "grantmod:add");
            }
            else
            {
                bool authorize = s.StreamRoleAccess == TwitchRoleAccess.Authorize;
                string hint = authorize ? TwitchStreaming.RoleAuthorizeHint : TwitchStreaming.RoleConnectHint;
                g.DrawString(hint, small, Brush(Muted), new RectangleF(x, popup.Y + 63, popup.Width - 36, 80));
                if (authorize) MenuButton(g, pill, new RectangleF(x, popup.Bottom - 60, 245, 42), "AUTHORIZE TWITCH", "grantmod:authorize");
            }
            MenuButton(g, pill, new RectangleF(popup.Right - 172, popup.Bottom - 60, 154, 42), "CLOSE", "menu:close");
        }

        void RenderModeration(Graphics g, DashState s, RectangleF button, Font small, Font pill)
        {
            const float rowH = 37, searchH = 47;
            moderationChoices = Array.FindAll(s.Twitch.Chatters, chatter => chatter.Matches(moderationQuery));
            Array.Sort(moderationChoices, (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
            int count = moderationChoices.Length;
            menuOffset = Math.Max(0, Math.Min(menuOffset, count - MenuPageSize));
            int visible = Math.Min(MenuPageSize, count - menuOffset);
            float height = searchH + Math.Max(rowH + 12, visible * rowH + 12 + (count > MenuPageSize ? 50 : 0));
            RectangleF list = new RectangleF(button.X, Math.Min(button.Bottom + 5, LeftCard.Bottom - height), button.Width, height);
            AddHitTop(new RectangleF(0, -ContentY, W, H), "menu:close");
            FillRound(g, list, 12, Card, Accent);
            DrawTextField(g, small, new RectangleF(list.X + 8, list.Y + 7, list.Width - 16, 38), "text:mod", "Search Twitch chatters",
                moderationQuery, 80, value => { moderationQuery = value; menuOffset = 0; }, top: true);
            if (count == 0) g.DrawString(s.Twitch.Chatters.Length == 0 ? "No recent chatters." : "No matching chatters.", small, Brush(Muted), list.X + 16, list.Y + searchH + 9);
            for (int i = 0; i < visible; i++)
            {
                TwitchChatter chatter = moderationChoices[menuOffset + i];
                RectangleF row = new RectangleF(list.X + 8, list.Y + searchH + 6 + i * rowH, list.Width - 16, rowH - 3);
                MenuButton(g, small, row, chatter.Name, "moduser:" + chatter.Id);
            }
            if (count > MenuPageSize) RenderMenuPages(g, small, pill, list, visible, count);
        }

        readonly Dictionary<string, TwitchChatter> messageModerationTargets = new Dictionary<string, TwitchChatter>(StringComparer.Ordinal);
        string moderationMessageId = "";

        void OpenMessageModeration(string id)
        {
            TwitchChatter target;
            if (messageModerationTargets.TryGetValue(id, out target)) SelectModerationTarget(target, id);
        }

        void OpenModeration(string id)
        {
            TwitchChatter target = Array.Find(moderationChoices, chatter => chatter.Id == id);
            if (target != null) SelectModerationTarget(target, "");
        }

        void SelectModerationTarget(TwitchChatter target, string messageId)
        {
            moderationTarget = target;
            moderationMessageId = messageId;
            openMenu = null;
            timeoutText = TwitchStreaming.DefaultTimeout;
            moderationError = "";
        }

        void SendModeration(bool ban)
        {
            if (moderationTarget == null) return;
            int seconds = 0;
            if (!ban && !TwitchStreaming.TryTimeout(timeoutText, out seconds))
            { moderationError = "Enter 1–1,209,600 seconds."; return; }
            SendUserModeration(seconds);
        }

        void SendUserModeration(int seconds)
        {
            if (moderationTarget == null) return;
            lock (Actions) Actions.Enqueue("dash:stream:moderate:" + moderationTarget.ChannelId + ":" + moderationTarget.Id + ":" + seconds);
            moderationTarget = null;
        }

        void RenderModerationPopup(Graphics g, DashState s, Font title, Font small, Font pill)
        {
            if (Array.Find(s.Twitch.Chatters, chatter => chatter.Id == moderationTarget.Id && chatter.ChannelId == moderationTarget.ChannelId) == null)
            { BlurText(); moderationTarget = null; return; }
            var screen = new RectangleF(0, -ContentY, W, H);
            using (var shadow = new SolidBrush(Color.FromArgb(135, Color.Black))) g.FillRectangle(shadow, screen);
            AddHitTop(screen, "mod:close");
            var popup = new RectangleF(374, 237, 532, 294);
            FillRound(g, popup, 14, Card, Accent);
            AddHitTop(popup, "mod:inside");
            g.DrawString(moderationTarget.Name + " · #" + s.Twitch.Channel, title, Brush(Text), popup.X + 18, popup.Y + 16);
            g.DrawString("Timeout in seconds", small, Brush(Muted), popup.X + 18, popup.Y + 56);
            DrawTextField(g, small, new RectangleF(popup.X + 18, popup.Y + 83, popup.Width - 36, 40), "text:timeout", "Seconds", timeoutText,
                7, value => timeoutText = value, top: true);
            g.DrawString(moderationError, small, Brush(Danger), popup.X + 18, popup.Y + 133);
            MenuButton(g, pill, new RectangleF(popup.X + 18, popup.Y + 181, 140, 44), "TIMEOUT", "mod:timeout");
            MenuButton(g, pill, new RectangleF(popup.X + 170, popup.Y + 181, 140, 44), "BAN", "mod:ban");
            MenuButton(g, pill, new RectangleF(popup.X + 322, popup.Y + 181, 192, 44), "UNTIMEOUT / UNBAN", "mod:untimeout");
            if (moderationMessageId.Length > 0 && Array.Exists(s.Twitch.Entries, line => line.MessageId == moderationMessageId))
                MenuButton(g, pill, new RectangleF(popup.X + 18, popup.Y + 235, 200, 44), "DELETE MESSAGE", "mod:delete");
            MenuButton(g, pill, new RectangleF(popup.Right - 168, popup.Y + 235, 150, 44), "CANCEL", "mod:close");
        }

        void MenuButton(Graphics g, Font font, RectangleF bounds, string label, string action)
        {
            FillRound(g, bounds, 8, Hover(bounds) ? AccentDim : CardHover, Border);
            Center(g, label, font, action == "mod:ban" ? Danger : Text, bounds);
            AddHitTop(bounds, action);
        }

        // ---- building blocks
        float SwitchRow(Graphics g, Font body, RectangleF card, float y, string label, bool on, string action, float h = 62)
        {
            RectangleF row = new RectangleF(card.X + 12, y, card.Width - 24, h);
            if (Hover(row)) FillRound(g, row, 10, CardHover, CardHover);
            g.DrawString(label, body, Brush(Text), row.X + 12, row.Y + (h - body.Height) / 2);
            DrawSwitch(g, new RectangleF(row.Right - 86, row.Y + (h - 36) / 2, 72, 36), on);
            if (action != null) AddHit(row, action);
            return y + h + 6;
        }

        void Button(Graphics g, Font f, RectangleF r, string text, bool primary, string action, bool enabled = true)
        {
            bool hov = enabled && Hover(r);
            FillRound(g, r, 12, primary ? Accent : (hov ? CardHover : Bg), primary ? Accent : (hov ? Accent : Border));
            Center(g, text, f, !enabled ? Muted : primary ? Bg : Text, r);
            if (enabled) AddHit(r, action);
        }

        void Chip(Graphics g, Font f, RectangleF r, string text, bool on, string action, bool enabled = true)
        {
            FillRound(g, r, 10, on ? AccentDim : (enabled && Hover(r) ? CardHover : Bg), on ? Accent : Border);
            Center(g, text, f, on ? Accent : Muted, r);
            if (enabled) AddHit(r, action);
        }

        // "LABEL  [-]  value  [+]"
        void Stepper(Graphics g, Font small, Font pill, RectangleF r, string label, double number, string value, string minus, string plus, bool enabled = true)
        {
            FillRound(g, r, 12, Bg, Border);
            g.DrawString(label, small, Brush(Muted), r.X + 12, r.Y + (r.Height - small.Height) / 2);
            RectangleF p = new RectangleF(r.Right - 44, r.Y + 4, 40, r.Height - 8), m = new RectangleF(p.X - 124, p.Y, 40, p.Height);
            Button(g, pill, m, "−", false, minus, enabled);
            Button(g, pill, p, "+", false, plus, enabled);
            RectangleF field = new RectangleF(m.Right + 4, m.Y, p.X - m.Right - 8, m.Height);
            if (enabled) DrawNumberField(g, small, field, minus.Substring(5, minus.LastIndexOf(':') - 5), number, value);
            else Center(g, value, small, Muted, field);
        }

        RectangleF DeviceDropdown(Graphics g, Font small, Font pill, RectangleF card, float y, string label, string device, string menu)
        {
            g.DrawString(label, small, Brush(Muted), card.X + 24, y);
            RectangleF field = new RectangleF(card.X + 24, y + 22, card.Width - 48, 40);
            bool open = openMenu == menu;
            FillRound(g, field, 10, open || Hover(field) ? CardHover : Bg, open ? Accent : Border);
            using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
                g.DrawString(device.Length > 0 ? device : "Select a device", small, Brush(device.Length > 0 ? Text : Muted),
                    new RectangleF(field.X + 12, field.Y, field.Width - 56, field.Height), one);
            Center(g, open ? "▴" : "▾", pill, open ? Accent : Muted, new RectangleF(field.Right - 40, field.Y, 36, field.Height));
            AddHit(field, "menu:" + menu);
            return field;
        }

        void RenderMenuPages(Graphics g, Font small, Font pill, RectangleF list, int visible, int count)
        {
            float fy = list.Bottom - 46;
            RectangleF prev = new RectangleF(list.X + 8, fy, 120, 38);
            RectangleF next = new RectangleF(list.Right - 128, fy, 120, 38);
            if (menuOffset > 0) { FillRound(g, prev, 8, CardHover, Border); Center(g, "‹ PREV", pill, Text, prev); AddHitTop(prev, "menupage:prev"); }
            if (menuOffset + visible < count) { FillRound(g, next, 8, CardHover, Border); Center(g, "NEXT ›", pill, Text, next); AddHitTop(next, "menupage:next"); }
            Center(g, (menuOffset + 1) + "–" + (menuOffset + visible) + " / " + count, small, Muted, new RectangleF(prev.Right, fy, next.X - prev.Right, 38));
        }

        void DrawSwitch(Graphics g, RectangleF r, bool on)
        {
            FillRound(g, r, r.Height / 2, on ? Accent : Off, on ? Accent : Off);
            float k = r.Height - 10;
            using (SolidBrush b = new SolidBrush(on ? Bg : Text))
                g.FillEllipse(b, on ? r.Right - k - 5 : r.X + 5, r.Y + 5, k, k);
        }

        // "#1a2b3c", "1A2B3C" or "#abc" -> "#1A2B3C"; null if it isn't a color
        static string NormalizeHex(string text)
        {
            string h = (text ?? "").Trim().TrimStart('#');
            if (h.Length == 3) h = new string(new[] { h[0], h[0], h[1], h[1], h[2], h[2] });
            if (h.Length != 6) return null;
            foreach (char c in h) if (!Uri.IsHexDigit(c)) return null;
            return "#" + h.ToUpperInvariant();
        }

        string DrawColorWheel(Graphics g, RectangleF wheel, string saved, string action, Color fallback)
        {
            if (wheelAction != action || (!dragColorWheel && wheelHex != null &&
                (string.Equals(saved, wheelHex, StringComparison.OrdinalIgnoreCase) || (DateTime.Now - wheelSentAt).TotalSeconds > 1)))
                wheelHex = null;
            wheelAction = action;
            if (colorWheel == null) colorWheel = MakeColorWheel(300);
            g.DrawImage(colorWheel, wheel);
            colorWheelScreen = Screen(wheel);
            AddHit(wheel, "colorwheel");

            string hex = wheelHex ?? saved;
            if (!string.IsNullOrEmpty(hex))
            {
                double hue, saturation, value;
                ToHsv(Theme.FromHex(hex, fallback), out hue, out saturation, out value);
                double angle = hue * Math.PI / 180;
                double distance = saturation * wheel.Width / 2;
                float x = wheel.X + wheel.Width / 2 + (float)(Math.Cos(angle) * distance);
                float y = wheel.Y + wheel.Height / 2 + (float)(Math.Sin(angle) * distance);
                float size = wheel.Width >= 200 ? 24 : 18;
                using (Pen dark = new Pen(Color.FromArgb(220, 0, 0, 0), 6))
                    g.DrawEllipse(dark, x - size / 2, y - size / 2, size, size);
                using (Pen light = new Pen(Color.White, 3))
                    g.DrawEllipse(light, x - size / 2, y - size / 2, size, size);
            }
            return hex ?? "";
        }

        void DrawKeyBrightness(Graphics g, RectangleF strip, Color keyColor)
        {
            double hue, saturation, value;
            ToHsv(keyColor, out hue, out saturation, out value);
            if (value > 0 && !dragColorWheel)
            {
                keyboardHue = hue;
                keyboardSaturation = saturation;
            }
            using (var gradient = new LinearGradientBrush(strip, FromHsv(keyboardHue, keyboardSaturation, 1), Color.Black, 90f))
                g.FillRectangle(gradient, strip);
            using (var edge = new Pen(Border, 1)) g.DrawRectangle(edge, strip.X, strip.Y, strip.Width, strip.Height);
            float y = strip.Y + (float)(1 - value) * strip.Height;
            using (var dark = new Pen(Color.Black, 5)) g.DrawLine(dark, strip.Left - 3, y, strip.Right + 3, y);
            using (var light = new Pen(Color.White, 2)) g.DrawLine(light, strip.Left - 3, y, strip.Right + 3, y);
            brightnessScreen = Screen(strip);
            AddHit(strip, "keybrightness");
        }

        internal static Bitmap MakeColorWheel(int size)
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

        internal static Color FromHsv(double h, double s, double v)
        {
            double c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c, r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; } else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; } else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
            return Color.FromArgb(255, (int)Math.Round((r + m) * 255), (int)Math.Round((g + m) * 255), (int)Math.Round((b + m) * 255));
        }

        internal static void ToHsv(Color c, out double h, out double s, out double v)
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
