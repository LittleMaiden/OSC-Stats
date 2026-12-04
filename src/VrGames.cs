using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Microsoft.Win32;

namespace OscStats
{
    internal sealed class VrGames
    {
        internal const string SteamVrRestartUri = "vrmonitor://restartsystem";
        const string SteamVrUri = "steam://rungameid/250820";
        const string VrChatUri = "steam://rungameid/438100";
        const string BeatSaberUri = "steam://rungameid/620980";
        const string VrChatProcess = "VRChat", BeatSaberProcess = "Beat Saber", SteamVrProcess = "vrserver";
        readonly VrcFeatures vrchat;
        readonly Func<InstanceInfo> currentInstance;
        readonly Func<string> vrchatMode;
        readonly Func<int> steamVrSession;
        int active;
        DateTime nextStatus;
        internal volatile string Status = "";
        internal volatile bool VrChatRunning, BeatSaberRunning, SteamVrRunning;
        internal bool Busy { get { return Volatile.Read(ref active) != 0; } }
        internal const string RestartSteamVr = "games:steamvr:restart";
        internal const string StartVrChat = "games:vrchat:start", RestartVrChat = "games:vrchat:restart";
        internal const string StartBeatSaber = "games:beatsaber:start", RestartBeatSaber = "games:beatsaber:restart";

        internal VrGames(VrcFeatures vrchat, Func<InstanceInfo> currentInstance, Func<string> vrchatMode, Func<int> steamVrSession)
        {
            this.vrchat = vrchat;
            this.currentInstance = currentInstance;
            this.vrchatMode = vrchatMode;
            this.steamVrSession = steamVrSession;
        }

        internal void Poll()
        {
            var now = DateTime.UtcNow;
            if (now < nextStatus) return;
            nextStatus = now.AddSeconds(1);
            VrChatRunning = ProcessUtil.IsRunning(VrChatProcess);
            BeatSaberRunning = ProcessUtil.IsRunning(BeatSaberProcess);
            SteamVrRunning = ProcessUtil.IsRunning(SteamVrProcess);
        }

        internal static bool IsGameRestart(string action)
        {
            return action == RestartSteamVr || action == RestartVrChat || action == RestartBeatSaber;
        }

