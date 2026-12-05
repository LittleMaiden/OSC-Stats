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
using System.Threading;
using Valve.VR;

namespace OscStats
{
    internal struct SteamVrResolution
    {
        internal int Percent;
        internal bool Automatic;
        internal uint Width, Height;

        internal string Label
        {
            get
            {
                if (Automatic) return Percent != 0 ? "Automatic · " + Percent + "%" :
                    Width == 0 || Height == 0 ? "Automatic" : "Automatic · " + Width + " × " + Height + " per eye";
                return Percent == 0 ? "Unavailable" : Percent + "%";
            }
        }
    }

    internal struct SteamVrRenderSettings
    {
        internal readonly bool Manual;
        internal readonly float Scale;
        internal SteamVrRenderSettings(bool manual, float scale) { Manual = manual; Scale = scale; }
    }

    internal sealed class SleepResolutionOverride
    {
        SteamVrRenderSettings? previous;
        int applied, lastTarget;
        DateTime retryAt;
        internal string Status = "";
        internal void RetryNow() { applied = 0; retryAt = DateTime.MinValue; }

        internal void Update(int target, DateTime now, Func<SteamVrRenderSettings> read, Action<SteamVrRenderSettings> write)
        {
            if (target != lastTarget) { lastTarget = target; retryAt = DateTime.MinValue; }
            if (target == 0 && !previous.HasValue) { Status = ""; return; }
            if (target != 0 && target == applied) return;
            if (now < retryAt) return;
            try
            {
                if (target != 0)
                {
                    if (!previous.HasValue) previous = read();
                    write(new SteamVrRenderSettings(true, target / 100f));
                    applied = target;
                    Status = "Sleep resolution active · " + target + "%";
                }
                else
                {
                    write(previous.Value);
                    previous = null;
                    applied = 0;
                    Status = "";
                }
                retryAt = DateTime.MinValue;
            }
            catch (Exception e)
            {
                applied = 0;
                retryAt = now.AddSeconds(2);
                Status = (target == 0 ? "Resolution restore pending · " : "Sleep resolution pending · ") + e.Message;
            }
        }
    }

    public class VrOverlay : IDisposable
    {
        public const string AppKey = "oscstats.overlay";
        volatile bool connected;
        public bool Connected { get { return connected; } }
        internal Action BeforeDisconnect;
        public bool Visible = true;
        public string Attach = "hmd";

        // Set by keybinds; Program reads and clears them.
        public bool ToggleOverlayPressed, ToggleChatboxPressed, CycleAttachPressed, PauseForChatPressed;

        ulong handle;
        ulong splashHandle, calibrationMessageHandle;
        ulong idleHandle;
        readonly OverlayTexture idleTexture = new OverlayTexture();
        readonly TrackedDevicePose_t[] headPose = new TrackedDevicePose_t[1];
        bool idleVisible;
        internal bool SleepPromptVisible { get { return Connected && idleVisible && shownSleepPrompt; } }
        bool shownSleepPrompt;
        VrcInviteRequest shownInvitePrompt;
        int shownPromptCountdown = -1;
        byte[] shownInviteIcon;
        bool? pressedPromptChoice;
        DateTime splashUntil = DateTime.MinValue, splashStarted = DateTime.MinValue;
        DateTime calibrationMessageUntil = DateTime.MinValue;
        readonly OverlayTexture splashTex = new OverlayTexture(), calibrationMessageTex = new OverlayTexture();
        ulong actionSet, actToggleOverlay, actToggleChatbox, actCycleAttach, actPauseForChat;
        ulong actCalibrationClick, actInstancePlayers, actOpenDesktop, actOpenMenu;
        readonly ulong[] actCustom = new ulong[6];
        ulong actDiscordMute, actDiscordDeafen, actDiscordPtt, actDiscordPresence;
        public volatile bool DiscordMutePressed, DiscordDeafenPressed, DiscordPttDown, DiscordPresencePressed;
        // "Custom toggle N" SteamVR actions that were pressed (N = 1..6); the engine passes them to the window
        public readonly System.Collections.Generic.Queue<int> CustomPressed = new System.Collections.Generic.Queue<int>();
        string baseDir;
        DateTime nextConnectTry = DateTime.MinValue;
        string lastConnectDiagnostic;
        Compositor_FrameTiming[] timings = new Compositor_FrameTiming[128];
        string lastText = null;
        Config cfg;

        public VrOverlay(string baseDir)
        {
            this.baseDir = baseDir;
            keyboard = new VrKeyboardWindow(Dash);
            desktop = new VrDesktop(AppKey);
            desktop.MonitorChanged = name => { lock (Dash.Actions) Dash.Actions.Enqueue("dash:desktop:monitor:" + Uri.EscapeDataString(name)); };
            desktop.WidthChanged = meters => { lock (Dash.Actions) Dash.Actions.Enqueue("dash:desktop:width:" + meters.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)); };
        }

        internal static EVROverlayError CreateFrontFacingOverlay(string key, string name, ref ulong overlay)
        {
            EVROverlayError error = OpenVR.Overlay.CreateOverlay(key, name, ref overlay);
            if (error == EVROverlayError.None) OpenVR.Overlay.SetOverlayFlag(overlay, VROverlayFlags.NoBackside, true);
            return error;
        }

        static int BackgroundAlpha(int opacity)
        {
            return (int)Math.Round(Math.Max(0, Math.Min(100, opacity)) * 255 / 100.0);
        }

        public void ApplyConfig(Config c)
        {
            string oldAccent = cfg == null ? null : cfg.ColAccent, oldBg = cfg == null ? null : cfg.ColBg;
            desktop.Apply(c);
            if (cfg != null && (!cfg.OverlayProfiles[OverlayRenderProfile.Notifications].Equals(c.OverlayProfiles[OverlayRenderProfile.Notifications]) ||
                !cfg.OverlayProfiles[OverlayRenderProfile.NowPlaying].Equals(c.OverlayProfiles[OverlayRenderProfile.NowPlaying])))
                popupTextureDirty = true;
            cfg = c;
            if (Connected)
            {
                ApplyPlacement(); ApplyPopupPlacement(); ApplyMusicPlacement(); ApplyBatteryPlacement(); ApplyTwitchPlacement();
                lastText = null; lastBattery = null; lastTwitchChat = null;
                if (oldAccent != c.ColAccent || oldBg != c.ColBg) UpdateDashboardIcon();
            }
        }

