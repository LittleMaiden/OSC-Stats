// Uploads a bitmap to a SteamVR overlay through reusable Direct3D 11 textures (two, alternating).
// Unlike SetOverlayRaw, which hands SteamVR a new texture every time (the overlay can blank for a frame
// and flicker), SteamVR always has a finished texture to show. Falls back to SetOverlayRaw if D3D11 fails. (C# 5)
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Valve.VR;

namespace OscStats
{
    internal struct OverlayRenderProfile
    {
        internal const int Keyboard = 0, Notifications = 1, NowPlaying = 2, Calibration = 3, TwitchChat = 4, Desktop = 5, InstancePlayers = 6, Menu = 7;
        internal static readonly string[] Keys = { "keyboard", "notifications", "nowPlaying", "calibration", "twitchChat", "desktop", "instancePlayers", "menu" };
        internal static readonly string[] Labels = { "Keyboard", "Notification popups", "Now Playing", "Calibration prompts", "Twitch chat overlay", "Desktop environment", "Instance players menu", "OSC Stats menu panel" };
        internal static readonly string[] PercentNames = Array.ConvertAll(VrKeyboard.RenderScales, value => value + "%");
        internal static readonly string[] UpscalerKeys = { "native", "dlss", "fsr" };
        internal static readonly string[] UpscalerNames = { "Native", "NVIDIA DLSS", "AMD FSR" };
        internal static readonly string[][] UpscalerVersions = {
            new[] { "—" }, new[] { "4.5", "4", "3", "2" }, new[] { "4.1", "4", "3.1", "2" }
        };
        internal static int UpscalerIndex(string key) { return Math.Max(0, Array.IndexOf(UpscalerKeys, key)); }
        internal static int VersionIndex(int upscaler, string version) { return Math.Max(0, Array.IndexOf(UpscalerVersions[upscaler], version)); }
        internal static string VersionKey(int upscaler) { return UpscalerKeys[upscaler] + "Version"; }
        internal static string Path(int target) { return "overlayRendering." + Keys[target]; }
        internal static OverlayRenderProfile[] Defaults()
        {
            return new[] { new OverlayRenderProfile(200, 0), new OverlayRenderProfile(200, 0),
                new OverlayRenderProfile(200, 0), new OverlayRenderProfile(200, 0), new OverlayRenderProfile(100, 0), new OverlayRenderProfile(100, 0), new OverlayRenderProfile(100, 0), new OverlayRenderProfile(100, 0) };
        }
        internal readonly int Resolution, Samples;
        internal readonly int Upscaler, UpscalerVersion;

        internal OverlayRenderProfile(int resolution, int samples, int upscaler = 0, int version = 0)
        {
            Resolution = VrKeyboard.RenderScale(resolution);
            Samples = VrKeyboard.Antialiasing(samples);
            Upscaler = upscaler;
            UpscalerVersion = version;
        }

        public override string ToString() { return Resolution + "/" + Samples + "/" + Upscaler + "/" + UpscalerVersion; }
    }

