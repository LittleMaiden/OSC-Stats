// Config, OSC chatbox sender and template formatter for OSC Stats (C# 5).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace OscStats
{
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

    public class Config
    {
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
        public bool DiscordAutoPtt = true, DiscordManualPtt = false, DiscordPttFollowsSteamVr = false;
        public bool DiscordPopups = true, DiscordForwardXs = false;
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
        public bool BatteryHideBack = true;   // fully see-through when seen from behind

        // Tracking tab: OpenVR-SmoothTracking strength per device type (0-100)
        public bool SmoothingOn = true;
        public int SmoothHmd = 30, SmoothControllers = 10, SmoothTrackers = 30;
        // Tracking tab: space calibration (target tracking system -> headset's system)
        public bool CalEnabled = false, CalContinuous = false, CalHideTarget = true;
        public int CalCheckSeconds = 5;                       // continuous: how often it checks
        public bool LossPrediction = false;
        public int LossStrength = 100;   // 0 = lost trackers stay where they were, 100 = they fully follow you                   // estimate where trackers are while they've lost tracking
        // colors (window + SteamVR panel)
        public string ColAccent = Theme.DefAccent, ColBg = Theme.DefBg, ColCard = Theme.DefCard, ColText = Theme.DefText;
        public bool CheckUpdates = true;
        // Chat tab: speech to text, translator, status messages
        public bool ChatListen = false, ChatToChatbox = true, Translate = false, StatusOn = true;
        public string ChatEngine = "auto", ChatLanguage = "en-US", ChatOutput = "both";
        public string ChatMic = "";   // "" = Windows' default microphone
        // Playspace tab
        public bool DragEnabled = true, GravityOn = true, HideBoundary = false, MarkCenter = false;
        public double DragSensitivity = 1.0, Gravity = 9.8, BoundaryFadeBefore = 0.7;
        public double SpaceHeight = 0;   // metres you're raised (negative = lowered)
        public bool BedOn = false;       // lying in bed: you're lowered by the bed's height, so the bed is the game's floor
        public double BedHeight = 0.6;   // metres from the floor to the top of the bed
        // VRChat tab
        public bool VrcRelaunch = true, VrcAvatarOsc = true, VrcAutoInvite = false, VrcReplyOthers = false, VrcAcceptInvites = false;
        public int VrcRelaunchDelay = 5, VrcReplySlot = 0;
        // avatar height through the avatar's own height/scale parameter (VRChat's scaling can't be set from outside)
        public bool VrcHeightOn = false; public string VrcHeightParam = "auto"; public double VrcHeightValue = 0.5;
        public List<string> VrcWhitelist = new List<string>();        public double SpeechHoldSeconds = 8;
        public double SpeechMinConfidence = 0.5;          // offline engine: drop guesses below this (0..0.9)
        public bool SpeechAutoGain = true;                // boost a quiet microphone
        public List<string> SpeechPhrases = new List<string>();   // your own words / phrases
        public string TransProvider = "mymemory", TransKey = "", TransServer = "", TransFrom = "auto", TransTo = "en";
        public int StatusSeconds = 10;
        public List<string> StatusMessages = new List<string>();
        public double CalRecalMm = 10, CalRecalDeg = 1.0;     // continuous: recalibrate when it's further off than this
        public string CalRefSerial = "", CalTargetSerial = "", CalTargetSystem = "";
        public double[] CalT, CalQ;   // translation (m), rotation quaternion w,x,y,z; null = not calibrated
        // per device (by serial): shown on the battery overlay, and your own name for it
        public Dictionary<string, bool> BatteryDeviceShow = new Dictionary<string, bool>();
        public Dictionary<string, string> BatteryDeviceName = new Dictionary<string, string>();
        public Placement PopupPlacement = DefaultPopupPlacement();
        public static Placement DefaultPopupPlacement() { return new Placement(0f, -0.2f, -0.7f, -15f, 0f, 0f, 0.42f); }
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
        public string TextColor = "#FFFFFF";
        public string BackgroundColor = "#B4101018";
        public int PixelWidth = 640;
        public bool OverlayFitToText = true;
        public bool OverlayHideBack = true;   // invisible when seen from behind
        public int OverlayPadding = -1;   // -1 = automatic (60% of the font size)
        public bool SteamVRAutoLaunch = false;
        public int AutoLaunchSynced = -1; // last "start with SteamVR" value seen in SteamVR: -1 never, 0 off, 1 on

        public bool ChatboxEnabled { get { return OutputMode == "chatbox" || OutputMode == "both"; } }
        public bool OverlayEnabled { get { return OutputMode == "overlay" || OutputMode == "both"; } }

        public class Placement
        {
            public float X, Y, Z, Pitch, Yaw, Roll, Width;
            public Placement(float x, float y, float z, float pitch, float yaw, float roll, float width)
            { X = x; Y = y; Z = z; Pitch = pitch; Yaw = yaw; Roll = roll; Width = width; }
        }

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
            c.OscIp = Str(d, "oscIp", c.OscIp);
            c.OscPort = (int)Num(d, "oscPort", c.OscPort);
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
                c.DiscordAutoPtt = Bool(dc, "autoPushToTalk", c.DiscordAutoPtt);
                c.DiscordManualPtt = Bool(dc, "pushToTalk", c.DiscordManualPtt);
                c.DiscordPttFollowsSteamVr = Bool(dc, "pushToTalkFollowsSteamVr", c.DiscordPttFollowsSteamVr);
                c.DiscordPopups = Bool(dc, "popups", c.DiscordPopups);
                c.DiscordForwardXs = Bool(dc, "forwardToXsOverlay", c.DiscordForwardXs);
                c.DiscordPopupPort = (int)Num(dc, "popupPort", c.DiscordPopupPort);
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
                c.BatteryHideBack = Bool(bt, "hideBack", c.BatteryHideBack);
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
                c.DragSensitivity = Math.Max(0.1, Math.Min(12, Num(ps, "dragSensitivity", c.DragSensitivity)));
                c.GravityOn = Bool(ps, "gravity", c.GravityOn);
                c.Gravity = Math.Max(0.5, Math.Min(30, Num(ps, "gravityStrength", c.Gravity)));
                c.HideBoundary = Bool(ps, "hideBoundary", c.HideBoundary);
                c.MarkCenter = Bool(ps, "markCenter", c.MarkCenter);
                c.SpaceHeight = Math.Max(-2, Math.Min(2, Num(ps, "height", c.SpaceHeight)));
                c.BedOn = Bool(ps, "bed", c.BedOn);
                c.BedHeight = Math.Max(0, Math.Min(1.5, Num(ps, "bedHeight", c.BedHeight)));
                c.BoundaryFadeBefore = Num(ps, "boundaryFadeBefore", c.BoundaryFadeBefore);
            }

            if (d.TryGetValue("vrchat", out o) && o is Dictionary<string, object>)
            {
                Dictionary<string, object> vc = (Dictionary<string, object>)o;
                c.VrcRelaunch = Bool(vc, "relaunch", c.VrcRelaunch);
                c.VrcRelaunchDelay = Math.Max(0, Math.Min(60, (int)Num(vc, "relaunchDelaySeconds", c.VrcRelaunchDelay)));
                c.VrcAvatarOsc = Bool(vc, "avatarHeight", c.VrcAvatarOsc);
                c.VrcAutoInvite = Bool(vc, "autoInvite", c.VrcAutoInvite);
                c.VrcReplyOthers = Bool(vc, "replyOthers", c.VrcReplyOthers);
                c.VrcReplySlot = Math.Max(0, Math.Min(11, (int)Num(vc, "replySlot", c.VrcReplySlot)));
                c.VrcAcceptInvites = Bool(vc, "acceptInvites", c.VrcAcceptInvites);
                c.VrcWhitelist = Lines(vc, "whitelist");
                c.VrcHeightOn = Bool(vc, "heightParamOn", c.VrcHeightOn);
                c.VrcHeightParam = Str(vc, "heightParam", c.VrcHeightParam).Trim();
                c.VrcHeightValue = Math.Max(0, Math.Min(1, Num(vc, "heightValue", c.VrcHeightValue)));
            }

            if (d.TryGetValue("chat", out o) && o is Dictionary<string, object>)
            {
                Dictionary<string, object> ch = (Dictionary<string, object>)o;
                c.ChatListen = Bool(ch, "listen", c.ChatListen);
                c.ChatEngine = Str(ch, "engine", c.ChatEngine);
                c.ChatLanguage = Str(ch, "language", c.ChatLanguage);
                c.ChatMic = Str(ch, "microphone", c.ChatMic);
                c.ChatToChatbox = Bool(ch, "toChatbox", c.ChatToChatbox);
                c.SpeechHoldSeconds = Math.Max(2, Math.Min(60, Num(ch, "holdSeconds", c.SpeechHoldSeconds)));
                c.SpeechMinConfidence = Math.Max(0, Math.Min(0.9, Num(ch, "minConfidence", c.SpeechMinConfidence)));
                c.SpeechAutoGain = Bool(ch, "autoGain", c.SpeechAutoGain);
                c.SpeechPhrases = Lines(ch, "phrases");
                c.ChatOutput = Str(ch, "output", c.ChatOutput);
                c.Translate = Bool(ch, "translate", c.Translate);
                c.TransProvider = Str(ch, "provider", c.TransProvider);
                c.TransKey = Str(ch, "apiKey", c.TransKey);
                c.TransServer = Str(ch, "server", c.TransServer);
                c.TransFrom = Str(ch, "from", c.TransFrom);
                c.TransTo = Str(ch, "to", c.TransTo);
                object so;
                if (ch.TryGetValue("status", out so) && so is Dictionary<string, object>)
                {
                    Dictionary<string, object> st = (Dictionary<string, object>)so;
                    c.StatusOn = Bool(st, "enabled", c.StatusOn);
                    c.StatusSeconds = Math.Max(3, Math.Min(600, (int)Num(st, "everySeconds", c.StatusSeconds)));
                    c.StatusMessages = Lines(st, "messages");
                }
            }

            if (d.TryGetValue("ui", out o) && o is Dictionary<string, object>)
            {
                Dictionary<string, object> ui = (Dictionary<string, object>)o;
                c.CheckUpdates = Bool(ui, "checkUpdates", c.CheckUpdates);
                object co2;
                if (ui.TryGetValue("colors", out co2) && co2 is Dictionary<string, object>)
                {
                    Dictionary<string, object> col = (Dictionary<string, object>)co2;
                    c.ColAccent = Str(col, "accent", c.ColAccent); c.ColBg = Str(col, "background", c.ColBg);
                    c.ColCard = Str(col, "panels", c.ColCard); c.ColText = Str(col, "text", c.ColText);
                }
            }

            if (d.TryGetValue("tracking", out o) && o is Dictionary<string, object>)
            {
                Dictionary<string, object> tr = (Dictionary<string, object>)o;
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
                    c.CalRefSerial = Str(cal, "referenceDevice", "");
                    c.CalTargetSerial = Str(cal, "targetDevice", "");
                    c.CalTargetSystem = Str(cal, "targetSystem", "");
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
                    if (Bool(m, "chatbox", true) && fmt.Length > 0) c.ChatboxTemplate.Add(fmt);
                    if (Bool(m, "overlay", true) && ofmt.Length > 0) c.OverlayTemplate.Add(ofmt);
                }
            }

            if (d.TryGetValue("overlay", out o) && o is Dictionary<string, object>)
            {
                Dictionary<string, object> ov = (Dictionary<string, object>)o;
                c.OverlayStartVisible = Bool(ov, "startVisible", c.OverlayStartVisible);
                c.OverlaySeconds = Math.Max(0.25, Num(ov, "updateSeconds", c.OverlaySeconds));
                c.OverlayAttach = Str(ov, "attachTo", c.OverlayAttach);
                c.OverlayOpacity = (float)Num(ov, "opacity", c.OverlayOpacity);
                c.FontName = Str(ov, "fontName", c.FontName);
                c.FontSize = (float)Num(ov, "fontSize", c.FontSize);
                c.FontBold = Bool(ov, "fontBold", c.FontBold);
                c.TextColor = Str(ov, "textColor", c.TextColor);
                c.BackgroundColor = Str(ov, "backgroundColor", c.BackgroundColor);
                c.PixelWidth = Math.Max(128, (int)Num(ov, "pixelWidth", c.PixelWidth));
                c.OverlayFitToText = Bool(ov, "fitToText", c.OverlayFitToText);
                c.OverlayHideBack = Bool(ov, "hideBack", c.OverlayHideBack);
                c.OverlayPadding = (int)Num(ov, "padding", c.OverlayPadding);
                c.SteamVRAutoLaunch = Bool(ov, "autoLaunchWithSteamVR", c.SteamVRAutoLaunch);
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
    public class OscSender : IDisposable
    {
        UdpClient udp = new UdpClient();
        string ip; int port;
        public OscSender(string ip, int port) { this.ip = ip; this.port = port; }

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
            byte[] pkt = ms.ToArray();
            try { udp.Send(pkt, pkt.Length, ip, port); } catch { }
        }

        // /chatbox/typing <bool>: the "..." bubble over your head
        public void Typing(bool on)
        {
            MemoryStream ms = new MemoryStream();
            WriteStr(ms, Encoding.ASCII.GetBytes("/chatbox/typing"));
            WriteStr(ms, Encoding.ASCII.GetBytes(on ? ",T" : ",F"));
            byte[] pkt = ms.ToArray();
            try { udp.Send(pkt, pkt.Length, ip, port); } catch { }
        }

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
