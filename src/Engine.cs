// Background stats engine: samples hardware/FPS and drives the chatbox + SteamVR overlay (C# 5).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Principal;
using System.Threading;

namespace OscStats
{
    public class Engine
    {
        public readonly string BaseDir, CfgPath;

        // ---- state for the UI (read from the UI thread)
        public volatile string ChatboxPreview = "";
        public volatile string OverlayPreview = "";
        public volatile bool VrConnected, LhmConnected, DesktopFpsOn, OverlayVisible;
        public volatile string VrchatStatus = "Not running";
        public volatile string CpuName = "", GpuName = "";
        public volatile string ConfigError = null;
        public volatile string SteamVrFps = null;
        public volatile string ChatPauseStatus = null;   // null = not paused
        public volatile string VdStatus = null;          // null = Virtual Desktop support off
        public volatile int SteamVrAutoLaunch = -1;
        // Discord (keybind-based): the window sends "discord:mute", "discord:deafen", "discord:reset", "discord:ptt:1" / ":0"
        public readonly DiscordControl Discord = new DiscordControl();
        public readonly DiscordPopups Popups = new DiscordPopups();
        public readonly RichPresence Presence = new RichPresence();

        // ---- SteamVR devices' battery: the Devices tab list, the battery overlay and low-battery popups
        public volatile List<VrDevice> DeviceList = new List<VrDevice>();
        public volatile bool BatteryOverlayShown;
        public volatile string UpdateStatus = "Checks GitHub for a newer OSC Stats version";
        public volatile bool UpdatePromptVisible;
        public volatile string UpdatePromptTag = "", UpdatePromptNotes = "";
        volatile bool batteryToggleRequest;
        public void ToggleBatteryOverlay() { batteryToggleRequest = true; }
        DateTime nextBattery = DateTime.MinValue;
        readonly HashSet<string> lowWarned = new HashSet<string>();

        void UpdateDevices(VrOverlay vr, Config c)
        {
            if (!vr.Connected) { if (DeviceList.Count > 0) DeviceList = new List<VrDevice>(); BatteryOverlayShown = false; return; }
            if (DateTime.Now < nextBattery) return;
            nextBattery = DateTime.Now.AddSeconds(c.BatterySeconds);   // the overlay only redraws when something changed
            List<VrDevice> all;
            try { all = Devices.Read(); } catch { return; }
            // your own names and per-device on/off (Devices tab); the headset's default follows "Include the headset"
            foreach (VrDevice d in all)
            {
                d.DefaultName = d.Name;
                string nm; bool on;
                if (c.BatteryDeviceName.TryGetValue(d.Key, out nm)) d.Name = nm;
                d.Show = c.BatteryDeviceShow.TryGetValue(d.Key, out on) ? on : (c.BatteryShowHeadset || d.Kind != "headset");
            }
            DeviceList = all;
            List<VrDevice> shown = all.FindAll(delegate (VrDevice d) { return d.Show && d.HasBattery; });
            try { vr.UpdateBattery(shown); } catch (Exception e) { Log("Battery overlay: " + e.Message); }
            BatteryOverlayShown = vr.BatteryVisible && shown.Count > 0;
            // low battery: one popup per device until it's charged again
            if (c.BatteryLowWarning <= 0) return;
            foreach (VrDevice d in all)
            {
                string key = d.Serial + "|" + d.Name;
                if (!d.HasBattery) continue;
                if (d.Charging || d.Percent > c.BatteryLowWarning + 5) { lowWarned.Remove(key); continue; }
                if (d.Percent <= c.BatteryLowWarning && lowWarned.Add(key))
                {
                    Log("Low battery: " + d.Name + " " + d.Percent + "%.");
                    Popup p = new Popup { Title = "Low battery", Content = d.Name + " is at " + d.Percent + "%", Seconds = 6 };
                    lock (Popups.Incoming) Popups.Incoming.Enqueue(p);
                }
            }
        }

        public readonly Calibrator Calibration = new Calibrator();
        public readonly ChatFeatures Chat = new ChatFeatures();
        public readonly Playspace Space = new Playspace();
        public readonly VrcFeatures Vrc = new VrcFeatures();
        DateTime nextMicScan; List<string> micNames = new List<string>();
        DateTime nextFriendScan;
        int friendScanBusy;
        volatile List<KeyValuePair<string, string>> dashFriends = new List<KeyValuePair<string, string>>();
        volatile string dashFriendsStatus = "Open the list to load your VRChat friends";
        string dashFriendUser = "";

        // a popup in VR (same style as Discord's), e.g. for the VRChat tab
        public void PopupNote(string title, string text)
        {
            System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
            string inner = js.Serialize(new Dictionary<string, object> { { "title", title }, { "content", text }, { "timeout", 6 } });
            Popups.Handle(js.Serialize(new Dictionary<string, object> { { "command", "SendNotification" }, { "jsonData", inner } }), false);
        }
        int boundaryApplied = -1;   // last "hide the boundary" value applied (-1 = not yet)

        // the boundary visual: only changed when you flip the switch (restores what you had before)
        void ApplyBoundary(Config c)
        {
            int want = c.HideBoundary ? 1 : 0;
            if (want == boundaryApplied) return;
            bool first = boundaryApplied < 0;
            boundaryApplied = want;
            try
            {
                if (want == 1)
                {
                    float cur = Playspace.BoundaryFade();
                    if (cur > 0.01f) UiRequests.Enqueue("boundaryFadeBefore:" + cur.ToString(CultureInfo.InvariantCulture));
                    Playspace.SetBoundaryFade(0f);
                    Log("Boundary visual hidden.");
                }
                else if (!first)
                {
                    Playspace.SetBoundaryFade((float)Math.Max(0.1, c.BoundaryFadeBefore));
                    Log("Boundary visual back on.");
                }
            }
            catch (Exception e) { Log("Couldn't change the boundary: " + e.Message); boundaryApplied = -1; }
        }
        string pendingSay; bool typingSent;
        bool calWasConnected;

        // ---- OpenVR-SmoothTracking: send the 3 smoothing values to its driver whenever they (or the controllers) change
        string lastSmoothing;
        DateTime nextSmoothCheck = DateTime.MinValue;
        public volatile string SmoothingStatus = "";

