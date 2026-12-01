// Captures one window's contents with Windows.Graphics.Capture (works while the window is covered or
// off-screen, but not while it's hidden or minimized). No SDK helpers needed. (C# 5)
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Security.Cryptography;

namespace OscStats
{
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphicsCaptureItemInterop
    {
        IntPtr CreateForWindow([In] IntPtr window, [In] ref Guid iid);
        IntPtr CreateForMonitor([In] IntPtr monitor, [In] ref Guid iid);
    }

    public class WindowCapture : IDisposable
    {
        [DllImport("d3d11.dll")]
        static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels,
            uint numLevels, uint sdkVersion, out IntPtr device, out int level, out IntPtr context);
        [DllImport("d3d11.dll")]
        static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

        static readonly Guid IID_IDXGIDevice = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        static readonly Guid IID_IGraphicsCaptureItem = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");

        public readonly IntPtr Hwnd;
        IDirect3DDevice device;
        GraphicsCaptureItem item;
        Direct3D11CaptureFramePool pool;
        GraphicsCaptureSession session;
        SizeInt32 poolSize;
        byte[] lastPixels; int lastW, lastH;
        public bool Closed;
        public int FramesArrived;
        public string Info { get { return item == null ? "no item" : ("item " + item.DisplayName + " " + item.Size.Width + "x" + item.Size.Height); } }

        public static bool Supported
        {
            get { try { return GraphicsCaptureSession.IsSupported(); } catch { return false; } }
        }

        public WindowCapture(IntPtr hwnd)
        {
            Hwnd = hwnd;
            IntPtr d3d, ctx; int lvl;
            int hr = D3D11CreateDevice(IntPtr.Zero, 1 /* HARDWARE */, IntPtr.Zero, 0x20 /* BGRA_SUPPORT */, IntPtr.Zero, 0, 7, out d3d, out lvl, out ctx);
            if (hr < 0) throw new Exception("D3D11CreateDevice 0x" + hr.ToString("X"));
            try
            {
                IntPtr dxgi; Guid g = IID_IDXGIDevice;
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d3d, ref g, out dxgi));
                IntPtr insp;
                try { Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out insp)); }
                finally { Marshal.Release(dxgi); }
                device = (IDirect3DDevice)Marshal.GetObjectForIUnknown(insp);
                Marshal.Release(insp);
            }
            finally { Marshal.Release(d3d); if (ctx != IntPtr.Zero) Marshal.Release(ctx); }

            IGraphicsCaptureItemInterop interop = (IGraphicsCaptureItemInterop)WindowsRuntimeMarshal.GetActivationFactory(typeof(GraphicsCaptureItem));
            Guid iid = IID_IGraphicsCaptureItem;
            IntPtr itemPtr = interop.CreateForWindow(hwnd, ref iid);
            item = (GraphicsCaptureItem)Marshal.GetObjectForIUnknown(itemPtr);
            Marshal.Release(itemPtr);
            item.Closed += delegate { Closed = true; };

            poolSize = item.Size;
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, poolSize);
            pool.FrameArrived += delegate { FramesArrived++; };
            session = pool.CreateCaptureSession(item);
            try { session.IsCursorCaptureEnabled = false; } catch { }
            try { session.IsBorderRequired = false; } catch { } // no yellow border where Windows allows it
            session.StartCapture();
        }

        static T Wait<T>(IAsyncOperation<T> op)
        {
            DateTime until = DateTime.Now.AddSeconds(5);
            while (op.Status == AsyncStatus.Started && DateTime.Now < until) Thread.Sleep(2);
            if (op.Status != AsyncStatus.Completed) throw new Exception("capture " + op.Status);
            return op.GetResults();
        }

        // Latest BGRA pixels of the window (null if nothing has been captured yet).
        // Windows only sends a new frame when the window redraws, so an unchanged window returns the last frame.
        public byte[] Grab(int waitMs, out int width, out int height)
        {
            DateTime until = DateTime.Now.AddMilliseconds(waitMs);
            Direct3D11CaptureFrame latest = null;
            while (true)
            {
                Direct3D11CaptureFrame f;
                while ((f = pool.TryGetNextFrame()) != null) { if (latest != null) latest.Dispose(); latest = f; }
                if (latest != null || lastPixels != null || DateTime.Now >= until) break;
                Thread.Sleep(15);
            }
            if (latest != null)
            {
                using (latest)
                {
                    SizeInt32 cs = latest.ContentSize;
                    if (cs.Width != poolSize.Width || cs.Height != poolSize.Height)
                    {
                        poolSize = cs;
                        pool.Recreate(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, poolSize);
                    }
                    using (SoftwareBitmap sb = Wait(SoftwareBitmap.CreateCopyFromSurfaceAsync(latest.Surface, BitmapAlphaMode.Premultiplied)))
                    {
                        int w = Math.Min(sb.PixelWidth, cs.Width), h = Math.Min(sb.PixelHeight, cs.Height);
                        Windows.Storage.Streams.Buffer buf = new Windows.Storage.Streams.Buffer((uint)(sb.PixelWidth * sb.PixelHeight * 4));
                        sb.CopyToBuffer(buf);
                        byte[] all;
                        CryptographicBuffer.CopyToByteArray(buf, out all);
                        // crop to the window's content size
                        byte[] px = new byte[w * h * 4];
                        for (int y = 0; y < h; y++) Array.Copy(all, y * sb.PixelWidth * 4, px, y * w * 4, w * 4);
                        lastPixels = px; lastW = w; lastH = h;
                    }
                }
            }
            width = lastW; height = lastH;
            return lastPixels;
        }

        public void Dispose()
        {
            try { if (session != null) session.Dispose(); } catch { }
            try { if (pool != null) pool.Dispose(); } catch { }
            try { if (device != null) device.Dispose(); } catch { }
            session = null; pool = null; device = null;
        }
    }
}
