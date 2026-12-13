// Raw config.json editing for the window: load, change, pretty-save (C# 5).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace OscStats
{
    public class ModuleInfo
    {
        public string Id, Title, Description, NameKey, NameHint;
        public string[] Chips;
        public ModuleInfo(string id, string title, string desc, string nameKey, string nameHint, string[] chips)
        { Id = id; Title = title; Description = desc; NameKey = nameKey; NameHint = nameHint; Chips = chips; }
    }

    public class ConfigStore
    {
        public static readonly ModuleInfo[] Known = new ModuleInfo[] {
            new ModuleInfo("fps", "FPS", "VRChat's frame rate. From SteamVR in VR, or DirectX present events on desktop (admin).",
                "fpsLabel", "Word after the number", new string[] { "{fps}", "{fpsLabel}", "{fpsAvg}", "{fpsAvg1m}", "{frametime}", "{fpsSource}" }),
            new ModuleInfo("cpu", "CPU", "Usage, temperature, power and clock of your processor.",
                "cpuName", "Shown name (auto = detected)", new string[] { "{cpuName}", "{cpu}", "{cpuTemp}", "{cpuPower}", "{cpuClock}" }),
            new ModuleInfo("gpu", "GPU", "Usage, temperature and power draw of your graphics card.",
                "gpuName", "Shown name (auto = detected)", new string[] { "{gpuName}", "{gpu}", "{gpuTemp}", "{gpuPower}" }),
            new ModuleInfo("ram", "RAM", "Memory in use, max usable, free and installed.",
                "ramName", "Shown name", new string[] { "{ramName}", "{ramUsed}", "{ramTotal}", "{ramFree}", "{ramPct}", "{ramInstalled}" }),
            new ModuleInfo("vram", "VRAM", "Graphics memory in use and total, plus memory temperature.",
                "vramName", "Shown name", new string[] { "{vramName}", "{vramUsed}", "{vramTotal}", "{vramTemp}" }),
            new ModuleInfo("vrchat", "VRChat usage", "How much CPU, GPU, RAM and VRAM VRChat itself is using. Hidden when VRChat isn't running.",
                null, null, new string[] { "{vrcCpu}", "{vrcGpu}", "{vrcRam}", "{vrcVram}" }),
            new ModuleInfo("vrctime", "VRChat play time", "How long VRChat has been open. Hidden when VRChat isn't running.",
                null, null, new string[] { "{vrcUptime}", "{vrcUptimeFull}" }),
            new ModuleInfo("steamvr", "SteamVR", "FPS of whatever game SteamVR is running, headset refresh rate and reprojection.",
                null, null, new string[] { "{vrFps}", "{hmdHz}", "{reproj}" }),
            new ModuleInfo("vd", "VD", "VD's latency (read from the Streamer's About tab), Wi-Fi ping, codec. Hidden when VD isn't streaming.",
                null, null, new string[] { "{vdLatency}", "{vdLatencySource}", "{vdPing}", "{vdCodec}", "{vdHeadset}" }),
            new ModuleInfo("spotify", "Spotify", "The song playing in Spotify. Hidden when nothing is playing.",
                null, null, new string[] { "{spotifyTitle}", "{spotifyArtist}", "{spotifyTime}" }),
            new ModuleInfo("youtube", "YouTube", "The video playing on YouTube (or YouTube Music). The tab has to be the active tab in its browser window.",
                null, null, new string[] { "{ytTitle}", "{ytChannel}", "{ytTime}" }),
            new ModuleInfo("soundcloud", "SoundCloud", "The track playing on SoundCloud. The tab has to be the active tab in its browser window.",
                null, null, new string[] { "{scTitle}", "{scArtist}", "{scTime}" }),
            new ModuleInfo("othermusic", "Other music", "TIDAL and other music apps/sites (Apple Music, Deezer, Amazon Music...). Hidden when nothing plays.",
                null, null, new string[] { "{musicTitle}", "{musicArtist}", "{musicApp}", "{musicTime}" }),
            new ModuleInfo("instance", "Instance", "The world you're in, instance type (Public, Friends+, Invite...), region and players / max.",
                null, null, new string[] { "{worldName}", "{instanceType}", "{instanceRegion}", "{instanceId}", "{players}", "{playersMax}", "{playersSoft}" }),
            new ModuleInfo("vrcvideo", "VRChat video player", "The video loaded in a world's video player (YouTube, Twitch...). Hidden when no video is loaded.",
                null, null, new string[] { "{videoTitle}", "{videoTime}", "{videoChannel}", "{videoSite}", "{videoDuration}" }),
            new ModuleInfo("time", "Clock", "The current time (format in Options).",
                null, null, new string[] { "{time}" }),
            new ModuleInfo("avatar", "Avatar height", "Your avatar's eye height in meters, from VRChat's OSC (VRChat tab). Hidden until VRChat reports it.",
                null, null, new string[] { "{avatarHeight}" }),
            new ModuleInfo("status", "Status message", "Your own status messages from the Chat tab; they take turns. Hidden when there are none.",
                null, null, new string[] { "{status}" }),
        };

        public static ModuleInfo InfoFor(string id)
        {
            foreach (ModuleInfo m in Known) if (m.Id == id) return m;
            return new ModuleInfo(id, "Custom line", "Your own text. Any {placeholder} works here.", null, null,
                new string[] { "{fps}", "{cpu}", "{cpuTemp}", "{gpu}", "{gpuTemp}", "{ramUsed}", "{vramUsed}", "{time}" });
        }

        public const string DefaultJson = @"{
  ""outputMode"": ""both"",
  ""chatboxEnabled"": true,
  ""oscIp"": ""127.0.0.1"",
  ""oscPort"": 9000,
  ""chatboxUpdateSeconds"": 2,
  ""clearChatboxOnExit"": true,
  ""fpsProcess"": ""VRChat"",
  ""gpuIndex"": 0,
  ""hideUnavailableLines"": true,
  ""keepMissingSeconds"": 10,
  ""timeFormat"": ""HH:mm"",
  ""names"": { ""cpuName"": ""auto"", ""gpuName"": ""auto"", ""fpsLabel"": ""fps"", ""ramName"": ""RAM"", ""vramName"": ""VRAM"" },
  ""libreHardwareMonitor"": { ""enabled"": true, ""url"": ""http://127.0.0.1:8085/data.json"",
    ""sensors"": { ""cpuTemp"": ""auto"", ""cpuPower"": ""auto"", ""cpuClock"": ""auto"", ""vramTemp"": ""auto"" } },
  ""modules"": [
    { ""id"": ""fps"",  ""enabled"": true,  ""chatbox"": false, ""overlay"": true, ""format"": ""{fps} {fpsLabel}"", ""overlayFormat"": ""{fps} {fpsLabel}  ({frametime} ms)  ·  avg {fpsAvg}"" },
    { ""id"": ""cpu"",  ""enabled"": true,  ""chatbox"": false, ""overlay"": true, ""format"": ""{cpuName} {cpu}% {cpuTemp}°C"", ""overlayFormat"": ""{cpuName}  {cpu}%  {cpuTemp}°C  {cpuPower}W"" },
    { ""id"": ""gpu"",  ""enabled"": true,  ""chatbox"": false, ""overlay"": true, ""format"": ""{gpuName} {gpu}% {gpuTemp}°C"", ""overlayFormat"": ""{gpuName}  {gpu}%  {gpuTemp}°C  {gpuPower}W"" },
    { ""id"": ""ram"",  ""enabled"": true,  ""chatbox"": false, ""overlay"": true, ""format"": ""{ramName} {ramUsed}/{ramTotal}GB"", ""overlayFormat"": """" },
    { ""id"": ""vram"", ""enabled"": true,  ""chatbox"": false, ""overlay"": true, ""format"": ""{vramName} {vramUsed}/{vramTotal}GB"", ""overlayFormat"": """" },
    { ""id"": ""vrchat"", ""enabled"": true, ""chatbox"": false, ""overlay"": true, ""format"": ""VRC CPU {vrcCpu}% GPU {vrcGpu}% RAM {vrcRam}G VRAM {vrcVram}G"", ""overlayFormat"": ""VRChat  CPU {vrcCpu}%  GPU {vrcGpu}%  RAM {vrcRam} GB  VRAM {vrcVram} GB"" },
    { ""id"": ""vrctime"", ""enabled"": true, ""chatbox"": false, ""overlay"": true, ""format"": ""In VRChat {vrcUptime}"", ""overlayFormat"": ""In VRChat for {vrcUptimeFull}"" },
    { ""id"": ""steamvr"", ""enabled"": false, ""chatbox"": false, ""overlay"": true, ""format"": ""SteamVR {vrFps}/{hmdHz} fps"", ""overlayFormat"": ""SteamVR  {vrFps}/{hmdHz} fps  ·  {reproj}% reprojected"" },
    { ""id"": ""vd"", ""enabled"": true, ""chatbox"": false, ""overlay"": true, ""format"": ""VD {vdLatency}ms"", ""overlayFormat"": ""VD  {vdLatency} ms ({vdLatencySource})  ·  {vdCodec}"" },
    { ""id"": ""spotify"", ""enabled"": true, ""chatbox"": false, ""overlay"": true, ""format"": ""♫ {spotifyTitle} - {spotifyArtist}"", ""overlayFormat"": ""♫ Spotify  {spotifyTitle} — {spotifyArtist}  {spotifyTime}"" },
    { ""id"": ""youtube"", ""enabled"": true, ""chatbox"": false, ""overlay"": true, ""format"": ""▶ {ytTitle}"", ""overlayFormat"": ""▶ YouTube  {ytTitle} — {ytChannel}  {ytTime}"" },
    { ""id"": ""soundcloud"", ""enabled"": true, ""chatbox"": false, ""overlay"": true, ""format"": ""♫ {scTitle} - {scArtist}"", ""overlayFormat"": ""♫ SoundCloud  {scTitle} — {scArtist}  {scTime}"" },
    { ""id"": ""othermusic"", ""enabled"": true, ""chatbox"": false, ""overlay"": true, ""format"": ""♫ {musicTitle} - {musicArtist}"", ""overlayFormat"": ""♫ {musicApp}  {musicTitle} — {musicArtist}  {musicTime}"" },
    { ""id"": ""instance"", ""enabled"": true, ""chatbox"": false, ""overlay"": true, ""format"": ""{worldName} · {instanceType} · {players}/{playersMax}"", ""overlayFormat"": ""{worldName}  ·  {instanceType} ({instanceRegion})  ·  {players}/{playersMax} players"" },
    { ""id"": ""vrcvideo"", ""enabled"": true, ""chatbox"": false, ""overlay"": true, ""format"": ""▶ {videoTitle}"", ""overlayFormat"": ""▶ {videoTitle} — {videoChannel}"" },
    { ""id"": ""time"", ""enabled"": false, ""chatbox"": false, ""overlay"": true, ""format"": ""{time}"", ""overlayFormat"": """" },
    { ""id"": ""avatar"", ""enabled"": false, ""chatbox"": false, ""overlay"": true, ""format"": ""Avatar {avatarHeight} m"", ""overlayFormat"": ""Avatar eye height {avatarHeight} m"" },
    { ""id"": ""status"", ""enabled"": true, ""chatbox"": true, ""overlay"": false, ""format"": ""{status}"", ""overlayFormat"": """" }
  ],
  ""virtualDesktop"": { ""enabled"": true },
  ""discord"": { ""voiceRpcEnabled"": false, ""muteKey"": ""Ctrl+Alt+Shift+M"", ""deafenKey"": ""Ctrl+Alt+Shift+D"", ""autoPushToTalk"": true, ""pushToTalk"": false, ""pushToTalkFollowsSteamVr"": false,
    ""popups"": true, ""popupSource"": ""none"", ""popupPort"": 42070, ""customEmotes7tv"": true,
    ""popupPlacement"": { ""attachTo"": ""hmd"", ""position"": [0.0, -0.2, -0.7], ""rotation"": [-15, 0, 0], ""widthMeters"": 0.42 },
    ""richPresence"": false, ""applicationId"": ""1577685157668724766"", ""presenceLine1"": ""{worldName}"", ""presenceLine2"": ""{instanceType} · {players}/{playersMax} · {fps} fps"" },
  ""battery"": { ""overlay"": true, ""attachTo"": ""leftHand"", ""position"": [-0.03, 0.0, 0.08], ""rotation"": [0, -90, 180], ""widthMeters"": 0.2,
    ""updateSeconds"": 5, ""lowWarning"": true, ""lowWarningPercent"": 20, ""showHeadset"": true },
  ""playspace"": { ""drag"": true, ""dragSensitivity"": 1.0, ""gravity"": false, ""gravityStrength"": 9.8, ""hideBoundary"": false, ""markCenter"": false, ""autoHeightCalibration"": false, ""floorUseBothControllers"": false, ""height"": 0.0, ""bed"": false, ""bedHeight"": 0.6, ""calibratedHeightCentimeters"": -1, ""restoreFloor"": true },
  ""vrchat"": { ""relaunch"": true, ""relaunchDelaySeconds"": 5, ""avatarHeight"": true, ""oscQuery"": true, ""autoInvite"": false, ""whitelist"": [],
    ""replyOthers"": false, ""replyMessage"": """", ""replySlot"": 0, ""promptInvites"": true, ""replyPopups"": true,
    ""heightParamOn"": false, ""heightValueMeters"": 1.6, ""irlHeight"": false },
  ""chat"": { ""holdSeconds"": 8, ""status"": { ""enabled"": true, ""everySeconds"": 10, ""messages"": [""Welcome to OSC Stats!""] } },
  ""tracking"": { ""smoothing"": true, ""hmd"": 10, ""controllers"": 10, ""trackers"": 30, ""estimateLostTrackers"": false, ""lossStrength"": 100,
    ""camera"": { ""enabled"": false, ""sendToVrchat"": true, ""knees"": true, ""calibrated"": false, ""device"": """", ""smoothing"": 50, ""yaw"": 0, ""scale"": 1.0 },
    ""calibration"": { ""enabled"": false, ""continuous"": false, ""hideTargetFromGames"": true,
      ""checkEverySeconds"": 5, ""recalibrateAboveMm"": 5, ""recalibrateAboveDegrees"": 1.0, ""quickContactCentimeters"": 6, ""referenceDevice"": """", ""targetDevice"": """" } },
  ""chatPause"": { ""enabled"": true, ""openKey"": ""Y"", ""keepMessageSeconds"": 15, ""maxPauseSeconds"": 120 },
  ""input"": { ""keyboardLayout"": 100, ""keyboardScale"": 100, ""keyboardColor"": """", ""keyboardPitch"": 0, ""keyboardYaw"": 0, ""keyboardRoll"": 0,
    ""keyboardOffset"": [0, 0, 0], ""keyboardPinned"": false },
  ""ui"": { ""closeToTray"": true, ""startMinimized"": false, ""askInstallLhm"": true, ""autoUpdates"": true, ""lightTheme"": true,
    ""colors"": { ""accent"": ""#2DD4BF"", ""background"": ""#0E1316"", ""panels"": ""#19242C"", ""text"": ""#E6EEF2"" } },
  ""overlayRendering"": { ""resolutionPercent"": 200, ""antialiasing"": 0, ""lowLatency"": false, ""desktopFps"": 60, ""desktopRenderBoost"": false, ""desktopOpenOnStartup"": true },
  ""streaming"": {
    ""channel"": """", ""chatOverlay"": true, ""attachTo"": ""hmd"",
    ""fontName"": ""Segoe UI"", ""fontSize"": 29, ""backgroundOpacity"": 55, ""heightMeters"": 0.24,
    ""popups"": { ""redeems"": false, ""follows"": false, ""subs"": false, ""bits"": false },
    ""hmd"":       { ""position"": [-0.31, -0.19, -0.72], ""rotation"": [-8, 15, 0], ""widthMeters"": 0.34 },
    ""leftHand"":  { ""position"": [0.07, 0.06, 0.14], ""rotation"": [0, 70, -45], ""widthMeters"": 0.23 },
    ""rightHand"": { ""position"": [-0.07, 0.06, 0.14], ""rotation"": [0, -70, 45], ""widthMeters"": 0.23 }
  },
  ""overlay"": {
    ""startVisible"": true, ""updateSeconds"": 1, ""attachTo"": ""hmd"", ""autoLaunchWithSteamVR"": false, ""closeWithSteamVR"": false,
    ""nowPlaying"": { ""enabled"": true, ""position"": [0.0, -0.2, -0.7], ""rotation"": [-15, 0, 0] },
    ""opacity"": 1.0, ""fontName"": ""Segoe UI"", ""fontSize"": 30, ""fontBold"": true,
    ""textColor"": ""#FFFFFF"", ""backgroundColor"": ""#B4101018"", ""pixelWidth"": 640, ""fitToText"": true, ""padding"": 18,
    ""hmd"":       { ""position"": [-0.17, -0.13, -0.55], ""rotation"": [0, 15, 0],  ""widthMeters"": 0.17 },
    ""leftHand"":  { ""position"": [0.04, -0.02, 0.07],   ""rotation"": [0, 75, -45], ""widthMeters"": 0.2 },
    ""rightHand"": { ""position"": [-0.04, -0.02, 0.07],  ""rotation"": [0, -75, 45], ""widthMeters"": 0.2 }
  }
}";

        public readonly string Path;
        public Dictionary<string, object> Root;
        bool recoveredBackup;

        public ConfigStore(string path)
        {
            Path = path;
            JavaScriptSerializer js = new JavaScriptSerializer();
            Dictionary<string, object> def = js.Deserialize<Dictionary<string, object>>(DefaultJson);
            Root = ReadConfig(js, path);
            if (Root == null)
            {
                Root = ReadConfig(js, path + ".bak");
                recoveredBackup = Root != null;
                if (recoveredBackup) Engine.Log("Recovered settings from " + path + ".bak.");
            }
            if (Root == null) Root = def;
            else
            {
                object oldUi;
                if (Root.TryGetValue("ui", out oldUi) && oldUi is Dictionary<string, object>)
                {
                    Dictionary<string, object> ui = (Dictionary<string, object>)oldUi;
                    object oldCheck;
                    if (!ui.ContainsKey("autoUpdates") && ui.TryGetValue("checkUpdates", out oldCheck) && oldCheck is bool) ui["autoUpdates"] = oldCheck;
                    ui.Remove("checkUpdates");
                }
                object oldStreaming;
                if (Root.TryGetValue("streaming", out oldStreaming) && oldStreaming is Dictionary<string, object>)
                    ((Dictionary<string, object>)oldStreaming).Remove("twitchClientId");

                var music = Section("overlay.nowPlaying");
                foreach (string axis in new[] { "position", "rotation" })
                {
                    var oldPose = Get("discord.popupPlacement." + axis) as ArrayList;
                    if (!music.ContainsKey(axis) && oldPose != null && oldPose.Count == 3) music[axis] = oldPose.Clone();
                }
            }
            // fill anything missing (e.g. older config without "modules") from the defaults
            Merge(Root, def);
            if (!(Root["modules"] is ArrayList)) Root["modules"] = def["modules"];
            // add any built-in card the user's config doesn't have yet (switched off)
            foreach (object dm in (ArrayList)def["modules"])
            {
                Dictionary<string, object> dd = (Dictionary<string, object>)dm;
                bool has = false;
                foreach (object um in Modules)
                {
                    Dictionary<string, object> ud = um as Dictionary<string, object>;
                    object id;
                    if (ud != null && ud.TryGetValue("id", out id) && Equals(id, dd["id"])) { has = true; break; }
                }
                if (!has) Modules.Add(dd); // keeps its default on/off
            }
        }

        static Dictionary<string, object> ReadConfig(JavaScriptSerializer serializer, string path)
        {
            try { return serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8)); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        static void Merge(Dictionary<string, object> target, Dictionary<string, object> def)
        {
            foreach (KeyValuePair<string, object> kv in def)
            {
                object cur;
                if (!target.TryGetValue(kv.Key, out cur)) target[kv.Key] = kv.Value;
                else if (cur is Dictionary<string, object> && kv.Value is Dictionary<string, object>)
                    Merge((Dictionary<string, object>)cur, (Dictionary<string, object>)kv.Value);
            }
        }

        // ---- path helpers: "overlay.hmd.widthMeters"
        public Dictionary<string, object> Section(string path)
        {
            Dictionary<string, object> cur = Root;
            if (string.IsNullOrEmpty(path)) return cur;
            foreach (string part in path.Split('.'))
            {
                object o;
                if (!cur.TryGetValue(part, out o) || !(o is Dictionary<string, object>))
                { o = new Dictionary<string, object>(); cur[part] = o; }
                cur = (Dictionary<string, object>)o;
            }
            return cur;
        }

        static void SplitPath(string path, out string section, out string key)
        {
            int i = path.LastIndexOf('.');
            section = i < 0 ? "" : path.Substring(0, i);
            key = i < 0 ? path : path.Substring(i + 1);
        }

        public object Get(string path)
        {
            string s, k; SplitPath(path, out s, out k);
            object o; return Section(s).TryGetValue(k, out o) ? o : null;
        }
        public void Set(string path, object value) { string s, k; SplitPath(path, out s, out k); Section(s)[k] = value; }

        public string GetStr(string path, string def) { object o = Get(path); return o == null ? def : Convert.ToString(o, CultureInfo.InvariantCulture); }
        public bool GetBool(string path, bool def) { object o = Get(path); return o is bool ? (bool)o : def; }
        public double GetNum(string path, double def)
        {
            object o = Get(path);
            try { return o == null ? def : Convert.ToDouble(o, CultureInfo.InvariantCulture); } catch { return def; }
        }

        public ArrayList Modules { get { return (ArrayList)Root["modules"]; } }

        // ---- save with readable formatting
        public void Save()
        {
            StringBuilder sb = new StringBuilder();
            Write(sb, Root, 0);
            sb.Append('\n');
            string content = sb.ToString();
            if (!recoveredBackup && File.Exists(Path) && File.ReadAllText(Path, Encoding.UTF8) == content) return;
            string tmp = Path + ".tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            if (File.Exists(Path)) File.Replace(tmp, Path, recoveredBackup ? null : Path + ".bak");
            else File.Move(tmp, Path);
            recoveredBackup = false;
        }

        static bool IsSimple(object o)
        {
            if (o is Dictionary<string, object>) return false;
            if (o is IEnumerable && !(o is string))
            {
                foreach (object x in (IEnumerable)o) if (!IsSimple(x)) return false;
            }
            return true;
        }

        static void Write(StringBuilder sb, object o, int indent)
        {
            if (o == null) { sb.Append("null"); return; }
            if (o is string) { WriteString(sb, (string)o); return; }
            if (o is bool) { sb.Append((bool)o ? "true" : "false"); return; }
            if (o is Dictionary<string, object>)
            {
                Dictionary<string, object> d = (Dictionary<string, object>)o;
                bool inline = indent >= 2 * 2 && IsFlat(d); // small leaf objects on one line
                if (d.Count == 0) { sb.Append("{}"); return; }
                sb.Append(inline ? "{ " : "{\n");
                int i = 0;
                foreach (KeyValuePair<string, object> kv in d)
                {
                    if (!inline) sb.Append(' ', indent + 2);
                    WriteString(sb, kv.Key); sb.Append(": ");
                    Write(sb, kv.Value, indent + 2);
                    if (++i < d.Count) sb.Append(inline ? ", " : ",\n");
                }
                if (inline) sb.Append(" }"); else { sb.Append('\n'); sb.Append(' ', indent); sb.Append('}'); }
                return;
            }
            if (o is IEnumerable)
            {
                List<object> items = new List<object>();
                foreach (object x in (IEnumerable)o) items.Add(x);
                if (items.Count == 0) { sb.Append("[]"); return; }
                if (IsSimple(o))
                {
                    sb.Append('[');
                    for (int i = 0; i < items.Count; i++) { if (i > 0) sb.Append(", "); Write(sb, items[i], indent); }
                    sb.Append(']');
                    return;
                }
                sb.Append("[\n");
                for (int i = 0; i < items.Count; i++)
                {
                    sb.Append(' ', indent + 2);
                    Write(sb, items[i], indent + 2 + 100); // +100 => objects in arrays go inline
                    if (i < items.Count - 1) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append(' ', indent); sb.Append(']');
                return;
            }
            sb.Append(Convert.ToString(o, CultureInfo.InvariantCulture));
        }

        static bool IsFlat(Dictionary<string, object> d)
        {
            foreach (object v in d.Values) if (v is Dictionary<string, object>) return false;
            return true;
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4")); else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