        void UpdateSmoothing(VrOverlay vr, Config c)
        {
            if (!vr.Connected) { lastSmoothing = null; SmoothingStatus = "SteamVR isn't running"; return; }
            if (!c.SmoothingOn) { lastSmoothing = null; SmoothingStatus = "Off (OSC Stats leaves the smoothing as it is)"; return; }
            if (DateTime.Now < nextSmoothCheck) return;
            nextSmoothCheck = DateTime.Now.AddSeconds(1);
            if (!SmoothTracking.DriverInstalled) { SmoothingStatus = "OpenVR-SmoothTracking driver not installed"; return; }
            int left = -1, right = -1;
            try
            {
                uint l = Valve.VR.OpenVR.System.GetTrackedDeviceIndexForControllerRole(Valve.VR.ETrackedControllerRole.LeftHand);
                uint r = Valve.VR.OpenVR.System.GetTrackedDeviceIndexForControllerRole(Valve.VR.ETrackedControllerRole.RightHand);
                if (l != Valve.VR.OpenVR.k_unTrackedDeviceIndexInvalid) left = (int)l;
                if (r != Valve.VR.OpenVR.k_unTrackedDeviceIndexInvalid) right = (int)r;
            }
            catch { }
            // like SmoothTracking's own app: only send once both controllers are known (the driver needs their indexes)
            if (left < 0 || right < 0) { if (lastSmoothing == null) SmoothingStatus = "Waiting for both controllers to turn on"; return; }
            string sig = c.SmoothHmd + "," + c.SmoothControllers + "," + c.SmoothTrackers + "," + left + "," + right;
            if (sig == lastSmoothing) return;
            try
            {
                SmoothTracking.Send(c.SmoothHmd, c.SmoothControllers, c.SmoothTrackers, left, right);
                SmoothTracking.WriteIni(c.SmoothHmd, c.SmoothControllers, c.SmoothTrackers);
                lastSmoothing = sig;
                SmoothingStatus = "Applied: HMD " + c.SmoothHmd + ", controllers " + c.SmoothControllers + ", trackers " + c.SmoothTrackers;
                Log("Smooth tracking set: HMD " + c.SmoothHmd + ", controllers " + c.SmoothControllers + ", trackers " + c.SmoothTrackers + ".");
            }
            catch (Exception e) { SmoothingStatus = "Couldn't reach the SmoothTracking driver (" + e.Message + ")"; }
        }

        DateTime nextPopupRetry = DateTime.MinValue;
        void ApplyPopups(Config c)
        {
            Popups.ForwardToXsOverlay = c.DiscordForwardXs;
            PopupMedia.LookupCustom = c.PopupEmoteLookup;
            if (c.DiscordPopups) Popups.Start(c.DiscordPopupPort); else Popups.Stop();
            nextPopupRetry = DateTime.Now.AddSeconds(10);
        }
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> EngineRequests = new System.Collections.Concurrent.ConcurrentQueue<string>();
        bool uiPtt;      // SteamVR's "start with SteamVR" for OSC Stats: -1 unknown, 0 off, 1 on
        int lastSavedCalibratedHeight = int.MinValue;
        // settings changes clicked in the SteamVR dashboard panel, applied by the window (it owns config.json)
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> UiRequests = new System.Collections.Concurrent.ConcurrentQueue<string>();
        VdSampler vd = new VdSampler();
        volatile bool pauseToggleRequest;
        public void TogglePauseForChat() { pauseToggleRequest = true; }
        volatile int bindingsRequest;   // 0 none, 1 open on desktop, 2 open in VR
        public void OpenBindings(bool onDesktop) { bindingsRequest = onDesktop ? 1 : 2; }

        // ---- commands from the UI
        public volatile bool ChatboxOn = true;
        volatile int overlayRequest = -1;  // -1 none, 0 hide, 1 show
        volatile bool cycleRequest;

        volatile bool quit;
        Thread thread;

        public Engine(string baseDir)
        {
            BaseDir = baseDir;
            CfgPath = Path.Combine(baseDir, "config.json");
            Vrc.Notify = (title, text) => { try { PopupNote(title, text); } catch { } };
        }

        public void SetOverlayVisible(bool v) { overlayRequest = v ? 1 : 0; }
        public void CycleOverlayPosition() { cycleRequest = true; }

        public void Start()
        {
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "OscStatsEngine";
            thread.Start();
        }

        public void Stop()
        {
            quit = true;
            if (thread != null) thread.Join(4000);
        }

        public static void Log(string s) { Console.WriteLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s); }

        public static bool IsAdmin()
        {
            return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        }

