// SteamVR overlay + SteamVR Input keybinds for OSC Stats (C# 5).
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Valve.VR;

namespace OscStats
{
    public class VrOverlay : IDisposable
    {
        public const string AppKey = "oscstats.overlay";
        public bool Connected { get; private set; }
        public bool Visible = true;
        public string Attach = "hmd";

        // Set by keybinds; Program reads and clears them.
        public bool ToggleOverlayPressed, ToggleChatboxPressed, CycleAttachPressed, PauseForChatPressed;

        ulong handle;
        ulong actionSet, actToggleOverlay, actToggleChatbox, actCycleAttach, actPauseForChat;
        ulong actCalibrationClick, sourceLeft, sourceRight;
        CalibrationActionDebug calibrationLeftDebug, calibrationRightDebug;
        RawTriggerDebug rawLeftDebug, rawRightDebug;
        readonly ulong[] actCustom = new ulong[6];
        ulong actDiscordMute, actDiscordDeafen, actDiscordPtt, actDiscordPresence;
        public volatile bool DiscordMutePressed, DiscordDeafenPressed, DiscordPttDown, DiscordPresencePressed;
        // "Custom toggle N" SteamVR actions that were pressed (N = 1..6); the engine passes them to the window
        public readonly System.Collections.Generic.Queue<int> CustomPressed = new System.Collections.Generic.Queue<int>();
        string baseDir;
        DateTime nextConnectTry = DateTime.MinValue;
        Compositor_FrameTiming[] timings = new Compositor_FrameTiming[128];
        string lastText = null;
        Config cfg;

        public VrOverlay(string baseDir) { this.baseDir = baseDir; }

        public void ApplyConfig(Config c)
        {
            string oldAccent = cfg == null ? null : cfg.ColAccent, oldBg = cfg == null ? null : cfg.ColBg;
            cfg = c;
            if (Connected)
            {
                ApplyPlacement(); ApplyPopupPlacement(); ApplyBatteryPlacement(); lastText = null; lastBattery = null;
                if (oldAccent != c.ColAccent || oldBg != c.ColBg) UpdateDashboardIcon();
            }
        }

