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
        const string VrChatProcess = "VRChat", SteamVrProcess = "vrserver";
        readonly VrcFeatures vrchat;
        readonly Func<InstanceInfo> currentInstance;
        readonly Func<string> vrchatMode;
        readonly Func<int> steamVrSession;
        int active;
        DateTime nextStatus;
        internal volatile string Status = "";
        internal volatile bool VrChatRunning, SteamVrRunning;
        // Games tab: optional install folder (or .exe) for each game. When set, Launch starts that exe directly;
        // when Steam can't open a game, the status asks for it.
        internal volatile string VrChatPath = "", SteamVrPath = "";
        const string VrChatExe = "VRChat.exe";
        internal bool Busy { get { return Volatile.Read(ref active) != 0; } }
        internal const string RestartSteamVr = "games:steamvr:restart";
        internal const string StartVrChat = "games:vrchat:start", RestartVrChat = "games:vrchat:restart";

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
            SteamVrRunning = ProcessUtil.IsRunning(SteamVrProcess);
        }

        internal static bool IsGameRestart(string action)
        {
            return action == RestartSteamVr || action == RestartVrChat;
        }

        internal bool Request(string action)
        {
            if (action != StartVrChat && !IsGameRestart(action)) return false;
            if (Interlocked.CompareExchange(ref active, 1, 0) != 0) return true;
            Status = "Starting requested action…";
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    switch (action)
                    {
                        case RestartSteamVr: RestartRuntime(); break;
                        default: RunVrChat(action == RestartVrChat); break;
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

        void RunVrChat(bool restart)
        {
            string name = VrChatProcess;
            Process[] original = Process.GetProcessesByName(name);
            bool controlledVrChat = restart && original.Length > 0;
            if (controlledVrChat) vrchat.ManagedRestart = true;
            try
            {
                if (original.Length > 0 && !restart) { Status = name + " is already running."; return; }
                InstanceInfo instance = controlledVrChat ? currentInstance() : null;
                bool desktop = controlledVrChat && vrchatMode() == "Running · Desktop";
                if (original.Length > 0) CloseGame(original, name);
                LaunchVrChat(instance, desktop);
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
                const string ask = " Set the SteamVR install folder under Games so OSC Stats can open vrstartup.exe directly.";
                // An install folder set on the Games tab: close SteamVR and open its exe directly.
                string exe = ResolveSteamVr(SteamVrPath);
                if (exe == null && !string.IsNullOrWhiteSpace(SteamVrPath))
                    throw new InvalidOperationException("vrstartup.exe wasn't found in \"" + SteamVrPath.Trim() + "\"." + ask);
                bool direct = exe != null;
                if (direct)
                {
                    if (running) StopSteamVr();
                    StartSteamVr(exe);
                }
                else
                {
                    Status = running ? "Restarting SteamVR. Confirm any prompt from SteamVR." : "Starting SteamVR…";
                    try { LaunchUri(running ? SteamVrRestartUri : SteamVrUri); }
                    catch (Exception e)
                    {
                        // Steam / SteamVR's link handler is missing: fall back to the SteamVR install OpenVR knows about.
                        exe = DetectSteamVr();
                        if (exe == null) throw new InvalidOperationException("Couldn't open SteamVR (" + e.Message + ")." + ask);
                        if (running) StopSteamVr();
                        StartSteamVr(exe);
                        direct = true;
                    }
                }
                if (!WaitUntil(() => servers.All(HasExited), 45))
                    throw new InvalidOperationException("SteamVR did not finish closing. Check SteamVR for a restart prompt.");
                Status = "Waiting for SteamVR to connect…";
                Func<bool> connected = () =>
                {
                    int session = steamVrSession();
                    return session >= 0 && session != previousSession && ProcessUtil.IsRunning(SteamVrProcess);
                };
                if (!direct && !WaitUntil(connected, 25) && !ProcessUtil.IsRunning(SteamVrProcess))
                {
                    // SteamVR closed but didn't come back on its own: open it directly.
                    exe = DetectSteamVr();
                    if (exe == null) throw new InvalidOperationException("SteamVR closed but didn't start again." + ask);
                    StartSteamVr(exe);
                }
                if (!WaitUntil(connected, 75))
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
            LaunchGame(VrChatUri, VrChatProcess, VrChatPath, VrChatExe, "VRChat",
                instance == null ? null : "VRChat is running. The instance rejoin could not be requested.", desktop ? "--no-vr" : "");
        }

        static readonly string[] SteamVrProcesses = { "vrmonitor", "vrdashboard", "vrwebhelper", "vrcompositor", "vrserver", "vrstartup" };

        // The SteamVR folder (steamapps\common\SteamVR), its bin\win64 folder, or vrstartup.exe itself.
        internal static string ResolveSteamVr(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            path = path.Trim().Trim('"');
            try
            {
                foreach (string candidate in new[] { path, System.IO.Path.Combine(path, @"bin\win64\vrstartup.exe"), System.IO.Path.Combine(path, "vrstartup.exe") })
                    if (candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { }
            return null;
        }

        // The SteamVR install OpenVR has registered (%LOCALAPPDATA%\openvr\openvrpaths.vrpath).
        static string DetectSteamVr()
        {
            try
            {
                string file = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"openvr\openvrpaths.vrpath");
                if (!System.IO.File.Exists(file)) return null;
                var paths = new System.Web.Script.Serialization.JavaScriptSerializer()
                    .Deserialize<System.Collections.Generic.Dictionary<string, object>>(System.IO.File.ReadAllText(file));
                object runtimes;
                if (paths == null || !paths.TryGetValue("runtime", out runtimes) || !(runtimes is System.Collections.ArrayList)) return null;
                foreach (object runtime in (System.Collections.ArrayList)runtimes)
                {
                    string exe = ResolveSteamVr(Convert.ToString(runtime));
                    if (exe != null) return exe;
                }
            }
            catch (Exception e) { Engine.Log("Couldn't read the SteamVR install path: " + e.Message); }
            return null;
        }

        void StopSteamVr()
        {
            Status = "Closing SteamVR…";
            foreach (string name in SteamVrProcesses)
            {
                Process[] list = Process.GetProcessesByName(name);
                foreach (Process process in list)
                    try { if (!process.HasExited) process.Kill(); } catch (Exception) { }
                DisposeProcesses(list);
            }
            if (!WaitUntil(() => !ProcessUtil.IsRunning(SteamVrProcess) && !ProcessUtil.IsRunning("vrmonitor"), 20))
                throw new InvalidOperationException("SteamVR did not close. Close it from its window and try again.");
            Thread.Sleep(1500);   // let the headset driver release the device before starting again
        }

        void StartSteamVr(string exe)
        {
            Status = "Starting SteamVR from " + System.IO.Path.GetDirectoryName(exe) + "…";
            using (Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(exe) })) { }
        }

        // A folder (with the game's exe in it) or the exe itself; null when not set or not found.
        internal static string ResolveExe(string path, string exeName)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            path = path.Trim().Trim('"');
            try
            {
                if (System.IO.Directory.Exists(path)) path = System.IO.Path.Combine(path, exeName);
                return System.IO.File.Exists(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? path : null;
            }
            catch (ArgumentException) { return null; }
        }

        void LaunchGame(string uri, string process, string installPath, string exeName, string title, string success = null, string arguments = "")
        {
            if (ProcessUtil.IsRunning(process)) { Status = title + " is already running."; return; }
            string exe = ResolveExe(installPath, exeName);
            if (exe != null)
            {
                Status = "Launching " + title + " from " + System.IO.Path.GetDirectoryName(exe) + "…";
                using (Process.Start(new ProcessStartInfo(exe, arguments ?? "")
                    { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(exe) })) { }
                WaitForGame(process, success ?? title + " is running.");
                return;
            }
            string ask = " Set its install folder under Games so OSC Stats can open " + exeName + " directly.";
            if (!string.IsNullOrWhiteSpace(installPath))
                throw new InvalidOperationException(exeName + " wasn't found in \"" + installPath.Trim() + "\"." + ask);
            Status = "Launching " + title + " through Steam…";
            try { LaunchUri(uri); }
            catch (Exception e) { throw new InvalidOperationException("Couldn't open " + title + " through Steam (" + e.Message + ")." + ask); }
            if (!WaitUntil(() => ProcessUtil.IsRunning(process), 60))
                throw new InvalidOperationException(title + " didn't start through Steam." + ask);
            Status = success ?? title + " is running.";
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
            using (RegistryKey handler = Registry.ClassesRoot.OpenSubKey(protocol + @"\shell\open\command"))
                if (handler == null) throw new InvalidOperationException(protocol == "vrmonitor"
                    ? "Windows could not find SteamVR’s restart handler. Start SteamVR from Steam first."
                    : "Windows could not find Steam’s launch handler.");
            using (Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })) { }
        }
    }
}