        void Run()
        {
            Config cfg;
            try { cfg = Config.Load(CfgPath); }
            catch (Exception e) { ConfigError = e.Message; Log("Could not read config.json: " + e.Message); cfg = Config.Defaults(); }
            DateTime cfgTime = File.Exists(CfgPath) ? File.GetLastWriteTimeUtc(CfgPath) : DateTime.MinValue;

            CpuRamSampler cpuRam = new CpuRamSampler();
            GpuSampler gpu = new GpuSampler(cfg.GpuIndex);
            OscSender osc = new OscSender(cfg.OscIp, cfg.OscPort);
            LhmSampler lhm = new LhmSampler(cfg.LhmUrl);
            VrOverlay vr = new VrOverlay(BaseDir);
            vr.Visible = cfg.OverlayStartVisible && cfg.OverlayEnabled;
            vr.Attach = cfg.OverlayAttach;
            vr.BatteryVisible = cfg.BatteryOverlay;
            vr.ApplyConfig(cfg);
            Calibration.LoadProfile(cfg);
            Calibration.SaveProfile = delegate (string json) { UiRequests.Enqueue("calibration:" + json); };
            Chat.Apply(cfg);
            vd.Enabled = cfg.VdEnabled;
            vd.Start();
            if (!nowPlayingStarted) { nowPlayingStarted = true; nowPlaying.Start(); vrcVideo.Start(); Presence.Start(); }
            ChatGuard guard = new ChatGuard();
            guard.Apply(cfg);
            Discord.Apply(cfg);
            ApplyPopups(cfg);
            CpuName = cpuRam.CpuName; GpuName = gpu.GpuName;

            if (IsAdmin() && EtwFps.Start()) Log("Desktop FPS tracking on.");
            else Log("Desktop FPS tracking off (" + (IsAdmin() ? EtwFps.Error : "restart as administrator to enable it") + "). VR FPS still works.");
            DesktopFpsOn = EtwFps.Running;
            Log("CPU: " + cpuRam.CpuName + "   GPU: " + gpu.GpuName);

            DateTime nextChat = DateTime.MinValue, nextOverlay = DateTime.MinValue, nextSample = DateTime.MinValue;
            Dictionary<string, string> values = new Dictionary<string, string>();
            bool chatboxShowing = false, lastChatboxOn = true;

            try
            {
                while (!quit)
                {
                    // hot-reload config (the UI saves to config.json)
                    try
                    {
                        DateTime t = File.Exists(CfgPath) ? File.GetLastWriteTimeUtc(CfgPath) : DateTime.MinValue;
                        if (t != cfgTime)
                        {
                            cfgTime = t;
                            Thread.Sleep(100);
                            Config n = Config.Load(CfgPath);
                            if (n.OscIp != cfg.OscIp || n.OscPort != cfg.OscPort) { osc.Dispose(); osc = new OscSender(n.OscIp, n.OscPort); }
                            if (n.OverlayAttach != cfg.OverlayAttach) vr.Attach = n.OverlayAttach;
                            if (n.BatteryOverlay != cfg.BatteryOverlay) vr.BatteryVisible = n.BatteryOverlay;
                            nextBattery = DateTime.MinValue;
                            if (n.LhmUrl != cfg.LhmUrl) lhm = new LhmSampler(n.LhmUrl);
                            bool overlayWasOn = cfg.OverlayEnabled;
                            if (n.SteamVRAutoLaunch != cfg.SteamVRAutoLaunch && vr.Connected && n.SteamVRAutoLaunch != vr.AutoLaunch)
                                vr.SetAutoLaunch(n.SteamVRAutoLaunch);
                            vr.Dash.Dirty = true;
                            cfg = n;
                            vr.ApplyConfig(cfg);
                            Calibration.LoadProfile(cfg);
                            Chat.Apply(cfg);
                            guard.Apply(cfg);
                            Discord.Apply(cfg);
                            ApplyPopups(cfg);
                            vd.Enabled = cfg.VdEnabled;
                            if (!cfg.OverlayEnabled) vr.SetVisible(false);
                            else if (!overlayWasOn) vr.SetVisible(true);
                            nextSample = nextOverlay = DateTime.MinValue;
                            ConfigError = null;
                        }
                    }
                    catch (Exception e) { ConfigError = e.Message; }

                    vr.TryConnect(); vr.Poll(); // always: SteamVR FPS works even when the overlay is off
                    try { vr.UpdateBackface(); } catch { }
                    VrConnected = vr.Connected;

                    // commands: keybinds + UI
                    int req = overlayRequest;
                    if (req >= 0) { overlayRequest = -1; vr.SetVisible(req == 1); }
                    if (vr.ToggleOverlayPressed) { vr.ToggleOverlayPressed = false; vr.SetVisible(!vr.Visible); Log("Overlay " + (vr.Visible ? "shown" : "hidden")); }
                    if (cycleRequest || vr.CycleAttachPressed) { cycleRequest = false; vr.CycleAttachPressed = false; vr.CycleAttach(); Log("Overlay attached to " + vr.Attach); }
                    if (vr.ToggleChatboxPressed) { vr.ToggleChatboxPressed = false; ChatboxOn = !ChatboxOn; }
                    if (vr.ToggleBatteryPressed || batteryToggleRequest)
                    {
                        vr.ToggleBatteryPressed = false; batteryToggleRequest = false;
                        vr.BatteryVisible = !vr.BatteryVisible; nextBattery = DateTime.MinValue;
                        Log("Battery overlay " + (vr.BatteryVisible ? "shown" : "hidden"));
                    }
                    UpdateDevices(vr, cfg);
                    UpdateSmoothing(vr, cfg);
                    if (vr.Connected) { Space.Start(vr, () => cfg); ApplyBoundary(cfg); }
                    int calibratedHeight = Space.CalibratedHeightCentimeters;
                    if (calibratedHeight >= 50 && calibratedHeight != lastSavedCalibratedHeight)
                    {
                        lastSavedCalibratedHeight = calibratedHeight;
                        UiRequests.Enqueue("playspace:calibratedHeight:" + calibratedHeight);
                    }
                    Vrc.Start(() => cfg, () => vrcVideo.Instance, () => VrchatStatus);
                    if (vr.Connected) { calWasConnected = true; try { Calibration.Tick(cfg); } catch (Exception e) { Calibration.Status = "Calibration error: " + e.Message; } }
                    else if (calWasConnected) { calWasConnected = false; Calibration.Reset(); Calibration.Status = "SteamVR isn't running"; }
                    // Discord: window buttons, SteamVR buttons, push-to-talk, auto push-to-talk in VR
                    string er;
                    while (EngineRequests.TryDequeue(out er))
                    {
                        if (er == "discord:mute") Discord.ToggleMute();
                        else if (er == "discord:deafen") Discord.ToggleDeafen();
                        else if (er == "discord:reset") Discord.ResetState();
                        else if (er == "discord:ptt:set:1") Discord.SetPushToTalk(true);
                        else if (er == "discord:ptt:set:0") Discord.SetPushToTalk(false);
                        else if (er == "discord:ptt:1") uiPtt = true;
                        else if (er == "discord:ptt:0") uiPtt = false;
                    }
                    if (vr.DiscordMutePressed) { vr.DiscordMutePressed = false; Discord.ToggleMute(); }
                    if (vr.DiscordDeafenPressed) { vr.DiscordDeafenPressed = false; Discord.ToggleDeafen(); }
                    if (vr.DiscordPresencePressed) { vr.DiscordPresencePressed = false; UiRequests.Enqueue("presence"); }
                    // port taken (e.g. by XSOverlay)? try again every 10 s, so OSC Stats takes over once it's free
                    if (cfg.DiscordPopups && !Popups.Running && DateTime.Now >= nextPopupRetry)
                    {
                        nextPopupRetry = DateTime.Now.AddSeconds(10);
                        Popups.Start(cfg.DiscordPopupPort);
                    }

                    // Discord popups: one at a time
                    if (vr.Connected)
                    {
                        vr.UpdatePopup();
                        if (!vr.PopupShowing)
                        {
                            Popup next = null;
                            lock (Popups.Incoming) if (Popups.Incoming.Count > 0) next = Popups.Incoming.Dequeue();
                            if (next != null) try { vr.ShowPopup(next); } catch (Exception e) { Log("Popup failed: " + e.Message); }
                        }
                    }
                    else lock (Popups.Incoming) Popups.Incoming.Clear();

                    Discord.Update(VrchatStatus == "Running · VR", vr.Connected);
                    Discord.Ptt(uiPtt || vr.DiscordPttDown);

                    int br = bindingsRequest;
                    if (br != 0) { bindingsRequest = 0; vr.OpenBindingUI(br == 1); }
                    lock (vr.CustomPressed)
                        while (vr.CustomPressed.Count > 0) UiRequests.Enqueue("custom:" + vr.CustomPressed.Dequeue());
                    OverlayVisible = vr.Visible;

                    // "Start with SteamVR": on connect, push the app's setting if the user changed it since the
                    // last value seen in SteamVR; otherwise SteamVR's own startup list wins (the window copies it)
                    if (vr.AutoLaunchKnown && !autoLaunchChecked)
                    {
                        autoLaunchChecked = true;
                        int seen = cfg.AutoLaunchSynced, mine = cfg.SteamVRAutoLaunch ? 1 : 0, steam = vr.AutoLaunch ? 1 : 0;
                        bool userChanged = seen >= 0 ? mine != seen : (mine == 1 && steam == 0);
                        if (userChanged && mine != steam) vr.SetAutoLaunch(mine == 1);
                    }
                    if (!vr.AutoLaunchKnown) autoLaunchChecked = false;

                    // SteamVR dashboard panel: clicks, then redraw while it's open
                    SteamVrAutoLaunch = vr.AutoLaunchKnown ? (vr.AutoLaunch ? 1 : 0) : -1;
                    if (vr.Connected)
                    {
                        string act;
                        while ((act = NextDashAction(vr)) != null)
                        {
                            if (act == "chatbox") ChatboxOn = !ChatboxOn;
                            else if (act == "overlay") vr.SetVisible(!vr.Visible);
                            else if (act == "pause") vr.PauseForChatPressed = true;
                            else if (act == "move") vr.CycleAttach();
                            else if (act == "autolaunch") vr.SetAutoLaunch(!vr.AutoLaunch);
                            else if (act == "quit") QuitRequested = true;
                            else if (act == "bindings") vr.OpenBindingUI(false);
                            else if (act.StartsWith("attach:")) { vr.SetAttach(act.Substring(7)); Log("Overlay attached to " + vr.Attach); }
                            else if (act == "discord:mute") Discord.ToggleMute();
                            else if (act == "discord:deafen") Discord.ToggleDeafen();
                            else if (act == "discord:reset") Discord.ResetState();
                            else if (act == "discord:ptt:set:1") Discord.SetPushToTalk(true);
                            else if (act == "discord:ptt:set:0") Discord.SetPushToTalk(false);
                            else if (act == "chat:status:next") Chat.NextStatus();
                            else if (act == "space:reset") Space.RequestReset();
                            else if (act == "space:fixfloor") Space.RequestFixFloor();
                            else if (act == "space:heightcal") Space.RequestHeightCal();
                            else if (act.StartsWith("dash:cal:height:"))
                            {
                                int centimeters;
                                if (int.TryParse(act.Substring(16), out centimeters))
                                {
                                    centimeters += 50;
                                    Space.SetCalibratedHeightCentimeters(centimeters);
                                    UiRequests.Enqueue("playspace:calibratedHeight:" + centimeters);
                                }
                            }
                            else if (act == "space:bedmeasure") Space.RequestBedMeasure();
                            else if (act == "vrc:rejoin") Vrc.RequestRejoin();
                            else if (act == "test-popup") Popups.Handle("{\"command\":\"SendNotification\",\"jsonData\":\"{\\\"title\\\":\\\"OSC Stats\\\",\\\"content\\\":\\\"This is how Discord messages will pop up in VR.\\\",\\\"timeout\\\":5}\"}", false);
                            else if (act == "cal:calibrate") { if (Calibration.Busy) Calibration.RequestCancel(); else Calibration.RequestCalibrate(); }
                            else if (act == "cal:clear") Calibration.RequestClear();
                            else UiRequests.Enqueue(act); // mode:..., module:N, dash:... (settings: saved by the window)
                            vr.Dash.Dirty = true;
                        }
                        vr.Dash.Tick();
                        if (vr.DashboardOpen && (vr.Dash.Dirty || DateTime.Now >= nextDash))
                        {
                            nextDash = DateTime.Now.AddSeconds(1);
                            DashState ds = BuildDash(cfg, vr, guard, values);
                            if (vr.Dash.Changed(ds) || vr.Dash.Dirty) vr.DrawDashboard(ds);
                        }
                    }

                    // don't overwrite the player's own chatbox message
                    if (vr.PauseForChatPressed || pauseToggleRequest) { vr.PauseForChatPressed = false; pauseToggleRequest = false; guard.TogglePause(); }
                    bool wasPaused = guard.Paused;
                    guard.Poll(FindPid(cfg.FpsProcess));
                    if (guard.Paused)
                        ChatPauseStatus = guard.Typing ? "Paused: you're typing" : "Paused: showing your message (" + Math.Ceiling(guard.SecondsLeft) + " s)";
                    else
                    {
                        ChatPauseStatus = null;
                        if (wasPaused) nextChat = DateTime.MinValue;
                    }

                    bool chatOn = ChatboxOn;
                    if (chatOn != lastChatboxOn)
                    {
                        lastChatboxOn = chatOn;
                        Log("Chatbox " + (chatOn ? "on" : "off"));
                        if (!chatOn && chatboxShowing) { osc.Chatbox(""); chatboxShowing = false; }
                        nextChat = DateTime.MinValue;
                    }

                    DateTime now = DateTime.Now;
                    if (now >= nextSample)
                    {
                        double interval = Math.Min(cfg.OverlayEnabled ? cfg.OverlaySeconds : 99, cfg.ChatboxEnabled ? cfg.ChatboxSeconds : 99);
                        nextSample = now.AddSeconds(Math.Min(interval, 1));
                        string fpsSource;
                        double? fps = SampleFps(cfg, vr, out fpsSource);
                        if (cfg.LhmEnabled) lhm.Sample();
                        LhmConnected = cfg.LhmEnabled && lhm.Available;
                        BuildValues(values, cfg, cpuRam, gpu, cfg.LhmEnabled ? lhm : null, fps, fpsSource);
                        // average FPS: since VRChat was opened, and over the last minute
                        int vpid = FindPid(cfg.FpsProcess);
                        if (vpid != avgPid) { avgPid = vpid; fpsSum = 0; fpsCount = 0; fpsRecent.Clear(); }
                        if (fps.HasValue && fps.Value > 0)
                        {
                            fpsSum += fps.Value; fpsCount++;
                            fpsRecent.Enqueue(new KeyValuePair<DateTime, double>(now, fps.Value));
                        }
                        while (fpsRecent.Count > 0 && (now - fpsRecent.Peek().Key).TotalSeconds > 60) fpsRecent.Dequeue();
                        double recentSum = 0; foreach (KeyValuePair<DateTime, double> r in fpsRecent) recentSum += r.Value;
                        values["fpsAvg"] = vpid != 0 && fpsCount > 0 ? Math.Round(fpsSum / fpsCount).ToString(CultureInfo.InvariantCulture) : null;
                        values["fpsAvg1m"] = vpid != 0 && fpsRecent.Count > 0 ? Math.Round(recentSum / fpsRecent.Count).ToString(CultureInfo.InvariantCulture) : null;
                        // what's playing (Spotify / YouTube / SoundCloud); only polled while one of the cards is on
                        // Keep Windows media sessions active even when their stats cards are hidden: song changes
                        // drive the short now-playing overlay and its album art independently of those cards.
                        nowPlaying.Enabled = true;
                        PutTrack(values, "spotify", "Artist", nowPlaying.Spotify);
                        PutTrack(values, "yt", "Channel", nowPlaying.YouTube);
                        PutTrack(values, "sc", "Artist", nowPlaying.SoundCloud);
                        Track om = nowPlaying.Other;
                        PutTrack(values, "music", "Artist", om);
                        values["musicApp"] = om == null ? null : om.App;
                        QueueMusicPopup(nowPlaying.Spotify, nowPlaying.YouTube, nowPlaying.SoundCloud, om);

                        // video loaded in an in-game video player (from VRChat's log)
                        vrcVideo.Enabled = cfg.ModuleIds.Contains("vrcvideo") && cfg.ModuleEnabled[cfg.ModuleIds.IndexOf("vrcvideo")];
                        // the instance you're in (from VRChat's log + VRChat's world API for the player limit)
                        // also tracked whenever the VRChat tab needs it (crash relaunch, invites), even with the card off
                        vrcVideo.InstanceEnabled = cfg.ModuleIds.Contains("instance") && cfg.ModuleEnabled[cfg.ModuleIds.IndexOf("instance")] ||
                                                   cfg.VrcRelaunch || cfg.VrcAutoInvite || cfg.VrcAcceptInvites;
                        InstanceInfo inst = vrcVideo.Instance;
                        values["worldName"] = inst == null ? null : NowPlaying.Clip(inst.WorldName ?? "", 40);
                        values["instanceType"] = inst == null ? null : inst.Type;
                        values["instanceRegion"] = inst == null ? null : inst.Region;
                        values["instanceId"] = inst == null ? null : inst.InstanceId;
                        values["players"] = inst == null ? null : inst.Players.ToString(CultureInfo.InvariantCulture);
                        values["playersMax"] = inst == null ? null : (inst.Capacity > 0 ? inst.Capacity.ToString(CultureInfo.InvariantCulture) : "?");
                        values["playersSoft"] = inst == null ? null : (inst.SoftCapacity > 0 ? inst.SoftCapacity.ToString(CultureInfo.InvariantCulture) : "?");
                        double eye = Vrc.Avatar.EyeHeight;
                        values["avatarHeight"] = vpid != 0 && !double.IsNaN(eye) ? eye.ToString("0.00", CultureInfo.InvariantCulture) : null;

                        VideoInfo vid = vrcVideo.Current;
                        if (vid != null && string.IsNullOrEmpty(vid.Title)) vid = null;   // nothing with a real name: hide the line
                        values["videoTitle"] = vid == null ? null : NowPlaying.Clip(vid.Title, 50);
                        values["videoChannel"] = vid == null ? null : NowPlaying.Clip(vid.Channel ?? "", 30);
                        values["videoSite"] = vid == null ? null : vid.Site;
                        values["videoDuration"] = vid == null ? null : (vid.Duration.HasValue ? NowPlaying.Time(vid.Duration.Value) : "");
                        if (vid == null) values["videoTime"] = null;
                        else
                        {
                            string pos = NowPlaying.Time(vid.Position) ?? "0:00";
                            values["videoTime"] = (vid.Duration.HasValue ? pos + " / " + NowPlaying.Time(vid.Duration.Value) : pos) + (vid.Paused ? " (paused)" : "");
                        }

                        // VRChat's own usage
                        vrcUsage.Sample(FindPid(cfg.FpsProcess));
                        values["vrcCpu"] = F(vrcUsage.Cpu, "0");
                        values["vrcGpu"] = F(vrcUsage.Gpu, "0");
                        values["vrcRam"] = F(vrcUsage.RamGb, "0.0");
                        values["vrcVram"] = F(vrcUsage.VramGb, "0.0");
                        TimeSpan? up = vrcUsage.Uptime;
                        values["vrcUptime"] = up.HasValue ? (up.Value.TotalHours >= 1
                            ? string.Format("{0}h {1:00}m", (int)up.Value.TotalHours, up.Value.Minutes)
                            : string.Format("{0}m", Math.Max(0, (int)up.Value.TotalMinutes))) : null;
                        values["vrcUptimeFull"] = up.HasValue
                            ? string.Format("{0}:{1:00}:{2:00}", (int)up.Value.TotalHours, up.Value.Minutes, up.Value.Seconds) : null;
                        double vfps, reproj;
                        bool haveVr = false;
                        try { haveVr = vr.SteamVrTiming(out vfps, out reproj); } catch { vfps = reproj = 0; }
                        values["vrFps"] = haveVr ? Math.Round(vfps).ToString(CultureInfo.InvariantCulture) : null;
                        values["reproj"] = haveVr ? reproj.ToString("0", CultureInfo.InvariantCulture) : null;
                        double? hz = null; try { hz = vr.HmdHz(); } catch { }
                        values["hmdHz"] = F(hz, "0");
                        SteamVrFps = haveVr ? Math.Round(vfps) + " fps" : null;
                        bool vdOn = cfg.VdEnabled && vd.HeadsetIp != null;
                        values["vdPing"] = vdOn ? F(vd.PingMs, "0") : null;
                        values["vdCodec"] = vdOn ? vd.Codec : null;
                        values["vdHeadset"] = vdOn ? vd.Device : null;
                        // {vdLatency}: VD's own number (read from its window), falling back to Wi-Fi ping
                        int? vdLat = vdOn ? vd.LatencyMs : null;
                        values["vdLatency"] = vdLat.HasValue ? vdLat.Value.ToString(CultureInfo.InvariantCulture) : values["vdPing"];
                        values["vdLatencySource"] = !vdOn ? null : (vdLat.HasValue ? "VD" + (vd.LatencyMode != null ? " " + vd.LatencyMode : "") : (values["vdPing"] != null ? "ping" : null));
                        if (!vdOn || !cfg.VdEnabled) VdStatus = !cfg.VdEnabled ? null : "not streaming";
                        else if (vdLat.HasValue) VdStatus = "streaming · " + vdLat.Value + " ms latency";
                        else VdStatus = (values["vdPing"] ?? "?") + " ms ping · " + (vd.OcrProblem ?? "reading…");
                        HoldMissing(values, cfg.KeepMissingSeconds);

                        // Discord Rich Presence: only while VRChat is running
                        Presence.AppId = string.IsNullOrWhiteSpace(cfg.RpcAppId) ? DiscordControl.DefaultAppId : cfg.RpcAppId; Presence.Enabled = cfg.RpcEnabled;
                        if (vpid != 0)
                        {
                            Presence.Details = Formatter.Render(new List<string> { cfg.RpcDetails }, values, false);
                            Presence.State = Formatter.Render(new List<string> { cfg.RpcState }, values, false);
                            TimeSpan? upt = vrcUsage.Uptime;
                            Presence.StartUnix = upt.HasValue ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (long)upt.Value.TotalSeconds : 0;
                        }
                        else Presence.Details = null;
                        values["status"] = Chat.CurrentStatus(cfg);   // your status messages, taking turns
                        ChatboxPreview = Clip(Formatter.Render(cfg.ChatboxTemplate, values, cfg.HideUnavailableLines));
                        OverlayPreview = Formatter.Render(cfg.OverlayTemplate, values, cfg.HideUnavailableLines);
                    }

                    if (cfg.OverlayEnabled && vr.Connected && now >= nextOverlay)
                    {
                        nextOverlay = now.AddSeconds(cfg.OverlaySeconds);
                        vr.Draw(OverlayPreview);
                    }

                    // Chat tab: what you said (or typed), maybe translated; stats wait while it's shown
                    string say = Chat.TakePending();
                    if (say != null) pendingSay = say;
                    if (Chat.Typing != typingSent && chatOn) { typingSent = Chat.Typing; osc.Typing(typingSent); }
                    if (pendingSay != null && chatOn && (now - lastChatSend).TotalMilliseconds >= 1600)
                    {
                        osc.Chatbox(Clip(pendingSay));
                        if (typingSent) { osc.Typing(false); typingSent = false; }
                        pendingSay = null;
                        chatboxShowing = true;
                        lastChatSend = DateTime.Now;
                        nextChat = now.AddSeconds(cfg.SpeechHoldSeconds);   // stats come back after this
                    }

                    if (cfg.ChatboxEnabled && chatOn && !guard.Paused && now >= nextChat)
                    {
                        nextChat = now.AddSeconds(cfg.ChatboxSeconds);
                        osc.Chatbox(ChatboxPreview);
                        chatboxShowing = true;
                        lastChatSend = DateTime.Now;
                    }
                    // switching to overlay-only (or pausing) leaves the chatbox as it is: no empty message, VRChat hides it on its own

                    Thread.Sleep(50);
                }
            }
            finally
            {
                // Clear the chatbox on the way out. VRChat drops chatbox messages sent too quickly after the
                // previous one, so wait until ~1.6 s after the last stats message first.
                if (cfg.ClearChatboxOnExit && (chatboxShowing || lastChatSend != DateTime.MinValue))
                {
                    double wait = 1600 - (DateTime.Now - lastChatSend).TotalMilliseconds;
                    if (wait > 0) Thread.Sleep((int)Math.Min(wait, 1600));
                    osc.Chatbox("");
                    Thread.Sleep(100);
                    Log("Chatbox cleared.");
                }
                try { Space.Stop(); } catch { }   // puts your real playspace back
                EtwFps.Stop();
                vd.Shutdown();
                vrcUsage.Dispose();
                try { Discord.Shutdown(); } catch { }
                try { Popups.Stop(); } catch { }
                try { Presence.Shutdown(); } catch { }   // remove the activity from your profile
                vr.Dispose();
                gpu.Dispose();
                cpuRam.Dispose();
                osc.Dispose();
                Log("Stopped.");
            }
        }

