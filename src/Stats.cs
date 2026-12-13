// Hardware + FPS sampling for OSC Stats.
// Must compile with the .NET Framework 4 csc (C# 5): no string interpolation, no ?. operator.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace OscStats
{
    // ---------------------------------------------------------------- CPU / RAM
    public class CpuRamSampler : IDisposable
    {
        PerformanceCounter cpu;
        public string CpuName = "CPU";

        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength; public uint dwMemoryLoad;
            public ulong ullTotalPhys; public ulong ullAvailPhys;
            public ulong ullTotalPageFile; public ulong ullAvailPageFile;
            public ulong ullTotalVirtual; public ulong ullAvailVirtual; public ulong ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
        [DllImport("kernel32.dll")]
        static extern bool GetPhysicallyInstalledSystemMemory(out ulong totalKb);

        internal static long PhysicalMemoryBytes()
        {
            var memory = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
            return GlobalMemoryStatusEx(ref memory) ? (long)memory.ullTotalPhys : 0;
        }

        // physically installed RAM in GB (can be more than the usable total)
        public double? InstalledGb()
        {
            ulong kb;
            try { if (GetPhysicallyInstalledSystemMemory(out kb)) return kb / (1024.0 * 1024); } catch { }
            return null;
        }

        public CpuRamSampler()
        {
            try { cpu = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total"); cpu.NextValue(); }
            catch
            {
                try { cpu = new PerformanceCounter("Processor", "% Processor Time", "_Total"); cpu.NextValue(); }
                catch { cpu = null; }
            }
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    if (k != null) CpuName = ((k.GetValue("ProcessorNameString") as string) ?? "CPU").Trim();
                }
            }
            catch { }
        }

        public double? CpuPercent()
        {
            if (cpu == null) return null;
            try { return Math.Min(100.0, Math.Max(0.0, cpu.NextValue())); } catch { return null; }
        }

        // returns used GB, total GB, percent
        public bool Ram(out double usedGb, out double totalGb, out double pct)
        {
            MEMORYSTATUSEX m = new MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            usedGb = totalGb = pct = 0;
            if (!GlobalMemoryStatusEx(ref m)) return false;
            const double GB = 1024.0 * 1024 * 1024;
            totalGb = m.ullTotalPhys / GB;
            usedGb = (m.ullTotalPhys - m.ullAvailPhys) / GB;
            pct = m.dwMemoryLoad;
            return true;
        }

        public void Dispose() { if (cpu != null) cpu.Dispose(); }
    }

    // ---------------------------------------------------------------- GPU
    public class GpuSample
    {
        public double? Usage, Temp, PowerW, VramUsedGb, VramTotalGb;
    }

    public class GpuSampler : IDisposable
    {
        // NVML (NVIDIA, ships with the driver in System32)
        [StructLayout(LayoutKind.Sequential)] struct NvmlUtil { public uint gpu; public uint memory; }
        [StructLayout(LayoutKind.Sequential)] struct NvmlMem { public ulong total; public ulong free; public ulong used; }
        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlShutdown();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr dev);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr dev, out NvmlUtil u);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr dev, int sensor, out uint t);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetMemoryInfo(IntPtr dev, out NvmlMem m);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(IntPtr dev, out uint mw);
        [DllImport("nvml.dll", CharSet = CharSet.Ansi)] static extern int nvmlDeviceGetName(IntPtr dev, StringBuilder name, uint len);

        bool nvml;
        IntPtr dev;
        public string GpuName = "GPU";

        // Generic fallback (AMD / Intel): Windows GPU performance counters
        List<PerformanceCounter> engineCounters = new List<PerformanceCounter>();
        List<PerformanceCounter> memCounters = new List<PerformanceCounter>();
        DateTime lastRefresh = DateTime.MinValue;

        public GpuSampler(int index)
        {
            try
            {
                if (nvmlInit_v2() == 0 && nvmlDeviceGetHandleByIndex_v2((uint)index, out dev) == 0)
                {
                    nvml = true;
                    StringBuilder sb = new StringBuilder(96);
                    if (nvmlDeviceGetName(dev, sb, 96) == 0) GpuName = sb.ToString();
                }
            }
            catch (DllNotFoundException) { nvml = false; }
            catch (EntryPointNotFoundException) { nvml = false; }

            if (!nvml)
            {
                try
                {
                    using (System.Management.ManagementObjectSearcher s =
                        new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                    {
                        foreach (System.Management.ManagementObject o in s.Get())
                        {
                            string n = o["Name"] as string;
                            if (!string.IsNullOrEmpty(n) && n.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) < 0) { GpuName = n; break; }
                        }
                    }
                }
                catch { }
            }
        }

        public GpuSample Sample()
        {
            GpuSample r = new GpuSample();
            if (nvml)
            {
                NvmlUtil u; uint t; NvmlMem m; uint mw;
                if (nvmlDeviceGetUtilizationRates(dev, out u) == 0) r.Usage = u.gpu;
                if (nvmlDeviceGetTemperature(dev, 0, out t) == 0) r.Temp = t;
                if (nvmlDeviceGetMemoryInfo(dev, out m) == 0)
                {
                    const double GB = 1024.0 * 1024 * 1024;
                    r.VramUsedGb = m.used / GB; r.VramTotalGb = m.total / GB;
                }
                if (nvmlDeviceGetPowerUsage(dev, out mw) == 0) r.PowerW = mw / 1000.0;
                return r;
            }
            try
            {
                if ((DateTime.Now - lastRefresh).TotalSeconds > 10) RefreshCounters();
                double sum = 0; bool any = false;
                foreach (PerformanceCounter c in engineCounters) { try { sum += c.NextValue(); any = true; } catch { } }
                if (any) r.Usage = Math.Min(100, sum);
                double mem = 0; any = false;
                foreach (PerformanceCounter c in memCounters) { try { mem += c.NextValue(); any = true; } catch { } }
                if (any) r.VramUsedGb = mem / (1024.0 * 1024 * 1024);
            }
            catch { }
            return r;
        }

        void RefreshCounters()
        {
            lastRefresh = DateTime.Now;
            foreach (PerformanceCounter c in engineCounters) c.Dispose();
            foreach (PerformanceCounter c in memCounters) c.Dispose();
            engineCounters.Clear(); memCounters.Clear();
            try
            {
                PerformanceCounterCategory cat = new PerformanceCounterCategory("GPU Engine");
                foreach (string inst in cat.GetInstanceNames())
                    if (inst.EndsWith("engtype_3D"))
                    {
                        PerformanceCounter pc = new PerformanceCounter("GPU Engine", "Utilization Percentage", inst);
                        pc.NextValue(); engineCounters.Add(pc);
                    }
                PerformanceCounterCategory mcat = new PerformanceCounterCategory("GPU Adapter Memory");
                foreach (string inst in mcat.GetInstanceNames())
                    memCounters.Add(new PerformanceCounter("GPU Adapter Memory", "Dedicated Usage", inst));
            }
            catch { }
        }

        public void Dispose()
        {
            if (nvml) { try { nvmlShutdown(); } catch { } }
            foreach (PerformanceCounter c in engineCounters) c.Dispose();
            foreach (PerformanceCounter c in memCounters) c.Dispose();
        }
    }

    // ---------------------------------------------------------------- LibreHardwareMonitor (web server data.json)
    public class LhmSensor { public string Id, Name, Type; public double? Value; }

    public class LhmSampler
    {
        class ShortWebClient : System.Net.WebClient
        {
            protected override System.Net.WebRequest GetWebRequest(Uri address)
            {
                System.Net.WebRequest r = base.GetWebRequest(address);
                r.Timeout = 1500;
                return r;
            }
        }

        public string Url;
        public bool Available { get; private set; }
        public Dictionary<string, LhmSensor> Sensors = new Dictionary<string, LhmSensor>();
        DateTime retryAt = DateTime.MinValue;
        bool warned;
        static readonly System.Text.RegularExpressions.Regex Number =
            new System.Text.RegularExpressions.Regex(@"-?\d+(?:[.,]\d+)?");

        public LhmSampler(string url) { Url = url; }

        public void Sample()
        {
            if (DateTime.Now < retryAt) return;
            try
            {
                string json;
                using (ShortWebClient wc = new ShortWebClient()) { wc.Encoding = Encoding.UTF8; json = wc.DownloadString(Url); }
                System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
                js.MaxJsonLength = 32 * 1024 * 1024;
                Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(json);
                Dictionary<string, LhmSensor> found = new Dictionary<string, LhmSensor>();
                Walk(root, found);
                Sensors = found;
                if (!Available) Console.WriteLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] LibreHardwareMonitor connected (" + found.Count + " sensors).");
                Available = true; warned = false;
            }
            catch (Exception e)
            {
                if (!warned) Console.WriteLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] LibreHardwareMonitor not reachable at " + Url +
                    " (" + e.Message + "). Is it running with Options > Remote Web Server enabled?");
                warned = true;
                Available = false;
                Sensors = new Dictionary<string, LhmSensor>();
                retryAt = DateTime.Now.AddSeconds(10);
            }
        }

        static void Walk(Dictionary<string, object> node, Dictionary<string, LhmSensor> found)
        {
            object o;
            if (node.TryGetValue("SensorId", out o) && o is string)
            {
                LhmSensor s = new LhmSensor();
                s.Id = (string)o;
                s.Name = node.ContainsKey("Text") ? Convert.ToString(node["Text"]) : "";
                s.Type = node.ContainsKey("Type") ? Convert.ToString(node["Type"]) : "";
                string v = node.ContainsKey("Value") ? Convert.ToString(node["Value"]) : "";
                System.Text.RegularExpressions.Match m = Number.Match(v ?? "");
                if (m.Success) s.Value = double.Parse(m.Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
                found[s.Id] = s;
            }
            if (node.TryGetValue("Children", out o) && o is System.Collections.IEnumerable)
                foreach (object c in (System.Collections.IEnumerable)o)
                    if (c is Dictionary<string, object>) Walk((Dictionary<string, object>)c, found);
        }

        // "auto" picks for common values; anything else is a SensorId like /amdcpu/0/temperature/2
        public LhmSensor Find(string key, string spec)
        {
            if (string.IsNullOrEmpty(spec)) return null;
            LhmSensor s;
            if (!string.Equals(spec, "auto", StringComparison.OrdinalIgnoreCase))
                return Sensors.TryGetValue(spec, out s) ? s : null;

            string[] prefer; string type; string hw;
            switch (key)
            {
                case "cpuTemp": type = "Temperature"; hw = "cpu/"; prefer = new string[] { "Core (Tctl/Tdie)", "CPU Package", "Core Average", "Core (Tctl)", "Tdie" }; break;
                case "cpuPower": type = "Power"; hw = "cpu/"; prefer = new string[] { "Package", "CPU Package" }; break;
                case "cpuClock": type = "Clock"; hw = "cpu/"; prefer = new string[] { "Cores (Average)", "Core #1" }; break;
                case "gpuHotspot": type = "Temperature"; hw = "/gpu-"; prefer = new string[] { "GPU Hot Spot" }; break;
                case "vramTemp": type = "Temperature"; hw = "/gpu-"; prefer = new string[] { "GPU Memory Junction", "GPU Memory" }; break;
                default: return null;
            }
            LhmSensor first = null;
            foreach (string p in prefer)
                foreach (LhmSensor x in Sensors.Values)
                    if (x.Type == type && x.Id.IndexOf(hw, StringComparison.OrdinalIgnoreCase) >= 0 && x.Name == p) return x;
            if (key.StartsWith("cpu"))
                foreach (LhmSensor x in Sensors.Values)
                    if (x.Type == type && x.Id.IndexOf(hw, StringComparison.OrdinalIgnoreCase) >= 0) { first = x; break; }
            return first;
        }

        public static string Format(LhmSensor s)
        {
            if (s == null || !s.Value.HasValue) return null;
            bool whole = s.Type == "Temperature" || s.Type == "Power" || s.Type == "Load" || s.Type == "Fan" ||
                         s.Type == "Clock" || s.Type == "Control" || s.Type == "Level";
            return s.Value.Value.ToString(whole ? "0" : "0.0", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    // ---------------------------------------------------------------- One process's own usage
    // CPU from process times (% of the whole CPU, like Task Manager), RAM = private working set,
    // GPU % and VRAM from Windows' per-process GPU counters ("GPU Engine", "GPU Process Memory").
    public class ProcessUsage : IDisposable
    {
        int pid;
        TimeSpan lastCpu; DateTime lastTime;
        List<KeyValuePair<string, PerformanceCounter>> engines = new List<KeyValuePair<string, PerformanceCounter>>();
        List<KeyValuePair<string, PerformanceCounter>> vram = new List<KeyValuePair<string, PerformanceCounter>>();   // adapter luid -> counter
        Dictionary<string, PerformanceCounter> adapterUse = new Dictionary<string, PerformanceCounter>();          // adapter luid -> its total use
        DateTime nextRefresh = DateTime.MinValue;

        public double? Cpu, Gpu, RamGb, VramGb;
        public TimeSpan? Uptime;   // how long the process has been open
        DateTime startTime;

        public void Sample(int processId)
        {
            Cpu = Gpu = RamGb = VramGb = null; Uptime = null;
            if (processId == 0) { Reset(0); return; }
            if (processId != pid) Reset(processId);
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    if (startTime == DateTime.MinValue) startTime = p.StartTime;
                    Uptime = DateTime.Now - startTime;
                    TimeSpan cpu = p.TotalProcessorTime; DateTime now = DateTime.UtcNow;
                    if (lastTime != DateTime.MinValue)
                    {
                        double secs = (now - lastTime).TotalSeconds;
                        if (secs > 0) Cpu = Math.Min(100, (cpu - lastCpu).TotalSeconds / secs / Environment.ProcessorCount * 100);
                    }
                    lastCpu = cpu; lastTime = now;
                    // Task Manager's "Memory" column: the private working set, read straight from the process. (The
                    // "Process" performance counter is looked up by name, which can land on another process.)
                    long ram = PrivateWorkingSet(p);
                    double ramGb = (ram > 0 ? ram : p.WorkingSet64) / (1024.0 * 1024 * 1024);
                    long physical = CpuRamSampler.PhysicalMemoryBytes();
                    RamGb = physical > 0 ? Math.Min(ramGb, physical / (1024.0 * 1024 * 1024)) : ramGb;
                }
            }
            catch { Reset(0); return; }

            try
            {
                if (DateTime.Now >= nextRefresh) RefreshGpuCounters();
                // GPU %: add up each engine type (3D, copy, video...) and take the busiest one
                Dictionary<string, double> perType = new Dictionary<string, double>();
                foreach (KeyValuePair<string, PerformanceCounter> e in engines)
                {
                    double v; try { v = e.Value.NextValue(); } catch { continue; }
                    double cur; perType.TryGetValue(e.Key, out cur); perType[e.Key] = cur + v;
                }
                double max = 0; bool any = false;
                foreach (double v in perType.Values) { any = true; if (v > max) max = v; }
                if (any) Gpu = Math.Min(100, max);
                // VRAM: Windows lists the process once per graphics adapter, and virtual display adapters (Virtual Desktop,
                // Parsec, other virtual monitors) can repeat the real GPU's memory, so adding them up over-counts. Use the
                // adapter the process uses most, never more than that whole adapter has in use.
                double best = -1;
                foreach (KeyValuePair<string, PerformanceCounter> c in vram)
                {
                    double v; try { v = c.Value.NextValue(); } catch { continue; }
                    PerformanceCounter cap;
                    if (adapterUse.TryGetValue(c.Key, out cap)) { try { double a = cap.NextValue(); if (a > 0) v = Math.Min(v, a); } catch { } }
                    if (v > best) best = v;
                }
                if (best >= 0) VramGb = best / (1024.0 * 1024 * 1024);
            }
            catch { }
        }

        // "luid_0x00000000_0x0001a9ef" from "pid_123_luid_0x00000000_0x0001a9ef_phys_0_..." or "luid_..._phys_0"
        static string Luid(string instance)
        {
            int i = instance.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return instance;
            int end = instance.IndexOf("_phys", i, StringComparison.OrdinalIgnoreCase);
            return end < 0 ? instance.Substring(i) : instance.Substring(i, end - i);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MemoryCounters   // PROCESS_MEMORY_COUNTERS_EX2
        {
            public uint cb, PageFaultCount;
            public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
                QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage, PrivateWorkingSetSize;
            public ulong SharedCommitUsage;
        }
        [DllImport("psapi.dll", SetLastError = true)] static extern bool GetProcessMemoryInfo(IntPtr process, ref MemoryCounters counters, uint size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        // The private working set in bytes (Windows 10 21H2 and later), or 0 when it can't be read
        static long PrivateWorkingSet(Process p)
        {
            IntPtr h = OpenProcess(0x1000, false, p.Id);   // PROCESS_QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero) return 0;
            try
            {
                MemoryCounters m = new MemoryCounters();
                m.cb = (uint)Marshal.SizeOf(typeof(MemoryCounters));
                if (!GetProcessMemoryInfo(h, ref m, m.cb)) return 0;
                return (long)m.PrivateWorkingSetSize.ToUInt64();
            }
            catch { return 0; }
            finally { CloseHandle(h); }
        }

        void RefreshGpuCounters()
        {
            nextRefresh = DateTime.Now.AddSeconds(10);
            DisposeGpu();
            string prefix = "pid_" + pid + "_";
            try
            {
                foreach (string inst in new PerformanceCounterCategory("GPU Engine").GetInstanceNames())
                {
                    if (!inst.StartsWith(prefix)) continue;
                    int t = inst.IndexOf("engtype_");
                    PerformanceCounter c = new PerformanceCounter("GPU Engine", "Utilization Percentage", inst, true);
                    c.NextValue();
                    // per adapter and engine type, so a virtual adapter's copy of the same work isn't added on top
                    engines.Add(new KeyValuePair<string, PerformanceCounter>(Luid(inst) + "|" + (t >= 0 ? inst.Substring(t) : "other"), c));
                }
            }
            catch { }
            try
            {
                foreach (string inst in new PerformanceCounterCategory("GPU Process Memory").GetInstanceNames())
                    if (inst.StartsWith(prefix))
                        vram.Add(new KeyValuePair<string, PerformanceCounter>(Luid(inst), new PerformanceCounter("GPU Process Memory", "Dedicated Usage", inst, true)));
            }
            catch { }
            try
            {
                foreach (string inst in new PerformanceCounterCategory("GPU Adapter Memory").GetInstanceNames())
                {
                    string luid = Luid(inst);
                    if (!adapterUse.ContainsKey(luid)) adapterUse[luid] = new PerformanceCounter("GPU Adapter Memory", "Dedicated Usage", inst, true);
                }
            }
            catch { }
        }

        void DisposeGpu()
        {
            foreach (KeyValuePair<string, PerformanceCounter> e in engines) e.Value.Dispose();
            foreach (KeyValuePair<string, PerformanceCounter> c in vram) c.Value.Dispose();
            foreach (PerformanceCounter c in adapterUse.Values) c.Dispose();
            engines.Clear(); vram.Clear(); adapterUse.Clear();
        }

        void Reset(int newPid)
        {
            pid = newPid; lastTime = DateTime.MinValue; nextRefresh = DateTime.MinValue; startTime = DateTime.MinValue;
            DisposeGpu();
        }

        public void Dispose() { Reset(0); }
    }

    // ---------------------------------------------------------------- Virtual Desktop (optional)
    // VD doesn't share its own latency numbers with PC apps, so this measures the Wi-Fi round trip
    // to the headset the Streamer is connected to, and reads codec / headset name from its settings.
    public class VdSampler
    {
        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int af, int tableClass, uint reserved);

        public volatile bool Enabled = true;
        public volatile string HeadsetIp;      // null = not streaming
        public volatile string Codec, Device;
        double[] pings = new double[5]; int pingCount, pingPos;
        readonly object pingLock = new object();
        Thread thread;
        volatile bool stopping;
        DateTime settingsTime = DateTime.MinValue;
        const string SettingsPath = @"C:\ProgramData\Virtual Desktop\StreamerSettings.json";

        public void Start()
        {
            thread = new Thread(Loop); thread.IsBackground = true; thread.Name = "VdPing"; thread.Start();
        }

        public double? PingMs
        {
            get
            {
                lock (pingLock)
                {
                    if (HeadsetIp == null || pingCount == 0) return null;
                    double s = 0; for (int i = 0; i < pingCount; i++) s += pings[i];
                    return s / pingCount;
                }
            }
        }

        void Loop()
        {
            try
            {
                using (var ping = new System.Net.NetworkInformation.Ping())
                {
                    DateTime nextFind = DateTime.MinValue;
                    while (!stopping)
                    {
                        try
                        {
                            if (!Enabled) { HeadsetIp = null; VdOcr.ReleaseDevice(); Thread.Sleep(2000); continue; }
                            if (DateTime.Now >= nextFind) { nextFind = DateTime.Now.AddSeconds(5); FindHeadset(); ReadSettings(); }
                            string ip = HeadsetIp;
                            if (ip == null) VdOcr.ReleaseDevice();
                            else
                            {
                                System.Net.NetworkInformation.PingReply r = ping.Send(ip, 1000);
                                if (r.Status == System.Net.NetworkInformation.IPStatus.Success) Add(r.RoundtripTime);
                                if (++tick % 2 == 0) ReadLatency();
                            }
                        }
                        catch { }
                        Thread.Sleep(1000);
                    }
                }
            }
            finally { VdOcr.ReleaseDevice(); }
        }

        // ---- VD's own latency, read from the Streamer window (see VdOcr)
        int tick;
        volatile int ocrLatency = -1;
        DateTime ocrTime = DateTime.MinValue;
        public volatile string LatencyMode, OcrProblem;

        void ReadLatency()
        {
            try
            {
                string mode;
                int? ms = VdOcr.Read(out mode);
                if (ms.HasValue) { ocrLatency = ms.Value; ocrTime = DateTime.Now; LatencyMode = mode; }
                else ocrLatency = -1; // window not on screen: switch to ping right away
                OcrProblem = ms.HasValue ? null : VdOcr.LastProblem;
            }
            catch (Exception e) { OcrProblem = "OCR error: " + e.Message; }
        }

        // VD's own latency if it was read in the last few seconds, otherwise null.
        public int? LatencyMs
        {
            get { return HeadsetIp != null && ocrLatency >= 0 && (DateTime.Now - ocrTime).TotalSeconds <= 10 ? (int?)ocrLatency : null; }
        }

        public void Shutdown() { stopping = true; }

        void Add(double ms)
        {
            lock (pingLock)
            {
                pings[pingPos] = ms; pingPos = (pingPos + 1) % pings.Length;
                if (pingCount < pings.Length) pingCount++;
            }
        }

        void FindHeadset()
        {
            Process[] ps = Process.GetProcessesByName("VirtualDesktop.Streamer");
            int pid = ps.Length > 0 ? ps[0].Id : 0;
            foreach (Process p in ps) p.Dispose();
            string found = pid == 0 ? null : RemoteIpFor(pid);
            if (found != HeadsetIp) { lock (pingLock) { pingCount = 0; pingPos = 0; } }
            HeadsetIp = found;
        }

        // First established IPv4 TCP connection of the process to a non-loopback address.
        static string RemoteIpFor(int pid)
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2, 5 /* TCP_TABLE_OWNER_PID_ALL */, 0);
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                if (GetExtendedTcpTable(buf, ref size, false, 2, 5, 0) != 0) return null;
                int n = Marshal.ReadInt32(buf);
                for (int i = 0; i < n; i++)
                {
                    IntPtr row = buf + 4 + i * 24; // MIB_TCPROW_OWNER_PID: state, localAddr, localPort, remoteAddr, remotePort, pid
                    int state = Marshal.ReadInt32(row, 0);
                    uint remote = (uint)Marshal.ReadInt32(row, 12);
                    int owner = Marshal.ReadInt32(row, 20);
                    if (owner != pid || state != 5 /* ESTABLISHED */) continue;
                    if ((remote & 0xFF) == 127 || remote == 0) continue;
                    return new System.Net.IPAddress(remote).ToString();
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return null;
        }

        void ReadSettings()
        {
            try
            {
                if (!System.IO.File.Exists(SettingsPath)) return;
                DateTime t = System.IO.File.GetLastWriteTimeUtc(SettingsPath);
                if (t == settingsTime) return;
                settingsTime = t;
                Dictionary<string, object> d = new System.Web.Script.Serialization.JavaScriptSerializer()
                    .Deserialize<Dictionary<string, object>>(System.IO.File.ReadAllText(SettingsPath));
                object o;
                Codec = d.TryGetValue("CodecName", out o) ? o as string : null;
                Device = d.TryGetValue("DeviceName", out o) ? o as string : null;
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------- Desktop FPS via ETW (needs admin)
    // Counts DXGI Present events (same source PresentMon uses) for one process.
    public static class EtwFps
    {
        const string SessionName = "OscStatsFpsSession";
        static readonly Guid DxgiProvider = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");

        [StructLayout(LayoutKind.Explicit, Size = 448)]
        struct EVENT_TRACE_LOGFILE
        {
            [FieldOffset(0)] public IntPtr LogFileName;
            [FieldOffset(8)] public IntPtr LoggerName;
            [FieldOffset(28)] public uint ProcessTraceMode;
            [FieldOffset(424)] public IntPtr EventRecordCallback;
            [FieldOffset(440)] public IntPtr Context;
        }
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        delegate void EventRecordCallbackFn(IntPtr record);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "StartTraceW")]
        static extern uint StartTrace(out ulong handle, string name, IntPtr props);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "ControlTraceW")]
        static extern uint ControlTrace(ulong handle, string name, IntPtr props, uint code);
        [DllImport("advapi32.dll")]
        static extern uint EnableTraceEx2(ulong handle, ref Guid provider, uint controlCode, byte level,
                                          ulong anyKw, ulong allKw, uint timeout, IntPtr enableParams);
        [DllImport("advapi32.dll", EntryPoint = "OpenTraceW")]
        static extern ulong OpenTrace(ref EVENT_TRACE_LOGFILE log);
        [DllImport("advapi32.dll")]
        static extern uint ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
        [DllImport("advapi32.dll")]
        static extern uint CloseTrace(ulong handle);

        static EventRecordCallbackFn callback; // keep alive
        static ulong session, trace;
        static IntPtr loggerNamePtr = IntPtr.Zero;
        static volatile int targetPid;
        static long frames;
        static long lastTs;
        public static bool Running;
        public static string Error;

        static IntPtr MakeProps()
        {
            const int size = 120 + 2048;
            IntPtr p = Marshal.AllocHGlobal(size);
            Marshal.Copy(new byte[size], 0, p, size);
            Marshal.WriteInt32(p, 0, size);          // Wnode.BufferSize
            Marshal.WriteInt32(p, 40, 1);            // Wnode.ClientContext = QPC
            Marshal.WriteInt32(p, 44, 0x00020000);   // Wnode.Flags = WNODE_FLAG_TRACED_GUID
            Marshal.WriteInt32(p, 64, 0x00000100);   // LogFileMode = EVENT_TRACE_REAL_TIME_MODE
            Marshal.WriteInt32(p, 68, 1);            // FlushTimer = 1s
            Marshal.WriteInt32(p, 116, 120);         // LoggerNameOffset
            return p;
        }

        public static bool Start()
        {
            if (IntPtr.Size != 8) { Error = "64-bit only"; return false; }
            IntPtr props = MakeProps();
            try
            {
                ControlTrace(0, SessionName, props, 1); // stop a stale session if one was left behind
                Marshal.FreeHGlobal(props); props = MakeProps();
                uint err = StartTrace(out session, SessionName, props);
                if (err != 0)
                {
                    Error = err == 5 ? "needs administrator" : "StartTrace error " + err;
                    return false;
                }
                Guid g = DxgiProvider;
                err = EnableTraceEx2(session, ref g, 1, 5, ulong.MaxValue, 0, 0, IntPtr.Zero);
                if (err != 0) { Error = "EnableTraceEx2 error " + err; Stop(); return false; }

                callback = new EventRecordCallbackFn(OnEvent);
                loggerNamePtr = Marshal.StringToHGlobalUni(SessionName);
                EVENT_TRACE_LOGFILE lf = new EVENT_TRACE_LOGFILE();
                lf.LoggerName = loggerNamePtr;
                lf.ProcessTraceMode = 0x00000100 | 0x10000000; // REAL_TIME | EVENT_RECORD
                lf.EventRecordCallback = Marshal.GetFunctionPointerForDelegate(callback);
                trace = OpenTrace(ref lf);
                if (trace == ulong.MaxValue) { Error = "OpenTrace failed"; Stop(); return false; }

                Thread t = new Thread(delegate () { ProcessTrace(new ulong[] { trace }, 1, IntPtr.Zero, IntPtr.Zero); });
                t.IsBackground = true;
                t.Start();
                lastTs = Stopwatch.GetTimestamp();
                Running = true;
                return true;
            }
            finally { Marshal.FreeHGlobal(props); }
        }

        static void OnEvent(IntPtr rec)
        {
            int pid = Marshal.ReadInt32(rec, 12);             // EVENT_HEADER.ProcessId
            if (pid != targetPid || pid == 0) return;
            ushort id = (ushort)Marshal.ReadInt16(rec, 40);   // EVENT_DESCRIPTOR.Id
            if (id == 42 || id == 55) Interlocked.Increment(ref frames); // Present_Start / PresentMultiplaneOverlay_Start
        }

        public static void SetTarget(int pid)
        {
            if (pid != targetPid) { targetPid = pid; Interlocked.Exchange(ref frames, 0); lastTs = Stopwatch.GetTimestamp(); }
        }

        public static double SampleFps()
        {
            long now = Stopwatch.GetTimestamp();
            long f = Interlocked.Exchange(ref frames, 0);
            double secs = (now - lastTs) / (double)Stopwatch.Frequency;
            lastTs = now;
            return secs > 0 ? f / secs : 0;
        }

        public static void Stop()
        {
            if (session != 0)
            {
                IntPtr props = MakeProps();
                ControlTrace(session, null, props, 1);
                Marshal.FreeHGlobal(props);
                session = 0;
            }
            if (trace != 0 && trace != ulong.MaxValue) { CloseTrace(trace); trace = 0; }
            Running = false;
        }
    }
}
