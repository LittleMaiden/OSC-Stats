using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Valve.VR;

namespace OscStats
{
    internal sealed class VrcAvatarDeparture
    {
        bool wasRunning, awaitingRoom;
        string room;
        internal DateTime Due = DateTime.MaxValue;
        internal int Attempts;
        internal bool Confirming;

        internal bool Observe(DateTime now, bool running, string instance, bool enabled)
        {
            bool left = running && !string.IsNullOrEmpty(room) && room != instance;
            bool arrived = running && awaitingRoom && !string.IsNullOrEmpty(instance);
            bool closed = !running && wasRunning;
            room = instance;
            wasRunning = running;
            if (!enabled)
            {
                awaitingRoom = false;
                Due = DateTime.MaxValue;
                return false;
            }
            if (!left && !arrived && !closed) return false;
            awaitingRoom = left && string.IsNullOrEmpty(instance);
            Attempts = 0;
            Confirming = false;
            Due = closed ? now : now.AddSeconds(awaitingRoom ? 25 : 5);
            return true;
        }
    }

    internal sealed class VrcSleepMonitor
    {
        internal static readonly string[] StatusNames = { "Blue · Join Me", "Green · Online", "Orange · Ask Me", "Red · Do Not Disturb" };
        internal static readonly string[] StatusKeys = { "join me", "active", "ask me", "busy" };
        internal static int StatusIndex(string value)
        {
            int i = Array.IndexOf(StatusKeys, value);
            return i < 0 ? 2 : i;
        }

        internal const int StatusMessageLimit = 64;
        internal static string StatusMessage(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length <= StatusMessageLimit) return text;
            int max = char.IsHighSurrogate(text[StatusMessageLimit - 1]) ? StatusMessageLimit - 1 : StatusMessageLimit;
            return text.Substring(0, max);
        }

        internal static string[] RestoreStatus(string[] before, string[] applied, string[] current)
        {
            return new[] { current[0] == applied[0] ? before[0] : current[0], current[1] == applied[1] ? before[1] : current[1] };
        }

        HmdMatrix34_t anchor;
        DateTime lastMotion, wakeStart;
        bool hasAnchor, manual;
        internal bool Prompt { get; private set; }
        DateTime promptVisibleSince = DateTime.MinValue;
        internal bool Sleeping { get; private set; }

        internal void SetManual(bool enabled)
        {
            manual = enabled;
            Sleeping = enabled;
            Prompt = hasAnchor = false;
            promptVisibleSince = DateTime.MinValue;
            wakeStart = DateTime.MinValue;
        }

        internal void Tick(DateTime now, bool enabled, bool tracked, HmdMatrix34_t pose, int idleSeconds, int wakeSeconds)
        {
            if (manual) return;
            if (!enabled)
            {
                Prompt = Sleeping = hasAnchor = false;
                promptVisibleSince = DateTime.MinValue;
                wakeStart = DateTime.MinValue;
                return;
            }
            if (!tracked)
            {
                Prompt = hasAnchor = false;
                promptVisibleSince = DateTime.MinValue;
                wakeStart = DateTime.MinValue;
                return;
            }
            if (!hasAnchor)
            {
                hasAnchor = true;
                anchor = pose;
                lastMotion = now;
                return;
            }
            if (Moved(anchor, pose))
            {
                anchor = pose;
                if (Prompt) { Prompt = false; promptVisibleSince = DateTime.MinValue; }
                if (Sleeping && (wakeStart == DateTime.MinValue || (now - lastMotion).TotalSeconds > 3)) wakeStart = now;
                lastMotion = now;
                if (Sleeping && (now - wakeStart).TotalSeconds >= wakeSeconds)
                {
                    Sleeping = false;
                    wakeStart = DateTime.MinValue;
                }
            }
            if (!Sleeping && (now - lastMotion).TotalSeconds >= idleSeconds) Prompt = true;
        }

        internal void UpdatePromptTimeout(DateTime now, bool visible)
        {
            if (!Prompt || !visible)
            {
                promptVisibleSince = DateTime.MinValue;
                return;
            }
            if (promptVisibleSince == DateTime.MinValue) promptVisibleSince = now;
            if ((now - promptVisibleSince).TotalSeconds >= 15) Answer(true, now);
        }

        internal void Answer(bool yes, DateTime now)
        {
            if (!Prompt) return;
            Prompt = false;
            promptVisibleSince = DateTime.MinValue;
            Sleeping = yes;
            lastMotion = now;
            wakeStart = DateTime.MinValue;
        }