        DateTime nextDash = DateTime.MinValue;
        DateTime lastChatSend = DateTime.MinValue;
        readonly ProcessUsage vrcUsage = new ProcessUsage();
        readonly NowPlaying nowPlaying = new NowPlaying();
        readonly VrcVideo vrcVideo = new VrcVideo();
        int avgPid; double fpsSum; long fpsCount;
        readonly Queue<KeyValuePair<DateTime, double>> fpsRecent = new Queue<KeyValuePair<DateTime, double>>();

        // When a value briefly can't be read (one missed FPS sample, a song change...), keep showing the
        // last good value for a few seconds instead of hiding its line and making the chatbox/overlay jump.
        readonly Dictionary<string, KeyValuePair<string, DateTime>> lastGood = new Dictionary<string, KeyValuePair<string, DateTime>>();
        void HoldMissing(Dictionary<string, string> d, double seconds)
        {
            DateTime now = DateTime.Now;
            List<string> keys = new List<string>(d.Keys);
            foreach (string k in keys)
            {
                string v = d[k];
                KeyValuePair<string, DateTime> last;
                if (v != null) lastGood[k] = new KeyValuePair<string, DateTime>(v, now);
                else if (seconds > 0 && lastGood.TryGetValue(k, out last) && (now - last.Value).TotalSeconds <= seconds) d[k] = last.Key;
            }
        }
        bool nowPlayingStarted;
        string lastPopupTrack;