        // Connects only when SteamVR is already running (never starts SteamVR by itself).
        public void TryConnect()
        {
            if (Connected || DateTime.Now < nextConnectTry) return;
            nextConnectTry = DateTime.Now.AddSeconds(5);
            if (!ProcessUtil.IsRunning("vrserver")) { LogConnect("SteamVR: waiting for vrserver."); return; }

            EVRInitError err = EVRInitError.None;
            OpenVR.Init(ref err, EVRApplicationType.VRApplication_Overlay);
            if (err != EVRInitError.None) { LogConnect("SteamVR init failed (overlay application): " + err); return; }

            string actions = RegisteredActions();
            EVRInputError ierr = OpenVR.Input.SetActionManifestPath(actions);
            if (ierr != EVRInputError.None) Log("Keybinds unavailable (action manifest): " + ierr);
            EVRApplicationError aerr = OpenVR.Applications.IdentifyApplication((uint)Process.GetCurrentProcess().Id, AppKey);
            if (aerr != EVRApplicationError.None) Log("SteamVR could not identify the OSC Stats application: " + aerr);
            // "Start with SteamVR" is SteamVR's own setting (Settings > Startup > Choose startup overlay apps);
            // it's only read here, and changed only when the user flips it in OSC Stats.
            autoLaunch = OpenVR.Applications.GetApplicationAutoLaunch(AppKey);
            AutoLaunchKnown = true;

            actionSet = 0;
            if (ierr == EVRInputError.None) ierr = OpenVR.Input.GetActionSetHandle("/actions/oscstats", ref actionSet);
            if (ierr != EVRInputError.None) Log("SteamVR could not load the OSC Stats action set: " + ierr);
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
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/KeyboardGripLeft", ref actKeyboardGripLeft);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/KeyboardGripRight", ref actKeyboardGripRight);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/SpaceReset", ref actSpaceReset);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/CalibrationClick", ref actCalibrationClick);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/InstancePlayers", ref actInstancePlayers);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/OpenDesktop", ref actOpenDesktop);
            OpenVR.Input.GetActionHandle("/actions/oscstats/in/OpenMenu", ref actOpenMenu);

            EVROverlayError oerr = CreateFrontFacingOverlay(AppKey + ".stats", "OSC Stats", ref handle);
            if (oerr != EVROverlayError.None)
            {
                LogConnect("Could not create SteamVR overlay: " + oerr);
                OpenVR.Shutdown();
                return;
            }
            connected = true;
            ShowStartupSplash();
            lastText = null;
            ApplyPlacement();
            if (Visible) OpenVR.Overlay.ShowOverlay(handle);
            // battery overlay: its own panel with its own position (Devices tab)
            oerr = CreateFrontFacingOverlay(AppKey + ".battery", "OSC Stats battery", ref batteryHandle);
            if (oerr != EVROverlayError.None) { batteryHandle = 0; Log("SteamVR battery overlay unavailable: " + oerr); }
            lastBattery = null;
            CreateDashboard();
            lastConnectDiagnostic = null;
            Log("Connected to SteamVR. Dashboard " + (dashMain != 0 ? "ready" : "unavailable") + ", action set " +
                (actionSet != 0 ? "ready" : "unavailable") + ", overlay attached to " + Attach + ".");
        }

        string RegisteredActions()
        {
            string localActions = Path.Combine(baseDir, "actions.json");
            var apps = OpenVR.Applications;
            if (apps.IsApplicationInstalled(AppKey))
            {
                EVRApplicationError error = EVRApplicationError.None;
                var path = new System.Text.StringBuilder(4096);
                apps.GetApplicationPropertyString(AppKey, EVRApplicationProperty.ActionManifestURL_String, path, (uint)path.Capacity, ref error);
                string registered = path.ToString();
                Uri uri;
                if (Uri.TryCreate(registered, UriKind.Absolute, out uri) && uri.IsFile) registered = uri.LocalPath;
                if (error == EVRApplicationError.None && Path.IsPathRooted(registered) && File.Exists(registered))
                {
                    if (string.Equals(Path.GetFileName(registered), "actions.json", StringComparison.OrdinalIgnoreCase) &&
                        File.Exists(Path.Combine(Path.GetDirectoryName(registered), "oscstats.vrmanifest")))
                        try { Program.EnsureSteamVrManifestAdditions(registered); }
                        catch (Exception e) { Log("Could not update registered SteamVR actions: " + e.Message); }
                    return registered;
                }
                if (error == EVRApplicationError.None && Path.IsPathRooted(registered) &&
                    string.Equals(Path.GetFileName(registered), "actions.json", StringComparison.OrdinalIgnoreCase) &&
                    !File.Exists(Path.Combine(Path.GetDirectoryName(registered), "oscstats.vrmanifest")))
                    apps.RemoveApplicationManifest(Path.Combine(Path.GetDirectoryName(registered), "oscstats.vrmanifest"));
                if (apps.IsApplicationInstalled(AppKey)) return localActions;
            }
            string manifest = Path.Combine(baseDir, "oscstats.vrmanifest");
            EVRApplicationError result = apps.AddApplicationManifest(manifest, false);
            if (result != EVRApplicationError.None) Log("Could not register app manifest at " + manifest + ": " + result);
            return localActions;
        }

        void LogConnect(string message)
        {
            if (lastConnectDiagnostic == message) return;
            lastConnectDiagnostic = message;
            Log(message);
        }

        // ---- SteamVR dashboard panel (OSC Stats icon in the dashboard's apps bar)
        ulong dashMain, dashThumb;
        public readonly VrDashboard Dash = new VrDashboard();
        readonly VrKeyboardWindow keyboard;
        const float DashboardWidthMeters = 2.2f;
        readonly VrDesktop desktop;
        enum GamePanel { Default, Hidden, Desktop, Roster, Menu }
        GamePanel gamePanel;
        ulong gameRosterHandle, gameMenuHandle, gameMenuCloseHandle;
        HmdMatrix34_t lastPanelPlacement;
        bool gameMenuCloseHover;
        const int MenuCloseW = 200, MenuCloseH = 72;
        const float MenuCloseWidthMeters = 0.20f;
        internal bool GameRosterVisible { get; private set; }
        internal bool GameMenuVisible { get; private set; }
        internal bool GamePanelVisible { get { return GameRosterVisible || GameMenuVisible; } }
        readonly OverlayTexture gameRosterTexture = new OverlayTexture(), gameMenuTexture = new OverlayTexture(),
            gameMenuCloseTexture = new OverlayTexture();
        ulong desktopTarget;
        bool desktopInDashboard;
        bool dashboardLaserDotHidden;
        internal bool DesktopActive { get { return VrDesktop.Available && Connected && desktopTarget != 0; } }
        bool keyboardContextWasOpen;
        internal bool KeyboardDragging { get { return keyboard.Grabbed; } }
        bool autoLaunch;
        public bool AutoLaunchKnown;
        DateTime nextAutoCheck = DateTime.MinValue;

        void CreateDashboard()
        {
            EVROverlayError e = OpenVR.Overlay.CreateDashboardOverlay(AppKey + ".dashboard", "OSC Stats", ref dashMain, ref dashThumb);
            if (e != EVROverlayError.None) { Log("Dashboard panel unavailable: " + e); dashMain = dashThumb = 0; return; }
            OpenVR.Overlay.SetOverlayWidthInMeters(dashMain, DashboardWidthMeters);
            OpenVR.Overlay.SetOverlayInputMethod(dashMain, VROverlayInputMethod.Mouse);
            OpenVR.Overlay.SetOverlayFlag(dashMain, VROverlayFlags.NoBackside, true);
            OpenVR.Overlay.SetOverlayFlag(dashMain, VROverlayFlags.SendVRDiscreteScrollEvents, true);
            OpenVR.Overlay.SetOverlayFlag(dashMain, VROverlayFlags.ShowTouchPadScrollWheel, true);
            // no SteamVR control bar icons (pop out / pin / more) under the OSC Stats tab: the desktop toolbar sits
            // there. The corner resize handle stays (MinimalControlBar would take it away too).
            OpenVR.Overlay.SetOverlayFlag(dashMain, VROverlayFlags.EnableControlBar, false);
            OpenVR.Overlay.SetOverlayFlag(dashMain, VROverlayFlags.EnableControlBarKeyboard, false);
            OpenVR.Overlay.SetOverlayFlag(dashMain, VROverlayFlags.EnableControlBarClose, false);
            OpenVR.Overlay.SetOverlayFlag(dashMain, VROverlayFlags.MinimalControlBar, false);
            HmdVector2_t scale = new HmdVector2_t(); scale.v0 = VrDashboard.W; scale.v1 = VrDashboard.H;
            OpenVR.Overlay.SetOverlayMouseScale(dashMain, ref scale);
            UpdateDashboardIcon();
            Dash.Dirty = true;
            // Desktop tab > Open on desktop on startup: the tab opens on the desktop rather than the menu
            dashboardLaserDotHidden = false;
            desktop.SettingsView = true;
            if (VrDesktop.Available && (cfg == null || cfg.DesktopOpenOnStartup))
            {
                desktop.SettingsView = false;
                SetDashboardDesktopPointer(true);
            }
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
            if (!Connected) return;
            if (dashMain == 0 && !desktop.GameVisible && !GamePanelVisible) return;
            Dash.SpatialKeyboard = Dash.KeyboardFocused && keyboard.Prepare(AppKey + ".keyboard");
            bool tab = dashMain != 0 && DashboardOpen && desktop.SettingsView;
            // in-game panels first ...
            if (GameRosterVisible)
                using (Bitmap bmp = Dash.RenderInGameRoster(s)) gameRosterTexture.Upload(gameRosterHandle, bmp);
            else if (GameMenuVisible)
                using (Bitmap bmp = Dash.Render(s, s.OverlayProfiles != null && s.OverlayProfiles.Length > OverlayRenderProfile.Menu
                    ? s.OverlayProfiles[OverlayRenderProfile.Menu] : (OverlayRenderProfile?)null))
                    gameMenuTexture.Upload(gameMenuHandle, bmp);
            // ... then the OSC Stats tab in the SteamVR dashboard, always, whatever is open in game. Drawn last so its
            // click areas are the current ones while you use it.
            if (tab)
                using (Bitmap bmp = Dash.Render(s)) dashTex.Upload(dashMain, bmp);
            ulong keyboardTarget = DashboardOpen ? dashMain : GameRosterVisible ? gameRosterHandle : GameMenuVisible ? gameMenuHandle : desktop.GameHandle;
            keyboard.Draw(s, keyboardTarget);
        }

        internal void ShowDesktop()
        {
            if (!VrDesktop.Available) return;
            Dash.BlurText();
            if (!OpenVR.Overlay.IsDashboardVisible())
            {
                // The monitor icon in the in-game menu panel: swap the panel for the floating desktop.
                gamePanel = GamePanel.Desktop;
                Dash.Dirty = true;
                return;
            }
            desktop.SettingsView = false;
            SetDashboardDesktopPointer(true);
            Dash.Dirty = true;
        }

        // Back from the desktop to the OSC Stats menu in the dashboard tab.
        void RestoreDashboardPanel()
        {
            desktop.SettingsView = true;
            if (dashMain == 0) return;
            var scale = new HmdVector2_t { v0 = VrDashboard.W, v1 = VrDashboard.H };
            OpenVR.Overlay.SetOverlayMouseScale(dashMain, ref scale);
            SetDashboardDesktopPointer(false);
            Dash.Dirty = true;
        }

        void SetDashboardDesktopPointer(bool desktopView)
        {
            if (dashMain == 0 || dashboardLaserDotHidden == desktopView) return;
            if (OpenVR.Overlay.SetOverlayFlag(dashMain, VROverlayFlags.HideLaserIntersection, desktopView) == EVROverlayError.None)
                dashboardLaserDotHidden = desktopView;
        }

        internal void ToggleDesktopShortcut()
        {
            if (!VrDesktop.Available) return;
            if (OpenVR.Overlay.IsDashboardVisible())
            {
                if (dashMain == 0) return;
                ShowDesktop();
                OpenVR.Overlay.ShowDashboard(AppKey + ".dashboard");
                return;
            }
            gamePanel = WantsGameDesktop ? GamePanel.Hidden : GamePanel.Desktop;
        }

        bool WantsGameDesktop
        {
            get { return gamePanel == GamePanel.Desktop || (gamePanel == GamePanel.Default && desktop.Pinned); }
        }

        internal void CloseGameRoster()
        {
            if (gamePanel != GamePanel.Roster) return;
            gamePanel = GamePanel.Default;
            SetGameRosterVisible(false);
        }

        // "Instance players" keybind: opens / closes the floating player list, in game and over the SteamVR dashboard alike.
        void ShowInstancePlayers()
        {
            if (gamePanel == GamePanel.Roster) CloseGameRoster();
            else gamePanel = GamePanel.Roster;
        }

        // "Open / close OSC Stats menu" keybind: the menu as a panel in front of you. Works the same in game and
        // with the SteamVR dashboard / desktop view open, so the same press always opens and closes it.
        void ToggleMenu()
        {
            gamePanel = gamePanel == GamePanel.Menu ? GamePanel.Default : GamePanel.Menu;
        }

        internal void CloseGameMenu()
        {
            if (gamePanel != GamePanel.Menu) return;
            gamePanel = GamePanel.Default;
            SetGameMenuVisible(false);
        }

        // A small "Close" tab floating just above the menu panel's top-right corner, facing the same way.
        void ShowMenuCloseButton()
        {
            var overlay = OpenVR.Overlay;
            if (gameMenuCloseHandle == 0)
            {
                if (CreateFrontFacingOverlay(AppKey + ".menuclose", "OSC Stats Menu Close", ref gameMenuCloseHandle) != EVROverlayError.None)
                { gameMenuCloseHandle = 0; return; }
                overlay.SetOverlayWidthInMeters(gameMenuCloseHandle, MenuCloseWidthMeters);
                var closeScale = new HmdVector2_t { v0 = MenuCloseW, v1 = MenuCloseH };
                overlay.SetOverlayMouseScale(gameMenuCloseHandle, ref closeScale);
                SetPanelInput(gameMenuCloseHandle, panelsUseSteamLaser);
            }
            const float panelWidth = 1.65f;
            float panelHeight = panelWidth * VrDashboard.H / VrDashboard.W;
            float buttonHeight = MenuCloseWidthMeters * MenuCloseH / MenuCloseW;
            // offsets in the panel's own frame: right along its x axis, up along its y axis
            float dx = panelWidth / 2 - MenuCloseWidthMeters / 2 - 0.04f;
            float dy = panelHeight / 2 + buttonHeight / 2 + 0.025f;
            HmdMatrix34_t p = lastPanelPlacement;
            p.m3 += p.m0 * dx + p.m1 * dy;
            p.m7 += p.m4 * dx + p.m5 * dy;
            p.m11 += p.m8 * dx + p.m9 * dy;
            overlay.SetOverlayTransformAbsolute(gameMenuCloseHandle, ETrackingUniverseOrigin.TrackingUniverseStanding, ref p);
            gameMenuCloseHover = false;
            DrawMenuCloseButton();
            overlay.ShowOverlay(gameMenuCloseHandle);
        }

        void DrawMenuCloseButton()
        {
            if (gameMenuCloseHandle == 0) return;
            Color accent = Theme.FromHex(cfg == null ? Theme.DefAccent : cfg.ColAccent, Theme.Accent);
            using (var bmp = new Bitmap(MenuCloseW, MenuCloseH, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                using (var shape = RoundedRect(new Rectangle(3, 3, MenuCloseW - 6, MenuCloseH - 6), 22))
                using (var fill = new SolidBrush(gameMenuCloseHover ? accent : Color.FromArgb(235, 24, 28, 38)))
                using (var edge = new Pen(accent, 5))
                using (var font = new Font("Segoe UI Semibold", 26f, GraphicsUnit.Pixel))
                using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);
                    g.FillPath(fill, shape);
                    g.DrawPath(edge, shape);
                    g.DrawString("✕  Close", font, Brushes.White, new RectangleF(0, 0, MenuCloseW, MenuCloseH), center);
                }
                gameMenuCloseTexture.Upload(gameMenuCloseHandle, bmp);
            }
        }

        // ---- the in-game laser (PanelPointer) for the keybind panels; SteamVR's laser takes over with the dashboard open
        PanelPointer pointer;
        ulong pointerTarget;
        bool pointerDown, pointerPressedClose;

        void UpdatePanelPointer()
        {
            if (!GamePanelVisible || panelsUseSteamLaser) { EndPointer(); return; }
            if (pointer == null) pointer = new PanelPointer(AppKey, actCalibrationClick);
            Color accent = Theme.FromHex(cfg == null ? Theme.DefAccent : cfg.ColAccent, Theme.Accent);
            PointerHit hit = pointer.Update(new[] {
                GameMenuVisible ? gameMenuCloseHandle : 0, GameMenuVisible ? gameMenuHandle : 0, GameRosterVisible ? gameRosterHandle : 0 }, accent);
            ulong target = hit.Panel;
            bool down = hit.Down;
            bool onDash = target != 0 && (target == gameMenuHandle || target == gameRosterHandle);
            bool onClose = target != 0 && target == gameMenuCloseHandle;

            // moving off a panel cancels any press or slider drag without clicking
            if (pointerTarget != target && pointerTarget != 0 && (pointerTarget == gameMenuHandle || pointerTarget == gameRosterHandle))
                Dash.MouseLeave();
            if (onDash)
            {
                float x = hit.U * VrDashboard.W, y = (1 - hit.V) * VrDashboard.H;
                Dash.MouseMove(x, y);
                if (down && !pointerDown) Dash.MouseDown(x, y);
                else if (!down && pointerDown && pointerTarget == target) Dash.MouseUp(x, y);
            }
            if (onClose && down && !pointerDown) pointerPressedClose = true;
            bool closeNow = onClose && !down && pointerDown && pointerPressedClose;
            if (!down) pointerPressedClose = false;
            if (onClose != gameMenuCloseHover) { gameMenuCloseHover = onClose; DrawMenuCloseButton(); }
            pointerDown = down;
            pointerTarget = target;
            if (closeNow) CloseGameMenu();
        }

        void EndPointer()
        {
            if (pointer != null) pointer.Hide();
            if (pointerTarget != 0 && (pointerTarget == gameMenuHandle || pointerTarget == gameRosterHandle)) Dash.MouseLeave();
            pointerTarget = 0;
            pointerDown = pointerPressedClose = false;
        }

        void PollMenuCloseEvents()
        {
            if (gameMenuCloseHandle == 0) return;
            VREvent_t ev = new VREvent_t();
            uint size = (uint)Marshal.SizeOf(typeof(VREvent_t));
            bool close = false, hover = gameMenuCloseHover;
            while (OpenVR.Overlay.PollNextOverlayEvent(gameMenuCloseHandle, ref ev, size))
            {
                switch ((EVREventType)ev.eventType)
                {
                    case EVREventType.VREvent_MouseMove: hover = true; break;
                    case EVREventType.VREvent_FocusEnter: hover = true; break;
                    case EVREventType.VREvent_FocusLeave: hover = false; break;
                    case EVREventType.VREvent_MouseButtonUp: close = true; break;
                }
            }
            if (close) { CloseGameMenu(); return; }
            if (hover != gameMenuCloseHover) { gameMenuCloseHover = hover; DrawMenuCloseButton(); }
        }

        void SetGameMenuVisible(bool show)
        {
            if (show == GameMenuVisible) return;
            if (show)
            {
                if (!ShowGamePanel(ref gameMenuHandle, AppKey + ".menu", "OSC Stats Menu", false, true)) return;
                ShowMenuCloseButton();
                Dash.Dirty = true;
            }
            else
            {
                Dash.Dirty = true;   // the OSC Stats dashboard tab draws again now
                if (gameMenuCloseHandle != 0) OpenVR.Overlay.HideOverlay(gameMenuCloseHandle);
                gameMenuCloseTexture.Dispose();
                OpenVR.Overlay.HideOverlay(gameMenuHandle);
                OpenVR.Overlay.ClearOverlayTexture(gameMenuHandle);
                Dash.BlurText();
                Dash.ResetPanelInput();
                gameMenuTexture.Dispose();
            }
            GameMenuVisible = show;
        }

        void SetGameRosterVisible(bool show)
        {
            if (show == GameRosterVisible) return;
            if (show)
            {
                if (!ShowGamePanel(ref gameRosterHandle, AppKey + ".instanceplayers", "OSC Stats Instance Players", false, true)) return;
                Dash.OpenRoster();
            }
            else
            {
                Dash.Dirty = true;   // the OSC Stats dashboard tab draws again now
                OpenVR.Overlay.HideOverlay(gameRosterHandle);
                OpenVR.Overlay.ClearOverlayTexture(gameRosterHandle);
                Dash.BlurText();
                Dash.ResetPanelInput();
                gameRosterTexture.Dispose();
            }
            GameRosterVisible = show;
        }

        bool panelsUseSteamLaser, lastOwnTab;

        void SetPanelInput(ulong panel, bool steamLaser)
        {
            if (panel == 0) return;
            OpenVR.Overlay.SetOverlayInputMethod(panel, steamLaser ? VROverlayInputMethod.Mouse : VROverlayInputMethod.None);
            OpenVR.Overlay.SetOverlayFlag(panel, VROverlayFlags.MakeOverlaysInteractiveIfVisible, steamLaser);
        }

        // ownPointer: OSC Stats points and clicks itself (UpdatePanelPointer) instead of SteamVR's laser.
        // SteamVR's laser needs MakeOverlaysInteractiveIfVisible, which takes input focus from the game while the
        // panel is up, and SteamVR then renders VRChat at reduced resolution.
        bool ShowGamePanel(ref ulong overlayHandle, string key, string title, bool desktopPointer = false, bool ownPointer = false)
        {
            var overlay = OpenVR.Overlay;
            if (overlayHandle == 0)
            {
                if (CreateFrontFacingOverlay(key, title, ref overlayHandle) != EVROverlayError.None) return false;
                overlay.SetOverlayWidthInMeters(overlayHandle, 1.65f);
                bool steamLaser = !ownPointer || panelsUseSteamLaser;
                overlay.SetOverlayInputMethod(overlayHandle, steamLaser ? VROverlayInputMethod.Mouse : VROverlayInputMethod.None);
                overlay.SetOverlayFlag(overlayHandle, VROverlayFlags.MakeOverlaysInteractiveIfVisible, steamLaser);
                overlay.SetOverlayFlag(overlayHandle, VROverlayFlags.SendVRDiscreteScrollEvents, true);
                overlay.SetOverlayFlag(overlayHandle, VROverlayFlags.EnableClickStabilization, true);
                if (desktopPointer) overlay.SetOverlayFlag(overlayHandle, VROverlayFlags.HideLaserIntersection, true);
                var scale = new HmdVector2_t { v0 = VrDashboard.W, v1 = VrDashboard.H };
                overlay.SetOverlayMouseScale(overlayHandle, ref scale);
            }
            var origin = ETrackingUniverseOrigin.TrackingUniverseStanding;
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(origin, 0, headPose);
            if (!headPose[0].bPoseIsValid) return false;
            HmdMatrix34_t pose = headPose[0].mDeviceToAbsoluteTracking;
            double yaw = Math.Atan2(pose.m2, pose.m10);
            var placement = new HmdMatrix34_t { m0 = (float)Math.Cos(yaw), m2 = (float)Math.Sin(yaw), m5 = 1,
                m8 = -(float)Math.Sin(yaw), m10 = (float)Math.Cos(yaw), m7 = pose.m7 - .20f };
            placement.m3 = pose.m3 - 1.65f * placement.m2; placement.m11 = pose.m11 - 1.65f * placement.m10;
            overlay.SetOverlayTransformAbsolute(overlayHandle, origin, ref placement);
            lastPanelPlacement = placement;
            return overlay.ShowOverlay(overlayHandle) == EVROverlayError.None;
        }

        internal void UpdateDesktop(int maxFps, DesktopResourceBudgets budgets)
        {
            if (!Connected || cfg == null) return;
            desktop.SetFrameLimit(budgets.DesktopFps(Math.Min(maxFps, cfg.DesktopRefreshRate)));
            bool dashboardOpen = DashboardOpen;
            bool dashboardVisible = OpenVR.Overlay.IsDashboardVisible();
            // The panels stay up over the SteamVR dashboard, except while the OSC Stats tab itself is showing:
            // it is the same menu, and both at once would fight over the same clicks.
            bool ownTab = DashboardOpen;
            // Switching to / from the OSC Stats tab: redraw, or the tab keeps an old (or empty) picture until a value changes.
            if (ownTab != lastOwnTab) { lastOwnTab = ownTab; Dash.Dirty = true; }
            bool showRoster = gamePanel == GamePanel.Roster && !ownTab;
            bool showMenu = gamePanel == GamePanel.Menu && !ownTab;
            // With the dashboard up the game has no input focus anyway, so the panels can use SteamVR's laser
            // (and its clicks). In game they use OSC Stats' own pointer so VRChat keeps focus and full resolution.
            if (dashboardVisible != panelsUseSteamLaser)
            {
                panelsUseSteamLaser = dashboardVisible;
                SetPanelInput(gameMenuHandle, panelsUseSteamLaser);
                SetPanelInput(gameRosterHandle, panelsUseSteamLaser);
                SetPanelInput(gameMenuCloseHandle, panelsUseSteamLaser);
            }
            if (!showRoster) SetGameRosterVisible(false);
            if (!showMenu) SetGameMenuVisible(false);
            bool game = VrDesktop.Available && !dashboardVisible && WantsGameDesktop;
            if (game && !desktop.GameVisible)
            {
                if (desktop.ShowInGame()) Dash.Dirty = true;
            }
            else if (!game && desktop.GameVisible) desktop.HideInGame();
            if (showRoster) SetGameRosterVisible(true);
            if (GameRosterVisible) PollPanelEvents(gameRosterHandle);
            if (showMenu) SetGameMenuVisible(true);
            if (GameMenuVisible) { PollPanelEvents(gameMenuHandle); PollMenuCloseEvents(); }
            bool active = VrDesktop.Available && desktop.WantsFrame(dashboardOpen);
            if (!active)
            {
                // the tab went back to the menu: its mouse size and laser dot are the menu's again
                if (desktopTarget != 0 && desktopTarget == dashMain && desktop.SettingsView) RestoreDashboardPanel();
                desktopTarget = 0;
                desktop.CloseKeyboard(Dash);
                desktop.StopCapture();
                return;
            }
            if (desktop.GameVisible)
            {
                var ev = new VREvent_t();
                uint size = (uint)Marshal.SizeOf(typeof(VREvent_t));
                while (OpenVR.Overlay.PollNextOverlayEvent(desktop.GameHandle, ref ev, size))
                    DesktopEvent(ev, false);
            }
            desktop.SyncKeyboard(Dash);
            desktopTarget = dashboardOpen ? dashMain : desktop.GameHandle;
            desktopInDashboard = dashboardOpen;
            TickDesktop();
        }

        void TickDesktop()
        {
            if (desktopTarget == 0) return;
            bool hadKeyboard = Dash.KeyboardFocused;
            VrDesktop.Command command = desktop.Tick(desktopTarget, desktopInDashboard, DashboardWidthMeters, Dash);
            if (command == VrDesktop.Command.Menu)
            {
                // stop the desktop on the tab right away, so nothing draws over the menu or moves its cursor
                desktopTarget = 0;
                desktop.CloseKeyboard(Dash);
                desktop.StopCapture();
                RestoreDashboardPanel();
            }
            else if (command == VrDesktop.Command.Hide) gamePanel = GamePanel.Hidden;
            else if (command == VrDesktop.Command.Pin) gamePanel = GamePanel.Default;
            if (hadKeyboard != Dash.KeyboardFocused) Dash.Dirty = true;
        }

        // Between engine passes: keeps the desktop (and its cursor) moving at the desktop frame rate for ~12 ms.
        internal void PaceDesktop(int maxFps)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalMilliseconds < 12)
            {
                double wait = Math.Min(desktop.MillisecondsUntilFrame(), 12 - clock.Elapsed.TotalMilliseconds);
                if (cfg.DesktopRenderBoost && wait < 1)
                {
                    if (wait > 0)
                    {
                        Thread.SpinWait(64);
                        continue;
                    }
                }
                else Thread.Sleep(Math.Max(1, (int)(cfg.DesktopRenderBoost ? Math.Floor(wait) : Math.Ceiling(wait))));
                if (clock.Elapsed.TotalMilliseconds >= 12 || desktopTarget == 0) break;
                TickDesktop();
            }
        }

        void DesktopEvent(VREvent_t ev, bool dashboard)
        {
            bool hadKeyboard = Dash.KeyboardFocused;
            desktop.Event(ev, Dash);
            if (hadKeyboard != Dash.KeyboardFocused) Dash.Dirty = true;
        }

        public bool AutoLaunch { get { return autoLaunch; } }

        internal bool TryHeadPose(out HmdMatrix34_t pose)
        {
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseRawAndUncalibrated, 0, headPose);
            pose = headPose[0].mDeviceToAbsoluteTracking;
            return headPose[0].bPoseIsValid && headPose[0].eTrackingResult == ETrackingResult.Running_OK;
        }

        static bool? VrcPromptChoice(float x, float y)
        {
            float top = 180 - y;
            if (top < 95 || top > 155) return null;
            if (x >= 30 && x <= 305) return true;
            if (x >= 335 && x <= 610) return false;
            return null;
        }

        internal static Bitmap RenderVrcPrompt(VrcInviteRequest invite, byte[] iconBytes, int seconds, bool preview = false)
        {
            var bitmap = new Bitmap(640, 180, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bitmap))
            using (var title = new Font("Segoe UI Semibold", 32f, GraphicsUnit.Pixel))
            using (var detail = new Font("Segoe UI", 20f, GraphicsUnit.Pixel))
            using (var label = new Font("Segoe UI Semibold", 23f, GraphicsUnit.Pixel))
            using (var soft = new SolidBrush(DecisionColors.SecondaryText))
            using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                PaintPopupBackground(g, new Rectangle(3, 3, 634, 174), DecisionColors.Accent);

                var incoming = invite as VrcInviteNotification;
                if (invite == null)
                {
                    g.DrawString("Are you sleeping?", title, Brushes.White, new RectangleF(24, 16, 592, 43), center);
                    g.DrawString(preview ? "Test prompt · Choose either button to continue." : "Sleep Mode starts after 15 seconds without an answer.", detail, soft, new RectangleF(24, 58, 592, 26), center);
                }
                else
                {
                    var avatar = new Rectangle(30, 16, 62, 62);
                    using (var clip = RoundedRect(avatar, 16))
                    using (var icon = invite.RenderIcon(iconBytes))
                    {
                        g.SetClip(clip);
                        g.DrawImage(icon, avatar);
                        g.ResetClip();
                    }
                    using (var name = new StringFormat { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter })
                        g.DrawString(invite.DisplayName, title, Brushes.White, new RectangleF(109, 13, 500, 43), name);
                    string description = incoming == null ? "Wants to join your instance" : "Invited you to " + incoming.WorldName;
                    using (var line = new StringFormat { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter })
                        g.DrawString(description + " · " + seconds + " s", detail, soft, new RectangleF(112, 57, 496, 30), line);
                }

                var yes = new Rectangle(30, 95, 275, 60);
                var no = new Rectangle(335, 95, 275, 60);
                using (var positive = RoundedRect(yes, 14))
                using (var negative = RoundedRect(no, 14))
                using (var accent = new SolidBrush(DecisionColors.Accent))
                using (var neutral = new SolidBrush(DecisionColors.Button))
                using (var border = new Pen(DecisionColors.Border, 2))
                {
                    g.FillPath(accent, positive);
                    g.FillPath(neutral, negative);
                    g.DrawPath(border, negative);
                }
                g.DrawString(invite == null ? "Yes" : incoming == null ? "Accept" : "Open in VRChat", label, Brushes.White, yes, center);
                g.DrawString(invite == null ? "No" : incoming == null ? "Deny" : "Decline", label, Brushes.White, no, center);
            }
            return bitmap;
        }

        internal bool? UpdateVrcPrompt(bool showSleep, VrcInviteRequest invite, bool preview = false)
        {
            if (!Connected) return null;
            var overlay = OpenVR.Overlay;
            int seconds = invite == null ? 0 : Math.Max(0, (int)Math.Ceiling((invite.Expires - DateTime.UtcNow).TotalSeconds));
            if (!showSleep && (invite == null || seconds == 0))
            {
                if (idleVisible) overlay.HideOverlay(idleHandle);
                idleVisible = false;
                shownSleepPrompt = false;
                shownInvitePrompt = null;
                shownInviteIcon = null;
                shownPromptCountdown = -1;
                pressedPromptChoice = null;
                return null;
            }
            if (idleHandle == 0)
            {
                if (CreateFrontFacingOverlay(AppKey + ".idle", "OSC Stats prompt", ref idleHandle) != EVROverlayError.None) return null;
                overlay.SetOverlayInputMethod(idleHandle, VROverlayInputMethod.Mouse);
                overlay.SetOverlayFlag(idleHandle, VROverlayFlags.VisibleInDashboard, true);
                overlay.SetOverlayFlag(idleHandle, VROverlayFlags.MakeOverlaysInteractiveIfVisible, true);
                overlay.SetOverlayFlag(idleHandle, VROverlayFlags.EnableClickStabilization, true);
                overlay.SetOverlaySortOrder(idleHandle, 100);
                var scale = new HmdVector2_t { v0 = 640, v1 = 180 };
                overlay.SetOverlayMouseScale(idleHandle, ref scale);
                overlay.SetOverlayWidthInMeters(idleHandle, .62f);
            }

            bool newPrompt = !idleVisible || shownSleepPrompt != showSleep || shownInvitePrompt != invite;
            var ev = new VREvent_t();
            uint size = (uint)Marshal.SizeOf(typeof(VREvent_t));
            if (newPrompt)
            {
                pressedPromptChoice = null;
                var transform = new HmdMatrix34_t { m0 = 1, m5 = 1, m10 = 1, m11 = -1.05f };
                overlay.SetOverlayTransformTrackedDeviceRelative(idleHandle, OpenVR.k_unTrackedDeviceIndex_Hmd, ref transform);
                while (overlay.PollNextOverlayEvent(idleHandle, ref ev, size)) { }
            }
            byte[] icon = invite == null ? null : invite.Icon;
            if (newPrompt || shownInviteIcon != icon || shownPromptCountdown != seconds)
            {
                shownSleepPrompt = showSleep;
                shownInvitePrompt = invite;
                shownInviteIcon = icon;
                shownPromptCountdown = seconds;
                using (var bitmap = RenderVrcPrompt(invite, icon, seconds, preview)) idleTexture.Upload(idleHandle, bitmap);
            }
            if (!idleVisible)
            {
                idleVisible = overlay.ShowOverlay(idleHandle) == EVROverlayError.None;
                if (!idleVisible) return null;
            }
            while (overlay.PollNextOverlayEvent(idleHandle, ref ev, size))
            {
                var type = (EVREventType)ev.eventType;
                if (type == EVREventType.VREvent_FocusLeave) { pressedPromptChoice = null; continue; }
                if (type != EVREventType.VREvent_MouseButtonDown && type != EVREventType.VREvent_MouseButtonUp) continue;
                if (ev.data.mouse.button != (uint)EVRMouseButton.Left) continue;
                bool? choice = VrcPromptChoice(ev.data.mouse.x, ev.data.mouse.y);
                if (type == EVREventType.VREvent_MouseButtonDown) pressedPromptChoice = choice;
                else
                {
                    bool matched = choice.HasValue && choice == pressedPromptChoice;
                    pressedPromptChoice = null;
                    if (matched) return choice;
                }
            }
            return null;
        }

        public void ShowCalibrationMessage(string message)
        {
            if (!Connected || string.IsNullOrEmpty(message)) return;
            if (calibrationMessageHandle == 0)
            {
                if (CreateFrontFacingOverlay(AppKey + ".calibration", "OSC Stats calibration", ref calibrationMessageHandle) != EVROverlayError.None)
                { calibrationMessageHandle = 0; return; }
            }

            OverlayRenderProfile rendering = cfg == null ? new OverlayRenderProfile(100, 0) : cfg.OverlayProfiles[OverlayRenderProfile.Calibration];
            using (Bitmap bmp = RenderCalibrationMessage(message, rendering.Resolution, rendering.Samples))
                calibrationMessageTex.Upload(calibrationMessageHandle, bmp);

            HmdMatrix34_t transform = new HmdMatrix34_t
            {
                m0 = 1, m5 = 1, m10 = 1,
                m3 = 0, m7 = -0.10f, m11 = -1.25f
            };
            OpenVR.Overlay.SetOverlayTransformTrackedDeviceRelative(calibrationMessageHandle, OpenVR.k_unTrackedDeviceIndex_Hmd, ref transform);
            OpenVR.Overlay.SetOverlayWidthInMeters(calibrationMessageHandle, 0.86f);
            OpenVR.Overlay.SetOverlayAlpha(calibrationMessageHandle, 1f);
            OpenVR.Overlay.ShowOverlay(calibrationMessageHandle);
            calibrationMessageUntil = DateTime.Now.AddSeconds(4);
        }

        internal static Bitmap RenderCalibrationMessage(string message, int resolution, int samples)
        {
            return OverlayTexture.RenderRaster(784, 144, resolution, samples, g =>
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                using (var panel = Theme.Round(new RectangleF(3, 3, 778, 138), 18))
                using (var fill = new SolidBrush(Color.FromArgb(224, 16, 21, 32)))
                using (var border = new Pen(Color.FromArgb(111, 220, 250), 3))
                using (var font = new Font("Segoe UI", 36, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
                    Trimming = StringTrimming.EllipsisWord })
                {
                    g.FillPath(fill, panel);
                    g.DrawPath(border, panel);
                    g.DrawString(message, font, Brushes.White, new RectangleF(22, 8, 740, 128), format);
                }
            });
        }

        void ShowStartupSplash()
        {
            if (splashHandle != 0)
            {
                try { OpenVR.Overlay.DestroyOverlay(splashHandle); } catch { }
                splashHandle = 0;
            }
            if (CreateFrontFacingOverlay(AppKey + ".startup", "OSC Stats", ref splashHandle) != EVROverlayError.None)
            { splashHandle = 0; return; }

            Color accent = Theme.FromHex(cfg == null ? Theme.DefAccent : cfg.ColAccent, Theme.Accent);
            Color background = Theme.FromHex(cfg == null ? Theme.DefBg : cfg.ColBg, Theme.Bg);
            using (Bitmap bmp = VrDashboard.Thumbnail(accent, background))
            {
                splashTex.Upload(splashHandle, bmp);
            }

            HmdMatrix34_t transform = new HmdMatrix34_t
            {
                m0 = 1, m5 = 1, m10 = 1,
                m3 = 0, m7 = 0, m11 = -1.1f
            };
            OpenVR.Overlay.SetOverlayTransformTrackedDeviceRelative(splashHandle, OpenVR.k_unTrackedDeviceIndex_Hmd, ref transform);
            OpenVR.Overlay.SetOverlayWidthInMeters(splashHandle, 0.21f);
            OpenVR.Overlay.SetOverlayAlpha(splashHandle, 0f);
            OpenVR.Overlay.ShowOverlay(splashHandle);
            splashStarted = DateTime.Now;
            splashUntil = splashStarted.AddSeconds(3);
        }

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
            if (DashboardOpen || !GamePanelVisible) PollPanelEvents(dashMain);
        }

        void PollPanelEvents(ulong panel)
        {
            VREvent_t ev = new VREvent_t();
            uint size = (uint)Marshal.SizeOf(typeof(VREvent_t));
            while (OpenVR.Overlay.PollNextOverlayEvent(panel, ref ev, size))
            {
                // SteamVR's mouse origin is bottom-left; the panel's is top-left
                if (panel == dashMain && !desktop.SettingsView)
                {
                    DesktopEvent(ev, true);
                    continue;
                }
                float x = ev.data.mouse.x, y = VrDashboard.H - ev.data.mouse.y;
                switch ((EVREventType)ev.eventType)
                {
                    case EVREventType.VREvent_MouseMove: Dash.MouseMove(x, y); break;
                    case EVREventType.VREvent_MouseButtonDown: Dash.MouseDown(x, y); break;
                    case EVREventType.VREvent_MouseButtonUp: Dash.MouseUp(x, y); break;
                    case EVREventType.VREvent_ScrollDiscrete: Dash.MouseScroll(ev.data.scroll.ydelta, false); break;
                    case EVREventType.VREvent_ScrollSmooth: Dash.MouseScroll(ev.data.scroll.ydelta, true); break;
                    case EVREventType.VREvent_FocusLeave: Dash.MouseLeave(); break;
                    case EVREventType.VREvent_OverlayShown: Dash.Dirty = true; break;
                    case EVREventType.VREvent_OverlayHidden: Dash.BlurText(); break;
                }
            }
        }

        void Disconnect(bool quitting = false)
        {
            if (!Connected) return;
            Dash.BlurText();
            desktop.CloseKeyboard(Dash);
            desktop.DestroyOverlays();
            desktop.SettingsView = true;
            try { keyboard.Dispose(); } catch { }
            if (BeforeDisconnect != null) BeforeDisconnect();
            if (quitting) OpenVR.System.AcknowledgeQuit_Exiting();
            try { OpenVR.Overlay.DestroyOverlay(handle); } catch { }
            try { if (dashMain != 0) OpenVR.Overlay.DestroyOverlay(dashMain); } catch { }
            try { if (dashThumb != 0) OpenVR.Overlay.DestroyOverlay(dashThumb); } catch { }
            try { if (batteryHandle != 0) OpenVR.Overlay.DestroyOverlay(batteryHandle); } catch { }
            try { if (twitchHandle != 0) OpenVR.Overlay.DestroyOverlay(twitchHandle); } catch { }
            try { if (popupHandle != 0) OpenVR.Overlay.DestroyOverlay(popupHandle); } catch { }
            try { if (musicHandle != 0) OpenVR.Overlay.DestroyOverlay(musicHandle); } catch { }
            musicHandle = 0; musicUntil = DateTime.MinValue; musicTex.Dispose();
            try { if (splashHandle != 0) OpenVR.Overlay.DestroyOverlay(splashHandle); } catch { }
            try { if (calibrationMessageHandle != 0) OpenVR.Overlay.DestroyOverlay(calibrationMessageHandle); } catch { }
            try { if (idleHandle != 0) OpenVR.Overlay.DestroyOverlay(idleHandle); } catch { }
            try { if (gameRosterHandle != 0) OpenVR.Overlay.DestroyOverlay(gameRosterHandle); } catch { }
            try { if (gameMenuHandle != 0) OpenVR.Overlay.DestroyOverlay(gameMenuHandle); } catch { }
            try { if (gameMenuCloseHandle != 0) OpenVR.Overlay.DestroyOverlay(gameMenuCloseHandle); } catch { }
            if (pointer != null) { pointer.Dispose(); pointer = null; }
            try { OpenVR.Shutdown(); } catch { }
            connected = false;
            keyboardContextWasOpen = false;
            desktopTarget = 0;
            dashboardLaserDotHidden = false;
            gameRosterHandle = 0; GameRosterVisible = false; gamePanel = GamePanel.Default;
            gameRosterTexture.Dispose();
            gameMenuHandle = 0; GameMenuVisible = false; gameMenuTexture.Dispose();
            gameMenuCloseHandle = 0; gameMenuCloseTexture.Dispose();
            pointerTarget = 0; pointerDown = pointerPressedClose = false;
            idleHandle = 0; idleVisible = false;
            shownSleepPrompt = false; shownInvitePrompt = null; shownInviteIcon = null; pressedPromptChoice = null; shownPromptCountdown = -1;
            handle = dashMain = dashThumb = popupHandle = batteryHandle = splashHandle = calibrationMessageHandle = 0;
            twitchHandle = 0; twitchVisible = false; lastTwitchChat = null;
            popupUntil = DateTime.MinValue;
            current = null;
            FreePopup(shown); shown = null;
            AutoLaunchKnown = false;
            ClearSpaceDrag();
            Interlocked.Exchange(ref resetSpaceRequested, 0);
            Log(quitting ? "SteamVR requested shutdown; waiting for it to come back." : "Disconnected from SteamVR.");
        }

        // Call often (~20x/sec): handles SteamVR events and keybinds.
        public void Poll()
        {
            if (!Connected) return;
            if (calibrationMessageHandle != 0)
            {
                DateTime now = DateTime.Now;
                if (now >= calibrationMessageUntil)
                {
                    try { OpenVR.Overlay.HideOverlay(calibrationMessageHandle); } catch { }
                    calibrationMessageUntil = DateTime.MinValue;
                    try { OpenVR.Overlay.DestroyOverlay(calibrationMessageHandle); } catch { }
                    calibrationMessageHandle = 0;
                }
                else
                {
                    double alpha = (calibrationMessageUntil - now).TotalSeconds / 0.45;
                    try { OpenVR.Overlay.SetOverlayAlpha(calibrationMessageHandle, (float)Math.Max(0.0, Math.Min(1.0, alpha))); } catch { }
                }
            }
            if (splashHandle != 0)
            {
                DateTime now = DateTime.Now;
                if (now >= splashUntil)
                {
                    try { OpenVR.Overlay.HideOverlay(splashHandle); } catch { }
                    splashUntil = splashStarted = DateTime.MinValue;
                    try { OpenVR.Overlay.DestroyOverlay(splashHandle); } catch { }
                    splashHandle = 0;
                }
                else
                {
                    double elapsed = (now - splashStarted).TotalSeconds;
                    double alpha = elapsed < 0.45 ? elapsed / 0.45 : elapsed > 2.55 ? (3.0 - elapsed) / 0.45 : 1.0;
                    try { OpenVR.Overlay.SetOverlayAlpha(splashHandle, (float)Math.Max(0.0, Math.Min(1.0, alpha))); } catch { }
                }
            }
            VREvent_t ev = new VREvent_t();
            uint size = (uint)Marshal.SizeOf(typeof(VREvent_t));
            while (OpenVR.System.PollNextEvent(ref ev, size))
            {
                if (ev.eventType == (uint)EVREventType.VREvent_Quit)
                {
                    Disconnect(true);
                    return;
                }
                if (ev.eventType == (uint)EVREventType.VREvent_TrackedDeviceActivated) { ApplyPlacement(); ApplyBatteryPlacement(); lastBattery = null; }
                if (ev.eventType == (uint)EVREventType.VREvent_TrackedDeviceActivated ||
                    ev.eventType == (uint)EVREventType.VREvent_TrackedDeviceDeactivated ||
                    ev.eventType == (uint)EVREventType.VREvent_TrackedDeviceRoleChanged)
                {
                    ApplyTwitchPlacement();
                    lastTwitchChat = null;
                }
                switch ((EVREventType)ev.eventType)
                {
                    case EVREventType.VREvent_DashboardDeactivated: Dash.BlurText(); break;
                    case EVREventType.VREvent_ChaperoneUniverseHasChanged:
                    case EVREventType.VREvent_ChaperoneRoomSetupStarting:
                    case EVREventType.VREvent_ChaperoneRoomSetupCommitted:
                    case EVREventType.VREvent_SeatedZeroPoseReset:
                    case EVREventType.VREvent_StandingZeroPoseReset:
                        LastPlayspaceEvent = ((EVREventType)ev.eventType).ToString();
                        if (ev.eventType == (uint)EVREventType.VREvent_ChaperoneRoomSetupStarting ||
                            ev.eventType == (uint)EVREventType.VREvent_ChaperoneRoomSetupCommitted)
                            Interlocked.Exchange(ref roomSetupChanged, 1);
                        // zero pose resets also come from OSC Stats' own drag preview; the playspace thread tells them apart
                        else if (ev.eventType == (uint)EVREventType.VREvent_ChaperoneUniverseHasChanged)
                            Interlocked.Exchange(ref universeChanged, 1);
                        PlayspaceRevision++;
                        ClearSpaceDrag();
                        break;
                }
            }
            PollDashboard();
            bool keyboardContext = DashboardOpen || desktop.GameVisible || GamePanelVisible;
            if (!keyboardContext && keyboardContextWasOpen) desktop.CloseKeyboard(Dash);
            keyboardContextWasOpen = keyboardContext;

            CalibrationTriggerDevice = OpenVR.k_unTrackedDeviceIndexInvalid;
            if (actionSet == 0) { keyboard.Poll(keyboardContext); ClearSpaceDrag(); return; }
            VRActiveActionSet_t[] sets = new VRActiveActionSet_t[1];
            sets[0].ulActionSet = actionSet;
            if (OpenVR.Input.UpdateActionState(sets, (uint)Marshal.SizeOf(typeof(VRActiveActionSet_t))) != EVRInputError.None)
            {
                keyboard.Poll(keyboardContext);
                ClearSpaceDrag();
                return;
            }
            keyboard.Poll(keyboardContext, IsDown(actKeyboardGripLeft), IsDown(actKeyboardGripRight));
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
            LogKeybindActive(actInstancePlayers, ref instanceKeyActive, "Instance players");
            LogKeybindActive(actOpenMenu, ref menuKeyActive, "OSC Stats menu");
            if (Pressed(actInstancePlayers)) { Engine.Log("Keybind: instance players (panel " + gamePanel + ")"); ShowInstancePlayers(); }
            if (Pressed(actOpenDesktop)) ToggleDesktopShortcut();
            if (Pressed(actOpenMenu)) { Engine.Log("Keybind: OSC Stats menu (panel " + gamePanel + ")"); ToggleMenu(); }
            try { UpdatePanelPointer(); } catch (Exception e) { Engine.Log("Panel pointer: " + e.Message); EndPointer(); }
            // Drag stays active while the bound button is held.
            bool resetSpace = Pressed(actSpaceReset);
            bool releaseDrag = Interlocked.Exchange(ref releaseSpaceDrag, 0) != 0;
            if (resetSpace || releaseDrag || keyboard.Grabbed || cfg == null || !cfg.DragEnabled)
                ClearSpaceDrag();
            else
            {
                DragLeftHeld = ReadSpaceDragButton(actDragLeft, leftDrag);
                DragRightHeld = ReadSpaceDragButton(actDragRight, rightDrag);
            }
            if (resetSpace) Interlocked.Exchange(ref resetSpaceRequested, 1);
            ReadCalibrationTrigger();
        }

        internal uint CalibrationTriggerDevice = OpenVR.k_unTrackedDeviceIndexInvalid;

        void ReadCalibrationTrigger()
        {
            InputDigitalActionData_t trigger = new InputDigitalActionData_t();
            if (actCalibrationClick == 0 || OpenVR.Input.GetDigitalActionData(actCalibrationClick, ref trigger,
                (uint)Marshal.SizeOf(typeof(InputDigitalActionData_t)), OpenVR.k_ulInvalidInputValueHandle) != EVRInputError.None ||
                !trigger.bActive || !trigger.bState) return;
            if (trigger.bChanged) CalibrationClickPressed = true;
            InputOriginInfo_t origin = new InputOriginInfo_t();
            if (OpenVR.Input.GetOriginTrackedDeviceInfo(trigger.activeOrigin, ref origin,
                (uint)Marshal.SizeOf(typeof(InputOriginInfo_t))) == EVRInputError.None)
                CalibrationTriggerDevice = origin.trackedDeviceIndex;
        }

        ulong actDragLeft, actDragRight, actSpaceReset;
        ulong actKeyboardGripLeft, actKeyboardGripRight;
        public volatile bool DragLeftHeld, DragRightHeld, CalibrationClickPressed;
        public volatile int PlayspaceRevision;
        int releaseSpaceDrag, resetSpaceRequested;
        readonly SpaceDragButton leftDrag = new SpaceDragButton(), rightDrag = new SpaceDragButton();

        public void ReleaseSpaceDrag() { Interlocked.Exchange(ref releaseSpaceDrag, 1); }
        public bool ConsumeSpaceReset() { return Interlocked.Exchange(ref resetSpaceRequested, 0) != 0; }
        int roomSetupChanged, universeChanged;
        public volatile string LastPlayspaceEvent = "";
        public bool ConsumeUniverseChanged() { return Interlocked.Exchange(ref universeChanged, 0) != 0; }
        // a new Room Setup started or was saved: the drag starts over from the real space
        public bool ConsumeRoomSetupChanged() { return Interlocked.Exchange(ref roomSetupChanged, 0) != 0; }

        void ClearSpaceDrag()
        {
            DragLeftHeld = DragRightHeld = false;
            leftDrag.Reset();
            rightDrag.Reset();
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

        ulong twitchHandle;
        bool twitchVisible;
        TwitchChatState lastTwitchChat;
        DateTime nextTwitchDraw;
        readonly OverlayTexture twitchTexture = new OverlayTexture();

        public void UpdateTwitchChat(TwitchChatState chat)
        {
            if (!Connected || cfg == null) return;
            if (!cfg.TwitchOverlay || chat.Login.Length == 0 || chat.Channel.Length == 0)
            {
                if (twitchVisible) { OpenVR.Overlay.HideOverlay(twitchHandle); twitchVisible = false; }
                return;
            }
            if (twitchHandle == 0)
            {
                if (CreateFrontFacingOverlay(AppKey + ".twitchchat", "OSC Stats Twitch Chat", ref twitchHandle) != EVROverlayError.None)
                { twitchHandle = 0; return; }
                ApplyTwitchPlacement();
            }
            DateTime now = DateTime.UtcNow;
            if (twitchVisible && (ReferenceEquals(chat, lastTwitchChat) || now < nextTwitchDraw)) return;
            string attach = TwitchAttachment();
            using (Bitmap bmp = RenderTwitchPanel(cfg, chat, TwitchPlacement(attach).Width)) twitchTexture.Upload(twitchHandle, bmp);
            lastTwitchChat = chat;
            nextTwitchDraw = now.AddMilliseconds(125);
            if (!twitchVisible)
            {
                ApplyTwitchPlacement();
                OpenVR.Overlay.ShowOverlay(twitchHandle);
                twitchVisible = true;
            }
        }

        void ApplyTwitchPlacement()
        {
            if (!Connected || twitchHandle == 0 || cfg == null) return;
            string attach = TwitchAttachment();
            PlaceOverlay(twitchHandle, attach, TwitchPlacement(attach));
        }

        string TwitchAttachment()
        {
            string attach = cfg.TwitchAttach;
            if (attach != "hmd" && OpenVR.System.GetTrackedDeviceIndexForControllerRole(
                attach == "leftHand" ? ETrackedControllerRole.LeftHand : ETrackedControllerRole.RightHand) == OpenVR.k_unTrackedDeviceIndexInvalid)
                return "hmd";
            return attach;
        }

        Config.Placement TwitchPlacement(string attach)
        {
            Config.Placement placement;
            return cfg.TwitchPlacements.TryGetValue(attach, out placement) ? placement : Config.DefaultTwitchPlacement(attach);
        }

        internal static Bitmap RenderTwitchChat(Config config, TwitchChatState chat)
        {
            return RenderTwitchPanel(config, chat, config.TwitchPlacement.Width);
        }

        static Bitmap RenderTwitchPanel(Config config, TwitchChatState chat, float widthMeters)
        {
            const int pad = 16, titleHeight = 52;
            double aspect = config.TwitchHeight / Math.Max(0.03, widthMeters);
            int width = Math.Min(880, (int)Math.Round(2400 / aspect));
            int height = Math.Max(1, (int)Math.Round(width * aspect));
            int size = Math.Max(16, Math.Min(44, config.TwitchFontSize));
            int rowHeight = Math.Min(size * 3, Math.Max(1, height - titleHeight - 6));
            int count = Math.Min(Math.Max(1, (height - titleHeight - 6) / rowHeight), chat.Lines.Length), first = chat.Lines.Length - count;
            int alpha = BackgroundAlpha(config.TwitchBackgroundOpacity);
            Color background = Color.FromArgb(alpha, TwitchChatPaint.Panel);
            Color foreground = Color.White;
            Color accent = Theme.FromHex(config.ColAccent, foreground);
            string fontName = string.IsNullOrWhiteSpace(config.TwitchFontName) ? "Segoe UI" : config.TwitchFontName;
            OverlayRenderProfile rendering = config.OverlayProfiles[OverlayRenderProfile.TwitchChat];
            return OverlayTexture.RenderRaster(width, height, rendering.Resolution, rendering.Samples, graphics =>
            {
                using (var textFont = new Font(fontName, size, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var titleFont = new Font(fontName, 29, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var panel = Theme.Round(new RectangleF(0, 0, width, height), 18))
                using (var fill = new SolidBrush(background))
                using (var text = new SolidBrush(foreground))
                using (var title = new SolidBrush(accent))
                using (var wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
                {
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    graphics.FillPath(fill, panel);
                    graphics.DrawString("Chat", titleFont, title, pad, 12);
                    if (count == 0) graphics.DrawString(chat.Status, textFont, text, new RectangleF(pad, titleHeight, width - 2 * pad, rowHeight), wrap);
                    for (int i = 0; i < count; i++)
                        TwitchChatPaint.DrawRow(graphics, new RectangleF(pad, titleHeight + i * rowHeight, width - 2 * pad, rowHeight),
                            chat.Entries[first + i], textFont, alpha / 2);
                }
            });
        }

        // a held button (push-to-talk): true while it's down
        bool? instanceKeyActive, menuKeyActive;

        // Logs when SteamVR stops / starts delivering a keybind to OSC Stats (e.g. while it holds input for an overlay).
        void LogKeybindActive(ulong action, ref bool? last, string name)
        {
            if (action == 0) return;
            InputDigitalActionData_t d = new InputDigitalActionData_t();
            bool active = OpenVR.Input.GetDigitalActionData(action, ref d, (uint)Marshal.SizeOf(typeof(InputDigitalActionData_t)),
                OpenVR.k_ulInvalidInputValueHandle) == EVRInputError.None && d.bActive;
            if (last.HasValue && last.Value != active)
                Engine.Log("Keybind \"" + name + "\" " + (active ? "available again" : "not delivered by SteamVR (unbound or input held)") +
                    " · panel " + gamePanel);
            last = active;
        }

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

        bool ReadSpaceDragButton(ulong action, SpaceDragButton button)
        {
            InputDigitalActionData_t data = new InputDigitalActionData_t();
            bool active = action != 0 && OpenVR.Input.GetDigitalActionData(action, ref data,
                (uint)Marshal.SizeOf(typeof(InputDigitalActionData_t)), OpenVR.k_ulInvalidInputValueHandle) == EVRInputError.None && data.bActive;
            return button.Update(active, data.bState);
        }

        sealed class SpaceDragButton
        {
            bool waitForRelease;

            public bool Update(bool active, bool pressed)
            {
                if (!active)
                {
                    Reset();
                    return false;
                }
                if (!pressed) waitForRelease = false;
                return pressed && !waitForRelease;
            }

            public void Reset() { waitForRelease = true; }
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
        internal static HmdMatrix34_t Transform(Config.Placement p)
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
        internal SteamVrRenderSettings ReadRenderSettings()
        {
            if (!Connected) throw new InvalidOperationException("SteamVR is disconnected.");
            var settings = OpenVR.Settings;
            if (settings == null) throw new InvalidOperationException("SteamVR settings are unavailable.");
            EVRSettingsError error = EVRSettingsError.None;
            bool manual = settings.GetBool(OpenVR.k_pch_SteamVR_Section, OpenVR.k_pch_SteamVR_SupersampleManualOverride_Bool, ref error);
            CheckRenderSettingsError(error);
            float scale = settings.GetFloat(OpenVR.k_pch_SteamVR_Section, OpenVR.k_pch_SteamVR_SupersampleScale_Float, ref error);
            CheckRenderSettingsError(error);
            if (float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0)
                throw new InvalidOperationException("SteamVR did not return its saved resolution.");
            return new SteamVrRenderSettings(manual, scale);
        }

        internal void WriteRenderSettings(SteamVrRenderSettings value)
        {
            if (!Connected) throw new InvalidOperationException("SteamVR is disconnected.");
            var settings = OpenVR.Settings;
            if (settings == null) throw new InvalidOperationException("SteamVR settings are unavailable.");
            EVRSettingsError error = EVRSettingsError.None;
            settings.SetFloat(OpenVR.k_pch_SteamVR_Section, OpenVR.k_pch_SteamVR_SupersampleScale_Float, value.Scale, ref error);
            CheckRenderSettingsError(error);
            settings.SetBool(OpenVR.k_pch_SteamVR_Section, OpenVR.k_pch_SteamVR_SupersampleManualOverride_Bool, value.Manual, ref error);
            CheckRenderSettingsError(error);
            SteamVrRenderSettings saved = ReadRenderSettings();
            if (saved.Manual != value.Manual || Math.Abs(saved.Scale - value.Scale) > 0.0001f)
                throw new InvalidOperationException("SteamVR did not confirm the resolution settings.");
        }

        static void CheckRenderSettingsError(EVRSettingsError error)
        {
            if (error != EVRSettingsError.None) throw new InvalidOperationException("SteamVR settings error (" + error + ").");
        }

        internal SteamVrResolution ReadResolution()
        {
            var resolution = new SteamVrResolution();
            if (!Connected) return resolution;
            var settings = OpenVR.Settings;
            if (settings == null) return resolution;
            EVRSettingsError modeError = EVRSettingsError.None;
            bool manual = settings.GetBool(OpenVR.k_pch_SteamVR_Section, OpenVR.k_pch_SteamVR_SupersampleManualOverride_Bool, ref modeError);
            resolution.Automatic = modeError == EVRSettingsError.None && !manual;
            EVRSettingsError scaleError = EVRSettingsError.None;
            float scale = resolution.Automatic
                ? settings.GetFloat("GpuSpeed", "gpuSpeedRenderTargetScale", ref scaleError)
                : settings.GetFloat(OpenVR.k_pch_SteamVR_Section, OpenVR.k_pch_SteamVR_SupersampleScale_Float, ref scaleError);
            if (scaleError == EVRSettingsError.None && scale > 0 && scale <= 100)
                resolution.Percent = (int)Math.Round(scale * 100.0);
            else if (resolution.Automatic)
                OpenVR.System.GetRecommendedRenderTargetSize(ref resolution.Width, ref resolution.Height);
            return resolution;
        }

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
            if (p != null && p.Music) { ShowMusicPopup(p); return; }   // songs have an overlay of their own
            if (popupHandle == 0)
            {
                if (CreateFrontFacingOverlay(AppKey + ".popup", "OSC Stats popup", ref popupHandle) != EVROverlayError.None) { popupHandle = 0; return; }
                OpenVR.Overlay.SetOverlaySortOrder(popupHandle, 10);
            }
            ApplyPopupPlacement(p);   // every time: controllers may have connected since, or the setting changed
            UploadPopup(p, 0);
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

        void ApplyPopupPlacement(Popup popup = null)
        {
            if (!Connected || popupHandle == 0) return;
            Popup active = popup ?? shown;
            Config.Placement pl = cfg == null ? Config.DefaultPopupPlacement() :
                active != null && active.Music ? cfg.NowPlayingPlacement : cfg.PopupPlacement;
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
            bool suppress = shown != null && shown.Music && !shown.Preview && cfg != null && !cfg.NowPlayingOverlay;
            if (popupHandle != 0 && popupUntil != DateTime.MinValue && (DateTime.Now >= popupUntil || suppress))
            {
                OpenVR.Overlay.HideOverlay(popupHandle);
                popupUntil = DateTime.MinValue;
                current = null;
                FreePopup(shown); shown = null;
                return;
            }
            // animated GIF / emote: next frame (about 15 per second)
            if (shown != null && popupHandle != 0 && (popupTextureDirty ||
                (current != null && (DateTime.Now - lastFrame).TotalMilliseconds >= 60)))
            {
                lastFrame = DateTime.Now;
                try { UploadPopup(shown, (int)(lastFrame - popupShown).TotalMilliseconds); }
                catch { current = null; popupTextureDirty = false; }
            }
        }

        bool popupTextureDirty;

        // ---- Now Playing: its own overlay, so a song change never waits behind (or hides) other popups. Placed at the Now Playing position (which starts at the Discord popup's).
        ulong musicHandle;
        DateTime musicUntil = DateTime.MinValue;
        readonly OverlayTexture musicTex = new OverlayTexture();
        public bool MusicPopupShowing { get { return musicHandle != 0 && DateTime.Now < musicUntil; } }

        public void ShowMusicPopup(Popup p)
        {
            if (!Connected || p == null) return;
            if (musicHandle == 0)
            {
                if (CreateFrontFacingOverlay(AppKey + ".nowplaying", "OSC Stats now playing", ref musicHandle) != EVROverlayError.None) { musicHandle = 0; return; }
                OpenVR.Overlay.SetOverlaySortOrder(musicHandle, 11);
            }
            ApplyMusicPlacement();
            OverlayRenderProfile rendering = cfg == null ? new OverlayRenderProfile(100, 0) : cfg.OverlayProfiles[OverlayRenderProfile.NowPlaying];
            using (Bitmap bmp = RenderPopupRaster(p, 0, rendering.Resolution, rendering.Samples))
                musicTex.Upload(musicHandle, bmp);
            OpenVR.Overlay.ShowOverlay(musicHandle);
            musicUntil = DateTime.Now.AddSeconds(Math.Max(2, p.Seconds));
            musicPreview = p.Preview;
        }
        bool musicPreview;

        void ApplyMusicPlacement()
        {
            if (!Connected || musicHandle == 0) return;
            Config.Placement pl = cfg == null ? Config.DefaultPopupPlacement() : cfg.NowPlayingPlacement;
            string attach = cfg != null ? cfg.PopupAttach : "hmd";
            uint device = OpenVR.k_unTrackedDeviceIndex_Hmd;
            if (attach == "leftHand") device = OpenVR.System.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.LeftHand);
            if (attach == "rightHand") device = OpenVR.System.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.RightHand);
            if (device == OpenVR.k_unTrackedDeviceIndexInvalid) device = OpenVR.k_unTrackedDeviceIndex_Hmd;
            OpenVR.Overlay.SetOverlayWidthInMeters(musicHandle, Math.Max(0.05f, pl.Width));
            HmdMatrix34_t m = Transform(pl);
            OpenVR.Overlay.SetOverlayTransformTrackedDeviceRelative(musicHandle, device, ref m);
        }

        // call every tick: hides the song popup when its time is up (or Now Playing was switched off)
        public void UpdateMusicPopup(bool enabled)
        {
            if (musicHandle == 0 || musicUntil == DateTime.MinValue) return;
            if (DateTime.Now >= musicUntil || (!enabled && !musicPreview))
            {
                OpenVR.Overlay.HideOverlay(musicHandle);
                musicUntil = DateTime.MinValue;
            }
        }

        void UploadPopup(Popup popup, int ms)
        {
            OverlayRenderProfile rendering = cfg == null ? new OverlayRenderProfile(100, 0) :
                cfg.OverlayProfiles[popup.Music ? OverlayRenderProfile.NowPlaying : OverlayRenderProfile.Notifications];
            using (Bitmap bmp = RenderPopupRaster(popup, ms, rendering.Resolution, rendering.Samples))
                popupTex.Upload(popupHandle, bmp);
            popupTextureDirty = false;
        }

        public static Bitmap RenderPopup(Popup p) { return RenderPopup(p, 0); }

        [ThreadStatic] static bool sawAnimation;

        // ms = time since the popup appeared, for the frame of anything animated
        public static Bitmap RenderPopup(Popup p, int ms)
        {
            return RenderPopupRaster(p, ms, 100, 0);
        }

        static Bitmap RenderPopupRaster(Popup p, int ms, int resolution, int samples)
        {
            sawAnimation = false;
            Bitmap result = RenderPopupFrame(p, ms, resolution, samples);
            if (sawAnimation) p.Animated = true;
            return result;
        }

        static Bitmap RenderPopupFrame(Popup p, int ms, int resolution, int samples)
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
                return OverlayTexture.RenderRaster(W, H, resolution, samples, g =>
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    PaintPopupBackground(g, new Rectangle(0, 0, W - 1, H - 1), p.Music ? Color.FromArgb(45, 212, 191) : DecisionColors.Accent);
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
                });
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

        internal static void PaintPopupBackground(Graphics g, Rectangle bounds, Color accent)
        {
            using (var path = RoundedRect(bounds, 22))
            using (var background = new SolidBrush(Color.FromArgb(BackgroundAlpha(Config.DefaultFloatingBackgroundOpacity), DecisionColors.Background)))
            using (var edge = new Pen(accent, 3))
            {
                g.FillPath(background, path);
                g.DrawPath(edge, path);
            }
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
            statsTex.Dispose(); dashTex.Dispose(); popupTex.Dispose(); batteryTex.Dispose(); twitchTexture.Dispose(); idleTexture.Dispose();
            desktop.Dispose();
            gameRosterTexture.Dispose();
            ClearMediaCaches();
        }
    }
}