        internal bool Request(string action)
        {
            if (action != StartVrChat && action != StartBeatSaber && !IsGameRestart(action)) return false;
            if (Interlocked.CompareExchange(ref active, 1, 0) != 0) return true;
            Status = "Starting requested action…";
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    switch (action)
                    {
                        case RestartSteamVr: RestartRuntime(); break;
                        case StartVrChat: case RestartVrChat: RunGame(true, action == RestartVrChat); break;
                        default: RunGame(false, action == RestartBeatSaber); break;
                    }
                }
                catch (Exception e) { Status = e.Message; }
                finally
                {
                    Engine.Log("Games: " + Status);
                    Volatile.Write(ref active, 0);
                }
            });
            return true;
        }

        void RunGame(bool isVrChat, bool restart)
        {
            string name = isVrChat ? VrChatProcess : BeatSaberProcess;
            Process[] original = Process.GetProcessesByName(name);
            bool controlledVrChat = isVrChat && restart && original.Length > 0;
            if (controlledVrChat) vrchat.ManagedRestart = true;
            try
            {
                if (original.Length > 0 && !restart) { Status = name + " is already running."; return; }
                InstanceInfo instance = controlledVrChat ? currentInstance() : null;
                bool desktop = controlledVrChat && vrchatMode() == "Running · Desktop";
                if (original.Length > 0) CloseGame(original, name);
                if (isVrChat) LaunchVrChat(instance, desktop);
                else LaunchGame(BeatSaberUri, BeatSaberProcess);
            }
            finally
            {
                if (controlledVrChat) vrchat.ManagedRestart = false;
                DisposeProcesses(original);
            }
        }

        void RestartRuntime()
        {
            Process[] servers = Process.GetProcessesByName(SteamVrProcess);
            Process[] originalVrChat = Process.GetProcessesByName(VrChatProcess);
            bool restore = originalVrChat.Length > 0;
            var instance = restore ? currentInstance() : null;
            bool desktop = restore && vrchatMode() == "Running · Desktop";
            if (restore) vrchat.ManagedRestart = true;
            try
            {
                bool running = servers.Any(p => !HasExited(p));
                int previousSession = steamVrSession();
                Status = running ? "Restarting SteamVR. Confirm any prompt from SteamVR." : "Starting SteamVR…";
                LaunchUri(running ? SteamVrRestartUri : SteamVrUri);
                if (!WaitUntil(() => servers.All(HasExited), 45))
                    throw new InvalidOperationException("SteamVR did not finish closing. Check SteamVR for a restart prompt.");
                Status = "Waiting for SteamVR to connect…";
                if (!WaitUntil(() =>
                {
                    int session = steamVrSession();
                    return session >= 0 && session != previousSession && ProcessUtil.IsRunning(SteamVrProcess);
                }, 75))
                    throw new InvalidOperationException("SteamVR did not reconnect. Check the headset and SteamVR status.");
                if (!restore) { Status = "SteamVR is running."; return; }

                if (originalVrChat.Any(p => !HasExited(p))) CloseGame(originalVrChat, VrChatProcess);
                LaunchVrChat(instance, desktop);
            }
            finally
            {
                if (restore) vrchat.ManagedRestart = false;
                DisposeProcesses(servers);
                DisposeProcesses(originalVrChat);
            }
        }

        void LaunchVrChat(InstanceInfo instance, bool desktop)
        {
            if (ProcessUtil.IsRunning(VrChatProcess)) { Status = "VRChat is already running."; return; }
            if (instance != null && !string.IsNullOrEmpty(instance.Location) &&
                vrchat.TryLaunchInstance(instance.Location, desktop, "games"))
            {
                string destination = string.IsNullOrEmpty(instance.WorldName) ? "your previous instance" : instance.WorldName;
                Status = "Opening VRChat and requesting a rejoin to " + destination + "…";
                WaitForGame(VrChatProcess, "VRChat is running. Rejoin requested for " + destination + ".");
                return;
            }
            LaunchGame(VrChatUri, VrChatProcess, instance == null ? null : "VRChat is running. The instance rejoin could not be requested.");
        }

        void LaunchGame(string uri, string process, string success = null)
        {
            if (ProcessUtil.IsRunning(process)) { Status = process + " is already running."; return; }
            Status = "Launching " + process + " through Steam…";
            LaunchUri(uri);
            WaitForGame(process, success ?? process + " is running.");
        }

        void WaitForGame(string process, string success)
        {
            if (!WaitUntil(() => ProcessUtil.IsRunning(process), 60))
                throw new InvalidOperationException(process + " did not start. Check Steam for a launch prompt or update.");
            Status = success;
        }

        void CloseGame(Process[] original, string name)
        {
            Status = "Closing " + name + "…";
            foreach (Process process in original)
                if (!HasExited(process))
                {
                    try { process.CloseMainWindow(); }
                    catch (InvalidOperationException) { if (!HasExited(process)) throw; }
                }
            if (!WaitUntil(() => original.All(HasExited), 20))
                throw new InvalidOperationException(name + " did not close. Exit it in-game and try again.");
        }

        static bool HasExited(Process process)
        {
            try { return process.HasExited; }
            catch (InvalidOperationException) { return true; }
        }

        static void DisposeProcesses(Process[] processes)
        {
            foreach (Process process in processes) process.Dispose();
        }

        static bool WaitUntil(Func<bool> ready, int seconds)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.Elapsed.TotalSeconds < seconds) Thread.Sleep(200);
            return ready();
        }

        static void LaunchUri(string uri)
        {
            string protocol = uri.StartsWith("vrmonitor:", StringComparison.Ordinal) ? "vrmonitor" : "steam";
            using (RegistryKey handler = Registry.ClassesRoot.OpenSubKey(protocol + @"shellopencommand"))
                if (handler == null) throw new InvalidOperationException(protocol == "vrmonitor"
                    ? "Windows could not find SteamVR’s restart handler. Start SteamVR from Steam first."
                    : "Windows could not find Steam’s launch handler.");
            using (Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })) { }
        }
    }
}
