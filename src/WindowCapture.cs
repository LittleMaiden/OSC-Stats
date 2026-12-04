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
        GraphicsCaptureItem item;
        Direct3D11CaptureFramePool pool;
        GraphicsCaptureSession session;
        volatile bool closed;

        public static bool Supported
        {
            get { try { return GraphicsCaptureSession.IsSupported(); } catch { return false; } }
        }

        internal static IDirect3DDevice CreateDevice()
        {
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
                try { return (IDirect3DDevice)Marshal.GetObjectForIUnknown(insp); }
                finally { Marshal.Release(insp); }
            }
            finally { Marshal.Release(d3d); if (ctx != IntPtr.Zero) Marshal.Release(ctx); }
        }

        internal WindowCapture(IntPtr hwnd, IDirect3DDevice device)
        {
            Hwnd = hwnd;
            try
            {
                IGraphicsCaptureItemInterop interop = (IGraphicsCaptureItemInterop)WindowsRuntimeMarshal.GetActivationFactory(typeof(GraphicsCaptureItem));
                Guid iid = IID_IGraphicsCaptureItem;
                IntPtr itemPtr = interop.CreateForWindow(hwnd, ref iid);
                try { item = (GraphicsCaptureItem)Marshal.GetObjectForIUnknown(itemPtr); }
                finally { Marshal.Release(itemPtr); }
                item.Closed += CaptureItemClosed;
                pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, item.Size);
                session = pool.CreateCaptureSession(item);
                try { session.IsCursorCaptureEnabled = false; } catch { }
                try { session.IsBorderRequired = false; } catch { } // no yellow border where Windows allows it
                session.StartCapture();
            }
            catch { Dispose(); throw; }
        }

        void CaptureItemClosed(GraphicsCaptureItem sender, object args) { closed = true; }

        internal static T Wait<T>(IAsyncOperation<T> op)
        {
            try
            {
                DateTime until = DateTime.UtcNow.AddSeconds(5);
                while (op.Status == AsyncStatus.Started && DateTime.UtcNow < until) Thread.Sleep(5);
                if (op.Status == AsyncStatus.Started)
                {
                    op.Cancel();
                    throw new TimeoutException("Windows imaging operation timed out.");
                }
                return op.GetResults();
            }
            finally { try { op.Close(); } catch { } }
        }

        // The caller owns the bitmap. Copy the surface once and leave its pixels in native memory.
        internal SoftwareBitmap Grab(int waitMs, out int width, out int height)
        {
            width = height = 0;
            DateTime until = DateTime.UtcNow.AddMilliseconds(waitMs);
            Direct3D11CaptureFrame latest = null;
            try
            {
                while (!closed)
                {
                    latest = pool.TryGetNextFrame();
                    if (latest != null || DateTime.UtcNow >= until) break;
                    Thread.Sleep(15);
                }
                if (latest == null) return null;
                SizeInt32 content = latest.ContentSize;
                SoftwareBitmap bitmap = Wait(SoftwareBitmap.CreateCopyFromSurfaceAsync(latest.Surface, BitmapAlphaMode.Premultiplied));
                width = Math.Min(bitmap.PixelWidth, content.Width);
                height = Math.Min(bitmap.PixelHeight, content.Height);
                return bitmap;
            }
            finally { if (latest != null) latest.Dispose(); }
        }

        public void Dispose()
        {
            try { if (item != null) item.Closed -= CaptureItemClosed; } catch { }
            try { if (session != null) session.Dispose(); } catch { }
            try { if (pool != null) pool.Dispose(); } catch { }
            session = null; pool = null; item = null;
        }
    }
}
