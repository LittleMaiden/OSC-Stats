// The VR desktop: your Windows monitors as SteamVR overlays, in the SteamVR dashboard (the OSC Stats tab swaps
// between the menu and the desktop with the monitor icon) and floating in game (the "Open desktop" keybind). (C# 5)
//
// Built for low cost, in the style of Desktop+:
//  - each monitor is captured on the GPU at native resolution and handed straight to SteamVR (DesktopCapture);
//    a frame is only sent when Windows reports a change, at most at the desktop refresh rate;
//  - the mouse cursor is its own small overlay placed on top, so moving the mouse costs one transform update
//    instead of a new frame;
//  - the toolbar is its own overlay too, redrawn only when a label or hover changes.
// Input uses SteamVR's laser (the same angle and origin as the dashboard). Typing uses the OSC Stats keyboard.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using Valve.VR;

namespace OscStats
{
    internal struct DesktopResourceBudgets
    {
        internal static readonly string[] Keys = { "cpu", "gpu", "vram", "ram" };
        internal static readonly string[] Labels = { "CPU", "GPU", "VRAM", "RAM" };
        internal static readonly DesktopResourceBudgets Unlimited = new DesktopResourceBudgets(100, 100, 100, 100);
        // Resource usage presets (Options > Resource usage). CPU and GPU in %, VRAM and RAM as a fixed amount
        // (Low = 100 MiB and below), turned into a share of this PC's memory.
        internal static readonly string[] PresetNames = { "Low", "Medium", "High", "Ultra" };
        static readonly double[] PresetCpuGpu = { 1, 25, 50, 100 };
        static readonly long[] PresetMemoryMiB = { 100, 250, 500, 0 };   // 0 = no limit
        static DesktopResourceBudgets[] presets;
        internal static DesktopResourceBudgets[] Presets
        {
            get
            {
                if (presets != null) return presets;
                long vram = 0, ram = 0;
                try { vram = OverlayTexture.VideoMemoryBytes(); } catch { }
                try { ram = CpuRamSampler.PhysicalMemoryBytes(); } catch { }
                var list = new DesktopResourceBudgets[PresetNames.Length];
                for (int p = 0; p < list.Length; p++)
                    list[p] = PresetMemoryMiB[p] == 0 ? Unlimited : new DesktopResourceBudgets(PresetCpuGpu[p], PresetCpuGpu[p],
                        MemoryPercent(PresetMemoryMiB[p], vram), MemoryPercent(PresetMemoryMiB[p], ram));
                return presets = list;
            }
        }
        internal static string PresetLimits(int p)
        {
            if (PresetMemoryMiB[p] == 0) return "No limits";
            return "CPU/GPU " + PresetCpuGpu[p] + "% · VRAM/RAM " + PresetMemoryMiB[p] + " MiB";
        }
        internal static string[] PresetLabels()
        {
            var labels = new string[PresetNames.Length];
            for (int p = 0; p < labels.Length; p++) labels[p] = PresetNames[p] + " (" + PresetLimits(p) + ")";
            return labels;
        }

        static double MemoryPercent(long mib, long capacity)
        {
            if (capacity <= 0) capacity = 128L * 1024 * 1024;
            return Math.Round(mib * 1024.0 * 1024.0 * 100.0 / capacity, 3);
        }
        internal static int PresetIndex(DesktopResourceBudgets budgets)
        {
            for (int p = 0; p < Presets.Length; p++)
            {
                bool same = true;
                for (int k = 0; k < Keys.Length; k++) if (Math.Abs(Presets[p][k] - budgets[k]) > 0.01) same = false;
                if (same) return p;
            }
            return -1;   // custom
        }
        internal readonly double Cpu, Gpu, Vram, Ram;

        internal DesktopResourceBudgets(double cpu, double gpu, double vram, double ram)
        {
            Cpu = Percent(cpu); Gpu = Percent(gpu); Vram = Percent(vram); Ram = Percent(ram);
        }

        internal double this[int index] { get { return index == 0 ? Cpu : index == 1 ? Gpu : index == 2 ? Vram : Ram; } }
        internal static double Percent(double value) { return double.IsNaN(value) ? 100 : Math.Max(.1, Math.Min(100, value)); }

        // The VR desktop's share: its frame rate scales with the CPU / GPU budget (at least 10 FPS).
        internal int DesktopFps(int fps)
        {
            double share = Math.Min(Cpu, Gpu) / 100.0;
            return share >= 1 ? fps : Math.Max(10, (int)Math.Round(fps * share));
        }
    }

    // Resolution labels ("100% · 1280 × 812") used by the keyboard and overlay rendering settings.
    internal static class MonitorRenderSettings
    {
        internal static Size Scale(Size native, int percent)
        {
            int value = percent == 0 ? 100 : percent;
            return new Size((int)Math.Ceiling(native.Width * value / 100.0), (int)Math.Ceiling(native.Height * value / 100.0));
        }

        internal static string ScaleLabel(Size native, int percent)
        {
            Size pixel = Scale(native, percent);
            return percent + "% · " + pixel.Width + " × " + pixel.Height;
        }
    }

    // Where the in-game desktop sits: in the room (where you open or move it) or on a hand.
    internal static class DesktopOrigins
    {
        internal static readonly string[] Keys = { "room", "left", "right" };
        internal static readonly string[] Names = { "In the room", "Left hand", "Right hand" };
        internal static int Index(string key) { int i = Array.IndexOf(Keys, key); return i < 0 ? 0 : i; }
        internal static string Key(int index) { return index >= 0 && index < Keys.Length ? Keys[index] : Keys[0]; }
    }

    internal sealed class VrDesktop : IDisposable
    {
        internal static readonly bool Available = true;
        internal enum Command { None, Menu, Hide, Pin }
        internal const float MinWidth = 0.4f, MaxWidth = 4f, DefaultWidth = 1.6f;
        const float BarPixelsPerDesktopWidth = 950f, BarGapShare = 0.0125f;   // toolbar size follows the desktop's size
        const int BarHeight = 84;
        const uint LeftDown = 0x02, LeftUp = 0x04, RightDown = 0x08, RightUp = 0x10;

        readonly string appKey;
        readonly DesktopCapture capture = new DesktopCapture();
        readonly Stopwatch clock = Stopwatch.StartNew();
        DesktopMonitor[] monitors = new DesktopMonitor[0];
        int monitorIndex;
        string preferredMonitor = "", capturedId;
        long nextMonitorCheck, nextFrame;
        bool forceFrame;

        // what shows the desktop right now: the OSC Stats dashboard tab or the in-game overlay
        ulong target;
        bool inDashboard;
        float targetWidth = 1;
        Size scaledFor;

        internal bool SettingsView = true;      // dashboard: true = the OSC Stats menu, false = the desktop
        internal bool Pinned;                   // dashboard "Pin in game": stays up in game after the dashboard closes
        internal ulong GameHandle;
        internal bool GameVisible;
        internal Action<string> MonitorChanged;
        internal Action<float> WidthChanged;

        // look (Options > Overlay rendering > Desktop environment)
        float width = DefaultWidth, curvature, opacity = 1;
        int origin, fps = 60;
        bool lookDirty = true;
        Color accent = Color.Teal;
        bool placed;
        HmdMatrix34_t roomPlacement, handOffset, surface;
        uint handDevice = OpenVR.k_unTrackedDeviceIndexInvalid, surfaceDevice = OpenVR.k_unTrackedDeviceIndexInvalid;
        bool surfaceKnown;
        float surfaceWidth = 1;
        // dashboard: the toolbar is drawn into the desktop picture, under the desktop (SteamVR doesn't say how big
        // the user has dragged its window, so a separate overlay can't follow it)
        int footerHeight;
        float footerScale = 1;
        RectangleF footerRect;
        Size mouseScale;
        bool laserOnFooter, cursorFooterShown;
        ulong cursorTarget;                     // the overlay our cursor is set on with SetOverlayCursor (dashboard)
        ulong alphaTarget;                      // the dashboard tab, see-through by the Transparency setting while it shows the desktop
        float alphaApplied = 1;
        Command pendingCommand = Command.None;

        // usage readout: what showing the desktop costs (beside the toolbar)
        long busyTicks, statsSince, framesSent;
        string statsText = "";

        // cursor overlay
        ulong cursorOverlay;
        readonly OverlayTexture cursorTexture = new OverlayTexture();
        IntPtr cursorIcon;
        Size cursorSize;
        Point cursorHotspot, lastCursor = new Point(int.MinValue, int.MinValue);
        bool cursorShown;

        // toolbar overlay
        ulong bar;
        readonly OverlayTexture barTexture = new OverlayTexture();
        readonly Font barFont = new Font("Segoe UI Semibold", 26, GraphicsUnit.Pixel);
        readonly Font statsFont = new Font("Segoe UI Semibold", 22, GraphicsUnit.Pixel);
        readonly List<KeyValuePair<RectangleF, string>> barButtons = new List<KeyValuePair<RectangleF, string>>();
        string barDrawn, barHover, barPressed;
        Size barSize;

