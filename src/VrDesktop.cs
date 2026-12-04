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
using System.Windows.Forms;
using Valve.VR;

namespace OscStats
{
    internal struct DesktopResourceBudgets
    {
        internal static readonly string[] Keys = { "cpu", "gpu", "vram", "ram" };
        internal static readonly string[] Labels = { "CPU", "GPU", "VRAM", "RAM" };
        internal static readonly DesktopResourceBudgets Unlimited = new DesktopResourceBudgets(100, 100, 100, 100);
        internal readonly double Cpu, Gpu, Vram, Ram;

        internal DesktopResourceBudgets(double cpu, double gpu, double vram, double ram)
        {
            Cpu = Percent(cpu); Gpu = Percent(gpu); Vram = Percent(vram); Ram = Percent(ram);
        }

        internal double this[int index] { get { return index == 0 ? Cpu : index == 1 ? Gpu : index == 2 ? Vram : Ram; } }
        internal static double Percent(double value) { return double.IsNaN(value) ? 100 : Math.Max(.1, Math.Min(100, value)); }

        // Two 32-bit upload textures, or one 32-bit CPU bitmap plus its conversion surface.
        internal static long SurfaceBytes(Size size) { return (long)size.Width * size.Height * 8; }

        internal static long MemoryLimit(long capacity, double percent)
        {
            if (percent >= 100) return long.MaxValue;
            return (long)((capacity > 0 ? capacity : 128L * 1024 * 1024) * percent / 100.0);
        }

        internal static Size FitSurface(Size requested, long bytes)
        {
            if (SurfaceBytes(requested) <= bytes) return requested;
            double factor = Math.Sqrt(Math.Max(8, bytes) / (double)SurfaceBytes(requested));
            return new Size(Math.Max(1, (int)Math.Floor(requested.Width * factor)), Math.Max(1, (int)Math.Floor(requested.Height * factor)));
        }

        internal static double GpuRate(double factor, double? observed, double limit)
        {
            if (limit >= 100) return 1;
            if (!observed.HasValue) return Math.Max(.01, limit / 100);
            if (observed.Value > limit) return Math.Max(.01, factor * limit / observed.Value);
            if (observed.Value < limit * .9) return Math.Min(1, factor * 1.15 + .01);
            return factor;
        }
    }

    internal struct MonitorRenderSettings
    {
        internal const string All = "all";
        internal static readonly int[] Inputs = { 0, 25, 50, 75, 100 };
        internal static readonly int[] Outputs = { 0, 50, 75, 100, 150, 200 };
        internal readonly int Capture, Output;

        internal MonitorRenderSettings(int capture, int output)
        {
            Capture = Array.IndexOf(Inputs, capture) >= 0 ? capture : 0;
            Output = Array.IndexOf(Outputs, output) >= 0 ? output : 0;
        }

        internal static MonitorRenderSettings From(Dictionary<string, object> settings)
        {
            return new MonitorRenderSettings(Percent(settings, "capturePercent"), Percent(settings, "outputPercent"));
        }

        static int Percent(Dictionary<string, object> values, string key)
        {
            object saved;
            int number;
            return values != null && values.TryGetValue(key, out saved) && int.TryParse(Convert.ToString(saved), out number) ? number : 0;
        }

        internal static Size Scale(Size native, int percent)
        {
            int value = percent == 0 ? 100 : percent;
            return new Size((int)Math.Ceiling(native.Width * value / 100.0), (int)Math.Ceiling(native.Height * value / 100.0));
        }

        internal static Size OutputSize(int percent) { return Scale(new Size(VrDashboard.W, VrDashboard.H), percent); }

        internal static string ScaleLabel(Size native, int percent)
        {
            Size pixel = Scale(native, percent);
            return percent + "% · " + pixel.Width + " × " + pixel.Height;
        }

        internal static string[] CaptureLabels(Size monitor, bool all)
        {
            string[] labels = Array.ConvertAll(Inputs, p => all ? (p == 100 ? "100% · Native per display" : p + "% per display") : ScaleLabel(monitor, p));
            labels[0] = all ? "Default · Native per display" : "Default · " + ScaleLabel(monitor, 100);
            return labels;
        }

        internal static string[] OutputLabels(int defaultScale)
        {
            var baseSize = new Size(VrDashboard.W, VrDashboard.H);
            string[] labels = Array.ConvertAll(Outputs, p => ScaleLabel(baseSize, p));
            labels[0] = "Default · " + ScaleLabel(baseSize, defaultScale);
            return labels;
        }
    }

    internal sealed class DesktopDisplay
    {
        internal readonly string Id, Name;
        internal readonly Size Size;
        internal DesktopDisplay(string id, string name, Size size) { Id = id; Name = name; Size = size; }
        public override string ToString() { return Name; }
    }

