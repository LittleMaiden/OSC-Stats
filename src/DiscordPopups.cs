// Discord notification popups from Vesktop / Vencord's "XSOverlay" add-on.
// The add-on sends XSOverlay-API messages over a local WebSocket (or UDP):
//   {"sender":"Vencord","target":"xsoverlay","command":"SendNotification","jsonData":"{\"title\":..,\"content\":..,\"icon\":<base64>,\"timeout\":3,..}"}
// OSC Stats listens on its own port (default 42080), shows each one as a SteamVR popup, and can pass it on
// to XSOverlay (port 42070) so XSOverlay keeps working too. Only listens on 127.0.0.1. (C# 5)
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace OscStats
{
    public class Popup
    {
        public string Title, Content;
        public string User, Where;   // "@alice", "My Server · #general" (the add-on sends usernames, not user IDs)
        public byte[] Image;         // preview of a GIF / image link in the message
        public byte[] Icon;          // PNG/JPEG bytes (Discord avatar), may be null
        public bool Music;           // now-playing card: square album art and music styling
        public double Seconds = 4;
        // decoded once and reused for every animation frame
        internal PopupMedia.Anim PreviewAnim; internal bool PreviewDone;
        internal System.Drawing.Bitmap AvatarBmp; internal bool AvatarDone;
        internal bool Animated;      // something in it moves (GIF preview, animated emote)
    }

    // Discord sends profile pictures as WebP, which System.Drawing can't read. Windows' own image decoder
    // (WIC, via WPF's imaging classes) handles WebP, PNG, JPEG and GIF.
    public static class ImageDecode
    {
        public static System.Drawing.Bitmap Load(byte[] data)
        {
            if (data == null || data.Length == 0) return null;
            try
            {
                using (MemoryStream ms = new MemoryStream(data, false))
                {
                    System.Windows.Media.Imaging.BitmapDecoder dec = System.Windows.Media.Imaging.BitmapDecoder.Create(
                        ms, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                    System.Windows.Media.Imaging.BitmapSource src = new System.Windows.Media.Imaging.FormatConvertedBitmap(
                        dec.Frames[0], System.Windows.Media.PixelFormats.Bgra32, null, 0);
                    int w = src.PixelWidth, h = src.PixelHeight, stride = w * 4;
                    byte[] px = new byte[stride * h];
                    src.CopyPixels(px, stride, 0);
                    System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    System.Drawing.Imaging.BitmapData bd = bmp.LockBits(new System.Drawing.Rectangle(0, 0, w, h),
                        System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    for (int y = 0; y < h; y++) System.Runtime.InteropServices.Marshal.Copy(px, y * stride, bd.Scan0 + y * bd.Stride, stride);
                    bmp.UnlockBits(bd);
                    return bmp;
                }
            }
            catch
            {
                try
                {
                    using (MemoryStream ms = new MemoryStream(data, false))
                    using (System.Drawing.Bitmap source = new System.Drawing.Bitmap(ms)) return new System.Drawing.Bitmap(source);
                }
                catch { return null; }
            }
        }
    }

    public class DiscordPopups
    {
        public readonly Queue<Popup> Incoming = new Queue<Popup>();
        public volatile bool ForwardToXsOverlay = false;
        public bool Running { get { return running; } }
        public int Port { get { return port; } }
        public volatile int XsOverlayPort = 42070;
        public volatile string Status = "off";
        int port;
        TcpListener tcp; UdpClient udp;
        volatile bool running;
        ClientWebSocket xs; readonly object xsLock = new object();

        public void Start(int listenPort)
        {
            if (running && listenPort == port) return;
            Stop();
            port = listenPort; running = true;
            try
            {
                tcp = new TcpListener(IPAddress.Loopback, port); tcp.Start();
                udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
                Thread t = new Thread(AcceptLoop); t.IsBackground = true; t.Name = "PopupWs"; t.Start();
                Thread u = new Thread(UdpLoop); u.IsBackground = true; u.Name = "PopupUdp"; u.Start();
                Status = "listening on port " + port;
                Engine.Log("Discord popups: listening on 127.0.0.1:" + port + ".");
            }
            catch
            {
                try { if (tcp != null) tcp.Stop(); } catch { }
                try { if (udp != null) udp.Close(); } catch { }
                tcp = null; udp = null; running = false;
                bool xsOn = ProcessUtil.IsRunning("XSOverlay");
                Status = xsOn ? "XSOverlay is using port " + port + " (OSC Stats takes over when XSOverlay closes)" : "port " + port + " is busy";
            }
        }

        public void Stop()
        {
            running = false;
            try { if (tcp != null) tcp.Stop(); } catch { }
            try { if (udp != null) udp.Close(); } catch { }
            tcp = null; udp = null; Status = "off";
        }

        void Add(Popup p) { lock (Incoming) { Incoming.Enqueue(p); while (Incoming.Count > 10) Incoming.Dequeue(); } }

        // ---- XSOverlay-API message -> popup
        public void Handle(string message, bool forward)
        {
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer(); js.MaxJsonLength = 16 * 1024 * 1024;
                Dictionary<string, object> d = js.Deserialize<Dictionary<string, object>>(message);
                Dictionary<string, object> n = d;
                object o;
                if (d.TryGetValue("command", out o))
                {
                    if (!string.Equals(Convert.ToString(o), "SendNotification", StringComparison.OrdinalIgnoreCase)) { if (forward) Forward(message); return; }
                    if (d.TryGetValue("jsonData", out o) && o is string) n = js.Deserialize<Dictionary<string, object>>((string)o);
                }
                Popup p = new Popup();
                p.Title = Clean(Str(n, "title"));
                p.Content = Clean(Str(n, "content"));
                double t;
                if (double.TryParse(Str(n, "timeout"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out t) && t > 0) p.Seconds = Math.Min(30, t);
                string icon = Str(n, "icon");
                if (!string.IsNullOrEmpty(icon) && icon.Length > 100 && icon.Length <= 2 * 1024 * 1024)
                {
                    try { p.Icon = Convert.FromBase64String(icon.Substring(icon.IndexOf(',') + 1)); } catch { }
                }
                Describe(p);
                // GIFs, images and stickers are shown as text ("sent a GIF"), not pictures; emoji pictures ahead of time
                SentWhat(p);
                PopupMedia.Prefetch(p.Content); PopupMedia.Prefetch(p.Where);
                // remember each person's profile picture from their messages; calls come without one
                if (p.User != null)
                {
                    string key = p.User.TrimStart('@').ToLowerInvariant();
                    if (p.Icon != null) RememberAvatar(key, p.Icon);
                    else p.Icon = RecallAvatar(key);
                }
                if (p.Title.Length > 0 || p.Content.Length > 0) Add(p);
            }
            catch (Exception e) { Engine.Log("Discord popups: couldn't read a notification (" + e.Message + ")."); }
            if (forward) Forward(message);
        }

        // Stickers, uploaded files and GIF links that couldn't be shown: "sent a sticker", "sent an image",
        // "sent a GIF"... instead of the add-on's markers or the link (the add-on sends no picture for them).
        static void SentWhat(Popup p)
        {
            List<string> sent = new List<string>();
            string c = p.Content ?? "";
            if (c == "sent a sticker") c = "[sticker]";
            if (c == "sent message embed(s)") c = "";
            if (Regex.IsMatch(c, @"\[sticker\]")) sent.Add("a sticker");
            foreach (Match m in Regex.Matches(c, @"\[image: ([^\]]+)\]"))
                sent.Add(m.Groups[1].Value.ToLowerInvariant().EndsWith(".gif") ? "a GIF" : "an image");
            foreach (Match m in Regex.Matches(c, @"\[attachment: ([^\]]+)\]"))
            {
                string f = m.Groups[1].Value.ToLowerInvariant();
                sent.Add(Regex.IsMatch(f, @"\.(mp4|mov|webm|mkv|avi)$") ? "a video" : Regex.IsMatch(f, @"\.(mp3|wav|ogg|m4a|flac)$") ? "an audio file" : "a file");
            }
            // GIF and image links: "sent a GIF" / "sent an image" instead of the link
            foreach (Match m in Regex.Matches(c, @"https?://\S+", RegexOptions.IgnoreCase))
            {
                string url = m.Value.ToLowerInvariant(), path = Regex.Replace(url, @"[?#].*$", "");
                bool gifSite = Regex.IsMatch(url, @"^https?://([^/]*\.)?(tenor\.com|tenor\.co|giphy\.com|klipy\.com|gfycat\.com)/");
                bool gif = gifSite || Regex.IsMatch(path, @"\.gifv?$");
                bool image = Regex.IsMatch(path, @"\.(png|jpe?g|webp|avif|bmp)$") ||
                             (Regex.IsMatch(url, @"^https?://(cdn\.discordapp\.com|media\.discordapp\.net)/") && !Regex.IsMatch(path, @"\.(mp4|mov|webm|mp3|wav|ogg|zip|txt|pdf)$"));
                if (!gif && !image) continue;   // other links stay as they are
                sent.Add(gif ? "a GIF" : "an image");
                c = c.Replace(m.Value, " ");
            }
            if (sent.Count == 0) { p.Content = Regex.Replace(c, @"\s*\[embed\]\s*", " ").Trim(); return; }
            c = Regex.Replace(c, @"\s*\[(sticker|embed|image: [^\]]+|attachment: [^\]]+)\]\s*", " ");
            c = Regex.Replace(c, @"[ \t]{2,}", " ").Trim();
            // one of each kind, with a count when there are several: "sent 3 images"
            List<string> parts = new List<string>();
            foreach (string kind in new[] { "a GIF", "an image", "a sticker", "a video", "an audio file", "a file" })
            {
                int n = sent.FindAll(delegate (string s) { return s == kind; }).Count;
                if (n == 0) continue;
                string noun = kind.Substring(kind.IndexOf(' ') + 1);
                parts.Add(n == 1 ? kind : n + " " + noun + "s");
            }
            string what = "sent " + string.Join(" and ", parts.ToArray());
            p.Content = c.Length > 0 ? c + "  ·  " + what : what;
        }

        // ---- profile pictures by username, kept in %LOCALAPPDATA%\OSC Stats\avatars (only on this PC)
        static readonly string AvatarDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"OSC Stats\avatars");
        static readonly Dictionary<string, byte[]> avatars = new Dictionary<string, byte[]>();
        const int MaxMemoryAvatars = 64;

        static string AvatarFile(string user) { return Path.Combine(AvatarDir, Regex.Replace(user, @"[^a-z0-9_.]", "_") + ".png"); }

        static void RememberAvatar(string user, byte[] png)
        {
            CacheAvatar(user, png);
            try { Directory.CreateDirectory(AvatarDir); File.WriteAllBytes(AvatarFile(user), png); } catch { }
        }

        static void CacheAvatar(string user, byte[] png)
        {
            lock (avatars)
            {
                if (!avatars.ContainsKey(user) && avatars.Count >= MaxMemoryAvatars)
                {
                    string oldest = null; foreach (string k in avatars.Keys) { oldest = k; break; }
                    if (oldest != null) avatars.Remove(oldest);
                }
                avatars[user] = png;
            }
        }

        static byte[] RecallAvatar(string user)
        {
            lock (avatars) { byte[] b; if (avatars.TryGetValue(user, out b)) return b; }
            try { string f = AvatarFile(user); if (File.Exists(f)) { byte[] b = File.ReadAllBytes(f); CacheAvatar(user, b); return b; } } catch { }
            return null;
        }

        // The add-on's titles: DM "alice", server "alice (My Server, #general)", group DM "alice (Group name)",
        // replies add " (reply)". Calls come with title and text swapped: title "<name> is calling you...", text "Incoming call".
        static void Describe(Popup p)
        {
            if (string.Equals(p.Content, "Incoming call", StringComparison.OrdinalIgnoreCase))
            {
                string caller = Regex.Replace(p.Title, @"\s*is calling you\.*\s*$", "", RegexOptions.IgnoreCase).Trim();
                p.User = caller.Length > 0 ? "@" + caller : null;
                p.Where = null;
                p.Title = "Incoming call";
                p.Content = (caller.Length > 0 ? caller + " is calling you" : "Someone is calling you");
                return;
            }
            Match m = Regex.Match(p.Title, @"^(?<user>[A-Za-z0-9_.]{2,32})(?:\s+\((?<where>.*?)\))?(?<reply>\s+\(reply\))?$");
            if (!m.Success) return;   // not a Discord message title (e.g. another app): show as is
            p.User = "@" + m.Groups["user"].Value;
            string where = m.Groups["where"].Value.Trim();
            if (where.Length > 0) where = Regex.Replace(where, @",\s*", " · ");
            if (m.Groups["reply"].Success) where = (where.Length > 0 ? where + " · " : "") + "reply";
            p.Where = where.Length > 0 ? where : "Direct message";
        }

        static string Str(Dictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) && o != null ? Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture) : ""; }

        // strip the bits of HTML / Discord markdown the add-on leaves in
        static string Clean(string s)
        {
            s = Regex.Replace(s ?? "", @"<[^>]+>", "");
            s = WebUtility.HtmlDecode(s);
            s = Regex.Replace(s, @"(\*\*|__|~~|\|\||`{1,3})", "");
            return s.Trim();
        }

        // ---- pass the original message on to XSOverlay
        void Forward(string message)
        {
            if (!ForwardToXsOverlay || XsOverlayPort == port) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                lock (xsLock)
                {
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        try
                        {
                            if (xs == null || xs.State != WebSocketState.Open)
                            {
                                if (xs != null) xs.Dispose();
                                xs = new ClientWebSocket();
                                if (!xs.ConnectAsync(new Uri("ws://127.0.0.1:" + XsOverlayPort + "/?client=OSCStats"), CancellationToken.None).Wait(3000)) { xs = null; return; }
                            }
                            byte[] b = Encoding.UTF8.GetBytes(message);
                            xs.SendAsync(new ArraySegment<byte>(b), WebSocketMessageType.Text, true, CancellationToken.None).Wait(3000);
                            return;
                        }
                        catch { try { if (xs != null) xs.Dispose(); } catch { } xs = null; }
                    }
                }
            });
        }

        // ---- UDP (the add-on's "prefer UDP" option)
        void UdpLoop()
        {
            UdpClient u = udp;
            IPEndPoint ep = new IPEndPoint(IPAddress.Any, 0);
            while (running && u != null)
            {
                try { byte[] b = u.Receive(ref ep); Handle(Encoding.UTF8.GetString(b), false); }
                catch { if (!running) return; }
            }
        }

        // ---- minimal WebSocket server (text messages only)
        void AcceptLoop()
        {
            TcpListener l = tcp;
            while (running && l != null)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); } catch { return; }
                Thread t = new Thread(delegate () { Serve(c); }); t.IsBackground = true; t.Start();
            }
        }

        void Serve(TcpClient c)
        {
            using (c)
            using (NetworkStream s = c.GetStream())
            {
                try
                {
                    // handshake
                    StringBuilder head = new StringBuilder();
                    int prev3 = 0, b;
                    while ((b = s.ReadByte()) >= 0)
                    {
                        head.Append((char)b);
                        prev3 = ((prev3 << 8) | b) & 0x7FFFFFFF;
                        if (head.Length >= 4 && head.ToString(head.Length - 4, 4) == "\r\n\r\n") break;
                        if (head.Length > 16384) return;
                    }
                    Match m = Regex.Match(head.ToString(), @"Sec-WebSocket-Key:\s*(\S+)", RegexOptions.IgnoreCase);
                    if (!m.Success) return;
                    string accept;
                    using (SHA1 sha = SHA1.Create())
                        accept = Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(m.Groups[1].Value + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                    byte[] resp = Encoding.ASCII.GetBytes("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n");
                    s.Write(resp, 0, resp.Length);

                    // frames
                    using (MemoryStream msg = new MemoryStream())
                    while (running)
                    {
                        int b0 = s.ReadByte(), b1 = s.ReadByte();
                        if (b0 < 0 || b1 < 0) return;
                        bool fin = (b0 & 0x80) != 0; int op = b0 & 0x0F;
                        bool masked = (b1 & 0x80) != 0; long len = b1 & 0x7F;
                        if (len == 126) len = (ReadN(s, 1)[0] << 8) | ReadN(s, 1)[0];
                        else if (len == 127) { byte[] l8 = ReadN(s, 8); len = 0; for (int i = 0; i < 8; i++) len = (len << 8) | l8[i]; }
                        if (len > 16 * 1024 * 1024) return;
                        byte[] mask = masked ? ReadN(s, 4) : null;
                        byte[] payload = ReadN(s, (int)len);
                        if (masked) for (int i = 0; i < payload.Length; i++) payload[i] ^= mask[i % 4];
                        if (op == 8) { s.Write(new byte[] { 0x88, 0 }, 0, 2); return; }                 // close
                        if (op == 9) { WriteFrame(s, 0xA, payload); continue; }                            // ping -> pong
                        if (op == 1 || op == 0)
                        {
                            msg.Write(payload, 0, payload.Length);
                            if (msg.Length > 16 * 1024 * 1024) return;
                        }
                        if (fin && (op == 1 || op == 0) && msg.Length > 0)
                        {
                            Handle(Encoding.UTF8.GetString(msg.ToArray()), true);
                            msg.SetLength(0);
                        }
                    }
                }
                catch { }
            }
        }

        static byte[] ReadN(Stream s, int n)
        {
            byte[] b = new byte[n]; int got = 0;
            while (got < n) { int r = s.Read(b, got, n - got); if (r <= 0) throw new IOException("closed"); got += r; }
            return b;
        }

        static void WriteFrame(Stream s, int op, byte[] payload)
        {
            MemoryStream f = new MemoryStream();
            f.WriteByte((byte)(0x80 | op));
            if (payload.Length < 126) f.WriteByte((byte)payload.Length);
            else { f.WriteByte(126); f.WriteByte((byte)(payload.Length >> 8)); f.WriteByte((byte)payload.Length); }
            f.Write(payload, 0, payload.Length);
            byte[] all = f.ToArray(); s.Write(all, 0, all.Length);
        }

        // ---- is Vesktop's XSOverlay add-on installed, turned on and pointed at our port? (null = all good)
        public static string VesktopWarning(int port)
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"vesktop\settings\settings.json");
            if (!File.Exists(path)) return "Vesktop isn't installed. Popups need Vesktop (vesktop.dev) with its XSOverlay add-on turned on.";
            try
            {
                Dictionary<string, object> d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                object o;
                Dictionary<string, object> plugins = d.TryGetValue("plugins", out o) ? o as Dictionary<string, object> : null;
                Dictionary<string, object> xs = plugins != null && plugins.TryGetValue("XSOverlay", out o) ? o as Dictionary<string, object> : null;
                if (xs == null || !(xs.TryGetValue("enabled", out o) && o is bool && (bool)o))
                    return "Vesktop's XSOverlay add-on is turned off. In Vesktop: Settings → Plugins → search “XSOverlay” → turn it on.";
                int p = xs.TryGetValue("webSocketPort", out o) && o != null ? Convert.ToInt32(o) : 42070;
                if (p != port) return "Vesktop's XSOverlay add-on sends to port " + p + ", not OSC Stats (" + port + "). Click “Point Vesktop at OSC Stats” below.";
            }
            catch { return "Couldn't read Vesktop's settings."; }
            return null;
        }

        // ---- point Vesktop's XSOverlay add-on at OSC Stats (only while Vesktop is closed)
        public static string PointVesktopAt(int port)
        {
            if (ProcessUtil.IsRunning("vesktop")) return "Close Vesktop first, then try again.";
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"vesktop\settings\settings.json");
            if (!File.Exists(path)) return "Vesktop's settings weren't found.";
            string text = File.ReadAllText(path, Encoding.UTF8);
            Match m = Regex.Match(text, "(\"XSOverlay\"\\s*:\\s*\\{[^{}]*?\"webSocketPort\"\\s*:\\s*)(\\d+)");
            if (!m.Success) return "Vesktop's XSOverlay add-on isn't set up (turn it on in Vesktop's plugins first).";
            File.Copy(path, path + ".oscstats-backup", true);
            text = text.Substring(0, m.Groups[2].Index) + port + text.Substring(m.Groups[2].Index + m.Groups[2].Length);
            File.WriteAllText(path, text, new UTF8Encoding(false));
            return "Done: Vesktop's XSOverlay add-on now sends to OSC Stats (port " + port + "). Start Vesktop.";
        }
    }
}
