using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace OscStats
{
    internal sealed class PhoneNotifications
    {
        internal const int DefaultPort = 39582;
        const int MaxPacket = 4096;
        static readonly byte[] KeyPurpose = Encoding.ASCII.GetBytes("OSC Stats Connect pairing");
        readonly Action<Popup> notify;
        UdpClient listener;
        int port;
        string protectedCode;
        internal volatile string Status = "Off";

        internal PhoneNotifications(Action<Popup> notify) { this.notify = notify; }

        internal static byte[] GetCode(string protectedValue)
        {
            try
            {
                byte[] key = ProtectedData.Unprotect(Convert.FromBase64String(protectedValue), KeyPurpose, DataProtectionScope.CurrentUser);
                return key.Length == 16 ? key : null;
            }
            catch (FormatException) { return null; }
            catch (ArgumentException) { return null; }
            catch (CryptographicException) { return null; }
        }

        internal static string CreateCode()
        {
            var key = new byte[16];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(key);
            return Convert.ToBase64String(ProtectedData.Protect(key, KeyPurpose, DataProtectionScope.CurrentUser));
        }

        internal static string DisplayCode(byte[] key)
        {
            return key == null ? "" : BitConverter.ToString(key).Replace("-", "");
        }

        internal void Apply(bool enabled, int requestedPort, string protectedValue)
        {
            if (!enabled) { Stop(); Status = "Off"; return; }
            if (listener != null && port == requestedPort && protectedCode == protectedValue) return;
            Stop();
            byte[] secret = GetCode(protectedValue);
            if (secret == null) { Status = "Create a pairing code to start the receiver."; return; }
            UdpClient socket = null;
            try
            {
                socket = new UdpClient(AddressFamily.InterNetwork);
                socket.ExclusiveAddressUse = true;
                socket.Client.Bind(new IPEndPoint(IPAddress.Any, requestedPort));
                port = requestedPort;
                protectedCode = protectedValue;
                Volatile.Write(ref listener, socket);
                Status = "Listening on UDP " + port + " · waiting for your phone";
                new Thread(() => Read(socket, secret, requestedPort)) { IsBackground = true, Name = "Phone notifications" }.Start();
            }
            catch (SocketException e)
            {
                if (socket != null) socket.Close();
                Status = "Could not listen on UDP " + requestedPort + " · " + e.SocketErrorCode;
            }
        }

        internal void Stop()
        {
            UdpClient socket = Interlocked.Exchange(ref listener, null);
            if (socket != null) socket.Close();
        }

        static byte[] Derive(byte[] key, string usage)
        {
            using (var hmac = new HMACSHA256(key)) return hmac.ComputeHash(Encoding.ASCII.GetBytes(usage));
        }

        static byte[] OpenPacket(byte[] packet, byte[] encryptionKey, byte[] authenticationKey)
        {
            if (packet.Length < 65 || packet.Length > MaxPacket || packet[0] != 1 || (packet.Length - 49) % 16 != 0) return null;
            int tagOffset = packet.Length - 32;
            byte[] expected;
            using (var hmac = new HMACSHA256(authenticationKey)) expected = hmac.ComputeHash(packet, 0, tagOffset);
            int difference = 0;
            for (int i = 0; i < expected.Length; i++) difference |= expected[i] ^ packet[tagOffset + i];
            if (difference != 0) return null;

            var iv = new byte[16];
            Buffer.BlockCopy(packet, 1, iv, 0, iv.Length);
            try
            {
                using (var aes = Aes.Create())
                using (var decrypt = aes.CreateDecryptor(encryptionKey, iv))
                    return decrypt.TransformFinalBlock(packet, 17, tagOffset - 17);
            }
            catch (CryptographicException) { return null; }
        }

        void Read(UdpClient socket, byte[] secret, int activePort)
        {
            byte[] encryptionKey = Derive(secret, "oscstats-connect-v1-encryption");
            byte[] authenticationKey = Derive(secret, "oscstats-connect-v1-authentication");
            var json = new JavaScriptSerializer { MaxJsonLength = MaxPacket, RecursionLimit = 8 };
            var replay = new HashSet<string>(StringComparer.Ordinal);
            var received = new Queue<KeyValuePair<string, long>>();
            IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
            try
            {
                while (Volatile.Read(ref listener) == socket)
                {
                    byte[] packet = socket.Receive(ref from);
                    byte[] clear = OpenPacket(packet, encryptionKey, authenticationKey);
                    if (clear == null) continue;
                    Dictionary<string, object> message;
                    try { message = json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(clear)); }
                    catch (ArgumentException) { continue; }
                    catch (InvalidOperationException) { continue; }
                    if (message == null) continue;

                    long now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                    long created;
                    if (!long.TryParse(Field(message, "created", 30), NumberStyles.Integer, CultureInfo.InvariantCulture, out created) ||
                        created < now - 120 || created > now + 30) continue;
                    while (received.Count > 0 && received.Peek().Value < now - 150) replay.Remove(received.Dequeue().Key);
                    if (received.Count >= 512) continue;
                    string id = Convert.ToBase64String(packet, 1, 16);
                    if (!replay.Add(id)) continue;
                    received.Enqueue(new KeyValuePair<string, long>(id, now));

                    string app = Field(message, "app", 55), title = Field(message, "title", 100), body = Field(message, "body", 450);
                    if (title.Length == 0 && body.Length == 0) continue;
                    if (Volatile.Read(ref listener) != socket) return;
                    Status = "Phone connected · last notification " + DateTime.Now.ToString("HH:mm");
                    notify(new Popup { Title = title.Length == 0 ? "Phone notification" : title,
                        Content = (app.Length == 0 ? "Android" : app) + (body.Length == 0 ? "" : "\n" + body), Seconds = 6 });
                }
            }
            catch (ObjectDisposedException) { }
            catch (SocketException e)
            {
                if (Volatile.Read(ref listener) == socket)
                    Status = "Phone receiver stopped on UDP " + activePort + " · " + e.SocketErrorCode;
            }
            finally
            {
                Interlocked.CompareExchange(ref listener, null, socket);
                socket.Close();
            }
        }

        static string Field(Dictionary<string, object> fields, string key, int limit)
        {
            object value;
            if (!fields.TryGetValue(key, out value)) return "";
            string text = Convert.ToString(value, CultureInfo.InvariantCulture).Replace("\0", "").Trim();
            if (text.Length <= limit) return text;
            return text.Substring(0, char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit);
        }
    }
}
