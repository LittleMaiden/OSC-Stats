// GPU capture for the VR desktop. (C# 5)
// Each monitor is captured with DXGI Desktop Duplication on the GPU that drives the headset and drawn, at its
// native resolution, into a texture that goes straight to its SteamVR overlay. No desktop pixels pass through
// the CPU, nothing is composed, and a frame is only sent when Windows reports that the screen changed (a mouse
// move alone sends nothing: the cursor is its own overlay). Monitors on another GPU fall back to a GDI copy.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using Valve.VR;

namespace OscStats
{
    internal sealed class DesktopMonitor
    {
        internal string Id;            // \\.\DISPLAY1
        internal Rectangle Bounds;     // desktop coordinates, physical pixels
        internal bool Primary;
        internal int Rotation;         // DXGI_MODE_ROTATION: 1 identity, 2 = 90°, 3 = 180°, 4 = 270°
        internal bool OnHeadsetGpu;
        internal Size Size { get { return Bounds.Size; } }
    }

    internal sealed class DesktopCapture : IDisposable
    {
        // One quad over the whole target; the uv turns with the monitor's rotation. Alpha forced to 1: some apps
        // leave the desktop's alpha channel undefined, and SteamVR would show those areas see-through.
        const string Shaders = @"
cbuffer Placement : register(b0) { float4 mode; };
Texture2D image : register(t0);
SamplerState pointSampler : register(s0);
struct Vertex { float4 position : SV_Position; float2 uv : TEXCOORD0; };
Vertex Quad(uint id : SV_VertexID)
{
    Vertex o;
    float2 c = float2(id & 1, id >> 1);
    o.position = float4(c.x * 2 - 1, 1 - c.y * 2, 0, 1);
    float2 uv = c;
    int rotation = (int)mode.x;
    if (rotation == 2) uv = float2(1 - c.y, c.x);
    else if (rotation == 3) uv = float2(1 - c.x, 1 - c.y);
    else if (rotation == 4) uv = float2(c.y, 1 - c.x);
    o.uv = uv;
    return o;
}
float4 Opaque(Vertex i) : SV_Target { return float4(image.Sample(pointSampler, i.uv).rgb, 1); }
float4 Straight(Vertex i) : SV_Target { return image.Sample(pointSampler, i.uv); }
";

        const int DXGI_ERROR_NOT_FOUND = unchecked((int)0x887A0002);
        const int DXGI_ERROR_UNSUPPORTED = unchecked((int)0x887A0004);
        const int DXGI_ERROR_ACCESS_LOST = unchecked((int)0x887A0026);
        const int DXGI_ERROR_WAIT_TIMEOUT = unchecked((int)0x887A0027);
        const uint FormatBgra = 87;            // DXGI_FORMAT_B8G8R8A8_UNORM
        const uint BindShaderResource = 0x8, BindRenderTarget = 0x20, BindConstantBuffer = 0x4;

        static readonly Guid IID_IDXGIFactory1 = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        static readonly Guid IID_IDXGIOutput1 = new Guid("00cddea8-939b-4b83-a340-a685226666cc");
        static readonly Guid IID_ID3D11Texture2D = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

