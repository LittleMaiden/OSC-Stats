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
        int steamVrSession;
        internal readonly VrGames Games;
        public volatile string VrchatStatus = "Not running";
        public volatile string CpuName = "", GpuName = "";
        public volatile string ConfigError = null;
        public volatile string SteamVrFps = null;
        readonly object resolutionGate = new object();
        SteamVrResolution vrResolution;
        internal SteamVrResolution VrResolution { get { lock (resolutionGate) return vrResolution; } }
        public volatile string ChatPauseStatus = null;   // null = not paused
        public volatile string VdStatus = null;          // null = Virtual Desktop support off
        public volatile string OscStatus = "OSC Send off · Receive off";
        public double? AppCpu, AppGpu, AppVram, AppRam;
        public volatile int SteamVrAutoLaunch = -1;
        // Discord (keybind-based): the window sends "discord:mute", "discord:deafen", "discord:reset", "discord:ptt:1" / ":0"
        public readonly DiscordControl Discord = new DiscordControl();
        public readonly TwitchStreaming Twitch = new TwitchStreaming();
        public readonly DiscordPopups Popups = new DiscordPopups();
        public DiscordRpcPopups AppPopups;   // popups from the normal Discord app (created with the first config)
        internal const string TestAllPopupsAction = "test-all-popups";
        readonly Queue<Popup> popupTests = new Queue<Popup>();
        int promptTest;
        DateTime promptTestUntil;
        VrcInviteRequest testInvite;
        public readonly RichPresence Presence = new RichPresence();

        // ---- SteamVR devices' battery: the Devices tab list, the battery overlay and low-battery popups
        public volatile List<VrDevice> DeviceList = new List<VrDevice>();
        public volatile bool BatteryOverlayShown;
        public volatile string UpdateStatus = "Checks GitHub for a newer OSC Stats version";
        public volatile bool UpdatePromptVisible;
        public volatile string UpdatePromptTag = "", UpdatePromptNotes = "";
        public volatile string DriverInstallStatus = "";
        internal enum DriverInstall { None, SpaceDrag, Calibration, Uninstall }
        int driverInstalling;
        internal DriverInstall InstallingDriver { get { return (DriverInstall)Volatile.Read(ref driverInstalling); } }

        public void InstallSpaceDragDriver(Action<string, string> completed = null)
        {
            InstallDriver(DriverInstall.SpaceDrag, "Space Drag", SpaceDragDriver.Install, completed);
        }

        public void InstallCalibrationDriver(Action<string, string> completed = null)
        {
            bool useExisting = false;
            InstallDriver(DriverInstall.Calibration, "Calibration", () => SpaceCalibrator.Install(out useExisting), completed,
                () => useExisting ? ExistingCalibrationDriverStatus() : null);
        }

        public void UninstallDrivers(Action<string, string> completed = null)
        {
            if (Interlocked.CompareExchange(ref driverInstalling, (int)DriverInstall.Uninstall, 0) != 0) return;
            DriverInstallStatus = "";
            ThreadPool.QueueUserWorkItem(delegate
            {
                string error;
                int removed = 0;
                try
                {
                    string runtime = null;
                    try { runtime = Valve.VR.OpenVR.RuntimePath(); } catch { }
                    error = SteamVrDriverInstall.UninstallAll(runtime, out removed);
                }
                catch (Exception e) { error = e.Message; }
                string status = error ?? (removed == 0 ? "No OSC Stats drivers are installed." : null) ?? "Removed " + removed + " OSC Stats driver" + (removed == 1 ? "" : "s") + " from SteamVR.";
                DriverInstallStatus = status;
                Interlocked.Exchange(ref driverInstalling, 0);
                Log("Driver uninstall: " + status);
                if (completed != null) completed(error, status);
            });
        }

        string ExistingCalibrationDriverStatus()
        {
            if (Calibration.DriverFound) return "The existing Space Calibrator driver is connected and ready.";
            if (!VrConnected) return "Existing Space Calibrator driver found. Start SteamVR to check compatibility.";
            return Calibration.DriverConnectionError ?? "Existing driver found. Enable it in SteamVR's Manage Add-ons and restart if needed.";
        }

        void InstallDriver(DriverInstall driver, string name, Func<string> install, Action<string, string> completed,
            Func<string> existingStatus = null)
        {
            if (Interlocked.CompareExchange(ref driverInstalling, (int)driver, 0) != 0) return;
            DriverInstallStatus = "";
            ThreadPool.QueueUserWorkItem(delegate
            {
                Stopwatch timer = Stopwatch.StartNew();
                Log(name + " driver: checking the SteamVR installation.");
                string error = install();
                string status = error ?? (existingStatus != null ? existingStatus() : null) ?? name + " driver installed. Start or restart SteamVR.";
                DriverInstallStatus = status;
                Interlocked.Exchange(ref driverInstalling, 0);
                Log(name + " driver: " + status + " (" + timer.ElapsedMilliseconds + " ms)");
                if (completed != null) completed(error, status);
            });
        }

        volatile bool batteryToggleRequest;
        public void ToggleBatteryOverlay() { batteryToggleRequest = true; }
        DateTime nextBattery = DateTime.MinValue;
        string lastDeviceSummary, lastDeviceError;
        readonly HashSet<string> lowWarned = new HashSet<string>();
        internal const string TrackerPowerOffAction = "tracker:poweroff:";
        public volatile string TrackerPowerStatus = "";

        public void RequestTrackerPowerOff(string serial)
        {
            if (!string.IsNullOrEmpty(serial)) EngineRequests.Enqueue(TrackerPowerOffAction + serial);
        }

        void PowerOffTracker(VrOverlay vr, string serial)
        {
            VrDevice tracker = vr.Connected ? DeviceList.Find(d => d.CanPowerOff && d.Serial == serial) : null;
            try
            {
                if (tracker == null) TrackerPowerStatus = "This device cannot be turned off from OSC Stats.";
                else TrackerPowerStatus = Devices.TryPowerOff(tracker) ? "Turn off requested for " + tracker.Name + "." :
                    "SteamVR could not turn off " + tracker.Name + ".";
            }
            catch (Exception e) { TrackerPowerStatus = "Couldn't turn off the device. " + e.Message; }
            Log(TrackerPowerStatus);
            nextBattery = DateTime.MinValue;
        }

        void UpdateDevices(VrOverlay vr, Config c)
        {
            if (!vr.Connected)
            {
                if (DeviceList.Count > 0) DeviceList = new List<VrDevice>();
                lastDeviceSummary = lastDeviceError = null;
                BatteryOverlayShown = false;
                return;
            }
            if (DateTime.Now < nextBattery) return;
            nextBattery = DateTime.Now.AddSeconds(c.BatterySeconds);   // the overlay only redraws when something changed
            List<VrDevice> all;
            try { all = Devices.Read(); }
            catch (Exception e)
            {
                if (e.Message != lastDeviceError) Log("SteamVR could not enumerate devices (" + e.GetType().Name + "): " + e.Message);
                lastDeviceError = e.Message;
                return;
            }
            if (lastDeviceError != null) { Log("SteamVR device enumeration recovered."); lastDeviceError = null; }
            int headsets = 0, controllers = 0, trackers = 0, powerOffDevices = 0;
            // your own names and per-device on/off (Devices tab); the headset's default follows "Include the headset"
            foreach (VrDevice d in all)
            {
                if (d.Kind == "headset") headsets++;
                else if (d.Kind == "tracker") trackers++;
                if (d.CanPowerOff) powerOffDevices++;
                else if (d.Kind == "controller" || d.Kind == "left" || d.Kind == "right") controllers++;
                d.DefaultName = d.Name;
                string nm; bool on;
                if (c.BatteryDeviceName.TryGetValue(d.Key, out nm)) d.Name = nm;
                d.Show = c.BatteryDeviceShow.TryGetValue(d.Key, out on) ? on : (c.BatteryShowHeadset || d.Kind != "headset");
            }
            string summary = headsets + " headset(s), " + controllers + " controller(s), " + trackers + " tracker(s), " + powerOffDevices + " can power off.";
            if (summary != lastDeviceSummary) { lastDeviceSummary = summary; Log("SteamVR devices: " + summary); }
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
        readonly VrcSleepMonitor sleepMonitor = new VrcSleepMonitor();
        readonly SleepResolutionOverride sleepResolutionOverride = new SleepResolutionOverride();
        internal volatile string SleepResolutionStatus = "";
        DateTime nextSleepSample;
        int manualSleepRequest = -1;
        internal void SetManualSleep(bool enabled) { Interlocked.Exchange(ref manualSleepRequest, enabled ? 1 : 0); }
        internal InstanceInfo CurrentInstance { get { return vrcVideo.Instance; } }
        internal volatile InstanceProfile RosterProfile;
        internal volatile string RosterStatus = "";
        internal volatile string RosterPlayerId;
        volatile InstanceInfo rosterRoom;
        volatile string rosterAccount;
        bool? rosterFriendshipUpdate;
        readonly object rosterGate = new object();
        int rosterRevision, rosterActionBusy, rosterDirty;
        static readonly InstancePlayer[] emptyRoster = new InstancePlayer[0];
        internal bool RosterActionBusy { get { return Volatile.Read(ref rosterActionBusy) != 0; } }
        internal volatile bool DesktopRosterVisible;
        // QuestLHSync (github.com/CreoleVR/QuestLHSync) moves lighthouse devices itself and hides controllers while
        // it places them, so it fights OSC Stats' calibration and can stall Space Drag.
        internal volatile bool QuestLhSyncRunning;
        DateTime nextQuestLhSyncCheck;
        internal const string QuestLhSyncNote =
            "Calibration: QuestLHSync lines up your lighthouse trackers and controllers with the Quest itself. OSC Stats calibration does the same job, and two tools correcting the same devices fight each other, so trackers drift or jump. Use one or the other: turn off Space calibration on the Tracking tab, or close QuestLHSync.\n\n" +
            "Space Drag: while QuestLHSync places your devices it hides their tracking, and it keeps nudging lighthouse devices into place, so drag can stop or jump until it finishes. If drag doesn't respond, wait for QuestLHSync to finish placing, or close it while you drag.";
        InstanceInfo seenRosterRoom;
        InstancePlayer[] seenRosterPlayers;
        string seenRosterAccount;

        internal InstancePlayer[] InstanceRoster()
        {
            InstanceInfo room = CurrentInstance;
            return room == null ? emptyRoster : room.Roster();
        }

        internal void SelectRosterPlayer(string id)
        {
            InstanceInfo room = CurrentInstance;
            InstancePlayer player = room == null ? null : Array.Find(room.Roster(), p => p.Id == id);
            string account = Vrc.Api.UserId;
            string selection = player == null ? null : player.Id;
            int revision;
            lock (rosterGate)
            {
                if (RosterPlayerId == selection && rosterRoom == room && rosterAccount == account &&
                    (RosterProfile != null || RosterStatus == "Loading player profile…")) return;
                revision = Interlocked.Increment(ref rosterRevision);
                RosterProfile = null;
                RosterPlayerId = selection;
                rosterFriendshipUpdate = null;
                rosterRoom = room;
                rosterAccount = account;
                RosterStatus = player == null ? "" : account == null ?
                    "Sign in to view profiles and use player actions." : "Loading player profile…";
                Interlocked.Exchange(ref rosterDirty, 1);
            }
            if (player == null || account == null) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (revision != Volatile.Read(ref rosterRevision)) return;
                InstanceProfile profile = null;
                string status = "";
                try { profile = Vrc.Api.PlayerProfile(account, player); }
                catch (Exception e) { status = e.Message; }
                lock (rosterGate)
                {
                    if (revision != rosterRevision || room != CurrentInstance || account != Vrc.Api.UserId) return;
                    if (profile != null && rosterFriendshipUpdate.HasValue)
                        profile = new InstanceProfile(profile.Id, profile.About, profile.AvatarId, rosterFriendshipUpdate);
                    RosterProfile = profile;
                    if (RosterStatus == "Loading player profile…") RosterStatus = status;
                    Interlocked.Exchange(ref rosterDirty, 1);
                }
            });
        }

        internal bool? RosterFriendship(string account, string id)
        {
            lock (rosterGate)
            {
                if (account == null || account != Vrc.Api.UserId || account != rosterAccount ||
                    rosterRoom != CurrentInstance || id != RosterPlayerId) return null;
                return rosterFriendshipUpdate ?? (RosterProfile == null ? null : RosterProfile.Friendship);
            }
        }

        void UpdateRosterFriendship(string account, string id, bool isFriend)
        {
            lock (rosterGate)
            {
                if (account != rosterAccount || id != RosterPlayerId || rosterRoom != CurrentInstance) return;
                rosterFriendshipUpdate = isFriend;
                if (RosterProfile != null)
                    RosterProfile = new InstanceProfile(id, RosterProfile.About, RosterProfile.AvatarId, isFriend);
                Interlocked.Exchange(ref rosterDirty, 1);
            }
        }

        internal void ApplyRosterAction(string id, string action)
        {
            InstanceInfo room = CurrentInstance;
            string account = Vrc.Api.UserId;
            int revision;
            lock (rosterGate)
            {
                if (id != RosterPlayerId) return;
                if (room == null || rosterRoom != room || !Array.Exists(room.Roster(), p => p.Id == id))
                {
                    RosterStatus = "This player left the instance.";
                    Interlocked.Exchange(ref rosterDirty, 1);
                    return;
                }
                if (account == null || rosterAccount != account)
                {
                    RosterStatus = "Your VRChat login changed. Select the player again.";
                    Interlocked.Exchange(ref rosterDirty, 1);
                    return;
                }
                if (Interlocked.CompareExchange(ref rosterActionBusy, 1, 0) != 0) return;
                revision = rosterRevision;
                RosterStatus = "Sending action…";
                Interlocked.Exchange(ref rosterDirty, 1);
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (room != CurrentInstance || !Array.Exists(room.Roster(), p => p.Id == id))
                        throw new InvalidOperationException("This player left the instance.");
                    Vrc.Api.PlayerAction(account, id, action);
                    lock (rosterGate)
                    {
                        if (revision != rosterRevision) return;
                        if (action == "unfriend") UpdateRosterFriendship(account, id, false);
                        RosterStatus = "VRChat accepted the action.";
                        Interlocked.Exchange(ref rosterDirty, 1);
                    }
                }
                catch (Exception e)
                {
                    lock (rosterGate)
                    {
                        if (revision != rosterRevision) return;
                        RosterStatus = e.Message;
                        Interlocked.Exchange(ref rosterDirty, 1);
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref rosterActionBusy, 0);
                    Interlocked.Exchange(ref rosterDirty, 1);
                }
            });
        }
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
        string pendingSay;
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

        internal readonly PhoneNotifications PhoneBridge;
        DateTime nextPopupRetry = DateTime.MinValue;
        void ApplyPopups(Config c)
        {
            PhoneBridge.Apply(c.PhoneNotificationsEnabled, c.PhoneNotificationPort, c.PhoneNotificationCode);
            PopupMedia.LookupCustom = c.PopupEmoteLookup;
            bool fromApp = c.DiscordPopupSource == "app";
            if (c.DiscordPopups && c.DiscordPopupSource == "vesktop") Popups.Start(c.DiscordPopupPort); else Popups.Stop();
            if (AppPopups == null) AppPopups = new DiscordRpcPopups(Popups);
            AppPopups.Apply(c.DiscordPopups && fromApp, c.RpcAppId);
            nextPopupRetry = DateTime.Now.AddSeconds(10);
        }
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> EngineRequests = new System.Collections.Concurrent.ConcurrentQueue<string>();
        Tuple<DesktopResourceBudgets> desktopBudgetPreview;

        internal void PreviewDesktopBudgets(DesktopResourceBudgets budgets)
        {
            Volatile.Write(ref desktopBudgetPreview, Tuple.Create(budgets));
        }

        DesktopResourceBudgets CurrentDesktopBudgets(Config config)
        {
            var live = Volatile.Read(ref desktopBudgetPreview);
            if (live == null) return config.DesktopBudgets;
            if (live.Item1.Equals(config.DesktopBudgets)) Interlocked.CompareExchange(ref desktopBudgetPreview, null, live);
            return live.Item1;
        }
        bool uiPtt;      // SteamVR's "start with SteamVR" for OSC Stats: -1 unknown, 0 off, 1 on
        // settings changes clicked in the SteamVR dashboard panel, applied by the window (it owns config.json)
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> UiRequests = new System.Collections.Concurrent.ConcurrentQueue<string>();
        VdSampler vd = new VdSampler();
        volatile bool pauseToggleRequest;
        public void TogglePauseForChat() { pauseToggleRequest = true; }
        volatile int bindingsRequest;   // 0 none, 1 open on desktop, 2 open in VR
        public void OpenBindings(bool onDesktop) { bindingsRequest = onDesktop ? 1 : 2; }

        // ---- commands from the UI
        public volatile bool ChatboxOn = true;

        volatile bool quit;
        Thread thread;

        public Engine(string baseDir)
        {
            Vrc.Api.FriendshipChanged += UpdateRosterFriendship;
            BaseDir = baseDir;
            CfgPath = Path.Combine(baseDir, "config.json");
            PhoneBridge = new PhoneNotifications(popup =>
            {
                lock (Popups.Incoming)
                {
                    Popups.Incoming.Enqueue(popup);
                    while (Popups.Incoming.Count > 10) Popups.Incoming.Dequeue();
                }
            });
            Vrc.Notify = (title, text) => { try { PopupNote(title, text); } catch { } };
            Twitch.Notify = (title, text) =>
            {
                lock (Popups.Incoming)
                {
                    Popups.Incoming.Enqueue(new Popup { Title = title, Content = text, Seconds = 5 });
                    while (Popups.Incoming.Count > 10) Popups.Incoming.Dequeue();
                }
            };
            Games = new VrGames(Vrc, () => vrcVideo.Instance, () => VrchatStatus, () => VrConnected ? Volatile.Read(ref steamVrSession) : -1);
        }

        void ToggleChatboxPreference()
        {
            ChatboxOn = !ChatboxOn;
            UiRequests.Enqueue("preference:chatboxEnabled:" + (ChatboxOn ? "1" : "0"));
        }

        void SetOverlayPreference(VrOverlay overlay, Config config, bool visible)
        {
            overlay.SetVisible(visible && config.OverlayEnabled);
            UiRequests.Enqueue("preference:overlay.startVisible:" + (visible ? "1" : "0"));
        }

        void SaveOverlayAttachment(VrOverlay overlay)
        {
            UiRequests.Enqueue("preference:overlay.attachTo:" + overlay.Attach);
            Log("Overlay attached to " + overlay.Attach);
        }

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
            try { cfg = Config.Load(CfgPath); Log("Configuration loaded from " + CfgPath + "."); }
            catch (Exception e) { ConfigError = e.Message; Log("Could not read config.json: " + e.Message); cfg = Config.Defaults(); }
            ChatboxOn = cfg.ChatboxOn;
            DateTime cfgTime = File.Exists(CfgPath) ? File.GetLastWriteTimeUtc(CfgPath) : DateTime.MinValue;

            CpuRamSampler cpuRam = new CpuRamSampler();
            GpuSampler gpu = new GpuSampler(cfg.GpuIndex);
            OscSender osc = new OscSender(cfg.OscIp, cfg.OscPort, Vrc.Traffic);
            Space.CalibratedHeightCentimeters = cfg.CalibratedHeightCentimeters;
            LhmSampler lhm = new LhmSampler(cfg.LhmUrl);
            VrOverlay vr = new VrOverlay(BaseDir);
            vr.BeforeDisconnect = Space.Stop;
            vr.Visible = cfg.OverlayStartVisible && cfg.OverlayEnabled;
            vr.Attach = cfg.OverlayAttach;
            vr.BatteryVisible = cfg.BatteryOverlay;
            vr.ApplyConfig(cfg);
            Calibration.LoadProfile(cfg);
            Calibration.ArmStartupCalibration(cfg);
            Calibration.SaveProfile = delegate (string json) { UiRequests.Enqueue("calibration:" + json); };
            vd.Enabled = cfg.VdEnabled;
            vd.Start();
            if (!nowPlayingStarted) { nowPlayingStarted = true; nowPlaying.Start(); vrcVideo.Start(); Presence.Start(); }
            ChatGuard guard = new ChatGuard();
            guard.Apply(cfg);
            Discord.Apply(cfg);
            Twitch.Apply(cfg);
            if (cfg.LhmEnabled)
            {
                string sensorUrl = cfg.LhmUrl;
                ThreadPool.QueueUserWorkItem(delegate { LhmSetup.StartAtLaunch(BaseDir, sensorUrl); });
            }
            ApplyPopups(cfg);
            CpuName = cpuRam.CpuName; GpuName = gpu.GpuName;
            Log("Startup settings: calibration " + (cfg.CalEnabled ? "on" : "off") + ", continuous calibration " + (cfg.CalContinuous ? "on" : "off") +
                ", LibreHardwareMonitor " + (cfg.LhmEnabled ? "on" : "off") + ", OSC destination port " + cfg.OscPort + ".");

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
                            if (n.OverlayAttach != cfg.OverlayAttach) vr.Attach = n.OverlayAttach;
                            if (n.BatteryOverlay != cfg.BatteryOverlay) vr.BatteryVisible = n.BatteryOverlay;
                            nextBattery = DateTime.MinValue;
                            if (n.LhmUrl != cfg.LhmUrl) lhm = new LhmSampler(n.LhmUrl);
                            if (n.ChatboxOn != cfg.ChatboxOn) ChatboxOn = n.ChatboxOn;
                            if (n.OverlayEnabled != cfg.OverlayEnabled || n.OverlayStartVisible != cfg.OverlayStartVisible)
                                vr.SetVisible(n.OverlayEnabled && n.OverlayStartVisible);
                            if (n.CalibratedHeightCentimeters != cfg.CalibratedHeightCentimeters)
                                Space.ApplySavedStandingHeight(cfg.CalibratedHeightCentimeters, n.CalibratedHeightCentimeters);
                            if (cfg.NowPlayingOverlay && !n.NowPlayingOverlay)
                                lock (Popups.Incoming)
                                {
                                    int pending = Popups.Incoming.Count;
                                    for (int i = 0; i < pending; i++)
                                    {
                                        Popup popup = Popups.Incoming.Dequeue();
                                        if (!popup.Music) Popups.Incoming.Enqueue(popup);
                                    }
                                }
                            if (n.SteamVRAutoLaunch != cfg.SteamVRAutoLaunch && vr.Connected && n.SteamVRAutoLaunch != vr.AutoLaunch)
                                vr.SetAutoLaunch(n.SteamVRAutoLaunch);
                            vr.Dash.Dirty = true;
                            cfg = n;
                            osc.SetDestination(cfg.OscIp, cfg.OscPort);
                            vr.ApplyConfig(cfg);
                            Calibration.LoadProfile(cfg);
                            guard.Apply(cfg);
                            Discord.Apply(cfg);
                            Twitch.Apply(cfg);
                            ApplyPopups(cfg);
                            vd.Enabled = cfg.VdEnabled;
                            nextSample = nextOverlay = DateTime.MinValue;
                            if (ConfigError != null) Log("Configuration reload recovered.");
                            ConfigError = null;
                        }
                    }
                    catch (Exception e)
                    {
                        if (ConfigError != e.Message) Log("Configuration reload failed (" + e.GetType().Name + ").");
                        ConfigError = e.Message;
                    }

                    bool wasConnected = vr.Connected;
                    vr.TryConnect();
                    Games.VrChatPath = cfg.GamesVrChatPath; Games.SteamVrPath = cfg.GamesSteamVrPath;
                    Games.Poll();
                    if (DateTime.UtcNow >= nextQuestLhSyncCheck)
                    {
                        nextQuestLhSyncCheck = DateTime.UtcNow.AddSeconds(5);
                        bool lh = ProcessUtil.IsRunning("QuestLHSync");
                        if (lh != QuestLhSyncRunning) { QuestLhSyncRunning = lh; Log(lh ? "QuestLHSync detected: it conflicts with calibration and can stall Space Drag." : "QuestLHSync closed."); }
                    }
                    vr.Poll(); // always: SteamVR FPS works even when the overlay is off
                    if (wasConnected != vr.Connected) sleepResolutionOverride.RetryNow();
                    vr.UpdateDesktop(Config.DesktopFpsLimit(Vrc.Api.UserId), CurrentDesktopBudgets(cfg));
                    bool vrRosterVisible = vr.Dash.RosterOpen && (vr.DashboardOpen || vr.GamePanelVisible);
                    vrcVideo.RosterVisible = DesktopRosterVisible || vrRosterVisible;
                    InstanceInfo currentRoom = CurrentInstance;
                    InstancePlayer[] currentPlayers = currentRoom == null ? emptyRoster : currentRoom.Roster();
                    string rosterUser = Vrc.Api.UserId;
                    string rosterSelection = RosterPlayerId;
                    if (rosterSelection != null && (rosterRoom != currentRoom || rosterAccount != rosterUser ||
                        (currentPlayers != seenRosterPlayers && !Array.Exists(currentPlayers, p => p.Id == rosterSelection))))
                        SelectRosterPlayer(rosterRoom == currentRoom ? rosterSelection : null);
                    if (vrRosterVisible && (seenRosterRoom != currentRoom || seenRosterPlayers != currentPlayers || seenRosterAccount != rosterUser))
                        vr.Dash.Dirty = true;
                    seenRosterRoom = currentRoom;
                    seenRosterPlayers = currentPlayers;
                    seenRosterAccount = rosterUser;
                    UpdateSleep(cfg, vr);
                    if (!wasConnected && vr.Connected) Interlocked.Increment(ref steamVrSession);
                    try { vr.UpdateBackface(); } catch { }
                    VrConnected = vr.Connected;

                    // commands: keybinds + UI
                    if (vr.ToggleOverlayPressed)
                    {
                        vr.ToggleOverlayPressed = false;
                        SetOverlayPreference(vr, cfg, !(cfg.OverlayEnabled ? vr.Visible : cfg.OverlayStartVisible));
                    }
                    if (vr.CycleAttachPressed)
                    {
                        vr.CycleAttachPressed = false;
                        vr.CycleAttach();
                        SaveOverlayAttachment(vr);
                    }
                    osc.SetDestination(cfg.OscIp, cfg.OscPort);
                    if (vr.ToggleChatboxPressed) { vr.ToggleChatboxPressed = false; ToggleChatboxPreference(); }
                    if (vr.ToggleBatteryPressed || batteryToggleRequest)
                    {
                        vr.ToggleBatteryPressed = false; batteryToggleRequest = false;
                        vr.BatteryVisible = !vr.BatteryVisible; nextBattery = DateTime.MinValue;
                        UiRequests.Enqueue("preference:battery.overlay:" + (vr.BatteryVisible ? "1" : "0"));
                        Log("Battery overlay " + (vr.BatteryVisible ? "shown" : "hidden"));
                    }
                    UpdateDevices(vr, cfg);
                    if (vr.Connected) { try { vr.UpdateTwitchChat(Twitch.State); } catch { } }
                    UpdateSmoothing(vr, cfg);
                    if (vr.Connected) { Space.Start(vr, () => cfg); ApplyBoundary(cfg); }
                    int calibratedHeight = Space.TakeMeasuredHeight();
                    if (calibratedHeight >= 50) UiRequests.Enqueue("playspace:calibratedHeight:" + calibratedHeight);
                    Vrc.Start(() => cfg, () => vrcVideo.Instance, () => VrchatStatus);
                    osc.SetDestination(cfg.OscIp, Vrc.OscPort(cfg));
                    if (vr.Connected) { calWasConnected = true; try { Calibration.Tick(cfg, DeviceList, vr.CalibrationTriggerDevice,
                        Space.FloorCalibrationActive, vr.ShowCalibrationMessage); } catch (Exception e) { Calibration.Status = "Calibration error: " + e.Message; } }
                    else if (calWasConnected) { calWasConnected = false; Calibration.Reset(); Calibration.Status = "SteamVR isn't running"; }
                    // Discord: window buttons, SteamVR buttons, push-to-talk, auto push-to-talk in VR
                    string er;
                    while (EngineRequests.TryDequeue(out er))
                    {
                        if (er == TestAllPopupsAction) StartPopupTests(vr);
                        else if (er == "discord:mute") Discord.ToggleMute();
                        else if (er == "discord:deafen") Discord.ToggleDeafen();
                        else if (er == "desktop:toggle") { if (vr.Connected) vr.ToggleDesktopShortcut(); }
                        else if (er == "discord:reset") { Discord.ResetState(); if (AppPopups != null) AppPopups.Reconnect(); }
                        else if (er == "discord:ptt:set:1") Discord.SetPushToTalk(true);
                        else if (er == "discord:ptt:set:0") Discord.SetPushToTalk(false);
                        else if (er == "discord:ptt:1") uiPtt = true;
                        else if (er == "discord:ptt:0") uiPtt = false;
                        else if (er.StartsWith(TrackerPowerOffAction, StringComparison.Ordinal)) PowerOffTracker(vr, er.Substring(TrackerPowerOffAction.Length));
                    }
                    if (vr.DiscordMutePressed) { vr.DiscordMutePressed = false; Discord.ToggleMute(); }
                    if (vr.DiscordDeafenPressed) { vr.DiscordDeafenPressed = false; Discord.ToggleDeafen(); }
                    if (vr.DiscordPresencePressed) { vr.DiscordPresencePressed = false; UiRequests.Enqueue("presence"); }
                    // port taken by another app? try again every 10 s, so OSC Stats can take over once it is free
                    if (cfg.DiscordPopups && cfg.DiscordPopupSource == "vesktop" && !Popups.Running && DateTime.Now >= nextPopupRetry)
                    {
                        nextPopupRetry = DateTime.Now.AddSeconds(10);
                        Popups.Start(cfg.DiscordPopupPort);
                    }

                    // Show one notification at a time.
                    if (vr.Connected)
                    {
                        vr.UpdatePopup();
                        // Now Playing: its own overlay, shown right away
                        vr.UpdateMusicPopup(cfg.NowPlayingOverlay);
                        Popup song = Interlocked.Exchange(ref pendingMusic, null);
                        if (song != null && (cfg.NowPlayingOverlay || song.Preview || song.Seconds >= 12))
                            try { vr.ShowMusicPopup(song); } catch (Exception e) { Log("Now Playing popup failed: " + e.Message); }
                        if (!vr.PopupShowing)
                        {
                            Popup next = null;
                            lock (Popups.Incoming)
                                while (Popups.Incoming.Count > 0)
                                {
                                    Popup candidate = Popups.Incoming.Dequeue();
                                    if (!candidate.Music || cfg.NowPlayingOverlay) { next = candidate; break; }
                                }
                            if (next == null && popupTests.Count > 0) next = popupTests.Dequeue();
                            if (next != null) try { vr.ShowPopup(next); } catch (Exception e) { Log("Popup failed: " + e.Message); }
                        }
                    }
                    else
                    {
                        lock (Popups.Incoming) Popups.Incoming.Clear();
                        popupTests.Clear();
                        promptTest = 0;
                    }

                    if (!Discord.Enabled) uiPtt = false;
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
                            if (act == "chatbox") ToggleChatboxPreference();
                            else if (act == "overlay") SetOverlayPreference(vr, cfg, !(cfg.OverlayEnabled ? vr.Visible : cfg.OverlayStartVisible));
                            else if (act == "pause") vr.PauseForChatPressed = true;
                            else if (act == "move") { vr.CycleAttach(); SaveOverlayAttachment(vr); }
                            else if (act.StartsWith(TrackerPowerOffAction, StringComparison.Ordinal)) PowerOffTracker(vr, act.Substring(TrackerPowerOffAction.Length));
                            else if (act == "autolaunch") vr.SetAutoLaunch(!vr.AutoLaunch);
                            else if (act == "quit") QuitRequested = true;
                            else if (act == "bindings") vr.OpenBindingUI(false);
                            else if (act == "desktop:view") vr.ShowDesktop();
                            else if (act == "roster:close") vr.CloseGameRoster();
                            else if (act == VrDashboard.GameMenuCloseAction) vr.CloseGameMenu();
                            else if (act.StartsWith(VrDashboard.RosterSelectAction, StringComparison.Ordinal))
                                SelectRosterPlayer(Uri.UnescapeDataString(act.Substring(VrDashboard.RosterSelectAction.Length)));
                            else if (act.StartsWith(VrDashboard.RosterPlayerAction, StringComparison.Ordinal))
                            {
                                string[] action = act.Substring(VrDashboard.RosterPlayerAction.Length).Split(new[] { ':' }, 2);
                                if (action.Length == 2) ApplyRosterAction(Uri.UnescapeDataString(action[0]), action[1]);
                            }
                            else if (act.StartsWith("attach:")) { vr.SetAttach(act.Substring(7)); SaveOverlayAttachment(vr); }
                            else if (act == TestAllPopupsAction) StartPopupTests(vr);
                            else if (act == "discord:mute") Discord.ToggleMute();
                            else if (act == "discord:deafen") Discord.ToggleDeafen();
                            else if (act == "discord:reset") { Discord.ResetState(); if (AppPopups != null) AppPopups.Reconnect(); }
                            else if (act == "discord:ptt:set:1") Discord.SetPushToTalk(true);
                            else if (act == "discord:ptt:set:0") Discord.SetPushToTalk(false);
                            else if (act == "chat:status:next") Chat.NextStatus();
                            else if (act == "space:reset") Space.RequestReset();
                            else if (act == "space:recenter") Space.RequestRecenter();
                            else if (act == "space:gocenter") Space.RequestGoToCenter();
                            else if (act == "space:fixfloor" || act == "space:heightcal") UiRequests.Enqueue("dash:" + act);
                            else if (act == "space:bedmeasure") Space.RequestBedMeasure();
                            else if (act == "vrc:rejoin") Vrc.RequestRejoin();
                            else if (act == "dash:vrc:sleepmanual:on" || act == "dash:vrc:sleepmanual:off")
                                SetManualSleep(act.EndsWith(":on", StringComparison.Ordinal));
                            else if (act.StartsWith("games:", StringComparison.Ordinal)) Games.Request(act);
                            else if (act == "test-popup") Popups.Handle("{\"command\":\"SendNotification\",\"jsonData\":\"{\\\"title\\\":\\\"OSC Stats\\\",\\\"content\\\":\\\"This is how Discord messages will pop up in VR.\\\",\\\"timeout\\\":5}\"}", false);
                            else if (act == "cal:calibrate") UiRequests.Enqueue("dash:cal:calibrate");
                            else if (act == "cal:clear") Calibration.RequestClear();
                            else if (act == "tracking:drag:install") InstallSpaceDragDriver();
                            else if (act == "tracking:space:install") InstallCalibrationDriver();
                            else UiRequests.Enqueue(act); // mode:..., module:N, dash:... (settings: saved by the window)
                            vr.Dash.Dirty = true;
                        }
                        if (Interlocked.Exchange(ref rosterDirty, 0) != 0 && vr.Dash.RosterOpen) vr.Dash.Dirty = true;
                        vr.Dash.Tick();
                        // keybind menus in game redraw at most at their frame rate (30 or 60 FPS, Options > Overlay rendering)
                        bool panelPaced = vr.GamePanelVisible && !vr.DashboardOpen;
                        bool panelFrameDue = !panelPaced || DateTime.Now >= nextPanelFrame;
                        if ((vr.DashboardOpen || vr.DesktopActive || vr.GamePanelVisible) && panelFrameDue && (vr.Dash.Dirty || DateTime.Now >= nextDash))
                        {
                            if (panelPaced) nextPanelFrame = DateTime.Now.AddMilliseconds(cfg.MenuPanels60Fps ? 1000.0 / 60 : 1000.0 / 30);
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
                        QueueMusicPopup(cfg.NowPlayingOverlay, nowPlaying.Spotify, nowPlaying.YouTube, nowPlaying.SoundCloud, om);

                        // video loaded in an in-game video player (from VRChat's log)
                        vrcVideo.Enabled = cfg.ModuleIds.Contains("vrcvideo") && cfg.ModuleEnabled[cfg.ModuleIds.IndexOf("vrcvideo")];
                        // the instance you're in (from VRChat's log + VRChat's world API for the player limit)
                        // The Games tab needs the current instance even when the stats card is disabled.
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
                        SteamVrResolution resolution = default(SteamVrResolution);
                        try { resolution = vr.ReadResolution(); } catch { }
                        lock (resolutionGate) vrResolution = resolution;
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

                    // Chat tab: typed messages are held before stats resume.
                    if (chatOn && pendingSay == null) pendingSay = Chat.TakePending();
                    if (pendingSay != null && chatOn && (now - lastChatSend).TotalMilliseconds >= 1600)
                    {
                        osc.Chatbox(Clip(pendingSay));
                        pendingSay = null;
                        chatboxShowing = true;
                        lastChatSend = DateTime.Now;
                        nextChat = now.AddSeconds(cfg.TypedChatHoldSeconds);   // stats come back after this
                    }

                    if (cfg.ChatboxEnabled && chatOn && !guard.Paused && now >= nextChat)
                    {
                        nextChat = now.AddSeconds(cfg.ChatboxSeconds);
                        osc.Chatbox(ChatboxPreview);
                        chatboxShowing = true;
                        lastChatSend = DateTime.Now;
                    }
                    // switching to overlay-only (or pausing) leaves the chatbox as it is: no empty message, VRChat hides it on its own

                    if (vr.DesktopActive) vr.PaceDesktop(Config.DesktopFpsLimit(Vrc.Api.UserId));
                    else if (vr.GamePanelVisible && !vr.DashboardOpen) Thread.Sleep(cfg.MenuPanels60Fps ? 16 : 33);
                    else Thread.Sleep(vr.KeyboardDragging || (vr.Dash.RosterOpen && (vr.DashboardOpen || vr.GamePanelVisible)) ||
                        (cfg.OverlayLowLatency && vr.Dash.KeyboardFocused && vr.DashboardOpen) ? 16 : 50);
                }
            }
            finally
            {
                try { Space.Stop(); } catch { }
                sleepResolutionOverride.RetryNow();
                UpdateSleepResolution(vr, 0);
                if (SleepResolutionStatus.Length != 0) Log(SleepResolutionStatus);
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
                EtwFps.Stop();
                vd.Shutdown();
                vrcUsage.Dispose();
                appUsage.Dispose();
                try { Discord.Shutdown(); } catch { }
                try { Twitch.Dispose(); } catch { }
                PhoneBridge.Stop();
                try { Popups.Stop(); } catch { }
                try { if (AppPopups != null) AppPopups.Apply(false, null); } catch { }
                try { Presence.Shutdown(); } catch { }   // remove the activity from your profile
                Vrc.Stop();
                vr.Dispose();
                gpu.Dispose();
                cpuRam.Dispose();
                osc.Dispose();
                Log("Stopped.");
            }
        }

        DateTime nextDash = DateTime.MinValue, nextPanelFrame = DateTime.MinValue;
        DateTime lastChatSend = DateTime.MinValue;
        readonly ProcessUsage vrcUsage = new ProcessUsage();
        readonly ProcessUsage appUsage = new ProcessUsage();
        DateTime nextAppUsage = DateTime.MinValue;
        int appPid;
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

        // Show the active media session briefly when its song changes.
        void QueueMusicPopup(bool enabled, Track spotify, Track youtube, Track soundcloud, Track other)
        {
            Track t = spotify ?? youtube ?? soundcloud ?? other;
            if (t == null) return;
            string app = spotify != null ? "Spotify" : youtube != null ? "YouTube" :
                         soundcloud != null ? "SoundCloud" : t.App;
            QueueMusicPopup(enabled, t, app, ref lastPopupTrack);
        }

        void QueueMusicPopup(bool enabled, Track t, string app, ref string lastTrack)
        {
            if (string.IsNullOrWhiteSpace(t.Title)) return;
            string key = app + "\n" + t.Title.Trim() + "\n" + (t.Artist ?? "").Trim();
            if (string.Equals(key, lastTrack, StringComparison.Ordinal)) return;
            lastTrack = key;
            if (!enabled) return;

            string content = t.Title.Trim();
            if (!string.IsNullOrWhiteSpace(t.Artist)) content += " — " + t.Artist.Trim();
            string heading = string.IsNullOrWhiteSpace(app) ? "Now playing" : "Now playing · " + app;
            EnqueueMusicPopup(new Popup { Title = heading, Content = content, Icon = t.Art, Music = true, Seconds = 4 });
        }

        internal void PreviewNowPlaying()
        {
            EnqueueMusicPopup(new Popup { Title = "Now playing", Content = "Sample track · Sample artist", Music = true, Seconds = 12 });
        }

        // songs go to their own overlay (not the notification queue); only the newest one waits
        Popup pendingMusic;
        void EnqueueMusicPopup(Popup popup) { Interlocked.Exchange(ref pendingMusic, popup); }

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

        internal static IEnumerable<Popup> SampleNotifications()
        {
            yield return new Popup { Title = "Test · Discord", Content = "SampleUser sent a message.", Seconds = 3, Preview = true };
            yield return new Popup { Title = "Test · Phone notification", Content = "Sample app · You have a new notification.", Seconds = 3, Preview = true };
            yield return new Popup { Title = "Test · Now playing", Content = "Sample track — Sample artist", Music = true, Seconds = 3, Preview = true };
            yield return new Popup { Title = "Test · Low battery", Content = "Example tracker is at 20%.", Seconds = 3, Preview = true };
            yield return new Popup { Title = "Test · VRChat", Content = "An auto invite was sent to SampleUser.", Seconds = 3, Preview = true };
            foreach (var test in TwitchStreaming.Tests)
                if (test.PopupTitle.Length > 0)
                    yield return new Popup { Title = "Test · " + test.PopupTitle, Content = "SampleViewer " + test.Text, Seconds = 3, Preview = true };
        }

        void StartPopupTests(VrOverlay vr)
        {
            if (!vr.Connected) return;
            popupTests.Clear();
            foreach (Popup test in SampleNotifications()) popupTests.Enqueue(test);
            promptTest = 1;
            promptTestUntil = DateTime.MinValue;
            testInvite = null;
        }

        void UpdatePromptTests(VrOverlay vr, DateTime now)
        {
            if (!vr.Connected || promptTest == 0 || popupTests.Count > 0 || vr.PopupShowing) return;
            if (promptTestUntil == DateTime.MinValue)
            {
                promptTestUntil = now.AddSeconds(promptTest == 1 ? 4 : 5);
                if (promptTest == 1) vr.ShowCalibrationMessage("Test · Calibration prompt");
                if (promptTest == 3) testInvite = new VrcInviteRequest("", "", "", "Test · SampleUser", "");
                if (promptTest == 4) testInvite = new VrcInviteNotification("", "", "", "Test · SampleUser", "", "Example world");
            }
            bool? answer = promptTest == 1 ? null : vr.UpdateVrcPrompt(promptTest == 2, testInvite, true);
            if (!answer.HasValue && now < promptTestUntil) return;
            promptTest = promptTest == 4 ? 0 : promptTest + 1;
            promptTestUntil = DateTime.MinValue;
            testInvite = null;
        }

        void UpdateSleep(Config cfg, VrOverlay vr)
        {
            DateTime now = DateTime.UtcNow;
            int manual = Interlocked.Exchange(ref manualSleepRequest, -1);
            if (!Vrc.Running) sleepMonitor.SetManual(false);
            else if (manual >= 0) sleepMonitor.SetManual(manual == 1);
            if (now >= nextSleepSample)
            {
                nextSleepSample = now.AddSeconds(1);
                bool enabled = cfg.VrcSleepEnabled && Vrc.Running;
                var pose = new Valve.VR.HmdMatrix34_t();
                bool tracked = enabled && vr.Connected && vr.TryHeadPose(out pose);
                sleepMonitor.Tick(now, enabled, tracked, pose, cfg.VrcSleepIdleSeconds, cfg.VrcSleepWakeSeconds);
            }
            VrcInviteRequest invite = sleepMonitor.Prompt ? null : Vrc.Api.ActiveInviteRequest ?? Vrc.Api.ActiveInviteNotification;
            if (!sleepMonitor.Prompt && invite == null && promptTest > 0 && popupTests.Count == 0 && !vr.PopupShowing)
                UpdatePromptTests(vr, now);
            else
            {
                if (promptTest > 0) { promptTestUntil = DateTime.MinValue; testInvite = null; }
                bool? answer = vr.UpdateVrcPrompt(sleepMonitor.Prompt, invite);
                if (answer.HasValue)
                {
                    var incoming = invite as VrcInviteNotification;
                    if (incoming != null) Vrc.Api.ResolveInviteNotification(incoming, answer.Value);
                    else if (invite != null) Vrc.Api.ResolveInviteRequest(invite, answer.Value);
                    else sleepMonitor.Answer(answer.Value, now);
                }
            }
            sleepMonitor.UpdatePromptTimeout(now, vr.SleepPromptVisible);
            Vrc.Sleeping = sleepMonitor.Sleeping;
            UpdateSleepResolution(vr, Vrc.Sleeping && cfg.VrcSleepChangeResolution ? cfg.VrcSleepResolution : 0);
        }

        void UpdateSleepResolution(VrOverlay vr, int target)
        {
            string before = sleepResolutionOverride.Status;
            sleepResolutionOverride.Update(target, DateTime.UtcNow, vr.ReadRenderSettings, vr.WriteRenderSettings);
            SleepResolutionStatus = sleepResolutionOverride.Status;
            if (before != SleepResolutionStatus) vr.Dash.Dirty = true;
        }

        DashState BuildDash(Config cfg, VrOverlay vr, ChatGuard guard, Dictionary<string, string> values)
        {
            DashState s = new DashState();
            s.PreferredTabs = cfg.PreferredTabs;
            s.DesktopWidth = cfg.DesktopWidth; s.DesktopCurvature = cfg.DesktopCurvature;
            s.DesktopOpacity = cfg.DesktopOpacity; s.DesktopOrigin = DesktopOrigins.Index(cfg.DesktopOrigin);
            s.DesktopMaxFps = Config.DesktopFpsLimit(Vrc.Api.UserId);
            s.DesktopFps = Math.Min(s.DesktopMaxFps, cfg.DesktopRefreshRate);
            s.DesktopRenderBoost = cfg.DesktopRenderBoost;
            s.DesktopOpenOnStartup = cfg.DesktopOpenOnStartup;
            s.DesktopBudgets = CurrentDesktopBudgets(cfg);
            s.DesktopAdmin = cfg.DesktopAdmin;
            s.SleepEnabled = cfg.VrcSleepEnabled; s.SleepStatusEnabled = cfg.VrcSleepAutoStatus; s.SleepMute = cfg.VrcSleepMute;
            s.Sleeping = Vrc.Sleeping; s.SleepGameRunning = Vrc.Running;
            s.IdleSeconds = cfg.VrcSleepIdleSeconds; s.WakeSeconds = cfg.VrcSleepWakeSeconds;
            s.VrResolution = VrResolution;
            s.SleepColor = VrcSleepMonitor.StatusIndex(cfg.VrcSleepStatus);
            s.SleepText = cfg.VrcSleepText;
            s.SleepChangeResolution = cfg.VrcSleepChangeResolution;
            s.SleepResolution = cfg.VrcSleepResolution;
            s.SleepResolutionStatus = SleepResolutionStatus ?? "";
            s.AutoAvatar = cfg.VrcAutoAvatar; s.ExitAvatar = cfg.VrcExitAvatar; s.VrcAutomationStatus = Vrc.AutomationStatus;
            s.ExitAvatarStatus = Vrc.AvatarSwitchStatus;
            DateTime now = DateTime.UtcNow;
            if (now >= nextAppUsage)
            {
                nextAppUsage = now.AddSeconds(1);
                if (appPid == 0)
                    using (Process current = Process.GetCurrentProcess()) appPid = current.Id;
                appUsage.Sample(appPid);
            }
            s.AppCpu = appUsage.Cpu; s.AppGpu = appUsage.Gpu;
            s.AppVram = appUsage.VramGb; s.AppRam = appUsage.RamGb;
            AppCpu = appUsage.Cpu; AppGpu = appUsage.Gpu;
            AppVram = appUsage.VramGb; AppRam = appUsage.RamGb;
            OscStatus = Vrc.Traffic.Status(ChatboxOn || cfg.VrcHeightOn,
                cfg.VrcAvatarOsc || cfg.VrcOscQuery || cfg.VrcHeightOn, Vrc.Avatar.Listening);
            s.OscStatus = OscStatus;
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
            s.CalQuick = Calibration.QuickActive;
            s.CalOffsetSystem = Calibration.EditOffsetSystem(cfg.CalTargetSystem, cfg.CalTargetSerial);
            s.CalOffset = M.CalibrationOffset(cfg.CalT, cfg.CalQ);
            s.CalEnabled = cfg.CalEnabled; s.CalContinuous = cfg.CalContinuous; s.CalHide = cfg.CalHideTarget;
            s.CalCheck = cfg.CalCheckSeconds; s.CalMm = cfg.CalRecalMm;
            s.CalQuickContactCm = cfg.CalQuickContactCm;
            // colors
            s.ColAccent = cfg.ColAccent; s.ColBg = cfg.ColBg; s.ColCard = cfg.ColCard; s.ColText = cfg.ColText; s.LightTheme = cfg.LightTheme;
            s.KeyboardLayout = cfg.KeyboardLayout; s.KeyboardScale = cfg.KeyboardScale; s.KeyboardColor = cfg.KeyboardColor;
            s.OverlayRenderScale = cfg.OverlayRenderScale; s.OverlayAntialiasing = cfg.OverlayAntialiasing; s.OverlayLowLatency = cfg.OverlayLowLatency; s.MenuPanels60Fps = cfg.MenuPanels60Fps;
            s.OverlayProfiles = cfg.OverlayProfiles;
            s.KeyboardRotation = cfg.KeyboardRotation;
            s.KeyboardOffset = cfg.KeyboardOffset; s.KeyboardSavedPin = cfg.KeyboardPinned;
            // Overlay
            s.OvFit = cfg.OverlayFitToText;
            s.OvOpacity = (int)Math.Round(cfg.OverlayOpacity * 100);
            Config.Placement pl;
            s.OvWidth = cfg.Placements.TryGetValue(vr.Attach, out pl) ? pl.Width : 0.17;
            s.OverlayPreview = OverlayPreview ?? "";
            s.NowPlayingOverlay = cfg.NowPlayingOverlay;
            s.NowPlayingPlacement = cfg.NowPlayingPlacement;
            // Devices
            s.Devices = DeviceList;
            s.TrackerPowerStatus = TrackerPowerStatus;
            s.BatShow = cfg.BatteryOverlay; s.BatRight = cfg.BatteryAttach == "rightHand";
            s.BatLow = cfg.BatteryLowWarning > 0; s.BatWarn = cfg.BatteryWarnPercent;
            // Discord
            s.DcMuted = Discord.Muted; s.DcDeafened = Discord.Deafened; s.DcPttActive = Discord.PttActive; s.DcTalking = Discord.Talking;
            s.DcPtt = cfg.DiscordManualPtt; s.DcAutoPtt = cfg.DiscordAutoPtt; s.DcPttFollowsSteamVr = cfg.DiscordPttFollowsSteamVr;
            s.DcPopups = cfg.DiscordPopups; s.DcEmotes = cfg.PopupEmoteLookup; s.DcRpc = cfg.RpcEnabled;
            s.DcVoiceEnabled = Discord.Enabled;
            s.DcVoiceStatus = Discord.Status ?? "";
            s.DcPopupSource = PopupSources.Index(cfg.DiscordPopupSource);
            s.DcPopupStatus = s.DcPopupSource == 0 ? "Popups: off (pick where they come from)"
                : s.DcPopupSource == 2 ? "Discord app: " + (AppPopups != null ? AppPopups.Status : "off") : "Popups: " + (Popups.Status ?? "");
            // Chat
            List<ChatLine> hist = Chat.History();
            for (int i = Math.Max(0, hist.Count - 6); i < hist.Count; i++) s.ChatLines.Add(hist[i].Text);
            s.StatusOn = cfg.StatusOn; s.StatusNow = Chat.CurrentStatus(cfg) ?? ""; s.StatusSeconds = cfg.StatusSeconds;
            // Playspace
            s.SpDrag = cfg.DragEnabled; s.SpGravity = cfg.GravityOn; s.SpHideBoundary = cfg.HideBoundary; s.SpCenter = cfg.MarkCenter;
            s.SpSens = cfg.DragSensitivity; s.SpGrav = cfg.Gravity; s.SpBed = cfg.BedOn; s.SpBedH = cfg.BedHeight; s.SpStatus = Space.Status ?? ""; s.QuestLhSync = QuestLhSyncRunning; s.SpFloor = Space.FixFloorStatus ?? "";
            s.SpMeasuredHeight = Space.CalibratedHeightCentimeters < 0 ? double.NaN : Space.CalibratedHeightCentimeters / 100.0;
            s.SpCalActive = Space.FloorCalibrationActive; s.SpTriggerDetected = Space.FloorTriggerDetected; s.SpStandPhase = Space.FloorStandPhase; s.SpCalProgress = Space.FloorCalibrationProgress;
            s.SpAutoHeight = cfg.AutoHeightCalibration;
            s.SpHeightOffset = Playspace.ManualFloorOffset(cfg);
            s.SpBothFloor = cfg.FloorUseBothControllers; s.SpCapturingBoth = Space.FloorUsesBothControllers;
            // VRChat
            s.VcRelaunch = cfg.VrcRelaunch; s.VcRelaunchStatus = Vrc.RelaunchStatus ?? ""; s.VcLastWorld = Vrc.LastWorld ?? "";
            s.GamesBusy = Games.Busy; s.GamesStatus = Games.Status;
            s.GamesVrChatPath = cfg.GamesVrChatPath; s.GamesSteamVrPath = cfg.GamesSteamVrPath;
            s.GameSteamVrRunning = Games.SteamVrRunning; s.GameVrChatRunning = Games.VrChatRunning;
            s.VcHeightOn = cfg.VrcHeightOn; s.VcHeightMeters = cfg.VrcHeightMeters; s.VcHeightStatus = Vrc.HeightStatus;
            s.VcIrlHeight = cfg.VrcIrlHeight; s.VcIrlMeters = cfg.IrlAvatarHeight();
            s.VcAvatar = cfg.VrcAvatarOsc; s.VcEye = Vrc.Avatar.EyeHeight; s.VcAvatarStatus = Vrc.Avatar.Status ?? "";
            s.VrcFaceStatus = Vrc.FaceTrackingStatus;
            s.VcAccount = Vrc.Api.Status ?? ""; s.VcLoggedIn = Vrc.Api.LoggedIn;
            s.VcAutoInvite = cfg.VrcAutoInvite; s.VcPromptInviteRequests = cfg.VrcPromptInviteRequests; s.VcReply = cfg.VrcReplyOthers; s.VcPromptInvites = cfg.VrcPromptInvites; s.VcInviteStatus = Vrc.Api.InviteStatus ?? "";
            string friendUser = Vrc.Api.UserId ?? "";
            s.VcUserId = friendUser;
            s.VcSavedAccounts = Vrc.Api.SavedAccounts;
            if (vr.Dash.RosterOpen)
            {
                InstanceInfo room = CurrentInstance;
                s.RosterRoom = room;
                s.RosterPlayers = room == null ? emptyRoster : room.Roster();
                s.RosterAccountName = Vrc.Api.DisplayName ?? "";
                s.RosterActionBusy = RosterActionBusy;
                s.RosterWorld = room == null ? "" : room.WorldName ?? "";
                lock (rosterGate)
                {
                    if (rosterRoom == room && rosterAccount == Vrc.Api.UserId)
                    {
                        s.RosterFriendship = rosterFriendshipUpdate ?? (RosterProfile == null ? null : RosterProfile.Friendship);
                        s.RosterPlayerId = RosterPlayerId;
                        s.RosterPlayer = RosterProfile;
                        s.RosterStatus = RosterStatus;
                    }
                }
            }
            List<string> activeWhitelist = cfg.VrcWhitelistFor(Vrc.Api.UserId, Vrc.Api.LegacyWhitelistOwner);
            s.VcWhitelistCount = activeWhitelist.FindAll(w => w.Trim().Length > 0).Count;
            if (friendUser != dashFriendUser)
            {
                dashFriendUser = friendUser; dashFriends = new List<KeyValuePair<string, string>>(); nextFriendScan = DateTime.MinValue;
                dashFriendsStatus = friendUser.Length == 0 ? "Log in on the desktop VRChat tab to load friends" : "Open the list to load your VRChat friends";
            }
            if (vr.Dash.FriendsMenuOpen || vr.Dash.RosterOpen) s.VcWhitelist = new List<string>(activeWhitelist);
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
                foreach (string entry in activeWhitelist)
                    if (!s.VcFriends.Exists(x => WhitelistEntryMatches(x, entry))) s.VcFriends.Add(entry);
            }
            s.VcFriendsStatus = s.VcLoggedIn ? dashFriendsStatus : "Log in on the desktop VRChat tab to load friends";
            // Options
            s.CheckUpdates = cfg.AutoUpdates; s.Version = Updater.CurrentText; s.UpdateStatus = UpdateStatus ?? "";
            s.SpaceDragDriverInstalled = SpaceDragDriver.Installed;
            s.CalibrationDriverInstalled = SpaceCalibrator.ManagedInstalled;
            s.ExternalCalibrationDriver = SpaceCalibrator.ExternalInstalled;
            s.InstallingDriver = InstallingDriver;
            s.DriverInstallStatus = DriverInstallStatus;
            s.UpdatePrompt = UpdatePromptVisible; s.UpdateTag = UpdatePromptTag ?? ""; s.UpdateNotes = UpdatePromptNotes ?? "";
            s.LossOn = cfg.LossPrediction; s.LossStrength = cfg.LossStrength; s.LossStatus = Calibration.DriverFound ? (Calibration.LossStatus ?? "") : "Needs Space Calibrator's driver";
            s.CalRefSerial = cfg.CalRefSerial; s.CalTargetSerial = cfg.CalTargetSerial;
            s.CalRef = CalDevice.OfflineName(s.CalRefSerial, cfg.DeviceAlias(s.CalRefSerial));
            s.CalTarget = CalDevice.OfflineName(s.CalTargetSerial, cfg.DeviceAlias(s.CalTargetSerial));
            string headsetSystem = Calibration.HmdSystem;
            foreach (CalDevice d in Calibration.Devices)
            {
                if (d.IsTracker && !string.IsNullOrEmpty(d.Serial)) s.CalTrackers.Add(d);
                if (d.CanCalibrate(headsetSystem, true))
                {
                    s.CalReferences.Add(d);
                    if (d.Serial == s.CalRefSerial) s.CalRef = d.DisplayName;
                }
                else if (d.CanCalibrate(headsetSystem, false))
                {
                    s.CalTargets.Add(d);
                    if (d.Serial == s.CalTargetSerial) s.CalTarget = d.DisplayName;
                }
            }
            s.Twitch = Twitch.State;
            s.StreamOverlay = cfg.TwitchOverlay;
            s.StreamAttach = cfg.TwitchAttach;
            s.StreamPlacement = cfg.TwitchPlacement;
            s.StreamHeight = cfg.TwitchHeight;
            s.StreamAlertPopups = cfg.TwitchAlertPopups;
            s.StreamFont = cfg.TwitchFontName;
            s.StreamFontSize = cfg.TwitchFontSize;
            s.StreamBackgroundOpacity = cfg.TwitchBackgroundOpacity;
            s.StreamChannel = cfg.TwitchChannel;
            s.StreamModerationStatus = Twitch.ModerationStatus;
            s.StreamRoleAccess = Twitch.RoleAccess;
            s.StreamRedeemAuthorization = Twitch.NeedsRedeemPermission;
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
