// Reads "Latency: 68 ms (VR)" from the Virtual Desktop Streamer's About tab with Windows' built-in OCR.
// VD doesn't share this number any other way (no API, no file, and its memory is protected).
// Only reads while the Streamer window is open on screen (not minimized to the tray); VD's window is
// never touched. Uses Windows.Graphics.Capture, so other windows on top don't matter.
// Captures stay in memory and are never saved. (C# 5)
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Windows.Foundation;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace OscStats
{
    public static class VdOcr
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);

        [ComImport, Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMemoryBufferByteAccess
        {
            void GetBuffer(out IntPtr data, out uint capacity);
        }

        static OcrEngine engine;
        static IDirect3DDevice captureDevice;
        static int captureUses;
        static readonly Regex Value = new Regex(@"\b(\d{1,4})\s*ms\b\s*(\((\w+)\))?", RegexOptions.IgnoreCase);
        public static string LastProblem;

        static IntPtr FindWindow()
        {
            Process[] ps = Process.GetProcessesByName("VirtualDesktop.Streamer");
            IntPtr hwnd = IntPtr.Zero;
            foreach (Process p in ps) { if (hwnd == IntPtr.Zero) hwnd = p.MainWindowHandle; p.Dispose(); }
            return hwnd;
        }

        // Returns latency in ms (and mode like "VR"), or null when the window isn't on screen / can't be read.
        public static int? Read(out string mode)
        {
            mode = null;
            IntPtr hwnd = FindWindow();
            if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd))
            {
                ReleaseDevice();
                LastProblem = "VD in tray";
                return null;
            }
            int w, h;
            using (SoftwareBitmap frame = CaptureWindow(hwnd, out w, out h))
            {
                if (frame != null && w > 100 && h > 100)
                    using (BitmapBuffer buffer = frame.LockBuffer(BitmapBufferAccessMode.Read))
                    using (IMemoryBufferReference reference = buffer.CreateReference())
                    using (Bitmap source = WrapPixels(buffer, reference, w, h, PixelFormat.Format32bppPArgb))
                        return Ocr(source, out mode);
            }
            using (Bitmap shot = ScreenGrab(hwnd))
            {
                if (shot == null) { LastProblem = "can't capture VD"; return null; }
                return Ocr(shot, out mode);
            }
        }

        static SoftwareBitmap CaptureWindow(IntPtr hwnd, out int w, out int h)
        {
            w = h = 0;
            if (!WindowCapture.Supported) return null;
            // Release each capture session so the Streamer can close to its tray.
            try
            {
                if (captureDevice == null) { captureDevice = WindowCapture.CreateDevice(); captureUses = 0; }
                try
                {
                    using (var capture = new WindowCapture(hwnd, captureDevice)) return capture.Grab(1500, out w, out h);
                }
                finally
                {
                    // Each capture session's frame pool is destroyed lazily by Direct3D, and nothing else runs on
                    // this device to flush it, so the old frames piled up in video memory (GBs over a long session).
                    // Trim hands them back now, and the device is rebuilt now and then for good measure.
                    try { captureDevice.Trim(); } catch { }
                    if (++captureUses >= 50) ReleaseDevice();
                }
            }
            catch (Exception e)
            {
                ReleaseDevice();
                Engine.Log("Window capture failed, using screen grab: " + e.Message);
                return null;
            }
        }

        static Bitmap ScreenGrab(IntPtr hwnd)
        {
            RECT r;
            if (!GetWindowRect(hwnd, out r) || r.R - r.L < 100 || r.B - r.T < 100) return null;
            double[,] probes = { { 0.5, 0.15 }, { 0.6, 0.25 }, { 0.5, 0.5 }, { 0.8, 0.25 }, { 0.35, 0.25 } };
            for (int i = 0; i < probes.GetLength(0); i++)
            {
                POINT p; p.X = r.L + (int)((r.R - r.L) * probes[i, 0]); p.Y = r.T + (int)((r.B - r.T) * probes[i, 1]);
                IntPtr at = WindowFromPoint(p);
                if (at == IntPtr.Zero || GetAncestor(at, 2) != hwnd) return null;
            }
            var shot = new Bitmap(r.R - r.L, r.B - r.T, PixelFormat.Format32bppRgb);
            try
            {
                using (Graphics g = Graphics.FromImage(shot)) g.CopyFromScreen(r.L, r.T, 0, 0, shot.Size);
                return shot;
            }
            catch { shot.Dispose(); throw; }
        }

        // Use a GDI view only while the WinRT reference and the bitmap lock are alive.
        static Bitmap WrapPixels(BitmapBuffer buffer, IMemoryBufferReference reference, int width, int height, PixelFormat format)
        {
            var plane = buffer.GetPlaneDescription(0);
            IntPtr pixels;
            uint capacity;
            ((IMemoryBufferByteAccess)reference).GetBuffer(out pixels, out capacity);
            if (pixels == IntPtr.Zero || plane.StartIndex < 0 || plane.Stride < width * 4L ||
                width > plane.Width || height > plane.Height ||
                plane.StartIndex + (height - 1L) * plane.Stride + width * 4L > capacity)
                throw new InvalidOperationException("Invalid capture bitmap layout.");
            return new Bitmap(width, height, plane.Stride, format, pixels + plane.StartIndex);
        }

        static int? Ocr(Bitmap source, out string mode)
        {
            mode = null;
            if (engine == null)
            {
                engine = OcrEngine.TryCreateFromUserProfileLanguages();
                if (engine == null) { LastProblem = "no Windows OCR"; return null; }
            }
            double scale = Math.Min(2, OcrEngine.MaxImageDimension / (double)Math.Max(source.Width, source.Height));
            int w = Math.Max(1, (int)(source.Width * scale)), h = Math.Max(1, (int)(source.Height * scale));
            using (var image = new SoftwareBitmap(BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Ignore))
            {
                using (BitmapBuffer buffer = image.LockBuffer(BitmapBufferAccessMode.Write))
                using (IMemoryBufferReference reference = buffer.CreateReference())
                using (Bitmap target = WrapPixels(buffer, reference, w, h, PixelFormat.Format32bppRgb))
                using (Graphics g = Graphics.FromImage(target))
                {
                    g.Clear(Color.Black); // captured pixels can be transparent; OCR wants an opaque image
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(source, 0, 0, w, h);
                }
                OcrResult res = WindowCapture.Wait(engine.RecognizeAsync(image));
                bool sawLatencyLabel = false;
                foreach (OcrLine line in res.Lines)
                {
                    if (line.Text.IndexOf("Latency", StringComparison.OrdinalIgnoreCase) >= 0) sawLatencyLabel = true;
                    Match m = Value.Match(line.Text);
                    if (m.Success)
                    {
                        mode = m.Groups[3].Success ? m.Groups[3].Value : null;
                        LastProblem = null;
                        return int.Parse(m.Groups[1].Value);
                    }
                }
                LastProblem = sawLatencyLabel ? "no latency yet" : "open About tab";
            }
            return null;
        }

        internal static void ReleaseDevice()
        {
            if (captureDevice == null) return;
            try { captureDevice.Dispose(); } catch { }
            captureDevice = null;
        }
    }
}
