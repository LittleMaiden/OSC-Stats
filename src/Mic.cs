// Microphone choice for speech to text (C# 5): lists capture devices with their full names (Windows' audio
// device list) and records the chosen one (waveIn, 16 kHz 16-bit mono) into a stream the offline speech engine reads.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace OscStats
{
    public class MicInfo { public int WaveIndex; public string Name; public override string ToString() { return Name; } }

    public static class Mics
    {
        // ---- waveIn
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WAVEINCAPS { public ushort wMid, wPid; public uint vDriverVersion; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname; public uint dwFormats; public ushort wChannels, wReserved1; }
        [DllImport("winmm.dll")] static extern int waveInGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveInGetDevCaps(IntPtr id, ref WAVEINCAPS caps, int size);

        // ---- full names from Windows' audio endpoints (waveIn cuts names at 31 characters)
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetAt(int i, out PROPERTYKEY key);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        }
        [StructLayout(LayoutKind.Sequential)] struct PROPERTYKEY { public Guid fmtid; public int pid; }
        [StructLayout(LayoutKind.Explicit)] struct PROPVARIANT { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public IntPtr p; [FieldOffset(16)] public IntPtr pad; }

        static List<string> EndpointNames()
        {
            List<string> names = new List<string>();
            try
            {
                IMMDeviceEnumerator en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                IMMDeviceCollection col;
                if (en.EnumAudioEndpoints(1 /* capture */, 1 /* active */, out col) != 0) return names;
                int n; col.GetCount(out n);
                PROPERTYKEY friendly = new PROPERTYKEY { fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), pid = 14 };
                for (int i = 0; i < n; i++)
                {
                    IMMDevice dev; if (col.Item(i, out dev) != 0) continue;
                    IPropertyStore ps; if (dev.OpenPropertyStore(0, out ps) != 0) continue;
                    PROPVARIANT v; if (ps.GetValue(ref friendly, out v) != 0) continue;
                    if (v.vt == 31 /* VT_LPWSTR */) names.Add(Marshal.PtrToStringUni(v.p));
                }
            }
            catch { }
            return names;
        }

        // every microphone: waveIn number + the best name we have
        public static List<MicInfo> List()
        {
            List<MicInfo> list = new List<MicInfo>();
            List<string> full = EndpointNames();
            int n = waveInGetNumDevs();
            for (int i = 0; i < n; i++)
            {
                WAVEINCAPS c = new WAVEINCAPS();
                if (waveInGetDevCaps((IntPtr)i, ref c, Marshal.SizeOf(typeof(WAVEINCAPS))) != 0) continue;
                string name = c.szPname ?? ("Microphone " + (i + 1));
                string match = full.Find(f => f.StartsWith(name, StringComparison.OrdinalIgnoreCase));
                list.Add(new MicInfo { WaveIndex = i, Name = match ?? name });
            }
            return list;
        }
    }

    // Records one microphone: 16 kHz, 16-bit, mono PCM into a stream the speech engine reads.
    public class MicCapture : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }
        [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, IntPtr id, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);

        // WAVEHDR (x64): lpData 0, dwBufferLength 8, dwBytesRecorded 12, dwUser 16, dwFlags 24, dwLoops 28, lpNext 32, reserved 40
        const int HdrSize = 48, OffLen = 8, OffRec = 12, OffFlags = 24, WHDR_DONE = 1, CALLBACK_EVENT = 0x50000;
        const int Buffers = 6, BufBytes = 3200;   // 100 ms each

        IntPtr wave;
        readonly IntPtr[] hdrs = new IntPtr[Buffers], data = new IntPtr[Buffers];
        readonly AutoResetEvent evt = new AutoResetEvent(false);
        Thread thread;
        volatile bool running;
        public readonly BlockingAudioStream Stream = new BlockingAudioStream();

        public MicCapture(int waveIndex)
        {
            WAVEFORMATEX f = new WAVEFORMATEX { wFormatTag = 1, nChannels = 1, nSamplesPerSec = 16000, wBitsPerSample = 16, nBlockAlign = 2, nAvgBytesPerSec = 32000, cbSize = 0 };
            int r = waveInOpen(out wave, (IntPtr)waveIndex, ref f, evt.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT);
            if (r != 0) throw new Exception("couldn't open the microphone (error " + r + ")");
            for (int i = 0; i < Buffers; i++)
            {
                data[i] = Marshal.AllocHGlobal(BufBytes);
                hdrs[i] = Marshal.AllocHGlobal(HdrSize);
                for (int k = 0; k < HdrSize; k += 4) Marshal.WriteInt32(hdrs[i], k, 0);
                Marshal.WriteIntPtr(hdrs[i], 0, data[i]);
                Marshal.WriteInt32(hdrs[i], OffLen, BufBytes);
                waveInPrepareHeader(wave, hdrs[i], HdrSize);
                waveInAddBuffer(wave, hdrs[i], HdrSize);
            }
            running = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "MicCapture" };
            thread.Start();
            waveInStart(wave);
        }

        void Loop()
        {
            byte[] buf = new byte[BufBytes];
            while (running)
            {
                evt.WaitOne(200);
                for (int i = 0; i < Buffers && running; i++)
                {
                    if ((Marshal.ReadInt32(hdrs[i], OffFlags) & WHDR_DONE) == 0) continue;
                    int n = Marshal.ReadInt32(hdrs[i], OffRec);
                    if (n > 0) { Marshal.Copy(data[i], buf, 0, n); if (AutoGain) Boost(buf, n); Stream.Push(buf, n); }
                    Marshal.WriteInt32(hdrs[i], OffFlags, Marshal.ReadInt32(hdrs[i], OffFlags) & ~WHDR_DONE);
                    Marshal.WriteInt32(hdrs[i], OffRec, 0);
                    waveInAddBuffer(wave, hdrs[i], HdrSize);
                }
            }
        }

        // ---- automatic gain: a quiet mic (e.g. Virtual Desktop's) is raised to a steady speech level, which the
        // offline speech engine needs to recognise words well. Only speech moves the gain; silence keeps it.
        public bool AutoGain = true;
        double gain = 2.0;
        const double TargetRms = 3500, NoiseRms = 120, MaxGain = 12;

        void Boost(byte[] b, int n)
        {
            int samples = n / 2;
            if (samples == 0) return;
            double sum = 0;
            for (int i = 0; i < samples; i++) { short s = (short)(b[2 * i] | (b[2 * i + 1] << 8)); sum += (double)s * s; }
            double rms = Math.Sqrt(sum / samples);
            if (rms > NoiseRms)
            {
                double want = Math.Max(1, Math.Min(MaxGain, TargetRms / rms));
                gain += (want - gain) * (want < gain ? 0.5 : 0.08);   // drop fast when loud, rise slowly
            }
            if (Math.Abs(gain - 1) < 0.01) return;
            for (int i = 0; i < samples; i++)
            {
                short s = (short)(b[2 * i] | (b[2 * i + 1] << 8));
                int v = (int)Math.Round(s * gain);
                if (v > 32767) v = 32767; else if (v < -32768) v = -32768;   // soft limit
                b[2 * i] = (byte)v; b[2 * i + 1] = (byte)(v >> 8);
            }
        }

        public void Dispose()
        {
            if (!running) return;
            running = false;
            Stream.Close();
            try { waveInReset(wave); } catch { }
            if (thread != null) thread.Join(500);
            for (int i = 0; i < Buffers; i++)
            {
                try { waveInUnprepareHeader(wave, hdrs[i], HdrSize); } catch { }
                Marshal.FreeHGlobal(hdrs[i]); Marshal.FreeHGlobal(data[i]);
            }
            try { waveInClose(wave); } catch { }
        }
    }

    // A stream the speech engine reads from: Read waits for the next audio from the microphone.
    public class BlockingAudioStream : Stream
    {
        readonly Queue<byte[]> chunks = new Queue<byte[]>();
        byte[] current; int pos;
        volatile bool closed;
        public void Push(byte[] b, int n)
        {
            byte[] c = new byte[n]; Buffer.BlockCopy(b, 0, c, 0, n);
            lock (chunks) { chunks.Enqueue(c); while (chunks.Count > 100) chunks.Dequeue(); Monitor.PulseAll(chunks); }
        }
        public override int Read(byte[] buffer, int offset, int count)
        {
            int copied = 0;
            while (copied == 0)
            {
                if (current == null || pos >= current.Length)
                {
                    lock (chunks)
                    {
                        while (chunks.Count == 0 && !closed) Monitor.Wait(chunks, 200);
                        if (chunks.Count == 0) return 0;   // closed
                        current = chunks.Dequeue(); pos = 0;
                    }
                }
                int n = Math.Min(count - copied, current.Length - pos);
                Buffer.BlockCopy(current, pos, buffer, offset + copied, n);
                pos += n; copied += n;
            }
            return copied;
        }
        public override void Close() { closed = true; lock (chunks) Monitor.PulseAll(chunks); base.Close(); }
        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return false; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { return -1; } }
        public override long Position { get { return 0; } set { } }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) { return 0; }
        public override void SetLength(long value) { }
        public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
    }
}
