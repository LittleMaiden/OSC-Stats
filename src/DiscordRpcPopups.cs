// Discord popups straight from the normal Discord desktop app (no Vesktop add-on needed). (C# 5)
// Connects to Discord's local RPC pipe, authorizes OSC Stats' Discord application once with the
// rpc.notifications.read scope and subscribes to NOTIFICATION_CREATE: Discord sends one event every time it would
// show a desktop notification (it already respects muted channels, Do Not Disturb and the chat you're viewing).
// The authorization is kept encrypted for this Windows user and renewed with its refresh token.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace OscStats
{
    public class DiscordRpcPopups
    {
        const string RedirectUri = DiscordControl.DefaultRedirectUri;
        static readonly string[] Scopes = { "rpc", "rpc.notifications.read", "identify" };

        readonly DiscordPopups popups;
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly object sync = new object();
        readonly Dictionary<string, string> places = new Dictionary<string, string>();   // channel id -> "Server · #channel"
        volatile bool enabled, declined, restart;
        volatile string status = "off";
        string appId = DiscordControl.DefaultAppId, connectedAppId;
        NamedPipeClientStream pipe;
        Thread thread;
        string accessToken, refreshToken; DateTime tokenUntil = DateTime.MinValue; string tokenApp;

        public DiscordRpcPopups(DiscordPopups target) { popups = target; }

        public string Status { get { return enabled ? status : "off"; } }

        public void Apply(bool on, string applicationId)
        {
            string id = string.IsNullOrWhiteSpace(applicationId) ? DiscordControl.DefaultAppId : applicationId.Trim();
            lock (sync)
            {
                if (id != appId) { appId = id; declined = false; restart = true; DropPipe(); }
                if (on != enabled)
                {
                    enabled = on; declined = false;
                    Engine.Log("Discord app popups " + (on ? "on." : "off."));
                    if (!on) DropPipe();
                }
            }
            if (on && thread == null) { thread = new Thread(Loop) { IsBackground = true, Name = "DiscordRpcPopups" }; thread.Start(); }
            wake.Set();
        }

        // Ask Discord for approval again (e.g. after declining the prompt).
        public void Reconnect()
        {
            lock (sync) { declined = false; restart = true; accessToken = refreshToken = null; tokenUntil = DateTime.MinValue; DeleteToken(); DropPipe(); }
            wake.Set();
        }

        void Loop()
        {
            string lastError = null;
            while (true)
            {
                if (!enabled || declined) { DropPipe(); wake.WaitOne(); continue; }
                try
                {
                    restart = false;
                    Connect();
                    lastError = null;
                    status = "connected to the Discord app";
                    while (enabled && !restart) Handle(Receive());
                }
                catch (Exception e)
                {
                    DropPipe();
                    if (!enabled || restart) continue;
                    if (e is OperationCanceledException) { wake.WaitOne(1000); continue; }
                    string message = e.Message ?? "error";
                    Engine.Log("Discord app popups: " + e.GetType().Name + ": " + message);
                    if (message.IndexOf("access_denied", StringComparison.OrdinalIgnoreCase) >= 0 || message.IndexOf("cancelled authorization", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        message.IndexOf("authorization cancel", StringComparison.OrdinalIgnoreCase) >= 0 || message.IndexOf("closed the window", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        declined = true;
                        status = "Discord authorization was cancelled. Click Reconnect to ask again.";
                    }
                    else if (message.IndexOf("invalid_scope", StringComparison.OrdinalIgnoreCase) >= 0 || message.IndexOf("4006", StringComparison.Ordinal) >= 0)
                    {
                        declined = true;
                        status = "Discord didn't allow notifications for this account. Add it under Developer Portal → App Testers, then Reconnect.";
                    }
                    else status = message;
                    if (lastError != status) Engine.Log("Discord app popups: " + status);
                    lastError = status;
                    wake.WaitOne(5000);
                }
            }
        }

        void Connect()
        {
            status = "looking for the Discord app…";
            string id; lock (sync) id = appId;
            NamedPipeClientStream found = null;
            for (int i = 0; i < 10 && found == null; i++)
            {
                var candidate = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut);
                try { candidate.Connect(250); found = candidate; }
                catch (Exception) { candidate.Dispose(); }
            }
            if (found == null) throw new Exception("the Discord app isn't running");
            lock (sync) { if (!enabled || restart) { found.Dispose(); throw new OperationCanceledException(); } pipe = found; }

            Send(0, "{\"v\":1,\"client_id\":\"" + id + "\"}");
            Dictionary<string, object> ready = Receive();
            if (Str(ready, "evt") != "READY") throw new Exception(ErrorOf(ready));
            connectedAppId = id;

            LoadToken(id);
            if (accessToken != null && DateTime.Now >= tokenUntil.AddMinutes(-5) && refreshToken != null)
            {
                try { Token(id, "grant_type=refresh_token&refresh_token=" + Uri.EscapeDataString(refreshToken)); }
                catch (Exception e) { Engine.Log("Discord app popups: couldn't renew the authorization (" + e.Message + ")."); accessToken = null; }
            }
            bool ok = false;
            if (accessToken != null && DateTime.Now < tokenUntil)
            {
                try { Authenticate(); ok = true; }
                catch (Exception) { accessToken = null; DeleteToken(); }
            }
            if (!ok)
            {
                status = "Check Discord and approve OSC Stats…";
                string verifier = Base64Url(RandomBytes(48)), challenge;
                using (SHA256 sha = SHA256.Create()) challenge = Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
                var args = new Dictionary<string, object> {
                    { "client_id", id }, { "scope", Scopes }, { "response_type", "code" },
                    { "code_challenge", challenge }, { "code_challenge_method", "S256" } };
                string code = Str(Data(Call("AUTHORIZE", args)), "code");
                if (code.Length == 0) throw new Exception("Discord authorization returned no code");
                Token(id, "grant_type=authorization_code&code=" + Uri.EscapeDataString(code) + "&code_verifier=" + Uri.EscapeDataString(verifier) +
                          "&redirect_uri=" + Uri.EscapeDataString(RedirectUri));
                Authenticate();
                Engine.Log("Discord app popups: authorized in Discord.");
            }
            Call("SUBSCRIBE", new Dictionary<string, object>(), "NOTIFICATION_CREATE");
            Engine.Log("Discord app popups: receiving Discord notifications.");
        }

        void Authenticate() { Call("AUTHENTICATE", new Dictionary<string, object> { { "access_token", accessToken } }); }

        // OAuth code / refresh-token exchange (PKCE public client, no secret).
        void Token(string id, string form)
        {
            var req = (HttpWebRequest)WebRequest.Create("https://discord.com/api/oauth2/token");
            req.Method = "POST"; req.ContentType = "application/x-www-form-urlencoded"; req.Timeout = 10000; req.ReadWriteTimeout = 10000;
            byte[] body = Encoding.UTF8.GetBytes("client_id=" + id + "&" + form);
            try
            {
                using (Stream s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                using (WebResponse r = req.GetResponse())
                using (var reader = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                {
                    var t = json.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                    accessToken = Str(t, "access_token");
                    if (accessToken.Length == 0) throw new Exception("Discord returned no access token");
                    string refresh = Str(t, "refresh_token"); if (refresh.Length > 0) refreshToken = refresh;
                    double seconds; tokenUntil = double.TryParse(Str(t, "expires_in"), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)
                        ? DateTime.Now.AddSeconds(seconds) : DateTime.Now.AddHours(1);
                    SaveToken(id);
                }
            }
            catch (WebException e)
            {
                string detail = "";
                if (e.Response != null)
                    try { using (var reader = new StreamReader(e.Response.GetResponseStream())) detail = Str(json.Deserialize<Dictionary<string, object>>(reader.ReadToEnd()), "error"); }
                    catch (Exception) { }
                throw new Exception("Discord sign-in failed" + (detail.Length > 0 ? " (" + detail + ")" : " (" + e.Status + ")"));
            }
        }

        // ---- NOTIFICATION_CREATE -> popup
        void Handle(Dictionary<string, object> payload)
        {
            if (Str(payload, "evt") != "NOTIFICATION_CREATE") return;
            try
            {
                Dictionary<string, object> d = Data(payload), message = Dict(d, "message"), author = Dict(message, "author");
                var p = new Popup();
                string name = Str(message, "nick");
                if (name.Length == 0) name = Str(author, "global_name");
                if (name.Length == 0) name = Str(d, "title");
                p.Title = name;
                string username = Str(author, "username");
                p.User = username.Length > 0 ? "@" + username : null;
                p.Where = Place(Str(d, "channel_id"), Str(message, "guild_id"));

                // what was sent: the text Discord shows (mentions and emoji already readable) plus markers for
                // attachments / stickers / embeds that DiscordPopups turns into "sent an image" and so on
                var text = new StringBuilder(Str(message, "content").Length > 0 ? Str(d, "body") : "");
                foreach (object a in List(message, "attachments"))
                {
                    var file = a as Dictionary<string, object>; if (file == null) continue;
                    string fileName = Str(file, "filename"), type = Str(file, "content_type");
                    text.Append(type.StartsWith("image/", StringComparison.Ordinal) ? " [image: " + fileName + "]" : " [attachment: " + fileName + "]");
                }
                if (List(message, "sticker_items").Count > 0 || List(message, "stickers").Count > 0) text.Append(" [sticker]");
                if (text.Length == 0 && List(message, "embeds").Count > 0) text.Append(" [embed]");
                if (text.Length == 0) text.Append(Str(d, "body"));
                p.Content = text.ToString().Trim();

                p.Icon = Avatar(Str(d, "icon_url"));
                popups.AddFromDiscordApp(p);
            }
            catch (Exception e) { Engine.Log("Discord app popups: couldn't read a notification (" + e.Message + ")."); }
        }

        // "Direct message", "Group name", or "Server · #channel" (looked up once per channel)
        string Place(string channelId, string guildId)
        {
            if (channelId.Length == 0) return null;
            string known; if (places.TryGetValue(channelId, out known)) return known;
            string where = guildId.Length == 0 ? "Direct message" : null;
            try
            {
                Dictionary<string, object> channel = Data(Call("GET_CHANNEL", new Dictionary<string, object> { { "channel_id", channelId } }));
                string channelName = Str(channel, "name"), type = Str(channel, "type");
                if (type == "3") where = channelName.Length > 0 ? channelName : "Group DM";
                else if (type == "1") where = "Direct message";
                else
                {
                    string gid = Str(channel, "guild_id"); if (gid.Length == 0) gid = guildId;
                    string guildName = gid.Length > 0 ? Str(Data(Call("GET_GUILD", new Dictionary<string, object> { { "guild_id", gid } })), "name") : "";
                    where = (guildName.Length > 0 ? guildName + " · " : "") + (channelName.Length > 0 ? "#" + channelName : "");
                }
            }
            catch (Exception) { }
            if (string.IsNullOrEmpty(where)) where = guildId.Length > 0 ? "Server" : "Direct message";
            if (places.Count > 500) places.Clear();
            places[channelId] = where;
            return where;
        }

        // profile picture as PNG (Discord's CDN converts it)
        static byte[] Avatar(string url)
        {
            if (!url.StartsWith("https://cdn.discordapp.com/", StringComparison.OrdinalIgnoreCase)) return null;
            url = url.Replace(".webp?", ".png?").Replace(".gif?", ".png?");
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url); req.Timeout = 4000; req.ReadWriteTimeout = 4000;
                using (WebResponse r = req.GetResponse()) using (Stream s = r.GetResponseStream()) using (var m = new MemoryStream())
                {
                    s.CopyTo(m);
                    return m.Length > 0 && m.Length < 4 * 1024 * 1024 ? m.ToArray() : null;
                }
            }
            catch (Exception) { return null; }
        }

        // ---- pipe
        Dictionary<string, object> Call(string cmd, Dictionary<string, object> args, string evt = null)
        {
            string nonce = Guid.NewGuid().ToString();
            var request = new Dictionary<string, object> { { "cmd", cmd }, { "args", args }, { "nonce", nonce } };
            if (evt != null) request["evt"] = evt;
            Send(1, json.Serialize(request));
            while (true)
            {
                Dictionary<string, object> reply = Receive();
                if (Str(reply, "nonce") == nonce) { if (Str(reply, "evt") == "ERROR") throw new Exception(ErrorOf(reply)); return reply; }
                if (Str(reply, "evt") == "ERROR") throw new Exception(ErrorOf(reply));
                Handle(reply);   // a notification that arrived while waiting
            }
        }

        void Send(int op, string text)
        {
            NamedPipeClientStream p = pipe; if (p == null) throw new OperationCanceledException();
            byte[] body = Encoding.UTF8.GetBytes(text), frame = new byte[8 + body.Length];
            BitConverter.GetBytes(op).CopyTo(frame, 0); BitConverter.GetBytes(body.Length).CopyTo(frame, 4); body.CopyTo(frame, 8);
            p.Write(frame, 0, frame.Length); p.Flush();
        }

        Dictionary<string, object> Receive()
        {
            while (true)
            {
                byte[] head = Read(8);
                int op = BitConverter.ToInt32(head, 0), length = BitConverter.ToInt32(head, 4);
                if (length < 0 || length > 8 * 1024 * 1024) throw new Exception("invalid Discord RPC frame");
                string text = Encoding.UTF8.GetString(Read(length));
                if (op == 3) { Send(4, text); continue; }
                if (op == 2) throw new Exception("Discord closed the connection");
                return json.Deserialize<Dictionary<string, object>>(text) ?? new Dictionary<string, object>();
            }
        }

        byte[] Read(int count)
        {
            NamedPipeClientStream p = pipe; if (p == null) throw new OperationCanceledException();
            byte[] bytes = new byte[count]; int read = 0;
            while (read < count) { int n = p.Read(bytes, read, count - read); if (n <= 0) throw new Exception("the Discord app closed"); read += n; }
            return bytes;
        }

        void DropPipe()
        {
            lock (sync) { if (pipe != null) try { pipe.Dispose(); } catch (Exception) { } pipe = null; }
            connectedAppId = null;
            if (enabled && status.StartsWith("connected", StringComparison.Ordinal)) status = "reconnecting to the Discord app…";
        }

        // ---- saved authorization (DPAPI, this Windows user only)
        static string TokenPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OSC Stats", "discord_popups_token.bin"); } }

        void LoadToken(string id)
        {
            if (tokenApp == id) return;
            tokenApp = id; accessToken = refreshToken = null; tokenUntil = DateTime.MinValue;
            try
            {
                if (!File.Exists(TokenPath)) return;
                var saved = json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(
                    ProtectedData.Unprotect(File.ReadAllBytes(TokenPath), null, DataProtectionScope.CurrentUser)));
                if (Str(saved, "app_id") != id) return;
                long ticks; if (!long.TryParse(Str(saved, "expires_ticks"), out ticks)) return;
                accessToken = Str(saved, "access_token"); refreshToken = Str(saved, "refresh_token");
                if (accessToken.Length == 0) accessToken = null;
                if (refreshToken.Length == 0) refreshToken = null;
                tokenUntil = new DateTime(ticks, DateTimeKind.Local);
            }
            catch (Exception) { DeleteToken(); }
        }

        void SaveToken(string id)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(TokenPath));
                var saved = new Dictionary<string, object> { { "app_id", id }, { "access_token", accessToken }, { "refresh_token", refreshToken ?? "" },
                    { "expires_ticks", tokenUntil.Ticks.ToString(CultureInfo.InvariantCulture) } };
                File.WriteAllBytes(TokenPath, ProtectedData.Protect(Encoding.UTF8.GetBytes(json.Serialize(saved)), null, DataProtectionScope.CurrentUser));
                tokenApp = id;
            }
            catch (Exception e) { Engine.Log("Discord app popups: couldn't save the authorization (" + e.Message + ")."); }
        }

        static void DeleteToken() { try { if (File.Exists(TokenPath)) File.Delete(TokenPath); } catch (Exception) { } }

        // ---- helpers
        static Dictionary<string, object> Data(Dictionary<string, object> p) { return Dict(p, "data"); }
        static Dictionary<string, object> Dict(Dictionary<string, object> d, string k)
        {
            object v; return d != null && d.TryGetValue(k, out v) && v is Dictionary<string, object> ? (Dictionary<string, object>)v : new Dictionary<string, object>();
        }
        static System.Collections.ArrayList List(Dictionary<string, object> d, string k)
        {
            object v; return d != null && d.TryGetValue(k, out v) && v is System.Collections.ArrayList ? (System.Collections.ArrayList)v : new System.Collections.ArrayList();
        }
        static string Str(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : ""; }
        static string ErrorOf(Dictionary<string, object> p)
        {
            Dictionary<string, object> d = Data(p); string message = Str(d, "message"), code = Str(d, "code");
            return (message.Length > 0 ? message : "Discord RPC request failed") + (code.Length > 0 ? " (" + code + ")" : "");
        }
        static byte[] RandomBytes(int n) { byte[] b = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }
        static string Base64Url(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
    }
}