    internal sealed class VrDesktop : IDisposable
    {
        internal static readonly bool Available = false;
        internal static readonly RectangleF ReturnButton = new RectangleF(22, 9, 150, 40);
        internal static readonly RectangleF KeyboardButton = new RectangleF(184, 9, 150, 40);
        internal static readonly RectangleF PinButton = new RectangleF(346, 9, 190, 40);
        const int ToolbarHeight = 58;
        const int PerformanceHeight = 33;
        const string AllMonitors = MonitorRenderSettings.All;
        const uint LeftDown = 0x02, LeftUp = 0x04, RightDown = 0x08, RightUp = 0x10;
        readonly OverlayTexture texture = new OverlayTexture();
        readonly Font font = new Font("Segoe UI Semibold", 18, GraphicsUnit.Pixel);
        readonly Stopwatch clock = Stopwatch.StartNew();
        Bitmap frame, supersampled;
        readonly Dictionary<string, Bitmap> captureBuffers = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        Rectangle screen;
        RectangleF viewport;
        Screen[] monitors;
        Rectangle[] monitorBounds = new Rectangle[0];
        string monitorName;
        int monitorIndex;
        internal Action<string> MonitorChanged;
        internal Action<bool> PerformanceChanged;
        bool? performanceOverride;
        bool performanceVisible, showAllMonitors;
        string usageText = "";
        long performanceSince;
        int framesMeasured;
        string measuredFps = "—";
        IntPtr keyboardWindow;
        IntPtr observedTextWindow;
        int textProbeRunning, textProbeGeneration;
        long nextFrame;
        long physicalMemory, captureBudget = long.MaxValue;
        double? reportedGpu;
        double gpuRate = 1, gpuBudget = 100;
        double cpuSecondsPerFrame;
        long nextGpuBudgetSample;
        long nextScreenCheck;
        uint heldButtons;
        float verticalWheel, horizontalWheel;
        bool overDesktop;
        PointF pointerPosition, pointerTarget;
        Point lastPointerPixel, cursorHotspot;
        IntPtr lastCursorIcon;
        Color cursorAccent;
        Bitmap tintedCursor;
        long pointerTime;
        bool pointerTracked;
        internal bool SettingsView = true;
        internal bool Pinned;
        internal ulong GameHandle;
        internal bool GameVisible;
        internal bool KeyboardOpen { get { return keyboardWindow != IntPtr.Zero; } }
        internal bool WantsFrame(bool dashboard) { return dashboard ? !SettingsView : GameVisible; }
        internal double MillisecondsUntilFrame()
        {
            return Math.Max(0, nextFrame - clock.ElapsedTicks) * 1000.0 / Stopwatch.Frequency;
        }

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr previous);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr destination, int x, int y, int width, int height,
            IntPtr source, int srcX, int srcY, int srcWidth, int srcHeight, uint operation);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);
        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon,
            int width, int height, uint step, IntPtr brush, uint flags);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
        [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr process);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
        [DllImport("user32.dll")] static extern int SendInput(int count, Input[] inputs, int size);
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll")] static extern bool GetThreadTimes(IntPtr thread, out long created, out long exited, out long kernel, out long user);
        bool shortTimer;

        [StructLayout(LayoutKind.Sequential)] struct CursorInfo
        {
            internal int Size, Flags;
            internal IntPtr Icon;
            internal Point Position;
        }
        [StructLayout(LayoutKind.Sequential)] struct IconInfo
        {
            internal int IsIcon, HotspotX, HotspotY;
            internal IntPtr Mask, Color;
        }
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
        [StructLayout(LayoutKind.Sequential)] struct KeyInput
        {
            internal ushort VirtualKey, Scan;
            internal uint Flags, Time;
            internal UIntPtr Extra;
        }
        [StructLayout(LayoutKind.Sequential)] struct MouseInput
        {
            internal int X, Y;
            internal uint Data, Flags, Time;
            internal UIntPtr Extra;
        }

        internal void Draw(ulong handle, bool inDashboard, Config config, int refreshRate, DesktopResourceBudgets budgets)
        {
            if (!Available) return;
            long now = clock.ElapsedTicks;
            if (now < nextFrame || handle == 0) return;
            Thread thread = config.DesktopRenderBoost ? Thread.CurrentThread : null;
            ThreadPriority previous = thread == null ? ThreadPriority.Normal : thread.Priority;
            bool raised = thread != null && previous < ThreadPriority.AboveNormal;
            double cpuBudget = budgets.Cpu;
            long startCpu = cpuBudget < 100 ? ThreadCpuTime() : 0;
            if (raised) thread.Priority = ThreadPriority.AboveNormal;
            try { DrawFrameAt(handle, inDashboard, config, refreshRate, now, budgets); }
            finally { if (raised) thread.Priority = previous; }
            if (cpuBudget < 100)
            {
                long endCpu = ThreadCpuTime();
                double used = startCpu >= 0 && endCpu >= startCpu
                    ? (endCpu - startCpu) / (double)TimeSpan.TicksPerSecond
                    : (clock.ElapsedTicks - now) / (double)Stopwatch.Frequency;
                cpuSecondsPerFrame = cpuSecondsPerFrame == 0 ? used : cpuSecondsPerFrame * .8 + used * .2;
                nextFrame = Math.Max(nextFrame, now + (long)(cpuSecondsPerFrame * Stopwatch.Frequency * 100 / cpuBudget));
            }
        }

        static long ThreadCpuTime()
        {
            long created, exited, kernel, user;
            return GetThreadTimes(GetCurrentThread(), out created, out exited, out kernel, out user) ? kernel + user : -1;
        }

        void DrawFrameAt(ulong handle, bool inDashboard, Config config, int refreshRate, long now, DesktopResourceBudgets budgets)
        {
            double gpuLimit = budgets.Gpu;
            if (gpuLimit != gpuBudget) { gpuRate = 1; gpuBudget = gpuLimit; nextGpuBudgetSample = 0; }
            if (now >= nextGpuBudgetSample)
            {
                gpuRate = DesktopResourceBudgets.GpuRate(gpuRate, reportedGpu, gpuLimit);
                nextGpuBudgetSample = now + Stopwatch.Frequency;
            }
            long period = (long)(Stopwatch.Frequency / (refreshRate * gpuRate));
            nextFrame = nextFrame == 0 ? now + period : Math.Max(nextFrame + period, now);
            if (frame == null)
            {
                shortTimer = timeBeginPeriod(1) == 0;
                nextScreenCheck = 0;
            }
            bool showPerformance = performanceOverride ?? config.DesktopPerformance;
            if (performanceVisible != showPerformance)
            {
                performanceVisible = showPerformance;
                UpdateCaptureBounds();
                pointerTracked = false;
                ResetPerformance(now);
            }
            if (now >= nextScreenCheck)
            {
                RefreshMonitors(config.DesktopMonitor);
                nextScreenCheck = now + Stopwatch.Frequency;
            }
            var profile = config.OverlayProfiles[OverlayRenderProfile.Desktop];
            string display = showAllMonitors ? AllMonitors : monitors != null && monitors.Length > 0 ? monitors[monitorIndex].DeviceName : "";
            MonitorRenderSettings settings = config.MonitorRendering(display);
            Size output = MonitorRenderSettings.OutputSize(settings.Output == 0 ? profile.Resolution : settings.Output);
            double ramPercent = budgets.Ram, vramPercent = budgets.Vram;
            if (ramPercent < 100 && physicalMemory == 0) physicalMemory = CpuRamSampler.PhysicalMemoryBytes();
            long ram = DesktopResourceBudgets.MemoryLimit(physicalMemory, ramPercent);
            long vram = vramPercent < 100 ? DesktopResourceBudgets.MemoryLimit(OverlayTexture.VideoMemoryBytes(), vramPercent) : long.MaxValue;
            output = DesktopResourceBudgets.FitSurface(output, Math.Min(ram, vram));
            // Keep the high-sample intermediate within a 4K-class upload budget.
            double sampleScale = Math.Min(Math.Sqrt(Math.Max(1, profile.Samples)), Math.Max(1, 3840.0 / output.Width));
            long spareRam = ram - DesktopResourceBudgets.SurfaceBytes(output);
            var aaSize = new Size((int)(output.Width * sampleScale), (int)(output.Height * sampleScale));
            bool useSupersampling = sampleScale > 1 && DesktopResourceBudgets.SurfaceBytes(aaSize) <= spareRam;
            if (useSupersampling) spareRam -= DesktopResourceBudgets.SurfaceBytes(aaSize);
            if (supersampled != null && (!useSupersampling || supersampled.Size != aaSize)) Free(ref supersampled);
            captureBudget = ram == long.MaxValue ? long.MaxValue : spareRam;
            if (captureBudget != long.MaxValue && CaptureBytes() > captureBudget) ClearCaptureBuffers();
            Resize(ref frame, output);
            if (useSupersampling)
            {
                Resize(ref supersampled, aaSize);
            }
            Bitmap target = supersampled ?? frame;
            AdvancePointer(now);
            DrawFrame(target, inDashboard, profile.Samples != 0 || settings.Output != 0, config);
            if (supersampled != null)
            {
                using (var g = Graphics.FromImage(frame))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(supersampled, new Rectangle(Point.Empty, output));
                }
            }
            texture.SetDesktopBoost(config.DesktopRenderBoost);
            texture.Upload(handle, frame);
            if (performanceVisible)
            {
                if (performanceSince == 0) ResetPerformance(now);
                framesMeasured++;
                long elapsed = now - performanceSince;
                if (elapsed >= Stopwatch.Frequency)
                {
                    measuredFps = (framesMeasured * (double)Stopwatch.Frequency / elapsed).ToString("0");
                    framesMeasured = 0; performanceSince = now;
                }
            }
        }

        void ResetPerformance(long now)
        {
            performanceSince = now; framesMeasured = 0; measuredFps = "—";
        }

        internal void UpdateUsage(DashState state)
        {
            reportedGpu = state.AppGpu;
            usageText = "OSC Stats   CPU " + DashState.ResourceValue(state.AppCpu, false) +
                "   ·   GPU " + DashState.ResourceValue(state.AppGpu, false) +
                "   ·   VRAM " + DashState.ResourceValue(state.AppVram, true) +
                "   ·   RAM " + DashState.ResourceValue(state.AppRam, true);
        }

        internal void InvalidateSchedule() { nextFrame = 0; nextGpuBudgetSample = 0; cpuSecondsPerFrame = 0; }

        static void SetCaptureFilter(IntPtr dc, bool highQuality)
        {
            SetStretchBltMode(dc, highQuality ? 4 : 3);
            if (highQuality) SetBrushOrgEx(dc, 0, 0, IntPtr.Zero);
        }

        void DrawFrame(Bitmap target, bool inDashboard, bool highQuality, Config config)
        {
            using (Graphics g = Graphics.FromImage(target))
            {
                g.Clear(Color.FromArgb(18, 21, 30));
                float scale = target.Width / (float)VrDashboard.W;
                IntPtr source = GetDC(IntPtr.Zero);
                if (source != IntPtr.Zero)
                {
                    IntPtr dest = g.GetHdc();
                    try
                    {
                        SetCaptureFilter(dest, highQuality);
                        if (showAllMonitors)
                        {
                            int combinedCapture = config.MonitorRendering(AllMonitors).Capture;
                            for (int i = 0; i < monitorBounds.Length; i++)
                            {
                                string id = monitors[i].DeviceName;
                                int capture = config.MonitorRendering(id).Capture;
                                CopyMonitor(dest, source, monitorBounds[i], scale, id, capture == 0 ? combinedCapture : capture);
                            }
                        }
                        else if (!screen.IsEmpty)
                        {
                            string id = monitors[monitorIndex].DeviceName;
                            CopyMonitor(dest, source, screen, scale, id, config.MonitorRendering(id).Capture);
                        }
                    }
                    finally { g.ReleaseHdc(dest); ReleaseDC(IntPtr.Zero, source); }
                }
                DrawWindowsCursor(g, scale, Theme.FromHex(config.ColAccent, Color.Teal));
                g.ScaleTransform(scale, scale);
                DrawToolbar(g, inDashboard);
            }
        }

        void CopyMonitor(IntPtr dest, IntPtr source, Rectangle monitor, float scale, string id, int capture)
        {
            if (screen.IsEmpty || monitor.IsEmpty) return;
            float xScale = viewport.Width / screen.Width, yScale = viewport.Height / screen.Height;
            int x = (int)Math.Round((viewport.X + (monitor.Left - screen.Left) * xScale) * scale);
            int y = (int)Math.Round((viewport.Y + (monitor.Top - screen.Top) * yScale) * scale);
            int right = (int)Math.Round((viewport.X + (monitor.Right - screen.Left) * xScale) * scale);
            int bottom = (int)Math.Round((viewport.Y + (monitor.Bottom - screen.Top) * yScale) * scale);
            if (right <= x || bottom <= y) return;
            Size input = MonitorRenderSettings.Scale(monitor.Size, capture);
            if (input == monitor.Size)
            {
                ReleaseCaptureBuffer(id);
                StretchBlt(dest, x, y, right - x, bottom - y, source, monitor.X, monitor.Y, monitor.Width, monitor.Height, 0x40CC0020);
                return;
            }
            Bitmap buffer;
            captureBuffers.TryGetValue(id, out buffer);
            if (captureBudget < long.MaxValue &&
                DesktopResourceBudgets.SurfaceBytes(input) > captureBudget - CaptureBytes() +
                    (buffer == null ? 0 : DesktopResourceBudgets.SurfaceBytes(buffer.Size)))
            {
                ReleaseCaptureBuffer(id);
                StretchBlt(dest, x, y, right - x, bottom - y, source, monitor.X, monitor.Y, monitor.Width, monitor.Height, 0x40CC0020);
                return;
            }
            Resize(ref buffer, input);
            captureBuffers[id] = buffer;
            using (var g = Graphics.FromImage(buffer))
            {
                IntPtr stage = g.GetHdc();
                try
                {
                    SetCaptureFilter(stage, true);
                    if (StretchBlt(stage, 0, 0, input.Width, input.Height, source, monitor.X, monitor.Y, monitor.Width, monitor.Height, 0x40CC0020))
                        StretchBlt(dest, x, y, right - x, bottom - y, stage, 0, 0, input.Width, input.Height, 0x00CC0020);
                }
                finally { g.ReleaseHdc(stage); }
            }
        }

        void ReleaseCaptureBuffer(string id)
        {
            Bitmap buffer;
            if (!captureBuffers.TryGetValue(id, out buffer)) return;
            buffer.Dispose();
            captureBuffers.Remove(id);
        }

        long CaptureBytes()
        {
            long bytes = 0;
            foreach (Bitmap buffer in captureBuffers.Values) bytes += DesktopResourceBudgets.SurfaceBytes(buffer.Size);
            return bytes;
        }

        void ClearCaptureBuffers()
        {
            foreach (Bitmap buffer in captureBuffers.Values) buffer.Dispose();
            captureBuffers.Clear();
        }

        void ReleaseInactiveCaptureBuffers()
        {
            foreach (string id in new List<string>(captureBuffers.Keys))
                if (showAllMonitors ? !Array.Exists(monitors, m => m.DeviceName == id) :
                    monitors.Length == 0 || monitors[monitorIndex].DeviceName != id)
                    ReleaseCaptureBuffer(id);
        }

        void DrawWindowsCursor(Graphics g, float scale, Color accent)
        {
            var cursor = new CursorInfo { Size = Marshal.SizeOf(typeof(CursorInfo)) };
            if (!GetCursorInfo(ref cursor) || (cursor.Flags & 1) == 0 || cursor.Icon == IntPtr.Zero ||
                !screen.Contains(cursor.Position)) return;
            if (cursor.Icon != lastCursorIcon || accent != cursorAccent)
            {
                lastCursorIcon = cursor.Icon;
                cursorAccent = accent;
                Free(ref tintedCursor);
                cursorHotspot = Point.Empty;
                IconInfo info;
                if (GetIconInfo(cursor.Icon, out info))
                {
                    cursorHotspot = new Point(info.HotspotX, info.HotspotY);
                    if (info.Mask != IntPtr.Zero) DeleteObject(info.Mask);
                    if (info.Color != IntPtr.Zero) DeleteObject(info.Color);
                }
                tintedCursor = LoadTintedCursor(cursor.Icon, accent);
            }
            float xScale = viewport.Width * scale / screen.Width, yScale = viewport.Height * scale / screen.Height;
            int x = (int)Math.Round(viewport.X * scale + (cursor.Position.X - screen.X - cursorHotspot.X) * xScale);
            int y = (int)Math.Round(viewport.Y * scale + (cursor.Position.Y - screen.Y - cursorHotspot.Y) * yScale);
            Size size = tintedCursor == null ? SystemInformation.CursorSize : tintedCursor.Size;
            int width = Math.Max(1, (int)Math.Round(size.Width * xScale));
            int height = Math.Max(1, (int)Math.Round(size.Height * yScale));
            if (tintedCursor != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(tintedCursor, new Rectangle(x, y, width, height));
            }
            else
            {
                IntPtr dest = g.GetHdc();
                try { DrawIconEx(dest, x, y, cursor.Icon, width, height, 0, IntPtr.Zero, 3); }
                finally { g.ReleaseHdc(dest); }
            }
        }

        internal static Bitmap LoadTintedCursor(IntPtr handle, Color accent)
        {
            try
            {
                using (Icon icon = Icon.FromHandle(handle))
                using (Bitmap source = icon.ToBitmap())
                {
                    var tinted = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
                    for (int y = 0; y < source.Height; y++)
                    for (int x = 0; x < source.Width; x++)
                    {
                        Color pixel = source.GetPixel(x, y);
                        if (pixel.A == 0) continue;
                        // Keep the cursor's darker edges while tinting its fill.
                        int shade = 55 + (pixel.R * 21 + pixel.G * 72 + pixel.B * 7) * 45 / 25500;
                        tinted.SetPixel(x, y, Color.FromArgb(pixel.A, accent.R * shade / 100,
                            accent.G * shade / 100, accent.B * shade / 100));
                    }
                    return tinted;
                }
            }
            catch (ArgumentException) { return null; }
            catch (ExternalException) { return null; }
        }

        void DrawToolbar(Graphics g, bool inDashboard)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            DrawButton(g, ReturnButton, inDashboard ? "Settings" : "Hide desktop");
            DrawButton(g, KeyboardButton, KeyboardOpen ? "Close keyboard" : "Keyboard");
            if (inDashboard) DrawButton(g, PinButton, Pinned ? "Unpin in game" : "Pin in game");
            string title = monitors == null || monitors.Length <= 1 ? "Monitor 1" : "Monitor " + (monitorIndex + 1) + " of " + monitors.Length;
            RectangleF monitorButton = MonitorButton(inDashboard);
            if (monitors != null && monitors.Length > 1) DrawButton(g, monitorButton, title + "  ›");
            else g.DrawString(title, font, Brushes.Gainsboro, monitorButton.X + 12, 19);
            if (monitors != null && monitors.Length > 1)
                DrawButton(g, AllMonitorsButton(inDashboard), showAllMonitors ? "Single monitor" : "View all monitors");
            DrawButton(g, PerformanceButton(inDashboard), performanceVisible ? "Performance on" : "Performance off");
            if (performanceVisible)
            {
                g.DrawLine(Pens.DimGray, 22, ToolbarHeight - 3, VrDashboard.W - 22, ToolbarHeight - 3);
                string resolution = frame == null ? "" : "   " + frame.Width + " × " + frame.Height;
                using (var singleLine = new StringFormat { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter })
                    g.DrawString("Desktop  " + measuredFps + " FPS" + resolution + "     ·     " + usageText,
                        font, Brushes.Gainsboro, new RectangleF(24, ToolbarHeight, VrDashboard.W - 48, PerformanceHeight), singleLine);
            }
        }

        static RectangleF MonitorButton(bool inDashboard)
        {
            return new RectangleF(inDashboard ? 548 : 346, 9, 180, 40);
        }

        static RectangleF AllMonitorsButton(bool inDashboard)
        {
            return new RectangleF(MonitorButton(inDashboard).Right + 12, 9, 175, 40);
        }

        static RectangleF PerformanceButton(bool inDashboard)
        {
            return new RectangleF(AllMonitorsButton(inDashboard).Right + 12, 9, 170, 40);
        }

        static Screen[] ReadMonitors()
        {
            Screen[] available = Screen.AllScreens;
            Array.Sort(available, (a, b) => a.Primary != b.Primary ? (a.Primary ? -1 : 1) :
                StringComparer.OrdinalIgnoreCase.Compare(a.DeviceName, b.DeviceName));
            return available;
        }

        internal static DesktopDisplay[] RenderDisplays()
        {
            Screen[] available = ReadMonitors();
            var displays = new List<DesktopDisplay>();
            for (int i = 0; i < available.Length; i++)
            {
                Screen display = available[i];
                Size size = display.Bounds.Size;
                displays.Add(new DesktopDisplay(display.DeviceName, "Monitor " + (i + 1) + (display.Primary ? " (primary)" : "") +
                    " · " + size.Width + " × " + size.Height, size));
            }
            if (available.Length > 1) displays.Add(new DesktopDisplay(AllMonitors, "All monitors", Size.Empty));
            return displays.ToArray();
        }

        void RefreshMonitors(string preferred)
        {
            monitors = ReadMonitors();
            monitorBounds = Array.ConvertAll(monitors, monitor => monitor.Bounds);
            string wanted = monitorName ?? preferred;
            showAllMonitors = wanted == AllMonitors && monitors.Length > 1;
            if (wanted != AllMonitors)
                monitorIndex = Math.Max(0, Array.FindIndex(monitors, m => m.DeviceName == wanted));
            else monitorIndex = Math.Min(monitorIndex, Math.Max(0, monitors.Length - 1));
            Rectangle previous = screen;
            UpdateCaptureBounds();
            if (previous != screen) pointerTracked = false;
            if (captureBuffers.Count != 0) ReleaseInactiveCaptureBuffers();
        }

        internal static Rectangle MonitorLayout(Rectangle[] bounds)
        {
            if (bounds.Length == 0) return Rectangle.Empty;
            Rectangle layout = bounds[0];
            for (int i = 1; i < bounds.Length; i++) layout = Rectangle.Union(layout, bounds[i]);
            return layout;
        }

        void UpdateCaptureBounds()
        {
            screen = showAllMonitors ? MonitorLayout(monitorBounds) :
                monitorBounds.Length == 0 ? Rectangle.Empty : monitorBounds[monitorIndex];
            viewport = FitWithToolbar(screen.Size, ToolbarHeight + (performanceVisible ? PerformanceHeight : 0));
        }

        void SelectDisplay(bool all)
        {
            showAllMonitors = all;
            monitorName = all ? AllMonitors : monitors[monitorIndex].DeviceName;
            UpdateCaptureBounds();
            if (captureBuffers.Count != 0) ReleaseInactiveCaptureBuffers();
            overDesktop = pointerTracked = false;
            nextFrame = 0;
            if (MonitorChanged != null) MonitorChanged(monitorName);
        }

        static void Resize(ref Bitmap bitmap, Size size)
        {
            if (bitmap != null && bitmap.Size == size) return;
            Free(ref bitmap);
            bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppRgb);
        }

        static void Free(ref Bitmap bitmap)
        {
            if (bitmap != null) bitmap.Dispose();
            bitmap = null;
        }

        void DrawButton(Graphics g, RectangleF bounds, string label)
        {
            using (var path = Theme.Round(bounds, 7))
            using (var fill = new SolidBrush(Color.FromArgb(45, 53, 75)))
                g.FillPath(fill, path);
            g.DrawString(label, font, Brushes.White, bounds.X + 12, bounds.Y + 10);
        }

        internal static RectangleF Fit(Size source)
        {
            return FitWithToolbar(source, ToolbarHeight);
        }

        static RectangleF FitWithToolbar(Size source, int toolbarHeight)
        {
            if (source.Width <= 0 || source.Height <= 0) return RectangleF.Empty;
            int height = VrDashboard.H - toolbarHeight;
            float scale = Math.Min(VrDashboard.W / (float)source.Width, height / (float)source.Height);
            float w = source.Width * scale, h = source.Height * scale;
            return new RectangleF((VrDashboard.W - w) / 2, toolbarHeight + (height - h) / 2, w, h);
        }

        bool Move(float x, float y, bool snap = true)
        {
            if (!viewport.Contains(x, y))
            {
                if (heldButtons == 0 || viewport.IsEmpty) { pointerTracked = false; return false; }
                x = Math.Max(viewport.Left, Math.Min(viewport.Right - 0.01f, x));
                y = Math.Max(viewport.Top, Math.Min(viewport.Bottom - 0.01f, y));
            }
            var target = new PointF(screen.X + (x - viewport.X) * screen.Width / viewport.Width,
                screen.Y + (y - viewport.Y) * screen.Height / viewport.Height);
            if (showAllMonitors && !ConstrainToMonitor(ref target, monitorBounds, heldButtons != 0))
            {
                pointerTracked = false;
                return false;
            }
            if (pointerPosition == pointerTarget) pointerTime = clock.ElapsedTicks;
            pointerTarget = target;
            if (snap || !pointerTracked)
            {
                pointerTracked = true;
                pointerPosition = pointerTarget;
                pointerTime = clock.ElapsedTicks;
                var pixel = new Point((int)Math.Floor(pointerPosition.X), (int)Math.Floor(pointerPosition.Y));
                lastPointerPixel = pixel;
                return SetCursorPos(pixel.X, pixel.Y);
            }
            return true;
        }

        internal static bool ConstrainToMonitor(ref PointF target, Rectangle[] bounds, bool snapToNearest)
        {
            PointF nearest = target;
            float best = float.PositiveInfinity;
            foreach (Rectangle monitor in bounds)
            {
                if (monitor.Contains((int)Math.Floor(target.X), (int)Math.Floor(target.Y))) return true;
                if (!snapToNearest) continue;
                float x = Math.Max(monitor.Left, Math.Min(monitor.Right - 1, target.X));
                float y = Math.Max(monitor.Top, Math.Min(monitor.Bottom - 1, target.Y));
                float dx = x - target.X, dy = y - target.Y;
                float distance = dx * dx + dy * dy;
                if (distance < best) { nearest = new PointF(x, y); best = distance; }
            }
            if (float.IsPositiveInfinity(best)) return false;
            target = nearest;
            return true;
        }

        void AdvancePointer(long now)
        {
            if (!pointerTracked || pointerPosition == pointerTarget) return;
            double elapsed = (now - pointerTime) / (double)Stopwatch.Frequency;
            pointerTime = now;
            pointerPosition = SmoothPointer(pointerPosition, pointerTarget, elapsed);
            PointF physical = pointerPosition;
            if (showAllMonitors) ConstrainToMonitor(ref physical, monitorBounds, true);
            var pixel = new Point((int)Math.Floor(physical.X), (int)Math.Floor(physical.Y));
            if (pixel == lastPointerPixel) return;
            if (SetCursorPos(pixel.X, pixel.Y)) lastPointerPixel = pixel;
        }

        internal static PointF SmoothPointer(PointF current, PointF target, double elapsedSeconds)
        {
            float dx = target.X - current.X, dy = target.Y - current.Y;
            if (dx * dx + dy * dy < 1) return target;
            float amount = (float)(1 - Math.Exp(-Math.Max(0, elapsedSeconds) / .014));
            return new PointF(current.X + dx * amount, current.Y + dy * amount);
        }

        internal bool Event(VREvent_t ev, bool dashboard, VrDashboard keyboard)
        {
            float x = ev.data.mouse.x, y = VrDashboard.H - ev.data.mouse.y;
            switch ((EVREventType)ev.eventType)
            {
                case EVREventType.VREvent_MouseMove: overDesktop = Move(x, y, false); break;
                case EVREventType.VREvent_MouseButtonDown:
                    if (Move(x, y))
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
                        Move(x, y);
                        mouse_event(right ? RightUp : LeftUp, 0, 0, 0, UIntPtr.Zero);
                        heldButtons &= ~(right ? RightDown : LeftDown);
                        if (!right && viewport.Contains(x, y)) OpenKeyboard(keyboard, false);
                    }
                    else if (!right && ReturnButton.Contains(x, y))
                    {
                        if (dashboard) SettingsView = true;
                        else Pinned = false;
                        CloseKeyboard(keyboard);
                        return !dashboard;
                    }
                    else if (!right && KeyboardButton.Contains(x, y))
                    {
                        if (KeyboardOpen) CloseKeyboard(keyboard); else OpenKeyboard(keyboard, true);
                    }
                    else if (!right && dashboard && PinButton.Contains(x, y)) Pinned = !Pinned;
                    else if (!right && MonitorButton(dashboard).Contains(x, y) && monitors != null && monitors.Length > 1)
                    {
                        CloseKeyboard(keyboard);
                        monitorIndex = (monitorIndex + 1) % monitors.Length;
                        SelectDisplay(false);
                    }
                    else if (!right && AllMonitorsButton(dashboard).Contains(x, y) && monitors != null && monitors.Length > 1)
                    {
                        CloseKeyboard(keyboard);
                        SelectDisplay(!showAllMonitors);
                    }
                    else if (!right && PerformanceButton(dashboard).Contains(x, y))
                    {
                        performanceOverride = !(performanceOverride ?? performanceVisible);
                        if (PerformanceChanged != null) PerformanceChanged(performanceOverride.Value);
                        nextFrame = 0;
                    }
                    break;
                case EVREventType.VREvent_ScrollDiscrete:
                case EVREventType.VREvent_ScrollSmooth:
                    if (!overDesktop) break;
                    Scroll(ref verticalWheel, ev.data.scroll.ydelta, 0x800);
                    Scroll(ref horizontalWheel, ev.data.scroll.xdelta, 0x1000);
                    break;
                case EVREventType.VREvent_OverlayHidden:
                    pointerTracked = false;
                    ReleaseMouse();
                    CloseKeyboard(keyboard);
                    break;
                case EVREventType.VREvent_FocusLeave:
                    overDesktop = false;
                    pointerTracked = false;
                    ReleaseMouse();
                    break;
            }
            return false;
        }

        static void Scroll(ref float pending, float delta, uint flag)
        {
            pending += delta * 120;
            int amount = (int)(pending / 120) * 120;
            if (amount == 0) return;
            pending -= amount;
            mouse_event(flag, 0, 0, unchecked((uint)amount), UIntPtr.Zero);
        }

        void OpenKeyboard(VrDashboard keyboard, bool manual)
        {
            IntPtr target = GetForegroundWindow();
            if (target == IntPtr.Zero) return;
            if (!manual)
            {
                var info = new GuiThreadInfo { Size = Marshal.SizeOf(typeof(GuiThreadInfo)) };
                if (!GetGUIThreadInfo(GetWindowThreadProcessId(target, IntPtr.Zero), ref info) || info.Caret == IntPtr.Zero)
                {
                    CloseKeyboard(keyboard);
                    ProbeText(target);
                    return;
                }
            }
            keyboardWindow = target;
            keyboard.FocusDesktopKeyboard(Type);
        }

        void ProbeText(IntPtr window)
        {
            if (Interlocked.CompareExchange(ref textProbeRunning, 1, 0) != 0) return;
            int generation = Volatile.Read(ref textProbeGeneration);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    AutomationElement element = AutomationElement.FocusedElement;
                    if (element == null || window != GetForegroundWindow()) return;
                    ControlType type = element.Current.ControlType;
                    if ((type == ControlType.Edit || type == ControlType.Document) && element.Current.IsKeyboardFocusable &&
                        Volatile.Read(ref textProbeGeneration) == generation)
                        Interlocked.Exchange(ref observedTextWindow, window);
                }
                catch (Exception e) { Debug.WriteLine(e.Message); }
                finally { Interlocked.Exchange(ref textProbeRunning, 0); }
            });
        }

        internal void SyncKeyboard(VrDashboard keyboard)
        {
            IntPtr target = Interlocked.Exchange(ref observedTextWindow, IntPtr.Zero);
            if (target != IntPtr.Zero && target == GetForegroundWindow()) OpenKeyboard(keyboard, true);
            if (KeyboardOpen && (!keyboard.DesktopKeyboardFocused || keyboardWindow != GetForegroundWindow())) CloseKeyboard(keyboard);
        }

        internal void CloseKeyboard(VrDashboard keyboard)
        {
            Interlocked.Increment(ref textProbeGeneration);
            Interlocked.Exchange(ref observedTextWindow, IntPtr.Zero);
            if (keyboardWindow == IntPtr.Zero) return;
            keyboardWindow = IntPtr.Zero;
            if (keyboard.DesktopKeyboardFocused) keyboard.BlurText();
        }

        void Type(string value, bool control)
        {
            if (keyboardWindow == IntPtr.Zero || GetForegroundWindow() != keyboardWindow) return;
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
                if (control) keybd_event(17, 0, 0, UIntPtr.Zero);
                keybd_event(key, 0, 0, UIntPtr.Zero);
                keybd_event(key, 0, 2, UIntPtr.Zero);
                if (control) keybd_event(17, 0, 2, UIntPtr.Zero);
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

        internal void ReleaseMouse()
        {
            if ((heldButtons & LeftDown) != 0) mouse_event(LeftUp, 0, 0, 0, UIntPtr.Zero);
            if ((heldButtons & RightDown) != 0) mouse_event(RightUp, 0, 0, 0, UIntPtr.Zero);
            heldButtons = 0;
        }

        internal void StopCapture()
        {
            if (shortTimer) { timeEndPeriod(1); shortTimer = false; }
            Free(ref tintedCursor);
            lastCursorIcon = IntPtr.Zero;
            if (frame == null) return;
            Free(ref frame);
            Free(ref supersampled);
            ClearCaptureBuffers();
            texture.Dispose();
            nextFrame = 0;
            gpuRate = 1; nextGpuBudgetSample = 0;
            cpuSecondsPerFrame = 0;
            ResetPerformance(0);
        }

        public void Dispose()
        {
            ReleaseMouse();
            StopCapture();
            font.Dispose();
        }
    }
}