        // input
        uint heldButtons;
        float verticalWheel, horizontalWheel;
        bool overDesktop;
        uint dragDevice = OpenVR.k_unTrackedDeviceIndexInvalid;
        HmdMatrix34_t dragStartDevice, dragStartPlacement;
        readonly TrackedDevicePose_t[] poses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];

        // desktop typing with the OSC Stats keyboard
        IntPtr keyboardWindow, observedTextWindow;
        int textProbeGeneration;
        long followForegroundUntil;
        static readonly IntPtr NotText = new IntPtr(-1);   // a probe's answer: the click wasn't in a text field
        bool shortTimer;

        internal VrDesktop(string appKey) { this.appKey = appKey; }

        internal bool KeyboardOpen { get { return keyboardWindow != IntPtr.Zero; } }
        internal bool WantsFrame(bool dashboard) { return dashboard ? !SettingsView : GameVisible; }
        internal bool Dragging { get { return dragDevice != OpenVR.k_unTrackedDeviceIndexInvalid; } }
        // "View all": every monitor at once, in the Windows layout. allLayout is their bounding box.
        bool viewAll;
        DesktopMonitor allLayout;
        const string AllMonitorsId = "all";
        DesktopMonitor Monitor
        {
            get
            {
                if (monitors.Length == 0) return null;
                if (viewAll && allLayout != null) return allLayout;
                return monitors[Math.Min(monitorIndex, monitors.Length - 1)];
            }
        }

        internal double MillisecondsUntilFrame()
        {
            return Math.Max(0, nextFrame - clock.ElapsedTicks) * 1000.0 / Stopwatch.Frequency;
        }

