using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace OscStats
{
    internal enum TwitchRoleAccess { Connect, Authorize, Ready }
    public sealed class TwitchChatter
    {
        public readonly string Id, Login, Name, ChannelId;
        internal TwitchChatter(string id, string login, string name, string channelId)
        { Id = id; Login = login; Name = name; ChannelId = channelId; }
        public override string ToString() { return Name; }
        public bool Matches(string query) { return TwitchStreaming.Matches(Name, query) || TwitchStreaming.Matches(Login, query); }
    }

    public sealed class TwitchChatState
    {
        public readonly string Status, Login, Channel;
        public readonly bool SigningIn;
        public readonly string[] Lines;
        public readonly TwitchChatter[] Chatters;
        internal readonly TwitchChatEntry[] Entries;
        internal readonly int Revision;
        internal TwitchChatState(string status, string login, string channel, bool signingIn, string[] lines, TwitchChatter[] chatters = null)
        {
            Status = status; Login = login; Channel = channel; SigningIn = signingIn; Lines = lines;
            Chatters = chatters ?? new TwitchChatter[0];
            Entries = Array.ConvertAll(lines, line => new TwitchChatEntry("", "", line, "", null, false));
        }

        internal TwitchChatState(string status, string login, string channel, bool signingIn, TwitchChatEntry[] entries, TwitchChatter[] chatters, int revision)
        {
            Status = status; Login = login; Channel = channel; SigningIn = signingIn;
            Entries = entries; Chatters = chatters; Revision = revision;
            Lines = Array.ConvertAll(entries, entry => entry.Name + ": " + entry.Body);
        }
    }

    // One worker owns the OAuth session and WebSocket, including refresh-token rotation.
    public sealed class TwitchStreaming : IDisposable
    {
        const string Identity = "https://id.twitch.tv/oauth2/";
        const string Helix = "https://api.twitch.tv/helix/";
        const string ClientId = "0ic3uj5u7ebipx7eawkdxbx3bl7mi6";
        const string ChatScope = "user:read:chat";
        const string ModerationScope = "moderator:manage:banned_users";
        const string RoleScope = "channel:manage:moderators";
        const string RedeemScope = "channel:read:redemptions";
        const string DeleteScope = "moderator:manage:chat_messages";
        const string FollowScope = "moderator:read:followers";
        const string SubscriptionScope = "channel:read:subscriptions";
        const string BitsScope = "bits:read";
        const string HypeScope = "channel:read:hype_train";
        const string ChatEvent = "channel.chat.message";
        const string RewardEvent = "channel.channel_points_custom_reward_redemption.add";
        const string AutomaticRewardEvent = "channel.channel_points_automatic_reward_redemption.add";
        const string LoginScopes = ChatScope + " " + ModerationScope + " " + RoleScope + " " + RedeemScope + " " +
            DeleteScope + " " + FollowScope + " " + SubscriptionScope + " " + BitsScope + " " + HypeScope;
        const string DeleteEvent = "channel.chat.message_delete", ClearUserEvent = "channel.chat.clear_user_messages", ClearEvent = "channel.chat.clear";
        internal const int Untimeout = -1;
        internal static readonly string[] AlertKeys = { "redeems", "follows", "subs", "bits" };
        internal static readonly string[] AlertLabels = { "Redemptions", "Follows", "Subscriptions and gifts", "Bits" };
        internal sealed class TestEvent
        {
            internal readonly string Label, Text, PopupTitle;
            internal readonly TwitchActivity Activity;

            internal TestEvent(string label, string text, TwitchActivity activity = TwitchActivity.None, string popupTitle = "")
            { Label = label; Text = text; Activity = activity; PopupTitle = popupTitle; }
        }

        internal static readonly TestEvent[] Tests = {
            new TestEvent("Message", "Hello from the local chat test!"),
            new TestEvent("Mention", "Hi @streamer!"),
            new TestEvent("Badges and emotes", "Sample emote :osc:"),
            new TestEvent("Redemption", "redeemed Hydrate", TwitchActivity.Redeem, "Twitch redemption"),
            new TestEvent("Follow", "followed the channel", TwitchActivity.Follow, "New Twitch follower"),
            new TestEvent("Subscription", "subscribed", TwitchActivity.Subscription, "Twitch subscription"),
            new TestEvent("Gifted subscriptions", "gifted 3 subscriptions", TwitchActivity.Subscription, "Twitch gifted subscriptions"),
            new TestEvent("Bits", "cheered 100 Bits", TwitchActivity.Bits, "Twitch Bits"),
            new TestEvent("Hype Train", "Level 2 · 75%", TwitchActivity.HypeTrain)
        };
        internal Action<string, string> Notify;
        volatile TwitchActivity alertPopups;
        internal const string RoleConnectHint = "Sign in as the broadcaster and open your own Twitch channel.";
        internal const string RoleAuthorizeHint = "Authorize OSC Stats to add moderators to your Twitch channel.";
        public const string DefaultTimeout = "600";
        public const int MaxTimeoutSeconds = 1209600;
        static readonly Uri EventSocket = new Uri("wss://eventsub.wss.twitch.tv/ws");
        static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        static readonly HttpClient badgeHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(8) };
        static readonly string sessionPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"OSC Stats\twitch-session.dat");
        readonly object gate = new object();
        readonly List<TwitchChatEntry> lines = new List<TwitchChatEntry>();
        readonly Dictionary<string, TwitchChatEntry> chatterStyles = new Dictionary<string, TwitchChatEntry>();
        readonly HashSet<string> lookingUpColors = new HashSet<string>();
        readonly Dictionary<string, TwitchChatBadge> nativeEmotes = new Dictionary<string, TwitchChatBadge>(StringComparer.Ordinal);
        volatile Dictionary<string, TwitchChatBadge> customEmotes = new Dictionary<string, TwitchChatBadge>(StringComparer.Ordinal);
        readonly SemaphoreSlim imageDownloads = new SemaphoreSlim(6);
        int revision;
        readonly Queue<string> recentIds = new Queue<string>();
        readonly HashSet<string> messageIds = new HashSet<string>();
        readonly List<TwitchChatter> chatters = new List<TwitchChatter>();
        TwitchChatter[] chatterSnapshot = new TwitchChatter[0];
        ModerationSession moderation;
        bool moderationBusy;
        volatile string moderationStatus = "";
        public string ModerationStatus { get { return moderationStatus; } }
        public bool NeedsRedeemPermission { get { lock (gate) return moderation != null && (!moderation.CanDelete || !moderation.CanFollow ||
            (moderation.Moderator == moderation.Channel && !moderation.HasBroadcasterEvents)); } }
        Task worker = Task.FromResult(0);
        CancellationTokenSource active;
        string configuredChannel;
        volatile TwitchChatState state = new TwitchChatState("Sign in to Twitch.", "", "", false, new string[0]);
        public TwitchChatState State { get { return state; } }

        internal void RunTest(int index, bool popup)
        {
            if (index < 0 || index >= Tests.Length) return;
            TestEvent test = Tests[index];
            if (popup)
            {
                var notify = Notify;
                if (test.PopupTitle.Length > 0 && notify != null)
                    notify("Test · " + test.PopupTitle, "SampleViewer " + test.Text);
                return;
            }

            lock (gate)
            {
                string message = index == 1 && state.Channel.Length > 0 ? "Hi @" + state.Channel + "!" : test.Text;
                TwitchChatBadge sampleImage = null;
                if (index == 2)
                {
                    using (var icon = Ui.MakeIcon(32))
                    using (var bitmap = icon.ToBitmap())
                    using (var png = new MemoryStream())
                    {
                        bitmap.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                        sampleImage = new TwitchChatBadge("") { Image = png.ToArray() };
                    }
                }
                string name = test.Activity == TwitchActivity.HypeTrain ? "Test · Hype Train" : "Test · SampleViewer";
                var entry = new TwitchChatEntry("", name, message, "#BE97FF", sampleImage == null ? null : new[] { sampleImage },
                    index == 1, fromChat: false) { Activity = test.Activity };
                if (sampleImage != null) entry.Emotes = new[] { new TwitchChatEmote(message.IndexOf(":osc:", StringComparison.Ordinal), 5, sampleImage) };
                lines.Add(entry);
                if (lines.Count > 20) lines.RemoveAt(0);
                PublishState(state.Status, state.Login, state.Channel, state.SigningIn);
            }
        }

        public void Apply(Config config)
        {
            alertPopups = config.TwitchAlertPopups;
            string channel = config.TwitchChannel;
            lock (gate)
            {
                if (configuredChannel == channel) return;
                // An in-progress login will already use the channel saved by the sign-in button.
                if (state.SigningIn) { configuredChannel = channel; return; }
                StartWorker(channel, false);
            }
        }

        public void SignIn(string channel)
        {
            lock (gate)
            {
                if (state.SigningIn) return;
                StartWorker(channel, true);
            }
        }

        public void SignOut()
        {
            lock (gate)
            {
                StopWorker();
                ForgetSession();
                state = new TwitchChatState("Signed out of Twitch.", "", "", false, new string[0]);
            }
        }

        void StartWorker(string channel, bool signIn)
        {
            StopWorker();
            configuredChannel = channel;
            state = new TwitchChatState(signIn ? "Contacting Twitch…" : "Connecting to Twitch…", "", "", signIn, new string[0]);
            var session = new CancellationTokenSource();
            active = session;
            Task previous = worker;
            worker = Task.Run(async delegate
            {
                try
                {
                    await previous.ConfigureAwait(false);
                    session.Token.ThrowIfCancellationRequested();
                    await Run(session, ClientId, signIn).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
                catch (TwitchError e) { Publish(session, e.Message); }
                catch (Exception) { Publish(session, "Couldn't connect to Twitch. Try signing in again."); }
                finally
                {
                    lock (gate)
                    {
                        if (active == session) active = null;
                        session.Dispose();
                    }
                }
            });
        }

        void StopWorker()
        {
            if (active != null) { active.Cancel(); active = null; }
            lines.Clear(); chatterStyles.Clear(); lookingUpColors.Clear(); recentIds.Clear(); messageIds.Clear();
            nativeEmotes.Clear();
            customEmotes = new Dictionary<string, TwitchChatBadge>(StringComparer.Ordinal);
            chatters.Clear(); chatterSnapshot = new TwitchChatter[0];
            moderation = null; moderationStatus = "";
        }

        public void Dispose() { lock (gate) StopWorker(); }

        void Publish(CancellationTokenSource session, string status, string login = "", string channel = "", bool signingIn = false)
        {
            lock (gate)
                if (session == active) PublishState(status, login, channel, signingIn);
        }

        void PublishState(string status, string login, string channel, bool signingIn)
        {
            state = new TwitchChatState(status, login, channel, signingIn, lines.ToArray(), chatterSnapshot, ++revision);
        }

        sealed class ModerationSession
        {
            public string Client, Access, Moderator, Channel, ChannelLogin;
            public bool CanBan, CanAddModerators, CanReadRedeems, CanDelete, CanFollow, HasBroadcasterEvents;
            public CancellationToken Stop;
        }

        internal TwitchRoleAccess RoleAccess
        {
            get
            {
                lock (gate)
                {
                    if (moderation == null || moderation.Channel != moderation.Moderator) return TwitchRoleAccess.Connect;
                    return moderation.CanAddModerators ? TwitchRoleAccess.Ready : TwitchRoleAccess.Authorize;
                }
            }
        }

        internal static bool TryModeratorLogin(string text, out string login)
        {
            login = (text ?? "").Trim().TrimStart('@').ToLowerInvariant();
            return Regex.IsMatch(login, @"^[a-z0-9_]{1,25}$");
        }

        internal async Task AddModerator(string channel, string username)
        {
            ModerationSession current;
            string login;
            lock (gate)
            {
                if (moderationBusy) return;
                current = moderation;
                if (current == null || current.Channel != current.Moderator ||
                    !string.Equals(channel, current.ChannelLogin, StringComparison.OrdinalIgnoreCase))
                { moderationStatus = RoleConnectHint; return; }
                if (!current.CanAddModerators) { moderationStatus = RoleAuthorizeHint; return; }
                if (!TryModeratorLogin(username, out login)) { moderationStatus = "Enter a Twitch username."; return; }
                if (login == current.ChannelLogin) { moderationStatus = "This user already owns the channel."; return; }
                moderationBusy = true;
                moderationStatus = "Adding Twitch moderator…";
            }

            string result;
            try
            {
                var users = await Request(HttpMethod.Get, Helix + "users?login=" + Uri.EscapeDataString(login),
                    current.Client, current.Access, null, current.Stop).ConfigureAwait(false);
                var matches = Value(users, "data") as IList;
                var user = matches != null && matches.Count > 0 ? matches[0] as Dictionary<string, object> : null;
                string id = Text(user, "id");
                if (id.Length == 0) result = "Twitch user @" + login + " was not found.";
                else
                {
                    lock (gate)
                        if (current != moderation) throw new OperationCanceledException();
                    current.Stop.ThrowIfCancellationRequested();
                    string endpoint = Helix + "moderation/moderators?broadcaster_id=" + Uri.EscapeDataString(current.Channel) +
                        "&user_id=" + Uri.EscapeDataString(id);
                    await Request(HttpMethod.Post, endpoint, current.Client, current.Access, null, current.Stop).ConfigureAwait(false);
                    result = "@" + login + " is now a moderator in #" + current.ChannelLogin + ".";
                }
            }
            catch (TwitchError e)
            {
                result = e.Code == HttpStatusCode.Unauthorized || e.Code == HttpStatusCode.Forbidden
                    ? "Twitch authorization failed. Sign in again and allow moderator management."
                    : e.Code == HttpStatusCode.BadRequest ? "Twitch couldn’t add @" + login + ". Check whether they are already a moderator, banned, or blocked." : e.Message;
            }
            catch (Exception) { result = "Couldn’t confirm the Twitch moderator change."; }
            lock (gate)
            {
                moderationBusy = false;
                if (current == moderation) moderationStatus = result;
            }
        }

        public static bool Matches(string text, string query)
        { return text.IndexOf(query.Trim(), StringComparison.OrdinalIgnoreCase) >= 0; }

        public static bool TryTimeout(string text, out int seconds)
        { return int.TryParse(text, out seconds) && seconds >= 1 && seconds <= MaxTimeoutSeconds; }

        public async Task Moderate(string channelId, string targetId, int seconds, string messageId = null)
        {
            ModerationSession current;
            TwitchChatter target;
            lock (gate)
            {
                current = moderation;
                if (moderationBusy) return;
                target = chatters.Find(c => c.Id == targetId && c.ChannelId == channelId);
                if (target == null || current == null || current.Channel != channelId ||
                    (messageId == null ? !current.CanBan : !current.CanDelete))
                { moderationStatus = "Sign in with Twitch moderation access and select a chatter in this channel."; return; }
                if (seconds < Untimeout || seconds > MaxTimeoutSeconds ||
                    (messageId != null && !lines.Exists(line => line.MessageId == messageId && line.User == targetId))) return;
                moderationBusy = true;
                moderationStatus = "Sending moderation action…";
            }
            string result;
            try
            {
                string query = "?broadcaster_id=" + Uri.EscapeDataString(current.Channel) + "&moderator_id=" + Uri.EscapeDataString(current.Moderator);
                if (messageId != null || seconds == Untimeout)
                {
                    string endpoint = messageId != null ? "moderation/chat" + query + "&message_id=" + Uri.EscapeDataString(messageId) :
                        "moderation/bans" + query + "&user_id=" + Uri.EscapeDataString(target.Id);
                    await Request(HttpMethod.Delete, Helix + endpoint, current.Client, current.Access, null, current.Stop).ConfigureAwait(false);
                    result = messageId != null ? "Message deleted." : "Restriction lifted for " + target.Name + ".";
                    if (messageId != null)
                        lock (gate)
                            if (current == moderation && lines.RemoveAll(line => line.MessageId == messageId) > 0)
                                PublishState(state.Status, state.Login, state.Channel, state.SigningIn);
                }
                else
                {
                    var data = new Dictionary<string, object> { { "user_id", target.Id } };
                    if (seconds > 0) data.Add("duration", seconds);
                    using (var body = new StringContent(new JavaScriptSerializer().Serialize(new { data }), Encoding.UTF8, "application/json"))
                        await Request(HttpMethod.Post, Helix + "moderation/bans" + query, current.Client, current.Access, body, current.Stop).ConfigureAwait(false);
                    result = seconds > 0 ? target.Name + " timed out for " + seconds + " seconds." : target.Name + " banned.";
                }
            }
            catch (TwitchError e)
            {
                result = e.Code == HttpStatusCode.Forbidden ? "Twitch requires moderator access in this channel." :
                    e.Code == HttpStatusCode.Unauthorized ? "Twitch authorization expired. Sign in again." : e.Message;
            }
            catch (Exception) { result = "Couldn't confirm the Twitch moderation action."; }
            lock (gate)
            {
                moderationBusy = false;
                if (current == moderation) moderationStatus = result;
            }
        }

        sealed class TwitchError : Exception
        {
            public readonly HttpStatusCode Code;
            public TwitchError(string message, HttpStatusCode code = 0) : base(message) { Code = code; }
        }

        async Task Run(CancellationTokenSource session, string client, bool signIn)
        {
            CancellationToken stop = session.Token;
            Dictionary<string, object> tokens = signIn ? await Authorize(session, client).ConfigureAwait(false) : ReadSession(client);
            if (tokens == null) { Publish(session, "Sign in to Twitch."); return; }
            if (signIn) SaveSession(session, client, tokens);
            bool refresh = false, verifyingRefresh = false;
            Dictionary<string, object> identity;
            int delay = 2;
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    if (refresh)
                    {
                        tokens = await PostForm("token", stop, "client_id", client, "grant_type", "refresh_token",
                            "refresh_token", Text(tokens, "refresh_token")).ConfigureAwait(false);
                        SaveSession(session, client, tokens);
                        refresh = false;
                        verifyingRefresh = true;
                    }
                    string access = Text(tokens, "access_token");
                    identity = await Request(HttpMethod.Get, Identity + "validate", null, access, null, stop).ConfigureAwait(false);
                    string login = Text(identity, "login"), userId = Text(identity, "user_id");
                    if (login.Length == 0 || userId.Length == 0 || Text(identity, "client_id") != client || !HasScope(identity, ChatScope))
                        throw new TwitchError("Sign in again and allow Twitch chat access.", HttpStatusCode.Forbidden);
                    verifyingRefresh = false;

                    string channel;
                    lock (gate) channel = configuredChannel;
                    if (string.IsNullOrEmpty(channel)) channel = login;
                    string broadcaster = userId;
                    if (!string.Equals(channel, login, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!Regex.IsMatch(channel, @"^[a-zA-Z0-9_]{1,25}$"))
                        { Publish(session, "Enter a Twitch channel name.", login); return; }
                        var users = await Request(HttpMethod.Get, Helix + "users?login=" + Uri.EscapeDataString(channel),
                            client, access, null, stop).ConfigureAwait(false);
                        var results = Value(users, "data") as IList;
                        if (results == null || results.Count == 0) { Publish(session, "Twitch channel not found.", login); return; }
                        broadcaster = Text(results[0] as Dictionary<string, object>, "id");
                    }
                    lock (gate)
                        if (active == session)
                            moderation = new ModerationSession {
                                Client = client, Access = access, Moderator = userId, Channel = broadcaster, ChannelLogin = channel, Stop = stop,
                                CanBan = HasScope(identity, ModerationScope), CanAddModerators = HasScope(identity, RoleScope),
                                CanDelete = HasScope(identity, DeleteScope), CanFollow = HasScope(identity, FollowScope),
                                CanReadRedeems = HasScope(identity, RedeemScope) || HasScope(identity, "channel:manage:redemptions"),
                                HasBroadcasterEvents = HasScope(identity, RedeemScope) && HasScope(identity, SubscriptionScope) &&
                                    HasScope(identity, BitsScope) && HasScope(identity, HypeScope)
                            };
                    Publish(session, "Connecting to #" + channel + "…", login, channel);
                    bool redeems = userId == broadcaster && (HasScope(identity, RedeemScope) || HasScope(identity, "channel:manage:redemptions"));
                    await ReceiveChat(session, client, access, login, channel, userId, broadcaster, redeems, identity).ConfigureAwait(false);
                    delay = 2;
                }
                catch (TwitchError e)
                {
                    if (e.Code == HttpStatusCode.Unauthorized && !refresh && !verifyingRefresh && Text(tokens, "refresh_token").Length > 0)
                    { refresh = true; continue; }
                    if (e.Code == HttpStatusCode.Unauthorized || e.Code == HttpStatusCode.Forbidden || (refresh && e.Code == HttpStatusCode.BadRequest))
                    {
                        lock (gate)
                            if (active == session)
                            {
                                ForgetSession(); lines.Clear(); chatterStyles.Clear(); lookingUpColors.Clear(); recentIds.Clear(); messageIds.Clear();
                                chatters.Clear(); chatterSnapshot = new TwitchChatter[0]; moderation = null;
                            }
                        Publish(session, "Twitch authorization ended. Sign in again.");
                        return;
                    }
                    Publish(session, e.Message, state.Login, state.Channel);
                }
                catch (OperationCanceledException) { if (stop.IsCancellationRequested) return; Publish(session, "Reconnecting to Twitch chat…", state.Login, state.Channel); }
                catch (HttpRequestException) { Publish(session, "Reconnecting to Twitch…", state.Login, state.Channel); }
                catch (IOException) { Publish(session, "Reconnecting to Twitch chat…", state.Login, state.Channel); }
                catch (WebSocketException) { Publish(session, "Reconnecting to Twitch chat…", state.Login, state.Channel); }
                await Task.Delay(TimeSpan.FromSeconds(delay), stop).ConfigureAwait(false);
                delay = Math.Min(30, delay * 2);
            }
        }

        async Task<Dictionary<string, object>> Authorize(CancellationTokenSource session, string client)
        {
            var stop = session.Token;
            var grant = await PostForm("device", stop, "client_id", client, "scopes", LoginScopes).ConfigureAwait(false);
            string device = Text(grant, "device_code"), code = Text(grant, "user_code");
            Uri verification;
            if (device.Length == 0 || code.Length == 0 || !Uri.TryCreate(Text(grant, "verification_uri"), UriKind.Absolute, out verification) ||
                verification.Scheme != Uri.UriSchemeHttps || (verification.Host != "www.twitch.tv" && verification.Host != "twitch.tv"))
                throw new TwitchError("Twitch returned an invalid sign-in code.");
            Publish(session, "Enter " + code + " at twitch.tv/activate.", "", "", true);
            stop.ThrowIfCancellationRequested();
            try { Process.Start(new ProcessStartInfo(verification.AbsoluteUri) { UseShellExecute = true }); } catch { }
            DateTime expires = DateTime.UtcNow.AddSeconds(Math.Max(30, Math.Min(1800, Number(grant, "expires_in", 600))));
            int interval = Math.Max(1, Math.Min(60, Number(grant, "interval", 5)));
            while (DateTime.UtcNow < expires)
            {
                await Task.Delay(TimeSpan.FromSeconds(interval), stop).ConfigureAwait(false);
                try
                {
                    return await PostForm("token", stop, "client_id", client, "scopes", LoginScopes, "device_code", device,
                        "grant_type", "urn:ietf:params:oauth:grant-type:device_code").ConfigureAwait(false);
                }
                catch (TwitchError e)
                {
                    if (e.Message == "slow_down") interval += 5;
                    else if (e.Message != "authorization_pending") throw;
                }
            }
            throw new TwitchError("Twitch sign-in expired. Try again.");
        }

        async Task ReceiveChat(CancellationTokenSource session, string client, string access, string login, string channel, string user,
            string broadcaster, bool redeems, Dictionary<string, object> identity)
        {
            var stop = session.Token;
            var badgeCatalog = LoadBadgeCatalog(client, access, broadcaster, stop);
            var emoteCatalog = LoadCustomEmotes(broadcaster, stop);
            await Task.WhenAll(badgeCatalog, emoteCatalog).ConfigureAwait(false);
            Dictionary<string, TwitchChatBadge> badges = await badgeCatalog.ConfigureAwait(false);
            var channelEmotes = await emoteCatalog.ConfigureAwait(false);
            lock (gate) if (active == session) customEmotes = channelEmotes;
            using (ClientWebSocket first = new ClientWebSocket())
            {
                ClientWebSocket socket = first;
                try
                {
                    var welcome = await OpenSocket(socket, EventSocket, stop).ConfigureAwait(false);
                    int keepalive = Keepalive(welcome);
                    string sessionId = Text(welcome, "id");
                    var chatCondition = new { broadcaster_user_id = broadcaster, user_id = user };
                    await Subscribe(ChatEvent, "1", chatCondition, sessionId, client, access, stop).ConfigureAwait(false);
                    var events = new List<Task>();
                    foreach (string type in new[] { DeleteEvent, ClearUserEvent, ClearEvent })
                        events.Add(SubscribeActivity(type, "1", chatCondition, sessionId, client, access, stop));
                    if (HasScope(identity, FollowScope))
                        events.Add(SubscribeActivity("channel.follow", "2", new { broadcaster_user_id = broadcaster, moderator_user_id = user }, sessionId, client, access, stop));
                    var ownChannel = new { broadcaster_user_id = broadcaster };
                    if (redeems)
                    {
                        events.Add(SubscribeActivity(RewardEvent, "1", ownChannel, sessionId, client, access, stop));
                        events.Add(SubscribeActivity(AutomaticRewardEvent, "2", ownChannel, sessionId, client, access, stop));
                    }
                    if (user == broadcaster)
                    {
                        if (HasScope(identity, SubscriptionScope))
                            foreach (string type in new[] { "channel.subscribe", "channel.subscription.gift", "channel.subscription.message" })
                                events.Add(SubscribeActivity(type, "1", ownChannel, sessionId, client, access, stop));
                        if (HasScope(identity, BitsScope)) events.Add(SubscribeActivity("channel.bits.use", "1", ownChannel, sessionId, client, access, stop));
                        if (HasScope(identity, HypeScope))
                            foreach (string phase in new[] { "begin", "progress", "end" })
                                events.Add(SubscribeActivity("channel.hype_train." + phase, "2", ownChannel, sessionId, client, access, stop));
                    }
                    await Task.WhenAll(events).ConfigureAwait(false);
                    Publish(session, "Reading #" + channel, login, channel);
                    DateTime validateBy = DateTime.UtcNow.AddMinutes(55);
                    while (DateTime.UtcNow < validateBy && !stop.IsCancellationRequested)
                    {
                        var packet = await Receive(socket, keepalive, stop).ConfigureAwait(false);
                        string kind = Text(Object(packet, "metadata"), "message_type");
                        if (kind == "notification") OnChatMessage(session, packet, broadcaster, channel, badges, client, access);
                        else if (kind == "revocation")
                        {
                            var subscription = Object(Object(packet, "payload"), "subscription");
                            if (Text(subscription, "type") != ChatEvent) continue;
                            string reason = Text(subscription, "status");
                            if (reason == "authorization_revoked" || reason == "user_removed")
                                throw new TwitchError("Twitch chat authorization ended.", HttpStatusCode.Forbidden);
                            throw new IOException("Twitch ended the chat subscription.");
                        }
                        else if (kind == "session_reconnect")
                        {
                            Uri url;
                            if (!Uri.TryCreate(Text(Object(Object(packet, "payload"), "session"), "reconnect_url"), UriKind.Absolute, out url) ||
                                url.Scheme != "wss" || url.Host != EventSocket.Host) throw new IOException("Invalid Twitch reconnect URL.");
                            var replacement = new ClientWebSocket();
                            try { keepalive = Keepalive(await OpenSocket(replacement, url, stop).ConfigureAwait(false)); }
                            catch { replacement.Dispose(); throw; }
                            socket.Dispose();
                            socket = replacement;
                        }
                    }
                }
                finally { if (socket != first) socket.Dispose(); }
            }
        }

        async Task SubscribeActivity(string type, string version, object condition, string sessionId, string client, string access, CancellationToken stop)
        {
            try { await Subscribe(type, version, condition, sessionId, client, access, stop).ConfigureAwait(false); }
            catch (TwitchError e) { Engine.Log("Twitch " + type + ": " + e.Message); }
            catch (HttpRequestException e) { Engine.Log("Twitch " + type + ": " + e.Message); }
            catch (OperationCanceledException) { stop.ThrowIfCancellationRequested(); Engine.Log("Twitch " + type + ": subscription timed out."); }
        }

        static async Task Subscribe(string type, string version, object condition, string session, string client, string access, CancellationToken stop)
        {
            var subscription = new { type, version, condition, transport = new { method = "websocket", session_id = session } };
            using (var body = new StringContent(new JavaScriptSerializer().Serialize(subscription), Encoding.UTF8, "application/json"))
                await Request(HttpMethod.Post, Helix + "eventsub/subscriptions", client, access, body, stop).ConfigureAwait(false);
        }

        static int Keepalive(Dictionary<string, object> welcome) { return Math.Max(10, Math.Min(600, Number(welcome, "keepalive_timeout_seconds", 30))) + 5; }

        static async Task<Dictionary<string, object>> OpenSocket(ClientWebSocket socket, Uri endpoint, CancellationToken stop)
        {
            socket.Options.KeepAliveInterval = TimeSpan.Zero;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                await socket.ConnectAsync(endpoint, timeout.Token).ConfigureAwait(false);
                var welcome = await Receive(socket, 10, timeout.Token).ConfigureAwait(false);
                var session = Object(Object(welcome, "payload"), "session");
                if (Text(Object(welcome, "metadata"), "message_type") != "session_welcome" || Text(session, "id").Length == 0)
                    throw new IOException("Twitch chat session did not start.");
                return session;
            }
        }

        static async Task<Dictionary<string, object>> Receive(ClientWebSocket socket, int seconds, CancellationToken stop)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
            using (var message = new MemoryStream())
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
                byte[] buffer = new byte[4096];
                WebSocketReceiveResult part;
                do
                {
                    part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token).ConfigureAwait(false);
                    if (part.MessageType != WebSocketMessageType.Text || message.Length + part.Count > 65536)
                        throw new IOException("Twitch chat connection ended.");
                    message.Write(buffer, 0, part.Count);
                } while (!part.EndOfMessage);
                return Json(Encoding.UTF8.GetString(message.ToArray()));
            }
        }

        void OnChatMessage(CancellationTokenSource session, Dictionary<string, object> packet, string broadcaster, string channel,
            Dictionary<string, TwitchChatBadge> catalog, string client, string access)
        {
            var metadata = Object(packet, "metadata");
            string type = Text(metadata, "subscription_type");
            bool ordinary = type == ChatEvent;
            var chat = Object(Object(packet, "payload"), "event");
            if (Text(chat, "broadcaster_user_id") != broadcaster) return;
            if (!ordinary && type != RewardEvent && type != AutomaticRewardEvent)
            {
                OnActivity(session, type, Text(metadata, "message_id"), chat);
                return;
            }
            var body = Object(chat, "message");
            string id = ordinary ? Text(chat, "message_id") : Text(chat, "id");
            string user = Text(chat, ordinary ? "chatter_user_id" : "user_id"), login = Text(chat, ordinary ? "chatter_user_login" : "user_login");
            string name = Clean(Text(chat, ordinary ? "chatter_user_name" : "user_name"), 40);
            string message = Clean(type == RewardEvent ? Text(chat, "user_input") : Text(body, "text"), 400);
            if (name.Length == 0 || (ordinary && message.Length == 0)) return;
            var reward = Object(chat, "reward");
            string label = type == RewardEvent ? Clean(Text(reward, "title"), 80) : type == AutomaticRewardEvent ? AutomaticRewardLabel(Text(reward, "type")) : "";
            string tag = type == RewardEvent ? Text(reward, "id") : type == AutomaticRewardEvent ? Text(reward, "type") :
                ChatRewardTag(Text(chat, "channel_points_custom_reward_id"), Text(chat, "message_type"));
            bool ping = PingsStreamer(body, message, broadcaster, channel) || Text(Object(chat, "reply"), "parent_user_id") == broadcaster;
            TwitchChatBadge[] badges = ordinary ? MessageBadges(chat, catalog) : null;
            TwitchChatEmote[] emotes;
            string color = ordinary ? Text(chat, "color") : "";
            bool lookupColor;
            lock (gate)
            {
                if (active != session || !RememberEvent(id)) return;
                TwitchChatEntry cached;
                if (!ordinary && chatterStyles.TryGetValue(user, out cached)) { badges = cached.Badges; color = cached.Color; }
                if (!ordinary && label.Length == 0) label = "a Channel Points reward";
                emotes = MessageEmotes(body, message);
                var entry = new TwitchChatEntry(user, name, message, color, badges, ping, tag, label, ordinary, !ordinary)
                    { Emotes = emotes, MessageId = ordinary ? id : "", Activity = ordinary ? TwitchActivity.None : TwitchActivity.Redeem };
                int existing = tag.Length == 0 || message.Length == 0 ? -1 : lines.FindLastIndex(pair =>
                    pair.User == user && pair.Text == message && pair.RewardTag == tag && pair.FromChat != ordinary && pair.FromReward == ordinary &&
                    (DateTime.UtcNow - pair.Received).TotalSeconds < 12);
                if (existing >= 0)
                {
                    var pair = lines[existing];
                    entry = new TwitchChatEntry(user, name, message, ordinary ? entry.Color : pair.Color, ordinary ? entry.Badges : pair.Badges,
                        ping || pair.Ping, tag, ordinary ? pair.Reward : label, true, true) {
                            Emotes = ordinary || pair.Emotes.Length == 0 ? emotes : pair.Emotes,
                            MessageId = ordinary ? id : pair.MessageId, Activity = TwitchActivity.Redeem };
                    lines[existing] = entry;
                }
                else
                {
                    lines.Add(entry);
                    if (lines.Count > 20) lines.RemoveAt(0);
                }
                if (ordinary && user.Length > 0) RememberStyle(user, entry);
                if (ordinary && user.Length > 0 && user != broadcaster)
                {
                    int index = chatters.FindIndex(c => c.Id == user);
                    if (index >= 0) chatters.RemoveAt(index);
                    chatters.Insert(0, new TwitchChatter(user, login, name, broadcaster));
                    if (chatters.Count > 200) chatters.RemoveAt(chatters.Count - 1);
                    chatterSnapshot = chatters.ToArray();
                }
                lookupColor = !ordinary && entry.Color.Length == 0 && user.Length > 0 && lookingUpColors.Count < 12 && lookingUpColors.Add(user);
                PublishState(state.Status, state.Login, state.Channel, false);
            }
            foreach (TwitchChatBadge badge in badges ?? new TwitchChatBadge[0])
                QueueChatImage(session, badge);
            foreach (TwitchChatEmote emote in emotes)
                QueueChatImage(session, emote.Asset);
            if (lookupColor) LookupNameColor(session, client, access, user);
            if (!ordinary) NotifyActivity(TwitchActivity.Redeem, "Twitch redemption", name + " redeemed " + label);
        }

        bool RememberEvent(string id)
        {
            if (id.Length == 0) return true;
            if (!messageIds.Add(id)) return false;
            recentIds.Enqueue(id);
            while (recentIds.Count > 256) messageIds.Remove(recentIds.Dequeue());
            return true;
        }

        void OnActivity(CancellationTokenSource session, string type, string id, Dictionary<string, object> data)
        {
            if (type == DeleteEvent || type == ClearUserEvent || type == ClearEvent)
            {
                string message = Text(data, "message_id"), userId = Text(data, "target_user_id");
                lock (gate)
                {
                    if (active != session) return;
                    if (type == DeleteEvent && message.Length > 0) RememberEvent(message);
                    if (lines.RemoveAll(line => line.FromChat &&
                        (type == ClearEvent || (type == DeleteEvent ? message.Length > 0 && line.MessageId == message :
                            userId.Length > 0 && line.User == userId))) > 0)
                        PublishState(state.Status, state.Login, state.Channel, state.SigningIn);
                }
                return;
            }
            string name = Clean(Text(data, "user_name"), 40), user = Text(data, "user_id");
            string body, title, activityId = "";
            TwitchActivity activity;
            switch (type)
            {
                case "channel.follow":
                    activity = TwitchActivity.Follow; title = "New Twitch follower"; body = "followed the channel"; break;
                case "channel.subscribe":
                    if (Value(data, "is_gift") is bool && (bool)Value(data, "is_gift")) return;
                    activity = TwitchActivity.Subscription; title = "Twitch subscription"; body = "subscribed"; break;
                case "channel.subscription.message":
                    activity = TwitchActivity.Subscription; title = "Twitch resubscription";
                    body = "resubscribed · " + Number(data, "cumulative_months", 1) + " months"; break;
                case "channel.subscription.gift":
                    activity = TwitchActivity.Subscription; title = "Twitch gifted subscriptions";
                    int gifts = Number(data, "total", 1);
                    body = "gifted " + gifts + (gifts == 1 ? " subscription" : " subscriptions"); break;
                case "channel.bits.use":
                    activity = TwitchActivity.Bits; title = "Twitch Bits";
                    int bits = Number(data, "bits", 0);
                    body = (Text(data, "type") == "cheer" ? "cheered " : "used ") + bits + (bits == 1 ? " Bit" : " Bits"); break;
                case "channel.hype_train.begin": case "channel.hype_train.progress": case "channel.hype_train.end":
                    activity = TwitchActivity.HypeTrain; title = name = "Hype Train"; activityId = Text(data, "id");
                    int level = Number(data, "level", 1), goal = Number(data, "goal", 0), progress = Number(data, "progress", 0);
                    body = type.EndsWith(".end", StringComparison.Ordinal) ? "ended at level " + level :
                        "Level " + level + (goal > 0 ? " · " + Math.Max(0, Math.Min(100, (int)(progress * 100.0 / goal))) + "%" : "");
                    break;
                default: return;
            }
            if (name.Length == 0) name = "Anonymous";
            lock (gate)
            {
                if (active != session || !RememberEvent(id)) return;
                if (activityId.Length > 0) lines.RemoveAll(line => line.Activity == activity && line.ActivityId == activityId);
                TwitchChatEntry style;
                chatterStyles.TryGetValue(user, out style);
                lines.Add(new TwitchChatEntry(user, name, body, style == null ? "" : style.Color,
                    style == null ? null : style.Badges, false, fromChat: false) { Activity = activity, ActivityId = activityId });
                if (lines.Count > 20) lines.RemoveAt(0);
                PublishState(state.Status, state.Login, state.Channel, state.SigningIn);
            }
            NotifyActivity(activity, title, name + " " + body);
        }

        void NotifyActivity(TwitchActivity activity, string title, string content)
        {
            var notify = Notify;
            if ((alertPopups & activity) != 0 && notify != null) notify(title, content);
        }

        void RememberStyle(string user, TwitchChatEntry entry)
        {
            if (chatterStyles.Count >= 250 && !chatterStyles.ContainsKey(user)) chatterStyles.Clear();
            chatterStyles[user] = entry;
            for (int i = 0; i < lines.Count; i++)
            {
                TwitchChatEntry older = lines[i];
                if (older.User != user || !older.FromReward || older.FromChat ||
                    (entry.Badges.Length == 0 && (older.Color.Length > 0 || entry.Color.Length == 0))) continue;
                lines[i] = new TwitchChatEntry(older.User, older.Name, older.Text, older.Color.Length > 0 ? older.Color : entry.Color,
                    entry.Badges.Length > 0 ? entry.Badges : older.Badges, older.Ping, older.RewardTag, older.Reward, older.FromChat, older.FromReward)
                    { Emotes = older.Emotes, MessageId = older.MessageId, Activity = older.Activity };
            }
        }

        static bool PingsStreamer(Dictionary<string, object> message, string text, string broadcaster, string channel)
        {
            var fragments = Value(message, "fragments") as IList;
            if (fragments != null)
                foreach (var fragment in fragments)
                    if (broadcaster.Length > 0 && Text(Object(fragment as Dictionary<string, object>, "mention"), "user_id") == broadcaster) return true;
            return channel.Length > 0 && Regex.IsMatch(text, @"(?<![\w@])@" + Regex.Escape(channel) + @"(?![\w])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        static string ChatRewardTag(string reward, string messageType)
        {
            if (reward.Length > 0) return reward;
            if (messageType == "channel_points_highlighted") return "send_highlighted_message";
            return messageType == "channel_points_sub_only" ? "single_message_bypass_sub_mode" : "";
        }

        static string AutomaticRewardLabel(string type)
        {
            switch (type)
            {
                case "send_highlighted_message": return "Highlight My Message";
                case "single_message_bypass_sub_mode": return "Send a Message in Sub-Only Mode";
                case "random_sub_emote_unlock": return "Unlock a Random Sub Emote";
                case "chosen_sub_emote_unlock": return "Unlock a Sub Emote";
                case "chosen_modified_sub_emote_unlock": return "Modify a Sub Emote";
                default: return "";
            }
        }

        static async Task<Dictionary<string, TwitchChatBadge>> LoadBadgeCatalog(string client, string access, string broadcaster, CancellationToken stop)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(4));
                var sets = await Task.WhenAll(
                    GetBadgeSets("chat/badges/global", client, access, timeout.Token),
                    GetBadgeSets("chat/badges?broadcaster_id=" + Uri.EscapeDataString(broadcaster), client, access, timeout.Token)).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                var catalog = new Dictionary<string, TwitchChatBadge>();
                foreach (IList collection in sets)
                    if (collection != null)
                        foreach (var entry in collection)
                        {
                            var set = entry as Dictionary<string, object>;
                            var versions = Value(set, "versions") as IList;
                            if (versions == null) continue;
                            foreach (var item in versions)
                            {
                                var badge = item as Dictionary<string, object>;
                                Uri url;
                                if (!Uri.TryCreate(Text(badge, "image_url_2x"), UriKind.Absolute, out url) ||
                                    url.Scheme != Uri.UriSchemeHttps || url.Host != "static-cdn.jtvnw.net") continue;
                                catalog[Text(set, "set_id") + "/" + Text(badge, "id")] = new TwitchChatBadge(url.AbsoluteUri);
                            }
                        }
                return catalog;
            }
        }

        static async Task<IList> GetBadgeSets(string path, string client, string access, CancellationToken stop)
        {
            try { return Value(await Request(HttpMethod.Get, Helix + path, client, access, null, stop).ConfigureAwait(false), "data") as IList; }
            catch (TwitchError) { return null; }
            catch (HttpRequestException) { return null; }
            catch (OperationCanceledException) { return null; }
        }

        static TwitchChatBadge[] MessageBadges(Dictionary<string, object> chat, Dictionary<string, TwitchChatBadge> catalog)
        {
            var items = Value(chat, "badges") as IList;
            var badges = new List<TwitchChatBadge>();
            if (items != null)
                foreach (var item in items)
                {
                    var data = item as Dictionary<string, object>;
                    TwitchChatBadge badge;
                    if (catalog.TryGetValue(Text(data, "set_id") + "/" + Text(data, "id"), out badge)) badges.Add(badge);
                    if (badges.Count >= 8) break;
                }
            return badges.ToArray();
        }

        TwitchChatEmote[] MessageEmotes(Dictionary<string, object> message, string text)
        {
            var emotes = new List<TwitchChatEmote>();
            int cursor = 0;
            foreach (var item in Value(message, "fragments") as IList ?? new object[0])
            {
                var fragment = item as Dictionary<string, object>;
                string label = Clean(Text(fragment, "text"), 400);
                if (label.Length == 0 || cursor >= text.Length) continue;
                int start = text.IndexOf(label, cursor, StringComparison.Ordinal);
                if (start < 0) continue;
                cursor = start + label.Length;
                string id = Text(Object(fragment, "emote"), "id");
                if (Text(fragment, "type") != "emote" || !EmoteId(id)) continue;
                TwitchChatBadge asset;
                if (!nativeEmotes.TryGetValue(id, out asset))
                {
                    if (nativeEmotes.Count >= 512) nativeEmotes.Clear();
                    asset = new TwitchChatBadge("https://static-cdn.jtvnw.net/emoticons/v2/" + id + "/static/dark/2.0");
                    nativeEmotes.Add(id, asset);
                }
                emotes.Add(new TwitchChatEmote(start, label.Length, asset));
            }

            foreach (Match word in Regex.Matches(text, @"\S+"))
            {
                TwitchChatBadge asset;
                if (!customEmotes.TryGetValue(word.Value, out asset) ||
                    emotes.Exists(emote => emote.Start < word.Index + word.Length && emote.Start + emote.Length > word.Index)) continue;
                emotes.Add(new TwitchChatEmote(word.Index, word.Length, asset));
            }
            emotes.Sort((a, b) => a.Start.CompareTo(b.Start));
            return emotes.ToArray();
        }

        static bool EmoteId(string id) { return Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{1,80}\z"); }

        static async Task<Dictionary<string, TwitchChatBadge>> LoadCustomEmotes(string broadcaster, CancellationToken stop)
        {
            string id = Uri.EscapeDataString(broadcaster);
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var ct = timeout.Token;
                var bttvGlobal = GetPublicEmotes("https://api.betterttv.net/3/cached/emotes/global", ct);
                var bttvRoom = GetPublicEmotes("https://api.betterttv.net/3/cached/users/twitch/" + id, ct);
                var ffzGlobal = GetPublicEmotes("https://api.frankerfacez.com/v1/set/global", ct);
                var ffzRoom = GetPublicEmotes("https://api.frankerfacez.com/v1/room/id/" + id, ct);
                var sevenGlobal = GetPublicEmotes("https://api.7tv.app/v3/emote-sets/global", ct);
                var sevenRoom = GetSevenRoom(id, ct);
                await Task.WhenAll(bttvGlobal, bttvRoom, ffzGlobal, ffzRoom, sevenGlobal, sevenRoom).ConfigureAwait(false);

                var catalog = new Dictionary<string, TwitchChatBadge>(StringComparer.Ordinal);
                AddFfz(catalog, ffzGlobal.Result);
                AddBetterTtv(catalog, bttvGlobal.Result);
                AddSeven(catalog, sevenGlobal.Result);
                AddFfz(catalog, ffzRoom.Result);
                var room = bttvRoom.Result as Dictionary<string, object>;
                AddBetterTtv(catalog, Value(room, "channelEmotes"));
                AddBetterTtv(catalog, Value(room, "sharedEmotes"));
                AddSeven(catalog, sevenRoom.Result);
                return catalog;
            }
        }

        static async Task<object> GetSevenRoom(string channel, CancellationToken stop)
        {
            const string root = "https://api.7tv.app/v3/";
            var user = await GetPublicEmotes(root + "users/twitch/" + channel, stop).ConfigureAwait(false) as Dictionary<string, object>;
            string id = Text(user, "emote_set_id");
            var embedded = Object(user, "emote_set");
            if (Value(embedded, "emotes") is IList) return embedded;
            return EmoteId(id) ? await GetPublicEmotes(root + "emote-sets/" + id, stop).ConfigureAwait(false) : null;
        }

        static async Task<object> GetPublicEmotes(string url, CancellationToken stop)
        {
            try
            {
                using (var reply = await badgeHttp.GetAsync(url, stop).ConfigureAwait(false))
                {
                    if (!reply.IsSuccessStatusCode) return null;
                    return new JavaScriptSerializer().DeserializeObject(await reply.Content.ReadAsStringAsync().ConfigureAwait(false));
                }
            }
            catch (OperationCanceledException) { return null; }
            catch (HttpRequestException) { return null; }
            catch (IOException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        static void AddBetterTtv(Dictionary<string, TwitchChatBadge> catalog, object data)
        {
            foreach (var item in data as IList ?? new object[0])
            {
                var emote = item as Dictionary<string, object>;
                string code = Text(emote, "code"), id = Text(emote, "id");
                if (code.Length > 0 && EmoteId(id))
                    catalog[code] = new TwitchChatBadge("https://cdn.betterttv.net/emote/" + id + "/2x");
            }
        }

        static void AddSeven(Dictionary<string, TwitchChatBadge> catalog, object data)
        {
            foreach (var item in Value(data as Dictionary<string, object>, "emotes") as IList ?? new object[0])
            {
                var emote = item as Dictionary<string, object>;
                string code = Text(emote, "name"), id = Text(emote, "id");
                if (code.Length == 0 || !EmoteId(id)) continue;
                var files = Value(Object(Object(emote, "data"), "host"), "files") as IList;
                string file = "2x.webp";
                if (files != null)
                    foreach (var entry in files)
                    {
                        string name = Text(entry as Dictionary<string, object>, "name");
                        if (name == "2x.png" || name == "2x.gif") { file = name; break; }
                    }
                catalog[code] = new TwitchChatBadge("https://cdn.7tv.app/emote/" + id + "/" + file);
            }
        }

        static void AddFfz(Dictionary<string, TwitchChatBadge> catalog, object data)
        {
            var sets = Object(data as Dictionary<string, object>, "sets");
            if (sets == null) return;
            foreach (var set in sets.Values)
                foreach (var item in Value(set as Dictionary<string, object>, "emoticons") as IList ?? new object[0])
                {
                    var emote = item as Dictionary<string, object>;
                    string name = Text(emote, "name");
                    var urls = Object(emote, "urls");
                    string image = Text(urls, "2");
                    if (image.Length == 0) image = Text(urls, "1");
                    if (image.StartsWith("//", StringComparison.Ordinal)) image = "https:" + image;
                    Uri url;
                    if (name.Length > 0 && Uri.TryCreate(image, UriKind.Absolute, out url) &&
                        url.Scheme == Uri.UriSchemeHttps && url.Host == "cdn.frankerfacez.com")
                        catalog[name] = new TwitchChatBadge(url.AbsoluteUri);
                }
        }

        void QueueChatImage(CancellationTokenSource session, TwitchChatBadge badge)
        {
            if (badge.Image == null && DateTime.UtcNow.Ticks >= Interlocked.Read(ref badge.RetryAfter) &&
                Interlocked.CompareExchange(ref badge.Requested, 1, 0) == 0)
                DownloadChatImage(session, badge);
        }

        async void DownloadChatImage(CancellationTokenSource session, TwitchChatBadge badge)
        {
            const int limit = 256 * 1024;
            bool acquired = false;
            try
            {
                await imageDownloads.WaitAsync(session.Token).ConfigureAwait(false);
                acquired = true;
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(session.Token))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(7));
                    using (var response = await badgeHttp.GetAsync(badge.Url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > limit) return;
                        using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var buffer = new MemoryStream())
                        {
                            var bytes = new byte[4096];
                            int count;
                            while ((count = await stream.ReadAsync(bytes, 0, bytes.Length, timeout.Token).ConfigureAwait(false)) != 0)
                            {
                                if (buffer.Length + count > limit) return;
                                buffer.Write(bytes, 0, count);
                            }
                            if (buffer.Length > 0) badge.Image = buffer.ToArray();
                        }
                    }
                }
                lock (gate)
                    if (active == session) PublishState(state.Status, state.Login, state.Channel, state.SigningIn);
            }
            catch (OperationCanceledException) { }
            catch (HttpRequestException) { }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            finally
            {
                if (badge.Image == null) Interlocked.Exchange(ref badge.RetryAfter, DateTime.UtcNow.AddSeconds(30).Ticks);
                Interlocked.Exchange(ref badge.Requested, 0);
                if (acquired) imageDownloads.Release();
            }
        }

        async void LookupNameColor(CancellationTokenSource session, string client, string access, string user)
        {
            string color = "";
            try
            {
                var data = await Request(HttpMethod.Get, Helix + "chat/color?user_id=" + Uri.EscapeDataString(user), client, access, null, session.Token).ConfigureAwait(false);
                var matches = Value(data, "data") as IList;
                if (matches != null && matches.Count > 0) color = Text(matches[0] as Dictionary<string, object>, "color");
            }
            catch (OperationCanceledException) { }
            catch (HttpRequestException) { }
            catch (TwitchError) { }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            lock (gate)
            {
                if (active != session) return;
                lookingUpColors.Remove(user);
                bool changed = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    TwitchChatEntry entry = lines[i];
                    if (!entry.FromReward || entry.User != user || entry.Color.Length != 0 || color.Length == 0) continue;
                    lines[i] = new TwitchChatEntry(entry.User, entry.Name, entry.Text, color, entry.Badges, entry.Ping,
                        entry.RewardTag, entry.Reward, entry.FromChat, entry.FromReward)
                        { Emotes = entry.Emotes, MessageId = entry.MessageId, Activity = entry.Activity };
                    changed = true;
                }
                if (changed) PublishState(state.Status, state.Login, state.Channel, state.SigningIn);
            }
        }

        static string Clean(string value, int limit)
        {
            string clean = Regex.Replace(value, @"[\p{Cc}\s]+", " ").Trim();
            if (clean.Length <= limit) return clean;
            if (char.IsHighSurrogate(clean[limit - 1])) limit--;
            return clean.Substring(0, limit) + "…";
        }

        static async Task<Dictionary<string, object>> PostForm(string endpoint, CancellationToken stop, params string[] fields)
        {
            var pairs = new List<KeyValuePair<string, string>>();
            for (int i = 0; i < fields.Length; i += 2) pairs.Add(new KeyValuePair<string, string>(fields[i], fields[i + 1]));
            using (var body = new FormUrlEncodedContent(pairs))
                return await Request(HttpMethod.Post, Identity + endpoint, null, null, body, stop).ConfigureAwait(false);
        }

        static async Task<Dictionary<string, object>> Request(HttpMethod method, string url, string client, string token, HttpContent body, CancellationToken stop)
        {
            using (var request = new HttpRequestMessage(method, url))
            {
                if (client != null) request.Headers.Add("Client-Id", client);
                if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Content = body;
                using (HttpResponseMessage response = await http.SendAsync(request, stop).ConfigureAwait(false))
                {
                    var data = response.Content == null ? new Dictionary<string, object>() :
                        Json(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                    if (response.IsSuccessStatusCode) return data;
                    string error = Text(data, "message");
                    if (error != "authorization_pending" && error != "slow_down")
                        error = "Twitch request failed (" + (int)response.StatusCode + ").";
                    throw new TwitchError(error, response.StatusCode);
                }
            }
        }

        static Dictionary<string, object> ReadSession(string client)
        {
            try
            {
                if (!File.Exists(sessionPath)) return null;
                var data = Json(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(sessionPath), null, DataProtectionScope.CurrentUser)));
                return Text(data, "client_id") == client ? data : null;
            }
            catch (IOException) { return null; }
            catch (CryptographicException) { return null; }
        }

        void SaveSession(CancellationTokenSource session, string client, Dictionary<string, object> tokens)
        {
            lock (gate)
            {
                if (session != active) return;
                tokens["client_id"] = client;
                byte[] bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(tokens)), null, DataProtectionScope.CurrentUser);
                Directory.CreateDirectory(Path.GetDirectoryName(sessionPath));
                string temp = sessionPath + ".tmp";
                try
                {
                    File.WriteAllBytes(temp, bytes);
                    if (File.Exists(sessionPath)) File.Replace(temp, sessionPath, null);
                    else File.Move(temp, sessionPath);
                }
                finally { File.Delete(temp); }
            }
        }

        static void ForgetSession()
        {
            try { File.Delete(sessionPath); }
            catch (IOException) { Engine.Log("Couldn't remove the saved Twitch session."); }
            catch (UnauthorizedAccessException) { Engine.Log("Couldn't remove the saved Twitch session."); }
        }

        static bool HasScope(Dictionary<string, object> data, string scope)
        {
            var scopes = Value(data, "scopes") as IList;
            return scopes != null && scopes.Contains(scope);
        }

        static Dictionary<string, object> Json(string value)
        {
            try { return new JavaScriptSerializer().DeserializeObject(value) as Dictionary<string, object> ?? new Dictionary<string, object>(); }
            catch (ArgumentException) { return new Dictionary<string, object>(); }
            catch (InvalidOperationException) { return new Dictionary<string, object>(); }
        }

        static object Value(Dictionary<string, object> data, string key) { object value; return data != null && data.TryGetValue(key, out value) ? value : null; }
        static Dictionary<string, object> Object(Dictionary<string, object> data, string key) { return Value(data, key) as Dictionary<string, object>; }
        static string Text(Dictionary<string, object> data, string key) { return Value(data, key) as string ?? ""; }
        static int Number(Dictionary<string, object> data, string key, int fallback)
        { int value; return int.TryParse(Convert.ToString(Value(data, key)), out value) ? value : fallback; }
    }
}