        static bool Moved(HmdMatrix34_t a, HmdMatrix34_t b)
        {
            float x = a.m3-b.m3, y = a.m7-b.m7, z = a.m11-b.m11;
            return x*x+y*y+z*z >= .0004f ||
                a.m2*b.m2 + a.m6*b.m6 + a.m10*b.m10 < .99939f ||
                a.m1*b.m1 + a.m5*b.m5 + a.m9*b.m9 < .99939f;
        }
    }

    internal sealed class SleepPresenceSync
    {
        string[] original, applied, attempted;
        string mode, text;
        int attempts;
        bool confirmed;
        DateTime nextAttempt;
        internal string Status { get; private set; }
        internal bool HasSnapshot { get { return original != null; } }

        static bool Equal(string[] a, string[] b)
        {
            return a != null && b != null && a[0] == b[0] && a[1] == b[1];
        }

        internal void Apply(string newMode, string newText, DateTime now, Func<string[]> read, Action<string[]> write)
        {
            if (mode != newMode || text != newText)
            {
                mode = newMode;
                text = newText;
                attempts = 0;
                confirmed = false;
                nextAttempt = DateTime.MinValue;
            }
            if (confirmed || attempts >= 4 || now < nextAttempt) return;
            nextAttempt = now.AddSeconds(++attempts * 3);
            try
            {
                string[] current = read();
                if (original == null) original = current;
                if (Equal(current, attempted)) applied = attempted;
                var desired = new[] { mode, text.Length == 0 ? original[1] : text };
                if (!Equal(current, desired) && attempts <= 3)
                {
                    attempted = desired;
                    write(desired);
                    current = read();
                }
                if (Equal(current, desired))
                {
                    if (Equal(current, attempted)) applied = attempted;
                    confirmed = true;
                    Status = "Sleep status confirmed by VRChat.";
                }
                else Status = attempts < 4 ? "Waiting for VRChat to confirm the sleep status…" : "VRChat did not confirm the sleep status.";
            }
            catch (Exception e)
            {
                Status = (attempts < 4 ? "Retrying sleep status · " : "Sleep status failed · ") + e.Message;
            }
        }

        internal bool Restore(Func<string[]> read, Action<string[]> write)
        {
            if (!HasSnapshot) return true;
            try
            {
                if (attempted != null)
                {
                    string[] current = read();
                    string[] restored = VrcSleepMonitor.RestoreStatus(original, attempted, current);
                    if (applied != null)
                        for (int i = 0; i < restored.Length; i++)
                            if (current[i] == applied[i]) restored[i] = original[i];
                    if (!Equal(current, restored))
                    {
                        write(restored);
                        if (!Equal(restored, read()))
                            throw new InvalidOperationException("VRChat has not confirmed the previous status yet.");
                    }
                }
                Status = "Sleep status restored.";
                original = applied = attempted = null;
                return true;
            }
            catch (Exception e)
            {
                Status = "Status restore pending · " + e.Message;
                return false;
            }
        }
    }

    internal sealed class SleepMicrophone
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MmDeviceEnumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, int state, out IntPtr collection);
            void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice
        {
            void Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object volume);
        }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEndpointVolume
        {
            void RegisterControlChangeNotify(IntPtr notify);
            void UnregisterControlChangeNotify(IntPtr notify);
            void GetChannelCount(out uint count);
            void SetMasterVolumeLevel(float level, IntPtr context);
            void SetMasterVolumeLevelScalar(float level, IntPtr context);
            void GetMasterVolumeLevel(out float level);
            void GetMasterVolumeLevelScalar(out float level);
            void SetChannelVolumeLevel(uint channel, float level, IntPtr context);
            void SetChannelVolumeLevelScalar(uint channel, float level, IntPtr context);
            void GetChannelVolumeLevel(uint channel, out float level);
            void GetChannelVolumeLevelScalar(uint channel, out float level);
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, IntPtr context);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
        }

        IEndpointVolume mutedByApp;
        internal void Mute()
        {
            IDeviceEnumerator enumerator = null;
            IDevice device = null;
            IEndpointVolume volume = null;
            try
            {
                enumerator = (IDeviceEnumerator)new MmDeviceEnumerator();
                try { enumerator.GetDefaultAudioEndpoint(1, 2, out device); }
                catch (COMException) { enumerator.GetDefaultAudioEndpoint(1, 0, out device); }
                Guid id = typeof(IEndpointVolume).GUID;
                object activated;
                device.Activate(ref id, 1, IntPtr.Zero, out activated);
                volume = (IEndpointVolume)activated;
                bool alreadyMuted;
                volume.GetMute(out alreadyMuted);
                if (alreadyMuted) return;
                volume.SetMute(true, IntPtr.Zero);
                mutedByApp = volume;
                volume = null;
            }
            finally { Release(volume); Release(device); Release(enumerator); }
        }

        internal void Restore()
        {
            if (mutedByApp == null) return;
            try { mutedByApp.SetMute(false, IntPtr.Zero); }
            finally { Release(mutedByApp); mutedByApp = null; }
        }

        static void Release(object instance) { if (instance != null) Marshal.ReleaseComObject(instance); }
    }
}
