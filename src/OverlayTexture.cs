// Uploads a bitmap to a SteamVR overlay through reusable Direct3D 11 textures (two, alternating).
// Unlike SetOverlayRaw, which hands SteamVR a new texture every time (the overlay can blank for a frame
// and flicker), SteamVR always has a finished texture to show. Falls back to SetOverlayRaw if D3D11 fails. (C# 5)
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Valve.VR;

namespace OscStats
{
    public class OverlayTexture : IDisposable
    {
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

        static IntPtr device, context;
        static CreateTexture2DFn createTexture;
        static UpdateSubresourceFn updateSubresource;
        static FlushFn flush;
        static bool d3dFailed;

        readonly IntPtr[] tex = new IntPtr[2];
        int texW, texH, next;

        static T Method<T>(IntPtr obj, int index) where T : class
        {
            IntPtr vtbl = Marshal.ReadIntPtr(obj);
            return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vtbl, index * IntPtr.Size), typeof(T)) as T;
        }

        static bool InitD3D()
        {
            if (device != IntPtr.Zero) return true;
            if (d3dFailed) return false;
            try
            {
                int lvl;
                if (D3D11CreateDevice(IntPtr.Zero, 1 /* HARDWARE */, IntPtr.Zero, 0x20 /* BGRA */, IntPtr.Zero, 0, 7,
                                      out device, out lvl, out context) < 0) { d3dFailed = true; return false; }
                createTexture = Method<CreateTexture2DFn>(device, 5);            // ID3D11Device::CreateTexture2D
                updateSubresource = Method<UpdateSubresourceFn>(context, 48);    // ID3D11DeviceContext::UpdateSubresource
                flush = Method<FlushFn>(context, 111);                           // ID3D11DeviceContext::Flush
                return true;
            }
            catch (Exception e) { d3dFailed = true; Engine.Log("Direct3D overlay textures unavailable (" + e.Message + "); using fallback."); return false; }
        }

        void Release()
        {
            for (int i = 0; i < tex.Length; i++) if (tex[i] != IntPtr.Zero) { Marshal.Release(tex[i]); tex[i] = IntPtr.Zero; }
        }

        public void Upload(ulong handle, Bitmap bmp)
        {
            if (handle == 0) return;
            int w = bmp.Width, h = bmp.Height;
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                if (InitD3D())
                {
                    if (w != texW || h != texH) { Release(); texW = w; texH = h; }
                    IntPtr t = tex[next];
                    if (t == IntPtr.Zero)
                    {
                        D3D11_TEXTURE2D_DESC d = new D3D11_TEXTURE2D_DESC();
                        d.Width = (uint)w; d.Height = (uint)h; d.MipLevels = 1; d.ArraySize = 1;
                        d.Format = 87; // DXGI_FORMAT_B8G8R8A8_UNORM (same byte order as GDI+)
                        d.SampleCount = 1; d.Usage = 0 /* DEFAULT */; d.BindFlags = 8 /* SHADER_RESOURCE */;
                        if (createTexture(device, ref d, IntPtr.Zero, out t) < 0) throw new Exception("CreateTexture2D failed");
                        tex[next] = t;
                    }
                    updateSubresource(context, t, 0, IntPtr.Zero, data.Scan0, (uint)data.Stride, 0);
                    flush(context);
                    Texture_t vt = new Texture_t();
                    vt.handle = t; vt.eType = ETextureType.DirectX; vt.eColorSpace = EColorSpace.Auto;
                    EVROverlayError e = OpenVR.Overlay.SetOverlayTexture(handle, ref vt);
                    if (e == EVROverlayError.None) { next = (next + 1) % tex.Length; return; }
                    Engine.Log("SetOverlayTexture: " + e + "; using fallback.");
                    d3dFailed = true;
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
                d3dFailed = true;
                Engine.Log("Overlay texture upload failed: " + ex.Message);
            }
            finally { bmp.UnlockBits(data); }
        }

        public void Dispose() { Release(); }
    }
}