    public class OverlayTexture : IDisposable
    {
        internal static Bitmap RenderRaster(int width, int height, int resolution, int antialiasing, Action<Graphics> paint)
        {
            float output = VrKeyboard.RenderScale(resolution) / 100f;
            float samples = output * (float)Math.Sqrt(Math.Max(1, VrKeyboard.Antialiasing(antialiasing)));
            Bitmap raster = new Bitmap((int)Math.Ceiling(width * samples), (int)Math.Ceiling(height * samples), PixelFormat.Format32bppArgb);
            try
            {
                using (var g = Graphics.FromImage(raster))
                {
                    g.ScaleTransform(samples, samples);
                    paint(g);
                }
                if (samples == output)
                {
                    Bitmap result = raster;
                    raster = null;
                    return result;
                }
                var reduced = new Bitmap((int)Math.Ceiling(width * output), (int)Math.Ceiling(height * output), PixelFormat.Format32bppArgb);
                try
                {
                    using (var g = Graphics.FromImage(reduced))
                    {
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(raster, new Rectangle(0, 0, reduced.Width, reduced.Height));
                    }
                    return reduced;
                }
                catch { reduced.Dispose(); throw; }
            }
            finally { if (raster != null) raster.Dispose(); }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct D3D11_TEXTURE2D_DESC
        {
            public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CPUAccessFlags, MiscFlags;
        }
        [DllImport("d3d11.dll")]
        static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels,
            uint numLevels, uint sdkVersion, out IntPtr device, out int level, out IntPtr context);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate int CreateTexture2DFn(IntPtr self, ref D3D11_TEXTURE2D_DESC desc, IntPtr init, out IntPtr tex);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate void UpdateSubresourceFn(IntPtr self, IntPtr dst, uint sub, IntPtr box, IntPtr src, uint rowPitch, uint depthPitch);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate void FlushFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate int SetGpuThreadPriorityFn(IntPtr self, int priority);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate int GetAdapterFn(IntPtr self, out IntPtr adapter);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate int GetAdapterDescriptionFn(IntPtr self, out AdapterDescription description);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct AdapterDescription
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
            public uint VendorId, DeviceId, SubSystemId, Revision;
            public UIntPtr VideoMemory, SystemMemory, SharedMemory;
            public long Luid;
        }

        sealed class UploadDevice : IDisposable
        {
            static readonly Guid DxgiDevice = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            internal IntPtr Device, Context;
            internal CreateTexture2DFn CreateTexture;
            internal UpdateSubresourceFn UpdateSubresource;
            internal FlushFn Flush;
            internal bool Failed;

            internal bool Initialize(int priority = 0)
            {
                if (Failed) return false;
                if (Device != IntPtr.Zero) return true;
                try
                {
                    int level;
                    if (D3D11CreateDevice(IntPtr.Zero, 1 /* HARDWARE */, IntPtr.Zero, 0x20 /* BGRA */, IntPtr.Zero, 0, 7,
                                          out Device, out level, out Context) < 0)
                        return Fail();
                    if (priority != 0 && !SetPriority(priority)) return Fail();
                    CreateTexture = Method<CreateTexture2DFn>(Device, 5);            // ID3D11Device::CreateTexture2D
                    UpdateSubresource = Method<UpdateSubresourceFn>(Context, 48);   // ID3D11DeviceContext::UpdateSubresource
                    Flush = Method<FlushFn>(Context, 111);                          // ID3D11DeviceContext::Flush
                    return true;
                }
                catch (Exception e)
                {
                    Engine.Log("Direct3D overlay textures unavailable (" + e.Message + ").");
                    return Fail();
                }
            }

            bool SetPriority(int priority)
            {
                Guid iid = DxgiDevice;
                IntPtr dxgi;
                if (Marshal.QueryInterface(Device, ref iid, out dxgi) < 0) return false;
                try { return Method<SetGpuThreadPriorityFn>(dxgi, 10)(dxgi, priority) >= 0; } // IDXGIDevice::SetGPUThreadPriority
                finally { Marshal.Release(dxgi); }
            }

            internal long VideoMemoryCapacity()
            {
                Guid iid = DxgiDevice;
                IntPtr dxgi;
                if (Marshal.QueryInterface(Device, ref iid, out dxgi) < 0) return 0;
                try
                {
                    IntPtr adapter;
                    if (Method<GetAdapterFn>(dxgi, 7)(dxgi, out adapter) < 0) return 0;
                    try
                    {
                        AdapterDescription info;
                        if (Method<GetAdapterDescriptionFn>(adapter, 8)(adapter, out info) < 0) return 0;
                        ulong video = info.VideoMemory.ToUInt64();
                        return (long)(video == 0 ? info.SharedMemory.ToUInt64() : video);
                    }
                    finally { Marshal.Release(adapter); }
                }
                finally { Marshal.Release(dxgi); }
            }

            bool Fail()
            {
                Failed = true;
                Dispose();
                return false;
            }

            public void Dispose()
            {
                if (Context != IntPtr.Zero) { Marshal.Release(Context); Context = IntPtr.Zero; }
                if (Device != IntPtr.Zero) { Marshal.Release(Device); Device = IntPtr.Zero; }
            }
        }

