// The video loaded in an in-game (world) video player, from VRChat's own log file:
//   "[Video Playback] Attempting to resolve URL '<url>'"   -> a video was loaded
//   "[AVProVideo] Shutdown", leaving / joining a world        -> it's gone
// The title comes from VRChat's own copy of yt-dlp (VRChat\Tools\yt-dlp.exe, the same tool VRChat uses to
// play the video), so YouTube, Twitch, SoundCloud, Vimeo... all work. Direct files show their file name. (C# 5)
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace OscStats
{
    public class VideoInfo
    {
        public string Url, Title, Channel, Site;
        public TimeSpan? Duration;
        public DateTime LoadedAt;
        public volatile bool FromWorld;   // the world itself said what's playing; don't overwrite with a lookup
        // playback position: PosBase seconds at time PosAt, counting up unless Paused
        public double PosBase; public DateTime PosAt = DateTime.Now; public volatile bool Paused;

        public TimeSpan Position
        {
            get
            {
                double s = PosBase + (Paused ? 0 : (DateTime.Now - PosAt).TotalSeconds);
                if (Duration.HasValue && s > Duration.Value.TotalSeconds) s = Duration.Value.TotalSeconds;
                return TimeSpan.FromSeconds(Math.Max(0, s));
            }
        }
    }

    // The instance you're in, from VRChat's log ("Joining wrld_...:12345~hidden(usr_...)~region(eu)",
    // "Entering Room: <name>", OnPlayerJoined / OnPlayerLeft). The world's player limit comes from
    // VRChat's public world API (only the world ID is sent).
    public class InstanceInfo
    {
        public string WorldId, WorldName, InstanceId, Type, Region;
        public string Location;   // full "wrld_...:12345~private(usr_...)~region(eu)", for rejoining / inviting
        public volatile int Players;
        public volatile int Capacity, SoftCapacity;   // 0 = not known (yet)
        readonly System.Collections.Generic.Dictionary<string, InstancePlayer> roster =
            new System.Collections.Generic.Dictionary<string, InstancePlayer>(StringComparer.Ordinal);
        readonly System.Collections.Generic.Dictionary<string, string> pendingAvatars =
            new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal);
        InstancePlayer[] rosterSnapshot;

        internal void UpdatePlayer(string id, string name, bool joined)
        {
            lock (roster)
            {
                if (joined)
                {
                    if (roster.ContainsKey(id)) return;
                    string avatar;
                    pendingAvatars.TryGetValue(name, out avatar);
                    roster[id] = new InstancePlayer(id, name, avatar ?? "");
                    pendingAvatars.Remove(name);
                }
                else if (!roster.Remove(id)) return;
                Players = roster.Count;
                rosterSnapshot = null;
            }
        }

        internal void UpdateAvatar(string name, string avatar)
        {
            lock (roster)
            {
                InstancePlayer found = null;
                foreach (InstancePlayer player in roster.Values)
                    if (string.Equals(player.Name, name, StringComparison.Ordinal))
                    {
                        if (found != null) return;
                        found = player;
                    }
                if (found == null)
                {
                    if (pendingAvatars.Count < 128) pendingAvatars[name] = avatar;
                }
                else if (found.Avatar != avatar)
                {
                    roster[found.Id] = new InstancePlayer(found.Id, found.Name, avatar);
                    rosterSnapshot = null;
                }
            }
        }

        internal InstancePlayer[] Roster()
        {
            lock (roster)
            {
                if (rosterSnapshot != null) return rosterSnapshot;
                var copy = new System.Collections.Generic.List<InstancePlayer>(roster.Values);
                copy.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
                return rosterSnapshot = copy.ToArray();
            }
        }
    }

    internal sealed class InstancePlayer
    {
        internal readonly string Id, Name, Avatar;
        internal InstancePlayer(string id, string name, string avatar) { Id = id; Name = name; Avatar = avatar; }
        internal bool Matches(string query)
        {
            return Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }
        public override string ToString() { return Name; }
    }

    internal sealed class PlayerActionConfirmation
    {
        string pending;
        DateTime until;

        internal bool IsPending(string action)
        {
            return pending != null && action == pending && DateTime.UtcNow < until;
        }

        internal bool Click(string action)
        {
            if (IsPending(action)) { Clear(); return true; }
            pending = action;
            until = DateTime.UtcNow.AddSeconds(4);
            return false;
        }

        internal bool Expire()
        {
            if (pending == null || DateTime.UtcNow < until) return false;
            Clear();
            return true;
        }

        internal void Clear() { pending = null; }
    }

    internal sealed class InstanceProfile
    {
        internal readonly string Id, About, AvatarId;
        internal readonly bool? Friendship;
        internal bool Friend { get { return Friendship == true; } }
        internal InstanceProfile(string id, string about, string avatarId, bool? friendship)
        { Id = id; About = about; AvatarId = avatarId; Friendship = friendship; }
    }

    public class VrcVideo
    {
        public volatile VideoInfo Current;
        public volatile bool Enabled = true;            // video card
        public volatile InstanceInfo Instance;
        public volatile bool InstanceEnabled = true;    // instance card
        readonly AutoResetEvent rosterVisibilityChanged = new AutoResetEvent(false);
        volatile bool rosterVisible;
        internal bool RosterVisible
        {
            get { return rosterVisible; }
            set
            {
                if (rosterVisible == value) return;
                rosterVisible = value;
                rosterVisibilityChanged.Set();
            }
        }

        static readonly Regex Joining = new Regex(@"\[Behaviour\] Joining (wrld_[0-9a-fA-F-]+):([^\s]+)");
        static readonly Regex Entering = new Regex(@"\[Behaviour\] Entering Room: (.+?)\s*$");
        static readonly Regex PlayerJoined = new Regex(@"\[Behaviour\] OnPlayerJoined (.*?)\s*\((usr_[0-9a-fA-F-]+)\)");
        static readonly Regex PlayerLeft = new Regex(@"\[Behaviour\] OnPlayerLeft (.*?)\s*\((usr_[0-9a-fA-F-]+)\)");
        static readonly Regex AvatarChanged = new Regex(@"\[Behaviour\] Switching (.+?) to avatar (.+?)\s*$");
        static readonly System.Collections.Generic.Dictionary<string, int[]> capCache = new System.Collections.Generic.Dictionary<string, int[]>();
        const int MaxCapacityCache = 128;

        static string TypeOf(string tags)
        {
            if (tags.Contains("~group("))
            {
                if (tags.Contains("groupAccessType(public)")) return "Group Public";
                if (tags.Contains("groupAccessType(plus)")) return "Group+";
                return "Group";
            }
            if (tags.Contains("~hidden(")) return "Friends+";
            if (tags.Contains("~friends(")) return "Friends";
            if (tags.Contains("~private(")) return tags.Contains("~canRequestInvite") ? "Invite+" : "Invite";
            return "Public";
        }

        static string RegionOf(string tags)
        {
            Match m = Regex.Match(tags, @"~region\((\w+)\)");
            string r = m.Success ? m.Groups[1].Value.ToLowerInvariant() : "us";
            switch (r) { case "us": return "US West"; case "use": return "US East"; case "eu": return "Europe"; case "jp": return "Japan"; }
            return r.ToUpperInvariant();
        }

        void Joined(string worldId, string tags)
        {
            InstanceInfo i = new InstanceInfo();
            i.WorldId = worldId;
            i.Location = worldId + ":" + tags;
            int t = tags.IndexOf('~');
            i.InstanceId = t > 0 ? tags.Substring(0, t) : tags;
            i.Type = TypeOf(tags); i.Region = RegionOf(tags);
            int[] cap;
            lock (capCache) capCache.TryGetValue(worldId, out cap);
            if (cap != null) { i.Capacity = cap[0]; i.SoftCapacity = cap[1]; }
            else ThreadPool.QueueUserWorkItem(delegate { FetchCapacity(i); });
            Instance = i;
        }

        static void FetchCapacity(InstanceInfo i)
        {
            try
            {
                System.Net.HttpWebRequest req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create("https://api.vrchat.cloud/api/1/worlds/" + i.WorldId);
                req.Timeout = 8000; req.UserAgent = "OSC-Stats/1.0";
                string json;
                using (System.Net.WebResponse resp = req.GetResponse())
                using (StreamReader r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) json = r.ReadToEnd();
                System.Collections.Generic.Dictionary<string, object> d =
                    new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string, object>>(json);
                object o; int cap = 0, soft = 0;
                if (d.TryGetValue("capacity", out o) && o != null) cap = Convert.ToInt32(o);
                if (d.TryGetValue("recommendedCapacity", out o) && o != null) soft = Convert.ToInt32(o);
                if (string.IsNullOrEmpty(i.WorldName) && d.TryGetValue("name", out o) && o != null) i.WorldName = Convert.ToString(o);
                i.Capacity = cap; i.SoftCapacity = soft;
                lock (capCache)
                {
                    if (!capCache.ContainsKey(i.WorldId) && capCache.Count >= MaxCapacityCache)
                    {
                        string oldest = null; foreach (string k in capCache.Keys) { oldest = k; break; }
                        if (oldest != null) capCache.Remove(oldest);
                    }
                    capCache[i.WorldId] = new int[] { cap, soft };
                }
            }
            catch { }
        }

        // Where the last world join starts in the log, so the player count is right even hours later.
        static long LastJoinOffset(string path)
        {
            byte[] needle = Encoding.ASCII.GetBytes("[Behaviour] Joining wrld_");
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                const int chunk = 8 * 1024 * 1024;
                long end = fs.Length;
                byte[] buf = new byte[chunk + needle.Length];
                while (end > 0)
                {
                    long start = Math.Max(0, end - chunk);
                    int len = (int)Math.Min(buf.Length, fs.Length - start);
                    fs.Seek(start, SeekOrigin.Begin);
                    int read = fs.Read(buf, 0, len);
                    for (int k = read - needle.Length; k >= 0; k--)
                    {
                        int n = 0;
                        while (n < needle.Length && buf[k + n] == needle[n]) n++;
                        if (n == needle.Length)
                        {
                            int ls = k; while (ls > 0 && buf[ls - 1] != (byte)'\n') ls--;   // back to the start of that line
                            // include the "Entering Room" line that comes just before the join
                            long pos = start + ls;
                            return Math.Max(0, pos - 4096);
                        }
                    }
                    end = start;
                }
            }
            return 0;
        }

        static readonly string LogDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow\VRChat\VRChat");
        static readonly Regex Resolve = new Regex(@"\[Video Playback\] Attempting to resolve URL '([^']+)'");
        // Movie worlds that support VRCX (Popcorn Palace and others) log what's playing:
        //   [VRCX] VideoPlay(PopcornPalace) {"videoName":"Paul - 2011-02-14","videoPos":0.05,"videoLength":0,...}
        static readonly Regex VrcxPlay = new Regex(@"\[VRCX\] VideoPlay\(([^)]*)\) (\{.*\})");
        static readonly Regex Gone =new Regex(@"\[AVProVideo\] Shutdown|\[Behaviour\] OnLeftRoom|\[Behaviour\] Joining wrld_|\[Behaviour\] Entering Room");

        string logPath; long logPos;
        Thread thread;
        readonly object titleLock = new object();

        public void Start()
        {
            thread = new Thread(Loop); thread.IsBackground = true; thread.Name = "VrcVideo"; thread.Start();
        }

        void Loop()
        {
            while (true)
            {
                try
                {
                    if (!Enabled && !InstanceEnabled) { Current = null; Instance = null; logPath = null; }
                    else Poll();
                    if (!Enabled) Current = null;
                    // a video whose length has passed (plus a minute of slack) is over
                    VideoInfo v = Current;
                    if (v != null && v.Duration.HasValue && DateTime.Now > v.LoadedAt + v.Duration.Value + TimeSpan.FromMinutes(1)) Current = null;
                }
                catch { }
                rosterVisibilityChanged.WaitOne(RosterVisible ? 250 : 2000);
            }
        }

        static string NewestLog()
        {
            if (!Directory.Exists(LogDir)) return null;
            string best = null; DateTime bestTime = DateTime.MinValue;
            foreach (string f in Directory.GetFiles(LogDir, "output_log_*.txt"))
            {
                DateTime t = File.GetLastWriteTime(f);
                if (t > bestTime) { bestTime = t; best = f; }
            }
            return best;
        }

        void Poll()
        {
            if (!ProcessUtil.IsRunning("VRChat")) { Current = null; Instance = null; logPath = null; return; }
            string newest = NewestLog();
            if (newest == null) return;
            if (newest != logPath)
            {
                // new VRChat session (or first look): start at the last world join, so only the current instance counts
                logPath = newest; Current = null; Instance = null;
                logPos = LastJoinOffset(newest);
            }
            using (FileStream fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (fs.Length < logPos) logPos = 0;
                if (fs.Length == logPos) return;
                fs.Seek(logPos, SeekOrigin.Begin);
                // Bound each poll's allocation if the app has fallen far behind a very large VRChat log.
                byte[] buf = new byte[(int)Math.Min(1024 * 1024, fs.Length - logPos)];
                int read = fs.Read(buf, 0, buf.Length);
                int lastNl = Array.LastIndexOf(buf, (byte)'\n', Math.Max(0, read - 1));
                if (lastNl < 0) return;               // wait for a complete line
                logPos += lastNl + 1;
                string text = Encoding.UTF8.GetString(buf, 0, lastNl + 1);
                string pendingName = null;
                foreach (string line in text.Split('\n'))
                {
                    // instance: world, type, players
                    Match im = Entering.Match(line);
                    if (im.Success) { pendingName = im.Groups[1].Value; InstanceInfo cur = Instance; if (cur != null && cur.WorldName == null) cur.WorldName = pendingName; }
                    im = Joining.Match(line);
                    if (im.Success) { Joined(im.Groups[1].Value, im.Groups[2].Value); if (pendingName != null) Instance.WorldName = pendingName; }
                    im = PlayerJoined.Match(line);
                    if (im.Success) { InstanceInfo cur = Instance; if (cur != null) cur.UpdatePlayer(im.Groups[2].Value, im.Groups[1].Value, true); continue; }
                    im = PlayerLeft.Match(line);
                    if (im.Success) { InstanceInfo cur = Instance; if (cur != null) cur.UpdatePlayer(im.Groups[2].Value, im.Groups[1].Value, false); continue; }
                    im = AvatarChanged.Match(line);
                    if (im.Success) { InstanceInfo cur = Instance; if (cur != null) cur.UpdateAvatar(im.Groups[1].Value, im.Groups[2].Value); continue; }
                    if (line.Contains("[Behaviour] OnLeftRoom")) Instance = null;

                    Match m = Resolve.Match(line);
                    if (m.Success) { Load(m.Groups[1].Value); continue; }
                    m = VrcxPlay.Match(line);
                    if (m.Success) { WorldSaysPlaying(m.Groups[1].Value, m.Groups[2].Value); continue; }
                    if (Gone.IsMatch(line)) Current = null;
                }
            }
        }

        static readonly Regex DatedTitle = new Regex(@"^(.*?)\s+-\s+((?:19|20)\d\d)-\d\d-\d\d$");

        void WorldSaysPlaying(string world, string json)
        {
            try
            {
                System.Collections.Generic.Dictionary<string, object> d =
                    new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string, object>>(json);
                object o;
                if (!d.TryGetValue("videoName", out o) || o == null) return;
                string name = Convert.ToString(o).Trim();
                if (name.Length == 0) return;
                Match dm = DatedTitle.Match(name);                 // "Paul - 2011-02-14" -> "Paul (2011)"
                if (dm.Success) name = dm.Groups[1].Value + " (" + dm.Groups[2].Value + ")";

                VideoInfo v = Current;
                if (v == null) { v = new VideoInfo(); v.LoadedAt = DateTime.Now; }
                v.Title = name;
                v.FromWorld = true;
                v.Site = Regex.Replace(world, "(?<=[a-z])(?=[A-Z])", " ");   // "PopcornPalace" -> "Popcorn Palace"
                v.Channel = v.Site;                                            // shown where a video's channel would be
                double len = 0, pos = 0;
                if (d.TryGetValue("videoLength", out o) && o != null) double.TryParse(Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture),
                    System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out len);
                if (d.TryGetValue("videoPos", out o) && o != null) double.TryParse(Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture),
                    System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out pos);
                if (len > 0) { v.Duration = TimeSpan.FromSeconds(len); v.LoadedAt = DateTime.Now - TimeSpan.FromSeconds(Math.Max(0, pos)); }
                v.PosBase = Math.Max(0, pos); v.PosAt = DateTime.Now;
                if (d.TryGetValue("isPaused", out o) && o is bool) v.Paused = (bool)o;
                Current = v;
            }
            catch { }
        }

        void Load(string url)
        {
            VideoInfo v = new VideoInfo();
            v.Url = url; v.LoadedAt = DateTime.Now;
            Uri u;
            v.Site = Uri.TryCreate(url, UriKind.Absolute, out u) ? u.Host.Replace("www.", "") : "";
            v.Title = FallbackTitle(url, u);
            v.Channel = v.Site;   // until a lookup finds the real channel
            // streams with no name of their own (e.g. VR Saber songs): no title, so the line stays hidden
            // unless the world (VRCX) or a lookup provides a real name later
            if (v.Title.EndsWith(" stream")) v.Title = null;
            Current = v;
            // look the title up in the background (yt-dlp takes a few seconds)
            ThreadPool.QueueUserWorkItem(delegate { LookUp(v); });
        }

        static string FallbackTitle(string url, Uri u)
        {
            if (u == null) return url;
            string site = u.Host.Replace("www.", "");
            string file = Path.GetFileName(u.AbsolutePath);
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".m3u8" || ext == ".mpd" || u.Scheme == "rtsp" || u.Scheme == "rtmp" || u.Scheme == "rtspt") return site + " stream";
            if (!string.IsNullOrEmpty(file) && ext.Length > 1) return Uri.UnescapeDataString(Path.GetFileNameWithoutExtension(file)); // direct video file
            return site + " video";
        }

        // Title lookup: the site's oEmbed (fast, what link previews use) for YouTube / SoundCloud / Vimeo,
        // otherwise VRChat's own yt-dlp with a time limit.
        void LookUp(VideoInfo v)
        {
            Uri u;
            // only real web links, and never anything that could look like a command-line option
            if (!Uri.TryCreate(v.Url, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https") ||
                v.Url.IndexOfAny(new char[] { '"', ' ', '\r', '\n' }) >= 0) return;
            string host = u.Host.ToLowerInvariant();
            string oembed = null;
            if (host.EndsWith("youtube.com") || host == "youtu.be") oembed = "https://www.youtube.com/oembed?format=json&url=";
            else if (host.EndsWith("soundcloud.com")) oembed = "https://soundcloud.com/oembed?format=json&url=";
            else if (host.EndsWith("vimeo.com")) oembed = "https://vimeo.com/api/oembed.json?url=";
            if (oembed != null && OEmbed(v, oembed + Uri.EscapeDataString(v.Url))) return;
            if (!IsDirectFile(u)) YtDlp(v);
        }

        static bool IsDirectFile(Uri u)
        {
            string ext = Path.GetExtension(u.AbsolutePath).ToLowerInvariant();
            return ext == ".mp4" || ext == ".webm" || ext == ".mkv" || ext == ".mov" || ext == ".m3u8" || ext == ".mpd" || ext == ".mp3" || ext == ".ogg";
        }

        static bool OEmbed(VideoInfo v, string url)
        {
            try
            {
                System.Net.HttpWebRequest req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
                req.Timeout = 6000; req.UserAgent = "OSC-Stats";
                string json;
                using (System.Net.WebResponse resp = req.GetResponse())
                using (StreamReader r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) json = r.ReadToEnd();
                System.Collections.Generic.Dictionary<string, object> d =
                    new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string, object>>(json);
                object o;
                if (!d.TryGetValue("title", out o) || o == null) return false;
                if (v.FromWorld) return true;
                v.Title = Convert.ToString(o).Trim();
                if (d.TryGetValue("author_name", out o) && o != null) v.Channel = Convert.ToString(o).Trim();
                if (d.TryGetValue("duration", out o) && o != null)
                {
                    double secs;
                    if (double.TryParse(Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float,
                                        System.Globalization.CultureInfo.InvariantCulture, out secs) && secs > 0) v.Duration = TimeSpan.FromSeconds(secs);
                }
                return true;
            }
            catch { return false; }
        }

        void YtDlp(VideoInfo v)
        {
            string ytdlp = Path.Combine(LogDir, @"Tools\yt-dlp.exe");
            if (!File.Exists(ytdlp)) return;
            lock (titleLock)
            {
                Process p = null;
                try
                {
                    // VRChat ships a trimmed yt-dlp: keep to basic options
                    ProcessStartInfo psi = new ProcessStartInfo(ytdlp,
                        "--skip-download --print \"%(title)s\" --print \"%(uploader)s\" --print \"%(duration)s\" -- \"" + v.Url + "\"");
                    psi.UseShellExecute = false; psi.CreateNoWindow = true;
                    psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
                    psi.StandardOutputEncoding = Encoding.UTF8;
                    p = Process.Start(psi);
                    p.ErrorDataReceived += delegate { }; p.BeginErrorReadLine();
                    System.Threading.Tasks.Task<string> read = p.StandardOutput.ReadToEndAsync();
                    if (!read.Wait(25000)) { try { p.Kill(); } catch { } return; }   // never let it hang
                    string[] lines = read.Result.Replace("\r", "").Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    if (v.FromWorld) return;
                    if (lines.Length >= 1 && lines[0] != "NA") v.Title = lines[0].Trim();
                    if (lines.Length >= 2 && lines[1] != "NA") v.Channel = lines[1].Trim();
                    double secs;
                    if (lines.Length >= 3 && double.TryParse(lines[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out secs) && secs > 0)
                        v.Duration = TimeSpan.FromSeconds(secs);
                }
                catch { }
                finally { if (p != null) p.Dispose(); }
            }
        }
    }
}