        // Connects only when SteamVR is already running (never starts SteamVR by itself).
        public void TryConnect()
        {
            if (Connected || DateTime.Now < nextConnectTry) return;
            nextConnectTry = DateTime.Now.AddSeconds(5);
            if (!ProcessUtil.IsRunning("vrserver")) return;

            EVRInitError err = EVRInitError.None;
            OpenVR.Init(ref err, EVRApplicationType.VRApplication_Overlay);
            if (err != EVRInitError.None) { Log("SteamVR init failed: " + err); return; }

            // Register so the app shows up in SteamVR's Controller Bindings screen.
            string manifest = Path.Combine(baseDir, "oscstats.vrmanifest");
            EVRApplicationError aerr = OpenVR.Applications.AddApplicationManifest(manifest, false);
            if (aerr != EVRApplicationError.None) Log("Could not register app manifest: " + aerr);
            OpenVR.Applications.IdentifyApplication((uint)Process.GetCurrentProcess().Id, AppKey);
            // "Start with SteamVR" is SteamVR's own setting (Settings > Startup > Choose startup overlay apps);
            // it's only read here, and changed only when the user flips it in OSC Stats.
            autoLaunch = OpenVR.Applications.GetApplicationAutoLaunch(AppKey);
            AutoLaunchKnown = true;

            EVRInputError ierr = OpenVR.Input.SetActionManifestPath(Path.Combine(baseDir, "actions.json"));
            if (ierr != EVRInputError.None) Log("Keybinds unavailable (action manifest): " + ierr);
            OpenVR.Input.GetActionSetHandle("/actions/oscstats", ref actionSet);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/ToggleOverlay", ref actToggleOverlay);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/ToggleChatbox", ref actToggleChatbox);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/CycleOverlayPosition", ref actCycleAttach);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/PauseForChat", ref actPauseForChat);
            for (int i = 0; i < actCustom.Length; i++)
                OpenVR.Input.GetActionHandle("/actions/oscstats/in/Custom" + (i + 1), ref actCustom[i]);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/DiscordMute", ref actDiscordMute);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/DiscordDeafen", ref actDiscordDeafen);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/DiscordPushToTalk", ref actDiscordPtt);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/DiscordPresence", ref actDiscordPresence);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/ToggleBattery", ref actToggleBattery);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/SpaceDragLeft", ref actDragLeft);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/SpaceDragRight", ref actDragRight);
            EVRInputError calibrationHandleError = OpenVR.Input.GetActionHandle("/actions/oscstats/in/CalibrationClick", ref actCalibrationClick);
            EVRInputError leftSourceError = OpenVR.Input.GetInputSourceHandle("/user/hand/left", ref sourceLeft);
            EVRInputError rightSourceError = OpenVR.Input.GetInputSourceHandle("/user/hand/right", ref sourceRight);
            Log("SteamVR calibration input setup: action=" + calibrationHandleError + " handle=" + actCalibrationClick +
                ", leftSource=" + leftSourceError + " handle=" + sourceLeft +
                ", rightSource=" + rightSourceError + " handle=" + sourceRight + ".");
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/SpaceReset", ref actSpaceReset);

            EVROverlayError oerr = OpenVR.Overlay.CreateOverlay(AppKey + ".stats", "OSC Stats", ref handle);
            if (oerr != EVROverlayError.None)
            {
                Log("Could not create overlay: " + oerr);
                OpenVR.Shutdown();
                return;
            }
            Connected = true;
            lastText = null;
            ApplyPlacement();
            if (Visible) OpenVR.Overlay.ShowOverlay(handle);
            // battery overlay: its own panel with its own position (Devices tab)
            if (OpenVR.Overlay.CreateOverlay(AppKey + ".battery", "OSC Stats battery", ref batteryHandle) != EVROverlayError.None) batteryHandle = 0;
            lastBattery = null;
            CreateDashboard();
            Log("Connected to SteamVR.");
        }

        // ---- SteamVR dashboard panel (OSC Stats icon in the dashboard's apps bar)
        ulong dashMain, dashThumb;
        public readonly VrDashboard Dash = new VrDashboard();
        bool autoLaunch;
        public bool AutoLaunchKnown;
        DateTime nextAutoCheck = DateTime.MinValue;

        void CreateDashboard()
        {
            EVROverlayError e = OpenVR.Overlay.CreateDashboardOverlay(AppKey + ".dashboard", "OSC Stats", ref dashMain, ref dashThumb);
            if (e != EVROverlayError.None) { Log("Dashboard panel unavailable: " + e); dashMain = dashThumb = 0; return; }
            OpenVR.Overlay.SetOverlayWidthInMeters(dashMain, 2.2f);
            OpenVR.Overlay.SetOverlayInputMethod(dashMain, VROverlayInputMethod.Mouse);
            OpenVR.Overlay.SetOverlayFlag(dashMain, VROverlayFlags.SendVRDiscreteScrollEvents, true);
            OpenVR.Overlay.SetOverlayFlag(dashMain, VROverlayFlags.ShowTouchPadScrollWheel, true);
            HmdVector2_t scale = new HmdVector2_t(); scale.v0 = VrDashboard.W; scale.v1 = VrDashboard.H;
            OpenVR.Overlay.SetOverlayMouseScale(dashMain, ref scale);
            UpdateDashboardIcon();
            Dash.Dirty = true;
        }

        void UpdateDashboardIcon()
        {
            if (dashThumb == 0) return;
            Color accent = Theme.FromHex(cfg == null ? Theme.DefAccent : cfg.ColAccent, Theme.Accent);
            Color background = Theme.FromHex(cfg == null ? Theme.DefBg : cfg.ColBg, Theme.Bg);
            using (Bitmap icon = VrDashboard.Thumbnail(accent, background)) Upload(dashThumb, icon);
        }

        public bool DashboardOpen
        {
            get { return Connected && dashMain != 0 && OpenVR.Overlay.IsDashboardVisible() && OpenVR.Overlay.IsActiveDashboardOverlay(dashMain); }
        }

        public void DrawDashboard(DashState s)
        {
            if (!Connected || dashMain == 0) return;
            using (Bitmap bmp = Dash.Render(s)) dashTex.Upload(dashMain, bmp);
        }

        public bool AutoLaunch { get { return autoLaunch; } }

        // Opens SteamVR's Controller Bindings screen for OSC Stats (in the headset, or on the desktop).
        public void OpenBindingUI(bool onDesktop)
        {
            if (!Connected) return;
            EVRInputError e = OpenVR.Input.OpenBindingUI(AppKey, actionSet, 0, onDesktop);
            if (e != EVRInputError.None) Log("Couldn't open SteamVR keybinds: " + e);
        }

        public void SetAutoLaunch(bool on)
        {
            if (!Connected) return;
            OpenVR.Applications.SetApplicationAutoLaunch(AppKey, on);
            autoLaunch = OpenVR.Applications.GetApplicationAutoLaunch(AppKey);
            Log("Start with SteamVR: " + (autoLaunch ? "on" : "off"));
        }

        void PollDashboard()
        {
            if (DateTime.Now >= nextAutoCheck)
            {
                nextAutoCheck = DateTime.Now.AddSeconds(3);
                bool a = OpenVR.Applications.GetApplicationAutoLaunch(AppKey);
                if (a != autoLaunch) { autoLaunch = a; Dash.Dirty = true; }
            }
            if (dashMain == 0) return;
            VREvent_t ev = new VREvent_t();
            uint size = (uint)Marshal.SizeOf(typeof(VREvent_t));
            while (OpenVR.Overlay.PollNextOverlayEvent(dashMain, ref ev, size))
            {
                // SteamVR's mouse origin is bottom-left; the panel's is top-left
                float x = ev.data.mouse.x, y = VrDashboard.H - ev.data.mouse.y;
                switch ((EVREventType)ev.eventType)
                {
                    case EVREventType.VREvent_MouseMove: Dash.MouseMove(x, y); break;
                    case EVREventType.VREvent_MouseButtonDown:
                        QueueCalibrationClick(OpenVR.Overlay.GetPrimaryDashboardDevice(), "dashboard trigger click");
                        Dash.MouseDown(x, y);
                        break;
                    case EVREventType.VREvent_MouseButtonUp: Dash.MouseUp(x, y); break;
                    case EVREventType.VREvent_ScrollDiscrete: Dash.MouseScroll(ev.data.scroll.ydelta, false); break;
                    case EVREventType.VREvent_ScrollSmooth: Dash.MouseScroll(ev.data.scroll.ydelta, true); break;
                    case EVREventType.VREvent_FocusLeave: Dash.MouseLeave(); break;
                    case EVREventType.VREvent_OverlayShown: Dash.Dirty = true; break;
                }
            }
        }

        void Disconnect()
        {
            if (!Connected) return;
            try { OpenVR.Overlay.DestroyOverlay(handle); } catch { }
            try { if (dashMain != 0) OpenVR.Overlay.DestroyOverlay(dashMain); } catch { }
            try { if (dashThumb != 0) OpenVR.Overlay.DestroyOverlay(dashThumb); } catch { }
            try { if (batteryHandle != 0) OpenVR.Overlay.DestroyOverlay(batteryHandle); } catch { }
            try { if (popupHandle != 0) OpenVR.Overlay.DestroyOverlay(popupHandle); } catch { }
            try { OpenVR.Shutdown(); } catch { }
            Connected = false;
            handle = dashMain = dashThumb = popupHandle = batteryHandle = 0;
            popupUntil = DateTime.MinValue;
            current = null;
            FreePopup(shown); shown = null;
            AutoLaunchKnown = false;
            calibrationLeftDebug = new CalibrationActionDebug(); calibrationRightDebug = new CalibrationActionDebug();
            rawLeftDebug = new RawTriggerDebug(); rawRightDebug = new RawTriggerDebug();
            Log("SteamVR closed; waiting for it to come back.");
        }

        // Call often (~20x/sec): handles SteamVR events and keybinds.
        public void Poll()
        {
            if (!Connected) return;
            VREvent_t ev = new VREvent_t();
            uint size = (uint)Marshal.SizeOf(typeof(VREvent_t));
            while (OpenVR.System.PollNextEvent(ref ev, size))
            {
                if (ev.eventType == (uint)EVREventType.VREvent_ButtonPress &&
                    ev.data.controller.button == (uint)EVRButtonId.k_EButton_SteamVR_Trigger)
                    QueueCalibrationClick(ev.trackedDeviceIndex, "SteamVR button event");
                if (ev.eventType == (uint)EVREventType.VREvent_Quit)
                {
                    OpenVR.System.AcknowledgeQuit_Exiting();
                    Disconnect();
                    return;
                }
                if (ev.eventType == (uint)EVREventType.VREvent_TrackedDeviceActivated) { ApplyPlacement(); ApplyBatteryPlacement(); lastBattery = null; }
            }
            PollDashboard();

            if (actionSet == 0) return;
            VRActiveActionSet_t[] sets = new VRActiveActionSet_t[1];
            sets[0].ulActionSet = actionSet;
            if (OpenVR.Input.UpdateActionState(sets, (uint)Marshal.SizeOf(typeof(VRActiveActionSet_t))) != EVRInputError.None) return;
            if (Pressed(actToggleOverlay)) ToggleOverlayPressed = true;
            if (Pressed(actToggleChatbox)) ToggleChatboxPressed = true;
            if (Pressed(actCycleAttach)) CycleAttachPressed = true;
            if (Pressed(actPauseForChat)) PauseForChatPressed = true;
            for (int i = 0; i < actCustom.Length; i++)
                if (Pressed(actCustom[i])) lock (CustomPressed) CustomPressed.Enqueue(i + 1);
            if (Pressed(actDiscordMute)) DiscordMutePressed = true;
            if (Pressed(actDiscordDeafen)) DiscordDeafenPressed = true;
            DiscordPttDown = IsDown(actDiscordPtt);
            if (Pressed(actDiscordPresence)) DiscordPresencePressed = true;
            if (Pressed(actToggleBattery)) ToggleBatteryPressed = true;
            // playspace: held while dragging
            DragLeftHeld = IsDown(actDragLeft);
            DragRightHeld = IsDown(actDragRight);
            bool leftClicked, rightClicked;
            CalibrationLeftHeld = ReadCalibrationAction("left", sourceLeft, ref calibrationLeftDebug, out leftClicked);
            CalibrationRightHeld = ReadCalibrationAction("right", sourceRight, ref calibrationRightDebug, out rightClicked);
            if (leftClicked) QueueCalibrationClick(OpenVR.System.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.LeftHand), "SteamVR action");
            if (rightClicked) QueueCalibrationClick(OpenVR.System.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.RightHand), "SteamVR action");
            PollRawTrigger("left", ETrackedControllerRole.LeftHand, ref rawLeftDebug);
            PollRawTrigger("right", ETrackedControllerRole.RightHand, ref rawRightDebug);
            if (Pressed(actSpaceReset)) ResetSpacePressed = true;
        }

        ulong actDragLeft, actDragRight, actSpaceReset;
        public volatile bool DragLeftHeld, DragRightHeld, ResetSpacePressed;
        public volatile bool CalibrationLeftHeld, CalibrationRightHeld;
        int calibrationClickDevice = -1;

        void QueueCalibrationClick(uint device, string source)
        {
            if (device >= OpenVR.k_unMaxTrackedDeviceCount) return;
            ETrackedControllerRole role = OpenVR.System.GetControllerRoleForTrackedDeviceIndex(device);
            if (role != ETrackedControllerRole.LeftHand && role != ETrackedControllerRole.RightHand) return;
            System.Threading.Interlocked.Exchange(ref calibrationClickDevice, (int)device);
            Log("SteamVR calibration trigger click: device=" + device + ", hand=" + role + ", source=" + source + ".");
        }

        public uint ConsumeCalibrationClick()
        {
            int device = System.Threading.Interlocked.Exchange(ref calibrationClickDevice, -1);
            return device < 0 ? OpenVR.k_unTrackedDeviceIndexInvalid : (uint)device;
        }

        public void ClearCalibrationClick()
        {
            System.Threading.Interlocked.Exchange(ref calibrationClickDevice, -1);
        }

        struct CalibrationActionDebug
        {
            public bool Seen, Active, State;
            public ulong Origin;
            public EVRInputError Error;
        }

        struct RawTriggerDebug
        {
            public bool Seen, Button;
            public uint Device;
            public int Axis, ValueBucket;
        }

        bool ReadCalibrationAction(string hand, ulong source, ref CalibrationActionDebug previous, out bool clicked)
        {
            InputDigitalActionData_t data = new InputDigitalActionData_t();
            EVRInputError error = actCalibrationClick == 0 ? EVRInputError.InvalidHandle :
                OpenVR.Input.GetDigitalActionData(actCalibrationClick, ref data, (uint)Marshal.SizeOf(typeof(InputDigitalActionData_t)), source);
            if (!previous.Seen || error != previous.Error || data.bActive != previous.Active || data.bState != previous.State ||
                data.activeOrigin != previous.Origin || data.bChanged)
            {
                Log("SteamVR calibration action [" + hand + "]: error=" + error + ", active=" + data.bActive +
                    ", down=" + data.bState + ", changed=" + data.bChanged + ", origin=" + data.activeOrigin +
                    ", updateTime=" + data.fUpdateTime.ToString("0.000") + ".");
            }
            previous.Seen = true; previous.Error = error; previous.Active = data.bActive;
            previous.State = data.bState; previous.Origin = data.activeOrigin;
            clicked = error == EVRInputError.None && data.bActive && data.bChanged && data.bState;
            return error == EVRInputError.None && data.bActive && data.bState;
        }

        void PollRawTrigger(string hand, ETrackedControllerRole role, ref RawTriggerDebug previous)
        {
            uint device = OpenVR.System.GetTrackedDeviceIndexForControllerRole(role);
            if (device == OpenVR.k_unTrackedDeviceIndexInvalid || device >= OpenVR.k_unMaxTrackedDeviceCount)
            {
                if (!previous.Seen || previous.Device != device)
                    Log("SteamVR raw trigger [" + hand + "]: no controller device (index=" + device + ").");
                previous.Seen = true; previous.Device = device; previous.Axis = -1; previous.ValueBucket = -1; previous.Button = false;
                return;
            }

            int axis = previous.Seen && previous.Device == device ? previous.Axis : FindTriggerAxis(device);
            VRControllerState_t state = new VRControllerState_t();
            bool read = OpenVR.System.GetControllerState(device, ref state, (uint)Marshal.SizeOf(typeof(VRControllerState_t)));
            ulong triggerMask = 1UL << (int)EVRButtonId.k_EButton_SteamVR_Trigger;
            bool button = read && (state.ulButtonPressed & triggerMask) != 0;
            float value = read && axis >= 0 ? ControllerAxis(state, axis).x : 0f;
            int bucket = (int)Math.Round(Math.Max(0f, Math.Min(1f, value)) * 20f);
            if (!previous.Seen || previous.Device != device || previous.Axis != axis || previous.Button != button || previous.ValueBucket != bucket)
            {
                Log("SteamVR raw trigger [" + hand + "]: device=" + device + ", read=" + read + ", axis=" + axis +
                    ", analog=" + value.ToString("0.000") + ", button=" + button + ", packet=" + state.unPacketNum + ".");
            }
            previous.Seen = true; previous.Device = device; previous.Axis = axis;
            previous.Button = button; previous.ValueBucket = bucket;
        }

        static int FindTriggerAxis(uint device)
        {
            for (int i = 0; i < 5; i++)
            {
                ETrackedPropertyError error = ETrackedPropertyError.TrackedProp_Success;
                int type = OpenVR.System.GetInt32TrackedDeviceProperty(device,
                    (ETrackedDeviceProperty)((int)ETrackedDeviceProperty.Prop_Axis0Type_Int32 + i), ref error);
                if (error == ETrackedPropertyError.TrackedProp_Success && type == (int)EVRControllerAxisType.k_eControllerAxis_Trigger) return i;
            }
            return -1;
        }

        static VRControllerAxis_t ControllerAxis(VRControllerState_t state, int axis)
        {
            switch (axis) { case 0: return state.rAxis0; case 1: return state.rAxis1; case 2: return state.rAxis2; case 3: return state.rAxis3; default: return state.rAxis4; }
        }

        // ---- battery overlay (SteamVR devices' battery %)
        ulong batteryHandle, actToggleBattery;
        public volatile bool ToggleBatteryPressed;
        public bool BatteryVisible = true;
        string lastBattery;
        readonly OverlayTexture batteryTex = new OverlayTexture();

        // devices = what to list (already filtered); redraws only when something changed
        public void UpdateBattery(System.Collections.Generic.List<VrDevice> devices)
        {
            if (!Connected || batteryHandle == 0 || cfg == null) return;
            if (!BatteryVisible || devices.Count == 0)
            {
                if (lastBattery != "hidden") { OpenVR.Overlay.HideOverlay(batteryHandle); lastBattery = "hidden"; }
                return;
            }
            System.Text.StringBuilder sig = new System.Text.StringBuilder(cfg.FontName + cfg.TextColor + cfg.BackgroundColor);
            foreach (VrDevice d in devices) sig.Append('|').Append(d.Name).Append(d.Percent).Append(d.Charging);
            if (sig.ToString() == lastBattery) return;
            bool wasHidden = lastBattery == null || lastBattery == "hidden";
            lastBattery = sig.ToString();
            using (Bitmap bmp = Devices.Render(devices, cfg.FontName, ParseColor(cfg.TextColor, Color.White), ParseColor(cfg.BackgroundColor, Color.FromArgb(180, 16, 16, 24))))
                batteryTex.Upload(batteryHandle, bmp);
            if (wasHidden) { ApplyBatteryPlacement(); OpenVR.Overlay.ShowOverlay(batteryHandle); }
        }

        void ApplyBatteryPlacement()
        {
            if (!Connected || batteryHandle == 0 || cfg == null) return;
            PlaceOverlay(batteryHandle, cfg.BatteryAttach, cfg.BatteryPlacement);
            OpenVR.Overlay.SetOverlayAlpha(batteryHandle, Math.Max(0f, Math.Min(1f, cfg.OverlayOpacity)));
            batteryShowingBack = false;   // the back-side check re-applies next tick
        }

        // places an overlay relative to the headset or a hand (falls back to the headset if that hand isn't there)
        void PlaceOverlay(ulong h, string attach, Config.Placement pl)
        {
            uint device = OpenVR.k_unTrackedDeviceIndex_Hmd;
            if (attach == "leftHand") device = OpenVR.System.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.LeftHand);
            if (attach == "rightHand") device = OpenVR.System.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.RightHand);
            if (device == OpenVR.k_unTrackedDeviceIndexInvalid) device = OpenVR.k_unTrackedDeviceIndex_Hmd;
            OpenVR.Overlay.SetOverlayWidthInMeters(h, Math.Max(0.02f, pl.Width));
            HmdMatrix34_t m = Transform(pl);
            OpenVR.Overlay.SetOverlayTransformTrackedDeviceRelative(h, device, ref m);
        }

        // a held button (push-to-talk): true while it's down
        bool IsDown(ulong action)
        {
            return IsDown(action, OpenVR.k_ulInvalidInputValueHandle);
        }

        bool IsDown(ulong action, ulong source)
        {
            if (action == 0) return false;
            InputDigitalActionData_t d = new InputDigitalActionData_t();
            if (OpenVR.Input.GetDigitalActionData(action, ref d, (uint)Marshal.SizeOf(typeof(InputDigitalActionData_t)),
                                                  source) != EVRInputError.None) return false;
            return d.bActive && d.bState;
        }

        bool Pressed(ulong action)
        {
            if (action == 0) return false;
            InputDigitalActionData_t d = new InputDigitalActionData_t();
            if (OpenVR.Input.GetDigitalActionData(action, ref d, (uint)Marshal.SizeOf(typeof(InputDigitalActionData_t)),
                                                  OpenVR.k_ulInvalidInputValueHandle) != EVRInputError.None) return false;
            return d.bActive && d.bChanged && d.bState;
        }

        public void SetVisible(bool v)
        {
            Visible = v;
            if (!Connected) return;
            if (v) OpenVR.Overlay.ShowOverlay(handle); else OpenVR.Overlay.HideOverlay(handle);
        }

        public void SetAttach(string a)
        {
            if (a != "hmd" && a != "leftHand" && a != "rightHand") return;
            Attach = a;
            ApplyPlacement();
        }

        public void CycleAttach()
        {
            Attach = Attach == "hmd" ? "leftHand" : Attach == "leftHand" ? "rightHand" : "hmd";
            ApplyPlacement();
        }

        int texWidthPx;   // width of the last drawn overlay texture

        // ---- one-sided overlay: SteamVR draws overlays from both sides; hide it while the headset is behind it
        readonly TrackedDevicePose_t[] poses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
        uint attachedDevice;
        bool showingBack;

        public void UpdateBackface()
        {
            if (!Connected || cfg == null) return;
            bool posesRead = false;
            // stats overlay
            if (handle != 0)
            {
                bool wantHide = false;
                if (Visible && attachedDevice != OpenVR.k_unTrackedDeviceIndex_Hmd)
                {
                    OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses); posesRead = true;
                    Config.Placement p;
                    if (!cfg.Placements.TryGetValue(Attach, out p)) p = cfg.Placements["hmd"];
                    wantHide = SeenFromBehind(attachedDevice, p, showingBack);
                }
                if (wantHide != showingBack)
                {
                    showingBack = wantHide;
                    OpenVR.Overlay.SetOverlayAlpha(handle, wantHide ? 0f : Math.Max(0f, Math.Min(1f, cfg.OverlayOpacity)));
                }
            }
            // battery overlay (on a wrist): fully see-through from behind
            if (batteryHandle != 0)
            {
                bool wantHide = false;
                if (BatteryVisible)
                {
                    uint dev = OpenVR.System.GetTrackedDeviceIndexForControllerRole(cfg.BatteryAttach == "rightHand" ? ETrackedControllerRole.RightHand : ETrackedControllerRole.LeftHand);
                    if (dev != OpenVR.k_unTrackedDeviceIndexInvalid)
                    {
                        if (!posesRead) OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);
                        wantHide = SeenFromBehind(dev, cfg.BatteryPlacement, batteryShowingBack);
                    }
                }
                if (wantHide != batteryShowingBack)
                {
                    batteryShowingBack = wantHide;
                    OpenVR.Overlay.SetOverlayAlpha(batteryHandle, wantHide ? 0f : Math.Max(0f, Math.Min(1f, cfg.OverlayOpacity)));
                }
            }
        }

        bool batteryShowingBack;

        // true when the headset is behind an overlay placed at p on device (uses the poses just read)
        bool SeenFromBehind(uint device, Config.Placement p, bool hiddenNow)
        {
            if (device >= poses.Length || !poses[device].bPoseIsValid || !poses[0].bPoseIsValid) return hiddenNow;
            HmdMatrix34_t d = poses[device].mDeviceToAbsoluteTracking, r = Transform(p), h = poses[0].mDeviceToAbsoluteTracking;
            // overlay centre in the world, and the direction its front faces (its +Z axis)
            float cx = d.m0 * p.X + d.m1 * p.Y + d.m2 * p.Z + d.m3;
            float cy = d.m4 * p.X + d.m5 * p.Y + d.m6 * p.Z + d.m7;
            float cz = d.m8 * p.X + d.m9 * p.Y + d.m10 * p.Z + d.m11;
            float nx = d.m0 * r.m2 + d.m1 * r.m6 + d.m2 * r.m10;
            float ny = d.m4 * r.m2 + d.m5 * r.m6 + d.m6 * r.m10;
            float nz = d.m8 * r.m2 + d.m9 * r.m6 + d.m10 * r.m10;
            float dot = nx * (h.m3 - cx) + ny * (h.m7 - cy) + nz * (h.m11 - cz);
            // small dead zone so it doesn't flicker when seen edge-on
            return hiddenNow ? dot < 0.02f : dot < -0.02f;
        }

        // The configured width is for a full-width texture; a narrower (fit-to-text) texture gets a
        // proportionally narrower overlay so the text stays the same size.
        void ApplyWidth()
        {
            if (!Connected || cfg == null || handle == 0) return;
            Config.Placement p;
            if (!cfg.Placements.TryGetValue(Attach, out p)) p = cfg.Placements["hmd"];
            float scale = texWidthPx > 0 && cfg.PixelWidth > 0 ? Math.Min(1f, (float)texWidthPx / cfg.PixelWidth) : 1f;
            OpenVR.Overlay.SetOverlayWidthInMeters(handle, Math.Max(0.01f, p.Width * scale));
        }

        void ApplyPlacement()
        {
            if (!Connected || cfg == null) return;
            Config.Placement p;
            if (!cfg.Placements.TryGetValue(Attach, out p)) p = cfg.Placements["hmd"];
            uint device = OpenVR.k_unTrackedDeviceIndex_Hmd;
            if (Attach == "leftHand") device = OpenVR.System.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.LeftHand);
            if (Attach == "rightHand") device = OpenVR.System.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.RightHand);
            if (device == OpenVR.k_unTrackedDeviceIndexInvalid) device = OpenVR.k_unTrackedDeviceIndex_Hmd;
            attachedDevice = device;
            showingBack = false; // opacity is reset below; the back-side check re-applies next tick

            HmdMatrix34_t m = Transform(p);
            ApplyWidth();
            OpenVR.Overlay.SetOverlayAlpha(handle, Math.Max(0f, Math.Min(1f, cfg.OverlayOpacity)));
            OpenVR.Overlay.SetOverlayTransformTrackedDeviceRelative(handle, device, ref m);
        }

        // rotation in degrees: pitch (X), yaw (Y), roll (Z); R = Ry * Rx * Rz
        static HmdMatrix34_t Transform(Config.Placement p)
        {
            double x = p.Pitch * Math.PI / 180, y = p.Yaw * Math.PI / 180, z = p.Roll * Math.PI / 180;
            double cx = Math.Cos(x), sx = Math.Sin(x), cy = Math.Cos(y), sy = Math.Sin(y), cz = Math.Cos(z), sz = Math.Sin(z);
            // Rx*Rz
            double[,] a = {
                { cz, -sz, 0 },
                { cx * sz, cx * cz, -sx },
                { sx * sz, sx * cz, cx } };
            double[,] ry = { { cy, 0, sy }, { 0, 1, 0 }, { -sy, 0, cy } };
            double[,] r = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    r[i, j] = ry[i, 0] * a[0, j] + ry[i, 1] * a[1, j] + ry[i, 2] * a[2, j];
            HmdMatrix34_t m = new HmdMatrix34_t();
            m.m0 = (float)r[0, 0]; m.m1 = (float)r[0, 1]; m.m2 = (float)r[0, 2]; m.m3 = p.X;
            m.m4 = (float)r[1, 0]; m.m5 = (float)r[1, 1]; m.m6 = (float)r[1, 2]; m.m7 = p.Y;
            m.m8 = (float)r[2, 0]; m.m9 = (float)r[2, 1]; m.m10 = (float)r[2, 2]; m.m11 = p.Z;
            return m;
        }

        // FPS of the given VR game process, or null if it isn't the current SteamVR scene app.
        public double? SceneFps(int pid)
        {
            if (!Connected || pid == 0) return null;
            if (OpenVR.Applications.GetCurrentSceneProcessId() != (uint)pid) return null;
            double fps, reproj;
            return SteamVrTiming(out fps, out reproj) ? (double?)fps : null;
        }

        // FPS of whatever game SteamVR is currently running, plus % of reprojected frames (last ~1 s).
        public bool SteamVrTiming(out double fps, out double reprojPct)
        {
            fps = 0; reprojPct = 0;
            if (!Connected || OpenVR.Applications.GetCurrentSceneProcessId() == 0) return false;
            uint size = (uint)Marshal.SizeOf(typeof(Compositor_FrameTiming));
            for (int i = 0; i < timings.Length; i++) timings[i].m_nSize = size;
            uint n = OpenVR.Compositor.GetFrameTimings(timings);
            if (n == 0) return false;
            // Each entry is one frame the game delivered; count them over the last ~1 s of timestamps.
            double newest = timings[n - 1].m_flSystemTimeInSeconds, oldest = newest;
            int count = 0;
            long presents = 0, repeats = 0;
            for (int i = 0; i < n; i++)
            {
                double t = timings[i].m_flSystemTimeInSeconds;
                if (t <= 0 || newest - t > 1.0) continue;
                if (t < oldest) oldest = t;
                count++;
                uint p = timings[i].m_nNumFramePresents;
                presents += Math.Max(1u, p) + timings[i].m_nNumDroppedFrames;
                if (p > 1) repeats += p - 1;
                repeats += timings[i].m_nNumDroppedFrames;
            }
            double span = newest - oldest;
            if (count < 2 || span <= 0) return false;
            fps = (count - 1) / span;
            reprojPct = presents > 0 ? 100.0 * repeats / presents : 0;
            return true;
        }

        // Headset refresh rate in Hz.
        public double? HmdHz()
        {
            if (!Connected) return null;
            ETrackedPropertyError err = ETrackedPropertyError.TrackedProp_Success;
            float hz = OpenVR.System.GetFloatTrackedDeviceProperty(OpenVR.k_unTrackedDeviceIndex_Hmd,
                ETrackedDeviceProperty.Prop_DisplayFrequency_Float, ref err);
            return err == ETrackedPropertyError.TrackedProp_Success && hz > 0 ? (double?)hz : null;
        }

        // ---------------------------------------------------------------- drawing
        public void Draw(string text)
        {
            if (!Connected || cfg == null || text == lastText) return;
            lastText = text;
            int w = texWidthPx;
            using (Bitmap bmp = RenderStats(cfg, text, ref w))
            {
                if (w != texWidthPx) { texWidthPx = w; ApplyWidth(); } // keep the text the same size in VR
                statsTex.Upload(handle, bmp);
            }
        }

        // Draws the stats overlay texture. prevWidth: the last texture width (for fit-to-text), updated.
        public static Bitmap RenderStats(Config cfg, string text, ref int prevWidth)
        {
            if (string.IsNullOrEmpty(text)) text = " ";
            int texWidthPx = prevWidth;
            using (Font font = new Font(cfg.FontName, cfg.FontSize, cfg.FontBold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (StringFormat fmt = new StringFormat(StringFormat.GenericTypographic))
            {
                int pad = cfg.OverlayPadding >= 0 ? cfg.OverlayPadding : (int)(cfg.FontSize * 0.6f);
                int width = cfg.PixelWidth;
                SizeF measured;
                using (Bitmap probe = new Bitmap(1, 1))
                using (Graphics pg = Graphics.FromImage(probe))
                {
                    pg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    if (cfg.OverlayFitToText)
                    {
                        // shrink the background to the longest line (never wider than the texture width)
                        SizeF natural = pg.MeasureString(text, font, 100000, fmt);
                        int target = Math.Max(32, Math.Min(cfg.PixelWidth, (int)Math.Ceiling(natural.Width) + 4 + pad * 2));
                        target = Math.Min(cfg.PixelWidth, (target + 31) / 32 * 32); // steps of 32 px
                        // grow right away, but only shrink when it's clearly narrower, so changing numbers
                        // (e.g. 89 -> 90 fps) don't make the background twitch
                        width = texWidthPx <= 0 || target > texWidthPx || target <= texWidthPx - 64 ? target : texWidthPx;
                    }
                    measured = pg.MeasureString(text, font, Math.Max(8, width - pad * 2), fmt);
                }
                int height = Math.Max(16, (int)Math.Ceiling(measured.Height) + pad * 2);
                prevWidth = width;

                Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    using (GraphicsPath path = RoundedRect(new Rectangle(0, 0, width - 1, height - 1), Math.Max(4, Math.Min(pad, height / 2 - 1))))
                    using (SolidBrush bg = new SolidBrush(ParseColor(cfg.BackgroundColor, Color.FromArgb(180, 16, 16, 24))))
                        g.FillPath(bg, path);
                    using (SolidBrush fg = new SolidBrush(ParseColor(cfg.TextColor, Color.White)))
                        g.DrawString(text, font, fg, new RectangleF(pad, pad, width - pad * 2, height - pad * 2), fmt);
                }
                return bmp;
            }
        }

        readonly OverlayTexture statsTex = new OverlayTexture(), dashTex = new OverlayTexture(), popupTex = new OverlayTexture();

        // ---- Discord notification popup (in front of you, a little below eye level)
        ulong popupHandle;
        DateTime popupUntil = DateTime.MinValue;
        public bool PopupShowing { get { return popupHandle != 0 && DateTime.Now < popupUntil; } }

        public void ShowPopup(Popup p)
        {
            if (!Connected) return;
            if (popupHandle == 0)
            {
                if (OpenVR.Overlay.CreateOverlay(AppKey + ".popup", "OSC Stats popup", ref popupHandle) != EVROverlayError.None) { popupHandle = 0; return; }
                OpenVR.Overlay.SetOverlaySortOrder(popupHandle, 10);
            }
            ApplyPopupPlacement();   // every time: controllers may have connected since, or the setting changed
            using (Bitmap bmp = RenderPopup(p, 0)) popupTex.Upload(popupHandle, bmp);
            OpenVR.Overlay.ShowOverlay(popupHandle);
            popupUntil = DateTime.Now.AddSeconds(Math.Max(2, p.Seconds));
            popupShown = DateTime.Now; lastFrame = popupShown;
            current = p.Animated ? p : null;
            if (shown != null && shown != p) FreePopup(shown);
            shown = p;
        }

        // GIF frames can be tens of MB: let them go as soon as the popup is gone
        static void FreePopup(Popup p)
        {
            if (p == null) return;
            DisposeAnim(p.PreviewAnim);
            if (p.AvatarBmp != null) p.AvatarBmp.Dispose();
            p.PreviewAnim = null; p.AvatarBmp = null;
        }

        static void DisposeAnim(PopupMedia.Anim a)
        {
            if (a == null || a.Frames == null) return;
            foreach (Bitmap f in a.Frames) if (f != null) f.Dispose();
        }

        Popup shown;                 // the popup on screen
        Popup current;               // the same, while it has something animated
        DateTime popupShown, lastFrame;

        // where the popup sits (Discord tab → Popup position); applied live while it's showing
        void ApplyPopupPlacement()
        {
            if (!Connected || popupHandle == 0) return;
            Config.Placement pl = cfg != null ? cfg.PopupPlacement : Config.DefaultPopupPlacement();
            string attach = cfg != null ? cfg.PopupAttach : "hmd";
            uint device = OpenVR.k_unTrackedDeviceIndex_Hmd;
            if (attach == "leftHand") device = OpenVR.System.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.LeftHand);
            if (attach == "rightHand") device = OpenVR.System.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.RightHand);
            if (device == OpenVR.k_unTrackedDeviceIndexInvalid) device = OpenVR.k_unTrackedDeviceIndex_Hmd;
            OpenVR.Overlay.SetOverlayWidthInMeters(popupHandle, Math.Max(0.05f, pl.Width));
            HmdMatrix34_t m = Transform(pl);
            OpenVR.Overlay.SetOverlayTransformTrackedDeviceRelative(popupHandle, device, ref m);
        }

        // call every tick: hides the popup when its time is up
        public void UpdatePopup()
        {
            if (popupHandle != 0 && popupUntil != DateTime.MinValue && DateTime.Now >= popupUntil)
            {
                OpenVR.Overlay.HideOverlay(popupHandle);
                popupUntil = DateTime.MinValue;
                current = null;
                FreePopup(shown); shown = null;
                return;
            }
            // animated GIF / emote: next frame (about 15 per second)
            if (current != null && popupHandle != 0 && (DateTime.Now - lastFrame).TotalMilliseconds >= 60)
            {
                lastFrame = DateTime.Now;
                try { using (Bitmap bmp = RenderPopup(current, (int)(lastFrame - popupShown).TotalMilliseconds)) popupTex.Upload(popupHandle, bmp); }
                catch { current = null; }
            }
        }

        public static Bitmap RenderPopup(Popup p) { return RenderPopup(p, 0); }

        [ThreadStatic] static bool sawAnimation;

        // ms = time since the popup appeared, for the frame of anything animated
        public static Bitmap RenderPopup(Popup p, int ms)
        {
            sawAnimation = false;
            Bitmap result = RenderPopupFrame(p, ms);
            if (sawAnimation) p.Animated = true;
            return result;
        }

        static Bitmap RenderPopupFrame(Popup p, int ms)
        {
            frameMs = ms;
            const int W = 820, pad = 26, icon = 104;
            using (Font title = new Font("Segoe UI Semibold", 30f, GraphicsUnit.Pixel))
            using (Font small = new Font("Segoe UI", 21f, GraphicsUnit.Pixel))
            using (Font body = new Font("Segoe UI", 27f, GraphicsUnit.Pixel))
            using (StringFormat wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
            {
                int textX = pad + icon + 22, textW = W - textX - pad;
                // headline: "@username" when known (otherwise the plain title), then "server · #channel" / "Direct message"
                string head = p.User ?? p.Title ?? "";
                string sub = p.User != null ? (p.Where ?? (p.Title == "Incoming call" ? "Incoming call" : "")) : "";
                SizeF ts;
                float bodyH;
                using (Bitmap probe = new Bitmap(1, 1)) using (Graphics pg = Graphics.FromImage(probe))
                {
                    ts = pg.MeasureString(head, title, textW, wrap);
                    bodyH = (p.Content ?? "").Length == 0 ? 0 : RichText(pg, p.Content, body, null, new RectangleF(0, 0, textW, 10000), 4, false);
                }
                // GIF / image preview (animated), fitted under the text
                if (!p.PreviewDone) { p.PreviewAnim = PopupMedia.LoadAnim(p.Image, textW, 300, true); p.PreviewDone = true; }
                Bitmap preview = p.PreviewAnim != null ? p.PreviewAnim.At(ms) : null;
                if (p.PreviewAnim != null && p.PreviewAnim.Animated) sawAnimation = true;
                SizeF prevSize = preview != null ? new SizeF(preview.Width, preview.Height) : SizeF.Empty;
                float titleH = Math.Min(ts.Height, 84), subH = sub.Length > 0 ? small.Height + 4 : 0;
                float prevH = preview != null ? prevSize.Height + 12 : 0;
                int H = Math.Max(icon + pad * 2, (int)(pad * 2 + titleH + subH + 8 + bodyH + prevH));
                Bitmap bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    using (GraphicsPath path = RoundedRect(new Rectangle(0, 0, W - 1, H - 1), 22))
                    {
                        using (SolidBrush bg = new SolidBrush(Color.FromArgb(235, 22, 26, 34))) g.FillPath(bg, path);
                        using (Pen edge = new Pen(p.Music ? Color.FromArgb(45, 212, 191) : Color.FromArgb(88, 101, 242), 3)) g.DrawPath(edge, path);
                    }
                    Rectangle ir = new Rectangle(pad, preview != null ? pad : (H - icon) / 2, icon, icon);
                    if (!p.AvatarDone) { p.AvatarBmp = ImageDecode.Load(p.Icon); p.AvatarDone = true; }   // WebP (Discord), PNG, JPEG...
                    Image avatar = p.AvatarBmp;
                    using (GraphicsPath artShape = p.Music ? RoundedRect(ir, 16) : new GraphicsPath())
                    {
                        if (!p.Music) artShape.AddEllipse(ir);
                        if (avatar != null) { g.SetClip(artShape); g.DrawImage(avatar, ir); g.ResetClip(); }
                        else
                        {
                            // no profile picture sent (calls): the person's initial on Discord blurple
                            using (SolidBrush b = new SolidBrush(p.Music ? Color.FromArgb(35, 70, 68) : Color.FromArgb(88, 101, 242))) g.FillPath(b, artShape);
                            string who = p.Music ? "♫" : (p.User ?? p.Title ?? "?").TrimStart('@');
                            string initial = p.Music ? who : (who.Length > 0 ? who.Substring(0, 1).ToUpperInvariant() : "?");
                            using (Font f = new Font("Segoe UI Semibold", p.Music ? 44f : 50f, GraphicsUnit.Pixel))
                            using (StringFormat c = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                                g.DrawString(initial, f, Brushes.White, ir, c);
                        }
                    }
                    using (SolidBrush white = new SolidBrush(Color.White))
                    using (SolidBrush soft = new SolidBrush(Color.FromArgb(210, 218, 228)))
                    {
                        g.DrawString(head, title, white, new RectangleF(textX, pad, textW, titleH), wrap);
                        if (sub.Length > 0)
                            using (SolidBrush blurple = new SolidBrush(Color.FromArgb(160, 170, 250)))
                                g.DrawString(sub, small, blurple, new RectangleF(textX, pad + titleH, textW, subH), wrap);
                        float by = pad + titleH + subH + 8;
                        if (bodyH > 0) RichText(g, p.Content, body, soft, new RectangleF(textX, by, textW, bodyH + 2), 4, true);
                        if (preview != null)
                        {
                            RectangleF pr = new RectangleF(textX, by + bodyH + 12, prevSize.Width, prevSize.Height);
                            using (GraphicsPath rp = RoundedRect(Rectangle.Round(pr), 12)) { g.SetClip(rp); g.DrawImage(preview, pr); g.ResetClip(); }
                        }
                    }
                }
                return bmp;
            }
        }

        // ---- text with full-color emoji pictures, word-wrapped; returns the height used
        const int MaxEmojiCache = 64, MaxCustomCache = 16;
        static readonly System.Collections.Generic.Dictionary<string, Bitmap> emojiCache = new System.Collections.Generic.Dictionary<string, Bitmap>();
        static readonly System.Collections.Generic.Queue<string> emojiOrder = new System.Collections.Generic.Queue<string>();

        static readonly System.Collections.Generic.Dictionary<string, PopupMedia.Anim> customCache = new System.Collections.Generic.Dictionary<string, PopupMedia.Anim>();
        static readonly System.Collections.Generic.Queue<string> customOrder = new System.Collections.Generic.Queue<string>();
        [ThreadStatic] static int frameMs;

        static Bitmap EmojiBitmap(string code)
        {
            if (code.StartsWith("custom:"))
            {
                PopupMedia.Anim a;
                lock (customCache)
                    if (!customCache.TryGetValue(code, out a))
                    {
                        a = PopupMedia.LoadAnim(PopupMedia.CustomEmoji(code.Substring(7)), 96, 96);
                        while (customCache.Count >= MaxCustomCache && customOrder.Count > 0)
                        {
                            string old = customOrder.Dequeue(); PopupMedia.Anim gone;
                            if (customCache.TryGetValue(old, out gone)) { customCache.Remove(old); DisposeAnim(gone); }
                        }
                        customCache[code] = a;
                        customOrder.Enqueue(code);
                    }
                if (a == null) return null;
                if (a.Animated) sawAnimation = true;
                return a.At(frameMs);
            }
            lock (emojiCache)
            {
                Bitmap b;
                if (emojiCache.TryGetValue(code, out b)) return b;
                b = ImageDecode.Load(PopupMedia.Emoji(code));
                while (emojiCache.Count >= MaxEmojiCache && emojiOrder.Count > 0)
                {
                    string old = emojiOrder.Dequeue(); Bitmap gone;
                    if (emojiCache.TryGetValue(old, out gone)) { emojiCache.Remove(old); if (gone != null) gone.Dispose(); }
                }
                emojiCache[code] = b;
                emojiOrder.Enqueue(code);
                return b;
            }
        }

        static void ClearMediaCaches()
        {
            lock (emojiCache)
            {
                foreach (Bitmap b in emojiCache.Values) if (b != null) b.Dispose();
                emojiCache.Clear(); emojiOrder.Clear();
            }
            lock (customCache)
            {
                foreach (PopupMedia.Anim a in customCache.Values) DisposeAnim(a);
                customCache.Clear(); customOrder.Clear();
            }
        }

        internal static float RichText(Graphics g, string text, Font font, Brush brush, RectangleF r, int maxLines, bool draw)
        {
            float lineH = font.Height * 1.12f, em = font.Size * 1.15f, x = 0, y = 0;
            int line = 1;
            StringFormat tf = StringFormat.GenericTypographic;
            StringFormat sp = (StringFormat)StringFormat.GenericTypographic.Clone();
            sp.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
            foreach (PopupMedia.Piece piece in PopupMedia.Split(text))
            {
                string[] tokens = piece.IsEmoji ? new string[] { piece.Text } : Regex.Split(piece.Text, @"(\s+)");
                foreach (string tok in tokens)
                {
                    if (tok.Length == 0) continue;
                    bool space = !piece.IsEmoji && tok.Trim().Length == 0;
                    if (space && tok.Contains("\n"))
                    {
                        if (++line > maxLines) return line * lineH - lineH;
                        x = 0; y += lineH; continue;
                    }
                    Bitmap emoji = piece.IsEmoji ? EmojiBitmap(piece.Code) : null;
                    float ew = emoji != null ? em * Math.Min(3f, (float)emoji.Width / Math.Max(1, emoji.Height)) : 0;   // wide emotes stay wide
                    float w = emoji != null ? ew + 3 : g.MeasureString(tok, font, PointF.Empty, space ? sp : tf).Width;
                    if (x > 0 && x + w > r.Width && !space)
                    {
                        if (++line > maxLines)
                        {
                            if (draw) g.DrawString("…", font, brush, r.X + Math.Min(x, r.Width - 20), r.Y + y, tf);
                            return y + lineH;
                        }
                        x = 0; y += lineH;
                    }
                    if (space && x == 0) continue;   // no leading spaces on a new line
                    if (draw)
                    {
                        if (emoji != null) g.DrawImage(emoji, r.X + x, r.Y + y + (lineH - em) / 2 - 1, ew, em);
                        else g.DrawString(tok, font, brush, r.X + x, r.Y + y, tf);
                    }
                    x += w;
                }
            }
            return y + lineH;
        }

        static void Upload(ulong handle, Bitmap bmp)
        {
            Rectangle rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            int bytes = bmp.Width * bmp.Height * 4;
            byte[] buf = new byte[bytes];
            for (int y = 0; y < bmp.Height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, buf, y * bmp.Width * 4, bmp.Width * 4);
            bmp.UnlockBits(data);
            for (int i = 0; i < bytes; i += 4) { byte b = buf[i]; buf[i] = buf[i + 2]; buf[i + 2] = b; } // BGRA -> RGBA
            GCHandle h = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try { OpenVR.Overlay.SetOverlayRaw(handle, h.AddrOfPinnedObject(), (uint)bmp.Width, (uint)bmp.Height, 4); }
            finally { h.Free(); }
        }

        static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            int d = radius * 2;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // #RRGGBB or #AARRGGBB
        static Color ParseColor(string s, Color def)
        {
            try
            {
                s = s.TrimStart('#');
                uint v = uint.Parse(s, NumberStyles.HexNumber);
                if (s.Length == 6) return Color.FromArgb(255, (int)(v >> 16) & 255, (int)(v >> 8) & 255, (int)v & 255);
                if (s.Length == 8) return Color.FromArgb((int)(v >> 24) & 255, (int)(v >> 16) & 255, (int)(v >> 8) & 255, (int)v & 255);
            }
            catch { }
            return def;
        }

        static void Log(string s) { Console.WriteLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s); }

        public void Dispose()
        {
            Disconnect();
            statsTex.Dispose(); dashTex.Dispose(); popupTex.Dispose(); batteryTex.Dispose();
            ClearMediaCaches();
        }
    }
}
