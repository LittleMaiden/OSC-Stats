// Pictures for Discord popups:
//  - Emoji: drawn as full-color images (Twemoji, downloaded once, kept in %LOCALAPPDATA%\OSC Stats\emoji).
//  - GIF / image links in a message (Tenor, Giphy, direct image links, Discord CDN): a preview picture.
// Custom server emoji, stickers and uploaded files can't be shown: Vesktop's add-on only sends their names. (C# 5)
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace OscStats
{
    public static class PopupMedia
    {
        static readonly string EmojiDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"OSC Stats\emoji");
        const string TwemojiBase = "https://cdn.jsdelivr.net/gh/jdecked/twemoji@15.1.0/assets/72x72/";

        // ---- text split into plain text and emoji pieces
        public class Piece { public string Text; public bool IsEmoji; public string Code; }

        static bool IsEmojiStart(int cp)
        {
            return (cp >= 0x1F000 && cp <= 0x1FAFF) || (cp >= 0x2600 && cp <= 0x27BF) || (cp >= 0x2300 && cp <= 0x23FF) ||
                   (cp >= 0x2B00 && cp <= 0x2BFF) || (cp >= 0x2190 && cp <= 0x21FF) || cp == 0x3030 || cp == 0x303D ||
                   cp == 0x3297 || cp == 0x3299 || cp == 0x00A9 || cp == 0x00AE || cp == 0x2122 || cp == 0x2139 || cp == 0x24C2;
        }

        // ":name:" = a custom server emote (the add-on turns <:name:id> into :name: and drops the id)
        static readonly Regex CustomRx = new Regex(@":(?=[A-Za-z0-9_~]*[A-Za-z])([A-Za-z0-9_~]{2,32}):");
        public static volatile bool LookupCustom = true;

        public static List<Piece> Split(string s)
        {
            List<Piece> all = new List<Piece>();
            int at = 0;
            if (LookupCustom)
                foreach (Match m in CustomRx.Matches(s ?? ""))
                {
                    if (m.Index > at) all.AddRange(SplitUnicode(s.Substring(at, m.Index - at)));
                    all.Add(new Piece { Text = m.Value, IsEmoji = true, Code = "custom:" + m.Groups[1].Value });
                    at = m.Index + m.Length;
                }
            if (at == 0) return SplitUnicode(s ?? "");
            if (at < s.Length) all.AddRange(SplitUnicode(s.Substring(at)));
            return all;
        }

        static List<Piece> SplitUnicode(string s)
        {
            List<Piece> list = new List<Piece>();
            StringBuilder text = new StringBuilder();
            int i = 0;
            while (i < s.Length)
            {
                int cp = char.ConvertToUtf32(s, i);
                int len = char.IsSurrogatePair(s, i) ? 2 : 1;
                bool keycap = (cp == '#' || cp == '*' || (cp >= '0' && cp <= '9')) && i + len < s.Length &&
                              (s[i + len] == '⃣' || (s[i + len] == '️' && i + len + 1 < s.Length && s[i + len + 1] == '⃣'));
                if (!IsEmojiStart(cp) && !keycap) { text.Append(s, i, len); i += len; continue; }

                // collect the whole emoji sequence: variation selectors, skin tones, ZWJ joins, tags, flags, keycaps
                List<int> cps = new List<int> { cp };
                int j = i + len;
                bool flag = cp >= 0x1F1E6 && cp <= 0x1F1FF;
                while (j < s.Length)
                {
                    int n = char.ConvertToUtf32(s, j); int nl = char.IsSurrogatePair(s, j) ? 2 : 1;
                    if (n == 0xFE0F || n == 0x20E3 || (n >= 0x1F3FB && n <= 0x1F3FF) || (n >= 0xE0020 && n <= 0xE007F)) { cps.Add(n); j += nl; continue; }
                    if (flag && cps.Count == 1 && n >= 0x1F1E6 && n <= 0x1F1FF) { cps.Add(n); j += nl; continue; }
                    if (n == 0x200D && j + nl < s.Length) { int n2 = char.ConvertToUtf32(s, j + nl); cps.Add(n); cps.Add(n2); j += nl + (char.IsSurrogatePair(s, j + nl) ? 2 : 1); continue; }
                    break;
                }
                // plain symbols like © or ↔ only count as emoji with the emoji variation selector
                if (cp < 0x2600 && !keycap && !cps.Contains(0xFE0F)) { text.Append(s, i, j - i); i = j; continue; }
                if (text.Length > 0) { list.Add(new Piece { Text = text.ToString() }); text.Length = 0; }
                bool zwj = cps.Contains(0x200D);
                List<string> hex = new List<string>();
                foreach (int c in cps) if (zwj || c != 0xFE0F) hex.Add(c.ToString("x"));
                list.Add(new Piece { Text = s.Substring(i, j - i), IsEmoji = true, Code = string.Join("-", hex.ToArray()) });
                i = j;
            }
            if (text.Length > 0) list.Add(new Piece { Text = text.ToString() });
            return list;
        }

        // Emoji picture (PNG bytes) from the cache, downloading it the first time. null if unavailable.
        public static byte[] Emoji(string code)
        {
            try
            {
                Directory.CreateDirectory(EmojiDir);
                string file = Path.Combine(EmojiDir, code + ".png");
                if (File.Exists(file)) { byte[] b = File.ReadAllBytes(file); return b.Length > 0 ? b : null; }
                byte[] data = Download(TwemojiBase + code + ".png", 512 * 1024);
                if (data == null && !code.Contains("200d") && code.Contains("-")) data = Download(TwemojiBase + code.Split('-')[0] + ".png", 512 * 1024);
                File.WriteAllBytes(file, data ?? new byte[0]);   // remember misses too, so they aren't retried every time
                return data;
            }
            catch { return null; }
        }

        // Picture for a custom emote, found by its name on 7TV (the add-on doesn't send the real one).
        // Cached in the emoji folder, misses too. GIF when animated, PNG otherwise. null if not found.
        public static byte[] CustomEmoji(string name)
        {
            try
            {
                Directory.CreateDirectory(EmojiDir);
                string key = Path.Combine(EmojiDir, "7tv_" + name.ToLowerInvariant());
                if (File.Exists(key + ".gif")) return File.ReadAllBytes(key + ".gif");
                if (File.Exists(key + ".png")) return File.ReadAllBytes(key + ".png");
                if (File.Exists(key + ".miss") && (DateTime.Now - File.GetLastWriteTime(key + ".miss")).TotalDays < 3) return null;
                // Twitch sub emotes ("streamer1Hype": channel prefix, then a capital) are imported into servers
                // under their Twitch name: look those up on Twitch first, everything else on 7TV first
                bool twitchStyle = Regex.IsMatch(name, @"^[a-z][a-z0-9]{2,}[A-Z0-9]");
                byte[] data = null; bool animated = false;
                for (int pass = 0; pass < 2 && data == null; pass++)
                {
                    if ((pass == 0) == twitchStyle) data = TwitchEmote(name, out animated);
                    else
                    {
                        string id;
                        if (SevenTvLookup(name, out id, out animated))
                            data = Download("https://cdn.7tv.app/emote/" + id + "/2x." + (animated ? "gif" : "png"), 4 * 1024 * 1024);
                    }
                }
                if (data == null)
                {
                    File.WriteAllBytes(key + ".miss", new byte[0]);
                    Engine.Log("Discord popups: no picture found for the emote :" + name + ": (only on that server; Vesktop doesn't send it).");
                    return null;
                }
                animated = data.Length > 3 && data[0] == 'G' && data[1] == 'I' && data[2] == 'F';
                File.WriteAllBytes(key + (animated ? ".gif" : ".png"), data);
                return data;
            }
            catch { return null; }
        }

        // Twitch emote picture by name (via the public api.ivr.fi): global emotes directly, sub emotes
        // through the channel their prefix names ("streamer1" -> channel "streamer").
        static readonly Dictionary<string, Dictionary<string, string>> twitchChannels = new Dictionary<string, Dictionary<string, string>>();
        const int MaxTwitchChannels = 32;

        static byte[] TwitchEmote(string name, out bool animated)
        {
            animated = false;
            string id = null;
            try
            {
                string json = DownloadText("https://api.ivr.fi/v2/twitch/emotes/" + name);
                if (json != null)
                {
                    Dictionary<string, object> d = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                    object o;
                    if (d.TryGetValue("emoteID", out o) && o != null) id = Convert.ToString(o);
                }
                if (id == null)
                {
                    Match m = Regex.Match(name, @"^([a-z][a-z0-9]{2,}?)(\d*)[A-Z0-9_]");
                    if (m.Success)
                    {
                        string full = m.Groups[1].Value + m.Groups[2].Value;
                        foreach (string ch in new[] { m.Groups[1].Value, full })
                        {
                            Dictionary<string, string> codes = TwitchChannel(ch);
                            if (codes != null && codes.TryGetValue(name.ToLowerInvariant(), out id)) break;
                            id = null;
                        }
                    }
                }
            }
            catch { }
            if (id == null) return null;
            // "default" = the animated GIF when there is one, otherwise PNG
            byte[] data = Download("https://static-cdn.jtvnw.net/emoticons/v2/" + id + "/default/dark/2.0", 4 * 1024 * 1024);
            animated = data != null && data.Length > 3 && data[0] == 'G';
            return data;
        }

        // a channel's sub / bits / follower emotes: lowercase code -> emote id (cached for this run)
        static Dictionary<string, string> TwitchChannel(string login)
        {
            lock (twitchChannels)
            {
                Dictionary<string, string> codes;
                if (twitchChannels.TryGetValue(login, out codes)) return codes;
                codes = null;
                string json = DownloadText("https://api.ivr.fi/v2/twitch/emotes/channel/" + login);
                if (json != null)
                    try
                    {
                        codes = new Dictionary<string, string>();
                        Dictionary<string, object> d = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                        List<object> emotes = new List<object>();
                        object o;
                        if (d.TryGetValue("subProducts", out o) && o is System.Collections.ArrayList)
                            foreach (object sp in (System.Collections.ArrayList)o)
                            {
                                object e2; Dictionary<string, object> spd = sp as Dictionary<string, object>;
                                if (spd != null && spd.TryGetValue("emotes", out e2) && e2 is System.Collections.ArrayList) foreach (object e in (System.Collections.ArrayList)e2) emotes.Add(e);
                            }
                        foreach (string k in new[] { "bitEmotes", "localEmotes" })
                            if (d.TryGetValue(k, out o) && o is System.Collections.ArrayList) foreach (object e in (System.Collections.ArrayList)o) emotes.Add(e);
                        foreach (object e in emotes)
                        {
                            Dictionary<string, object> ed = e as Dictionary<string, object>;
                            if (ed != null && ed.ContainsKey("code") && ed.ContainsKey("id")) codes[Convert.ToString(ed["code"]).ToLowerInvariant()] = Convert.ToString(ed["id"]);
                        }
                    }
                    catch { codes = null; }
                if (!twitchChannels.ContainsKey(login) && twitchChannels.Count >= MaxTwitchChannels)
                {
                    string oldest = null; foreach (string k in twitchChannels.Keys) { oldest = k; break; }
                    if (oldest != null) twitchChannels.Remove(oldest);
                }
                twitchChannels[login] = codes;
                return codes;
            }
        }

        static string DownloadText(string url)
        {
            byte[] b = Download(url, 4 * 1024 * 1024);
            return b == null ? null : Encoding.UTF8.GetString(b);
        }

        static bool SevenTvLookup(string name, out string id, out bool animated)
        {
            id = null; animated = false;
            try
            {
                EnableModernTls();
                string body = "{\"query\":\"query($q:String!){emotes(query:$q,limit:20,filter:{exact_match:true,case_sensitive:false}){items{id name animated}}}\",\"variables\":{\"q\":\"" + name + "\"}}";
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://7tv.io/v3/gql");
                req.Method = "POST"; req.ContentType = "application/json"; req.Timeout = 6000; req.ReadWriteTimeout = 6000; req.UserAgent = "Mozilla/5.0 (OSC-Stats)";
                byte[] b = Encoding.UTF8.GetBytes(body);
                using (Stream rs = req.GetRequestStream()) rs.Write(b, 0, b.Length);
                string json;
                using (WebResponse resp = req.GetResponse()) using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) json = sr.ReadToEnd();
                Dictionary<string, object> d = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                System.Collections.ArrayList items = (System.Collections.ArrayList)((Dictionary<string, object>)((Dictionary<string, object>)d["data"])["emotes"])["items"];
                Dictionary<string, object> pick = null;
                foreach (object o in items)   // most popular first; prefer the exact spelling
                {
                    Dictionary<string, object> it = (Dictionary<string, object>)o;
                    if (pick == null) pick = it;
                    if (Convert.ToString(it["name"]) == name) { pick = it; break; }
                }
                if (pick == null) return false;
                id = Convert.ToString(pick["id"]); animated = pick["animated"] is bool && (bool)pick["animated"];
                return true;
            }
            catch { return false; }
        }

        // Fetches every emoji in the text ahead of time (call on a background thread).
        public static void Prefetch(string s)
        {
            foreach (Piece p in Split(s ?? ""))
                if (p.IsEmoji) { if (p.Code.StartsWith("custom:")) CustomEmoji(p.Code.Substring(7)); else Emoji(p.Code); }
        }

        // ---- pictures that may be animated (GIF): frames scaled to fit maxW x maxH
        public class Anim
        {
            public System.Drawing.Bitmap[] Frames; public int[] Delays; public int Total;
            public bool Animated { get { return Frames.Length > 1 && Total > 0; } }
            public int Width { get { return Frames[0].Width; } }
            public int Height { get { return Frames[0].Height; } }
            public System.Drawing.Bitmap At(int ms)
            {
                if (!Animated) return Frames[0];
                int t = ms % Total;
                for (int i = 0; i < Frames.Length; i++) { if (t < Delays[i]) return Frames[i]; t -= Delays[i]; }
                return Frames[Frames.Length - 1];
            }
        }

        public static Anim LoadAnim(byte[] data, int maxW, int maxH) { return LoadAnim(data, maxW, maxH, false); }

        // grow: small pictures are enlarged to fill maxW x maxH (GIF previews; tiny ones are hard to see in VR)
        public static Anim LoadAnim(byte[] data, int maxW, int maxH, bool grow)
        {
            float maxUp = grow ? 3f : 1f;
            if (data == null || data.Length == 0) return null;
            try
            {
                using (MemoryStream stream = new MemoryStream(data, false))
                using (System.Drawing.Image img = System.Drawing.Image.FromStream(stream))
                {
                    System.Drawing.Imaging.FrameDimension dim = new System.Drawing.Imaging.FrameDimension(img.FrameDimensionsList[0]);
                    int count = img.GetFrameCount(dim);
                    if (count > 1)
                    {
                        float sc = Math.Min(maxUp, Math.Min((float)maxW / img.Width, (float)maxH / img.Height));
                        int w = Math.Max(1, (int)(img.Width * sc)), h = Math.Max(1, (int)(img.Height * sc));
                        int[] raw = new int[count];
                        try
                        {
                            byte[] pd = img.GetPropertyItem(0x5100).Value;   // frame delays, 1/100 s each
                            for (int i = 0; i < count; i++) { int cs = BitConverter.ToInt32(pd, i * 4); raw[i] = cs < 2 ? 100 : cs * 10; }
                        }
                        catch { for (int i = 0; i < count; i++) raw[i] = 100; }
                        // Animated previews are short-lived but decoded frames are expensive. Keep each one
                        // below ~8 MB and 60 frames; skipped frame delays are folded into the retained frames.
                        int budget = Math.Max(2, Math.Min(60, 8 * 1024 * 1024 / Math.Max(1, w * h * 4)));
                        int stepN = (count + budget - 1) / budget;
                        List<System.Drawing.Bitmap> frames = new List<System.Drawing.Bitmap>(); List<int> delays = new List<int>();
                        for (int i = 0; i < count; i += stepN)
                        {
                            img.SelectActiveFrame(dim, i);
                            System.Drawing.Bitmap f = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                            using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(f))
                            {
                                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                                g.DrawImage(img, 0, 0, w, h);
                            }
                            int dl = 0; for (int k = i; k < Math.Min(count, i + stepN); k++) dl += raw[k];
                            frames.Add(f); delays.Add(dl);
                        }
                        Anim a = new Anim { Frames = frames.ToArray(), Delays = delays.ToArray() };
                        foreach (int dl in a.Delays) a.Total += dl;
                        return a;
                    }
                }
            }
            catch { }
            // still picture (or a format System.Drawing can't animate, like WebP)
            System.Drawing.Bitmap one = ImageDecode.Load(data);
            if (one == null) return null;
            float s1 = Math.Min(maxUp, Math.Min((float)maxW / one.Width, (float)maxH / one.Height));
            if (Math.Abs(s1 - 1f) > 0.01f)
            {
                System.Drawing.Bitmap sm = new System.Drawing.Bitmap(Math.Max(1, (int)(one.Width * s1)), Math.Max(1, (int)(one.Height * s1)), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(sm))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(one, 0, 0, sm.Width, sm.Height);
                }
                one.Dispose(); one = sm;
            }
            return new Anim { Frames = new[] { one }, Delays = new[] { 0 } };
        }

        // ---- GIF / image preview for the first link in a message
        static readonly Regex Link = new Regex(@"https?://[^\s<>""]+", RegexOptions.IgnoreCase);

        public static byte[] PreviewFor(string content, out string usedLink)
        {
            usedLink = null;
            foreach (Match m in Link.Matches(content ?? ""))
            {
                string url = m.Value.TrimEnd('.', ',', ')', '!', '?');
                Uri u;
                if (!Uri.TryCreate(url, UriKind.Absolute, out u)) continue;
                string host = u.Host.ToLowerInvariant(), path = u.AbsolutePath.ToLowerInvariant();
                string img = null;
                if (host.EndsWith("imgur.com") && path.EndsWith(".gifv")) img = url.Substring(0, url.Length - 1);   // .gifv -> .gif
                else if (Regex.IsMatch(path, @"\.(png|jpe?g|gif|webp)$") || host == "cdn.discordapp.com" || host == "media.discordapp.net") img = url;
                else if (host.EndsWith("tenor.com") || host.EndsWith("giphy.com") || host.EndsWith("klipy.com") || host.EndsWith("imgur.com") || host == "tenor.co")
                    img = PageImage(url);   // the GIF / picture the page links to
                else continue;              // other links stay as text (OSC Stats doesn't open random links)
                if (img == null) { Engine.Log("Discord popups: couldn't get the picture from a " + host + " link."); continue; }
                byte[] data = Download(img, 8 * 1024 * 1024);
                if (data != null) { usedLink = m.Value; return data; }
            }
            return null;
        }

        // <meta property="og:image" content="..."> from a Tenor / Giphy page
        static string PageImage(string url)
        {
            byte[] html = Download(url, 2 * 1024 * 1024);
            if (html == null) return null;
            string page = Encoding.UTF8.GetString(html);
            Match m = Regex.Match(page, @"<meta[^>]+property=[""']og:image[""'][^>]+content=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
            if (!m.Success) m = Regex.Match(page, @"<meta[^>]+content=[""']([^""']+)[""'][^>]+property=[""']og:image[""']", RegexOptions.IgnoreCase);
            if (m.Success) return WebUtility.HtmlDecode(m.Groups[1].Value);
            // no preview tag: the GIF itself, as Giphy / Tenor link it in the page
            m = Regex.Match(page, @"https://media\d?\.giphy\.com/media/[^""'\s\\]+?/giphy\.gif");
            if (!m.Success) m = Regex.Match(page, @"https://media\d?\.tenor\.com/[^""'\s\\]+?\.(gif|webp|png)");
            return m.Success ? m.Value : null;
        }

        // Sites like Giphy need TLS 1.2+; older .NET defaults don't include it.
        public static void EnableModernTls()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 /* TLS 1.2 */ | (SecurityProtocolType)12288 /* TLS 1.3 */; }
            catch { try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { } }
        }

        internal static byte[] Download(string url, int maxBytes)
        {
            EnableModernTls();
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = 5000; req.ReadWriteTimeout = 5000; req.UserAgent = "Mozilla/5.0 (OSC-Stats)";
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                using (MemoryStream ms = new MemoryStream())
                {
                    byte[] buf = new byte[16384]; int r;
                    while ((r = s.Read(buf, 0, buf.Length)) > 0) { ms.Write(buf, 0, r); if (ms.Length > maxBytes) return null; }
                    return ms.ToArray();
                }
            }
            catch { return null; }
        }
    }
}
