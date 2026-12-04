using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Valve.VR;

namespace OscStats
{
    internal sealed class VrcSleepMonitor
    {
        internal static readonly string[] StatusNames = { "Blue · Join Me", "Green · Online", "Orange · Ask Me", "Red · Do Not Disturb" };
        internal static readonly string[] StatusKeys = { "join me", "active", "ask me", "busy" };
        internal static int StatusIndex(string value)
        {
            int i = Array.IndexOf(StatusKeys, value);
            return i < 0 ? 2 : i;
        }

        HmdMatrix34_t anchor;
        DateTime lastMotion, wakeStart;
        bool hasAnchor;
        internal bool Prompt { get; private set; }
        internal bool Sleeping { get; private set; }

        internal void Tick(DateTime now, bool enabled, bool tracked, HmdMatrix34_t pose, int idleMinutes, int wakeSeconds)
        {
            if (!enabled)
            {
                Prompt = Sleeping = hasAnchor = false;
                wakeStart = DateTime.MinValue;
                return;
            }
            if (!tracked)
            {
                Prompt = hasAnchor = false;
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
                if (Sleeping && (wakeStart == DateTime.MinValue || (now - lastMotion).TotalSeconds > 3)) wakeStart = now;
                lastMotion = now;
                if (Sleeping && (now - wakeStart).TotalSeconds >= wakeSeconds)
                {
                    Sleeping = false;
                    wakeStart = DateTime.MinValue;
                }
            }
            if (!Sleeping && (now - lastMotion).TotalMinutes >= idleMinutes) Prompt = true;
        }

        internal void Answer(bool yes, DateTime now)
        {
            if (!Prompt) return;
            Prompt = false;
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

    internal static class VrcSafety
    {
        const string RegistryPath = @"Software\VRChat\VRChat";
        static readonly Regex Key = new Regex(@"\A(?:CustomTrustLevel_[A-Za-z0-9_]+|VRC_SAFETY_LEVEL)_h[0-9]+\z", RegexOptions.CultureInvariant);

        internal static Dictionary<string, object> Read()
        {
            var values = new Dictionary<string, object>();
            using (var key = Registry.CurrentUser.OpenSubKey(RegistryPath))
                if (key != null)
                    foreach (string name in key.GetValueNames())
                        if (Key.IsMatch(name) && key.GetValueKind(name) == RegistryValueKind.DWord)
                            values[name] = key.GetValue(name);
            return values;
        }

        internal static void Apply(Dictionary<string, object> profile)
        {
            if (VrcFeatures.VrchatRunning()) throw new InvalidOperationException("Close VRChat before applying safety settings.");
            using (var key = Registry.CurrentUser.OpenSubKey(RegistryPath, true))
            {
                if (key == null) throw new InvalidOperationException("VRChat safety settings are unavailable.");
                var previous = new Dictionary<string, int>();
                foreach (var setting in profile)
                    if (Key.IsMatch(setting.Key) && setting.Value is int && key.GetValue(setting.Key) is int)
                        previous.Add(setting.Key, (int)key.GetValue(setting.Key));
                if (previous.Count == 0) throw new InvalidOperationException("This preset has no matching VRChat safety settings.");
                if (VrcFeatures.VrchatRunning()) throw new InvalidOperationException("Close VRChat before applying safety settings.");
                try
                {
                    foreach (string name in previous.Keys) key.SetValue(name, (int)profile[name], RegistryValueKind.DWord);
                }
                catch
                {
                    foreach (var setting in previous) key.SetValue(setting.Key, setting.Value, RegistryValueKind.DWord);
                    throw;
                }
            }
        }
    }
}
