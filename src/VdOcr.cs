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
using System.Threading;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;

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

        static OcrEngine engine;
        static readonly Regex Value = new Regex(@"\b(\d{1,4})\s*ms\b\s*(\((\w+)\))?", RegexOptions.IgnoreCase);
        static WindowCapture capture;       // kept open while the Streamer window is open
        public static string LastProblem;

        static T Wait<T>(IAsyncOperation<T> op)
        {
            DateTime until = DateTime.Now.AddSeconds(5);
            while (op.Status == AsyncStatus.Started && DateTime.Now < until) Thread.Sleep(5);
            if (op.Status != AsyncStatus.Completed) throw new Exception("OCR " + op.Status);
            return op.GetResults();
        }

        static IntPtr FindWindow()
        {
            Process[] ps = Process.GetProcessesByName("VirtualDesktop.Streamer");
            IntPtr hwnd = IntPtr.Zero;
            foreach (Process p in ps) { if (hwnd == IntPtr.Zero) hwnd = p.MainWindowHandle; p.Dispose(); }
            return hwnd;
        }

        static void DropCapture() { if (capture != null) { capture.Dispose(); capture = null; } }

        // Returns latency in ms (and mode like "VR"), or null when the window isn't on screen / can't be read.
        public static int? Read(out string mode)
        {
            mode = null;
            IntPtr hwnd = FindWindow();
            if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd)) { DropCapture(); LastProblem = "VD in tray"; return null; }
            int w, h;
            byte[] px = CaptureOpen(hwnd, out w, out h);
            if (px == null) { LastProblem = "can't capture VD"; return null; }
            return Ocr(px, w, h, out mode);
        }

        // Window open: Windows.Graphics.Capture (works while covered); screen grab as a fallback.
        static byte[] CaptureOpen(IntPtr hwnd, out int w, out int h)
        {
            w = h = 0;
            if (WindowCapture.Supported)
            {
                // one quick capture per reading, released right away: a capture left running keeps Windows treating
                // VD's window as in use, which stopped VD's X (close to tray) from sticking
                try
                {
                    DropCapture();
                    capture = new WindowCapture(hwnd);
                    byte[] px = capture.Grab(1500, out w, out h);
                    DropCapture();
                    if (px != null && w > 100 && h > 100) return px;
                }
                catch (Exception e) { DropCapture(); Engine.Log("Window capture failed, using screen grab: " + e.Message); }
            }
            return ScreenGrab(hwnd, out w, out h);
        }

        static byte[] ScreenGrab(IntPtr hwnd, out int w, out int h)
        {
            w = h = 0;
            RECT r;
            if (!GetWindowRect(hwnd, out r) || r.R - r.L < 100 || r.B - r.T < 100) return null;
            double[,] probes = { { 0.5, 0.15 }, { 0.6, 0.25 }, { 0.5, 0.5 }, { 0.8, 0.25 }, { 0.35, 0.25 } };
            for (int i = 0; i < probes.GetLength(0); i++)
            {
                POINT p; p.X = r.L + (int)((r.R - r.L) * probes[i, 0]); p.Y = r.T + (int)((r.B - r.T) * probes[i, 1]);
                IntPtr at = WindowFromPoint(p);
                if (at == IntPtr.Zero || GetAncestor(at, 2) != hwnd) return null;
            }
            w = r.R - r.L; h = r.B - r.T;
            using (Bitmap shot = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(shot)) g.CopyFromScreen(r.L, r.T, 0, 0, shot.Size);
                BitmapData d = shot.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                byte[] px = new byte[w * h * 4];
                for (int y = 0; y < h; y++) Marshal.Copy(d.Scan0 + y * d.Stride, px, y * w * 4, w * 4);
                shot.UnlockBits(d);
                return px;
            }
        }

        static int? Ocr(byte[] px, int w, int h, out string mode)
        {
            mode = null;
            if (engine == null)
            {
                engine = OcrEngine.TryCreateFromUserProfileLanguages();
                if (engine == null) { LastProblem = "no Windows OCR"; return null; }
            }
            using (Bitmap src = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            using (Bitmap big = new Bitmap(w * 2, h * 2, PixelFormat.Format32bppArgb))
            {
                BitmapData sd = src.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                for (int y = 0; y < h; y++) Marshal.Copy(px, y * w * 4, sd.Scan0 + y * sd.Stride, w * 4);
                src.UnlockBits(sd);
                using (Graphics g = Graphics.FromImage(big))
                {
                    g.Clear(Color.Black); // captured pixels can be transparent; OCR wants an opaque image
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(src, 0, 0, big.Width, big.Height);
                }
                BitmapData d = big.LockBits(new Rectangle(0, 0, big.Width, big.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                byte[] buf = new byte[d.Stride * big.Height];
                Marshal.Copy(d.Scan0, buf, 0, buf.Length);
                big.UnlockBits(d);
                SoftwareBitmap sb = SoftwareBitmap.CreateCopyFromBuffer(CryptographicBuffer.CreateFromByteArray(buf), BitmapPixelFormat.Bgra8, big.Width, big.Height);
                OcrResult res = Wait(engine.RecognizeAsync(sb));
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

        public static void Shutdown() { DropCapture(); }
    }
}
