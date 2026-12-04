using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace OscStats
{
    // Advertises a local, independent OSC receiver so VRChat can send to OSC Stats and VRCFT.
    internal sealed class VrcOscQuery : IDisposable
    {
        static readonly IPEndPoint Multicast = new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353);
        const string QueryService = "_oscjson._tcp.local";
        const string OscService = "_osc._udp.local";
        const string BrowseService = "_services._dns-sd._udp.local";
        readonly string name = "OSC-Stats-" + Guid.NewGuid().ToString("N").Substring(0, 6);
        readonly TcpListener http = new TcpListener(IPAddress.Loopback, 0);
        readonly UdpClient mdns = new UdpClient(AddressFamily.InterNetwork);
        readonly List<IPAddress> interfaces = new List<IPAddress>();
        readonly int udpPort;
        int httpPort;
        volatile bool closing;

        internal VrcOscQuery(int udpPort)
        {
            this.udpPort = udpPort;
            try
            {
                http.Start();
                httpPort = ((IPEndPoint)http.LocalEndpoint).Port;
                mdns.ExclusiveAddressUse = false;
                mdns.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                mdns.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
                mdns.Client.Bind(new IPEndPoint(IPAddress.Any, Multicast.Port));
                mdns.Client.ReceiveTimeout = 500;
                mdns.MulticastLoopback = true;
                foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up || !nic.SupportsMulticast) continue;
                    foreach (UnicastIPAddressInformation address in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (address.Address.AddressFamily != AddressFamily.InterNetwork || interfaces.Contains(address.Address)) continue;
                        try { mdns.JoinMulticastGroup(Multicast.Address, address.Address); interfaces.Add(address.Address); }
                        catch (SocketException) { }
                    }
                }
                if (interfaces.Count == 0) mdns.JoinMulticastGroup(Multicast.Address);
                new Thread(Serve) { IsBackground = true, Name = "OSCQuery HTTP" }.Start();
                new Thread(Advertise) { IsBackground = true, Name = "OSCQuery discovery" }.Start();
            }
            catch { Dispose(); throw; }
        }

        void Serve()
        {
            while (!closing)
            {
                try
                {
                    using (TcpClient client = http.AcceptTcpClient())
                    using (NetworkStream stream = client.GetStream())
                    {
                        stream.ReadTimeout = stream.WriteTimeout = 1000;
                        StringBuilder line = new StringBuilder();
                        for (int i = 0; i < 2048; i++)
                        {
                            int ch = stream.ReadByte();
                            if (ch < 0 || ch == '\n') break;
                            if (ch != '\r') line.Append((char)ch);
                        }
                        string request = line.ToString();
                        for (int i = 0, previous = 0; i < 8192; i++)
                        {
                            int ch = stream.ReadByte();
                            if (ch < 0 || (ch == '\n' && previous == '\n')) break;
                            if (ch != '\r') previous = ch;
                            if (i == 0 && ch == '\r') previous = '\n';
                        }
                        string[] parts = request.Split(' ');
                        string json = parts.Length == 3 && parts[0] == "GET" ? Reply(parts[1]) : null;
                        byte[] body = Encoding.UTF8.GetBytes(json ?? "{}");
                        byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 " + (json == null ? "404 Not Found" : "200 OK") +
                            "\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: " + body.Length + "\r\n\r\n");
                        stream.Write(head, 0, head.Length);
                        stream.Write(body, 0, body.Length);
                    }
                }
                catch (Exception e)
                {
                    if (closing) return;
                    if (!(e is IOException) && !(e is SocketException)) Engine.Log("OSCQuery HTTP: " + e.Message);
                }
            }
        }

        internal string Reply(string target)
        {
            if (target == "/?HOST_INFO")
                return new JavaScriptSerializer().Serialize(new { NAME = name, OSC_IP = "127.0.0.1", OSC_PORT = udpPort, OSC_TRANSPORT = "UDP",
                    EXTENSIONS = new { ACCESS = true, TYPE = true } });
            var parameters = new Dictionary<string, object> {
                { "EyeHeightAsMeters", Endpoint("/avatar/parameters/EyeHeightAsMeters", "f") },
                { "UserEyeTracking", Endpoint("/avatar/parameters/UserEyeTracking", "T") },
                { "UserFaceTracking", Endpoint("/avatar/parameters/UserFaceTracking", "T") }
            };
            var avatar = new Dictionary<string, object> {
                { "change", Endpoint("/avatar/change", "s") },
                { "eyeheight", Endpoint("/avatar/eyeheight", "f") },
                { "eyeheightscalingallowed", Endpoint("/avatar/eyeheightscalingallowed", "T") },
                { "avatarfullfacetracking", Endpoint("/avatar/avatarfullfacetracking", "T") },
                { "parameters", new { FULL_PATH = "/avatar/parameters", ACCESS = 0, CONTENTS = parameters } }
            };
            object node;
            if (target == "/") node = new { FULL_PATH = "/", ACCESS = 0, CONTENTS = new { avatar = new { FULL_PATH = "/avatar", ACCESS = 0, CONTENTS = avatar } } };
            else if (target == "/avatar") node = new { FULL_PATH = "/avatar", ACCESS = 0, CONTENTS = avatar };
            else if (target.StartsWith("/avatar/parameters/", StringComparison.Ordinal))
            { if (!parameters.TryGetValue(target.Substring(19), out node)) return null; }
            else if (target.StartsWith("/avatar/", StringComparison.Ordinal))
            { if (!avatar.TryGetValue(target.Substring(8), out node)) return null; }
            else return null;
            return new JavaScriptSerializer().Serialize(node);
        }

        static object Endpoint(string path, string type) { return new { FULL_PATH = path, ACCESS = 2, TYPE = type }; }

        void Advertise()
        {
            byte[] packet = Announcement(120);
            DateTime next = DateTime.MinValue;
            IPEndPoint source = new IPEndPoint(IPAddress.Any, 0);
            while (!closing)
            {
                if (DateTime.UtcNow >= next) { Publish(packet); next = DateTime.UtcNow.AddSeconds(5); }
                try
                {
                    byte[] query = mdns.Receive(ref source);
                    if (IsServiceQuery(query)) Publish(packet);
                }
                catch (SocketException) { }
                catch (ObjectDisposedException) { return; }
            }
        }

        static bool IsServiceQuery(byte[] packet)
        {
            if (packet.Length < 12 || (packet[2] & 0x80) != 0) return false;
            int questions = packet[4] << 8 | packet[5], offset = 12;
            for (int i = 0; i < questions && offset < packet.Length; i++)
            {
                StringBuilder name = new StringBuilder();
                int length;
                while (offset < packet.Length && (length = packet[offset++]) != 0)
                {
                    if (length > 63 || offset + length > packet.Length) return false;
                    if (name.Length > 0) name.Append('.');
                    name.Append(Encoding.ASCII.GetString(packet, offset, length));
                    offset += length;
                }
                if (offset + 4 > packet.Length) return false;
                offset += 4;
                string question = name.ToString();
                if (string.Equals(question, QueryService, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(question, OscService, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(question, BrowseService, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        void Publish(byte[] packet)
        {
            lock (mdns)
            {
                if (mdns.Client == null) return;
                if (interfaces.Count == 0)
                {
                    try { mdns.Send(packet, packet.Length, Multicast); }
                    catch (SocketException) { }
                    catch (ObjectDisposedException) { }
                    return;
                }
                foreach (IPAddress address in interfaces)
                {
                    try
                    {
                        mdns.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, address.GetAddressBytes());
                        mdns.Send(packet, packet.Length, Multicast);
                    }
                    catch (SocketException) { }
                    catch (ObjectDisposedException) { return; }
                }
            }
        }

        internal byte[] Announcement(int ttl)
        {
            string host = name + ".local";
            using (MemoryStream packet = new MemoryStream())
            {
                Number(packet, 0); Number(packet, 0x8400); Number(packet, 0); Number(packet, 9); Number(packet, 0); Number(packet, 0);
                foreach (string type in new[] { QueryService, OscService })
                {
                    string instance = name + "." + type;
                    Record(packet, BrowseService, 12, ttl, s => Name(s, type));
                    Record(packet, type, 12, ttl, s => Name(s, instance));
                    Record(packet, instance, 33, ttl, s => { Number(s, 0); Number(s, 0); Number(s, type == QueryService ? httpPort : udpPort); Name(s, host); });
                    Record(packet, instance, 16, ttl, s => s.WriteByte(0));
                }
                Record(packet, host, 1, ttl, s => s.Write(IPAddress.Loopback.GetAddressBytes(), 0, 4));
                return packet.ToArray();
            }
        }

        static void Record(Stream stream, string owner, int type, int ttl, Action<Stream> write)
        {
            Name(stream, owner);
            Number(stream, type); Number(stream, type == 12 ? 1 : 0x8001);
            Number(stream, 0); Number(stream, ttl);
            using (MemoryStream body = new MemoryStream())
            {
                write(body);
                Number(stream, (int)body.Length);
                body.WriteTo(stream);
            }
        }

        static void Number(Stream stream, int value) { stream.WriteByte((byte)(value >> 8)); stream.WriteByte((byte)value); }
        static void Name(Stream stream, string name)
        {
            foreach (string label in name.Split('.'))
            {
                byte[] bytes = Encoding.ASCII.GetBytes(label);
                stream.WriteByte((byte)bytes.Length);
                stream.Write(bytes, 0, bytes.Length);
            }
            stream.WriteByte(0);
        }

        public void Dispose()
        {
            if (closing) return;
            closing = true;
            lock (mdns)
            {
                if (httpPort != 0 && mdns.Client != null && mdns.Client.IsBound) Publish(Announcement(0));
                mdns.Close();
            }
            http.Stop();
        }
    }
}
