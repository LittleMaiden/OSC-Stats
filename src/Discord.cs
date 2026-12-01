// Discord mute / deafen / push-to-talk by pressing the global keybinds you set in Discord
// (User Settings > Keybinds: "Toggle Mute" and "Toggle Deafen"). No Discord login or setup beyond that.
// Push-to-talk works through mute: muted while idle, unmuted while the push-to-talk button is held,
// so Discord can stay on Voice Activity. Discord can't be asked whether you're muted, so OSC Stats
// keeps track of what it pressed (fixable with "Reset" if you also mute by hand). (C# 5)
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace OscStats
{
    public class DiscordControl
    {
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);
        const uint KEYUP = 0x2, EXTENDED = 0x1;

        public string MuteKey = "", DeafenKey = "";
        public bool AutoPtt, ManualPtt;

        public volatile bool Muted, Deafened;   // what OSC Stats has pressed so far
        public volatile bool PttActive;          // push-to-talk mode is on (auto or manual)
        public volatile bool Talking;            // push-to-talk button held right now

        bool vrDetected; DateTime vrChangedAt = DateTime.MinValue;

        public void Apply(Config c)
        {
            MuteKey = c.DiscordMuteKey; DeafenKey = c.DiscordDeafenKey;
            AutoPtt = c.DiscordAutoPtt; ManualPtt = c.DiscordManualPtt;
        }

        // Presses a combo like "Ctrl+Alt+Shift+M" (modifiers down, key down/up, modifiers up).
        public static bool Send(string combo)
        {
            uint mods; Keys key;
            if (!Hotkeys.Parse(combo, out mods, out key)) return false;
            byte[] modKeys = { 0x11 /* Ctrl */, 0x12 /* Alt */, 0x10 /* Shift */, 0x5B /* Win */ };
            uint[] modBits = { 2, 1, 4, 8 };
            for (int i = 0; i < 4; i++) if ((mods & modBits[i]) != 0) Down(modKeys[i]);
            Thread.Sleep(15);
            Down((byte)key); Thread.Sleep(30); Up((byte)key);
            Thread.Sleep(15);
            for (int i = 3; i >= 0; i--) if ((mods & modBits[i]) != 0) Up(modKeys[i]);
            return true;
        }
        static void Down(byte vk) { keybd_event(vk, (byte)MapVirtualKey(vk, 0), Extended(vk), UIntPtr.Zero); }
        static void Up(byte vk) { keybd_event(vk, (byte)MapVirtualKey(vk, 0), Extended(vk) | KEYUP, UIntPtr.Zero); }
        static uint Extended(byte vk) { return (vk >= 0x21 && vk <= 0x2E) ? EXTENDED : 0; } // arrows, Home, Del...

        bool PressMute()
        {
            if (string.IsNullOrEmpty(MuteKey)) { Engine.Log("Discord: set your Toggle Mute keybind on the Discord tab first."); return false; }
            Send(MuteKey); Muted = !Muted; return true;
        }

        public void ToggleMute() { if (PressMute()) Engine.Log("Discord " + (Muted ? "muted" : "unmuted")); }

        public void ToggleDeafen()
        {
            if (string.IsNullOrEmpty(DeafenKey)) { Engine.Log("Discord: set your Toggle Deafen keybind on the Discord tab first."); return; }
            Send(DeafenKey); Deafened = !Deafened;
            Engine.Log("Discord " + (Deafened ? "deafened" : "undeafened"));
        }

        // push-to-talk button (SteamVR or the window): unmute while held
        public void Ptt(bool down)
        {
            if (!PttActive || down == Talking) return;
            Talking = down;
            if (down && Muted) PressMute();
            else if (!down && !Muted) PressMute();
        }

        public void ResetState() { Muted = false; Deafened = false; Talking = false; Engine.Log("Discord state reset: unmuted, undeafened."); }

        // Call ~20x/sec. vrchatInVr: VRChat is running in VR mode right now.
        public void Update(bool vrchatInVr)
        {
            // only act once the VR state has been steady for a few seconds (no mute/unmute flapping)
            if (vrchatInVr != vrDetected) { vrDetected = vrchatInVr; vrChangedAt = DateTime.Now; }
            bool steady = (DateTime.Now - vrChangedAt).TotalSeconds >= 4;
            bool want = ManualPtt || (AutoPtt && vrDetected && steady);
            if (!steady && !ManualPtt) want = PttActive;   // wait until steady before switching

            if (want && !PttActive)
            {
                PttActive = true; Talking = false;
                if (!Muted) PressMute();
                Engine.Log("Push-to-talk on: Discord muted, hold your push-to-talk button to talk.");
            }
            else if (!want && PttActive)
            {
                PttActive = false;
                if (Muted) PressMute();
                Talking = false;
                Engine.Log("Push-to-talk off: Discord unmuted.");
            }
        }

        // Leave Discord the way we found it when OSC Stats closes.
        public void Shutdown() { if (PttActive && Muted) PressMute(); PttActive = false; }
    }
}