        static readonly UploadDevice sharedDevice = new UploadDevice();
        static long? adapterMemoryBytes;
        UploadDevice dedicatedDevice;
        bool desktopBoost;
        readonly IntPtr[] tex = new IntPtr[2];
        int texW, texH, next;

        internal static long VideoMemoryBytes()
        {
            if (!adapterMemoryBytes.HasValue)
                adapterMemoryBytes = sharedDevice.Initialize() ? sharedDevice.VideoMemoryCapacity() : 0;
            return adapterMemoryBytes.Value;
        }

        static T Method<T>(IntPtr obj, int index) where T : class
        {
            IntPtr vtbl = Marshal.ReadIntPtr(obj);
            return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vtbl, index * IntPtr.Size), typeof(T)) as T;
        }

        internal void SetDesktopBoost(bool enabled)
        {
            if (enabled == desktopBoost) return;
            Release();
            if (dedicatedDevice != null) dedicatedDevice.Dispose();
            dedicatedDevice = enabled ? new UploadDevice() : null;
            desktopBoost = enabled;
        }

        void Release()
        {
            for (int i = 0; i < tex.Length; i++) if (tex[i] != IntPtr.Zero) { Marshal.Release(tex[i]); tex[i] = IntPtr.Zero; }
        }

        public void Upload(ulong handle, Bitmap bmp)
        {
            if (handle == 0) return;
            UploadDevice gpu = dedicatedDevice != null && dedicatedDevice.Initialize(1) ? dedicatedDevice : sharedDevice;
            int w = bmp.Width, h = bmp.Height;
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                if (gpu.Initialize())
                {
                    if (w != texW || h != texH) { Release(); texW = w; texH = h; }
                    IntPtr t = tex[next];
                    if (t == IntPtr.Zero)
                    {
                        D3D11_TEXTURE2D_DESC d = new D3D11_TEXTURE2D_DESC();
                        d.Width = (uint)w; d.Height = (uint)h; d.MipLevels = 1; d.ArraySize = 1;
                        d.Format = 87; // DXGI_FORMAT_B8G8R8A8_UNORM (same byte order as GDI+)
                        d.SampleCount = 1; d.Usage = 0 /* DEFAULT */; d.BindFlags = 8 /* SHADER_RESOURCE */;
                        if (gpu.CreateTexture(gpu.Device, ref d, IntPtr.Zero, out t) < 0) throw new Exception("CreateTexture2D failed");
                        tex[next] = t;
                    }
                    gpu.UpdateSubresource(gpu.Context, t, 0, IntPtr.Zero, data.Scan0, (uint)data.Stride, 0);
                    gpu.Flush(gpu.Context);
                    Texture_t vt = new Texture_t();
                    vt.handle = t; vt.eType = ETextureType.DirectX; vt.eColorSpace = EColorSpace.Auto;
                    EVROverlayError e = OpenVR.Overlay.SetOverlayTexture(handle, ref vt);
                    if (e == EVROverlayError.None) { next = (next + 1) % tex.Length; return; }
                    Engine.Log("SetOverlayTexture: " + e + "; using fallback.");
                    gpu.Failed = true;
                    Release();
                }
                // fallback: raw RGBA upload
                byte[] buf = new byte[w * h * 4];
                for (int y = 0; y < h; y++) Marshal.Copy(data.Scan0 + y * data.Stride, buf, y * w * 4, w * 4);
                for (int i = 0; i < buf.Length; i += 4) { byte b = buf[i]; buf[i] = buf[i + 2]; buf[i + 2] = b; }
                GCHandle gh = GCHandle.Alloc(buf, GCHandleType.Pinned);
                try { OpenVR.Overlay.SetOverlayRaw(handle, gh.AddrOfPinnedObject(), (uint)w, (uint)h, 4); }
                finally { gh.Free(); }
            }
            catch (Exception ex)
            {
                gpu.Failed = true;
                Release();
                Engine.Log("Overlay texture upload failed: " + ex.Message);
            }
            finally { bmp.UnlockBits(data); }
        }

        public void Dispose()
        {
            if (desktopBoost) SetDesktopBoost(false);
            else Release();
        }
    }
}