        // Show the active media session briefly when its song changes. This uses the same popup queue and
        // SteamVR overlay as Discord notifications, so it automatically follows the Discord popup position.
        void QueueMusicPopup(Track spotify, Track youtube, Track soundcloud, Track other)
        {
            Track t = spotify ?? youtube ?? soundcloud ?? other;
            if (t == null || string.IsNullOrWhiteSpace(t.Title)) return;
            string app = spotify != null ? "Spotify" : youtube != null ? "YouTube" :
                         soundcloud != null ? "SoundCloud" : (string.IsNullOrWhiteSpace(t.App) ? "Music" : t.App);
            string key = app + "\n" + t.Title.Trim() + "\n" + (t.Artist ?? "").Trim();
            if (string.Equals(key, lastPopupTrack, StringComparison.Ordinal)) return;
            lastPopupTrack = key;

            string content = t.Title.Trim();
            if (!string.IsNullOrWhiteSpace(t.Artist)) content += " — " + t.Artist.Trim();
            Popup p = new Popup { Title = "Now playing · " + app, Content = content, Icon = t.Art, Music = true, Seconds = 4 };
            lock (Popups.Incoming)
            {
                Popups.Incoming.Enqueue(p);
                while (Popups.Incoming.Count > 10) Popups.Incoming.Dequeue();
            }
        }

