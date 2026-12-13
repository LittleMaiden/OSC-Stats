// VRChat tab (C# 5): crash relaunch into the same instance, avatar height (from VRChat's OSC output), and a
// VRChat account login for auto invite (whitelist) and invite handling.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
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
        internal readonly OscTraffic Traffic = new OscTraffic();
        public readonly AvatarOsc Avatar;

        public VrcFeatures() { Avatar = new AvatarOsc(Traffic); }
        public volatile string RelaunchStatus = "Watching for crashes";
        internal volatile bool ManagedRestart;
        public volatile string LastLocation, LastType, LastWorld;   // the instance you were last in
        public volatile string PrevLocation, PrevWorld;             // the one before it (while VRChat runs: where "rejoin" invites you)
        public Action<string, string> Notify = delegate { };        // title, text -> VR popup + log

        Func<Config> getCfg; Func<InstanceInfo> getInst; Func<string> getMode;
        Thread thread;
        volatile bool stopping;
        public volatile bool FaceTrackingRunning;
        int discoveredOscPort;
        DateTime nextOscDiscovery;
        static readonly Regex OscPortLog = new Regex(@"Advertising Service VRChat-Client-[\w-]+ of type OSC on (\d{1,5})\b");
        internal const string FaceTrackingSteam = "steam://run/3329480";
        internal const string FaceTrackingDownloads = "https://github.com/benaclejames/VRCFaceTracking/releases";
        internal string FaceTrackingStatus
        {
            get
            {
                if (Avatar.FaceTracking >= 0 || Avatar.EyeTracking >= 0)
                {
                    return "VRChat eye " + TrackingStatus(Avatar.EyeTracking) + " · face " + TrackingStatus(Avatar.FaceTracking) +
                        (Avatar.NativeFaceAvatar == 1 ? " · native face avatar" : "");
                }
                return (FaceTrackingRunning ? "VRCFaceTracking running" : "VRCFaceTracking not running") + " · " + Avatar.QueryStatus;
            }
        }

        static string TrackingStatus(int value) { return value < 0 ? "unknown" : value == 0 ? "off" : "active"; }
        bool wasRunning; string lastMode = "VR";
        DateTime relaunchAt = DateTime.MaxValue;
        readonly List<DateTime> relaunches = new List<DateTime>();
        volatile bool rejoinRequest;
        public void RequestRejoin() { rejoinRequest = true; }
        public volatile string HeightStatus = "Off";
        string lastHeightSent;
        DateTime lastHeightSentAt;
        string avatarScaleWorld;
        int pendingAvatarHeight = -1;

        internal void RequestAvatarHeight(double metres)
        {
            int centimeters = (int)Math.Round(Math.Max(Config.MinVrcHeight, Math.Min(Config.MaxVrcHeight, metres)) * 100);
            Interlocked.Exchange(ref pendingAvatarHeight, centimeters);
        }

        public static bool IsAuto(string p) { return string.IsNullOrEmpty(p) || p.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase); }

        // your avatar's ID from VRChat's log ("Saving Avatar Data:avtr_..." is only written for your own avatar)
        static readonly Regex SavingAvatar = new Regex(@"Saving Avatar Data:(avtr_[0-9a-fA-F-]+)");
        static readonly Regex AvatarPattern = new Regex(@"\Aavtr_[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\z");
        internal static bool IsAvatarId(string id) { return id != null && AvatarPattern.IsMatch(id); }
        internal string CurrentAvatar() { return Avatar.AvatarId ?? LogAvatarId(); }
        internal volatile bool Sleeping;
        internal volatile bool Running;
        internal volatile string AutomationStatus = "";
        internal volatile string AvatarSwitchStatus = "";
        bool sleepHandled;
        readonly VrcAvatarDeparture avatarDeparture = new VrcAvatarDeparture();
        string statusAccount;
        SleepPresenceSync sleepPresence;
        CookieContainer sleepSession;
        DateTime nextSleepRestore;
        readonly SleepMicrophone microphone = new SleepMicrophone();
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
        bool SendFloat(string ip, int port, string address, float value)
        {
            MemoryStream ms = new MemoryStream();
            Action<byte[]> str = b => { ms.Write(b, 0, b.Length); for (int i = 0, pad = 4 - b.Length % 4; i < pad; i++) ms.WriteByte(0); };
            str(Encoding.UTF8.GetBytes(address)); str(Encoding.ASCII.GetBytes(",f"));
            byte[] f = BitConverter.GetBytes(value); Array.Reverse(f); ms.Write(f, 0, 4);
            byte[] pkt = ms.ToArray();
            try { using (var u = new UdpClient()) OscSender.SendPacket(u, pkt, ip, port, Traffic); return true; }
            catch { return false; }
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
            try
            {
                while (!stopping)
                {
                    try { Tick(); } catch (Exception e) { Engine.Log("VRChat tab: " + e.Message); }
                    Thread.Sleep(1000);
                }
            }
            finally
            {
                RestoreSleep();
                Avatar.Enable(false, true, false);
            }
        }

        public void Stop() { stopping = true; if (thread != null) thread.Join(1500); }

        internal int OscPort(Config cfg)
        {
            int discovered = Volatile.Read(ref discoveredOscPort);
            return cfg.VrcOscQuery && cfg.OscPort == 9000 && discovered > 0 &&
                (cfg.OscIp == "127.0.0.1" || string.Equals(cfg.OscIp, "localhost", StringComparison.OrdinalIgnoreCase))
                ? discovered : cfg.OscPort;
        }

        internal static int AvatarScalePort(Config cfg, int discovered)
        {
            IPAddress address;
            bool local = string.Equals(cfg.OscIp, "localhost", StringComparison.OrdinalIgnoreCase) ||
                (IPAddress.TryParse(cfg.OscIp, out address) && IPAddress.IsLoopback(address));
            return cfg.VrcOscQuery && local && discovered > 0 ? discovered : cfg.OscPort;
        }

        internal static int FindAdvertisedOscPort(string log)
        {
            MatchCollection matches = OscPortLog.Matches(log);
            int port;
            return matches.Count > 0 && int.TryParse(matches[matches.Count - 1].Groups[1].Value, out port) && port >= 1 && port <= 65535 ? port : 0;
        }

        static int DiscoverOscPort()
        {
            try
            {
                var dir = new DirectoryInfo(LogDir);
                FileInfo newest = null;
                foreach (FileInfo file in dir.GetFiles("output_log_*.txt"))
                    if (newest == null || file.CreationTimeUtc > newest.CreationTimeUtc) newest = file;
                if (newest == null) return 0;
                using (var stream = new FileStream(newest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream))
                {
                    char[] prefix = new char[256 * 1024];
                    int count = reader.ReadBlock(prefix, 0, prefix.Length);
                    int port = FindAdvertisedOscPort(new string(prefix, 0, count));
                    if (stream.Length > prefix.Length)
                    {
                        stream.Seek(Math.Max(0, stream.Length - prefix.Length), SeekOrigin.Begin);
                        reader.DiscardBufferedData();
                        count = reader.ReadBlock(prefix, 0, prefix.Length);
                        int latest = FindAdvertisedOscPort(new string(prefix, 0, count));
                        if (latest != 0) return latest;
                    }
                    return port;
                }
            }
            catch (IOException) { return 0; }
            catch (UnauthorizedAccessException) { return 0; }
        }

        void Tick()
        {
            Config c = getCfg();
            bool running = VrchatRunning();
            Running = running;
            if (running != wasRunning || DateTime.UtcNow >= nextOscDiscovery)
            {
                Volatile.Write(ref discoveredOscPort, running && c.VrcOscQuery ? DiscoverOscPort() : 0);
                FaceTrackingRunning = ProcessUtil.IsRunning("VRCFaceTracking") || ProcessUtil.IsRunning("VRCFaceTracking.Avalonia");
                nextOscDiscovery = DateTime.UtcNow.AddSeconds(5);
            }
            if (!running && wasRunning) Avatar.ClearTracking();
            InstanceInfo inst = getInst();
            string nextInstance = running && inst != null ? inst.Location : null;
            UpdateExitAvatar(c, running, nextInstance);
            SyncSleep(c, running);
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
            if (ManagedRestart) relaunchAt = DateTime.MaxValue;
            else if (!running && wasRunning) OnExit(c);
            wasRunning = running;
            if (!running && DateTime.Now >= relaunchAt)
            {
                relaunchAt = DateTime.MaxValue;
                if (c.VrcRelaunch) Launch(LastLocation, LastType, CrashRelaunchUsesDesktop(lastMode, ProcessUtil.IsRunning("vrserver")), "crash");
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
            Avatar.Enable(c.VrcAvatarOsc || c.VrcOscQuery || c.VrcHeightOn, c.VrcOscQuery, c.VrcAvatarOsc || c.VrcHeightOn);
            UpdateAvatarHeight(c, running, nextInstance);

            // ---- account: invites
            Api.Tick(c, nextInstance, this);
        }

        void UpdateExitAvatar(Config c, bool running, string instance)
        {
            DateTime now = DateTime.UtcNow;
            if (avatarDeparture.Observe(now, running, instance, c.VrcAutoAvatar))
                AvatarSwitchStatus = running ? "Exit avatar queued while VRChat changes worlds." : "Selecting exit avatar…";
            if (!c.VrcAutoAvatar) { AvatarSwitchStatus = ""; return; }
            if (avatarDeparture.Due == DateTime.MaxValue) return;

            string desired = c.VrcExitAvatar;
            if (running && (avatarDeparture.Confirming || now >= avatarDeparture.Due) &&
                !string.IsNullOrEmpty(desired) && string.Equals(Avatar.AvatarId, desired, StringComparison.OrdinalIgnoreCase))
            {
                AvatarSwitchStatus = "VRChat confirmed the exit avatar.";
                avatarDeparture.Due = DateTime.MaxValue;
                return;
            }
            if (now < avatarDeparture.Due) return;
            avatarDeparture.Due = DateTime.MaxValue;
            if (avatarDeparture.Confirming && avatarDeparture.Attempts >= 2)
            {
                AvatarSwitchStatus = "Selection sent. VRChat has yet to confirm the avatar in game.";
                return;
            }
            if (!IsAvatarId(desired)) { AvatarSwitchStatus = "Enter a valid exit avatar ID."; return; }
            string account = Api.UserId;
            if (account == null) { AvatarSwitchStatus = "Sign in to VRChat to switch avatars."; return; }
            avatarDeparture.Attempts++;
            try
            {
                Api.SelectAvatar(desired, account);
                avatarDeparture.Confirming = running && Avatar.Listening;
                if (avatarDeparture.Confirming)
                {
                    AvatarSwitchStatus = "Selection sent. Waiting for VRChat to report the avatar.";
                    avatarDeparture.Due = DateTime.UtcNow.AddSeconds(8);
                }
                else AvatarSwitchStatus = "VRChat accepted the exit avatar selection.";
            }
            catch (Exception e)
            {
                avatarDeparture.Confirming = false;
                AvatarSwitchStatus = "Avatar switch failed · " + e.Message;
                if (avatarDeparture.Attempts < 2) avatarDeparture.Due = DateTime.UtcNow.AddSeconds(8);
            }
        }

        void SyncSleep(Config c, bool running)
        {
            bool asleep = running && Sleeping;
            DateTime now = DateTime.UtcNow;
            if (asleep != sleepHandled)
            {
                sleepHandled = asleep;
                if (!asleep) { AutomationStatus = "Sleep mode ended."; RestoreSleep(); return; }

                AutomationStatus = "Sleep mode active.";
                if (c.VrcSleepMute)
                {
                    try { microphone.Mute(); }
                    catch (Exception e) { AutomationStatus = "Microphone mute failed · " + e.Message; }
                }
            }

            string account = Api.UserId;
            bool changeStatus = asleep && c.VrcSleepAutoStatus && account != null;
            if (sleepPresence != null && (!changeStatus || statusAccount != account))
            {
                if (now >= nextSleepRestore) RestoreSleepStatus(now);
                if (sleepPresence != null) return;
            }
            if (!changeStatus)
            {
                if (asleep && c.VrcSleepAutoStatus)
                    AutomationStatus = "Sign in to VRChat to apply your sleep status.";
                return;
            }

            if (sleepPresence == null)
            {
                try { sleepSession = Api.SessionFor(account); }
                catch (InvalidOperationException) { return; }
                statusAccount = account;
                sleepPresence = new SleepPresenceSync();
            }
            sleepPresence.Apply(c.VrcSleepStatus, c.VrcSleepText, now,
                () => Api.ReadPresence(statusAccount, sleepSession), presence => Api.SetPresence(statusAccount, presence, sleepSession));
            if (!string.IsNullOrEmpty(sleepPresence.Status)) AutomationStatus = sleepPresence.Status;
        }

        void RestoreSleep()
        {
            try { microphone.Restore(); }
            catch (Exception e) { AutomationStatus = "Microphone restore failed · " + e.Message; }
            RestoreSleepStatus(DateTime.UtcNow);
        }

        void RestoreSleepStatus(DateTime now)
        {
            if (sleepPresence == null) return;
            nextSleepRestore = now.AddSeconds(15);
            bool restored = sleepPresence.Restore(
                () => Api.ReadPresence(statusAccount, sleepSession), presence => Api.SetPresence(statusAccount, presence, sleepSession));
            if (!string.IsNullOrEmpty(sleepPresence.Status) && (!restored || sleepPresence.Status == "Sleep status restored."))
                AutomationStatus = sleepPresence.Status;
            if (restored)
            {
                sleepPresence = null;
                statusAccount = null;
                sleepSession = null;
                nextSleepRestore = DateTime.MinValue;
            }
        }

        void UpdateAvatarHeight(Config c, bool running, string world)
        {
            // ---- native VRChat avatar scaling: target eye height in metres
            if (avatarScaleWorld != world)
            {
                avatarScaleWorld = world;
                Avatar.HeightScalingAllowed = -1;
                lastHeightSent = null;
            }
            if (Avatar.AvatarChanged) { Avatar.AvatarChanged = false; lastHeightSent = null; }
            int heightRequest = Interlocked.Exchange(ref pendingAvatarHeight, -1);
            double irl = c.VrcIrlHeight ? c.IrlAvatarHeight() : double.NaN;
            if (c.VrcIrlHeight)
            {
                heightRequest = -1;   // the slider is off while IRL height is used
                if (double.IsNaN(irl)) { lastHeightSent = null; HeightStatus = "Use IRL height: calibrate your height on the Playspace tab first."; return; }
            }
            bool enforce = c.VrcHeightOn || c.VrcIrlHeight;
            if ((enforce || heightRequest >= 0) && running && Avatar.HeightScalingAllowed == 0)
            {
                lastHeightSent = null;
                HeightStatus = "This VRChat world disables avatar scaling.";
            }
            else if ((enforce || heightRequest >= 0) && running)
            {
                double metres = c.VrcIrlHeight ? irl : heightRequest >= 0 ? heightRequest / 100.0 : Math.Max(Config.MinVrcHeight, Math.Min(Config.MaxVrcHeight, c.VrcHeightMeters));
                int oscPort = AvatarScalePort(c, Volatile.Read(ref discoveredOscPort));
                string want = c.OscIp + ":" + oscPort + "=" + metres.ToString("0.00");
                DateTime now = DateTime.UtcNow;
                if (heightRequest >= 0 || HeightEnforcementDue(want != lastHeightSent, (now - lastHeightSentAt).TotalSeconds, Avatar.EyeHeight, metres))
                {
                    lastHeightSentAt = now;
                    lastHeightSent = SendFloat(c.OscIp, oscPort, "/avatar/eyeheight", (float)metres) ? want : null;
                }
                HeightStatus = lastHeightSent == null ? "Could not send avatar height to OSC port " + oscPort + "." :
                    Math.Abs(Avatar.EyeHeight - metres) < 0.005 ? "VRChat eye height · " + metres.ToString("0.00") + " m" :
                    "Sent " + metres.ToString("0.00") + " m to OSC port " + oscPort + " · waiting for VRChat.";
            }
            else { lastHeightSent = null; HeightStatus = !enforce ? "Off" : "Waiting for VRChat"; }
        }

        internal static bool HeightEnforcementDue(bool targetChanged, double elapsed, double current, double target)
        {
            return targetChanged || elapsed >= 5 || (elapsed >= 1 && Math.Abs(current - target) >= 0.005);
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

        internal static bool CrashRelaunchUsesDesktop(string lastMode, bool steamVrRunning)
        {
            // Missing frame timings during a crash cannot tell us how VRChat was launched.
            return !steamVrRunning && lastMode == "Desktop";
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
            TryLaunchInstance(location, desktop, why);
        }

        internal bool TryLaunchInstance(string location, bool desktop, string why)
        {
            string url = InstanceLaunchUrl(location);
            if (url == null) { RelaunchStatus = "VRChat’s instance address is unavailable."; return false; }
            string launcher = LauncherPath();
            if (launcher == null) { RelaunchStatus = "Can't find VRChat's launcher (is VRChat installed through Steam?)"; return false; }
            if (VrchatRunning()) { RelaunchStatus = "VRChat is already running"; return false; }
            try
            {
                using (Process.Start(new ProcessStartInfo(launcher, "\"" + url + "\"" + (desktop ? " --no-vr" : "")) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(launcher) })) { }
                if (why == "crash") relaunches.Add(DateTime.Now);
                RelaunchStatus = (why == "crash" ? "Relaunched after a crash" : why == "invite" ? "Joining your invite" : "Rejoining") +
                                 " (" + (desktop ? "desktop" : "VR") + ") at " + DateTime.Now.ToString("HH:mm");
                Engine.Log("VRChat: " + RelaunchStatus + " → " + location);
                return true;
            }
            catch (Exception e) { RelaunchStatus = "Couldn't start VRChat: " + e.Message; return false; }
        }

        internal bool TryJoinInvite(string location, string type)
        {
            string url = InstanceLaunchUrl(location);
            if (url == null) { RelaunchStatus = "VRChat’s instance address is unavailable."; return false; }
            try
            {
                if (VrchatRunning())
                {
                    // VRChat already open: hand the link to the running client over its URL pipe (what VRCX does).
                    // Opening vrchat:// through the shell goes to the launcher, which starts a second client.
                    if (!SendToRunningClient(url))
                    {
                        RelaunchStatus = "VRChat didn't open the invite. Be in a world (not loading) and try again.";
                        Engine.Log("VRChat: " + RelaunchStatus);
                        return false;
                    }
                    RelaunchStatus = "Opened the invited instance (" + type + ") in VRChat at " + DateTime.Now.ToString("HH:mm");
                    Engine.Log("VRChat: " + RelaunchStatus);
                    return true;
                }
                using (Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })) { }
                RelaunchStatus = "Joining invited instance (" + type + ") at " + DateTime.Now.ToString("HH:mm");
                Engine.Log("VRChat: " + RelaunchStatus);
                return true;
            }
            catch (Exception e)
            {
                RelaunchStatus = "Couldn't join invited instance: " + e.Message;
                Engine.Log("VRChat: " + RelaunchStatus);
                return false;
            }
        }

        // VRChat listens on \\.\pipe\VRChatURLLaunchPipe while running ("VRCNP" in its log) for vrchat:// launch links.
        static bool SendToRunningClient(string url)
        {
            try
            {
                using (var pipe = new System.IO.Pipes.NamedPipeClientStream(".", "VRChatURLLaunchPipe", System.IO.Pipes.PipeDirection.InOut))
                {
                    pipe.Connect(1500);
                    byte[] data = System.Text.Encoding.UTF8.GetBytes(url);
                    pipe.Write(data, 0, data.Length);
                    pipe.Flush();
                    // VRChat answers with one byte after it takes the link. Closing before that breaks its
                    // write ("VRCNP connection error: Pipe is broken") and the link is dropped, so wait for it.
                    var reply = new byte[1];
                    var read = pipe.ReadAsync(reply, 0, 1);
                    if (!read.Wait(3000) || read.Result != 1)
                    {
                        Engine.Log("VRChat: no answer from the URL pipe.");
                        return false;
                    }
                    // same as VRCX (Dotnet/IPC/VRCIPC.cs): 1 = VRChat took the link, anything else = refused
                    Engine.Log("VRChat: URL pipe answered " + reply[0] + ".");
                    return reply[0] == 1;
                }
            }
            catch (Exception e)
            {
                Engine.Log("VRChat: URL pipe failed (" + e.GetType().Name + "): " + e.Message);
                return false;
            }
        }

        internal static string InstanceLaunchUrl(string location)
        {
            return !string.IsNullOrEmpty(location) && Regex.IsMatch(location, @"\Awrld_[0-9a-fA-F-]+:[A-Za-z0-9_().,:~+/=-]+\z")
                ? "vrchat://launch?ref=vrchat.com&id=" + location : null;
        }
    }

    // ------------------------------------------------------------ VRChat avatar OSC output
    public class AvatarOsc
    {
        readonly OscTraffic traffic;
        public AvatarOsc() : this(null) { }
        internal AvatarOsc(OscTraffic traffic) { this.traffic = traffic; }

        public volatile string Status = "Off";
        public double EyeHeight = double.NaN;
        internal volatile int HeightScalingAllowed = -1;
        public volatile bool AvatarChanged;     // you switched avatars (VRChat sends /avatar/change)
        public volatile string AvatarId;        // the avatar you're wearing (from /avatar/change)
        public volatile string QueryStatus = "Off";
        public volatile int EyeTracking = -1, FaceTracking = -1, NativeFaceAvatar = -1;
        volatile UdpClient udp;
        internal bool Listening { get { return udp != null; } }
        VrcOscQuery query;
        volatile bool readHeight;
        bool queryMode;
        DateTime nextTry;

        public void Enable(bool want, bool oscQuery, bool height)
        {
            readHeight = height;
            if (!height) { EyeHeight = double.NaN; Status = "Off"; }
            if (udp != null && (!want || queryMode != oscQuery))
            {
                UdpClient previous = udp;
                udp = null;
                previous.Close();
                if (query != null) { query.Dispose(); query = null; }
                ClearTracking();
                Status = QueryStatus = "Off";
                nextTry = DateTime.MinValue;
            }
            if (queryMode != oscQuery) { queryMode = oscQuery; nextTry = DateTime.MinValue; }
            if (!want) { QueryStatus = "Off"; return; }
            if (want && udp == null && DateTime.Now >= nextTry)
            {
                UdpClient listener = null;
                try
                {
                    listener = new UdpClient();
                    listener.ExclusiveAddressUse = true;
                    listener.Client.Bind(new IPEndPoint(IPAddress.Loopback, oscQuery ? 0 : 9001));
                    int port = ((IPEndPoint)listener.Client.LocalEndPoint).Port;
                    if (oscQuery) query = new VrcOscQuery(port);
                    udp = listener;
                    QueryStatus = oscQuery ? "OSCQuery ready · UDP " + port : "Legacy OSC · UDP 9001";
                    if (height) Status = "Waiting for avatar height";
                    new Thread(() => Receive(listener)) { IsBackground = true, Name = "Avatar OSC" }.Start();
                }
                catch (Exception e)
                {
                    udp = null;
                    if (listener != null) listener.Close();
                    if (query != null) { query.Dispose(); query = null; }
                    QueryStatus = oscQuery ? "OSCQuery unavailable · retrying" : "Port 9001 unavailable · retrying";
                    if (height) Status = QueryStatus;
                    Engine.Log(QueryStatus + " (" + e.Message + ").");
                    nextTry = DateTime.Now.AddSeconds(15);
                }
            }
            else if (height && udp != null && Status == "Off") Status = "Waiting for avatar height";
        }

        internal void ClearTracking()
        {
            AvatarId = null;
            EyeHeight = double.NaN;
            HeightScalingAllowed = -1;
            EyeTracking = FaceTracking = NativeFaceAvatar = -1;
        }

        void Receive(UdpClient listener)
        {
            IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
            while (udp == listener)
            {
                try
                {
                    byte[] b = listener.Receive(ref from);
                    if (udp != listener) return;
                    if (traffic != null && b.Length >= 4 && (b[0] == '/' || b[0] == '#')) traffic.RecordReceive();
                    Parse(b, 0, b.Length, 0);
                }
                catch (ObjectDisposedException) { return; }
                catch (SocketException) { if (udp != listener) return; Thread.Sleep(100); }
            }
        }

        void Parse(byte[] b, int start, int len, int depth)
        {
            int p = start, end = start + len;
            string addr = ReadStr(b, ref p, end);
            if (addr == "#bundle")
            {
                if (depth >= 16) return;
                p += 8;   // time tag
                while (p + 4 <= end)
                {
                    int size = (b[p] << 24) | (b[p + 1] << 16) | (b[p + 2] << 8) | b[p + 3];
                    p += 4;
                    if (size <= 0 || size > end - p) return;
                    Parse(b, p, size, depth + 1);
                    p += size;
                }
                return;
            }
            if (addr == "/avatar/change")
            {
                EyeHeight = double.NaN;
                NativeFaceAvatar = -1;
                string tags0 = ReadStr(b, ref p, end);
                if (tags0 == ",s") { string id = ReadStr(b, ref p, end); if (id.StartsWith("avtr_")) AvatarId = id; }
                AvatarChanged = true; return;
            }
            if (addr == "/avatar/eyeheightscalingallowed")
            {
                string tags = ReadStr(b, ref p, end);
                if (tags == ",T" || tags == ",F") HeightScalingAllowed = tags == ",T" ? 1 : 0;
                return;
            }
            if (readHeight && (addr == "/avatar/eyeheight" || addr == "/avatar/parameters/EyeHeightAsMeters"))
            {
                string tags = ReadStr(b, ref p, end);
                if (tags == ",f" && p + 4 <= end)
                {
                    byte[] f = { b[p + 3], b[p + 2], b[p + 1], b[p] };
                    float metres = BitConverter.ToSingle(f, 0);
                    if (!float.IsNaN(metres) && !float.IsInfinity(metres)) { EyeHeight = metres; Status = "Listening"; }
                }
            }
            else if (addr == "/avatar/parameters/UserEyeTracking" || addr == "/avatar/parameters/UserFaceTracking" || addr == "/avatar/avatarfullfacetracking")
            {
                string tags = ReadStr(b, ref p, end);
                if (tags != ",T" && tags != ",F") return;
                int value = tags == ",T" ? 1 : 0;
                if (addr == "/avatar/parameters/UserEyeTracking") EyeTracking = value;
                else if (addr == "/avatar/parameters/UserFaceTracking") FaceTracking = value;
                else NativeFaceAvatar = value;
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
            tcp = new TcpClient(); tcp.ReceiveTimeout = 15000; tcp.SendTimeout = 5000;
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
    internal sealed class VrcInviteNotification : VrcInviteRequest
    {
        internal readonly string WorldName;

        internal VrcInviteNotification(string id, string account, string senderId, string displayName, string location, string worldName)
            : base(id, account, senderId, displayName, location) { WorldName = worldName; }
    }

    internal class VrcInviteRequest
    {
        internal readonly string Id, Account, SenderId, DisplayName, Location;
        internal readonly DateTime Expires = DateTime.UtcNow.AddSeconds(10);
        internal volatile byte[] Icon;
        internal VrcInviteRequest(string id, string account, string senderId, string displayName, string location)
        { Id = id; Account = account; SenderId = senderId; DisplayName = displayName; Location = location; }

        internal Bitmap RenderIcon(byte[] data)
        {
            var icon = new Bitmap(96, 96);
            using (Graphics g = Graphics.FromImage(icon))
            {
                if (data != null)
                    try
                    {
                        using (var stream = new MemoryStream(data, false))
                        using (Image image = Image.FromStream(stream))
                        {
                            int edge = Math.Min(image.Width, image.Height);
                            g.DrawImage(image, new Rectangle(0, 0, 96, 96), (image.Width - edge) / 2,
                                (image.Height - edge) / 2, edge, edge, GraphicsUnit.Pixel);
                            return icon;
                        }
                    }
                    catch { }
                g.Clear(Color.SteelBlue);
                using (var font = new Font("Segoe UI", 37, FontStyle.Bold))
                using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(System.Globalization.StringInfo.GetNextTextElement(DisplayName), font, Brushes.White,
                        new RectangleF(0, 0, 96, 96), format);
            }
            return icon;
        }
    }

    public class VrcApi
    {
        const string Base = "https://api.vrchat.cloud/api/1";
        static readonly Uri BaseUri = new Uri("https://api.vrchat.cloud/");
        public static string UserAgent { get { return "OSCStats/" + Updater.CurrentText.TrimStart('v') + " (github.com/LittleMaiden/OSC-Stats)"; } }
        static readonly string DefaultSessionFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"OSC Stats\vrchat_session.bin");
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        readonly string sessionFile;

        public VrcApi() : this(DefaultSessionFile) { }
        internal VrcApi(string sessionFile) { this.sessionFile = sessionFile; }

        const int AccountLimit = 3;
        readonly object authGate = new object();
        volatile CookieContainer jar = new CookieContainer();
        CookieContainer pendingLogin;
        string rememberedAccount;
        internal volatile string LegacyWhitelistOwner;
        sealed class SavedAccount
        {
            internal readonly string Id, Name, Cookies;
            internal SavedAccount(string id, string name, string cookies) { Id = id; Name = name; Cookies = cookies; }
        }
        volatile SavedAccount[] savedAccounts = new SavedAccount[0];
        internal KeyValuePair<string, string>[] SavedAccounts
        {
            get { return Array.ConvertAll(savedAccounts, a => new KeyValuePair<string, string>(a.Id, a.Name)); }
        }
        public volatile string UserId, DisplayName;
        internal event Action<string, string, bool> FriendshipChanged;
        public volatile string Status = "Not logged in";
        public volatile string InviteStatus = "";
        public volatile string TwoFactorKind;   // "totp" / "emailOtp" while waiting for a code
        public bool LoggedIn { get { return UserId != null; } }

        readonly HashSet<string> seen = new HashSet<string>();
        readonly Dictionary<string, Queue<DateTime>> invitePromptSpam = new Dictionary<string, Queue<DateTime>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> names = new Dictionary<string, string>();   // usr_ id -> display name
        DateTime nextPoll = DateTime.MinValue;
        PipeSocket activePipe;
        volatile bool pipeConnected;
        volatile Config cfg;
        VrcFeatures owner;
        volatile string location;
        readonly object inviteGate = new object();
        readonly Queue<VrcInviteRequest> inviteRequests = new Queue<VrcInviteRequest>();
        readonly Queue<VrcInviteNotification> inviteNotifications = new Queue<VrcInviteNotification>();

        bool CanPromptInvite
        {
            get
            {
                Config config = cfg;
                return config != null && config.VrcAutoInvite && config.VrcPromptInviteRequests &&
                    UserId != null && !string.IsNullOrEmpty(location);
            }
        }

        VrcInviteRequest PeekInviteRequest()
        {
            if (!CanPromptInvite) { inviteRequests.Clear(); return null; }
            while (inviteRequests.Count > 0)
            {
                VrcInviteRequest request = inviteRequests.Peek();
                if (request.Expires <= DateTime.UtcNow || request.Account != UserId || request.Location != location)
                {
                    inviteRequests.Dequeue();
                    continue;
                }
                if (!Whitelisted(request.SenderId, request.DisplayName)) return request;
                inviteRequests.Dequeue();
                RespondToInviteRequest(request, true, true);
            }
            return null;
        }

        internal VrcInviteRequest ActiveInviteRequest { get { lock (inviteGate) return PeekInviteRequest(); } }
        VrcInviteNotification PeekInviteNotification()
        {
            if (cfg == null || !cfg.VrcPromptInvites) { inviteNotifications.Clear(); return null; }
            while (inviteNotifications.Count > 0)
            {
                VrcInviteNotification invite = inviteNotifications.Peek();
                if (invite.Expires > DateTime.UtcNow && invite.Account == UserId) return invite;
                inviteNotifications.Dequeue();
            }
            return null;
        }
        internal VrcInviteNotification ActiveInviteNotification { get { lock (inviteGate) return PeekInviteNotification(); } }

        internal void ResolveInviteRequest(VrcInviteRequest request, bool accept)
        {
            lock (inviteGate)
            {
                if (request == null || request != PeekInviteRequest()) return;
                inviteRequests.Dequeue();
            }
            RespondToInviteRequest(request, accept, false);
        }

        void RespondToInviteRequest(VrcInviteRequest request, bool accept, bool auto)
        {
            CookieContainer session = jar;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    lock (authGate)
                    {
                        if (session != jar || request.Account != UserId || request.Location != location || cfg == null || !cfg.VrcAutoInvite) return;
                        bool listed = Whitelisted(request.SenderId, request.DisplayName);
                        if (auto ? !listed : !CanPromptInvite) return;
                        if (accept || listed) SendRequestedInvite(request.Id, request.SenderId, request.DisplayName, request.Location, listed);
                        else
                        {
                            int code;
                            string result = Call("PUT", "/auth/user/notifications/" + Uri.EscapeDataString(request.Id) + "/hide", null, null, out code);
                            Note(code >= 200 && code < 300 ? "Declined " + request.DisplayName + "'s invite request" :
                                "Couldn't decline " + request.DisplayName + "'s request: " + ErrorOf(result, code));
                        }
                    }
                }
                catch (Exception e) { if (request.Account == UserId) Note("Couldn't respond to the invite request: " + e.Message); }
            });
        }

        internal void ResolveInviteNotification(VrcInviteNotification invite, bool join)
        {
            lock (inviteGate)
            {
                if (invite == null || invite != PeekInviteNotification()) return;
                inviteNotifications.Dequeue();
            }
            CookieContainer session = jar;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    lock (authGate)
                    {
                        if (session != jar || invite.Account != UserId) return;
                        if (join && (owner == null || !owner.TryJoinInvite(invite.Location, InviteInstanceType(invite.Location))))
                        {
                            Note("Couldn't open " + invite.DisplayName + "'s invite to " + invite.WorldName, true);
                            return;
                        }
                        int code;
                        string result = Call("PUT", "/auth/user/notifications/" + Uri.EscapeDataString(invite.Id) + "/hide", null, null, out code, session);
                        if (join) Note("Opening " + invite.DisplayName + "'s invite to " + invite.WorldName);
                        else Note(code >= 200 && code < 300 ? "Declined " + invite.DisplayName + "'s invite" :
                            "Couldn't decline " + invite.DisplayName + "'s invite: " + ErrorOf(result, code));
                    }
                }
                catch (Exception e) { if (invite.Account == UserId) Note("Couldn't respond to the invite: " + e.Message); }
            });
        }

        bool AllowInvitePrompt(string sender)
        {
            if (string.IsNullOrEmpty(sender)) return false;
            DateTime cutoff = DateTime.UtcNow.AddSeconds(-2);
            lock (inviteGate)
            {
                Queue<DateTime> recent;
                if (!invitePromptSpam.TryGetValue(sender, out recent))
                {
                    recent = new Queue<DateTime>();
                    invitePromptSpam[sender] = recent;
                }
                while (recent.Count > 0 && recent.Peek() < cutoff) recent.Dequeue();
                if (recent.Count >= 2) return false;
                recent.Enqueue(DateTime.UtcNow);
                return true;
            }
        }

        void QueueInviteNotification(string id, string sender, string displayName, string location, string worldName, string iconUrl)
        {
            if (cfg == null || !cfg.VrcPromptInvites) return;
            if (!AllowInvitePrompt(sender)) return;
            if (UserId == null || VrcFeatures.InstanceLaunchUrl(location) == null) return;
            VrcInviteNotification invite = new VrcInviteNotification(id, UserId, sender, displayName, location, worldName);
            lock (inviteGate)
            {
                PeekInviteNotification();
                if (inviteNotifications.Count >= 8) return;
                inviteNotifications.Enqueue(invite);
            }
            LoadInviteIcon(invite, iconUrl);
        }

        void QueueInviteRequest(string id, string sender, string displayName, string iconUrl)
        {
            if (!CanPromptInvite || Whitelisted(sender, displayName)) return;
            if (!AllowInvitePrompt(sender)) return;
            VrcInviteRequest request;
            lock (inviteGate)
            {
                PeekInviteRequest();
                string account = UserId, instance = location;
                if (!CanPromptInvite || account == null || instance == null || inviteRequests.Count >= 8) return;
                request = new VrcInviteRequest(id, account, sender, displayName, instance);
                inviteRequests.Enqueue(request);
            }
            LoadInviteIcon(request, iconUrl);
        }

        static void LoadInviteIcon(VrcInviteRequest request, string iconUrl)
        {
            Uri icon;
            if (Uri.TryCreate(iconUrl, UriKind.Absolute, out icon) && icon.Scheme == Uri.UriSchemeHttps &&
                (icon.Host.EndsWith(".vrchat.cloud", StringComparison.OrdinalIgnoreCase) ||
                    icon.Host.EndsWith(".vrchat.com", StringComparison.OrdinalIgnoreCase)))
                ThreadPool.QueueUserWorkItem(delegate { request.Icon = PopupMedia.Download(icon.AbsoluteUri, 1024 * 1024); });
        }

        // ---- HTTP
        string Call(string method, string path, object body, string basic, out int code, CookieContainer cookies = null)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(Base + path);
            req.Method = method; req.UserAgent = UserAgent; req.CookieContainer = cookies ?? jar; req.Timeout = 15000;
            req.Accept = "application/json";
            if (basic != null) req.Headers["Authorization"] = "Basic " + basic;
            try
            {
                if (body != null)
                {
                    byte[] data = Encoding.UTF8.GetBytes(Json.Serialize(body));
                    req.ContentType = "application/json"; req.ContentLength = data.Length;
                    using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                }
                else if (method != "GET") req.ContentLength = 0;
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

        internal CookieContainer SessionFor(string user)
        {
            lock (authGate)
            {
                RequireAccount(user);
                return jar;
            }
        }

        internal string[] ReadPresence(string account, CookieContainer session)
        {
            int code;
            string response = Call("GET", "/auth/user", null, null, out code, session);
            if (code != 200) throw new InvalidOperationException(ErrorOf(response, code));
            var user = Obj(response);
            if (S(user, "id") != account) throw new InvalidOperationException("VRChat returned a different account.");
            object mode, text;
            if (!user.TryGetValue("status", out mode))
                throw new InvalidOperationException("VRChat did not return your status.");
            user.TryGetValue("statusDescription", out text);
            return new[] { Convert.ToString(mode), Convert.ToString(text) };
        }

        internal void SetPresence(string account, string[] presence, CookieContainer session)
        {
            if (string.IsNullOrEmpty(account) || session == null)
                throw new InvalidOperationException("Sign into the same VRChat account first.");
            int code;
            string response = Call("PUT", "/users/" + Uri.EscapeDataString(account),
                new Dictionary<string, object> { { "status", presence[0] }, { "statusDescription", presence[1] } }, null, out code, session);
            if (code != 200) throw new InvalidOperationException(ErrorOf(response, code));
        }

        internal void SelectAvatar(string id, string account)
        {
            if (!VrcFeatures.IsAvatarId(id)) throw new InvalidOperationException("VRChat login and a valid avatar ID are required.");
            CookieContainer cookies = SessionFor(account);
            int code;
            string response = Call("PUT", "/avatars/" + id + "/select", null, null, out code, cookies);
            if (code != 200 && code != 204) throw new InvalidOperationException(ErrorOf(response, code));
        }

        internal InstanceProfile PlayerProfile(string account, InstancePlayer player)
        {
            CookieContainer session = SessionFor(account);
            int code;
            string userId = Uri.EscapeDataString(player.Id);
            string response = Call("GET", "/users/" + userId, null, null, out code, session);
            if (code != 200) throw new InvalidOperationException(ErrorOf(response, code));
            var user = Obj(response);
            bool isFriend;
            bool? friendship = bool.TryParse(S(user, "isFriend"), out isFriend) ? (bool?)isFriend : null;
            if (!friendship.HasValue)
            {
                string status = Call("GET", "/user/" + Uri.EscapeDataString(player.Id) + "/friendStatus", null, null, out code, session);
                if (code == 200 && bool.TryParse(S(Obj(status), "isFriend"), out isFriend)) friendship = isFriend;
            }
            response = Call("GET", "/profile/" + userId, null, null, out code, session);
            if (code != 200) throw new InvalidOperationException(ErrorOf(response, code));
            var profile = Obj(response);
            if (profile == null || S(profile, "id") != player.Id)
                throw new InvalidOperationException("VRChat returned an invalid public profile.");
            if (session != jar || account != UserId) throw new InvalidOperationException("The active VRChat account changed.");
            return new InstanceProfile(player.Id, NormalizeBio(S(profile, "bio")), S(user, "currentAvatar") ?? "", friendship);
        }

        void RequireAccount(string account)
        {
            if (account == null || account != UserId) throw new InvalidOperationException("The active VRChat account changed.");
        }

        internal void PlayerAction(string account, string target, string action)
        {
            lock (authGate)
            {
                RequireAccount(account);
                if (account == target) throw new InvalidOperationException("Choose another player.");
                string method, path;
                object body = null;
                switch (action)
                {
                    case "friend": method = "POST"; path = "/user/" + Uri.EscapeDataString(target) + "/friendRequest"; break;
                    case "unfriend": method = "DELETE"; path = "/auth/user/friends/" + Uri.EscapeDataString(target); break;
                    case "unblock":
                        method = "PUT";
                        path = "/auth/user/unplayermoderate";
                        body = new Dictionary<string, string> { { "moderated", target }, { "type", "block" } };
                        break;
                    case "mute": case "unmute": case "block": case "hideAvatar": case "showAvatar":
                        method = "POST";
                        path = "/auth/user/playermoderations";
                        body = new Dictionary<string, string> { { "moderated", target }, { "type", action } };
                        break;
                    default: throw new ArgumentException("Unknown player action.");
                }
                int code;
                string response = Call(method, path, body, null, out code);
                Dictionary<string, object> result = Obj(response);
                if (code < 200 || code >= 300 || (result != null && result.ContainsKey("error")))
                    throw new InvalidOperationException("VRChat rejected the action" + (code == 0 ? "" : " (HTTP " + code + ")") +
                        ". " + ErrorOf(response, code));
                if (action == "friend" || action == "unfriend") friendCache = null;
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
            lock (authGate)
            {
                pendingLogin = new CookieContainer(); TwoFactorKind = null;
                string basic = Convert.ToBase64String(Encoding.UTF8.GetBytes(Uri.EscapeDataString(user.Trim()) + ":" + Uri.EscapeDataString(pass)));
                int code; string r = Call("GET", "/auth/user", null, basic, out code, pendingLogin);
                return AfterAuth(r, code, pendingLogin, null);
            }
        }

        string AfterAuth(string r, int code, CookieContainer cookies, string expected)
        {
            if (code != 200) { Status = "Login failed: " + ErrorOf(r, code); return Status; }
            Dictionary<string, object> d = Obj(r); object o;
            if (expected == null && d != null && d.TryGetValue("requiresTwoFactorAuth", out o))
            {
                System.Collections.ArrayList kinds = o as System.Collections.ArrayList;
                TwoFactorKind = kinds != null && kinds.Contains("emailOtp") ? "emailOtp" : "totp";
                Status = TwoFactorKind == "emailOtp" ? "Enter the code VRChat emailed you" : "Enter the code from your authenticator app";
                return Status;
            }
            string id = S(d, "id");
            if (!string.IsNullOrEmpty(id) && (expected == null || id == expected))
            {
                var accounts = new List<SavedAccount>(savedAccounts);
                int index = accounts.FindIndex(a => a.Id == id);
                if (index < 0 && accounts.Count >= AccountLimit)
                {
                    pendingLogin = null; TwoFactorKind = null;
                    return Status = "Three accounts are already saved. Remove an account to add another.";
                }
                var text = new StringBuilder();
                foreach (Cookie cookie in cookies.GetCookies(BaseUri))
                    if (cookie.Name == "auth" || cookie.Name == "twoFactorAuth")
                        text.Append(cookie.Name).Append('=').Append(cookie.Value).Append('\n');
                if (text.Length == 0) return Status = "VRChat returned no reusable login session.";
                string name = S(d, "displayName") ?? id;
                var account = new SavedAccount(id, name, text.ToString());
                if (index < 0) accounts.Add(account); else accounts[index] = account;
                WriteAccounts(accounts.ToArray(), id);
                Activate(cookies, account);
                pendingLogin = null;
                TwoFactorKind = null;
                return Status = "Logged in as " + name;
            }
            Status = "Login failed: unexpected answer from VRChat";
            return Status;
        }

        public string Verify(string code2fa)
        {
            lock (authGate)
            {
                if (TwoFactorKind == null || pendingLogin == null) return Status;
                string path = TwoFactorKind == "emailOtp" ? "/auth/twofactorauth/emailotp/verify" : "/auth/twofactorauth/totp/verify";
                int code; string r = Call("POST", path, new Dictionary<string, object> { { "code", code2fa.Trim().Replace(" ", "") } }, null, out code, pendingLogin);
                if (code != 200) return Status = "Code not accepted: " + ErrorOf(r, code);
                r = Call("GET", "/auth/user", null, null, out code, pendingLogin);
                return AfterAuth(r, code, pendingLogin, null);
            }
        }

        public void Logout()
        {
            lock (authGate)
            {
                if (UserId != null) RemoveAccount(UserId);
                else { pendingLogin = null; TwoFactorKind = null; Status = "Not logged in"; }
            }
        }

        void Activate(CookieContainer cookies, SavedAccount account)
        {
            UserId = null;
            lock (inviteGate) inviteRequests.Clear();
            jar = cookies;
            if (activePipe != null) { activePipe.Dispose(); activePipe = null; }
            pipeConnected = false;
            nextPoll = DateTime.MinValue;
            friendCache = null;
            lock (seen) seen.Clear();
            InviteStatus = "";
            DisplayName = account == null ? null : account.Name;
            if (account == null) return;
            UserId = account.Id;
            new Thread(() => PipeLoop(cookies)) { IsBackground = true, Name = "VRChat pipeline" }.Start();
        }

        internal void UseAccount(string id)
        {
            lock (authGate)
            {
                SavedAccount account = Array.Find(savedAccounts, entry => entry.Id == id);
                if (account == null || UserId == id) return;
                pendingLogin = null; TwoFactorKind = null;
                ValidateSession(account.Cookies, account.Id);
            }
        }

        internal void RemoveAccount(string id)
        {
            lock (authGate)
            {
                bool active = UserId == id;
                SavedAccount[] remaining = Array.FindAll(savedAccounts, a => a.Id != id);
                WriteAccounts(remaining, rememberedAccount == id ? null : rememberedAccount);
                if (active)
                {
                    int code;
                    try { Call("PUT", "/logout", null, null, out code); } catch (WebException) { }
                    finally { Activate(new CookieContainer(), null); }
                }
                Status = active || !LoggedIn ? "Not logged in" : "Logged in as " + DisplayName;
            }
        }

        void WriteAccounts(SavedAccount[] accounts, string activeId)
        {
            var entries = new List<Dictionary<string, string>>();
            foreach (SavedAccount a in accounts)
                entries.Add(new Dictionary<string, string> { { "id", a.Id }, { "name", a.Name }, { "cookies", a.Cookies } });
            string ownerId = LegacyWhitelistOwner ?? activeId;
            string payload = Json.Serialize(new Dictionary<string, object> { { "active", activeId }, { "accounts", entries }, { "legacyWhitelistOwner", ownerId } });
            byte[] encrypted = System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(payload), null,
                System.Security.Cryptography.DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(sessionFile));
            string temp = sessionFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, encrypted);
                if (File.Exists(sessionFile)) File.Replace(temp, sessionFile, null); else File.Move(temp, sessionFile);
                rememberedAccount = activeId;
                savedAccounts = accounts;
                LegacyWhitelistOwner = ownerId;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        void ValidateSession(string text, string expected)
        {
            var cookies = new CookieContainer();
            foreach (string line in text.Split('\n'))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq);
                if (key == "auth" || key == "twoFactorAuth")
                    cookies.Add(new Cookie(key, line.Substring(eq + 1), "/", "api.vrchat.cloud"));
            }
            Status = "Checking saved VRChat login…";
            int code; string answer = Call("GET", "/auth/user", null, null, out code, cookies);
            AfterAuth(answer, code, cookies, expected);
        }

        public void LoadSession()
        {
            if (!File.Exists(sessionFile)) return;
            try
            {
                string payload = Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(
                    File.ReadAllBytes(sessionFile), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
                string cookies = null, expected = null;
                if (!payload.StartsWith("{", StringComparison.Ordinal)) cookies = payload;
                else
                {
                    var data = Obj(payload);
                    if (data == null) return;
                    var accounts = new List<SavedAccount>();
                    object values;
                    if (data.TryGetValue("accounts", out values) && values is System.Collections.ArrayList)
                        foreach (object value in (System.Collections.ArrayList)values)
                        {
                            var item = value as Dictionary<string, object>;
                            string id = S(item, "id"), secret = S(item, "cookies");
                            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(secret) || accounts.Exists(a => a.Id == id)) continue;
                            accounts.Add(new SavedAccount(id, S(item, "name") ?? id, secret));
                            if (accounts.Count == AccountLimit) break;
                        }
                    savedAccounts = accounts.ToArray();
                    rememberedAccount = S(data, "active");
                    LegacyWhitelistOwner = S(data, "legacyWhitelistOwner");
                    SavedAccount active = accounts.Find(a => a.Id == rememberedAccount);
                    if (active != null) { cookies = active.Cookies; expected = active.Id; }
                }
                if (cookies == null) return;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    lock (authGate)
                    {
                        if (LoggedIn || pendingLogin != null || rememberedAccount != expected) return;
                        try { ValidateSession(cookies, expected); }
                        catch (Exception e) { Status = "Could not restore the saved VRChat login: " + e.Message; }
                    }
                });
            }
            catch (Exception e) { Status = "Could not read the saved VRChat accounts: " + e.Message; }
        }

        // ---- your friends (id, display name), for the auto invite picker; cached for 5 minutes
        List<KeyValuePair<string, string>> friendCache; DateTime friendsAt;
        public List<KeyValuePair<string, string>> Friends(out string error)
        {
            error = null;
            CookieContainer cookies;
            List<KeyValuePair<string, string>> cached;
            lock (authGate)
            {
                if (!LoggedIn) { error = "Log in to your VRChat account to pick from your friends"; return new List<KeyValuePair<string, string>>(); }
                cookies = jar;
                cached = friendCache;
                if (cached != null && (DateTime.Now - friendsAt).TotalMinutes < 5) return cached;
            }
            List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
            HashSet<string> ids = new HashSet<string>();
            foreach (string offline in new[] { "false", "true" })
                for (int offset = 0; offset < 5000; offset += 100)
                {
                    int code; string r = Call("GET", "/auth/user/friends?offline=" + offline + "&n=100&offset=" + offset, null, null, out code, cookies);
                    if (code != 200) { error = "Couldn't load your friends: " + ErrorOf(r, code); return cached ?? list; }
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
            lock (authGate)
                if (jar == cookies) { friendCache = list; friendsAt = DateTime.Now; }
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
        public string SaveReplyMessage(int slot, string text) { return SaveMessage("requestResponse", slot, text); }

        // ---- the reply to an invite (VRChat's "response" message slots)
        public string SaveInviteReplyMessage(int slot, string text) { return SaveMessage("response", slot, text); }

        string SaveMessage(string kind, int slot, string text)
        {
            if (!LoggedIn) return "Log in first";
            int code; string r = Call("PUT", "/message/" + UserId + "/" + kind + "/" + slot, new Dictionary<string, object> { { "message", text } }, null, out code);
            return code == 200 ? null : ErrorOf(r, code);
        }

        bool Asleep { get { return owner != null && owner.Sleeping; } }

        // replies to an invite or invite request with one of your message slots
        void ReplyWithSlot(string id, string who, int slot, string what)
        {
            int code;
            string r = Call("POST", "/invite/" + Uri.EscapeDataString(id) + "/response", new Dictionary<string, object> { { "responseSlot", slot } }, null, out code);
            Note(code == 200 ? "Replied to " + who + "'s " + what + " with your message" : "Couldn't reply to " + who + ": " + ErrorOf(r, code), code == 200);
        }

        // ---- notifications: the pipeline (websocket) for instant ones, polling as a fallback
        void PipeLoop(CookieContainer cookies)
        {
            int fails = 0;
            while (jar == cookies && LoggedIn)
            {
                Cookie auth = cookies.GetCookies(BaseUri)["auth"];
                string token = auth == null ? null : auth.Value;
                if (token == null) return;
                try
                {
                    // .NET's ClientWebSocket can't send a User-Agent, which VRChat requires, so this is a small
                    // WebSocket client of its own (TLS + the RFC 6455 handshake and frames)
                    using (PipeSocket ws = new PipeSocket("pipeline.vrchat.cloud", "/?authToken=" + Uri.EscapeDataString(token), UserAgent))
                    {
                        lock (authGate)
                        {
                            if (jar != cookies) return;
                            activePipe = ws;
                            pipeConnected = true; fails = 0;
                        }
                        Engine.Log("VRChat: connected to notifications.");
                        string text;
                        while (jar == cookies && (text = ws.Receive()) != null)
                        {
                            Dictionary<string, object> m = Obj(text); object type, content;
                            if (m == null || !m.TryGetValue("type", out type)) continue;
                            string ty = Convert.ToString(type);
                            if (ty != "notification" && ty != "friend-add" && ty != "friend-delete") continue;
                            if (!m.TryGetValue("content", out content)) continue;
                            Dictionary<string, object> n = content as Dictionary<string, object> ?? Obj(Convert.ToString(content));
                            if (n != null)
                                lock (authGate)
                                    if (jar == cookies && LoggedIn)
                                    {
                                        if (ty == "notification")
                                        {
                                            try { Handle(n); } catch (Exception he) { Note("Invite handling failed: " + he.Message); }
                                        }
                                        else
                                        {
                                            string id = S(n, "userId");
                                            var changed = FriendshipChanged;
                                            friendCache = null;
                                            if (id != null && changed != null) changed(UserId, id, ty == "friend-add");
                                        }
                                    }
                        }
                    }
                }
                catch (Exception e) { if (jar == cookies && fails == 0) Engine.Log("VRChat notifications: " + e.Message + " (retrying)"); }
                lock (authGate)
                {
                    if (jar != cookies) return;
                    activePipe = null;
                    pipeConnected = false;
                }
                fails++;
                Thread.Sleep(Math.Min(60, 5 * fails) * 1000);
            }
        }

        // called every second from the VRChat tab's thread
        public void Tick(Config c, string currentLocation, VrcFeatures f)
        {
            cfg = c; owner = f; location = currentLocation;
            if (!LoggedIn) return;
            bool wanted = c.VrcAutoInvite || c.VrcReplyOthers || c.VrcPromptInvites || c.VrcReplyPopups || c.VrcSleepReplyInvites || c.VrcSleepReplyRequests;
            // the pipeline can't connect: check notifications every 20 s instead
            if (wanted && !pipeConnected && DateTime.Now >= nextPoll)
            {
                nextPoll = DateTime.Now.AddSeconds(20);
                CookieContainer cookies = jar;
                ThreadPool.QueueUserWorkItem(delegate { Poll(cookies); });
            }
        }

        void Poll(CookieContainer cookies)
        {
            try
            {
                int code; string r = Call("GET", "/auth/user/notifications?type=all&hidden=false&n=30", null, null, out code, cookies);
                if (code == 401)
                {
                    lock (authGate)
                        if (jar == cookies)
                        {
                            Activate(new CookieContainer(), null);
                            Status = "Your VRChat login expired. Log in again to renew it.";
                        }
                    return;
                }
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
                    if (n != null)
                        lock (authGate)
                        {
                            if (jar != cookies || !LoggedIn) return;
                            Handle(n);
                        }
                }
            }
            catch { }
        }

        static string S(Dictionary<string, object> d, string k) { object o; return d != null && d.TryGetValue(k, out o) && o != null ? Convert.ToString(o) : null; }

        static string NormalizeBio(string bio)
        {
            if (string.IsNullOrEmpty(bio)) return bio ?? "";
            string[][] symbols = {
                new[] { "＠", "@" }, new[] { "＃", "#" }, new[] { "＄", "$" }, new[] { "％", "%" },
                new[] { "＆", "&" }, new[] { "＝", "=" }, new[] { "＋", "+" }, new[] { "⁄", "/" },
                new[] { "＼", "\\" }, new[] { "˸", ":" }, new[] { "‚", "," }, new[] { "？", "?" },
                new[] { "ǃ", "!" }, new[] { "＂", "\"" }, new[] { "≺", "<" }, new[] { "≻", ">" },
                new[] { "․", "." }, new[] { "＾", "^" }, new[] { "｛", "{" }, new[] { "｝", "}" },
                new[] { "［", "[" }, new[] { "］", "]" }, new[] { "（", "(" }, new[] { "）", ")" },
                new[] { "｜", "|" }, new[] { "∗", "*" }
            };
            foreach (string[] symbol in symbols) bio = bio.Replace(symbol[0], symbol[1]);
            return Regex.Replace(bio, " +", " ").TrimEnd();
        }

        string NameOf(string userId, string fallback, bool includeIcon, out string iconUrl)
        {
            iconUrl = null;
            if (!includeIcon)
                lock (names) { string n; if (names.TryGetValue(userId, out n)) return n; }
            try
            {
                int code; string r = Call("GET", "/users/" + Uri.EscapeDataString(userId), null, null, out code);
                var profile = code == 200 ? Obj(r) : null;
                string dn = S(profile, "displayName");
                if (includeIcon)
                {
                    iconUrl = S(profile, "userIcon");
                    if (string.IsNullOrEmpty(iconUrl)) iconUrl = S(profile, "profilePicOverride");
                    if (string.IsNullOrEmpty(iconUrl)) iconUrl = S(profile, "currentAvatarThumbnailImageUrl");
                }
                if (dn != null) { lock (names) names[userId] = dn; return dn; }
            }
            catch { }
            return fallback ?? userId;
        }

        bool Whitelisted(string userId, string displayName)
        {
            return cfg.VrcWhitelistFor(UserId, LegacyWhitelistOwner).Exists(entry => WhitelistEntryAllows(entry, userId, displayName));
        }

        internal static bool WhitelistEntryAllows(string entry, string userId, string displayName)
        {
            string[] fields = entry.Split(new[] { '|' }, 2);
            string identity = fields[0].Trim();
            if (identity.Length == 0) return false;
            if (fields.Length > 1 || identity.StartsWith("usr_", StringComparison.OrdinalIgnoreCase))
                return string.Equals(identity, userId, StringComparison.OrdinalIgnoreCase);
            return string.Equals(identity, userId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(identity, displayName, StringComparison.OrdinalIgnoreCase);
        }

        void SendRequestedInvite(string id, string sender, string name, string instance, bool listed)
        {
            int code;
            string result = Call("POST", "/invite/" + Uri.EscapeDataString(sender),
                new Dictionary<string, object> { { "instanceId", instance } }, null, out code);
            if (code >= 200 && code < 300)
            {
                Note("Sent an invite to " + name + (listed ? " (whitelist)." : "."), true);
                Call("PUT", "/auth/user/notifications/" + Uri.EscapeDataString(id) + "/hide", null, null, out code);
            }
            else Note("Couldn't invite " + name + ": " + ErrorOf(result, code));
        }

        void Handle(Dictionary<string, object> n)
        {
            string id = S(n, "id"), type = S(n, "type"), from = S(n, "senderUserId");
            if (id == null || from == null || cfg == null) return;
            if (type == "inviteResponse" || type == "requestInviteResponse")
            {
                if (!cfg.VrcReplyPopups) return;
                lock (seen) { if (!seen.Add(id)) return; }
                HandleReply(n, type == "inviteResponse", from);
                return;
            }
            if (type != "requestInvite" && type != "invite") return;
            bool sleepReplyInvite = type == "invite" && cfg.VrcSleepReplyInvites && Asleep;
            if (type == "invite" && !cfg.VrcPromptInvites && !sleepReplyInvite) return;
            lock (seen) { if (!seen.Add(id)) return; }
            string iconUrl;
            bool knownEntry = Whitelisted(from, null);
            bool includeIcon = type == "invite" ? cfg.VrcPromptInvites : CanPromptInvite && !knownEntry;
            string who = NameOf(from, S(n, "senderUsername"), includeIcon, out iconUrl);
            bool listed = Whitelisted(from, who);
            int code; string r;

            if (type == "requestInvite")
            {
                string loc = location;
                if (listed && cfg.VrcAutoInvite)
                {
                    if (loc == null) { Note("Invite request from " + who + ": you're not in a world right now"); return; }
                    SendRequestedInvite(id, from, who, loc, true);
                }
                else if (!listed && cfg.VrcSleepReplyRequests && Asleep)
                    ReplyWithSlot(id, who, cfg.VrcSleepRequestSlot, "invite request (asleep)");
                else if (!listed && CanPromptInvite)
                    QueueInviteRequest(id, from, who, iconUrl);
                else if (!listed && cfg.VrcReplyOthers)
                {
                    r = Call("POST", "/invite/" + id + "/response", new Dictionary<string, object> { { "responseSlot", cfg.VrcReplySlot } }, null, out code);
                    Note(code == 200 ? "Replied to " + who + "'s invite request with your message" : "Couldn't reply to " + who + ": " + ErrorOf(r, code), code == 200);
                }
            }
            else if (type == "invite")
            {
                if (sleepReplyInvite) { ReplyWithSlot(id, who, cfg.VrcSleepInviteSlot, "invite (asleep)"); return; }
                object det; n.TryGetValue("details", out det);
                Dictionary<string, object> dd = det as Dictionary<string, object> ?? Obj(Convert.ToString(det));
                string loc = S(dd, "worldId"), world = S(dd, "worldName") ?? "a world";
                string instanceId = S(dd, "instanceId");
                if (loc != null && !loc.Contains(":") && !string.IsNullOrEmpty(instanceId)) loc += ":" + instanceId;
                if (VrcFeatures.InstanceLaunchUrl(loc) == null) return;
                QueueInviteNotification(id, from, who, loc, world, iconUrl);
            }
        }

        // someone replied to an invite you sent or an invite you requested: show their message
        void HandleReply(Dictionary<string, object> n, bool toInvite, string from)
        {
            object det; n.TryGetValue("details", out det);
            Dictionary<string, object> dd = det as Dictionary<string, object> ?? Obj(Convert.ToString(det));
            string text = S(dd, "responseMessage");
            if (string.IsNullOrEmpty(text)) text = S(dd, "requestMessage");
            if (string.IsNullOrEmpty(text)) text = S(n, "message");
            string icon;
            string who = NameOf(from, S(n, "senderUsername"), false, out icon);
            string what = toInvite ? "replied to your invite" : "replied to your invite request";
            Note(who + " " + what + (string.IsNullOrEmpty(text) ? "" : ": “" + text.Trim() + "”"), true);
        }

        static string InviteInstanceType(string location)
        {
            if (location.Contains("~group(")) return "Group";
            if (location.Contains("~hidden(")) return "Friends+";
            if (location.Contains("~friends(")) return "Friends";
            if (location.Contains("~private(")) return location.Contains("~canRequestInvite") ? "Invite+" : "Invite";
            return "Public";
        }

        void Note(string s, bool popup = false)
        {
            InviteStatus = DateTime.Now.ToString("HH:mm") + "  " + s;
            Engine.Log("VRChat: " + s);
            if (popup && owner != null) owner.Notify("VRChat", s);
        }
    }
}
