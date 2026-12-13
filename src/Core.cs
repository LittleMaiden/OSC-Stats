// Config, OSC chatbox sender and template formatter for OSC Stats (C# 5).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace OscStats
{
    // Discord popups come from: nothing (default), Vencord / Vesktop's XSOverlay add-on, or the normal Discord app.
    internal static class PopupSources
    {
        internal static readonly string[] Keys = { "none", "vesktop", "app" };
        internal static readonly string[] Names = { "None", "Vencord / Vesktop", "Discord app" };
        internal static int Index(string key) { int i = Array.IndexOf(Keys, key); return i < 0 ? 0 : i; }
        internal static string Key(int index) { return index >= 0 && index < Keys.Length ? Keys[index] : "none"; }
    }

    public static class ProcessUtil
    {
        // Process objects own native handles. Always dispose every result, including simple running checks.
        public static bool IsRunning(string name)
        {
            System.Diagnostics.Process[] all = System.Diagnostics.Process.GetProcessesByName(name);
            try { return all.Length > 0; }
            finally { foreach (System.Diagnostics.Process p in all) p.Dispose(); }
        }
    }

    internal static class TabOrder
    {
        internal static string[] Resolve(object order, string[] defaults)
        {
            var list = new List<string>();
            var allowed = new HashSet<string>(defaults, StringComparer.Ordinal);
            var entries = order as IEnumerable;
            if (entries != null && !(order is string))
                foreach (object item in entries)
                {
                    string key = item as string;
                    if (key != null && allowed.Remove(key)) list.Add(key);
                }
            foreach (string key in defaults)
                if (allowed.Remove(key)) list.Add(key);
            return list.ToArray();
        }
    }

    public class Config
    {
        internal string[] PreferredTabs = new string[0];
        internal int DesktopRefreshRate = 60;
        internal bool DesktopRenderBoost;
        internal bool DesktopOpenOnStartup = true;   // the OSC Stats dashboard tab starts on the desktop, not the menu
        internal DesktopResourceBudgets DesktopBudgets = DesktopResourceBudgets.Unlimited;
        internal bool DesktopAdmin;
        internal string DesktopMonitor = "";
        // VR desktop look: width in meters, curvature and opacity in %, where it sits in game (DesktopOrigins)
        internal double DesktopWidth = VrDesktop.DefaultWidth, DesktopCurvature = 0, DesktopOpacity = 100;
        internal string DesktopOrigin = "room";
        internal static int DesktopFpsLimit(string authenticatedUserId)
        {
            return authenticatedUserId == "usr_ce811bf1-9a2c-4245-ab3e-6e4c4bd130a5" ||
                authenticatedUserId == "usr_9e7c0baa-a992-4c86-8272-f5311f01f037" ? 360 : 240;
        }
        public string OutputMode = "both";        // chatbox | overlay | both
        public string OscIp = "127.0.0.1";
        public int OscPort = 9000;
        public double ChatboxSeconds = 2.0;
        public string FpsProcess = "VRChat";
        public bool HideUnavailableLines = true;
        public double KeepMissingSeconds = 10;   // hold a value this long before hiding its line
        public bool ClearChatboxOnExit = true;
        public string TimeFormat = "HH:mm";
        public int GpuIndex = 0;
        public Dictionary<string, string> Names = new Dictionary<string, string>();
        public bool VdEnabled = true;
        public string DiscordMuteKey = "Ctrl+Alt+Shift+M", DiscordDeafenKey = "Ctrl+Alt+Shift+D";
        public bool DiscordVoiceRpcEnabled;
        public bool DiscordAutoPtt = true, DiscordManualPtt = false, DiscordPttFollowsSteamVr = false;
        public bool DiscordPopups = true;
        public string DiscordPopupSource = "none";   // "none" (off), "vesktop" (Vencord / Vesktop XSOverlay add-on) or "app" (normal Discord app, local RPC)
        public int DiscordPopupPort = 42070;   // the Vesktop add-on's default port: works without XSOverlay
        public string PopupAttach = "hmd";     // hmd | leftHand | rightHand
        public bool PopupEmoteLookup = true;   // find custom emote pictures by name on 7TV

        // battery overlay (Devices tab)
        public bool BatteryOverlay = true;
        public string BatteryAttach = "leftHand";   // a wrist watch on the left hand
        public Placement BatteryPlacement = DefaultBatteryPlacement();
        // stored as the LEFT-hand position; the right hand always uses its mirror image
        public static Placement DefaultBatteryPlacement() { return new Placement(-0.03f, 0f, 0.08f, 0f, -90f, 180f, 0.20f); }

        // the same spot on the other hand: side-to-side flips, and so do yaw and roll (text stays readable)
        public static Placement Mirror(Placement p) { return new Placement(-p.X, p.Y, p.Z, p.Pitch, -p.Yaw, WrapDeg(-p.Roll), p.Width); }
        public static float WrapDeg(float d) { while (d > 180) d -= 360; while (d < -180) d += 360; return d == -180 ? 180 : d; }
        public double BatterySeconds = 5;
        public int BatteryLowWarning = 20;   // % for a "low battery" popup; 0 = off
        public int BatteryWarnPercent = 20;  // the % chosen (also while the popup is off)
        public bool BatteryShowHeadset = true;

        // Tracking tab: OpenVR-SmoothTracking strength per device type (0-100)
        public bool SmoothingOn = true;
        public int SmoothHmd = 10, SmoothControllers = 10, SmoothTrackers = 30;
        // Tracking tab: space calibration (target tracking system -> headset's system)
        public bool CalEnabled = false, CalContinuous = false, CalHideTarget = true;
        public int CalCheckSeconds = 5;                       // continuous: how often it checks
        public bool LossPrediction = false;
        // camera full-body tracking (Body tab)
        public bool CamOn = false, CamSendOsc = true, CamKnees = true, CamCalibrated = false;
        public string CamDevice = "";
        public double CamSmoothing = 50, CamYawDegrees = 0, CamScale = 1;
        public int LossStrength = 100;   // 0 = lost trackers stay where they were, 100 = they fully follow you                   // estimate where trackers are while they've lost tracking
        // colors (window + SteamVR panel)
        public bool LightTheme = true;
        public bool ChatboxOn = true;
        public int KeyboardLayout = 100, KeyboardScale = VrKeyboard.DefaultScale;
        public string KeyboardColor = "";
        internal VrKeyboard.Rotation KeyboardRotation;
        internal float[] KeyboardOffset = new float[3];
        internal bool KeyboardPinned;
        internal int OverlayRenderScale = 200, OverlayAntialiasing;
        internal bool OverlayLowLatency;
        internal bool MenuPanels60Fps;   // menus opened by keybinds (OSC Stats menu, instance players): 60 FPS, else 30
        internal OverlayRenderProfile[] OverlayProfiles = OverlayRenderProfile.Defaults();
        public string ColAccent = Theme.DefAccent, ColBg = Theme.DefBg, ColCard = Theme.DefCard, ColText = Theme.DefText;
        public bool AutoUpdates = true;
        // Chat tab: typed messages and rotating status
        // Playspace tab
        public bool DragEnabled = true, GravityOn = false, HideBoundary = false, MarkCenter = false, AutoHeightCalibration = false;
        public bool FloorUseBothControllers;
        public string PlayspaceController = "";   // ControllerCatalog id for Space Drag and floor calibration; "" = auto detect
        public double DragSensitivity = 1.0, Gravity = 9.8, BoundaryFadeBefore = 0.7;
        internal const double MinDragSensitivity = 0.1, MaxDragSensitivity = 20, DragSensitivityStep = 0.05;
        internal const int DragSensitivitySteps = 398;
        public double SpaceHeight = 0;   // metres you're raised (negative = lowered)
        public bool BedOn = false;       // lying in bed: you're lowered by the bed's height, so the bed is the game's floor
        public double BedHeight = 0.6;   // metres from the floor to the top of the bed
        public bool RestoreFloor = true;                 // put the saved floor fix back each time SteamVR starts
        public double SavedFloorHeight = double.NaN;     // the last floor fix: the standing origin's height along its up axis, in SteamVR's raw space
        public int CalibratedHeightCentimeters = -1;
        // VRChat tab
        public bool VrcRelaunch = true, VrcAvatarOsc = true, VrcAutoInvite = false, VrcPromptInviteRequests = false, VrcReplyOthers = false, VrcPromptInvites = true;
        public bool VrcOscQuery = true;
        internal bool VrcSleepEnabled, VrcSleepAutoStatus, VrcSleepMute, VrcSleepChangeResolution, VrcAutoAvatar;
        // while asleep: reply to invites / invite requests with a message slot; popups when people reply to yours
        internal bool VrcSleepReplyInvites, VrcSleepReplyRequests, VrcReplyPopups = true;
        internal int VrcSleepInviteSlot = 11, VrcSleepRequestSlot = 11;
        internal const int MinVrcIdleSeconds = 10, MaxVrcIdleSeconds = 3600, VrcIdleStepSeconds = 5;
        internal static int VrcIdleSeconds(double value)
        {
            if (double.IsNaN(value)) return 1800;
            double seconds = Math.Max(MinVrcIdleSeconds, Math.Min(MaxVrcIdleSeconds, value));
            return (int)Math.Round(seconds / VrcIdleStepSeconds) * VrcIdleStepSeconds;
        }
        internal const int MinSleepResolution = 20, MaxSleepResolution = 500, DefaultSleepResolution = 50;
        internal static int SleepResolutionPercent(double value)
        {
            if (double.IsNaN(value)) return DefaultSleepResolution;
            return (int)Math.Round(Math.Max(MinSleepResolution, Math.Min(MaxSleepResolution, value)));
        }
        internal int VrcSleepIdleSeconds = 1800, VrcSleepWakeSeconds = 30, VrcSleepResolution = DefaultSleepResolution;
        internal string VrcSleepStatus = "ask me", VrcSleepText = "", VrcExitAvatar = "";
        public int VrcRelaunchDelay = 5, VrcReplySlot = 0;
        // VRChat's native OSC avatar eye-height endpoint, in metres.
        public bool VrcHeightOn = false; public double VrcHeightMeters = 1.6;
        // "Use IRL height": the avatar's eye height follows your calibrated real height (Playspace), minus IrlEyeOffset.
        public bool VrcIrlHeight = false;
        internal const double IrlEyeOffset = 0.04;
        internal double IrlAvatarHeight()
        {
            if (CalibratedHeightCentimeters < 50) return double.NaN;
            return Math.Round(Math.Max(MinVrcHeight, Math.Min(MaxVrcHeight, CalibratedHeightCentimeters / 100.0 - IrlEyeOffset)), 2);
        }
        internal const double MinVrcHeight = 0.03, MaxVrcHeight = 10.0;
        internal const int VrcHeightSteps = 997;
        public List<string> VrcWhitelist = new List<string>();
        readonly Dictionary<string, List<string>> accountWhitelists = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        internal List<string> VrcWhitelistFor(string account, string legacyOwner)
        {
            List<string> entries;
            if (account != null && accountWhitelists.TryGetValue(account, out entries)) return entries;
            if (account != null && account == legacyOwner) return VrcWhitelist;
            return new List<string>();
        }
        public bool StatusOn = true;
        public double TypedChatHoldSeconds = 8;
        public int StatusSeconds = 10;
        public List<string> StatusMessages = new List<string>();
        public double CalRecalMm = 5, CalRecalDeg = 1.0;     // continuous: recalibrate when it's further off than this
        public double CalQuickContactCm = 6;
        public string CalRefSerial = "", CalTargetSerial = "", CalTargetSystem = "";
        public double[] CalT, CalQ;   // translation (m), rotation quaternion w,x,y,z; null = not calibrated
        internal bool CalManualOffset;
        // per device (by serial): shown on the battery overlay, and your own name for it
        public Dictionary<string, bool> BatteryDeviceShow = new Dictionary<string, bool>();
        public Dictionary<string, string> BatteryDeviceName = new Dictionary<string, string>();
        internal string DeviceAlias(string serial)
        {
            string name;
            return !string.IsNullOrEmpty(serial) && BatteryDeviceName.TryGetValue(VrDevice.SettingsKey(serial), out name) ? name : "";
        }
        public Placement PopupPlacement = DefaultPopupPlacement();
        public Placement NowPlayingPlacement = DefaultPopupPlacement();
        public bool NowPlayingOverlay = true;
        internal string GamesVrChatPath = "", GamesSteamVrPath = "";   // Games tab: install folder or exe
        public static Placement DefaultPopupPlacement() { return new Placement(0f, -0.2f, -0.7f, -15f, 0f, 0f, 0.42f); }
        public string TwitchChannel = "", TwitchAttach = "hmd";
        public bool TwitchOverlay = true;
        public string TwitchFontName = "Segoe UI";
        public int TwitchFontSize = 29;
        public double TwitchHeight = 0.24;
        internal TwitchActivity TwitchAlertPopups;
        internal const int DefaultFloatingBackgroundOpacity = 55;
        public int TwitchBackgroundOpacity = DefaultFloatingBackgroundOpacity;
        public readonly Dictionary<string, Placement> TwitchPlacements = new Dictionary<string, Placement>();
        public static Placement DefaultTwitchPlacement(string attach)
        {
            if (attach == "leftHand") return new Placement(0.07f, 0.06f, 0.14f, 0f, 70f, -45f, 0.23f);
            if (attach == "rightHand") return new Placement(-0.07f, 0.06f, 0.14f, 0f, -70f, 45f, 0.23f);
            return new Placement(-0.31f, -0.19f, -0.72f, -8f, 15f, 0f, 0.34f);
        }
        public Placement TwitchPlacement
        {
            get { Placement p; return TwitchPlacements.TryGetValue(TwitchAttach, out p) ? p : DefaultTwitchPlacement(TwitchAttach); }
        }
        public bool RpcEnabled = false;
        public string RpcAppId = DiscordControl.DefaultAppId, RpcDetails = "{worldName}", RpcState = "{instanceType} · {players}/{playersMax} · {fps} fps";
        public bool ChatPauseEnabled = true;
        public int ChatOpenKey = (int)System.Windows.Forms.Keys.Y;
        public double ChatHoldSeconds = 15, ChatMaxSeconds = 120;
        public bool LhmEnabled = true;
        public string LhmUrl = "http://127.0.0.1:8085/data.json";
        public Dictionary<string, string> LhmSensors = new Dictionary<string, string>();
        public List<string> ChatboxTemplate = new List<string>();
        public List<string> OverlayTemplate = new List<string>();
        public List<string> ModuleTitles = new List<string>();   // for the SteamVR dashboard panel
        public List<string> ModuleIds = new List<string>();
        public List<bool> ModuleEnabled = new List<bool>();

        // overlay
        public bool OverlayStartVisible = true;
        public double OverlaySeconds = 1.0;
        public string OverlayAttach = "hmd";       // hmd | leftHand | rightHand
        public Dictionary<string, Placement> Placements = new Dictionary<string, Placement>();
        public float OverlayOpacity = 1f;
        public string FontName = "Segoe UI";
        public float FontSize = 30f;
        public bool FontBold = true;
        public string TextColor = Theme.LightOverlayText;
        public string BackgroundColor = Theme.LightOverlayBg;
        public int PixelWidth = 640;
        public bool OverlayFitToText = true;
        public int OverlayPadding = -1;   // -1 = automatic (60% of the font size)
        public bool SteamVRAutoLaunch = false;
        public bool CloseWithSteamVR = false;   // quit OSC Stats when SteamVR closes
        public int AutoLaunchSynced = -1; // last "start with SteamVR" value seen in SteamVR: -1 never, 0 off, 1 on

        public bool ChatboxEnabled { get { return OutputMode == "chatbox" || OutputMode == "both"; } }
        public bool OverlayEnabled { get { return OutputMode == "overlay" || OutputMode == "both"; } }

        public class Placement
        {
            public float X, Y, Z, Pitch, Yaw, Roll, Width;
            public Placement(float x, float y, float z, float pitch, float yaw, float roll, float width)
            { X = x; Y = y; Z = z; Pitch = pitch; Yaw = yaw; Roll = roll; Width = width; }
        }

        internal bool PhoneNotificationsEnabled;
        internal int PhoneNotificationPort = PhoneNotifications.DefaultPort;
        internal string PhoneNotificationCode = "";

        public static Config Defaults() { return FromJson(ConfigStore.DefaultJson); }

        public static Config Load(string path)
        {
            return FromJson(File.ReadAllText(path, Encoding.UTF8));
        }

        public static Config FromJson(string json)
        {
            Config c = new Config();
            c.Placements["hmd"] = new Placement(-0.17f, -0.13f, -0.55f, 0, 15, 0, 0.17f);
            c.Placements["leftHand"] = new Placement(0.04f, -0.02f, 0.07f, 0, 75, -45, 0.20f);
            c.Placements["rightHand"] = new Placement(-0.04f, -0.02f, 0.07f, 0, -75, 45, 0.20f);

            Dictionary<string, object> d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);

            c.OutputMode = Str(d, "outputMode", c.OutputMode).ToLowerInvariant();
            c.ChatboxOn = Bool(d, "chatboxEnabled", c.ChatboxOn);
            c.OscIp = Str(d, "oscIp", c.OscIp);
            c.OscPort = (int)Num(d, "oscPort", c.OscPort);
            object phoneOptions;
            if (d.TryGetValue("phoneNotifications", out phoneOptions) && phoneOptions is Dictionary<string, object>)
            {
                var phone = (Dictionary<string, object>)phoneOptions;
                c.PhoneNotificationsEnabled = Bool(phone, "enabled", false);
                double port = Num(phone, "port", PhoneNotifications.DefaultPort);
                c.PhoneNotificationPort = port >= 1024 && port <= 65535 ? (int)port : PhoneNotifications.DefaultPort;
                c.PhoneNotificationCode = Str(phone, "pairingCode", "");
            }
            c.ChatboxSeconds = Math.Max(1.5, Num(d, "chatboxUpdateSeconds", c.ChatboxSeconds));
            c.FpsProcess = Str(d, "fpsProcess", c.FpsProcess);
            c.HideUnavailableLines = Bool(d, "hideUnavailableLines", c.HideUnavailableLines);
            c.KeepMissingSeconds = Math.Max(0, Num(d, "keepMissingSeconds", c.KeepMissingSeconds));
            c.ClearChatboxOnExit = Bool(d, "clearChatboxOnExit", c.ClearChatboxOnExit);
            c.TimeFormat = Str(d, "timeFormat", c.TimeFormat);
            c.GpuIndex = (int)Num(d, "gpuIndex", c.GpuIndex);

            object o;
            if (d.TryGetValue("names", out o) && o is Dictionary<string, object>)
                foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)o)
                    c.Names[kv.Key] = kv.Value == null ? "" : Convert.ToString(kv.Value, CultureInfo.InvariantCulture);

            if (d.TryGetValue("virtualDesktop", out o) && o is Dictionary<string, object>)
                c.VdEnabled = Bool((Dictionary<string, object>)o, "enabled", c.VdEnabled);

            if (d.TryGetValue("discord", out o) && o is Dictionary<string, object>)
            {
                Dictionary<string, object> dc = (Dictionary<string, object>)o;
                c.DiscordMuteKey = Str(dc, "muteKey", c.DiscordMuteKey);
                c.DiscordDeafenKey = Str(dc, "deafenKey", c.DiscordDeafenKey);
                c.DiscordVoiceRpcEnabled = Bool(dc, "voiceRpcEnabled", false);
                c.DiscordAutoPtt = Bool(dc, "autoPushToTalk", c.DiscordAutoPtt);
                c.DiscordManualPtt = Bool(dc, "pushToTalk", c.DiscordManualPtt);
                c.DiscordPttFollowsSteamVr = Bool(dc, "pushToTalkFollowsSteamVr", c.DiscordPttFollowsSteamVr);
                c.DiscordPopups = Bool(dc, "popups", c.DiscordPopups);
                c.DiscordPopupPort = (int)Num(dc, "popupPort", c.DiscordPopupPort);
                c.DiscordPopupSource = PopupSources.Key(PopupSources.Index(Str(dc, "popupSource", "none")));
                c.PopupEmoteLookup = Bool(dc, "customEmotes7tv", c.PopupEmoteLookup);
                object po;
                if (dc.TryGetValue("popupPlacement", out po) && po is Dictionary<string, object>)
                {
                    Dictionary<string, object> pp = (Dictionary<string, object>)po;
                    Placement def = c.PopupPlacement;
                    float[] pos = Vec(pp, "position", new float[] { def.X, def.Y, def.Z });
                    float[] rot = Vec(pp, "rotation", new float[] { def.Pitch, def.Yaw, def.Roll });
                    c.PopupPlacement = new Placement(pos[0], pos[1], pos[2], rot[0], rot[1], rot[2], (float)Num(pp, "widthMeters", def.Width));
                    c.PopupAttach = Str(pp, "attachTo", c.PopupAttach);
                }
                c.RpcEnabled = Bool(dc, "richPresence", c.RpcEnabled);
                c.RpcAppId = Str(dc, "applicationId", c.RpcAppId).Trim();
                c.RpcDetails = Str(dc, "presenceLine1", c.RpcDetails);
                c.RpcState = Str(dc, "presenceLine2", c.RpcState);
            }

            if (d.TryGetValue("battery", out o) && o is Dictionary<string, object>)
            {
                Dictionary<string, object> bt = (Dictionary<string, object>)o;
                c.BatteryOverlay = Bool(bt, "overlay", c.BatteryOverlay);
                c.BatteryAttach = Str(bt, "attachTo", c.BatteryAttach);
                if (c.BatteryAttach != "leftHand" && c.BatteryAttach != "rightHand") c.BatteryAttach = "leftHand";   // hands only
                c.BatterySeconds = Math.Max(1, Num(bt, "updateSeconds", c.BatterySeconds));
                c.BatteryLowWarning = Math.Max(5, Math.Min(25, (int)Num(bt, "lowWarningPercent", c.BatteryLowWarning)));
                c.BatteryWarnPercent = c.BatteryLowWarning;
                if (!Bool(bt, "lowWarning", true)) c.BatteryLowWarning = 0;   // 0 = off
                c.BatteryShowHeadset = Bool(bt, "showHeadset", c.BatteryShowHeadset);
                object devs;
                if (bt.TryGetValue("devices", out devs) && devs is Dictionary<string, object>)
                    foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)devs)
                    {
                        Dictionary<string, object> dv = kv.Value as Dictionary<string, object>;
                        if (dv == null) continue;
                        object v;
                        if (dv.TryGetValue("show", out v) && v is bool) c.BatteryDeviceShow[kv.Key] = (bool)v;
                        string nm = Str(dv, "name", "").Trim();
                        if (nm.Length > 0) c.BatteryDeviceName[kv.Key] = nm;
                    }
                Placement def = c.BatteryPlacement;
                float[] pos = Vec(bt, "position", new float[] { def.X, def.Y, def.Z });
                float[] rot = Vec(bt, "rotation", new float[] { def.Pitch, def.Yaw, def.Roll });
                c.BatteryPlacement = new Placement(pos[0], pos[1], pos[2], rot[0], rot[1], rot[2], (float)Num(bt, "widthMeters", def.Width));
                // stored as the left hand's position ("placementHand": "left"); the right hand gets the mirror image.
                // (older configs stored the position for whichever hand it was on)
                string stored = Str(bt, "placementHand", c.BatteryAttach == "rightHand" ? "right" : "left");
                if (c.BatteryAttach == "rightHand" && stored == "left") c.BatteryPlacement = Mirror(c.BatteryPlacement);
                if (c.BatteryAttach == "leftHand" && stored == "right") c.BatteryPlacement = Mirror(c.BatteryPlacement);
            }

            if (d.TryGetValue("playspace", out o) && o is Dictionary<string, object>)
            {
                Dictionary<string, object> ps = (Dictionary<string, object>)o;
                c.DragEnabled = Bool(ps, "drag", c.DragEnabled);
                c.DragSensitivity = Math.Max(MinDragSensitivity, Math.Min(MaxDragSensitivity, Num(ps, "dragSensitivity", c.DragSensitivity)));
                c.GravityOn = Bool(ps, "gravity", c.GravityOn);
                c.Gravity = Math.Max(0.5, Math.Min(30, Num(ps, "gravityStrength", c.Gravity)));
                c.HideBoundary = Bool(ps, "hideBoundary", c.HideBoundary);
                c.MarkCenter = Bool(ps, "markCenter", c.MarkCenter);
                c.AutoHeightCalibration = Bool(ps, "autoHeightCalibration", c.AutoHeightCalibration);
                c.FloorUseBothControllers = Bool(ps, "floorUseBothControllers", c.FloorUseBothControllers);
                c.PlayspaceController = Str(ps, "controller", Str(ps, "floorController", Str(ps, "dragController", c.PlayspaceController))) ?? "";
                c.SpaceHeight = Math.Max(-2, Math.Min(2, Num(ps, "height", c.SpaceHeight)));
                c.BedOn = Bool(ps, "bed", c.BedOn);
                c.BedHeight = Math.Max(0, Math.Min(1.5, Num(ps, "bedHeight", c.BedHeight)));
                c.RestoreFloor = Bool(ps, "restoreFloor", c.RestoreFloor);
                c.SavedFloorHeight = Num(ps, "savedFloorHeight", double.NaN);
                if (Math.Abs(c.SavedFloorHeight) > 5) c.SavedFloorHeight = double.NaN;
                c.CalibratedHeightCentimeters = (int)Math.Max(-1, Math.Min(250, Num(ps, "calibratedHeightCentimeters", c.CalibratedHeightCentimeters)));
                if (c.CalibratedHeightCentimeters < 50) c.CalibratedHeightCentimeters = -1;
                c.BoundaryFadeBefore = Num(ps, "boundaryFadeBefore", c.BoundaryFadeBefore);
            }

            object gamesSection;
            if (d.TryGetValue("games", out gamesSection) && gamesSection is Dictionary<string, object>)
            {
                var gs = (Dictionary<string, object>)gamesSection;
                c.GamesVrChatPath = Str(gs, "vrchatPath", "");
                c.GamesSteamVrPath = Str(gs, "steamVrPath", "");
            }
            if (d.TryGetValue("vrchat", out o) && o is Dictionary<string, object>)
            {
                Dictionary<string, object> vc = (Dictionary<string, object>)o;
                c.VrcRelaunch = Bool(vc, "relaunch", c.VrcRelaunch);
                c.VrcRelaunchDelay = Math.Max(0, Math.Min(60, (int)Num(vc, "relaunchDelaySeconds", c.VrcRelaunchDelay)));
                c.VrcAvatarOsc = true;   // the avatar height reading is always on now (its toggle became "Use IRL height")
                c.VrcIrlHeight = Bool(vc, "irlHeight", c.VrcIrlHeight);
                c.VrcOscQuery = Bool(vc, "oscQuery", c.VrcOscQuery);
                c.VrcAutoInvite = Bool(vc, "autoInvite", c.VrcAutoInvite);
                c.VrcPromptInviteRequests = Bool(vc, "promptInviteRequests", c.VrcPromptInviteRequests);
                c.VrcReplyOthers = Bool(vc, "replyOthers", c.VrcReplyOthers);
                c.VrcReplySlot = Math.Max(0, Math.Min(11, (int)Num(vc, "replySlot", c.VrcReplySlot)));
                c.VrcPromptInvites = Bool(vc, "promptInvites", c.VrcPromptInvites);
                c.VrcReplyPopups = Bool(vc, "replyPopups", c.VrcReplyPopups);
                c.VrcWhitelist = Lines(vc, "whitelist");
                object whitelists;
                if (vc.TryGetValue("whitelists", out whitelists) && whitelists is Dictionary<string, object>)
                {
                    var profiles = (Dictionary<string, object>)whitelists;
                    foreach (string key in profiles.Keys) c.accountWhitelists[key] = Lines(profiles, key);
                }
                c.VrcHeightOn = Bool(vc, "heightParamOn", c.VrcHeightOn);
                c.VrcHeightMeters = Math.Max(MinVrcHeight, Math.Min(MaxVrcHeight, Num(vc, "heightValueMeters", c.VrcHeightMeters)));
                c.VrcAutoAvatar = Bool(vc, "autoAvatar", false);
                c.VrcExitAvatar = Str(vc, "exitAvatar", "");
                object sleep;
                if (vc.TryGetValue("sleep", out sleep) && sleep is Dictionary<string, object>)
                {
                    var options = (Dictionary<string, object>)sleep;
                    c.VrcSleepEnabled = Bool(options, "enabled", false);
                    c.VrcSleepAutoStatus = Bool(options, "autoStatus", false);
                    c.VrcSleepMute = Bool(options, "muteMic", false);
                    c.VrcSleepChangeResolution = Bool(options, "changeResolution", false);
                    c.VrcSleepResolution = SleepResolutionPercent(Num(options, "resolutionPercent", DefaultSleepResolution));
                    c.VrcSleepIdleSeconds = VrcIdleSeconds(Num(options, "idleSeconds",
                        Math.Max(15, Math.Min(60, Num(options, "idleMinutes", 30))) * 60));
                    c.VrcSleepWakeSeconds = Math.Max(5, Math.Min(120, (int)Num(options, "wakeSeconds", 30)));
                    c.VrcSleepStatus = VrcSleepMonitor.StatusKeys[VrcSleepMonitor.StatusIndex(Str(options, "status", "ask me"))];
                    c.VrcSleepText = VrcSleepMonitor.StatusMessage(Str(options, "text", ""));
                    c.VrcSleepReplyInvites = Bool(options, "replyInvites", false);
                    c.VrcSleepReplyRequests = Bool(options, "replyRequests", false);
                    c.VrcSleepInviteSlot = Math.Max(0, Math.Min(11, (int)Num(options, "inviteReplySlot", 11)));
                    c.VrcSleepRequestSlot = Math.Max(0, Math.Min(11, (int)Num(options, "requestReplySlot", 11)));
                }
            }

            if (d.TryGetValue("chat", out o) && o is Dictionary<string, object>)
            {
                Dictionary<string, object> ch = (Dictionary<string, object>)o;
                c.TypedChatHoldSeconds = Math.Max(2, Math.Min(60, Num(ch, "holdSeconds", c.TypedChatHoldSeconds)));
                object so;
                if (ch.TryGetValue("status", out so) && so is Dictionary<string, object>)
                {
                    Dictionary<string, object> st = (Dictionary<string, object>)so;
                    c.StatusOn = Bool(st, "enabled", c.StatusOn);
                    c.StatusSeconds = Math.Max(3, Math.Min(600, (int)Num(st, "everySeconds", c.StatusSeconds)));
                    c.StatusMessages = Lines(st, "messages");
                }
            }

            if (d.TryGetValue("input", out o) && o is Dictionary<string, object>)
            {
                var input = (Dictionary<string, object>)o;
                c.KeyboardLayout = VrKeyboard.Layout((int)Num(input, "keyboardLayout", c.KeyboardLayout));
                c.KeyboardScale = VrKeyboard.Scale((int)Num(input, "keyboardScale", c.KeyboardScale));
                c.KeyboardColor = Str(input, "keyboardColor", c.KeyboardColor);
                c.KeyboardRotation = VrKeyboard.FacingTilt(new VrKeyboard.Rotation(
                    Num(input, "keyboardPitch", 0), Num(input, "keyboardYaw", 0), Num(input, "keyboardRoll", 0)));
                c.KeyboardOffset = Vec(input, "keyboardOffset", c.KeyboardOffset);
                c.KeyboardPinned = Bool(input, "keyboardPinned", c.KeyboardPinned);
            }
            if (d.TryGetValue("ui", out o) && o is Dictionary<string, object>)
            {
                Dictionary<string, object> ui = (Dictionary<string, object>)o;
                c.AutoUpdates = ui.ContainsKey("autoUpdates") ? Bool(ui, "autoUpdates", c.AutoUpdates) : Bool(ui, "checkUpdates", c.AutoUpdates);
                c.LightTheme = Bool(ui, "lightTheme", true);
                if (!c.LightTheme)
                {
                    c.ColAccent = Theme.DarkAccent; c.ColBg = Theme.DarkBg; c.ColCard = Theme.DarkCard; c.ColText = Theme.DarkText;
                    c.TextColor = Theme.DarkOverlayText; c.BackgroundColor = Theme.DarkOverlayBg;
                }
                object co2;
                if (ui.TryGetValue(Theme.ColorSection(c.LightTheme), out co2) && co2 is Dictionary<string, object>)
                {
                    Dictionary<string, object> col = (Dictionary<string, object>)co2;
                    c.ColAccent = Str(col, "accent", c.ColAccent); c.ColBg = Str(col, "background", c.ColBg);
                    c.ColCard = Str(col, "panels", c.ColCard); c.ColText = Str(col, "text", c.ColText);
                }
            }

            if (d.TryGetValue("tracking", out o) && o is Dictionary<string, object>)
            {
                Dictionary<string, object> tr = (Dictionary<string, object>)o;
                object camO;
                if (tr.TryGetValue("camera", out camO) && camO is Dictionary<string, object>)
                {
                    Dictionary<string, object> cm = (Dictionary<string, object>)camO;
                    c.CamOn = Bool(cm, "enabled", c.CamOn);
                    c.CamSendOsc = Bool(cm, "sendToVrchat", c.CamSendOsc);
                    c.CamKnees = Bool(cm, "knees", c.CamKnees);
                    c.CamCalibrated = Bool(cm, "calibrated", c.CamCalibrated);
                    c.CamDevice = Str(cm, "device", c.CamDevice);
                    c.CamSmoothing = Math.Max(0, Math.Min(95, Num(cm, "smoothing", c.CamSmoothing)));
                    c.CamYawDegrees = Num(cm, "yaw", c.CamYawDegrees);
                    c.CamScale = Math.Max(0.7, Math.Min(1.4, Num(cm, "scale", c.CamScale)));
                }
                c.SmoothingOn = Bool(tr, "smoothing", c.SmoothingOn);
                c.SmoothHmd = Math.Max(0, Math.Min(100, (int)Num(tr, "hmd", c.SmoothHmd)));
                c.SmoothControllers = Math.Max(0, Math.Min(100, (int)Num(tr, "controllers", c.SmoothControllers)));
                c.SmoothTrackers = Math.Max(0, Math.Min(100, (int)Num(tr, "trackers", c.SmoothTrackers)));
                c.LossPrediction = Bool(tr, "estimateLostTrackers", c.LossPrediction);
                c.LossStrength = Math.Max(0, Math.Min(100, (int)Num(tr, "lossStrength", c.LossStrength)));
                object co;
                if (tr.TryGetValue("calibration", out co) && co is Dictionary<string, object>)
                {
                    Dictionary<string, object> cal = (Dictionary<string, object>)co;
                    c.CalEnabled = Bool(cal, "enabled", c.CalEnabled);
                    c.CalContinuous = Bool(cal, "continuous", c.CalContinuous);
                    c.CalHideTarget = Bool(cal, "hideTargetFromGames", c.CalHideTarget);
                    c.CalCheckSeconds = Math.Max(1, Math.Min(120, (int)Num(cal, "checkEverySeconds", c.CalCheckSeconds)));
                    c.CalRecalMm = Math.Max(1, Math.Min(100, Num(cal, "recalibrateAboveMm", c.CalRecalMm)));
                    c.CalRecalDeg = Math.Max(0.1, Math.Min(10, Num(cal, "recalibrateAboveDegrees", c.CalRecalDeg)));
                    c.CalQuickContactCm = Math.Max(0, Math.Min(20, Num(cal, "quickContactCentimeters", c.CalQuickContactCm)));
                    c.CalRefSerial = Str(cal, "referenceDevice", "");
                    c.CalTargetSerial = Str(cal, "targetDevice", "");
                    c.CalTargetSystem = Str(cal, "targetSystem", "");
                    c.CalManualOffset = Bool(cal, "manualOffset", false);
                    c.CalT = Doubles(cal, "translation", 3);
                    c.CalQ = Doubles(cal, "rotation", 4);
                }
            }

            if (d.TryGetValue("chatPause", out o) && o is Dictionary<string, object>)
            {
                Dictionary<string, object> cp = (Dictionary<string, object>)o;
                c.ChatPauseEnabled = Bool(cp, "enabled", c.ChatPauseEnabled);
                c.ChatHoldSeconds = Math.Max(0, Num(cp, "keepMessageSeconds", c.ChatHoldSeconds));
                c.ChatMaxSeconds = Math.Max(5, Num(cp, "maxPauseSeconds", c.ChatMaxSeconds));
                string key = Str(cp, "openKey", "Y").Trim();
                try
                {
                    System.Windows.Forms.Keys k = (System.Windows.Forms.Keys)Enum.Parse(typeof(System.Windows.Forms.Keys), key, true);
                    if (key.Length == 1 && char.IsDigit(key[0])) k = (System.Windows.Forms.Keys)('0' + (key[0] - '0'));
                    c.ChatOpenKey = (int)k;
                }
                catch { }
            }

            if (d.TryGetValue("libreHardwareMonitor", out o) && o is Dictionary<string, object>)
            {
                Dictionary<string, object> l = (Dictionary<string, object>)o;
                c.LhmEnabled = Bool(l, "enabled", c.LhmEnabled);
                c.LhmUrl = Str(l, "url", c.LhmUrl);
                object so;
                if (l.TryGetValue("sensors", out so) && so is Dictionary<string, object>)
                    foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)so)
                        c.LhmSensors[kv.Key] = Convert.ToString(kv.Value, CultureInfo.InvariantCulture);
            }
            else { c.LhmSensors["cpuTemp"] = "auto"; c.LhmSensors["cpuPower"] = "auto"; }

            c.ChatboxTemplate = Lines(d, "chatboxTemplate");
            c.OverlayTemplate = Lines(d, "overlayTemplate");
            if (c.OverlayTemplate.Count == 0) c.OverlayTemplate = new List<string>(c.ChatboxTemplate);

            // "modules" (what the window edits) win over the plain templates
            if (d.TryGetValue("modules", out o) && o is IEnumerable && !(o is string))
            {
                c.ChatboxTemplate = new List<string>();
                c.OverlayTemplate = new List<string>();
                foreach (object mo in (IEnumerable)o)
                {
                    Dictionary<string, object> m = mo as Dictionary<string, object>;
                    if (m == null) continue;
                    string mid = Str(m, "id", "custom");
                    ModuleInfo info = ConfigStore.InfoFor(mid);
                    bool builtIn = Array.Exists(ConfigStore.Known, delegate (ModuleInfo k) { return k.Id == mid; });
                    c.ModuleTitles.Add(builtIn ? info.Title : Str(m, "title", "Custom line"));
                    c.ModuleIds.Add(mid);
                    c.ModuleEnabled.Add(Bool(m, "enabled", true));
                    if (!Bool(m, "enabled", true)) continue;
                    string fmt = Str(m, "format", "");
                    string ofmt = Str(m, "overlayFormat", "");
                    if (string.IsNullOrEmpty(ofmt)) ofmt = fmt;
                    // overlay-only modules never reach the chatbox (no fallback to the first module)
                    if (Bool(m, "chatbox", Str(m, "id", "") == "status") && fmt.Length > 0) c.ChatboxTemplate.Add(fmt);
                    if (Bool(m, "overlay", true) && ofmt.Length > 0) c.OverlayTemplate.Add(ofmt);
                }
            }
            // overlay-only output: nothing is built for the chatbox
            if (c.OutputMode == "overlay") c.ChatboxTemplate = new List<string>();

            if (d.TryGetValue("streaming", out o) && o is Dictionary<string, object>)
            {
                var streaming = (Dictionary<string, object>)o;
                c.TwitchChannel = Str(streaming, "channel", "").Trim().TrimStart('#').ToLowerInvariant();
                c.TwitchOverlay = Bool(streaming, "chatOverlay", c.TwitchOverlay);
                c.TwitchFontName = Str(streaming, "fontName", c.TwitchFontName);
                c.TwitchFontSize = Math.Max(16, Math.Min(44, (int)Num(streaming, "fontSize", c.TwitchFontSize)));
                c.TwitchHeight = Math.Max(0.10, Math.Min(1, Num(streaming, "heightMeters", c.TwitchHeight)));
                var popups = streaming.ContainsKey("popups") ? streaming["popups"] as Dictionary<string, object> : null;
                if (popups != null)
                    for (int i = 0; i < TwitchStreaming.AlertKeys.Length; i++)
                        if (Bool(popups, TwitchStreaming.AlertKeys[i], false)) c.TwitchAlertPopups |= (TwitchActivity)(1 << i);
                c.TwitchBackgroundOpacity = (int)Math.Max(0, Math.Min(100, Num(streaming, "backgroundOpacity", c.TwitchBackgroundOpacity)));
                string attach = Str(streaming, "attachTo", "hmd");
                c.TwitchAttach = attach == "leftHand" || attach == "rightHand" ? attach : "hmd";
                foreach (string key in new[] { "hmd", "leftHand", "rightHand" })
                {
                    object value;
                    var p = streaming.TryGetValue(key, out value) ? value as Dictionary<string, object> : null;
                    if (p == null) continue;
                    Placement def = DefaultTwitchPlacement(key);
                    float[] pos = Vec(p, "position", new[] { def.X, def.Y, def.Z });
                    float[] rot = Vec(p, "rotation", new[] { def.Pitch, def.Yaw, def.Roll });
                    c.TwitchPlacements[key] = new Placement(pos[0], pos[1], pos[2], rot[0], rot[1], rot[2],
                        (float)Math.Max(0.03, Math.Min(1, Num(p, "widthMeters", def.Width))));
                }
            }

            c.NowPlayingPlacement = c.PopupPlacement;
            object renderSettings;
            if (d.TryGetValue("overlayRendering", out renderSettings) && renderSettings is Dictionary<string, object>)
            {
                var rendering = (Dictionary<string, object>)renderSettings;
                c.OverlayRenderScale = VrKeyboard.RenderScale((int)Num(rendering, "resolutionPercent", 200));
                c.OverlayAntialiasing = VrKeyboard.Antialiasing((int)Num(rendering, "antialiasing", 0));
                c.OverlayLowLatency = Bool(rendering, "lowLatency", false);
                c.MenuPanels60Fps = Bool(rendering, "menu60fps", false);
                c.DesktopRefreshRate = Math.Max(30, Math.Min(360, (int)Num(rendering, "desktopFps", 60)));
                c.DesktopRenderBoost = Bool(rendering, "desktopRenderBoost", false);
                c.DesktopOpenOnStartup = Bool(rendering, "desktopOpenOnStartup", true);
                object budgets;
                if (rendering.TryGetValue("desktopBudgets", out budgets) && budgets is Dictionary<string, object>)
                {
                    var limits = (Dictionary<string, object>)budgets;
                    c.DesktopBudgets = new DesktopResourceBudgets(Num(limits, "cpu", 100), Num(limits, "gpu", 100),
                        Num(limits, "vram", 100), Num(limits, "ram", 100));
                }
                for (int i = 0; i < OverlayRenderProfile.Keys.Length; i++)
                {
                    bool fullSize = i == OverlayRenderProfile.TwitchChat || i == OverlayRenderProfile.Desktop || i == OverlayRenderProfile.InstancePlayers || i == OverlayRenderProfile.Menu;
                    int resolution = fullSize ? 100 : c.OverlayRenderScale;
                    int samples = fullSize ? 0 : c.OverlayAntialiasing;
                    int upscaler = 0, version = 0;
                    object profile;
                    if (rendering.TryGetValue(OverlayRenderProfile.Keys[i], out profile) && profile is Dictionary<string, object>)
                    {
                        var options = (Dictionary<string, object>)profile;
                        resolution = (int)Num(options, "resolutionPercent", resolution);
                        samples = (int)Num(options, "antialiasing", samples);
                        upscaler = OverlayRenderProfile.UpscalerIndex(Str(options, "upscaler", "native"));
                        version = OverlayRenderProfile.VersionIndex(upscaler, Str(options, OverlayRenderProfile.VersionKey(upscaler), ""));
                        if (i == OverlayRenderProfile.Desktop)
                        {
                            c.DesktopWidth = Math.Max(VrDesktop.MinWidth, Math.Min(VrDesktop.MaxWidth, Num(options, "widthMeters", VrDesktop.DefaultWidth)));
                            c.DesktopCurvature = Math.Max(0, Math.Min(100, Num(options, "curvature", 0)));
                            c.DesktopOpacity = Math.Max(20, Math.Min(100, Num(options, "opacity", 100)));
                            c.DesktopOrigin = DesktopOrigins.Key(DesktopOrigins.Index(Str(options, "origin", "room")));
                        }
                    }
                    c.OverlayProfiles[i] = new OverlayRenderProfile(resolution, samples, upscaler, version);
                }
                c.OverlayRenderScale = c.OverlayProfiles[OverlayRenderProfile.Keyboard].Resolution;
                c.OverlayAntialiasing = c.OverlayProfiles[OverlayRenderProfile.Keyboard].Samples;
            }
            if (d.TryGetValue("ui", out o) && o is Dictionary<string, object>)
            {
                var uiOptions = (Dictionary<string, object>)o;
                c.PreferredTabs = Lines(uiOptions, "tabOrder").ToArray();
                c.DesktopAdmin = Bool(uiOptions, "desktopAdmin", false);
                c.DesktopMonitor = Str(uiOptions, "desktopMonitor", "");
            }
            if (d.TryGetValue("overlay", out o) && o is Dictionary<string, object>)
            {
                Dictionary<string, object> ov = (Dictionary<string, object>)o;
                object music;
                if (ov.TryGetValue("nowPlaying", out music) && music is Dictionary<string, object>)
                {
                    var np = (Dictionary<string, object>)music;
                    Placement def = c.PopupPlacement;
                    float[] pos = Vec(np, "position", new[] { def.X, def.Y, def.Z });
                    float[] rot = Vec(np, "rotation", new[] { def.Pitch, def.Yaw, def.Roll });
                    c.NowPlayingPlacement = new Placement(pos[0], pos[1], pos[2], rot[0], rot[1], rot[2], def.Width);
                    c.NowPlayingOverlay = Bool(np, "enabled", c.NowPlayingOverlay);
                }
                c.OverlayStartVisible = Bool(ov, "startVisible", c.OverlayStartVisible);
                c.OverlaySeconds = Math.Max(0.25, Num(ov, "updateSeconds", c.OverlaySeconds));
                c.OverlayAttach = Str(ov, "attachTo", c.OverlayAttach);
                c.OverlayOpacity = (float)Num(ov, "opacity", c.OverlayOpacity);
                c.FontName = Str(ov, "fontName", c.FontName);
                c.FontSize = (float)Num(ov, "fontSize", c.FontSize);
                c.FontBold = Bool(ov, "fontBold", c.FontBold);
                c.TextColor = Str(ov, c.LightTheme ? "lightTextColor" : "textColor", c.TextColor);
                c.BackgroundColor = Str(ov, c.LightTheme ? "lightBackgroundColor" : "backgroundColor", c.BackgroundColor);
                c.PixelWidth = Math.Max(128, (int)Num(ov, "pixelWidth", c.PixelWidth));
                c.OverlayFitToText = Bool(ov, "fitToText", c.OverlayFitToText);
                c.OverlayPadding = (int)Num(ov, "padding", c.OverlayPadding);
                c.SteamVRAutoLaunch = Bool(ov, "autoLaunchWithSteamVR", c.SteamVRAutoLaunch);
                c.CloseWithSteamVR = Bool(ov, "closeWithSteamVR", c.CloseWithSteamVR);
                object syn;
                if (ov.TryGetValue("autoLaunchSynced", out syn) && syn is bool) c.AutoLaunchSynced = (bool)syn ? 1 : 0;
                foreach (string key in new string[] { "hmd", "leftHand", "rightHand" })
                {
                    if (!ov.TryGetValue(key, out o) || !(o is Dictionary<string, object>)) continue;
                    Dictionary<string, object> p = (Dictionary<string, object>)o;
                    Placement def = c.Placements[key];
                    float[] pos = Vec(p, "position", new float[] { def.X, def.Y, def.Z });
                    float[] rot = Vec(p, "rotation", new float[] { def.Pitch, def.Yaw, def.Roll });
                    c.Placements[key] = new Placement(pos[0], pos[1], pos[2], rot[0], rot[1], rot[2],
                                                      (float)Num(p, "widthMeters", def.Width));
                }
            }
            return c;
        }

        static double[] Doubles(Dictionary<string, object> d, string k, int n)
        {
            object o;
            if (!d.TryGetValue(k, out o) || !(o is ArrayList) || ((ArrayList)o).Count != n) return null;
            double[] r = new double[n];
            try { for (int i = 0; i < n; i++) r[i] = Convert.ToDouble(((ArrayList)o)[i], CultureInfo.InvariantCulture); }
            catch { return null; }
            return r;
        }

        static string Str(Dictionary<string, object> d, string k, string def)
        { object o; return d.TryGetValue(k, out o) && o != null ? Convert.ToString(o, CultureInfo.InvariantCulture) : def; }
        static double Num(Dictionary<string, object> d, string k, double def)
        { object o; return d.TryGetValue(k, out o) && o != null ? Convert.ToDouble(o, CultureInfo.InvariantCulture) : def; }
        static bool Bool(Dictionary<string, object> d, string k, bool def)
        { object o; return d.TryGetValue(k, out o) && o is bool ? (bool)o : def; }
        static List<string> Lines(Dictionary<string, object> d, string k)
        {
            List<string> r = new List<string>();
            object o;
            if (!d.TryGetValue(k, out o) || o == null) return r;
            if (o is string) r.AddRange(((string)o).Split('\n'));
            else if (o is IEnumerable) foreach (object x in (IEnumerable)o) r.Add(Convert.ToString(x, CultureInfo.InvariantCulture));
            return r;
        }
        static float[] Vec(Dictionary<string, object> d, string k, float[] def)
        {
            object o;
            if (!d.TryGetValue(k, out o) || !(o is IEnumerable) || o is string) return def;
            List<float> r = new List<float>();
            foreach (object x in (IEnumerable)o) r.Add((float)Convert.ToDouble(x, CultureInfo.InvariantCulture));
            return r.Count == 3 ? r.ToArray() : def;
        }
    }

    // ---------------------------------------------------------------- OSC
    internal sealed class OscTraffic
    {
        struct Bucket
        {
            internal long Second;
            internal int Sent, Received;
        }

        const int Window = 5;
        readonly Bucket[] buckets = new Bucket[Window];
        readonly object gate = new object();
        bool sendFailed;

        internal void RecordSend(bool sent) { Record(true, sent); }
        internal void RecordReceive() { Record(false, true); }

        void Record(bool send, bool success)
        {
            lock (gate)
            {
                if (send) sendFailed = !success;
                if (!success) return;
                long now = Stopwatch.GetTimestamp() / Stopwatch.Frequency;
                int slot = (int)(now % Window);
                if (buckets[slot].Second != now) buckets[slot] = new Bucket { Second = now };
                if (send) buckets[slot].Sent++;
                else buckets[slot].Received++;
            }
        }

        internal string Status(bool sendEnabled, bool receiveEnabled, bool listening)
        {
            int sent = 0, received = 0;
            bool failed;
            lock (gate)
            {
                long now = Stopwatch.GetTimestamp() / Stopwatch.Frequency;
                foreach (Bucket bucket in buckets)
                {
                    if (now - bucket.Second >= Window) continue;
                    sent += bucket.Sent;
                    received += bucket.Received;
                }
                failed = sendFailed;
            }
            string tx = sendEnabled && failed ? "error" : !sendEnabled && sent == 0 ? "off" : sent.ToString(CultureInfo.InvariantCulture);
            string rx = !receiveEnabled ? "off" : !listening ? "unavailable" : received.ToString(CultureInfo.InvariantCulture);
            return "OSC Send " + tx + " · Receive " + rx + " (5 s)";
        }
    }

    public class OscSender : IDisposable
    {
        UdpClient udp = new UdpClient();
        readonly OscTraffic traffic;
        string ip; int port;
        public OscSender(string ip, int port) : this(ip, port, null) { }
        internal OscSender(string ip, int port, OscTraffic traffic) { this.ip = ip; this.port = port; this.traffic = traffic; }
        public void SetDestination(string address, int destinationPort) { ip = address; port = destinationPort; }

        internal static void SendPacket(UdpClient socket, byte[] packet, string address, int port, OscTraffic traffic)
        {
            bool sent = false;
            try { sent = socket.Send(packet, packet.Length, address, port) == packet.Length; }
            catch { }
            if (traffic != null) traffic.RecordSend(sent);
        }

        static void WriteStr(MemoryStream ms, byte[] b)
        {
            ms.Write(b, 0, b.Length);
            int pad = 4 - (b.Length % 4); // always at least one NUL terminator
            for (int i = 0; i < pad; i++) ms.WriteByte(0);
        }

        // /chatbox/input <text> <sendImmediately=True> <notify=False>
        public void Chatbox(string text)
        {
            MemoryStream ms = new MemoryStream();
            WriteStr(ms, Encoding.ASCII.GetBytes("/chatbox/input"));
            WriteStr(ms, Encoding.ASCII.GetBytes(",sTF"));
            WriteStr(ms, Encoding.UTF8.GetBytes(text));
            SendPacket(udp, ms.ToArray(), ip, port, traffic);
        }

        // /chatbox/typing <bool>: the "..." bubble over your head
        public void Typing(bool on)
        {
            MemoryStream ms = new MemoryStream();
            WriteStr(ms, Encoding.ASCII.GetBytes("/chatbox/typing"));
            WriteStr(ms, Encoding.ASCII.GetBytes(on ? ",T" : ",F"));
            SendPacket(udp, ms.ToArray(), ip, port, traffic);
        }

        // <address> ,fff x y z (VRChat OSC trackers: position in meters, rotation in degrees)
        public void Vec3(string address, float x, float y, float z)
        {
            MemoryStream ms = new MemoryStream();
            WriteStr(ms, Encoding.ASCII.GetBytes(address));
            WriteStr(ms, Encoding.ASCII.GetBytes(",fff"));
            foreach (float v in new[] { x, y, z }) { byte[] b = BitConverter.GetBytes(v); Array.Reverse(b); ms.Write(b, 0, 4); }
            SendPacket(udp, ms.ToArray(), ip, port, traffic);
        }
        public void Vec3(string address, double x, double y, double z) { Vec3(address, (float)x, (float)y, (float)z); }

        public void Dispose() { udp.Close(); }
    }

    // ---------------------------------------------------------------- Template
    public static class Formatter
    {
        static readonly Regex Placeholder = new Regex(@"\{(\w+)\}");

        // values: placeholder -> string, or null when the value is unavailable
        public static string Render(List<string> template, Dictionary<string, string> values, bool hideUnavailable)
        {
            List<string> outLines = new List<string>();
            foreach (string line in template)
            {
                bool missing = false, alwaysHide = false;
                string r = Placeholder.Replace(line, delegate (Match m)
                {
                    string v;
                    if (values.TryGetValue(m.Groups[1].Value, out v))
                    {
                        if (v == null)
                        {
                            string k = m.Groups[1].Value;
                            // Chat tab lines (status messages) are simply gone while they're off or empty, never "--"
                            if (k == "status") { alwaysHide = true; return ""; }
                            // lines for things that aren't running (VRChat, SteamVR, Virtual Desktop) vanish
                            if (k == "fps" || k == "frametime" || k == "fpsSource" || k == "fpsAvg" || k == "fpsAvg1m" || k == "vrFps" || k == "hmdHz" || k == "reproj" ||
                                k == "vdPing" || k == "vdCodec" || k == "vdHeadset" || k == "vdLatency" || k == "vdLatencySource" ||
                                k == "vrcCpu" || k == "vrcGpu" || k == "vrcRam" || k == "vrcVram" || k == "vrcUptime" || k == "vrcUptimeFull" ||
                                k.StartsWith("spotify") || k.StartsWith("yt") || k.StartsWith("sc") || k.StartsWith("video") || k.StartsWith("music") ||
                                k == "worldName" || k.StartsWith("instance") || k.StartsWith("players")) missing = true;
                            return "--";
                        }
                        return v;
                    }
                    return m.Value; // unknown placeholder: leave as typed
                });
                if (alwaysHide || (missing && hideUnavailable)) continue;
                outLines.Add(r);
            }
            return string.Join("\n", outLines.ToArray());
        }

        public static string ShortCpuName(string n)
        {
            n = Regex.Replace(n, @"\((R|TM|tm|r)\)", "");
            n = Regex.Replace(n, @"\s+\d+-Cores?\b( Processor)?", "", RegexOptions.IgnoreCase);
            n = Regex.Replace(n, @"\s+(CPU|Processor)\b.*$", "");
            n = Regex.Replace(n, @"\s+(with|w/)\s+Radeon.*$", "", RegexOptions.IgnoreCase); // "... w/ Radeon Graphics" laptop chips
            n = n.Replace("AMD ", "").Replace("Intel ", "");
            // AMD: Ryzen 9 9950X3D -> R9 9950X3D, Ryzen Threadripper 7980X -> TR 7980X
            n = Regex.Replace(n, @"\bRyzen\s+Threadripper\s+(PRO\s+)?", "TR ", RegexOptions.IgnoreCase);
            n = Regex.Replace(n, @"\bRyzen\s+(AI\s+)?(\d)\b", "R$2", RegexOptions.IgnoreCase);
            // Intel: Core i7-13700K -> i7-13700K, Core Ultra 9 285K -> U9 285K, Core 5 120U -> C5 120U
            n = Regex.Replace(n, @"\bCore\s+Ultra\s+(\d)\b", "U$1", RegexOptions.IgnoreCase);
            n = Regex.Replace(n, @"\bCore\s+(i\d)\b", "$1", RegexOptions.IgnoreCase);
            n = Regex.Replace(n, @"\bCore\s+(\d)\b", "C$1", RegexOptions.IgnoreCase);
            return Regex.Replace(n, @"\s+", " ").Trim();
        }

        public static string ShortGpuName(string n)
        {
            n = n.Replace("NVIDIA ", "").Replace("GeForce ", "").Replace("AMD ", "").Replace("Intel(R) ", "").Replace("(TM)", "");
            return Regex.Replace(n, @"\s+", " ").Trim();
        }
    }
}