        // {spotifyTitle} {spotifyArtist} {spotifyTime} etc.; all null (line hidden) when nothing is playing
        static void PutTrack(Dictionary<string, string> d, string prefix, string artistKey, Track t)
        {
            d[prefix + "Title"] = t == null ? null : NowPlaying.Clip(t.Title, 40);
            d[prefix + artistKey] = t == null ? null : NowPlaying.Clip(t.Artist, 30);
            string pos = t == null ? null : NowPlaying.Time(t.Position), dur = t == null ? null : NowPlaying.Time(t.Duration);
            d[prefix + "Time"] = t == null ? null : (dur != null ? (pos ?? "0:00") + " / " + dur : "");
        }
        public volatile bool QuitRequested;   // "Close OSC Stats" clicked in the SteamVR dashboard panel
        bool autoLaunchChecked;

        static string NextDashAction(VrOverlay vr)
        {
            lock (vr.Dash.Actions) return vr.Dash.Actions.Count > 0 ? vr.Dash.Actions.Dequeue() : null;
        }

        DashState BuildDash(Config cfg, VrOverlay vr, ChatGuard guard, Dictionary<string, string> values)
        {
            DashState s = new DashState();
            s.ChatboxOn = ChatboxOn; s.OverlayVisible = vr.Visible; s.Paused = guard.Paused;
            s.AutoLaunch = vr.AutoLaunch; s.AutoLaunchKnown = vr.AutoLaunchKnown;
            s.OutputMode = cfg.OutputMode; s.Attach = vr.Attach;
            s.ChatboxPreview = ChatboxPreview ?? "";
            s.ModuleTitles = cfg.ModuleTitles; s.ModuleEnabled = cfg.ModuleEnabled;
            List<string> parts = new List<string>();
            string v;
            parts.Add("VRChat " + (VrchatStatus.StartsWith("Running") ? "running" : "not running"));
            if (values.TryGetValue("fps", out v) && v != null) parts.Add(v + " fps");
            if (values.TryGetValue("vdLatency", out v) && v != null)
            {
                string src; values.TryGetValue("vdLatencySource", out src);
                parts.Add("VD " + v + " ms" + (src == "ping" ? " ping" : ""));
            }
            s.StatusLine = string.Join("   ·   ", parts.ToArray());
            // Tracking page
            s.SmoothOn = cfg.SmoothingOn; s.SmoothHmd = cfg.SmoothHmd; s.SmoothCtrl = cfg.SmoothControllers; s.SmoothTrk = cfg.SmoothTrackers;
            s.SmoothStatus = SmoothingStatus ?? "";
            s.CalStatus = Calibration.Status ?? ""; s.CalBusy = Calibration.Busy;
            s.CalEnabled = cfg.CalEnabled; s.CalContinuous = cfg.CalContinuous; s.CalHide = cfg.CalHideTarget;
            s.CalCheck = cfg.CalCheckSeconds; s.CalMm = cfg.CalRecalMm;
            // colors
            s.ColAccent = cfg.ColAccent; s.ColBg = cfg.ColBg; s.ColCard = cfg.ColCard; s.ColText = cfg.ColText;
            // Overlay
            s.OvFit = cfg.OverlayFitToText;
            s.OvOpacity = (int)Math.Round(cfg.OverlayOpacity * 100);
            Config.Placement pl;
            s.OvWidth = cfg.Placements.TryGetValue(vr.Attach, out pl) ? pl.Width : 0.17;
            s.OverlayPreview = OverlayPreview ?? "";
            // Devices
            s.Devices = DeviceList;
            s.BatShow = cfg.BatteryOverlay; s.BatRight = cfg.BatteryAttach == "rightHand";
            s.BatLow = cfg.BatteryLowWarning > 0; s.BatWarn = cfg.BatteryWarnPercent;
            // Discord
            s.DcMuted = Discord.Muted; s.DcDeafened = Discord.Deafened; s.DcPttActive = Discord.PttActive; s.DcTalking = Discord.Talking;
            s.DcPtt = cfg.DiscordManualPtt; s.DcAutoPtt = cfg.DiscordAutoPtt; s.DcPttFollowsSteamVr = cfg.DiscordPttFollowsSteamVr;
            s.DcPopups = cfg.DiscordPopups; s.DcEmotes = cfg.PopupEmoteLookup; s.DcRpc = cfg.RpcEnabled;
            s.DcVoiceStatus = Discord.Status ?? "";
            s.DcPopupStatus = "Popups: " + (Popups.Status ?? "");
            // Chat
            s.ChatListen = cfg.ChatListen; s.ChatToChatbox = cfg.ChatToChatbox; s.ChatTranslate = cfg.Translate;
            // microphones for the VR panel's dropdown (re-scanned every 5 s while the panel is open)
            if (DateTime.Now >= nextMicScan) { nextMicScan = DateTime.Now.AddSeconds(5); try { micNames = Mics.List().ConvertAll(m => m.Name); } catch { } }
            s.ChatMics = new List<string> { "Windows default" }; s.ChatMics.AddRange(micNames);
            s.ChatTo = Langs.Name(cfg.TransTo); s.ChatMic = string.IsNullOrEmpty(cfg.ChatMic) ? "Windows default" : cfg.ChatMic; s.ChatSpeechStatus = Chat.Speech.Status ?? ""; s.ChatPartial = Chat.Partial ?? "";
            foreach (string[] p in Translator.Providers) if (p[0] == cfg.TransProvider) s.ChatProvider = p[1].Split(' ')[0];
            List<ChatLine> hist = Chat.History();
            for (int i = Math.Max(0, hist.Count - 6); i < hist.Count; i++)
                s.ChatLines.Add(hist[i].Text + (string.IsNullOrEmpty(hist[i].Translation) ? "" : "  →  " + hist[i].Translation));
            s.StatusOn = cfg.StatusOn; s.StatusNow = Chat.CurrentStatus(cfg) ?? ""; s.StatusSeconds = cfg.StatusSeconds; s.SpeechConf = (int)Math.Round(cfg.SpeechMinConfidence * 100);
            s.StatusCount = cfg.StatusMessages.FindAll(m => m.Trim().Length > 0).Count;
            // Playspace
            s.SpDrag = cfg.DragEnabled; s.SpGravity = cfg.GravityOn; s.SpHideBoundary = cfg.HideBoundary; s.SpCenter = cfg.MarkCenter;
            s.SpSens = cfg.DragSensitivity; s.SpGrav = cfg.Gravity; s.SpBed = cfg.BedOn; s.SpBedH = cfg.BedHeight; s.SpStatus = Space.Status ?? ""; s.SpFloor = Space.FixFloorStatus ?? "";
            s.SpMeasuredHeight = Space.CalibratedHeightCentimeters < 0 ? double.NaN : Space.CalibratedHeightCentimeters / 100.0;
            s.SpCalActive = Space.FloorCalibrationActive; s.SpTriggerDetected = Space.FloorTriggerDetected; s.SpStandPhase = Space.FloorStandPhase; s.SpCalProgress = Space.FloorCalibrationProgress;
            s.SpAutoHeight = cfg.AutoHeightCalibration;
            // VRChat
            s.VcRelaunch = cfg.VrcRelaunch; s.VcRelaunchStatus = Vrc.RelaunchStatus ?? ""; s.VcLastWorld = Vrc.LastWorld ?? "";
            s.VcHeightOn = cfg.VrcHeightOn; s.VcHeightMeters = cfg.VrcHeightMeters;
            s.VcAvatar = cfg.VrcAvatarOsc; s.VcEye = Vrc.Avatar.EyeHeight; s.VcAvatarStatus = Vrc.Avatar.Status ?? "";
            s.VcAccount = Vrc.Api.Status ?? ""; s.VcLoggedIn = Vrc.Api.LoggedIn;
            s.VcAutoInvite = cfg.VrcAutoInvite; s.VcReply = cfg.VrcReplyOthers; s.VcAccept = cfg.VrcAcceptInvites; s.VcInviteStatus = Vrc.Api.InviteStatus ?? "";
            s.VcWhitelistCount = cfg.VrcWhitelist.FindAll(w => w.Trim().Length > 0).Count;
            string friendUser = Vrc.Api.UserId ?? "";
            if (friendUser != dashFriendUser)
            {
                dashFriendUser = friendUser; dashFriends = new List<KeyValuePair<string, string>>(); nextFriendScan = DateTime.MinValue;
                dashFriendsStatus = friendUser.Length == 0 ? "Log in on the desktop VRChat tab to load friends" : "Open the list to load your VRChat friends";
            }
            if (vr.Dash.FriendsMenuOpen) s.VcWhitelist = new List<string>(cfg.VrcWhitelist);
            if (vr.Dash.FriendsMenuOpen && s.VcLoggedIn && DateTime.Now >= nextFriendScan && Interlocked.CompareExchange(ref friendScanBusy, 1, 0) == 0)
            {
                nextFriendScan = DateTime.Now.AddMinutes(5);
                dashFriendsStatus = "Loading your VRChat friends…";
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        string err;
                        List<KeyValuePair<string, string>> loaded = Vrc.Api.Friends(out err);
                        if (Vrc.Api.UserId == friendUser)
                        {
                            dashFriends = loaded == null ? new List<KeyValuePair<string, string>>() : new List<KeyValuePair<string, string>>(loaded);
                            dashFriendsStatus = err ?? (dashFriends.Count + " friends · select who gets auto invited");
                        }
                    }
                    catch (Exception ex) { dashFriendsStatus = "Couldn't load friends: " + ex.Message; }
                    finally { Interlocked.Exchange(ref friendScanBusy, 0); vr.Dash.Dirty = true; }
                });
            }
            if (vr.Dash.FriendsMenuOpen)
            {
                if (s.VcLoggedIn) foreach (KeyValuePair<string, string> f in dashFriends) s.VcFriends.Add(f.Key + "|" + f.Value);
                // Keep older or no-longer-friended whitelist entries visible so they can be removed in VR.
                foreach (string entry in cfg.VrcWhitelist)
                    if (!s.VcFriends.Exists(x => WhitelistEntryMatches(x, entry))) s.VcFriends.Add(entry);
            }
            s.VcFriendsStatus = s.VcLoggedIn ? dashFriendsStatus : "Log in on the desktop VRChat tab to load friends";
            // Options
            s.CheckUpdates = cfg.AutoUpdates; s.Version = Updater.CurrentText; s.UpdateStatus = UpdateStatus ?? "";
            s.UpdatePrompt = UpdatePromptVisible; s.UpdateTag = UpdatePromptTag ?? ""; s.UpdateNotes = UpdatePromptNotes ?? "";
            s.LossOn = cfg.LossPrediction; s.LossStrength = cfg.LossStrength; s.LossStatus = Calibration.DriverFound ? (Calibration.LossStatus ?? "") : "Needs Space Calibrator's driver";
            foreach (CalDevice d in Calibration.Devices)
            {
                if (d.Serial == cfg.CalRefSerial) s.CalRef = d.Name;
                if (d.Serial == cfg.CalTargetSerial) s.CalTarget = d.Name;
            }
            return s;
        }

        static bool WhitelistEntryMatches(string a, string b)
        {
            foreach (string ap in a.Split('|')) foreach (string bp in b.Split('|'))
                if (ap.Trim().Length > 0 && string.Equals(ap.Trim(), bp.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static string Clip(string s) { return s.Length > 144 ? s.Substring(0, 144) : s; } // VRChat chatbox limit

        int cachedPid; DateTime pidCheck = DateTime.MinValue;

        int FindPid(string name)
        {
            if (DateTime.Now < pidCheck) return cachedPid;
            pidCheck = DateTime.Now.AddSeconds(3);
            Process[] ps = Process.GetProcessesByName(name);
            cachedPid = ps.Length > 0 ? ps[0].Id : 0;
            foreach (Process p in ps) p.Dispose();
            return cachedPid;
        }

        double? SampleFps(Config cfg, VrOverlay vr, out string source)
        {
            source = "";
            int pid = FindPid(cfg.FpsProcess);
            if (pid == 0)
            {
                VrchatStatus = "Not running";
                EtwFps.SetTarget(0); if (EtwFps.Running) EtwFps.SampleFps();
                return null;
            }
            double? vrFps = null;
            try { vrFps = vr.SceneFps(pid); } catch { }
            EtwFps.SetTarget(pid);
            double desk = EtwFps.Running ? EtwFps.SampleFps() : 0;
            if (vrFps.HasValue) { source = "VR"; VrchatStatus = "Running · VR"; return vrFps; }
            VrchatStatus = "Running · Desktop";
            if (EtwFps.Running) { source = "Desktop"; return desk; }
            return null;
        }

        static string F(double? v, string fmt) { return v.HasValue ? v.Value.ToString(fmt, CultureInfo.InvariantCulture) : null; }

        static void BuildValues(Dictionary<string, string> d, Config cfg, CpuRamSampler cpuRam, GpuSampler gpu, LhmSampler lhm, double? fps, string fpsSource)
        {
            d.Clear();
            d["fps"] = fps.HasValue ? Math.Round(fps.Value).ToString(CultureInfo.InvariantCulture) : null;
            d["frametime"] = fps.HasValue && fps.Value > 0 ? (1000.0 / fps.Value).ToString("0.0", CultureInfo.InvariantCulture) : null;
            d["fpsSource"] = fps.HasValue ? fpsSource : null;
            d["cpu"] = F(cpuRam.CpuPercent(), "0");

            double used, total, pct;
            if (cpuRam.Ram(out used, out total, out pct))
            {
                d["ramUsed"] = used.ToString("0.0", CultureInfo.InvariantCulture);
                d["ramTotal"] = total.ToString("0", CultureInfo.InvariantCulture);
                d["ramPct"] = pct.ToString("0", CultureInfo.InvariantCulture);
                d["ramFree"] = (total - used).ToString("0.0", CultureInfo.InvariantCulture);
            }
            else { d["ramUsed"] = d["ramTotal"] = d["ramPct"] = d["ramFree"] = null; }
            d["ramInstalled"] = F(cpuRam.InstalledGb(), "0");

            GpuSample g = gpu.Sample();
            d["gpu"] = F(g.Usage, "0");
            d["gpuTemp"] = F(g.Temp, "0");
            d["gpuPower"] = F(g.PowerW, "0");
            d["vramUsed"] = F(g.VramUsedGb, "0.0");
            d["vramTotal"] = F(g.VramTotalGb, "0");
            try { d["time"] = DateTime.Now.ToString(cfg.TimeFormat, CultureInfo.CurrentCulture); } catch { d["time"] = DateTime.Now.ToString("HH:mm"); }

            foreach (KeyValuePair<string, string> kv in cfg.LhmSensors)
                d[kv.Key] = lhm == null ? null : LhmSampler.Format(lhm.Find(kv.Key, kv.Value));

            d["cpuName"] = Formatter.ShortCpuName(cpuRam.CpuName);
            d["gpuName"] = Formatter.ShortGpuName(gpu.GpuName);
            foreach (KeyValuePair<string, string> kv in cfg.Names)
            {
                if (string.Equals(kv.Value, "auto", StringComparison.OrdinalIgnoreCase)) continue;
                d[kv.Key] = kv.Value;
            }
        }
    }
}