        // ---- Win32
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
        [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr process);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
        [DllImport("user32.dll")] static extern int SendInput(int count, Input[] inputs, int size);
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);

        [StructLayout(LayoutKind.Sequential)] struct CursorInfo { internal int Size, Flags; internal IntPtr Icon; internal Point Position; }
        [StructLayout(LayoutKind.Sequential)] struct IconInfo { internal int IsIcon, HotspotX, HotspotY; internal IntPtr Mask, Color; }
        [StructLayout(LayoutKind.Sequential)] struct GuiThreadInfo
        {
            internal int Size, Flags;
            internal IntPtr Active, Focus, Capture, Menu, Move, Caret;
            internal int Left, Top, Right, Bottom;
        }
        [StructLayout(LayoutKind.Sequential)] struct Input { internal uint Type; internal InputData Data; }
        [StructLayout(LayoutKind.Explicit)] struct InputData
        {
            [FieldOffset(0)] internal KeyInput Key;
            [FieldOffset(0)] internal MouseInput Mouse;
        }
        [StructLayout(LayoutKind.Sequential)] struct KeyInput { internal ushort VirtualKey, Scan; internal uint Flags, Time; internal UIntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)] struct MouseInput { internal int X, Y; internal uint Data, Flags, Time; internal UIntPtr Extra; }

        // With the hardware scan code too: many apps ignore a bare virtual key.
        static void Key(byte vk, bool up)
        {
            byte scan = (byte)MapVirtualKey(vk, 0);
            uint flags = (up ? 2u : 0u) | (vk >= 33 && vk <= 46 ? 1u : 0u);   // navigation keys are "extended"
            keybd_event(vk, scan, flags, UIntPtr.Zero);
        }

        // ---- settings
        internal void Apply(Config c)
        {
            float w = (float)Math.Max(MinWidth, Math.Min(MaxWidth, c.DesktopWidth));
            float curve = (float)Math.Max(0, Math.Min(1, c.DesktopCurvature / 100.0));
            float alpha = (float)Math.Max(.2, Math.Min(1, c.DesktopOpacity / 100.0));
            int o = DesktopOrigins.Index(c.DesktopOrigin);
            if (w != width || curve != curvature || alpha != opacity || o != origin) lookDirty = true;
            if (o != origin) placed = false;
            width = w; curvature = curve; opacity = alpha; origin = o;
            fps = c.DesktopBudgets.DesktopFps(Math.Max(10, c.DesktopRefreshRate));
            accent = Theme.FromHex(c.ColAccent, Theme.Accent);
            if (preferredMonitor != c.DesktopMonitor) { preferredMonitor = c.DesktopMonitor ?? ""; nextMonitorCheck = 0; }
            barDrawn = null;
            if (GameVisible) ApplyLook();
        }

        internal void SetFrameLimit(int limit) { fps = Math.Max(10, limit); }

        void ApplyLook()
        {
            if (GameHandle == 0) return;
            var overlay = OpenVR.Overlay;
            float w = origin == 0 ? width : Math.Min(width, 0.5f);
            overlay.SetOverlayWidthInMeters(GameHandle, w);
            overlay.SetOverlayCurvature(GameHandle, origin == 0 ? curvature : 0);
            overlay.SetOverlayAlpha(GameHandle, opacity);
            lookDirty = false;
            if (target == GameHandle) { targetWidth = w; surfaceKnown = false; }
        }

        // ---- in game
        internal bool ShowInGame()
        {
            var overlay = OpenVR.Overlay;
            if (GameHandle == 0)
            {
                if (VrOverlay.CreateFrontFacingOverlay(appKey + ".desktop", "OSC Stats Desktop", ref GameHandle) != EVROverlayError.None)
                { GameHandle = 0; return false; }
                overlay.SetOverlayInputMethod(GameHandle, VROverlayInputMethod.Mouse);
                // interactive (SteamVR's laser, which takes input from the game) only while you point at it
                overlay.SetOverlayFlag(GameHandle, VROverlayFlags.MakeOverlaysInteractiveIfVisible, false);
                gameInteractive = false;
                overlay.SetOverlayFlag(GameHandle, VROverlayFlags.SendVRDiscreteScrollEvents, true);
                overlay.SetOverlayFlag(GameHandle, VROverlayFlags.EnableClickStabilization, true);
                overlay.SetOverlayFlag(GameHandle, VROverlayFlags.HideLaserIntersection, true);   // the Windows cursor shows where you point
                lookDirty = true;
            }
            if (lookDirty) ApplyLook();
            if (!Place()) return false;
            GameVisible = overlay.ShowOverlay(GameHandle) == EVROverlayError.None;
            forceFrame = true;
            return GameVisible;
        }

        internal void HideInGame()
        {
            EndDrag();
            SetGameInteractive(false);
            if (GameHandle != 0) OpenVR.Overlay.HideOverlay(GameHandle);
            GameVisible = false;
            ReleaseMouse();
        }

        bool Place()
        {
            var overlay = OpenVR.Overlay;
            surfaceKnown = false;
            handDevice = OpenVR.k_unTrackedDeviceIndexInvalid;
            if (origin != 0)
            {
                uint hand = OpenVR.System.GetTrackedDeviceIndexForControllerRole(origin == 1 ? ETrackedControllerRole.LeftHand : ETrackedControllerRole.RightHand);
                if (hand != OpenVR.k_unTrackedDeviceIndexInvalid)
                {
                    // above the controller, tilted back toward your face
                    const double tilt = -40 * Math.PI / 180;
                    handOffset = new HmdMatrix34_t { m0 = 1, m5 = (float)Math.Cos(tilt), m6 = -(float)Math.Sin(tilt), m7 = 0.13f,
                        m9 = (float)Math.Sin(tilt), m10 = (float)Math.Cos(tilt), m11 = 0.03f };
                    handDevice = hand;
                    return overlay.SetOverlayTransformTrackedDeviceRelative(GameHandle, hand, ref handOffset) == EVROverlayError.None;
                }
            }
            if (!placed && !Recenter()) return false;
            return overlay.SetOverlayTransformAbsolute(GameHandle, ETrackingUniverseOrigin.TrackingUniverseStanding, ref roomPlacement) == EVROverlayError.None;
        }

        // In front of you at eye height, facing you.
        bool Recenter()
        {
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);
            if (!poses[0].bPoseIsValid) return false;
            HmdMatrix34_t head = poses[0].mDeviceToAbsoluteTracking;
            double yaw = Math.Atan2(head.m2, head.m10);
            float distance = Math.Max(0.8f, Math.Min(2.2f, width * 0.75f));
            var p = new HmdMatrix34_t { m0 = (float)Math.Cos(yaw), m2 = (float)Math.Sin(yaw), m5 = 1,
                m8 = -(float)Math.Sin(yaw), m10 = (float)Math.Cos(yaw), m7 = head.m7 - .12f };
            p.m3 = head.m3 - distance * p.m2; p.m11 = head.m11 - distance * p.m10;
            roomPlacement = p;
            placed = true;
            return true;
        }

        // ---- every frame while the desktop is showing
        // target: the overlay showing the desktop (the dashboard tab or the in-game overlay); its width in meters.
        internal Command Tick(ulong showOn, bool dashboard, float showWidth, VrDashboard keyboard)
        {
            long started = Stopwatch.GetTimestamp();
            IntPtr dpi = DesktopCapture.PerMonitorDpi();
            try
            {
                if (!shortTimer) { timeBeginPeriod(1); shortTimer = true; }
                if (showOn != target || dashboard != inDashboard)
                {
                    HideCursor();
                    ResetDashboardAlpha();
                    laserOnFooter = false;
                    ReleaseMouse();
                    EndDrag();
                    target = showOn; inDashboard = dashboard;
                    scaledFor = Size.Empty;
                    forceFrame = true;
                    barDrawn = null;
                    surfaceKnown = false;
                }
                targetWidth = dashboard ? showWidth : (origin == 0 ? width : Math.Min(width, 0.5f));
                long now = clock.ElapsedTicks;
                if (now >= nextMonitorCheck) RefreshMonitors(now);
                DesktopMonitor monitor = Monitor;
                if (monitor == null) return Command.None;
                if (inDashboard && (alphaTarget != target || alphaApplied != opacity))
                {
                    OpenVR.Overlay.SetOverlayAlpha(target, opacity);
                    alphaTarget = target; alphaApplied = opacity;
                }
                UpdateStats(now);
                DrawBar(monitor);
                // mouse coordinates cover the desktop plus, in the dashboard, the toolbar strip under it
                var wanted = new Size(monitor.Size.Width, monitor.Size.Height + (inDashboard ? footerHeight : 0));
                if (scaledFor != monitor.Size || mouseScale != wanted)
                {
                    scaledFor = monitor.Size;
                    mouseScale = wanted;
                    var scale = new HmdVector2_t { v0 = wanted.Width, v1 = wanted.Height };
                    OpenVR.Overlay.SetOverlayMouseScale(target, ref scale);
                    surfaceKnown = false;
                    lastCursor = new Point(int.MinValue, 0);
                }
                if (!inDashboard && target == GameHandle)
                {
                    FacePlayer(now);
                    UpdateGameInteractive(now);
                }
                RefreshSurface(monitor);
                if (forceFrame || now >= nextFrame)
                {
                    long interval = Stopwatch.Frequency / Math.Max(10, fps);
                    bool sent = viewAll ? capture.CaptureAll(monitors, allLayout, target, forceFrame) : capture.Capture(monitor, target, forceFrame);
                    if (sent)
                    {
                        forceFrame = false;   // a forced frame is retried until one goes out
                        nextFrame = now + interval;
                        framesSent++;
                    }
                    else nextFrame = now + Math.Min(interval, Stopwatch.Frequency / 500);   // nothing new: look again soon
                }
                UpdateCursor(monitor);
                if (Dragging) UpdateDrag();
                Command result = PollBar(keyboard);
                if (pendingCommand != Command.None) { result = pendingCommand; pendingCommand = Command.None; }
                return result;
            }
            finally
            {
                DesktopCapture.RestoreDpi(dpi);
                busyTicks += Stopwatch.GetTimestamp() - started;
            }
        }

        // Once a second: the desktop's own CPU time (its share of all cores), GPU time of the capture draws,
        // its textures (VRAM) and picture buffers (RAM), and the frames it sent.
        void UpdateStats(long now)
        {
            if (statsSince == 0) { statsSince = now; busyTicks = 0; framesSent = 0; capture.TakeGpuSeconds(); return; }
            double seconds = (now - statsSince) / (double)Stopwatch.Frequency;
            if (seconds < 1) return;
            double cpu = busyTicks / (double)Stopwatch.Frequency / seconds * 100.0 / Math.Max(1, Environment.ProcessorCount);
            double gpu = capture.TakeGpuSeconds() / seconds * 100.0;
            double vram = capture.VideoBytes / 1048576.0;
            long ramBytes = capture.MemoryBytes + 4L * cursorSize.Width * cursorSize.Height;
            double ram = ramBytes / 1048576.0;
            int sent = (int)Math.Round(framesSent / seconds);
            statsText = "CPU " + cpu.ToString(cpu < 10 ? "0.0" : "0") + "%   GPU " + gpu.ToString(gpu < 10 ? "0.0" : "0") +
                "%   VRAM " + vram.ToString("0") + " MB   RAM " + ram.ToString(ram < 10 ? "0.0" : "0") + " MB   " + sent + " FPS";
            statsSince = now; busyTicks = 0; framesSent = 0;
        }

        void RefreshMonitors(long now)
        {
            nextMonitorCheck = now + Stopwatch.Frequency * 5;
            DesktopMonitor[] found = DesktopCapture.ListMonitors();
            bool changed = found.Length != monitors.Length;
            for (int i = 0; !changed && i < found.Length; i++)
                changed = found[i].Id != monitors[i].Id || found[i].Bounds != monitors[i].Bounds || found[i].Rotation != monitors[i].Rotation;
            if (changed)
            {
                // a monitor was added, removed, moved, rotated or changed resolution: capture it all anew
                capture.Release();
                capturedId = null;
                monitors = found;
                Rectangle all = Rectangle.Empty;
                foreach (DesktopMonitor m in found) all = all.IsEmpty ? m.Bounds : Rectangle.Union(all, m.Bounds);
                allLayout = new DesktopMonitor { Id = AllMonitorsId, Bounds = all, Rotation = 1 };
            }
            if (capturedId != null) return;
            string wanted = preferredMonitor;
            if (wanted == AllMonitorsId && monitors.Length > 1) { SetViewAll(true, false); return; }
            monitorIndex = Math.Max(0, Array.FindIndex(monitors, m => string.Equals(m.Id, wanted, StringComparison.OrdinalIgnoreCase)));
            SelectMonitor(monitorIndex, false);
        }

        void SetViewAll(bool all, bool remember)
        {
            viewAll = all && monitors.Length > 1;
            if (!viewAll) { SelectMonitor(monitorIndex, remember); return; }
            capture.Release();   // the single monitor's output textures aren't needed now
            capturedId = AllMonitorsId;
            scaledFor = Size.Empty;
            forceFrame = true;
            overDesktop = false;
            ReleaseMouse();
            barDrawn = null;
            lastCursor = new Point(int.MinValue, 0);
            if (remember)
            {
                preferredMonitor = AllMonitorsId;
                if (MonitorChanged != null) MonitorChanged(AllMonitorsId);
            }
        }

        void SelectMonitor(int index, bool remember)
        {
            if (monitors.Length == 0) return;
            monitorIndex = ((index % monitors.Length) + monitors.Length) % monitors.Length;
            string id = monitors[monitorIndex].Id;
            if (viewAll || capturedId == AllMonitorsId) { viewAll = false; capture.Release(); }
            else if (capturedId != null && capturedId != id) capture.Drop(capturedId);
            capturedId = id;
            scaledFor = Size.Empty;
            forceFrame = true;
            overDesktop = false;
            ReleaseMouse();
            barDrawn = null;
            lastCursor = new Point(int.MinValue, 0);
            if (remember)
            {
                preferredMonitor = id;
                if (MonitorChanged != null) MonitorChanged(id);
            }
        }

        // ---- cursor: a small overlay over the desktop, moved instead of redrawing the desktop
        void UpdateCursor(DesktopMonitor monitor)
        {
            var info = new CursorInfo { Size = Marshal.SizeOf(typeof(CursorInfo)) };
            bool visible = GetCursorInfo(ref info) && (info.Flags & 1) != 0 && info.Icon != IntPtr.Zero && monitor.Bounds.Contains(info.Position);
            if (!visible) { HideCursor(); return; }
            if (cursorOverlay == 0)
            {
                if (OpenVR.Overlay.CreateOverlay(appKey + ".desktop.cursor", "OSC Stats Desktop cursor", ref cursorOverlay) != EVROverlayError.None)
                { cursorOverlay = 0; return; }
                OpenVR.Overlay.SetOverlaySortOrder(cursorOverlay, 20);
                cursorIcon = IntPtr.Zero;
            }
            if (info.Icon != cursorIcon && !LoadCursor(info.Icon)) { HideCursor(); return; }
            Point pixel = new Point(info.Position.X - monitor.Bounds.X, info.Position.Y - monitor.Bounds.Y);
            if (inDashboard)
            {
                // SteamVR draws our cursor where the laser meets the dashboard, moved to where Windows has it; this
                // follows the window however the user sizes it
                if (cursorShown) { OpenVR.Overlay.HideOverlay(cursorOverlay); cursorShown = false; }
                if (cursorTarget != target)
                {
                    if (OpenVR.Overlay.SetOverlayCursor(target, cursorOverlay) != EVROverlayError.None) return;
                    cursorTarget = target;
                    lastCursor = new Point(int.MinValue, 0);
                }
                if (pixel == lastCursor && laserOnFooter == cursorFooterShown) return;
                lastCursor = pixel;
                cursorFooterShown = laserOnFooter;
                OpenVR.Overlay.SetOverlayWidthInMeters(cursorOverlay, Math.Max(0.002f, cursorSize.Width * surfaceWidth / monitor.Size.Width));
                if (laserOnFooter) OpenVR.Overlay.ClearOverlayCursorPositionOverride(target);   // on the toolbar: at the laser
                else
                {
                    var at = new HmdVector2_t { v0 = pixel.X, v1 = mouseScale.Height - pixel.Y };   // mouse coordinates: origin bottom-left
                    OpenVR.Overlay.SetOverlayCursorPositionOverride(target, ref at);
                }
                return;
            }
            if (pixel != lastCursor || !cursorShown)
            {
                lastCursor = pixel;
                float metersPerPixel = surfaceWidth / monitor.Size.Width;
                OpenVR.Overlay.SetOverlayWidthInMeters(cursorOverlay, Math.Max(0.002f, cursorSize.Width * metersPerPixel));
                float cx = pixel.X - cursorHotspot.X + cursorSize.Width / 2f, cy = pixel.Y - cursorHotspot.Y + cursorSize.Height / 2f;
                {
                    HmdMatrix34_t t = SurfacePoint(cx / monitor.Size.Width, cy / monitor.Size.Height, targetWidth,
                        targetWidth * monitor.Size.Height / monitor.Size.Width, CurrentCurvature, 0.003f);
                    SetOnSurface(cursorOverlay, t);
                }
            }
            if (!cursorShown) { OpenVR.Overlay.ShowOverlay(cursorOverlay); cursorShown = true; }
        }

        float CurrentCurvature { get { return origin == 0 ? curvature : 0; } }

        bool LoadCursor(IntPtr handle)
        {
            cursorIcon = handle;
            IconInfo ii;
            if (!GetIconInfo(handle, out ii)) return false;
            bool monochrome = ii.Color == IntPtr.Zero;
            if (ii.Mask != IntPtr.Zero) DeleteObject(ii.Mask);
            if (ii.Color != IntPtr.Zero) DeleteObject(ii.Color);
            try
            {
                using (Icon icon = Icon.FromHandle(handle))
                using (Bitmap source = icon.ToBitmap())
                using (Bitmap image = monochrome ? Outline(source) : new Bitmap(source))
                {
                    cursorSize = image.Size;
                    cursorHotspot = new Point(ii.HotspotX, ii.HotspotY);
                    cursorTexture.Upload(cursorOverlay, image);
                    // where the tip is when SteamVR draws it as the dashboard cursor (0..1 from the top-left)
                    var hotspot = new HmdVector2_t { v0 = (ii.HotspotX + .5f) / Math.Max(1, image.Width), v1 = (ii.HotspotY + .5f) / Math.Max(1, image.Height) };
                    OpenVR.Overlay.SetOverlayTransformCursor(cursorOverlay, ref hotspot);
                    lastCursor = new Point(int.MinValue, 0);
                }
                return true;
            }
            catch (ArgumentException) { return false; }
            catch (ExternalException) { return false; }
        }

        // Black-and-white cursors (the text I-beam) are drawn inverted by Windows; give them a light edge so they
        // stay visible on dark windows.
        static Bitmap Outline(Bitmap source)
        {
            var result = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
            for (int y = 0; y < source.Height; y++)
            for (int x = 0; x < source.Width; x++)
            {
                Color c = source.GetPixel(x, y);
                if (c.A > 0) { result.SetPixel(x, y, c); continue; }
                bool edge = false;
                for (int dy = -1; dy <= 1 && !edge; dy++)
                for (int dx = -1; dx <= 1 && !edge; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    edge = nx >= 0 && ny >= 0 && nx < source.Width && ny < source.Height && source.GetPixel(nx, ny).A > 0;
                }
                if (edge) result.SetPixel(x, y, Color.FromArgb(220, 255, 255, 255));
            }
            return result;
        }

        void HideCursor()
        {
            if (cursorShown && cursorOverlay != 0) OpenVR.Overlay.HideOverlay(cursorOverlay);
            cursorShown = false;
            if (cursorTarget != 0)
            {
                // back to SteamVR's own dot
                try
                {
                    OpenVR.Overlay.ClearOverlayCursorPositionOverride(cursorTarget);
                    OpenVR.Overlay.SetOverlayCursor(cursorTarget, OpenVR.k_ulOverlayHandleInvalid);
                }
                catch { }
                cursorTarget = 0;
            }
        }

        // A point on the desktop surface (u, v from the top-left) as a transform relative to it, facing out, lifted
        // by `lift`. On a curved overlay the point follows the cylinder SteamVR bends it around.
        static HmdMatrix34_t SurfacePoint(float u, float v, float w, float h, float curve, float lift)
        {
            float s = (u - .5f) * w, y = (.5f - v) * h;
            float x = s, z = lift, c = 1, sn = 0;
            if (curve > 0.001f)
            {
                double r = w / (2 * Math.PI * curve), a = s / r;
                c = (float)Math.Cos(a); sn = (float)Math.Sin(a);
                x = (float)(r * sn) - sn * lift;
                z = (float)(r * (1 - c)) + c * lift;
            }
            // turned about Y so it faces the cylinder's axis
            return new HmdMatrix34_t { m0 = c, m2 = -sn, m3 = x, m5 = 1, m7 = y, m8 = sn, m10 = c, m11 = z };
        }

        // Where the desktop is: its center in the room (absolute), or relative to the hand it's on. The cursor and
        // toolbar are placed from it; they're re-placed only when it moves.
        void RefreshSurface(DesktopMonitor monitor)
        {
            HmdMatrix34_t frame = new HmdMatrix34_t();
            uint device = OpenVR.k_unTrackedDeviceIndexInvalid;
            float realWidth = targetWidth;
            if (inDashboard)
            {
                HmdMatrix34_t left, right;
                float w = monitor.Size.Width, middle = footerHeight + monitor.Size.Height / 2f;   // y 0 = bottom edge (under the toolbar)
                if (!DashboardPoint(w / 2, middle, out frame) || !DashboardPoint(0, middle, out left) || !DashboardPoint(w, middle, out right))
                    return;
                // its width as SteamVR places it, measured along the curve (sizes the cursor)
                realWidth = Distance(left, frame) + Distance(frame, right);
                if (realWidth < 0.05f) realWidth = targetWidth;
            }
            else if (handDevice != OpenVR.k_unTrackedDeviceIndexInvalid) { frame = handOffset; device = handDevice; }
            else if (placed) frame = roomPlacement;
            else return;
            if (surfaceKnown && device == surfaceDevice && Same(frame, surface) && Math.Abs(realWidth - surfaceWidth) < 0.002f) return;
            surface = frame; surfaceDevice = device; surfaceKnown = true; surfaceWidth = realWidth;
            lastCursor = new Point(int.MinValue, 0);
            PlaceBar();
        }

        bool DashboardPoint(float x, float y, out HmdMatrix34_t at)
        {
            at = new HmdMatrix34_t();
            var point = new HmdVector2_t { v0 = x, v1 = y };   // mouse coordinates: origin bottom-left
            return OpenVR.Overlay.GetTransformForOverlayCoordinates(target, ETrackingUniverseOrigin.TrackingUniverseStanding, point, ref at) == EVROverlayError.None;
        }

        static float Distance(HmdMatrix34_t a, HmdMatrix34_t b)
        {
            float dx = a.m3 - b.m3, dy = a.m7 - b.m7, dz = a.m11 - b.m11;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        // moves a transform along its own axes: x right, y up, z out of the surface
        static void Offset(ref HmdMatrix34_t m, float x, float y, float z)
        {
            m.m3 += m.m0 * x + m.m1 * y + m.m2 * z;
            m.m7 += m.m4 * x + m.m5 * y + m.m6 * z;
            m.m11 += m.m8 * x + m.m9 * y + m.m10 * z;
        }

        static void Lift(ref HmdMatrix34_t m, float z) { Offset(ref m, 0, 0, z); }

        static bool Same(HmdMatrix34_t a, HmdMatrix34_t b)
        {
            const float e = 0.0005f;
            return Math.Abs(a.m3 - b.m3) < e && Math.Abs(a.m7 - b.m7) < e && Math.Abs(a.m11 - b.m11) < e &&
                Math.Abs(a.m0 - b.m0) < e && Math.Abs(a.m2 - b.m2) < e && Math.Abs(a.m5 - b.m5) < e && Math.Abs(a.m9 - b.m9) < e;
        }

        void SetOnSurface(ulong child, HmdMatrix34_t local)
        {
            if (!surfaceKnown) return;
            HmdMatrix34_t t = Multiply(surface, local);
            if (surfaceDevice != OpenVR.k_unTrackedDeviceIndexInvalid) OpenVR.Overlay.SetOverlayTransformTrackedDeviceRelative(child, surfaceDevice, ref t);
            else OpenVR.Overlay.SetOverlayTransformAbsolute(child, ETrackingUniverseOrigin.TrackingUniverseStanding, ref t);
        }

        // ---- toolbar
        void PlaceBar()
        {
            if (bar == 0 || target == 0 || barSize.IsEmpty || !surfaceKnown || inDashboard) return;
            DesktopMonitor monitor = Monitor;
            float aspect = monitor == null ? 9f / 16 : monitor.Size.Height / (float)monitor.Size.Width;
            // same scale as the dashboard's toolbar: follows the desktop's width, and never wider than 95% of it
            float metersPerPixel = surfaceWidth * Math.Min(1f / BarPixelsPerDesktopWidth, 0.95f / barSize.Width), gap = surfaceWidth * BarGapShare;
            float h = surfaceWidth * aspect, barW = barSize.Width * metersPerPixel, barH = barSize.Height * metersPerPixel;
            OpenVR.Overlay.SetOverlayWidthInMeters(bar, barW);
            // below the desktop in game
            var below = new HmdMatrix34_t { m0 = 1, m5 = 1, m7 = -(h / 2 + barH / 2 + gap), m10 = 1, m11 = 0.01f };
            SetOnSurface(bar, below);
            barLocal = below; barMetersW = barW; barMetersH = barH;
        }

        List<KeyValuePair<string, string>> BarItems()
        {
            var items = new List<KeyValuePair<string, string>>();
            items.Add(new KeyValuePair<string, string>("menu", inDashboard ? "Menu" : "Hide"));
            if (monitors.Length > 1)
            {
                items.Add(new KeyValuePair<string, string>("prev", "‹"));
                items.Add(new KeyValuePair<string, string>("", viewAll ? "All " + monitors.Length + " monitors" : "Monitor " + (monitorIndex + 1) + " of " + monitors.Length));
                items.Add(new KeyValuePair<string, string>("next", "›"));
                items.Add(new KeyValuePair<string, string>("viewall", viewAll ? "One monitor" : "View all"));
            }
            items.Add(new KeyValuePair<string, string>("keyboard", KeyboardOpen ? "Close keyboard" : "Keyboard"));
            items.Add(new KeyValuePair<string, string>("tasks", "Switch task"));
            if (inDashboard) items.Add(new KeyValuePair<string, string>("pin", Pinned ? "Unpin from game" : "Pin in game"));
            else
            {
                if (origin == 0)
                {
                    items.Add(new KeyValuePair<string, string>("move", Dragging ? "Moving…" : "Move"));
                    items.Add(new KeyValuePair<string, string>("recenter", "Recenter"));
                }
                items.Add(new KeyValuePair<string, string>("smaller", "−"));
                items.Add(new KeyValuePair<string, string>("bigger", "+"));
            }
            return items;
        }

        void DrawBar(DesktopMonitor monitor)
        {
            List<KeyValuePair<string, string>> items = BarItems();
            var key = new System.Text.StringBuilder();
            foreach (var item in items) key.Append(item.Key).Append('=').Append(item.Value).Append('|');
            key.Append(barHover).Append('|').Append(barPressed).Append('|').Append(accent.ToArgb()).Append('|').Append(statsText)
                .Append('|').Append(inDashboard).Append('|').Append(monitor.Size);
            string drawKey = key.ToString();
            if (drawKey == barDrawn && (inDashboard || bar != 0)) return;
            if (!inDashboard && bar == 0)
            {
                if (OpenVR.Overlay.CreateOverlay(appKey + ".desktop.bar", "OSC Stats Desktop toolbar", ref bar) != EVROverlayError.None) { bar = 0; return; }
                OpenVR.Overlay.SetOverlayInputMethod(bar, VROverlayInputMethod.Mouse);
                OpenVR.Overlay.SetOverlayFlag(bar, VROverlayFlags.MakeOverlaysInteractiveIfVisible, gameInteractive);
                OpenVR.Overlay.SetOverlayFlag(bar, VROverlayFlags.NoBackside, true);
                OpenVR.Overlay.SetOverlaySortOrder(bar, 20);
            }
            barDrawn = drawKey;
            barButtons.Clear();
            const float pad = 10, gap = 8, buttonH = BarHeight - 2 * pad, statsGap = 14;
            var widths = new float[items.Count];
            float total = pad, statsWidth = 0;
            using (var measure = new Bitmap(1, 1))
            using (Graphics mg = Graphics.FromImage(measure))
            {
                for (int i = 0; i < items.Count; i++)
                {
                    float text = mg.MeasureString(items[i].Value, barFont).Width;
                    widths[i] = items[i].Key == "menu" ? text + 76 : Math.Max(buttonH, text + 30);
                    total += widths[i] + (i == items.Count - 1 ? pad : gap);
                }
                if (statsText.Length > 0) statsWidth = mg.MeasureString(statsText, statsFont).Width + 40;
            }
            float barWidth = total;
            if (statsWidth > 0) total += statsGap + statsWidth;
            // dashboard: sized to the desktop, in its pixels (so it stays sharp); in game: its own overlay
            float k = 1;
            if (inDashboard) k = Math.Min(monitor.Size.Width / BarPixelsPerDesktopWidth, 0.95f * monitor.Size.Width / total);
            var size = new Size(Math.Max(1, (int)Math.Ceiling(total * k)), Math.Max(1, (int)Math.Ceiling(BarHeight * k)));
            var bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
            try
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.ScaleTransform(k, k);
                    if (statsWidth > 0)
                    {
                        // usage readout, beside the toolbar
                        var box = new RectangleF(barWidth + statsGap + 1, 1, statsWidth - 2, BarHeight - 2);
                        using (var path = Theme.Round(box, 18))
                        using (var back = new SolidBrush(Color.FromArgb(235, 20, 24, 33)))
                        using (var edge = new Pen(Color.FromArgb(90, accent), 2))
                        { g.FillPath(back, path); g.DrawPath(edge, path); }
                        using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        using (var text = new SolidBrush(Color.FromArgb(215, 222, 235)))
                            g.DrawString(statsText, statsFont, text, box, center);
                    }
                    using (var path = Theme.Round(new RectangleF(1, 1, barWidth - 2, BarHeight - 2), 18))
                    using (var back = new SolidBrush(Color.FromArgb(235, 20, 24, 33)))
                    using (var edge = new Pen(Color.FromArgb(150, accent), 2))
                    { g.FillPath(back, path); g.DrawPath(edge, path); }
                    float x = pad;
                    using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        for (int i = 0; i < items.Count; i++)
                        {
                            var r = new RectangleF(x, pad, widths[i], buttonH);
                            string id = items[i].Key;
                            if (id != "")
                            {
                                bool lit = id == barPressed || (id == "move" && Dragging) || (id == "pin" && Pinned) || (id == "keyboard" && KeyboardOpen) || (id == "viewall" && viewAll);
                                Color fill = lit ? Color.FromArgb(120, accent) : id == barHover ? Color.FromArgb(70, 82, 110) : Color.FromArgb(45, 53, 75);
                                using (var button = Theme.Round(r, 12))
                                using (var brush = new SolidBrush(fill))
                                    g.FillPath(brush, button);
                                if (id == barHover || lit)
                                    using (var button = Theme.Round(r, 12))
                                    using (var pen = new Pen(accent, 2)) g.DrawPath(pen, button);
                                barButtons.Add(new KeyValuePair<RectangleF, string>(r, id));
                            }
                            if (id == "menu")
                            {
                                if (inDashboard) DrawMonitorGlyph(g, new RectangleF(r.X + 16, r.Y + 15, 36, 30), accent);
                                else DrawClose(g, new RectangleF(r.X + 20, r.Y + 18, 26, 26));
                                g.DrawString(items[i].Value, barFont, Brushes.White, new RectangleF(r.X + 60, r.Y, r.Width - 64, r.Height), center);
                            }
                            else g.DrawString(items[i].Value, barFont, id == "" ? Brushes.Gainsboro : Brushes.White, r, center);
                            x += widths[i] + gap;
                        }
                }
                if (inDashboard)
                {
                    if (bar != 0) OpenVR.Overlay.HideOverlay(bar);
                    int space = Math.Max(4, (int)Math.Round(monitor.Size.Width * BarGapShare));
                    footerScale = k;
                    footerHeight = space * 2 + size.Height;
                    footerRect = new RectangleF((monitor.Size.Width - size.Width) / 2f, monitor.Size.Height + space, size.Width, size.Height);
                    capture.SetFooter(bmp, footerHeight, footerRect);   // the capture keeps the picture
                    bmp = null;
                    return;
                }
                barTexture.Upload(bar, bmp);
            }
            finally { if (bmp != null) bmp.Dispose(); }
            if (footerHeight != 0) { footerHeight = 0; capture.SetFooter(null, 0, RectangleF.Empty); }
            if (size != barSize)
            {
                barSize = size;
                var scale = new HmdVector2_t { v0 = size.Width, v1 = size.Height };
                OpenVR.Overlay.SetOverlayMouseScale(bar, ref scale);
            }
            PlaceBar();
            OpenVR.Overlay.ShowOverlay(bar);
        }

        static void DrawClose(Graphics g, RectangleF r)
        {
            using (var pen = new Pen(Color.White, 3.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(pen, r.Left, r.Top, r.Right, r.Bottom);
                g.DrawLine(pen, r.Right, r.Top, r.Left, r.Bottom);
            }
        }

        string BarHit(float x, float y)
        {
            foreach (var b in barButtons) if (b.Key.Contains(x, y)) return b.Value;
            return null;
        }

        // in game the toolbar is its own overlay; in the dashboard its clicks come through Event
        Command PollBar(VrDashboard keyboard)
        {
            if (inDashboard || bar == 0) return Command.None;
            Command result = Command.None;
            var ev = new VREvent_t();
            uint size = (uint)Marshal.SizeOf(typeof(VREvent_t));
            while (OpenVR.Overlay.PollNextOverlayEvent(bar, ref ev, size))
            {
                Command c = BarEvent((EVREventType)ev.eventType, ev.data.mouse.button, ev.data.mouse.x, barSize.Height - ev.data.mouse.y,
                    ev.trackedDeviceIndex, keyboard);
                if (c != Command.None) result = c;
            }
            return result;
        }

        // x, y: toolbar pixels from its top-left
        Command BarEvent(EVREventType type, uint button, float x, float y, uint device, VrDashboard keyboard)
        {
            switch (type)
            {
                case EVREventType.VREvent_MouseMove: barHover = BarHit(x, y); break;
                case EVREventType.VREvent_FocusLeave: barHover = null; if (barPressed != "move") barPressed = null; break;
                case EVREventType.VREvent_MouseButtonDown:
                    if (button != (uint)EVRMouseButton.Left) break;
                    barPressed = BarHit(x, y);
                    if (barPressed == "move") BeginDrag(device);
                    break;
                case EVREventType.VREvent_MouseButtonUp:
                    if (button != (uint)EVRMouseButton.Left) break;
                    string hit = BarHit(x, y), pressed = barPressed;
                    barPressed = null;
                    if (pressed == "move") { EndDrag(); break; }
                    if (hit == null || hit != pressed) break;
                    return Press(hit, keyboard);
            }
            return Command.None;
        }

        Command Press(string id, VrDashboard keyboard)
        {
            switch (id)
            {
                case "menu":
                    CloseKeyboard(keyboard);
                    // the overlay switches back to the menu (and its mouse input) when it gets this command
                    if (inDashboard) return Command.Menu;
                    Pinned = false;
                    return Command.Hide;
                case "prev": CloseKeyboard(keyboard); SelectMonitor(viewAll ? monitorIndex : monitorIndex - 1, true); break;
                case "next": CloseKeyboard(keyboard); SelectMonitor(viewAll ? monitorIndex : monitorIndex + 1, true); break;
                case "viewall": CloseKeyboard(keyboard); SetViewAll(!viewAll, true); break;
                case "keyboard": if (KeyboardOpen) CloseKeyboard(keyboard); else OpenKeyboard(keyboard); break;
                case "tasks": TaskView(); break;
                case "pin": Pinned = !Pinned; return Command.Pin;
                case "recenter":
                    if (Recenter() && GameHandle != 0)
                        OpenVR.Overlay.SetOverlayTransformAbsolute(GameHandle, ETrackingUniverseOrigin.TrackingUniverseStanding, ref roomPlacement);
                    break;
                case "smaller":
                case "bigger":
                    width = Math.Max(MinWidth, Math.Min(MaxWidth, (float)Math.Round(width * (id == "bigger" ? 1.15 : 1 / 1.15), 2)));
                    ApplyLook();
                    if (WidthChanged != null) WidthChanged(width);
                    break;
            }
            return Command.None;
        }

        // ---- in game: always turned (and tilted) toward your head, so you can look at it from any angle, above or
        // below. It stays where it is; only its facing changes, with a little smoothing so head bobbing doesn't wobble it.
        long lastFace;
        void FacePlayer(long now)
        {
            double dt = lastFace == 0 ? 0 : (now - lastFace) / (double)Stopwatch.Frequency;
            lastFace = now;
            if (origin != 0 || !placed || Dragging || GameHandle == 0) return;
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);
            if (!poses[0].bPoseIsValid) return;
            HmdMatrix34_t head = poses[0].mDeviceToAbsoluteTracking;
            double dx = head.m3 - roomPlacement.m3, dy = head.m7 - roomPlacement.m7, dz = head.m11 - roomPlacement.m11;
            double length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (length < 0.05) return;
            dx /= length; dy /= length; dz /= length;
            // ease the facing toward the head (about a tenth of a second); snaps when it's far off (just shown)
            double cx = roomPlacement.m2, cy = roomPlacement.m6, cz = roomPlacement.m10;
            double dot = cx * dx + cy * dy + cz * dz;
            if (dot > 0.99999) return;   // already facing you (within ~0.25 degrees)
            double k = dot < 0.5 || dt <= 0 ? 1 : 1 - Math.Exp(-dt * 12);
            double zx = cx + (dx - cx) * k, zy = cy + (dy - cy) * k, zz = cz + (dz - cz) * k;
            double zl = Math.Sqrt(zx * zx + zy * zy + zz * zz);
            zx /= zl; zy /= zl; zz /= zl;
            // no roll: the desktop's x axis stays level
            double xx = zz, xz = -zx, xl = Math.Sqrt(xx * xx + xz * xz);
            if (xl < 0.01) return;   // straight above or below it: keep the last facing
            xx /= xl; xz /= xl;
            double yx = zy * xz, yy = zz * xx - zx * xz, yz = -zy * xx;   // y = z cross x
            roomPlacement.m0 = (float)xx; roomPlacement.m4 = 0; roomPlacement.m8 = (float)xz;
            roomPlacement.m1 = (float)yx; roomPlacement.m5 = (float)yy; roomPlacement.m9 = (float)yz;
            roomPlacement.m2 = (float)zx; roomPlacement.m6 = (float)zy; roomPlacement.m10 = (float)zz;
            OpenVR.Overlay.SetOverlayTransformAbsolute(GameHandle, ETrackingUniverseOrigin.TrackingUniverseStanding, ref roomPlacement);
        }

        // SteamVR's laser needs MakeOverlaysInteractiveIfVisible, and while that's on SteamVR takes the controllers from
        // the game (you couldn't walk or turn). So it's only on while a controller points at the desktop or its toolbar,
        // a mouse button is held on it, or it's being moved, plus a short grace period so the laser doesn't flicker.
        bool gameInteractive;
        long interactiveUntil;
        ulong leftHandSource, rightHandSource;
        HmdMatrix34_t barLocal;   // the toolbar on the desktop's surface, and both sizes in meters (from PlaceBar)
        float barMetersW, barMetersH;

        void UpdateGameInteractive(long now)
        {
            bool want = heldButtons != 0 || Dragging || Aimed();
            if (want) interactiveUntil = now + Stopwatch.Frequency * 2 / 5;
            SetGameInteractive(want || now < interactiveUntil);
        }

        void SetGameInteractive(bool on)
        {
            if (on == gameInteractive) return;
            gameInteractive = on;
            if (GameHandle != 0) OpenVR.Overlay.SetOverlayFlag(GameHandle, VROverlayFlags.MakeOverlaysInteractiveIfVisible, on);
            if (bar != 0) OpenVR.Overlay.SetOverlayFlag(bar, VROverlayFlags.MakeOverlaysInteractiveIfVisible, on);
            if (!on) { ReleaseMouse(); HideCursor(); }
        }

        bool Aimed()
        {
            if (leftHandSource == 0)
            {
                OpenVR.Input.GetInputSourceHandle("/user/hand/left", ref leftHandSource);
                OpenVR.Input.GetInputSourceHandle("/user/hand/right", ref rightHandSource);
            }
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);
            for (int hand = 0; hand < 2; hand++)
            {
                uint device = OpenVR.System.GetTrackedDeviceIndexForControllerRole(hand == 0 ? ETrackedControllerRole.LeftHand : ETrackedControllerRole.RightHand);
                if (device >= poses.Length || !poses[device].bPoseIsValid) continue;
                HmdMatrix34_t m = ControllerTip.Laser(device, poses[device].mDeviceToAbsoluteTracking, hand == 0 ? leftHandSource : rightHandSource);
                // SteamVR's own hit test only works on overlays that are already interactive, so the rectangles are
                // tested here: the desktop (a little larger, for its curve) and the toolbar under it
                double[] from = { m.m3, m.m7, m.m11 }, dir = { -m.m2, -m.m6, -m.m10 };   // the tip's forward, like SteamVR's laser
                if (!surfaceKnown) continue;
                HmdMatrix34_t frame = surface;
                if (surfaceDevice != OpenVR.k_unTrackedDeviceIndexInvalid)
                {
                    if (surfaceDevice >= poses.Length || !poses[surfaceDevice].bPoseIsValid) continue;
                    frame = Multiply(poses[surfaceDevice].mDeviceToAbsoluteTracking, surface);
                }
                DesktopMonitor monitor = Monitor;
                float desktopH = surfaceWidth * (monitor == null ? 9f / 16 : monitor.Size.Height / (float)monitor.Size.Width);
                if (HitsRect(frame, surfaceWidth * 1.1f, desktopH * 1.1f + 0.02f, from, dir)) return true;
                if (bar != 0 && barMetersW > 0 && HitsRect(Multiply(frame, barLocal), barMetersW + 0.04f, barMetersH + 0.04f, from, dir)) return true;
            }
            return false;
        }

        // Whether a ray hits a w x h rectangle centered on frame, in its x-y plane, in front of the ray.
        static bool HitsRect(HmdMatrix34_t frame, float w, float h, double[] from, double[] dir)
        {
            if (w <= 0 || h <= 0) return false;
            double nx = frame.m2, ny = frame.m6, nz = frame.m10;   // the surface's normal (z axis)
            double denom = dir[0] * nx + dir[1] * ny + dir[2] * nz;
            if (Math.Abs(denom) < 1e-6) return false;
            double px = frame.m3 - from[0], py = frame.m7 - from[1], pz = frame.m11 - from[2];
            double t = (px * nx + py * ny + pz * nz) / denom;
            if (t <= 0 || t > 10) return false;
            double hx = from[0] + dir[0] * t - frame.m3, hy = from[1] + dir[1] * t - frame.m7, hz = from[2] + dir[2] * t - frame.m11;
            double x = hx * frame.m0 + hy * frame.m4 + hz * frame.m8, y = hx * frame.m1 + hy * frame.m5 + hz * frame.m9;
            return Math.Abs(x) <= w / 2 && Math.Abs(y) <= h / 2;
        }

        // ---- moving the in-game desktop: it follows the hand that holds "Move" until the trigger is released
        void BeginDrag(uint device)
        {
            if (inDashboard || origin != 0 || GameHandle == 0 || device >= poses.Length) return;
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);
            if (!poses[device].bPoseIsValid) return;
            if (!placed) Recenter();
            dragDevice = device;
            dragStartDevice = poses[device].mDeviceToAbsoluteTracking;
            dragStartPlacement = roomPlacement;
            barDrawn = null;
        }

        void UpdateDrag()
        {
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);
            var state = new VRControllerState_t();
            bool held = OpenVR.System.GetControllerState(dragDevice, ref state, (uint)Marshal.SizeOf(typeof(VRControllerState_t))) &&
                (state.ulButtonPressed & (1UL << (int)EVRButtonId.k_EButton_SteamVR_Trigger)) != 0;
            if (!held || !poses[dragDevice].bPoseIsValid) { EndDrag(); return; }
            roomPlacement = Multiply(Multiply(poses[dragDevice].mDeviceToAbsoluteTracking, Invert(dragStartDevice)), dragStartPlacement);
            OpenVR.Overlay.SetOverlayTransformAbsolute(GameHandle, ETrackingUniverseOrigin.TrackingUniverseStanding, ref roomPlacement);
            RefreshSurface(Monitor);
        }

        void EndDrag()
        {
            if (!Dragging) return;
            dragDevice = OpenVR.k_unTrackedDeviceIndexInvalid;
            barPressed = null;
            barDrawn = null;
        }

        static HmdMatrix34_t Invert(HmdMatrix34_t m)
        {
            // rigid transform: transpose the rotation, rotate the negated translation
            return new HmdMatrix34_t
            {
                m0 = m.m0, m1 = m.m4, m2 = m.m8, m3 = -(m.m0 * m.m3 + m.m4 * m.m7 + m.m8 * m.m11),
                m4 = m.m1, m5 = m.m5, m6 = m.m9, m7 = -(m.m1 * m.m3 + m.m5 * m.m7 + m.m9 * m.m11),
                m8 = m.m2, m9 = m.m6, m10 = m.m10, m11 = -(m.m2 * m.m3 + m.m6 * m.m7 + m.m10 * m.m11)
            };
        }

        static HmdMatrix34_t Multiply(HmdMatrix34_t a, HmdMatrix34_t b)
        {
            return new HmdMatrix34_t
            {
                m0 = a.m0 * b.m0 + a.m1 * b.m4 + a.m2 * b.m8,
                m1 = a.m0 * b.m1 + a.m1 * b.m5 + a.m2 * b.m9,
                m2 = a.m0 * b.m2 + a.m1 * b.m6 + a.m2 * b.m10,
                m3 = a.m0 * b.m3 + a.m1 * b.m7 + a.m2 * b.m11 + a.m3,
                m4 = a.m4 * b.m0 + a.m5 * b.m4 + a.m6 * b.m8,
                m5 = a.m4 * b.m1 + a.m5 * b.m5 + a.m6 * b.m9,
                m6 = a.m4 * b.m2 + a.m5 * b.m6 + a.m6 * b.m10,
                m7 = a.m4 * b.m3 + a.m5 * b.m7 + a.m6 * b.m11 + a.m7,
                m8 = a.m8 * b.m0 + a.m9 * b.m4 + a.m10 * b.m8,
                m9 = a.m8 * b.m1 + a.m9 * b.m5 + a.m10 * b.m9,
                m10 = a.m8 * b.m2 + a.m9 * b.m6 + a.m10 * b.m10,
                m11 = a.m8 * b.m3 + a.m9 * b.m7 + a.m10 * b.m11 + a.m11
            };
        }

        // ---- laser input on the desktop itself
        internal void Event(VREvent_t ev, VrDashboard keyboard)
        {
            DesktopMonitor monitor = Monitor;
            if (monitor == null) return;
            long started = Stopwatch.GetTimestamp();
            IntPtr dpi = DesktopCapture.PerMonitorDpi();
            try
            {
                float x = ev.data.mouse.x, y = (mouseScale.Height > 0 ? mouseScale.Height : monitor.Size.Height) - ev.data.mouse.y;
                var type = (EVREventType)ev.eventType;
                bool pointer = type == EVREventType.VREvent_MouseMove || type == EVREventType.VREvent_MouseButtonDown || type == EVREventType.VREvent_MouseButtonUp;
                if (inDashboard && footerHeight > 0 && pointer)
                {
                    // the toolbar strip under the desktop (unless a desktop button is held: that drag stays on the desktop)
                    bool onFooter = y >= monitor.Size.Height && heldButtons == 0;
                    if (onFooter)
                    {
                        laserOnFooter = true;
                        overDesktop = false;
                        Command c = BarEvent(type, ev.data.mouse.button, (x - footerRect.X) / footerScale, (y - footerRect.Y) / footerScale,
                            ev.trackedDeviceIndex, keyboard);
                        if (c != Command.None) pendingCommand = c;
                        return;
                    }
                    if (laserOnFooter) { laserOnFooter = false; barHover = null; }
                    if (type == EVREventType.VREvent_MouseButtonUp) barPressed = null;
                }
                switch (type)
                {
                    case EVREventType.VREvent_MouseMove:
                        overDesktop = MoveTo(monitor, x, y);
                        break;
                    case EVREventType.VREvent_MouseButtonDown:
                        if (MoveTo(monitor, x, y))
                        {
                            uint flag = ev.data.mouse.button == (uint)EVRMouseButton.Right ? RightDown : LeftDown;
                            mouse_event(flag, 0, 0, 0, UIntPtr.Zero);
                            heldButtons |= flag;
                        }
                        break;
                    case EVREventType.VREvent_MouseButtonUp:
                        bool right = ev.data.mouse.button == (uint)EVRMouseButton.Right;
                        if ((heldButtons & (right ? RightDown : LeftDown)) != 0)
                        {
                            MoveTo(monitor, x, y);
                            mouse_event(right ? RightUp : LeftUp, 0, 0, 0, UIntPtr.Zero);
                            heldButtons &= ~(right ? RightDown : LeftDown);
                            // the keyboard comes up only if this click landed in a text field (and goes away if not)
                            if (!right) CheckTextClick(new Point(monitor.Bounds.X + (int)x, monitor.Bounds.Y + (int)y));
                        }
                        break;
                    case EVREventType.VREvent_ScrollDiscrete:
                    case EVREventType.VREvent_ScrollSmooth:
                        if (!overDesktop) break;
                        Scroll(ref verticalWheel, ev.data.scroll.ydelta, 0x800);
                        Scroll(ref horizontalWheel, ev.data.scroll.xdelta, 0x1000);
                        break;
                    case EVREventType.VREvent_OverlayHidden:
                        ReleaseMouse();
                        CloseKeyboard(keyboard);
                        break;
                    case EVREventType.VREvent_FocusLeave:
                        overDesktop = false;
                        laserOnFooter = false;
                        barHover = null; barPressed = null;
                        ReleaseMouse();
                        break;
                }
            }
            finally
            {
                DesktopCapture.RestoreDpi(dpi);
                busyTicks += Stopwatch.GetTimestamp() - started;
            }
        }

        static bool MoveTo(DesktopMonitor monitor, float x, float y)
        {
            if (x < 0 || y < 0 || x >= monitor.Size.Width || y >= monitor.Size.Height) return false;
            return SetCursorPos(monitor.Bounds.X + (int)x, monitor.Bounds.Y + (int)y);
        }

        static void Scroll(ref float pending, float delta, uint flag)
        {
            pending += delta * 120;
            int amount = (int)(pending / 120) * 120;
            if (amount == 0) return;
            pending -= amount;
            mouse_event(flag, 0, 0, unchecked((uint)amount), UIntPtr.Zero);
        }

        internal void ReleaseMouse()
        {
            if ((heldButtons & LeftDown) != 0) mouse_event(LeftUp, 0, 0, 0, UIntPtr.Zero);
            if ((heldButtons & RightDown) != 0) mouse_event(RightUp, 0, 0, 0, UIntPtr.Zero);
            heldButtons = 0;
        }

        // ---- typing into Windows with the OSC Stats keyboard (the keyboard itself is unchanged)
        void OpenKeyboard(VrDashboard keyboard)
        {
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero) return;
            keyboardWindow = window;
            keyboard.FocusDesktopKeyboard(Type);
            barDrawn = null;
        }

        // After a laser click: was it on an editable text field? UI Automation answers for every kind of app
        // (Win32, browsers, Electron, UWP), off the VR thread. Only the newest click's answer counts.
        void CheckTextClick(Point screen)
        {
            int generation = Interlocked.Increment(ref textProbeGeneration);
            Interlocked.Exchange(ref observedTextWindow, IntPtr.Zero);
            ThreadPool.QueueUserWorkItem(delegate
            {
                IntPtr dpi = DesktopCapture.PerMonitorDpi();   // physical pixels, like the click
                try
                {
                    Thread.Sleep(60);   // let the app move focus to what was clicked
                    if (Volatile.Read(ref textProbeGeneration) != generation) return;
                    IntPtr window = GetForegroundWindow();
                    bool text = window != IntPtr.Zero && IsTextInput(AutomationElement.FocusedElement, screen);
                    if (Volatile.Read(ref textProbeGeneration) == generation)
                        Interlocked.Exchange(ref observedTextWindow, text ? window : NotText);
                }
                catch (Exception e) { Debug.WriteLine(e.Message); }
                finally { DesktopCapture.RestoreDpi(dpi); }
            });
        }

        // The focused element is something you type into (not read-only, not a whole web page) and the click was on it.
        static bool IsTextInput(AutomationElement element, Point click)
        {
            if (element == null) return false;
            AutomationElement.AutomationElementInformation info = element.Current;
            if (!info.IsEnabled || !info.IsKeyboardFocusable) return false;
            System.Windows.Rect r = info.BoundingRectangle;
            if (r.IsEmpty || click.X < r.Left - 4 || click.X > r.Right + 4 || click.Y < r.Top - 4 || click.Y > r.Bottom + 4) return false;
            object pattern;
            bool hasValue = element.TryGetCurrentPattern(ValuePattern.Pattern, out pattern);
            bool readOnly = hasValue && ((ValuePattern)pattern).Current.IsReadOnly;
            ControlType type = info.ControlType;
            if (type == ControlType.Edit) return !readOnly;
            // documents: editors (Notepad, Word) say they're writable; a browser page says read-only
            if (type == ControlType.Document) return hasValue && !readOnly;
            return false;
        }

        internal void SyncKeyboard(VrDashboard keyboard)
        {
            IntPtr window = Interlocked.Exchange(ref observedTextWindow, IntPtr.Zero);
            if (window == NotText) CloseKeyboard(keyboard);
            else if (window != IntPtr.Zero && window == GetForegroundWindow()) OpenKeyboard(keyboard);
            // just after the Windows key: keep typing into Start (or what it opened)
            if (KeyboardOpen && Stopwatch.GetTimestamp() < followForegroundUntil)
            {
                IntPtr now = GetForegroundWindow();
                if (now != IntPtr.Zero) keyboardWindow = now;
            }
            if (KeyboardOpen && (!keyboard.DesktopKeyboardFocused || keyboardWindow != GetForegroundWindow())) CloseKeyboard(keyboard);
        }

        internal void CloseKeyboard(VrDashboard keyboard)
        {
            Interlocked.Increment(ref textProbeGeneration);
            Interlocked.Exchange(ref observedTextWindow, IntPtr.Zero);
            if (keyboardWindow == IntPtr.Zero) return;
            keyboardWindow = IntPtr.Zero;
            barDrawn = null;
            if (keyboard.DesktopKeyboardFocused) keyboard.BlurText();
        }

        // Win+Tab: Windows' Task View, to pick a window or desktop
        static void TaskView()
        {
            const uint Extended = 1, Up = 2;
            byte win = (byte)MapVirtualKey(0x5B, 0), tab = (byte)MapVirtualKey(0x09, 0);
            keybd_event(0x5B, win, Extended, UIntPtr.Zero);
            keybd_event(0x09, tab, 0, UIntPtr.Zero);
            keybd_event(0x09, tab, Up, UIntPtr.Zero);
            keybd_event(0x5B, win, Extended | Up, UIntPtr.Zero);
        }

        void Type(string value, bool control)
        {
            if (keyboardWindow == IntPtr.Zero || GetForegroundWindow() != keyboardWindow) return;
            if (value == "win")
            {
                // the Windows key (Start); the keyboard stays open and types into whatever opens next
                const uint Extended = 1, Up = 2;
                byte scan = (byte)MapVirtualKey(0x5B, 0);
                keybd_event(0x5B, scan, Extended, UIntPtr.Zero);
                keybd_event(0x5B, scan, Extended | Up, UIntPtr.Zero);
                followForegroundUntil = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 2;
                return;
            }
            byte key = 0;
            switch (value)
            {
                case "backspace": key = 8; break;
                case "tab": key = 9; break;
                case "enter": key = 13; break;
                case "home": key = 36; break;
                case "end": key = 35; break;
                case "left": key = 37; break;
                case "right": key = 39; break;
                case "delete": key = 46; break;
            }
            if (control && value.Length == 1 && char.IsLetter(value[0])) key = (byte)char.ToUpperInvariant(value[0]);
            if (key != 0)
            {
                if (control) Key(17, false);
                Key(key, false);
                Key(key, true);
                if (control) Key(17, true);
            }
            else if (!control && value.Length != 0)
            {
                var events = new Input[value.Length * 2];
                for (int i = 0; i < value.Length; i++)
                {
                    events[i * 2] = Unicode(value[i], 4);
                    events[i * 2 + 1] = Unicode(value[i], 6);
                }
                SendInput(events.Length, events, Marshal.SizeOf(typeof(Input)));
            }
        }

        static Input Unicode(char c, uint flags)
        {
            return new Input { Type = 1, Data = new InputData { Key = new KeyInput { Scan = c, Flags = flags } } };
        }

        // ---- stopping
        // Nothing shows the desktop any more: stop capturing and hide the cursor and toolbar (overlays are kept).
        internal void StopCapture()
        {
            if (shortTimer) { timeEndPeriod(1); shortTimer = false; }
            EndDrag();
            ReleaseMouse();
            HideCursor();
            ResetDashboardAlpha();
            if (bar != 0) OpenVR.Overlay.HideOverlay(bar);
            barDrawn = null; barHover = barPressed = null;
            laserOnFooter = false;
            pendingCommand = Command.None;
            if (footerHeight != 0) { footerHeight = 0; capture.SetFooter(null, 0, RectangleF.Empty); }
            mouseScale = Size.Empty;
            statsSince = 0;
            if (target == 0 && capturedId == null) return;
            capture.Release();
            capturedId = null;
            target = 0;
            scaledFor = Size.Empty;
            nextFrame = nextMonitorCheck = 0;
        }

        // the OSC Stats menu is never see-through
        void ResetDashboardAlpha()
        {
            if (alphaTarget == 0) return;
            try { OpenVR.Overlay.SetOverlayAlpha(alphaTarget, 1); } catch { }
            alphaTarget = 0; alphaApplied = 1;
        }

        // SteamVR is going away: its overlays are destroyed with the connection.
        internal void DestroyOverlays()
        {
            StopCapture();
            ulong[] handles = { GameHandle, cursorOverlay, bar };
            foreach (ulong h in handles) if (h != 0) try { OpenVR.Overlay.DestroyOverlay(h); } catch { }
            GameHandle = cursorOverlay = bar = 0;
            GameVisible = cursorShown = false;
            cursorIcon = IntPtr.Zero;
            barSize = Size.Empty;
            cursorTexture.Dispose(); barTexture.Dispose();
            monitors = new DesktopMonitor[0];
            nextMonitorCheck = 0;
        }

        // A small monitor: screen, neck and foot. Used by the menu header button, the toolbar and the desktop app.
        internal static void DrawMonitorGlyph(Graphics g, RectangleF r, Color color)
        {
            SmoothingMode previous = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float screenHeight = r.Height * .72f;
            using (var pen = new Pen(color, Math.Max(1.4f, r.Height / 11f)))
            using (var screenPath = Theme.Round(new RectangleF(r.X, r.Y, r.Width, screenHeight), Math.Max(1.5f, r.Height / 8f)))
            {
                g.DrawPath(pen, screenPath);
                float cx = r.X + r.Width / 2;
                g.DrawLine(pen, cx, r.Y + screenHeight, cx, r.Bottom - pen.Width / 2);
                g.DrawLine(pen, cx - r.Width * .24f, r.Bottom - pen.Width / 2, cx + r.Width * .24f, r.Bottom - pen.Width / 2);
            }
            g.SmoothingMode = previous;
        }

        public void Dispose()
        {
            ReleaseMouse();
            if (shortTimer) { timeEndPeriod(1); shortTimer = false; }
            capture.Dispose();
            cursorTexture.Dispose();
            barTexture.Dispose();
            barFont.Dispose();
            statsFont.Dispose();
        }
    }
}
