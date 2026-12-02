// Discord mute / deafen / push-to-talk through Discord's authenticated local RPC pipe. The first connection
// opens Discord's own authorization prompt; PKCE exchanges the returned code without storing a client secret.
// GET_VOICE_SETTINGS keeps the UI in sync even when mute/deafen is changed inside Discord. (C# 5)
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
    public class DiscordControl
    {
        public const string DefaultAppId = "1577685157668724766";
        public const string DefaultRedirectUri = "http://127.0.0.1/callback";

        public string AppId = DefaultAppId;
        public bool AutoPtt, ManualPtt, PttFollowsSteamVr;
        public volatile bool Muted, Deafened;
        public volatile bool PttActive, Talking;
        public volatile string Status = "connecting to Discord…";

        readonly object requestLock = new object();
        bool? requestedMute, requestedDeaf;
        string requestedVoiceMode;
        bool vrDetected, pttOriginalMuted, steamVrStateKnown, steamVrWasConnected;
        DateTime vrChangedAt = DateTime.MinValue, nextPoll = DateTime.MinValue;
        NamedPipeClientStream pipe;
        string connectedAppId, accessToken;
        DateTime tokenUntil = DateTime.MinValue;
        string loadedTokenForApp;
        Thread thread;
        volatile bool stopping, reconnect, authorizationDeclined;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();

        public void Apply(Config c)
        {
            string next = string.IsNullOrWhiteSpace(c.RpcAppId) ? DefaultAppId : c.RpcAppId.Trim();
            if (next != AppId) { AppId = next; accessToken = null; tokenUntil = DateTime.MinValue; loadedTokenForApp = null; authorizationDeclined = false; reconnect = true; }
            AutoPtt = c.DiscordAutoPtt; ManualPtt = c.DiscordManualPtt;
            PttFollowsSteamVr = c.DiscordPttFollowsSteamVr;
            if (thread == null)
            {
                thread = new Thread(Loop); thread.IsBackground = true; thread.Name = "DiscordLocalRpc"; thread.Start();
            }
        }

        public void ToggleMute()
        {
            bool target = !Muted; Request(target, null);
            Engine.Log("Discord RPC: requesting " + (target ? "mute" : "unmute") + ".");
        }

        public void ToggleDeafen()
        {
            bool target = !Deafened; Request(null, target);
            Engine.Log("Discord RPC: requesting " + (target ? "deafen" : "undeafen") + ".");
        }

        public void Reconnect()
        {
            accessToken = null; tokenUntil = DateTime.MinValue; loadedTokenForApp = AppId; DeleteSavedToken(); authorizationDeclined = false; reconnect = true;
            Status = "reconnecting — approve OSC Stats in Discord if asked…";
        }

        public void ResetState() { Reconnect(); }

        void Request(bool? mute, bool? deaf)
        {
            lock (requestLock)
            {
                if (mute.HasValue) requestedMute = mute;
                if (deaf.HasValue) requestedDeaf = deaf;
            }
        }

        public void Ptt(bool down)
        {
            if (!PttActive || down == Talking) return;
            if (down) { pttOriginalMuted = Muted; Talking = true; Request(false, null); }
            else { Talking = false; Request(pttOriginalMuted, null); }
        }

        public void SetPushToTalk(bool enabled)
        {
            ManualPtt = enabled;
            lock (requestLock) requestedVoiceMode = enabled ? "PUSH_TO_TALK" : "VOICE_ACTIVITY";
            if (enabled)
            {
                PttActive = true;
                Talking = false;
                Engine.Log("Push-to-talk on: Discord set to Push to Talk mode.");
            }
            else
            {
                if (Talking) Request(pttOriginalMuted, null);
                Talking = false;
                PttActive = false;
                Engine.Log("Push-to-talk off: Discord set to Voice Activity mode.");
            }
        }

        // Only the lightweight VR/PTT state machine runs on the engine thread; all pipe I/O is separate.
        public void Update(bool vrchatInVr, bool steamVrConnected)
        {
            if (!steamVrStateKnown) { steamVrStateKnown = true; steamVrWasConnected = steamVrConnected; }
            else
            {
                if (steamVrWasConnected != steamVrConnected && PttFollowsSteamVr)
                {
                    string mode = steamVrConnected ? "PUSH_TO_TALK" : "VOICE_ACTIVITY";
                    lock (requestLock) requestedVoiceMode = mode;
                    Engine.Log("Discord RPC: SteamVR " + (steamVrConnected ? "opened; requesting Discord Push to Talk" : "closed; requesting Discord Voice Activity") + " mode.");
                }
                steamVrWasConnected = steamVrConnected;
            }
            if (vrchatInVr != vrDetected) { vrDetected = vrchatInVr; vrChangedAt = DateTime.Now; }
            bool steady = (DateTime.Now - vrChangedAt).TotalSeconds >= 4;
            bool want = Talking || ManualPtt || (AutoPtt && vrDetected && steady);
            if (!steady && !ManualPtt) want = PttActive;

            if (want && !PttActive)
            {
                PttActive = true; Talking = false;
                Engine.Log("Push-to-talk on: Discord RPC kept the current mute state; hold your push-to-talk button to talk.");
            }
            else if (!want && PttActive)
            {
                if (Talking) Request(pttOriginalMuted, null);
                PttActive = false; Talking = false;
                Engine.Log("Push-to-talk off: Discord RPC kept the current mute state.");
            }
        }

        void Loop()
        {
            while (!stopping)
            {
                try
                {
                    if (reconnect) { reconnect = false; Close(); }
                    if (authorizationDeclined) { Thread.Sleep(250); continue; }
                    if (pipe == null || connectedAppId != AppId) { Close(); ConnectAndAuthenticate(); }
                    if (pipe != null) Tick();
                }
                catch (Exception e)
                {
                    string raw = e.Message ?? "unknown error";
                    if (IsAuthorizationCancelled(raw)) authorizationDeclined = true;
                    string nextStatus = FriendlyError(raw);
                    if (Status != nextStatus) Engine.Log("Discord RPC: " + nextStatus);
                    Status = nextStatus; Close();
                    Thread.Sleep(1500);
                }
                Thread.Sleep(100);
            }
            Close();
        }

        void Tick()
        {
            bool? mute, deaf; string voiceMode;
            lock (requestLock)
            {
                mute = requestedMute; deaf = requestedDeaf;
                voiceMode = requestedVoiceMode;
                requestedMute = requestedDeaf = null;
                requestedVoiceMode = null;
            }
            if (mute.HasValue || deaf.HasValue || !string.IsNullOrEmpty(voiceMode))
            {
                Dictionary<string, object> args = new Dictionary<string, object>();
                if (mute.HasValue) args["mute"] = mute.Value;
                if (deaf.HasValue) args["deaf"] = deaf.Value;
                if (!string.IsNullOrEmpty(voiceMode))
                {
                    Dictionary<string, object> mode = new Dictionary<string, object>(); mode["type"] = voiceMode;
                    args["mode"] = mode;
                }
                ReadVoice(Call("SET_VOICE_SETTINGS", args)); Status = "Local RPC connected"; return;
            }
            if (DateTime.Now >= nextPoll)
            {
                nextPoll = DateTime.Now.AddSeconds(1);
                ReadVoice(Call("GET_VOICE_SETTINGS", new Dictionary<string, object>())); Status = "Local RPC connected";
            }
        }

        void ConnectAndAuthenticate()
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(AppId ?? "", @"^\d{15,22}$")) throw new Exception("set a valid Discord Application ID");
            Status = "connecting to Discord Local RPC…";
            for (int i = 0; i < 10 && pipe == null; i++)
            {
                NamedPipeClientStream candidate = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut, PipeOptions.None);
                try { candidate.Connect(250); pipe = candidate; }
                catch { candidate.Dispose(); }
            }
            if (pipe == null) throw new Exception("Discord desktop isn't running (Vesktop arRPC only supports presence, not voice controls)");

            SendFrame(0, "{\"v\":1,\"client_id\":\"" + AppId + "\"}");
            Dictionary<string, object> ready = ReceivePayload();
            if (!IsEvent(ready, "READY")) throw new Exception(ErrorOf(ready));
            connectedAppId = AppId;

            LoadSavedToken();

            bool authenticated = false;
            if (!string.IsNullOrEmpty(accessToken) && DateTime.Now < tokenUntil)
            {
                try { Authenticate(accessToken); authenticated = true; SaveToken(); }
                catch { accessToken = null; tokenUntil = DateTime.MinValue; DeleteSavedToken(); }
            }
            if (!authenticated)
            {
                Status = "Check Discord and approve OSC Stats…";
                string verifier = Base64Url(RandomBytes(48)), challenge;
                using (SHA256 sha = SHA256.Create()) challenge = Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
                Dictionary<string, object> args = new Dictionary<string, object>();
                // The base rpc grant covers local client commands, including GET/SET_VOICE_SETTINGS.
                // Asking for the partner-only voice sub-scopes makes unapproved tester builds fail with invalid_scope.
                args["client_id"] = AppId; args["scope"] = new string[] { "rpc", "identify" };
                args["response_type"] = "code"; args["code_challenge"] = challenge; args["code_challenge_method"] = "S256";
                Dictionary<string, object> data = Data(Call("AUTHORIZE", args));
                string code = Str(data, "code");
                if (string.IsNullOrEmpty(code)) throw new Exception("Discord authorization returned no code");
                accessToken = ExchangeCode(code, verifier); tokenUntil = DateTime.Now.AddHours(1); Authenticate(accessToken); SaveToken();
            }
            nextPoll = DateTime.MinValue; Status = "Local RPC connected";
        }

        void Authenticate(string token)
        {
            Dictionary<string, object> args = new Dictionary<string, object>(); args["access_token"] = token;
            Dictionary<string, object> data = Data(Call("AUTHENTICATE", args)); object expires;
            if (data.TryGetValue("expires", out expires) && expires != null)
            {
                DateTime at; if (DateTime.TryParse(Convert.ToString(expires, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out at)) tokenUntil = at.ToLocalTime();
            }
        }

        string ExchangeCode(string code, string verifier)
        {
            string body = Form(new Dictionary<string, string> {
                { "client_id", AppId }, { "grant_type", "authorization_code" }, { "code", code },
                { "code_verifier", verifier }, { "redirect_uri", DefaultRedirectUri }
            });
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://discord.com/api/oauth2/token");
            req.Method = "POST"; req.ContentType = "application/x-www-form-urlencoded"; req.Timeout = 10000; req.ReadWriteTimeout = 10000;
            byte[] bytes = Encoding.UTF8.GetBytes(body); req.ContentLength = bytes.Length;
            using (Stream s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
            try
            {
                using (WebResponse response = req.GetResponse())
                using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                {
                    Dictionary<string, object> token = json.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                    string value = Str(token, "access_token");
                    if (string.IsNullOrEmpty(value)) throw new Exception("Discord token exchange returned no access token");
                    object seconds; if (token.TryGetValue("expires_in", out seconds)) tokenUntil = DateTime.Now.AddSeconds(Convert.ToDouble(seconds, CultureInfo.InvariantCulture));
                    return value;
                }
            }
            catch (WebException e)
            {
                string detail = ""; try { using (StreamReader r = new StreamReader(e.Response.GetResponseStream())) detail = r.ReadToEnd(); } catch { }
                throw new Exception("OAuth token exchange failed" + (detail.Length > 0 ? ": " + detail : ""));
            }
        }

        static string TokenPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OSC Stats", "discord_rpc_token.bin"); }
        }

        void LoadSavedToken()
        {
            if (loadedTokenForApp == AppId) return;
            loadedTokenForApp = AppId;
            try
            {
                if (!File.Exists(TokenPath)) return;
                byte[] clear = ProtectedData.Unprotect(File.ReadAllBytes(TokenPath), null, DataProtectionScope.CurrentUser);
                Dictionary<string, object> saved = json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(clear));
                if (Str(saved, "app_id") != AppId) return;
                string token = Str(saved, "access_token");
                long ticks;
                if (token.Length == 0 || !long.TryParse(Str(saved, "expires_ticks"), out ticks)) return;
                DateTime expires = new DateTime(ticks, DateTimeKind.Local);
                if (expires <= DateTime.Now.AddMinutes(1)) { DeleteSavedToken(); return; }
                accessToken = token; tokenUntil = expires;
            }
            catch (Exception e) { Engine.Log("Discord RPC: couldn't restore saved authorization: " + e.Message); DeleteSavedToken(); }
        }

        void SaveToken()
        {
            if (string.IsNullOrEmpty(accessToken) || tokenUntil <= DateTime.Now) return;
            try
            {
                string dir = Path.GetDirectoryName(TokenPath); if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                Dictionary<string, object> saved = new Dictionary<string, object>();
                saved["app_id"] = AppId; saved["access_token"] = accessToken; saved["expires_ticks"] = tokenUntil.Ticks.ToString(CultureInfo.InvariantCulture);
                byte[] clear = Encoding.UTF8.GetBytes(json.Serialize(saved));
                File.WriteAllBytes(TokenPath, ProtectedData.Protect(clear, null, DataProtectionScope.CurrentUser));
            }
            catch (Exception e) { Engine.Log("Discord RPC: couldn't save authorization: " + e.Message); }
        }

        static void DeleteSavedToken()
        {
            try { if (File.Exists(TokenPath)) File.Delete(TokenPath); } catch { }
        }

        Dictionary<string, object> Call(string cmd, Dictionary<string, object> args)
        {
            string nonce = Guid.NewGuid().ToString();
            Dictionary<string, object> request = new Dictionary<string, object>(); request["cmd"] = cmd; request["args"] = args; request["nonce"] = nonce;
            SendFrame(1, json.Serialize(request));
            while (true)
            {
                Dictionary<string, object> reply = ReceivePayload();
                if (IsEvent(reply, "ERROR")) throw new Exception(ErrorOf(reply));
                if (Str(reply, "nonce") == nonce) return reply;
                if (IsEvent(reply, "VOICE_SETTINGS_UPDATE")) ReadVoice(reply);
            }
        }

        void ReadVoice(Dictionary<string, object> payload)
        {
            Dictionary<string, object> data = Data(payload); object value;
            if (data.TryGetValue("mute", out value) && value is bool) Muted = (bool)value;
            if (data.TryGetValue("deaf", out value) && value is bool) Deafened = (bool)value;
        }

        void SendFrame(int op, string text)
        {
            byte[] body = Encoding.UTF8.GetBytes(text), frame = new byte[8 + body.Length];
            BitConverter.GetBytes(op).CopyTo(frame, 0); BitConverter.GetBytes(body.Length).CopyTo(frame, 4); body.CopyTo(frame, 8);
            pipe.Write(frame, 0, frame.Length); pipe.Flush();
        }

        Dictionary<string, object> ReceivePayload()
        {
            while (true)
            {
                byte[] head = ReadN(8); if (head == null) throw new Exception("Discord closed the RPC pipe");
                int op = BitConverter.ToInt32(head, 0), length = BitConverter.ToInt32(head, 4);
                if (length < 0 || length > 2 * 1024 * 1024) throw new Exception("invalid Discord RPC frame");
                byte[] body = ReadN(length); if (body == null) throw new Exception("incomplete Discord RPC frame");
                if (op == 3) { SendFrame(4, Encoding.UTF8.GetString(body)); continue; }
                if (op == 2) throw new Exception("Discord closed the RPC connection");
                return json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(body));
            }
        }

        byte[] ReadN(int count)
        {
            byte[] bytes = new byte[count]; int read = 0;
            while (read < count) { int n = pipe.Read(bytes, read, count - read); if (n <= 0) return null; read += n; }
            return bytes;
        }

        static Dictionary<string, object> Data(Dictionary<string, object> p)
        {
            object value; return p != null && p.TryGetValue("data", out value) && value is Dictionary<string, object> ? (Dictionary<string, object>)value : new Dictionary<string, object>();
        }
        static string Str(Dictionary<string, object> d, string key) { object v; return d != null && d.TryGetValue(key, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : ""; }
        static bool IsEvent(Dictionary<string, object> p, string evt) { return string.Equals(Str(p, "evt"), evt, StringComparison.OrdinalIgnoreCase); }
        static string ErrorOf(Dictionary<string, object> p)
        {
            Dictionary<string, object> d = Data(p); string message = Str(d, "message"), code = Str(d, "code");
            return (message.Length > 0 ? message : "Discord RPC request failed") + (code.Length > 0 ? " (" + code + ")" : "");
        }
        static byte[] RandomBytes(int count) { byte[] b = new byte[count]; using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(b); return b; }
        static string Base64Url(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
        static string Form(Dictionary<string, string> values)
        {
            List<string> parts = new List<string>(); foreach (KeyValuePair<string, string> p in values) parts.Add(Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value));
            return string.Join("&", parts.ToArray());
        }
        static string FriendlyError(string message)
        {
            if (IsAuthorizationCancelled(message)) return "Discord authorization cancelled — press Reconnect / authorize to try again";
            if (message.IndexOf("invalid_scope", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("scope is invalid", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("scope", StringComparison.OrdinalIgnoreCase) >= 0 && message.IndexOf("malformed", StringComparison.OrdinalIgnoreCase) >= 0)
                return "RPC access denied — add this Discord account under Developer Portal → App Testers, then reconnect";
            if (message.IndexOf("4006", StringComparison.OrdinalIgnoreCase) >= 0)
                return "RPC permission denied — add this Discord account under Developer Portal → App Testers, then reconnect";
            if (message.IndexOf("redirect", StringComparison.OrdinalIgnoreCase) >= 0)
                return "OAuth redirect mismatch — add " + DefaultRedirectUri + " under Discord Developer Portal → OAuth2 → Redirects";
            if (message.IndexOf("401", StringComparison.OrdinalIgnoreCase) >= 0 || message.IndexOf("invalid_client", StringComparison.OrdinalIgnoreCase) >= 0)
                return "OAuth rejected — confirm this Discord account is an application tester and the app has RPC voice access";
            return message;
        }
        static bool IsAuthorizationCancelled(string message)
        {
            return message.IndexOf("access_denied", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   message.IndexOf("authorization cancelled", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   message.IndexOf("authorization canceled", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   message.IndexOf("denied the request", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void Close() { try { if (pipe != null) pipe.Dispose(); } catch { } pipe = null; connectedAppId = null; }

        public void Shutdown()
        {
            stopping = true; try { if (pipe != null) pipe.Dispose(); } catch { }
            if (thread != null) thread.Join(1200); PttActive = Talking = false;
        }
    }
}
