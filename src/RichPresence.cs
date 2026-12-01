// Discord Rich Presence ("Playing <your app name>" on your profile) over Discord's local connection
// (the \\.\pipe\discord-ipc-N pipe that the Discord app, or Vesktop with arRPC on, provides).
// Needs only an Application ID from discord.com/developers; no login, token or secret. (C# 5)
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace OscStats
{
    public class RichPresence
    {
        public volatile string Status = "off";
        // what to show (set by the engine); Details null = clear the presence
        public volatile string AppId = "", Details, State;
        public volatile bool Enabled;
        public long StartUnix;

        NamedPipeClientStream pipe;
        string connectedAppId, lastSent;
        DateTime lastSendAt = DateTime.MinValue;
        Thread thread;

        public void Start() { thread = new Thread(Loop); thread.IsBackground = true; thread.Name = "RichPresence"; thread.Start(); }

        void Loop()
        {
            while (true)
            {
                try { Tick(); }
                catch (Exception e) { Status = "lost connection (" + e.Message + ")"; Close(); }
                Thread.Sleep(2000);
            }
        }

        void Tick()
        {
            bool want = Enabled && Details != null;
            if (!Enabled) { if (pipe != null) { Clear(); Close(); } Status = "off"; return; }
            if (!System.Text.RegularExpressions.Regex.IsMatch(AppId ?? "", @"^\d{15,22}$")) { Status = "set your Application ID"; if (pipe != null) Close(); return; }
            if (pipe == null || connectedAppId != AppId) { Close(); if (!Connect()) return; }
            if (!want) { if (lastSent != null) Clear(); Status = "connected (VRChat not running, nothing shown)"; return; }

            string sig = Details + "|" + State + "|" + StartUnix;
            // Discord allows about one update every 15 s
            if (sig == lastSent || (DateTime.Now - lastSendAt).TotalSeconds < 15) return;
            Dictionary<string, object> activity = new Dictionary<string, object>();
            activity["details"] = Fit(Details);
            if (!string.IsNullOrEmpty(State)) activity["state"] = Fit(State);
            if (StartUnix > 0) activity["timestamps"] = new Dictionary<string, object> { { "start", StartUnix } };
            Send(1, Command(activity));
            lastSent = sig; lastSendAt = DateTime.Now;
            Status = "showing on your profile";
        }

        // Discord wants 2..128 characters
        static string Fit(string s) { s = (s ?? "").Trim(); if (s.Length < 2) s = s.PadRight(2, ' '); return s.Length > 128 ? s.Substring(0, 127) + "…" : s; }

        string Command(Dictionary<string, object> activity)
        {
            Dictionary<string, object> args = new Dictionary<string, object>();
            args["pid"] = System.Diagnostics.Process.GetCurrentProcess().Id;
            args["activity"] = activity;
            Dictionary<string, object> cmd = new Dictionary<string, object>();
            cmd["cmd"] = "SET_ACTIVITY"; cmd["args"] = args; cmd["nonce"] = Guid.NewGuid().ToString();
            return new JavaScriptSerializer().Serialize(cmd);
        }

        void Clear()
        {
            try { Send(1, Command(null)); } catch { }
            lastSent = null;
        }

        bool Connect()
        {
            for (int i = 0; i < 10; i++)
            {
                NamedPipeClientStream p = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut, PipeOptions.None);
                try { p.Connect(300); }
                catch { p.Dispose(); continue; }
                pipe = p;
                try
                {
                    Send(0, "{\"v\":1,\"client_id\":\"" + AppId + "\"}");   // handshake
                    string reply = Receive();
                    if (reply == null || reply.IndexOf("READY", StringComparison.Ordinal) < 0)
                    {
                        Status = reply != null && reply.Contains("Invalid Client ID") ? "Discord says the Application ID is wrong" : "Discord refused the connection";
                        Close(); return false;
                    }
                    connectedAppId = AppId; lastSent = null; Status = "connected";
                    return true;
                }
                catch { Close(); }
            }
            Status = "Discord not found (open Discord, or Vesktop with arRPC on)";
            return false;
        }

        void Send(int op, string json)
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            byte[] frame = new byte[8 + body.Length];
            BitConverter.GetBytes(op).CopyTo(frame, 0);
            BitConverter.GetBytes(body.Length).CopyTo(frame, 4);
            body.CopyTo(frame, 8);
            pipe.Write(frame, 0, frame.Length); pipe.Flush();
            if (op == 1) Receive();   // Discord answers every command; read it so the pipe doesn't fill up
        }

        string Receive()
        {
            byte[] head = ReadN(8);
            if (head == null) return null;
            int len = BitConverter.ToInt32(head, 4);
            if (len < 0 || len > 1 << 20) return null;
            byte[] body = ReadN(len);
            return body == null ? null : Encoding.UTF8.GetString(body);
        }

        byte[] ReadN(int n)
        {
            byte[] b = new byte[n]; int got = 0;
            while (got < n) { int r = pipe.Read(b, got, n - got); if (r <= 0) return null; got += r; }
            return b;
        }

        void Close() { try { if (pipe != null) pipe.Dispose(); } catch { } pipe = null; connectedAppId = null; lastSent = null; }

        public void Shutdown() { Enabled = false; if (pipe != null) { Clear(); Close(); } }

        // Vesktop installed but arRPC off? (null = fine)
        public static string VesktopWarning()
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"vesktop\settings.json");
            if (!File.Exists(path)) return null;
            try
            {
                Dictionary<string, object> d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                object o;
                if (d.TryGetValue("arRPC", out o) && o is bool && (bool)o) return null;
                return "If you use Vesktop: turn on Vesktop → Settings → “Rich Presence (arRPC)”. The Discord app works as is.";
            }
            catch { return null; }
        }
    }
}
