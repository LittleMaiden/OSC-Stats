// VRChat tab (C# 5): crash relaunch into the same instance, avatar height (from VRChat's OSC output), and a
// VRChat account login for auto invite (whitelist) and invite handling.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace OscStats
{
    public class VrcFeatures
    {
        public readonly VrcApi Api = new VrcApi();
        public readonly AvatarOsc Avatar = new AvatarOsc();
        public volatile string RelaunchStatus = "Watching for crashes";
        public volatile string LastLocation, LastType, LastWorld;   // the instance you were last in
        public volatile string PrevLocation, PrevWorld;             // the one before it (while VRChat runs: where "rejoin" invites you)
        public Action<string, string> Notify = delegate { };        // title, text -> VR popup + log

        Func<Config> getCfg; Func<InstanceInfo> getInst; Func<string> getMode;
        Thread thread;
        bool wasRunning; string lastMode = "VR";
        DateTime relaunchAt = DateTime.MaxValue;
        readonly List<DateTime> relaunches = new List<DateTime>();
        volatile bool rejoinRequest;
        public void RequestRejoin() { rejoinRequest = true; }
        public volatile string HeightStatus = "Off";
        public volatile string HeightParam = "";   // the parameter being used (auto: found on your avatar)
        string lastHeightSent, avatarId, avatarName, autoParam;
        DateTime nextAvatarCheck;

        public static bool IsAuto(string p) { return string.IsNullOrEmpty(p) || p.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase); }

        // your avatar's ID from VRChat's log ("Saving Avatar Data:avtr_..." is only written for your own avatar)
        static readonly Regex SavingAvatar = new Regex(@"Saving Avatar Data:(avtr_[0-9a-fA-F-]+)");
        static string LogAvatarId()
        {
            try
            {
                FileInfo newest = null;
                foreach (FileInfo f in new DirectoryInfo(LogDir).GetFiles("output_log_*.txt"))
                    if (newest == null || f.LastWriteTime > newest.LastWriteTime) newest = f;
                if (newest == null) return null;
                using (FileStream fs = new FileStream(newest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long start = Math.Max(0, fs.Length - 4 * 1024 * 1024);
                    fs.Seek(start, SeekOrigin.Begin);
                    byte[] b = new byte[fs.Length - start];
                    int n = fs.Read(b, 0, b.Length);
                    MatchCollection ms = SavingAvatar.Matches(Encoding.UTF8.GetString(b, 0, n));
                    return ms.Count > 0 ? ms[ms.Count - 1].Groups[1].Value : null;
                }
            }
            catch { return null; }
        }

        // the instance you were in before the current one, from VRChat's log ("Entering Room: name" then "Joining wrld_...")
        static readonly Regex JoinLine = new Regex(@"\[Behaviour\] (?:Entering Room: (.+?)\s*$|Joining (wrld_[0-9a-fA-F-]+:[^\s]+))", RegexOptions.Multiline);
        static string PrevJoinFromLog(string current, out string world)
        {
            world = null;
            try
            {
                FileInfo newest = null;
                foreach (FileInfo f in new DirectoryInfo(LogDir).GetFiles("output_log_*.txt"))
                    if (newest == null || f.LastWriteTime > newest.LastWriteTime) newest = f;
                if (newest == null) return null;
                string text;
                using (FileStream fs = new FileStream(newest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long start = Math.Max(0, fs.Length - 16 * 1024 * 1024);
                    fs.Seek(start, SeekOrigin.Begin);
                    byte[] b = new byte[fs.Length - start];
                    int n = fs.Read(b, 0, b.Length);
                    text = Encoding.UTF8.GetString(b, 0, n);
                }
                // walk the joins in order; keep the last one that isn't the current instance (with its room name)
                string prev = null, prevName = null, name = null;
                foreach (Match m in JoinLine.Matches(text))
                {
                    if (m.Groups[1].Success) { name = m.Groups[1].Value.Trim(); continue; }
                    string loc = m.Groups[2].Value;
                    if (loc != current) { prev = loc; prevName = name; }
                }
                world = prevName;
                return prev;
            }
            catch { return null; }
        }

        // the avatar's height parameter, from the OSC file VRChat writes per avatar (OSC\usr_...\Avatars\avtr_....json)
        static string FindHeightParam(string avatar, out string name)
        {
            name = null;
            if (avatar == null) return null;
            try
            {
                string dir = Path.Combine(LogDir, "OSC");
                FileInfo file = null;
                foreach (string ud in Directory.GetDirectories(dir, "usr_*"))
                {
                    FileInfo f = new FileInfo(Path.Combine(Path.Combine(ud, "Avatars"), avatar + ".json"));
                    if (f.Exists && (file == null || f.LastWriteTime > file.LastWriteTime)) file = f;
                }
                if (file == null) return null;
                Dictionary<string, object> d = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 }.Deserialize<Dictionary<string, object>>(File.ReadAllText(file.FullName, Encoding.UTF8));
                object o; if (d.TryGetValue("name", out o) && o != null) name = Convert.ToString(o);
                List<string> floats = new List<string>();
                if (d.TryGetValue("parameters", out o) && o is System.Collections.ArrayList)
                    foreach (object po in (System.Collections.ArrayList)o)
                    {
                        Dictionary<string, object> p = po as Dictionary<string, object>; object inp, pn;
                        if (p == null || !p.TryGetValue("input", out inp) || !(inp is Dictionary<string, object>) || !p.TryGetValue("name", out pn)) continue;
                        object ty; ((Dictionary<string, object>)inp).TryGetValue("type", out ty);
                        if (Convert.ToString(ty) == "Float") floats.Add(Convert.ToString(pn));
                    }
                // exact well-known names first, then anything named height, scale or size
                foreach (string exact in new[] { "Height", "Scale", "Go/Height", "AvatarHeight", "Avatar Height", "Size" })
                    foreach (string f in floats) if (string.Equals(f, exact, StringComparison.OrdinalIgnoreCase)) return f;
                foreach (string word in new[] { "height", "scale", "size" })
                    foreach (string f in floats) if (f.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return f;
                return null;
            }
            catch { return null; }
        }

        // one OSC float message: /avatar/parameters/<name> ,f <value>
        static void SendFloat(string ip, int port, string address, float value)
        {
            MemoryStream ms = new MemoryStream();
            Action<byte[]> str = b => { ms.Write(b, 0, b.Length); for (int i = 0, pad = 4 - b.Length % 4; i < pad; i++) ms.WriteByte(0); };
            str(Encoding.UTF8.GetBytes(address)); str(Encoding.ASCII.GetBytes(",f"));
            byte[] f = BitConverter.GetBytes(value); Array.Reverse(f); ms.Write(f, 0, 4);
            byte[] pkt = ms.ToArray();
            try { using (UdpClient u = new UdpClient()) u.Send(pkt, pkt.Length, ip, port); } catch { }
        }

        public void Start(Func<Config> cfg, Func<InstanceInfo> inst, Func<string> vrchatStatus)
        {
            getCfg = cfg; getInst = inst; getMode = vrchatStatus;
            if (thread != null) return;
            Api.LoadSession();
            thread = new Thread(Loop) { IsBackground = true, Name = "VRChat features" };
            thread.Start();
        }

        public static bool VrchatRunning()
        {
            Process[] p = Process.GetProcessesByName("VRChat");
            foreach (Process x in p) x.Dispose();
            return p.Length > 0;
        }

        void Loop()
        {
            while (true)
            {
                try { Tick(); } catch (Exception e) { Engine.Log("VRChat tab: " + e.Message); }
                Thread.Sleep(1000);
            }
        }

        void Tick()
        {
            Config c = getCfg();
            bool running = VrchatRunning();
            InstanceInfo inst = getInst();
            if (running && inst != null && !string.IsNullOrEmpty(inst.Location))
            {
                // moved to another instance: remember the one you were in before (for "invite me back")
                if (LastLocation != null && inst.Location != LastLocation) { PrevLocation = LastLocation; PrevWorld = LastWorld; }
                LastLocation = inst.Location; LastType = inst.Type; LastWorld = inst.WorldName;
            }
            if (running)
            {
                string m = getMode();
                if (m == "Running · VR") lastMode = "VR"; else if (m == "Running · Desktop") lastMode = "Desktop";
            }

            // ---- crash relaunch
            if (running && !wasRunning) { relaunchAt = DateTime.MaxValue; if (RelaunchStatus.StartsWith("Relaunching")) RelaunchStatus = "Back in VRChat"; }
            if (!running && wasRunning) OnExit(c);
            wasRunning = running;
            if (!running && DateTime.Now >= relaunchAt)
            {
                relaunchAt = DateTime.MaxValue;
                if (c.VrcRelaunch) Launch(LastLocation, LastType, lastMode == "Desktop", "crash");
            }
            if (rejoinRequest)
            {
                rejoinRequest = false;
                if (running)
                {
                    // VRChat is open: send yourself an invite back to the instance you were in before this one
                    if (string.IsNullOrEmpty(PrevLocation)) { string pw; PrevLocation = PrevJoinFromLog(LastLocation, out pw); if (PrevLocation != null) PrevWorld = pw; }
                    if (string.IsNullOrEmpty(PrevLocation)) RelaunchStatus = "No previous instance yet to go back to (it's remembered once you change instance)";
                    else if (!Api.LoggedIn) RelaunchStatus = "VRChat is running: log in to your VRChat account (VRChat tab) to get an invite back instead";
                    else
                    {
                        string loc = PrevLocation, world = PrevWorld;
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            string err = Api.InviteMyself(loc);
                            RelaunchStatus = err == null ? "Sent you an invite to " + (world ?? "your last instance") + ": accept it in VRChat (" + DateTime.Now.ToString("HH:mm") + ")"
                                                         : "Couldn't send you an invite: " + err;
                            if (err == null) Notify("VRChat", "Invite to " + (world ?? "your last instance") + " sent: accept it in your notifications");
                        });
                    }
                }
                else if (string.IsNullOrEmpty(LastLocation)) RelaunchStatus = "No instance to rejoin yet (join a world first)";
                else Launch(LastLocation, LastType, lastMode == "Desktop", "rejoin");
            }

            // ---- avatar height (VRChat's OSC output)
            Avatar.Enable(c.VrcAvatarOsc);
            // ---- avatar height through the avatar's own parameter: sent when it changes, on avatar change and VRChat start
            if (c.VrcHeightOn && running)
            {
                // which avatar you're wearing, and (auto) its height parameter; checked again when you switch avatars
                if (Avatar.AvatarChanged || DateTime.Now >= nextAvatarCheck)
                {
                    bool changed = Avatar.AvatarChanged; Avatar.AvatarChanged = false;
                    nextAvatarCheck = DateTime.Now.AddSeconds(10);
                    string id = Avatar.AvatarId ?? LogAvatarId();
                    if (changed || id != avatarId) { avatarId = id; autoParam = FindHeightParam(id, out avatarName); lastHeightSent = null; }
                }
                bool auto = IsAuto(c.VrcHeightParam);
                string param = auto ? autoParam : c.VrcHeightParam;
                HeightParam = param ?? "";
                if (param == null)
                {
                    lastHeightSent = null;
                    HeightStatus = avatarId == null ? "Waiting to see which avatar you're wearing" :
                        "Your avatar" + (avatarName != null ? " (" + avatarName + ")" : "") + " has no height / scale parameter: type its name, or use VRChat's own avatar scaling";
                }
                else
                {
                    string want = c.OscIp + ":" + c.OscPort + "/" + param + "=" + c.VrcHeightValue.ToString("0.###");
                    if (want != lastHeightSent)
                    {
                        lastHeightSent = want;
                        SendFloat(c.OscIp, c.OscPort, "/avatar/parameters/" + param, (float)c.VrcHeightValue);
                        HeightStatus = "Sent " + param + " = " + Math.Round(c.VrcHeightValue * 100) + "%" + (avatarName != null ? " on " + avatarName : "") + (auto ? " (found automatically)" : "");
                    }
                }
            }
            else { lastHeightSent = null; HeightStatus = !c.VrcHeightOn ? "Off" : "Waiting for VRChat"; }

            // ---- account: invites
            Api.Tick(c, running ? LastLocation : null, this);
        }

        void OnExit(Config c)
        {
            Thread.Sleep(3000);   // let VRChat finish its log
            bool graceful = ClosedNormally();
            if (graceful) { RelaunchStatus = "VRChat closed normally (" + DateTime.Now.ToString("HH:mm") + ")"; return; }
            Engine.Log("VRChat crashed (no normal quit in its log).");
            if (!c.VrcRelaunch) { RelaunchStatus = "VRChat crashed at " + DateTime.Now.ToString("HH:mm") + " (relaunch is off)"; return; }
            if (string.IsNullOrEmpty(LastLocation)) { RelaunchStatus = "VRChat crashed, but no instance was known to rejoin"; return; }
            relaunches.RemoveAll(t => (DateTime.Now - t).TotalMinutes > 10);
            if (relaunches.Count >= 3) { RelaunchStatus = "VRChat crashed 3 times in 10 minutes: not relaunching again"; Notify("VRChat crashed", "Crashed 3 times in 10 minutes, so it wasn't relaunched."); return; }
            relaunchAt = DateTime.Now.AddSeconds(c.VrcRelaunchDelay);
            RelaunchStatus = "Relaunching into " + (LastWorld ?? "your instance") + " in " + c.VrcRelaunchDelay + " s…";
        }

        static readonly string LogDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow\VRChat\VRChat");

        // a normal quit writes "HandleApplicationQuit" / "Set Graceful Quit: True" at the end of VRChat's log
        static bool ClosedNormally()
        {
            try
            {
                FileInfo newest = null;
                foreach (FileInfo f in new DirectoryInfo(LogDir).GetFiles("output_log_*.txt"))
                    if (newest == null || f.LastWriteTime > newest.LastWriteTime) newest = f;
                if (newest == null) return true;
                using (FileStream fs = new FileStream(newest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long start = Math.Max(0, fs.Length - 256 * 1024);
                    fs.Seek(start, SeekOrigin.Begin);
                    byte[] b = new byte[fs.Length - start];
                    int n = fs.Read(b, 0, b.Length);
                    string tail = Encoding.UTF8.GetString(b, 0, n);
                    return tail.Contains("HandleApplicationQuit") || tail.Contains("Set Graceful Quit: True");
                }
            }
            catch { return true; }   // can't tell: don't relaunch
        }

        // VRChat's own launcher (the vrchat:// handler): launch.exe "<vrchat://launch?...>" [--no-vr]
        public static string LauncherPath()
        {
            try
            {
                using (RegistryKey k = Registry.ClassesRoot.OpenSubKey(@"VRChat\shell\open\command"))
                {
                    string cmd = k == null ? null : k.GetValue("") as string;
                    if (string.IsNullOrEmpty(cmd)) return null;
                    Match m = Regex.Match(cmd, "^\"([^\"]+)\"");
                    string path = m.Success ? m.Groups[1].Value : cmd.Split(' ')[0];
                    return File.Exists(path) ? path : null;
                }
            }
            catch { return null; }
        }

        public void Launch(string location, string type, bool desktop, string why)
        {
            Config c = getCfg();
            string launcher = LauncherPath();
            if (launcher == null) { RelaunchStatus = "Can't find VRChat's launcher (is VRChat installed through Steam?)"; return; }
            if (VrchatRunning()) { RelaunchStatus = "VRChat is already running"; return; }
            string url = "vrchat://launch?ref=vrchat.com&id=" + location;
            try
            {
                Process.Start(new ProcessStartInfo(launcher, "\"" + url + "\"" + (desktop ? " --no-vr" : "")) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(launcher) });
                if (why == "crash") relaunches.Add(DateTime.Now);
                RelaunchStatus = (why == "crash" ? "Relaunched after a crash" : why == "invite" ? "Joining your invite" : "Rejoining") +
                                 " (" + (desktop ? "desktop" : "VR") + ") at " + DateTime.Now.ToString("HH:mm");
                Engine.Log("VRChat: " + RelaunchStatus + " → " + location);
            }
            catch (Exception e) { RelaunchStatus = "Couldn't start VRChat: " + e.Message; }
        }
    }

    // ------------------------------------------------------------ avatar height: VRChat sends avatar parameters to port 9001
    public class AvatarOsc
    {
        public volatile string Status = "Off";
        public double EyeHeight = double.NaN;   // metres (VRChat's EyeHeightAsMeters)
        public volatile bool AvatarChanged;     // you switched avatars (VRChat sends /avatar/change)
        public volatile string AvatarId;        // the avatar you're wearing (from /avatar/change)
        UdpClient udp; Thread thread; volatile bool on;
        DateTime nextTry;

        public void Enable(bool want)
        {
            if (want && udp == null && DateTime.Now >= nextTry)
            {
                try
                {
                    UdpClient u = new UdpClient();
                    u.ExclusiveAddressUse = true;   // never share the port: another OSC app on 9001 keeps it
                    u.Client.Bind(new IPEndPoint(IPAddress.Loopback, 9001));
                    udp = u; on = true;
                    thread = new Thread(Receive) { IsBackground = true, Name = "Avatar OSC" };
                    thread.Start();
                    Status = double.IsNaN(EyeHeight) ? "Listening (change or reset your avatar's height to read it)" : "Listening";
                }
                catch { Status = "Port 9001 is used by another OSC app, so VRChat's avatar data can't be read"; nextTry = DateTime.Now.AddSeconds(15); }
            }
            else if (!want && udp != null)
            {
                on = false;
                try { udp.Close(); } catch { }
                udp = null; Status = "Off"; EyeHeight = double.NaN;
            }
        }

        void Receive()
        {
            IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
            while (on)
            {
                try { byte[] b = udp.Receive(ref from); Parse(b, 0, b.Length); }
                catch { if (!on) return; Thread.Sleep(100); }
            }
        }

        void Parse(byte[] b, int start, int len)
        {
            int p = start, end = start + len;
            string addr = ReadStr(b, ref p, end);
            if (addr == "#bundle")
            {
                p += 8;   // time tag
                while (p + 4 <= end)
                {
                    int size = (b[p] << 24) | (b[p + 1] << 16) | (b[p + 2] << 8) | b[p + 3];
                    p += 4;
                    if (size <= 0 || p + size > end) return;
                    Parse(b, p, size);
                    p += size;
                }
                return;
            }
            if (addr == "/avatar/change")
            {
                string tags0 = ReadStr(b, ref p, end);
                if (tags0 == ",s") { string id = ReadStr(b, ref p, end); if (id.StartsWith("avtr_")) AvatarId = id; }
                AvatarChanged = true; return;
            }
            if (addr == "/avatar/parameters/EyeHeightAsMeters")
            {
                string tags = ReadStr(b, ref p, end);
                if (tags == ",f" && p + 4 <= end)
                {
                    byte[] f = { b[p + 3], b[p + 2], b[p + 1], b[p] };
                    EyeHeight = BitConverter.ToSingle(f, 0);
                    Status = "Listening";
                }
            }
        }

        static string ReadStr(byte[] b, ref int p, int end)
        {
            int s = p;
            while (p < end && b[p] != 0) p++;
            string r = Encoding.UTF8.GetString(b, s, p - s);
            p = (p + 4) & ~3;   // skip the terminator + padding to 4 bytes
            return r;
        }
    }

    // ------------------------------------------------------------ a minimal WebSocket client (wss://), text messages only
    public class PipeSocket : IDisposable
    {
        readonly TcpClient tcp; readonly System.Net.Security.SslStream ssl;
        readonly object sendLock = new object();
        static readonly Random rnd = new Random();

        public PipeSocket(string host, string path, string userAgent)
        {
            tcp = new TcpClient(); tcp.ReceiveTimeout = 0;
            if (!tcp.ConnectAsync(host, 443).Wait(15000)) throw new Exception("couldn't reach " + host);
            ssl = new System.Net.Security.SslStream(tcp.GetStream(), false);
            ssl.AuthenticateAsClient(host, null, System.Security.Authentication.SslProtocols.Tls12 | (System.Security.Authentication.SslProtocols)12288 /* TLS 1.3 */, true);
            byte[] key = new byte[16]; lock (rnd) rnd.NextBytes(key);
            string req = "GET " + path + " HTTP/1.1\r\nHost: " + host + "\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                         "Sec-WebSocket-Key: " + Convert.ToBase64String(key) + "\r\nSec-WebSocket-Version: 13\r\nUser-Agent: " + userAgent + "\r\n\r\n";
            byte[] rb = Encoding.ASCII.GetBytes(req);
            ssl.Write(rb, 0, rb.Length); ssl.Flush();
            // response headers, up to the blank line
            StringBuilder head = new StringBuilder();
            while (!head.ToString().EndsWith("\r\n\r\n"))
            {
                int b = ssl.ReadByte();
                if (b < 0 || head.Length > 16384) throw new Exception("no answer from " + host);
                head.Append((char)b);
            }
            string first = head.ToString().Split('\n')[0].Trim();
            if (!first.Contains(" 101")) throw new Exception("refused (" + first + ")");
            tcp.ReceiveTimeout = 180000;   // nothing for 3 minutes: assume the connection died and reconnect
        }

        void ReadExact(byte[] buf, int n)
        {
            int got = 0;
            while (got < n) { int r = ssl.Read(buf, got, n - got); if (r <= 0) throw new IOException("connection closed"); got += r; }
        }

        // next text message, or null when the server closes the connection
        public string Receive()
        {
            MemoryStream msg = new MemoryStream();
            byte[] h = new byte[8];
            while (true)
            {
                ReadExact(h, 2);
                bool fin = (h[0] & 0x80) != 0; int op = h[0] & 0x0F;
                bool masked = (h[1] & 0x80) != 0; long len = h[1] & 0x7F;
                if (len == 126) { ReadExact(h, 2); len = (h[0] << 8) | h[1]; }
                else if (len == 127) { ReadExact(h, 8); len = 0; for (int i = 0; i < 8; i++) len = (len << 8) | h[i]; }
                if (len > 16 * 1024 * 1024) throw new IOException("message too big");
                byte[] mask = new byte[4]; if (masked) ReadExact(mask, 4);
                byte[] data = new byte[len]; ReadExact(data, (int)len);
                if (masked) for (int i = 0; i < data.Length; i++) data[i] ^= mask[i % 4];
                if (op == 8) return null;                       // close
                if (op == 9) { Send(0xA, data); continue; }       // ping -> pong
                if (op == 0xA) continue;                          // pong
                msg.Write(data, 0, data.Length);
                if (fin) return Encoding.UTF8.GetString(msg.ToArray());
            }
        }

        // client frames are always masked
        void Send(int op, byte[] data)
        {
            lock (sendLock)
            {
                MemoryStream f = new MemoryStream();
                f.WriteByte((byte)(0x80 | op));
                if (data.Length < 126) f.WriteByte((byte)(0x80 | data.Length));
                else { f.WriteByte(0x80 | 126); f.WriteByte((byte)(data.Length >> 8)); f.WriteByte((byte)data.Length); }
                byte[] mask = new byte[4]; lock (rnd) rnd.NextBytes(mask);
                f.Write(mask, 0, 4);
                for (int i = 0; i < data.Length; i++) f.WriteByte((byte)(data[i] ^ mask[i % 4]));
                byte[] b = f.ToArray();
                ssl.Write(b, 0, b.Length); ssl.Flush();
            }
        }

        public void Dispose()
        {
            try { Send(8, new byte[0]); } catch { }
            try { ssl.Dispose(); } catch { }
            try { tcp.Close(); } catch { }
        }
    }

    // ------------------------------------------------------------ VRChat account (api.vrchat.cloud)
    // The password is only used for the login request and never saved; the session cookies are saved encrypted
    // for this Windows user (DPAPI) in %LOCALAPPDATA%\OSC Stats\vrchat_session.bin.
    public class VrcApi
    {
        const string Base = "https://api.vrchat.cloud/api/1";
        static readonly Uri BaseUri = new Uri("https://api.vrchat.cloud/");
        public static string UserAgent { get { return "OSCStats/" + Updater.CurrentText.TrimStart('v') + " (github.com/LittleMaiden/OSC-Stats)"; } }
        static readonly string SessionFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"OSC Stats\vrchat_session.bin");
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        CookieContainer jar = new CookieContainer();
        public volatile string UserId, DisplayName;
        public volatile string Status = "Not logged in";
        public volatile string InviteStatus = "";
        public volatile string TwoFactorKind;   // "totp" / "emailOtp" while waiting for a code
        public bool LoggedIn { get { return UserId != null; } }

        readonly HashSet<string> seen = new HashSet<string>();
        readonly Dictionary<string, string> names = new Dictionary<string, string>();   // usr_ id -> display name
        Thread pipe; volatile bool pipeOn; DateTime nextPoll = DateTime.MinValue, pipeDownSince = DateTime.MinValue;
        volatile bool pipeConnected;
        Config cfg; VrcFeatures owner; volatile string location;

        // ---- HTTP
        string Call(string method, string path, object body, string basic, out int code)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(Base + path);
            req.Method = method; req.UserAgent = UserAgent; req.CookieContainer = jar; req.Timeout = 15000;
            req.Accept = "application/json";
            if (basic != null) req.Headers["Authorization"] = "Basic " + basic;
            if (body != null)
            {
                byte[] data = Encoding.UTF8.GetBytes(Json.Serialize(body));
                req.ContentType = "application/json"; req.ContentLength = data.Length;
                using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            }
            else if (method != "GET") req.ContentLength = 0;
            try
            {
                using (HttpWebResponse r = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) { code = (int)r.StatusCode; return sr.ReadToEnd(); }
            }
            catch (WebException we)
            {
                HttpWebResponse r = we.Response as HttpWebResponse;
                if (r == null) { code = 0; return we.Message; }
                using (r) using (StreamReader sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) { code = (int)r.StatusCode; return sr.ReadToEnd(); }
            }
        }

        static Dictionary<string, object> Obj(string json)
        {
            try { return Json.Deserialize<Dictionary<string, object>>(json); } catch { return null; }
        }

        static string ErrorOf(string json, int code)
        {
            Dictionary<string, object> d = Obj(json); object e;
            if (d != null && d.TryGetValue("error", out e))
            {
                Dictionary<string, object> ed = e as Dictionary<string, object>; object m;
                if (ed != null && ed.TryGetValue("message", out m)) return Convert.ToString(m).Trim('"');
                return Convert.ToString(e);
            }
            return code == 0 ? json : "HTTP " + code;
        }

        // ---- login
        public string Login(string user, string pass)
        {
            jar = new CookieContainer(); UserId = null; TwoFactorKind = null;
            string basic = Convert.ToBase64String(Encoding.UTF8.GetBytes(Uri.EscapeDataString(user.Trim()) + ":" + Uri.EscapeDataString(pass)));
            int code; string r = Call("GET", "/auth/user", null, basic, out code);
            return AfterAuth(r, code);
        }

        string AfterAuth(string r, int code)
        {
            if (code != 200) { Status = "Login failed: " + ErrorOf(r, code); return Status; }
            Dictionary<string, object> d = Obj(r); object o;
            if (d != null && d.TryGetValue("requiresTwoFactorAuth", out o))
            {
                System.Collections.ArrayList kinds = o as System.Collections.ArrayList;
                TwoFactorKind = kinds != null && kinds.Contains("emailOtp") ? "emailOtp" : "totp";
                Status = TwoFactorKind == "emailOtp" ? "Enter the code VRChat emailed you" : "Enter the code from your authenticator app";
                return Status;
            }
            if (d != null && d.TryGetValue("id", out o))
            {
                UserId = Convert.ToString(o);
                object dn; DisplayName = d.TryGetValue("displayName", out dn) ? Convert.ToString(dn) : UserId;
                TwoFactorKind = null;
                Status = "Logged in as " + DisplayName;
                SaveSession();
                StartPipeline();
                return Status;
            }
            Status = "Login failed: unexpected answer from VRChat";
            return Status;
        }

        public string Verify(string code2fa)
        {
            if (TwoFactorKind == null) return Status;
            string path = TwoFactorKind == "emailOtp" ? "/auth/twofactorauth/emailotp/verify" : "/auth/twofactorauth/totp/verify";
            int code; string r = Call("POST", path, new Dictionary<string, object> { { "code", code2fa.Trim().Replace(" ", "") } }, null, out code);
            if (code != 200) { Status = "Code not accepted: " + ErrorOf(r, code); return Status; }
            r = Call("GET", "/auth/user", null, null, out code);
            return AfterAuth(r, code);
        }

        public void Logout()
        {
            pipeOn = false;
            int code; try { if (LoggedIn) Call("PUT", "/logout", null, null, out code); } catch { }
            UserId = null; DisplayName = null; TwoFactorKind = null; jar = new CookieContainer();
            try { File.Delete(SessionFile); } catch { }
            Status = "Not logged in";
        }

        void SaveSession()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                foreach (Cookie ck in jar.GetCookies(BaseUri))
                    if (ck.Name == "auth" || ck.Name == "twoFactorAuth") sb.Append(ck.Name).Append('=').Append(ck.Value).Append('\n');
                byte[] enc = System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(sb.ToString()), null,
                    System.Security.Cryptography.DataProtectionScope.CurrentUser);
                Directory.CreateDirectory(Path.GetDirectoryName(SessionFile));
                File.WriteAllBytes(SessionFile, enc);
            }
            catch { }
        }

        // saved session: check it's still valid (in the background)
        public void LoadSession()
        {
            try
            {
                if (!File.Exists(SessionFile)) return;
                string s = Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(SessionFile), null,
                    System.Security.Cryptography.DataProtectionScope.CurrentUser));
                foreach (string line in s.Split('\n'))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0) jar.Add(new Cookie(line.Substring(0, eq), line.Substring(eq + 1), "/", "api.vrchat.cloud"));
                }
                Status = "Checking your saved VRChat login…";
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        int code; string r = Call("GET", "/auth/user", null, null, out code);
                        Dictionary<string, object> d = Obj(r);
                        if (code == 200 && d != null && d.ContainsKey("id")) AfterAuth(r, code);
                        else { Status = "Your VRChat login expired: log in again"; try { File.Delete(SessionFile); } catch { } }
                    }
                    catch (Exception e) { Status = "Couldn't reach VRChat: " + e.Message; }
                });
            }
            catch { }
        }

        string AuthToken()
        {
            foreach (Cookie ck in jar.GetCookies(BaseUri)) if (ck.Name == "auth") return ck.Value;
            return null;
        }

        // ---- your friends (id, display name), for the auto invite picker; cached for 5 minutes
        List<KeyValuePair<string, string>> friendCache; DateTime friendsAt;
        public List<KeyValuePair<string, string>> Friends(out string error)
        {
            error = null;
            if (!LoggedIn) { error = "Log in to your VRChat account (below) to pick from your friends"; return new List<KeyValuePair<string, string>>(); }
            if (friendCache != null && (DateTime.Now - friendsAt).TotalMinutes < 5) return friendCache;
            List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
            HashSet<string> ids = new HashSet<string>();
            foreach (string offline in new[] { "false", "true" })
                for (int offset = 0; offset < 5000; offset += 100)
                {
                    int code; string r = Call("GET", "/auth/user/friends?offline=" + offline + "&n=100&offset=" + offset, null, null, out code);
                    if (code != 200) { error = "Couldn't load your friends: " + ErrorOf(r, code); return friendCache ?? list; }
                    System.Collections.ArrayList page = Json.Deserialize<System.Collections.ArrayList>(r);
                    foreach (object o in page)
                    {
                        Dictionary<string, object> f = o as Dictionary<string, object>;
                        string id = S(f, "id"), dn = S(f, "displayName");
                        if (id != null && ids.Add(id)) { list.Add(new KeyValuePair<string, string>(id, dn ?? id)); lock (names) names[id] = dn ?? id; }
                    }
                    if (page.Count < 100) break;
                }
            list.Sort((a, b) => string.Compare(a.Value, b.Value, StringComparison.OrdinalIgnoreCase));
            friendCache = list; friendsAt = DateTime.Now;
            return list;
        }

        // ---- an invite to yourself (arrives in VRChat's notifications); null = sent
        public string InviteMyself(string location)
        {
            if (!LoggedIn) return "not logged in";
            int code; string r = Call("POST", "/invite/myself/to/" + location, null, null, out code);
            return code == 200 ? null : ErrorOf(r, code);
        }

        // ---- the "request invite" reply message (one of your VRChat message slots)
        public string SaveReplyMessage(int slot, string text)
        {
            if (!LoggedIn) return "Log in first";
            int code; string r = Call("PUT", "/message/" + UserId + "/requestResponse/" + slot, new Dictionary<string, object> { { "message", text } }, null, out code);
            return code == 200 ? null : ErrorOf(r, code);
        }

        // ---- notifications: the pipeline (websocket) for instant ones, polling as a fallback
        void StartPipeline()
        {
            if (pipeOn) return;
            pipeOn = true;
            pipe = new Thread(PipeLoop) { IsBackground = true, Name = "VRChat pipeline" };
            pipe.Start();
        }

        void PipeLoop()
        {
            int fails = 0;
            while (pipeOn && LoggedIn)
            {
                string token = AuthToken();
                if (token == null) return;
                try
                {
                    // .NET's ClientWebSocket can't send a User-Agent, which VRChat requires, so this is a small
                    // WebSocket client of its own (TLS + the RFC 6455 handshake and frames)
                    using (PipeSocket ws = new PipeSocket("pipeline.vrchat.cloud", "/?authToken=" + Uri.EscapeDataString(token), UserAgent))
                    {
                        pipeConnected = true; fails = 0;
                        Engine.Log("VRChat: connected to notifications.");
                        string text;
                        while (pipeOn && (text = ws.Receive()) != null)
                        {
                            Dictionary<string, object> m = Obj(text); object type, content;
                            if (m == null || !m.TryGetValue("type", out type)) continue;
                            string ty = Convert.ToString(type);
                            if (ty != "notification") continue;
                            if (!m.TryGetValue("content", out content)) continue;
                            Dictionary<string, object> n = content as Dictionary<string, object> ?? Obj(Convert.ToString(content));
                            if (n != null) try { Handle(n); } catch (Exception he) { Note("Invite handling failed: " + he.Message); }
                        }
                    }
                }
                catch (Exception e) { if (fails == 0) Engine.Log("VRChat notifications: " + e.Message + " (retrying)"); }
                pipeConnected = false;
                if (pipeDownSince == DateTime.MinValue) pipeDownSince = DateTime.Now;
                fails++;
                Thread.Sleep(Math.Min(60, 5 * fails) * 1000);
            }
            pipeConnected = false;
        }

        // called every second from the VRChat tab's thread
        public void Tick(Config c, string currentLocation, VrcFeatures f)
        {
            cfg = c; owner = f; location = currentLocation;
            if (!LoggedIn) return;
            bool wanted = c.VrcAutoInvite || c.VrcReplyOthers || c.VrcAcceptInvites;
            // the pipeline can't connect: check notifications every 20 s instead
            if (wanted && !pipeConnected && DateTime.Now >= nextPoll)
            {
                nextPoll = DateTime.Now.AddSeconds(20);
                ThreadPool.QueueUserWorkItem(delegate { Poll(); });
            }
        }

        void Poll()
        {
            try
            {
                int code; string r = Call("GET", "/auth/user/notifications?type=all&hidden=false&n=30", null, null, out code);
                if (code == 401) { Status = "Your VRChat login expired: log in again"; UserId = null; return; }
                if (code != 200) return;
                System.Collections.ArrayList list = Json.Deserialize<System.Collections.ArrayList>(r);
                foreach (object o in list)
                {
                    Dictionary<string, object> n = o as Dictionary<string, object>;
                    object created;
                    // only fresh ones (the list keeps old notifications)
                    if (n != null && n.TryGetValue("created_at", out created))
                    {
                        DateTime t;
                        if (DateTime.TryParse(Convert.ToString(created), null, System.Globalization.DateTimeStyles.RoundtripKind, out t) && (DateTime.UtcNow - t.ToUniversalTime()).TotalMinutes > 5) continue;
                    }
                    if (n != null) Handle(n);
                }
            }
            catch { }
        }

        static string S(Dictionary<string, object> d, string k) { object o; return d != null && d.TryGetValue(k, out o) && o != null ? Convert.ToString(o) : null; }

        string NameOf(string userId, string fallback)
        {
            lock (names) { string n; if (names.TryGetValue(userId, out n)) return n; }
            try
            {
                int code; string r = Call("GET", "/users/" + userId, null, null, out code);
                string dn = code == 200 ? S(Obj(r), "displayName") : null;
                if (dn != null) { lock (names) names[userId] = dn; return dn; }
            }
            catch { }
            return fallback ?? userId;
        }

        bool Whitelisted(string userId, string displayName)
        {
            // entries are "usr_...|Display name" (from the picker), or a bare ID or display name
            foreach (string w in cfg.VrcWhitelist)
                foreach (string part in w.Split('|'))
                {
                    string e = part.Trim();
                    if (e.Length == 0) continue;
                    if (string.Equals(e, userId, StringComparison.OrdinalIgnoreCase) || string.Equals(e, displayName, StringComparison.OrdinalIgnoreCase)) return true;
                }
            return false;
        }

        void Handle(Dictionary<string, object> n)
        {
            string id = S(n, "id"), type = S(n, "type"), from = S(n, "senderUserId");
            if (id == null || from == null || cfg == null) return;
            lock (seen) { if (!seen.Add(id)) return; }
            if (type != "requestInvite" && type != "invite") return;
            string who = NameOf(from, S(n, "senderUsername"));
            bool listed = Whitelisted(from, who);
            int code; string r;

            if (type == "requestInvite")
            {
                string loc = location;
                if (listed && cfg.VrcAutoInvite)
                {
                    if (loc == null) { Note("Invite request from " + who + ": you're not in a world right now"); return; }
                    r = Call("POST", "/invite/" + from, new Dictionary<string, object> { { "instanceId", loc } }, null, out code);
                    if (code == 200) { Call("PUT", "/auth/user/notifications/" + id + "/hide", null, null, out code); Note("Invited " + who + " (whitelist)", true); }
                    else Note("Couldn't invite " + who + ": " + ErrorOf(r, code));
                }
                else if (!listed && cfg.VrcReplyOthers)
                {
                    r = Call("POST", "/invite/" + id + "/response", new Dictionary<string, object> { { "responseSlot", cfg.VrcReplySlot } }, null, out code);
                    Note(code == 200 ? "Replied to " + who + "'s invite request with your message" : "Couldn't reply to " + who + ": " + ErrorOf(r, code), code == 200);
                }
            }
            else if (type == "invite" && listed && cfg.VrcAcceptInvites)
            {
                object det; n.TryGetValue("details", out det);
                Dictionary<string, object> dd = det as Dictionary<string, object> ?? Obj(Convert.ToString(det));
                string loc = S(dd, "worldId"), world = S(dd, "worldName") ?? "a world";
                if (loc == null) return;
                if (!VrcFeatures.VrchatRunning())
                {
                    Note("Accepted " + who + "'s invite to " + world + ": starting VRChat", true);
                    string t = loc.Contains("~group(") ? "Group" : loc.Contains("~hidden(") ? "Friends+" : loc.Contains("~friends(") ? "Friends" :
                               loc.Contains("~private(") ? (loc.Contains("~canRequestInvite") ? "Invite+" : "Invite") : "Public";
                    owner.Launch(loc, t, !ProcessUtil.IsRunning("vrserver"), "invite");
                }
                else Note(who + " invited you to " + world + ": accept it in VRChat (a running game can't be moved from outside)", true);
            }
        }

        void Note(string s, bool popup = false)
        {
            InviteStatus = DateTime.Now.ToString("HH:mm") + "  " + s;
            Engine.Log("VRChat: " + s);
            if (popup && owner != null) owner.Notify("VRChat", s);
        }
    }
}