        [StructLayout(LayoutKind.Sequential)]
        struct TextureDesc { public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CPUAccessFlags, MiscFlags; }
        [StructLayout(LayoutKind.Sequential)]
        struct BufferDesc { public uint ByteWidth, Usage, BindFlags, CPUAccessFlags, MiscFlags, StructureByteStride; }
        [StructLayout(LayoutKind.Sequential)]
        struct SamplerDesc
        {
            public uint Filter, AddressU, AddressV, AddressW;
            public float MipLODBias;
            public uint MaxAnisotropy, ComparisonFunc;
            public float Border0, Border1, Border2, Border3, MinLOD, MaxLOD;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct RasterizerDesc
        {
            public uint FillMode, CullMode;
            public int FrontCounterClockwise, DepthBias;
            public float DepthBiasClamp, SlopeScaledDepthBias;
            public int DepthClipEnable, ScissorEnable, MultisampleEnable, AntialiasedLineEnable;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Viewport { public float X, Y, Width, Height, MinDepth, MaxDepth; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OutputDesc
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            public int Left, Top, Right, Bottom;
            public int AttachedToDesktop;
            public uint Rotation;
            public IntPtr Monitor;
        }

        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid iid, out IntPtr factory);
        [DllImport("d3d11.dll")]
        static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels,
            uint numLevels, uint sdkVersion, out IntPtr device, out int level, out IntPtr context);
        [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)]
        static extern int D3DCompile(byte[] source, UIntPtr size, string name, IntPtr defines, IntPtr include,
            string entry, string target, uint flags1, uint flags2, out IntPtr code, out IntPtr errors);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint op);

        // COM vtable calls (slot numbers from the Windows SDK headers)
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EnumFn(IntPtr self, uint index, out IntPtr item);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OutputDescFn(IntPtr self, out OutputDesc desc);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int DuplicateOutputFn(IntPtr self, IntPtr device, out IntPtr duplication);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int AcquireNextFrameFn(IntPtr self, uint timeout, IntPtr frameInfo, out IntPtr resource);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ReleaseFrameFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void TextureGetDescFn(IntPtr self, out TextureDesc desc);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr BlobPointerFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate UIntPtr BlobSizeFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateBufferFn(IntPtr self, ref BufferDesc desc, IntPtr init, out IntPtr buffer);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateTexture2DFn(IntPtr self, ref TextureDesc desc, IntPtr init, out IntPtr texture);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateViewFn(IntPtr self, IntPtr resource, IntPtr desc, out IntPtr view);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateShaderFn(IntPtr self, IntPtr code, UIntPtr length, IntPtr linkage, out IntPtr shader);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateRasterizerStateFn(IntPtr self, ref RasterizerDesc desc, out IntPtr state);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateSamplerStateFn(IntPtr self, ref SamplerDesc desc, out IntPtr state);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void SetArrayFn(IntPtr self, uint start, uint count, ref IntPtr items);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void SetShaderFn(IntPtr self, IntPtr shader, IntPtr instances, uint count);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DrawFn(IntPtr self, uint vertices, uint start);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void SetUintFn(IntPtr self, uint value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void SetRenderTargetsFn(IntPtr self, uint count, ref IntPtr views, IntPtr depth);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void SetBlendStateFn(IntPtr self, IntPtr state, IntPtr factor, uint mask);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void SetStateFn(IntPtr self, IntPtr state);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void SetViewportsFn(IntPtr self, uint count, ref Viewport viewport);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void CopyResourceFn(IntPtr self, IntPtr dst, IntPtr src);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void UpdateSubresourceFn(IntPtr self, IntPtr dst, uint sub, IntPtr box, IntPtr src, uint rowPitch, uint depthPitch);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void ContextFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void ClearTargetFn(IntPtr self, IntPtr view, float[] color);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateQueryFn(IntPtr self, ref QueryDesc desc, out IntPtr query);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void QueryMarkFn(IntPtr self, IntPtr query);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int QueryDataFn(IntPtr self, IntPtr query, IntPtr data, uint size, uint flags);
        [StructLayout(LayoutKind.Sequential)] struct QueryDesc { public uint Query, MiscFlags; }

        static T Method<T>(IntPtr obj, int index) where T : class
        {
            IntPtr vtbl = Marshal.ReadIntPtr(obj);
            return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vtbl, index * IntPtr.Size), typeof(T)) as T;
        }

        static void Free(ref IntPtr com)
        {
            if (com == IntPtr.Zero) return;
            try { Marshal.Release(com); } catch { }
            com = IntPtr.Zero;
        }

        // Capture state of one monitor.
        sealed class Source
        {
            internal IntPtr Output, Duplication, Copy, CopyView;
            internal readonly IntPtr[] Targets = new IntPtr[2], TargetViews = new IntPtr[2];
            internal uint Width, Height, Format, OutWidth, OutHeight, OutExtra;
            internal int Rotation, Next;
            internal bool HasFrame;
            internal long RetryAt;
            internal AcquireNextFrameFn Acquire;
            internal ReleaseFrameFn ReleaseFrame;
            internal Bitmap Gdi;                       // other-GPU fallback
            internal readonly OverlayTexture Upload = new OverlayTexture();

            internal void ReleaseDuplication() { Free(ref Duplication); Acquire = null; ReleaseFrame = null; }

            internal void ReleaseTextures()
            {
                Free(ref CopyView); Free(ref Copy);
                for (int i = 0; i < 2; i++) { Free(ref TargetViews[i]); Free(ref Targets[i]); }
                Width = Height = OutWidth = OutHeight = OutExtra = 0; HasFrame = false;
            }

            internal void Dispose()
            {
                ReleaseDuplication();
                ReleaseTextures();
                Free(ref Output);
                if (Gdi != null) { Gdi.Dispose(); Gdi = null; }
                Upload.Dispose();
            }
        }

        IntPtr device, context, adapter;
        IntPtr vertexShader, pixelShader, straightShader, sampler, linearSampler, rasterizer, placement, placementData, frameInfo;
        int currentRotation = -1;
        readonly Dictionary<string, Source> sources = new Dictionary<string, Source>(StringComparer.OrdinalIgnoreCase);

        CreateTexture2DFn createTexture;
        CreateViewFn createShaderView, createTargetView;
        SetArrayFn vsSetConstantBuffers, psSetResources, psSetSamplers;
        SetShaderFn psSetShader, vsSetShader;
        DrawFn draw;
        SetUintFn setTopology;
        SetRenderTargetsFn setTargets;
        SetBlendStateFn setBlend;
        SetStateFn setRasterizer;
        SetViewportsFn setViewports;
        CopyResourceFn copyResource;
        UpdateSubresourceFn update;
        ContextFn flush;
        ClearTargetFn clearTarget;

        // The dashboard toolbar, drawn under the desktop in the same picture (so it scales with the window).
        // In desktop pixels of the picture; null / 0 = no footer.
        Bitmap footerImage, gdiComposite;
        float footerExtra;
        RectangleF footerPlace;
        bool footerChanged, footerUploaded;
        IntPtr footerTexture, footerView;
        int footerW, footerH;

        internal void SetFooter(Bitmap image, float extra, RectangleF place)
        {
            if (footerImage != null && footerImage != image) footerImage.Dispose();
            footerImage = image;
            footerExtra = image == null ? 0 : Math.Max(0, extra);
            footerPlace = place;
            footerChanged = true;
            footerUploaded = false;
        }

        // GPU time of the capture work (copy + draw), measured with timestamp queries.
        IntPtr queryDisjoint, queryStart, queryEnd, queryData;
        bool queryPending, timing;
        QueryMarkFn queryBegin, queryEnd_;
        QueryDataFn queryGet;
        double gpuSeconds;
        internal double TakeGpuSeconds() { CollectTimer(); double s = gpuSeconds; gpuSeconds = 0; return s; }

        void TimerBegin()
        {
            if (queryDisjoint == IntPtr.Zero || timing) return;
            if (queryPending) { CollectTimer(); if (queryPending) return; }   // the last one isn't back yet: skip this frame
            queryBegin(context, queryDisjoint);
            queryEnd_(context, queryStart);
            timing = true;
        }

        void TimerEnd()
        {
            if (!timing) return;
            queryEnd_(context, queryEnd);
            queryEnd_(context, queryDisjoint);
            timing = false;
            queryPending = true;
        }

        void CollectTimer()
        {
            if (!queryPending || queryDisjoint == IntPtr.Zero) return;
            if (queryGet(context, queryDisjoint, queryData, 16, 1) != 0) return;   // S_FALSE: not done yet
            long frequency = Marshal.ReadInt64(queryData, 0);
            bool disjoint = Marshal.ReadInt32(queryData, 8) != 0;
            if (queryGet(context, queryStart, queryData, 8, 1) != 0) return;
            long start = Marshal.ReadInt64(queryData, 0);
            if (queryGet(context, queryEnd, queryData, 8, 1) != 0) return;
            long end = Marshal.ReadInt64(queryData, 0);
            queryPending = false;
            if (!disjoint && frequency > 0 && end > start) gpuSeconds += (end - start) / (double)frequency;
        }

        // What the desktop holds right now: textures on the GPU and picture buffers in RAM (bytes).
        internal long VideoBytes
        {
            get
            {
                long total = 0;
                foreach (Source s in sources.Values)
                {
                    if (s.Copy != IntPtr.Zero) total += 4L * s.Width * s.Height;
                    if (s.Targets[0] != IntPtr.Zero) total += 2 * 4L * s.OutWidth * (s.OutHeight + s.OutExtra);
                    if (s.Gdi != null && s.Output == IntPtr.Zero) total += 4L * s.Gdi.Width * (s.Gdi.Height + (long)footerExtra);   // its upload texture
                }
                if (allTargets[0] != IntPtr.Zero) total += 2 * 4L * allW * allH;
                if (footerTexture != IntPtr.Zero) total += 4L * footerW * footerH;
                return total;
            }
        }

        internal long MemoryBytes
        {
            get
            {
                long total = 0;
                foreach (Source s in sources.Values) if (s.Gdi != null) total += 4L * s.Gdi.Width * s.Gdi.Height;
                Bitmap f = footerImage, c = gdiComposite;
                if (f != null) total += 4L * f.Width * f.Height;
                if (c != null) total += 4L * c.Width * c.Height;
                return total;
            }
        }

        internal bool Failed { get; private set; }     // no Direct3D 11 / duplication: every monitor uses GDI
        internal string Problem { get; private set; }

        static long Now { get { return System.Diagnostics.Stopwatch.GetTimestamp(); } }
        static long Seconds(double s) { return (long)(s * System.Diagnostics.Stopwatch.Frequency); }

        // Physical pixel coordinates for this thread while capturing and moving the mouse (OSC Stats itself is
        // only system-DPI aware, which scales monitors with another DPI).
        internal static IntPtr PerMonitorDpi()
        {
            try { return SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch { return IntPtr.Zero; }
        }
        internal static void RestoreDpi(IntPtr previous)
        {
            if (previous == IntPtr.Zero) return;
            try { SetThreadDpiAwarenessContext(previous); } catch { }
        }

        static int HeadsetAdapter()
        {
            int index = 0;
            try { if (OpenVR.System != null) OpenVR.System.GetDXGIOutputInfo(ref index); } catch { index = 0; }
            return Math.Max(0, index);
        }

        // Every monitor of every GPU, in desktop coordinates; the primary first, then left to right.
        internal static DesktopMonitor[] ListMonitors()
        {
            var list = new List<DesktopMonitor>();
            IntPtr factory = IntPtr.Zero;
            IntPtr dpi = PerMonitorDpi();
            try
            {
                Guid iid = IID_IDXGIFactory1;
                if (CreateDXGIFactory1(ref iid, out factory) >= 0)
                {
                    int headset = HeadsetAdapter();
                    EnumFn enumAdapters = Method<EnumFn>(factory, 7);
                    for (uint a = 0; ; a++)
                    {
                        IntPtr adapter;
                        if (enumAdapters(factory, a, out adapter) < 0) break;
                        try
                        {
                            EnumFn enumOutputs = Method<EnumFn>(adapter, 7);
                            for (uint o = 0; ; o++)
                            {
                                IntPtr output;
                                if (enumOutputs(adapter, o, out output) < 0) break;
                                OutputDesc d;
                                if (Method<OutputDescFn>(output, 7)(output, out d) >= 0 && d.AttachedToDesktop != 0)
                                    list.Add(new DesktopMonitor { Id = d.DeviceName, Bounds = Rectangle.FromLTRB(d.Left, d.Top, d.Right, d.Bottom),
                                        Rotation = (int)d.Rotation, OnHeadsetGpu = a == headset, Primary = d.Left == 0 && d.Top == 0 });
                                Free(ref output);
                            }
                        }
                        finally { Free(ref adapter); }
                    }
                }
            }
            catch (Exception e) { Engine.Log("Desktop monitors: " + e.Message); }
            finally { Free(ref factory); RestoreDpi(dpi); }
            if (list.Count == 0)
                foreach (System.Windows.Forms.Screen s in System.Windows.Forms.Screen.AllScreens)
                    list.Add(new DesktopMonitor { Id = s.DeviceName, Bounds = s.Bounds, Primary = s.Primary, Rotation = 1 });
            list.Sort((x, y) => x.Primary != y.Primary ? (x.Primary ? -1 : 1) : x.Bounds.X != y.Bounds.X ? x.Bounds.X.CompareTo(y.Bounds.X) : x.Bounds.Y.CompareTo(y.Bounds.Y));
            return list.ToArray();
        }

        bool Initialize()
        {
            if (Failed) return false;
            if (device != IntPtr.Zero) return true;
            IntPtr factory = IntPtr.Zero;
            try
            {
                Guid iid = IID_IDXGIFactory1;
                if (CreateDXGIFactory1(ref iid, out factory) < 0) return Fail("DXGI is unavailable");
                EnumFn enumAdapters = Method<EnumFn>(factory, 7);
                if (enumAdapters(factory, (uint)HeadsetAdapter(), out adapter) < 0 && enumAdapters(factory, 0, out adapter) < 0)
                    return Fail("no graphics adapter");
                int level;
                if (D3D11CreateDevice(adapter, 0, IntPtr.Zero, 0x20 /* BGRA */, IntPtr.Zero, 0, 7, out device, out level, out context) < 0)
                    return Fail("Direct3D 11 is unavailable");

                createTexture = Method<CreateTexture2DFn>(device, 5);
                createShaderView = Method<CreateViewFn>(device, 7);
                createTargetView = Method<CreateViewFn>(device, 9);
                vsSetConstantBuffers = Method<SetArrayFn>(context, 7);
                psSetResources = Method<SetArrayFn>(context, 8);
                psSetShader = Method<SetShaderFn>(context, 9);
                psSetSamplers = Method<SetArrayFn>(context, 10);
                vsSetShader = Method<SetShaderFn>(context, 11);
                draw = Method<DrawFn>(context, 13);
                setTopology = Method<SetUintFn>(context, 24);
                setTargets = Method<SetRenderTargetsFn>(context, 33);
                setBlend = Method<SetBlendStateFn>(context, 35);
                setRasterizer = Method<SetStateFn>(context, 43);
                setViewports = Method<SetViewportsFn>(context, 44);
                copyResource = Method<CopyResourceFn>(context, 47);
                update = Method<UpdateSubresourceFn>(context, 48);
                flush = Method<ContextFn>(context, 111);
                clearTarget = Method<ClearTargetFn>(context, 50);

                vertexShader = CompileShader("Quad", "vs_4_0", 12);
                pixelShader = CompileShader("Opaque", "ps_4_0", 15);
                straightShader = CompileShader("Straight", "ps_4_0", 15);
                if (vertexShader == IntPtr.Zero || pixelShader == IntPtr.Zero || straightShader == IntPtr.Zero) return Fail("shader compile failed");
                var samplerDesc = new SamplerDesc { Filter = 0 /* POINT: same size in and out */, AddressU = 3, AddressV = 3, AddressW = 3,
                    ComparisonFunc = 1, MaxLOD = float.MaxValue };
                if (Method<CreateSamplerStateFn>(device, 23)(device, ref samplerDesc, out sampler) < 0) return Fail("sampler");
                samplerDesc.Filter = 0x15;   // MIN_MAG_MIP_LINEAR, for a scaled-down "View all"
                if (Method<CreateSamplerStateFn>(device, 23)(device, ref samplerDesc, out linearSampler) < 0) return Fail("sampler");
                var raster = new RasterizerDesc { FillMode = 3, CullMode = 1, DepthClipEnable = 1 };
                if (Method<CreateRasterizerStateFn>(device, 22)(device, ref raster, out rasterizer) < 0) return Fail("rasterizer");
                var cb = new BufferDesc { ByteWidth = 16, BindFlags = BindConstantBuffer };
                if (Method<CreateBufferFn>(device, 3)(device, ref cb, IntPtr.Zero, out placement) < 0) return Fail("constant buffer");
                placementData = Marshal.AllocHGlobal(16);
                frameInfo = Marshal.AllocHGlobal(64);   // DXGI_OUTDUPL_FRAME_INFO is 48 bytes
                // GPU timing is optional: without it the usage readout just shows no GPU time
                try
                {
                    CreateQueryFn createQuery = Method<CreateQueryFn>(device, 24);
                    var qd = new QueryDesc { Query = 3 };   // TIMESTAMP_DISJOINT
                    var qt = new QueryDesc { Query = 2 };   // TIMESTAMP
                    if (createQuery(device, ref qd, out queryDisjoint) < 0 || createQuery(device, ref qt, out queryStart) < 0 ||
                        createQuery(device, ref qt, out queryEnd) < 0)
                    { Free(ref queryDisjoint); Free(ref queryStart); Free(ref queryEnd); }
                    else
                    {
                        queryBegin = Method<QueryMarkFn>(context, 27);
                        queryEnd_ = Method<QueryMarkFn>(context, 28);
                        queryGet = Method<QueryDataFn>(context, 29);
                        queryData = Marshal.AllocHGlobal(16);
                    }
                }
                catch { Free(ref queryDisjoint); Free(ref queryStart); Free(ref queryEnd); }
                Problem = null;
                return true;
            }
            catch (Exception e) { return Fail(e.Message); }
            finally { Free(ref factory); }
        }

        IntPtr CompileShader(string entry, string target, int createIndex)
        {
            IntPtr code, errors, shader = IntPtr.Zero;
            byte[] source = Encoding.ASCII.GetBytes(Shaders);
            int hr = D3DCompile(source, (UIntPtr)source.Length, "OscStatsDesktop", IntPtr.Zero, IntPtr.Zero, entry, target, 1u << 15, 0, out code, out errors);
            if (errors != IntPtr.Zero)
            {
                if (hr < 0) try { Engine.Log("Desktop shader " + entry + ": " + Marshal.PtrToStringAnsi(Method<BlobPointerFn>(errors, 3)(errors))); } catch { }
                Free(ref errors);
            }
            if (hr < 0 || code == IntPtr.Zero) return IntPtr.Zero;
            try
            {
                IntPtr bytes = Method<BlobPointerFn>(code, 3)(code);
                UIntPtr length = Method<BlobSizeFn>(code, 4)(code);
                if (Method<CreateShaderFn>(device, createIndex)(device, bytes, length, IntPtr.Zero, out shader) < 0) shader = IntPtr.Zero;
            }
            finally { Free(ref code); }
            return shader;
        }

        bool Fail(string why)
        {
            Failed = true;
            Problem = why;
            Engine.Log("Desktop GPU capture off (" + why + "); monitors use a GDI copy.");
            ReleaseDevice();
            return false;
        }

        Source Find(DesktopMonitor monitor)
        {
            Source s;
            if (sources.TryGetValue(monitor.Id, out s)) return s;
            s = new Source { Rotation = monitor.Rotation };
            sources[monitor.Id] = s;
            if (!monitor.OnHeadsetGpu || !Initialize()) return s;
            EnumFn enumOutputs = Method<EnumFn>(adapter, 7);
            for (uint i = 0; ; i++)
            {
                IntPtr output;
                int hr = enumOutputs(adapter, i, out output);
                if (hr == DXGI_ERROR_NOT_FOUND || hr < 0) break;
                OutputDesc d;
                bool match = Method<OutputDescFn>(output, 7)(output, out d) >= 0 && string.Equals(d.DeviceName, monitor.Id, StringComparison.OrdinalIgnoreCase);
                if (!match) { Free(ref output); continue; }
                Guid iid = IID_IDXGIOutput1;
                IntPtr output1;
                int q = Marshal.QueryInterface(output, ref iid, out output1);
                Free(ref output);
                if (q >= 0) s.Output = output1;
                break;
            }
            return s;
        }

        // Sends the newest picture of the monitor to the overlay. True when a new frame went out.
        // force: send even if the screen didn't change (the overlay was just shown or switched monitors).
        internal bool Capture(DesktopMonitor monitor, ulong overlay, bool force)
        {
            if (overlay == 0 || monitor == null) return false;
            Source s = Find(monitor);
            if (s.Output == IntPtr.Zero || Failed) return CaptureGdi(monitor, s, overlay, force);
            try
            {
                TimerBegin();
                bool fresh;
                bool has = Pull(s, out fresh);
                if (!has || !(fresh || force || footerChanged)) return false;
                uint extra = (uint)Math.Round(footerExtra);
                if (!EnsureTargets(s, extra) || !UploadFooter()) return false;
                if (!Present(s.TargetViews[s.Next], s.Targets[s.Next], new[] { s }, new[] { new RectangleF(0, 0, s.OutWidth, s.OutHeight) },
                    1f, overlay, ref s.Next)) return false;
                footerChanged = false;
                return true;
            }
            catch (Exception e) { Fail(e.Message); return false; }
            finally { if (!Failed) TimerEnd(); }
        }

        // "View all": every monitor in one picture, laid out the way Windows arranges them. `layout` is the
        // bounding box of all monitors (desktop coordinates). Gaps between monitors stay dark.
        internal bool CaptureAll(DesktopMonitor[] monitors, DesktopMonitor layout, ulong overlay, bool force)
        {
            if (overlay == 0 || monitors.Length == 0) return false;
            if (Failed || !Initialize()) return Capture(layout, overlay, force);   // no Direct3D: one screen copy of everything
            try
            {
                TimerBegin();
                bool changed = force || footerChanged;
                var shown = new List<Source>();
                var places = new List<RectangleF>();
                // very large layouts are scaled down to fit one texture
                float scale = Math.Min(1f, MaxAllSize / (float)Math.Max(layout.Bounds.Width, layout.Bounds.Height));
                foreach (DesktopMonitor m in monitors)
                {
                    Source s = Find(m);
                    if (Failed) return Capture(layout, overlay, force);
                    bool fresh;
                    bool has = s.Output != IntPtr.Zero ? Pull(s, out fresh) : PullGdi(m, s, out fresh);
                    if (Failed) return Capture(layout, overlay, force);
                    changed |= fresh;
                    if (!has) continue;
                    shown.Add(s);
                    places.Add(new RectangleF((m.Bounds.X - layout.Bounds.X) * scale, (m.Bounds.Y - layout.Bounds.Y) * scale,
                        m.Bounds.Width * scale, m.Bounds.Height * scale));
                }
                if (!changed || shown.Count == 0) return false;
                int w = Math.Max(1, (int)Math.Round(layout.Bounds.Width * scale)), h = Math.Max(1, (int)Math.Round(layout.Bounds.Height * scale));
                h += (int)Math.Round(footerExtra * scale);
                if (!EnsureAllTargets(w, h) || !UploadFooter()) return false;
                if (!Present(allViews[allNext], allTargets[allNext], shown.ToArray(), places.ToArray(), scale, overlay, ref allNext)) return false;
                footerChanged = false;
                return true;
            }
            catch (Exception e) { Fail(e.Message); return false; }
            finally { if (!Failed) TimerEnd(); }
        }

        // The footer picture into its texture (only when it changed).
        bool UploadFooter()
        {
            Bitmap image = footerImage;
            if (image == null || footerExtra <= 0) { Free(ref footerView); Free(ref footerTexture); footerW = footerH = 0; return true; }
            if (footerUploaded && footerTexture != IntPtr.Zero) return true;
            if (footerTexture == IntPtr.Zero || footerW != image.Width || footerH != image.Height)
            {
                Free(ref footerView); Free(ref footerTexture);
                var d = new TextureDesc { Width = (uint)image.Width, Height = (uint)image.Height, MipLevels = 1, ArraySize = 1, Format = FormatBgra,
                    SampleCount = 1, BindFlags = BindShaderResource };
                if (createTexture(device, ref d, IntPtr.Zero, out footerTexture) < 0 || createShaderView(device, footerTexture, IntPtr.Zero, out footerView) < 0)
                { Free(ref footerView); Free(ref footerTexture); footerW = footerH = 0; return true; }   // no footer, but the desktop still shows
                footerW = image.Width; footerH = image.Height;
            }
            BitmapData data = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { update(context, footerTexture, 0, IntPtr.Zero, data.Scan0, (uint)data.Stride, 0); }
            finally { image.UnlockBits(data); }
            footerUploaded = true;
            return true;
        }

        const int MaxAllSize = 8192;
        readonly IntPtr[] allTargets = new IntPtr[2], allViews = new IntPtr[2];
        int allW, allH, allNext;

        bool EnsureAllTargets(int w, int h)
        {
            if (allTargets[0] != IntPtr.Zero && allW == w && allH == h) return true;
            ReleaseAllTargets();
            var d = new TextureDesc { Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = FormatBgra, SampleCount = 1,
                BindFlags = BindShaderResource | BindRenderTarget };
            for (int i = 0; i < 2; i++)
                if (createTexture(device, ref d, IntPtr.Zero, out allTargets[i]) < 0 || createTargetView(device, allTargets[i], IntPtr.Zero, out allViews[i]) < 0)
                { ReleaseAllTargets(); return false; }
            allW = w; allH = h;
            return true;
        }

        void ReleaseAllTargets()
        {
            for (int i = 0; i < 2; i++) { Free(ref allViews[i]); Free(ref allTargets[i]); }
            allW = allH = 0;
        }

        // Newest frame of one monitor into its copy texture. True when it has a picture; fresh when it changed.
        bool Pull(Source s, out bool fresh)
        {
            fresh = false;
            long now = Now;
            if (s.Duplication == IntPtr.Zero)
            {
                if (now < s.RetryAt) return s.HasFrame;
                IntPtr duplication;
                int hr = Method<DuplicateOutputFn>(s.Output, 22)(s.Output, device, out duplication);
                if (hr == DXGI_ERROR_UNSUPPORTED) { Fail("Desktop Duplication isn't supported on this GPU"); return false; }
                if (hr < 0) { s.RetryAt = now + Seconds(1); return s.HasFrame; }   // UAC / lock screen, mode change, too many duplicators
                s.Duplication = duplication;
                s.Acquire = Method<AcquireNextFrameFn>(duplication, 8);
                s.ReleaseFrame = Method<ReleaseFrameFn>(duplication, 14);
                OutputDesc d;
                if (Method<OutputDescFn>(s.Output, 7)(s.Output, out d) >= 0) s.Rotation = (int)d.Rotation;
            }
            IntPtr resource;
            int result = s.Acquire(s.Duplication, 0, frameInfo, out resource);
            if (result == DXGI_ERROR_WAIT_TIMEOUT) return s.HasFrame;
            if (result < 0)
            {
                s.ReleaseDuplication();   // ACCESS_LOST: resolution change, fullscreen switch, UAC
                s.RetryAt = result == DXGI_ERROR_ACCESS_LOST ? 0 : now + Seconds(1);
                return s.HasFrame;
            }
            try
            {
                bool presented = Marshal.ReadInt64(frameInfo, 0) != 0;   // LastPresentTime 0: only the mouse moved
                if (presented || !s.HasFrame)
                {
                    Guid iid = IID_ID3D11Texture2D;
                    IntPtr texture;
                    if (Marshal.QueryInterface(resource, ref iid, out texture) >= 0)
                    {
                        try
                        {
                            TextureDesc d;
                            Method<TextureGetDescFn>(texture, 10)(texture, out d);
                            if (EnsureCopy(s, d.Width, d.Height, d.Format))
                            {
                                copyResource(context, s.Copy, texture);
                                s.HasFrame = fresh = true;
                            }
                        }
                        finally { Free(ref texture); }
                    }
                }
            }
            finally
            {
                Free(ref resource);
                s.ReleaseFrame(s.Duplication);
            }
            return s.HasFrame;
        }

        // A monitor on another GPU inside "View all": a screen copy (30 FPS) uploaded into its copy texture.
        bool PullGdi(DesktopMonitor monitor, Source s, out bool fresh)
        {
            fresh = false;
            long now = Now;
            if (now < s.RetryAt) return s.HasFrame;
            s.RetryAt = now + Seconds(1 / 30.0);
            if (!GrabScreen(monitor, s)) return s.HasFrame;
            s.Rotation = 1;   // the screen copy is already upright
            Size size = s.Gdi.Size;
            if (!EnsureCopy(s, (uint)size.Width, (uint)size.Height, FormatBgra)) return s.HasFrame;
            BitmapData data = s.Gdi.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { update(context, s.Copy, 0, IntPtr.Zero, data.Scan0, (uint)data.Stride, 0); }
            finally { s.Gdi.UnlockBits(data); }
            s.HasFrame = fresh = true;
            return true;
        }

        bool EnsureCopy(Source s, uint width, uint height, uint format)
        {
            if (s.Copy != IntPtr.Zero && width == s.Width && height == s.Height && format == s.Format) return true;
            s.ReleaseTextures();
            var copy = new TextureDesc { Width = width, Height = height, MipLevels = 1, ArraySize = 1, Format = format, SampleCount = 1, BindFlags = BindShaderResource };
            if (createTexture(device, ref copy, IntPtr.Zero, out s.Copy) < 0 || createShaderView(device, s.Copy, IntPtr.Zero, out s.CopyView) < 0)
            { s.ReleaseTextures(); return false; }
            s.Width = width; s.Height = height; s.Format = format;
            return true;
        }

        // The single-monitor output: the copy turned upright.
        bool EnsureTargets(Source s, uint extra)
        {
            bool sideways = s.Rotation == 2 || s.Rotation == 4;
            uint w = sideways ? s.Height : s.Width, h = sideways ? s.Width : s.Height;
            if (s.Targets[0] != IntPtr.Zero && s.OutWidth == w && s.OutHeight == h && s.OutExtra == extra) return true;
            for (int i = 0; i < 2; i++) { Free(ref s.TargetViews[i]); Free(ref s.Targets[i]); }
            var target = new TextureDesc { Width = w, Height = h + extra, MipLevels = 1, ArraySize = 1, Format = FormatBgra, SampleCount = 1,
                BindFlags = BindShaderResource | BindRenderTarget };
            for (int i = 0; i < 2; i++)
                if (createTexture(device, ref target, IntPtr.Zero, out s.Targets[i]) < 0 || createTargetView(device, s.Targets[i], IntPtr.Zero, out s.TargetViews[i]) < 0)
                {
                    for (int k = 0; k < 2; k++) { Free(ref s.TargetViews[k]); Free(ref s.Targets[k]); }
                    return false;
                }
            s.OutWidth = w; s.OutHeight = h; s.OutExtra = extra;
            return true;
        }

        // Draws the sources, upright and opaque, into their places in the target and hands it to SteamVR.
        bool Present(IntPtr view, IntPtr texture, Source[] draw, RectangleF[] places, float scale, ulong overlay, ref int next)
        {
            if (view == IntPtr.Zero) return false;
            bool footer = footerView != IntPtr.Zero && footerExtra > 0;
            // with the toolbar under it the space around is see-through; otherwise gaps between monitors stay dark
            clearTarget(context, view, footer ? new[] { 0f, 0f, 0f, 0f } : new[] { 0.07f, 0.08f, 0.11f, 1f });
            setTargets(context, 1, ref view, IntPtr.Zero);
            setTopology(context, 5);   // TRIANGLESTRIP
            setRasterizer(context, rasterizer);
            setBlend(context, IntPtr.Zero, IntPtr.Zero, 0xFFFFFFFF);
            vsSetShader(context, vertexShader, IntPtr.Zero, 0);
            vsSetConstantBuffers(context, 0, 1, ref placement);
            psSetShader(context, pixelShader, IntPtr.Zero, 0);
            // same size in and out: exact pixels; a scaled-down "View all": smoothed
            bool scaled = draw.Length > 0 && Math.Abs(places[0].Width - (draw[0].Rotation == 2 || draw[0].Rotation == 4 ? draw[0].Height : draw[0].Width)) > 0.5f;
            IntPtr samplerState = scaled ? linearSampler : sampler;
            psSetSamplers(context, 0, 1, ref samplerState);
            for (int i = 0; i < draw.Length; i++)
            {
                Source s = draw[i];
                int rotation = s.Rotation <= 0 ? 1 : s.Rotation;
                if (rotation != currentRotation)
                {
                    Marshal.Copy(new[] { (float)rotation, 0f, 0f, 0f }, 0, placementData, 4);
                    update(context, placement, 0, IntPtr.Zero, placementData, 0, 0);
                    currentRotation = rotation;
                }
                var vp = new Viewport { X = places[i].X, Y = places[i].Y, Width = places[i].Width, Height = places[i].Height, MaxDepth = 1 };
                setViewports(context, 1, ref vp);
                psSetResources(context, 0, 1, ref s.CopyView);
                this.draw(context, 4, 0);
            }
            if (footer)
            {
                if (currentRotation != 1)
                {
                    Marshal.Copy(new[] { 1f, 0f, 0f, 0f }, 0, placementData, 4);
                    update(context, placement, 0, IntPtr.Zero, placementData, 0, 0);
                    currentRotation = 1;
                }
                var fp = new Viewport { X = footerPlace.X * scale, Y = footerPlace.Y * scale, Width = footerPlace.Width * scale, Height = footerPlace.Height * scale, MaxDepth = 1 };
                IntPtr footerSampler = Math.Abs(fp.Width - footerW) > 0.5f ? linearSampler : sampler;
                psSetSamplers(context, 0, 1, ref footerSampler);
                psSetShader(context, straightShader, IntPtr.Zero, 0);
                setViewports(context, 1, ref fp);
                psSetResources(context, 0, 1, ref footerView);
                this.draw(context, 4, 0);
            }
            IntPtr none = IntPtr.Zero;
            psSetResources(context, 0, 1, ref none);
            setTargets(context, 1, ref none, IntPtr.Zero);
            flush(context);
            var t = new Texture_t { handle = texture, eType = ETextureType.DirectX, eColorSpace = EColorSpace.Auto };
            EVROverlayError e = OpenVR.Overlay.SetOverlayTexture(overlay, ref t);
            if (e != EVROverlayError.None) { Fail("SetOverlayTexture " + e); return false; }
            next ^= 1;
            return true;
        }

        bool GrabScreen(DesktopMonitor monitor, Source s)
        {
            Size size = monitor.Size;
            if (size.Width <= 0 || size.Height <= 0) return false;
            if (s.Gdi == null || s.Gdi.Size != size)
            {
                if (s.Gdi != null) s.Gdi.Dispose();
                s.Gdi = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
            }
            IntPtr dpi = PerMonitorDpi();
            try
            {
                using (Graphics g = Graphics.FromImage(s.Gdi))
                {
                    IntPtr dst = g.GetHdc(), screen = GetDC(IntPtr.Zero);
                    try { BitBlt(dst, 0, 0, size.Width, size.Height, screen, monitor.Bounds.X, monitor.Bounds.Y, 0x00CC0020 | 0x40000000); }
                    finally { ReleaseDC(IntPtr.Zero, screen); g.ReleaseHdc(dst); }
                }
            }
            finally { RestoreDpi(dpi); }
            return true;
        }

        // Fallback when the headset's GPU can't duplicate a monitor: a screen copy, at most 30 times a second.
        bool CaptureGdi(DesktopMonitor monitor, Source s, ulong overlay, bool force)
        {
            long now = Now;
            if (!force && !footerChanged && now < s.RetryAt) return false;
            s.RetryAt = now + Seconds(1 / 30.0);
            if (!GrabScreen(monitor, s)) return false;
            Size size = s.Gdi.Size;
            // BitBlt leaves alpha at 0; make it opaque
            BitmapData data = s.Gdi.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int count = data.Stride / 4 * size.Height;
                int[] pixels = new int[count];
                Marshal.Copy(data.Scan0, pixels, 0, count);
                for (int i = 0; i < count; i++) pixels[i] |= unchecked((int)0xFF000000);
                Marshal.Copy(pixels, 0, data.Scan0, count);
            }
            finally { s.Gdi.UnlockBits(data); }
            Bitmap image = footerImage;
            if (image == null || footerExtra <= 0) s.Upload.Upload(overlay, s.Gdi);
            else
            {
                // the toolbar under the screen copy, on a see-through strip
                var whole = new Size(size.Width, size.Height + (int)Math.Round(footerExtra));
                if (gdiComposite == null || gdiComposite.Size != whole)
                {
                    if (gdiComposite != null) gdiComposite.Dispose();
                    gdiComposite = new Bitmap(whole.Width, whole.Height, PixelFormat.Format32bppArgb);
                }
                using (Graphics g = Graphics.FromImage(gdiComposite))
                {
                    g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                    g.Clear(Color.Transparent);
                    g.DrawImageUnscaled(s.Gdi, 0, 0);
                    g.DrawImage(image, footerPlace);
                }
                s.Upload.Upload(overlay, gdiComposite);
            }
            footerChanged = false;
            return true;
        }

        // Stops capturing one monitor (another one is shown now) but keeps the device.
        internal void Drop(string id)
        {
            Source s;
            if (id == null || !sources.TryGetValue(id, out s)) return;
            s.Dispose();
            sources.Remove(id);
        }

        void ReleaseDevice()
        {
            foreach (Source s in sources.Values) s.Dispose();
            sources.Clear();
            ReleaseAllTargets();
            Free(ref footerView); Free(ref footerTexture); footerW = footerH = 0;
            footerUploaded = false;
            if (footerImage != null) footerChanged = true;   // upload it again on the next device
            if (gdiComposite != null) { gdiComposite.Dispose(); gdiComposite = null; }
            Free(ref queryDisjoint); Free(ref queryStart); Free(ref queryEnd);
            if (queryData != IntPtr.Zero) { Marshal.FreeHGlobal(queryData); queryData = IntPtr.Zero; }
            queryPending = timing = false;
            Free(ref placement); Free(ref rasterizer); Free(ref sampler); Free(ref linearSampler);
            Free(ref pixelShader); Free(ref straightShader); Free(ref vertexShader);
            Free(ref context); Free(ref device); Free(ref adapter);
            if (placementData != IntPtr.Zero) { Marshal.FreeHGlobal(placementData); placementData = IntPtr.Zero; }
            if (frameInfo != IntPtr.Zero) { Marshal.FreeHGlobal(frameInfo); frameInfo = IntPtr.Zero; }
            currentRotation = -1;
        }

        // Frees everything; the next Capture starts over (and tries the GPU again).
        internal void Release()
        {
            ReleaseDevice();
            Failed = false;
            Problem = null;
        }

        public void Dispose()
        {
            ReleaseDevice();
            if (footerImage != null) { footerImage.Dispose(); footerImage = null; }
        }
    }
}
