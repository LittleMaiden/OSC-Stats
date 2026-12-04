// "What's playing" for Spotify, YouTube and SoundCloud, from Windows' media sessions (the same info the
// volume flyout shows). Spotify is recognized by its app id. Browsers only say "Chrome is playing X", so
// YouTube / SoundCloud are told apart by finding X in a browser window title (" - YouTube", "SoundCloud").
// That means the tab has to be the active tab in its window. (C# 5)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace OscStats
{
    public class Track
    {
        public string Title, Artist, App;   // App: which player, for "Other music" (TIDAL, Apple Music...)
        public byte[] Art;                  // Windows media-session thumbnail (album/video artwork)
        public TimeSpan Position, Duration;
    }

    public class NowPlaying
    {
        public volatile Track Spotify, YouTube, SoundCloud, Other, ScoreSaberReplay;
        static readonly Regex ScoreSaberTitle = new Regex(
            @"^Replay - (?<player>.+?) \((?<accuracy>\d{1,3}(?:[.,]\d+)?%)\) \[(?<song>.+)\](?:\s+[-–—]\s+[^\[\]]+)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Music apps / sites for the "Other music" card: id or window-title text -> display name
        static readonly string[,] Known = {
            { "tidal", "TIDAL" }, { "applemusic", "Apple Music" }, { "apple music", "Apple Music" }, { "itunes", "iTunes" },
            { "amazon music", "Amazon Music" }, { "amazonmusic", "Amazon Music" }, { "deezer", "Deezer" }, { "qobuz", "Qobuz" },
            { "pandora", "Pandora" }, { "bandcamp", "Bandcamp" }, { "musicbee", "MusicBee" }, { "foobar", "foobar2000" },
            { "aimp", "AIMP" }, { "winamp", "Winamp" }, { "plexamp", "Plexamp" }, { "audacious", "Audacious" }, { "cider", "Cider" } };

        // "TIDAL.exe", "com.squirrel.TIDAL.TIDAL", "AppleInc.AppleMusicWin_xxx!App" -> "TIDAL", "Apple Music"
        public static string AppName(string appId)
        {
            string low = (appId ?? "").ToLowerInvariant();
            for (int i = 0; i < Known.GetLength(0); i++) if (low.Contains(Known[i, 0])) return Known[i, 1];
            if (low.Contains("firefox")) return "Firefox";
            if (low.Contains("msedge")) return "Microsoft Edge";
            if (low.Contains("chrome")) return "Chrome";
            if (low.Contains("brave")) return "Brave";
            string n = (appId ?? "").Trim();
            if (IsInternalId(n)) return null;
            int bang = n.IndexOf('!'); if (bang > 0) n = n.Substring(0, bang);
            int us = n.IndexOf('_'); if (us > 0) n = n.Substring(0, us);
            if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
            int dot = n.LastIndexOf('.'); if (dot >= 0 && dot < n.Length - 1) n = n.Substring(dot + 1);
            return n.Length > 0 && !IsInternalId(n) ? n : null;
        }

        static bool IsInternalId(string value)
        {
            Guid id;
            return Guid.TryParse(value, out id) || Regex.IsMatch(value, @"^(?:[0-9]+|[0-9a-fA-F]{12,}|(?=[a-zA-Z0-9]*[0-9])[a-zA-Z0-9]{12,})$");
        }

        static string SiteMusicApp(string title, List<string> windowTitles)
        {
            foreach (string w in windowTitles)
            {
                if (w.IndexOf(title, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string low = w.ToLowerInvariant();
                for (int i = 0; i < Known.GetLength(0); i++) if (low.Contains(Known[i, 0])) return Known[i, 1];
            }
            return null;
        }
        public volatile bool Enabled = true;
        public static string LastError;

        GlobalSystemMediaTransportControlsSessionManager manager;
        Thread thread;

        delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        static readonly string[] Browsers = { "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "arc" };

        public void Start()
        {
            thread = new Thread(Loop); thread.IsBackground = true; thread.Name = "NowPlaying"; thread.Start();
        }

        static T Wait<T>(IAsyncOperation<T> op)
        {
            DateTime until = DateTime.Now.AddSeconds(5);
            while (op.Status == AsyncStatus.Started && DateTime.Now < until) Thread.Sleep(5);
            if (op.Status != AsyncStatus.Completed) throw new Exception("media " + op.Status);
            return op.GetResults();
        }

        void Loop()
        {
            while (true)
            {
                try { if (Enabled) Sample(); else Spotify = YouTube = SoundCloud = Other = ScoreSaberReplay = null; }
                catch (Exception e) { LastError = e.Message; Spotify = YouTube = SoundCloud = Other = null; manager = null; }
                Thread.Sleep(1500);
            }
        }

        // Titles of visible top-level browser windows (the active tab of each window).
        static List<string> BrowserTitles()
        {
            HashSet<uint> pids = new HashSet<uint>();
            foreach (string b in Browsers)
                foreach (Process p in Process.GetProcessesByName(b)) { pids.Add((uint)p.Id); p.Dispose(); }
            List<string> titles = new List<string>();
            if (pids.Count == 0) return titles;
            EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (!IsWindowVisible(h)) return true;
                uint pid; GetWindowThreadProcessId(h, out pid);
                if (!pids.Contains(pid)) return true;
                StringBuilder sb = new StringBuilder(512);
                if (GetWindowText(h, sb, 512) > 0) titles.Add(sb.ToString());
                return true;
            }, IntPtr.Zero);
            return titles;
        }

        void Sample()
        {
            List<string> titles = BrowserTitles();
            Track replay = FindScoreSaberReplay(titles);
            ScoreSaberReplay = replay;
            if (manager == null) manager = Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            Track sp = null, yt = null, sc = null, other = null;
            foreach (GlobalSystemMediaTransportControlsSession s in manager.GetSessions())
            {
                GlobalSystemMediaTransportControlsSessionPlaybackInfo info = s.GetPlaybackInfo();
                if (info == null || info.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) continue;
                GlobalSystemMediaTransportControlsSessionMediaProperties p = Wait(s.TryGetMediaPropertiesAsync());
                if (p == null || string.IsNullOrEmpty(p.Title)) continue;

                Track t = new Track();
                t.Title = p.Title.Trim(); t.Artist = (p.Artist ?? "").Trim();
                GlobalSystemMediaTransportControlsSessionTimelineProperties tl = s.GetTimelineProperties();
                if (tl != null)
                {
                    t.Duration = tl.EndTime - tl.StartTime;
                    TimeSpan pos = tl.Position;
                    // Windows only updates the position now and then; add the time since that update
                    if (tl.LastUpdatedTime.Year > 2000) pos += DateTimeOffset.Now - tl.LastUpdatedTime;
                    if (t.Duration > TimeSpan.Zero && pos > t.Duration) pos = t.Duration;
                    t.Position = pos < TimeSpan.Zero ? TimeSpan.Zero : pos;
                }

                string sourceApp = s.SourceAppUserModelId ?? "";
                string app = sourceApp.ToLowerInvariant();
                if (app.Contains("spotify")) { if (sp == null) { t.Art = Artwork(t, Spotify, p); sp = t; } continue; }

                bool browser = false;
                foreach (string b in Browsers) if (app.Contains(b)) { browser = true; break; }
                if (app.Contains("youtube")) { if (yt == null) { CleanYouTube(t); t.Art = Artwork(t, YouTube, p); yt = t; } continue; }   // e.g. a YouTube Music app
                if (app.Contains("soundcloud")) { if (sc == null) { t.Art = Artwork(t, SoundCloud, p); sc = t; } continue; }
                string player = AppName(sourceApp);
                if (replay != null && (app.Contains("scoresaber") || ((browser || player == null) &&
                    (string.Equals(t.Title, replay.Title, StringComparison.OrdinalIgnoreCase) || ScoreSaberTitle.IsMatch(t.Title))))) continue;
                if (!browser && player != null)
                {
                    // any other media app (TIDAL, Apple Music, Deezer, MusicBee...) -> "Other music"
                    if (other == null) { t.App = player; t.Art = Artwork(t, Other, p); other = t; }
                    continue;
                }

                string site = SiteFor(t.Title, titles);
                if (site == "youtube" && yt == null) { CleanYouTube(t); t.Art = Artwork(t, YouTube, p); yt = t; }
                else if (site == "soundcloud" && sc == null) { t.Art = Artwork(t, SoundCloud, p); sc = t; }
                else if (site == null && other == null)
                {
                    string web = SiteMusicApp(t.Title, titles);   // e.g. listen.tidal.com in a browser tab
                    t.App = web ?? player;
                    t.Art = Artwork(t, Other, p);
                    other = t;   // any browser media session still gets a now-playing card
                }
            }
            Spotify = sp; YouTube = yt; SoundCloud = sc; Other = other;
            LastError = null;
        }

        // ChroViewer sets this caption for shared replays, including when the
        // replay audio doesn't expose a Windows media session.
        static Track FindScoreSaberReplay(List<string> windowTitles)
        {
            foreach (string title in windowTitles)
            {
                Match replay = ScoreSaberTitle.Match(title);
                if (!replay.Success) continue;
                string song = replay.Groups["song"].Value.Trim(), player = replay.Groups["player"].Value.Trim();
                if (song.Length > 0 && player.Length > 0)
                    return new Track { Title = song, Artist = player + " (" + replay.Groups["accuracy"].Value + ")", App = "ScoreSaber" };
            }
            return null;
        }

        static byte[] Artwork(Track t, Track previous, GlobalSystemMediaTransportControlsSessionMediaProperties properties)
        {
            if (previous != null && previous.Title == t.Title && previous.Artist == t.Artist && previous.Art != null) return previous.Art;
            IRandomAccessStreamReference thumbnail = properties.Thumbnail;
            if (thumbnail == null) return null;
            try
            {
                using (IRandomAccessStreamWithContentType stream = Wait(thumbnail.OpenReadAsync()))
                {
                    uint wanted = (uint)Math.Min((ulong)(2 * 1024 * 1024), stream.Size);
                    if (wanted == 0) return null;
                    using (DataReader reader = new DataReader(stream.GetInputStreamAt(0)))
                    {
                        uint got = Wait(reader.LoadAsync(wanted));
                        if (got == 0) return null;
                        byte[] data = new byte[got]; reader.ReadBytes(data); return data;
                    }
                }
            }
            catch { return null; }
        }

        static string SiteFor(string title, List<string> windowTitles)
        {
            foreach (string w in windowTitles)
            {
                int match = w.IndexOf(title, StringComparison.OrdinalIgnoreCase);
                if (match < 0) continue;
                string caption = w.Remove(match, title.Length);
                if (caption.IndexOf("YouTube", StringComparison.OrdinalIgnoreCase) >= 0) return "youtube";
                if (caption.IndexOf("SoundCloud", StringComparison.OrdinalIgnoreCase) >= 0) return "soundcloud";
            }
            return null;
        }

        // YouTube's artist is the channel name; " - Topic" channels are auto-generated music channels
        static void CleanYouTube(Track t)
        {
            if (t.Artist.EndsWith(" - Topic")) t.Artist = t.Artist.Substring(0, t.Artist.Length - 8);
        }

        // ---- formatting helpers for placeholders
        public static string Clip(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s.Length <= max ? s : s.Substring(0, max - 1).TrimEnd() + "…";
        }

        public static string Time(TimeSpan t)
        {
            if (t <= TimeSpan.Zero) return null;
            return t.TotalHours >= 1 ? string.Format("{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds)
                                     : string.Format("{0}:{1:00}", (int)t.TotalMinutes, t.Seconds);
        }
    }
}
