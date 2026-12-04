using System;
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
    internal sealed class VrDesktop : IDisposable
    {
        internal static readonly RectangleF ReturnButton = new RectangleF(22, 9, 150, 40);
        internal static readonly RectangleF KeyboardButton = new RectangleF(184, 9, 150, 40);
        internal static readonly RectangleF PinButton = new RectangleF(346, 9, 190, 40);
        const int ToolbarHeight = 58;
        const uint LeftDown = 0x02, LeftUp = 0x04, RightDown = 0x08, RightUp = 0x10;
        readonly OverlayTexture texture = new OverlayTexture();
        readonly Font font = new Font("Segoe UI Semibold", 18, GraphicsUnit.Pixel);
        readonly Stopwatch clock = Stopwatch.StartNew();
        Bitmap frame, supersampled;
        Rectangle screen;
        RectangleF viewport;
        Screen[] monitors;
        string monitorName;
        int monitorIndex;
        internal Action<string> MonitorChanged;
        IntPtr keyboardWindow;
        IntPtr observedTextWindow;
        int textProbeRunning, textProbeGeneration;
        long nextFrame;
        long nextScreenCheck;
        uint heldButtons;
        float verticalWheel, horizontalWheel;
        bool overDesktop;
        internal bool SettingsView = true;
        internal bool Pinned;
        internal ulong GameHandle;
        internal bool GameVisible;
        internal bool KeyboardOpen { get { return keyboardWindow != IntPtr.Zero; } }
        internal bool WantsFrame(bool dashboard) { return dashboard ? !SettingsView : GameVisible; }
        internal int WaitForFrame()
        {
            return (int)Math.Ceiling(Math.Max(0, nextFrame - clock.ElapsedTicks) * 1000.0 / Stopwatch.Frequency);
        }

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr destination, int x, int y, int width, int height,
            IntPtr source, int srcX, int srcY, int srcWidth, int srcHeight, uint operation);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
        [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr process);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
        [DllImport("user32.dll")] static extern int SendInput(int count, Input[] inputs, int size);
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);
        bool shortTimer;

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

        internal void Draw(ulong handle, bool inDashboard, Config config, int refreshRate)
        {
            long now = clock.ElapsedTicks;
            if (now < nextFrame || handle == 0) return;
            long period = Stopwatch.Frequency / refreshRate;
            nextFrame = Math.Max(nextFrame + period, now);
            if (frame == null)
            {
                shortTimer = timeBeginPeriod(1) == 0;
                nextScreenCheck = 0;
            }
            var profile = config.OverlayProfiles[OverlayRenderProfile.Desktop];
            Size output = new Size(VrDashboard.W * profile.Resolution / 100, VrDashboard.H * profile.Resolution / 100);
            Resize(ref frame, output);
            // Keep the high-sample intermediate within a 4K-class upload budget.
            double sampleScale = Math.Min(Math.Sqrt(Math.Max(1, profile.Samples)), Math.Max(1, 3840.0 / output.Width));
            if (sampleScale > 1) Resize(ref supersampled, new Size((int)(output.Width * sampleScale), (int)(output.Height * sampleScale)));
            else Free(ref supersampled);
            Bitmap target = supersampled ?? frame;
            if (now >= nextScreenCheck)
            {
                RefreshMonitors(config.DesktopMonitor);
                nextScreenCheck = now + Stopwatch.Frequency;
            }
            DrawFrame(target, inDashboard, profile.Samples);
            if (supersampled != null)
            {
                using (var g = Graphics.FromImage(frame))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(supersampled, new Rectangle(Point.Empty, output));
                }
            }
            texture.Upload(handle, frame);
        }

        void DrawFrame(Bitmap target, bool inDashboard, int samples)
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
                        SetStretchBltMode(dest, samples == 0 ? 3 : 4);
                        StretchBlt(dest, (int)(viewport.X * scale), (int)(viewport.Y * scale),
                            (int)(viewport.Width * scale), (int)(viewport.Height * scale),
                            source, screen.X, screen.Y, screen.Width, screen.Height, 0x40CC0020);
                    }
                    finally { g.ReleaseHdc(dest); ReleaseDC(IntPtr.Zero, source); }
                }
                g.ScaleTransform(scale, scale);
                DrawToolbar(g, inDashboard);
                Point pointer = Cursor.Position;
                if (screen.Contains(pointer))
                {
                    float x = viewport.X + (pointer.X - screen.X) * viewport.Width / screen.Width;
                    float y = viewport.Y + (pointer.Y - screen.Y) * viewport.Height / screen.Height;
                    g.FillEllipse(Brushes.Black, x - 4, y - 4, 8, 8);
                    g.FillEllipse(Brushes.White, x - 2, y - 2, 4, 4);
                }
            }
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
        }

        static RectangleF MonitorButton(bool inDashboard)
        {
            return new RectangleF(inDashboard ? 548 : 346, 9, 180, 40);
        }

        void RefreshMonitors(string preferred)
        {
            monitors = Screen.AllScreens;
            Array.Sort(monitors, (a, b) => a.Primary != b.Primary ? (a.Primary ? -1 : 1) :
                StringComparer.OrdinalIgnoreCase.Compare(a.DeviceName, b.DeviceName));
            if (monitors.Length == 0) return;
            string wanted = monitorName ?? preferred;
            monitorIndex = Math.Max(0, Array.FindIndex(monitors, m => m.DeviceName == wanted));
            screen = monitors[monitorIndex].Bounds;
            viewport = Fit(screen.Size);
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
            const int height = VrDashboard.H - ToolbarHeight;
            float scale = Math.Min(VrDashboard.W / (float)source.Width, height / (float)source.Height);
            float w = source.Width * scale, h = source.Height * scale;
            return new RectangleF((VrDashboard.W - w) / 2, ToolbarHeight + (height - h) / 2, w, h);
        }

        bool Move(float x, float y)
        {
            if (!viewport.Contains(x, y))
            {
                if (heldButtons == 0 || viewport.IsEmpty) return false;
                x = Math.Max(viewport.Left, Math.Min(viewport.Right - 0.01f, x));
                y = Math.Max(viewport.Top, Math.Min(viewport.Bottom - 0.01f, y));
            }
            return SetCursorPos(screen.X + (int)((x - viewport.X) * screen.Width / viewport.Width),
                screen.Y + (int)((y - viewport.Y) * screen.Height / viewport.Height));
        }

        internal void Event(VREvent_t ev, bool dashboard, VrDashboard keyboard)
        {
            float x = ev.data.mouse.x, y = VrDashboard.H - ev.data.mouse.y;
            switch ((EVREventType)ev.eventType)
            {
                case EVREventType.VREvent_MouseMove: overDesktop = Move(x, y); break;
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
                        SettingsView = true;
                        if (!dashboard) Pinned = false;
                        CloseKeyboard(keyboard);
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
                        monitorName = monitors[monitorIndex].DeviceName;
                        screen = monitors[monitorIndex].Bounds;
                        viewport = Fit(screen.Size);
                        overDesktop = false;
                        nextFrame = 0;
                        if (MonitorChanged != null) MonitorChanged(monitorName);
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
                    ReleaseMouse();
                    break;
            }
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
            if (frame == null) return;
            Free(ref frame);
            Free(ref supersampled);
            texture.Dispose();
            nextFrame = 0;
        }

        public void Dispose()
        {
            ReleaseMouse();
            StopCapture();
            font.Dispose();
        }
    }
}
