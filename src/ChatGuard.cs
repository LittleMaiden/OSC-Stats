// Pauses the stats while the player writes their own chatbox message (C# 5).
// Desktop: watches only the chatbox key / Enter / Esc, and only while VRChat is the active window.
// VR: VRChat's in-game keyboard can't be detected, so a SteamVR keybind pauses instead.
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OscStats
{
    public class ChatGuard
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        public bool Enabled = true;
        public int OpenKey = (int)Keys.Y;
        public double HoldSeconds = 15;   // keep the player's message visible after they send it
        public double MaxSeconds = 120;   // never stay paused longer than this

        bool typing;
        DateTime pausedUntil = DateTime.MinValue;
        bool openDown, enterDown, escDown;

        public bool Paused { get { return DateTime.Now < pausedUntil; } }
        public bool Typing { get { return typing && Paused; } }
        public double SecondsLeft { get { return Math.Max(0, (pausedUntil - DateTime.Now).TotalSeconds); } }

        public void Apply(Config c)
        {
            Enabled = c.ChatPauseEnabled;
            OpenKey = c.ChatOpenKey;
            HoldSeconds = c.ChatHoldSeconds;
            MaxSeconds = c.ChatMaxSeconds;
        }

        static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        static bool IsForeground(int pid)
        {
            if (pid == 0) return false;
            uint fg;
            GetWindowThreadProcessId(GetForegroundWindow(), out fg);
            return fg == (uint)pid;
        }

        // Call ~20x per second.
        public void Poll(int vrchatPid)
        {
            bool open = Down(OpenKey), enter = Down((int)Keys.Return), esc = Down((int)Keys.Escape);
            bool openPressed = open && !openDown, enterPressed = enter && !enterDown, escPressed = esc && !escDown;
            openDown = open; enterDown = enter; escDown = esc;

            if (typing && !Paused) typing = false; // timed out
            if (!Enabled || !IsForeground(vrchatPid)) return;

            if (!typing && openPressed) { typing = true; pausedUntil = DateTime.Now.AddSeconds(MaxSeconds); Engine.Log("Chatbox opened in VRChat: stats paused."); }
            else if (typing && enterPressed) { typing = false; pausedUntil = DateTime.Now.AddSeconds(HoldSeconds); Engine.Log("Message sent: stats resume in " + HoldSeconds + " s."); }
            else if (typing && escPressed) { typing = false; pausedUntil = DateTime.MinValue; Engine.Log("Chatbox closed: stats resumed."); }
        }

        // SteamVR keybind / UI button: pause, or resume early if already paused.
        public void TogglePause()
        {
            if (Paused) { pausedUntil = DateTime.MinValue; typing = false; Engine.Log("Stats resumed."); }
            else { pausedUntil = DateTime.Now.AddSeconds(MaxSeconds); typing = true; Engine.Log("Stats paused for chatting (press again to resume)."); }
        }
    }
}
