// OSC Stats entry point (C# 5).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// The app version. Bump it for every GitHub release (the release tag is "v" + this, e.g. v1.0.0).
[assembly: System.Reflection.AssemblyVersion("1.3.9.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.3.9.0")]
[assembly: System.Reflection.AssemblyTitle("OSC Stats")]
[assembly: System.Reflection.AssemblyProduct("OSC Stats")]

namespace OscStats
{
    public static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);

        // Z:\foo -> \\server\share\foo (elevated programs can't see mapped drive letters)
        public static string UncPath(string path)
        {
            try
            {
                if (path.Length > 2 && path[1] == ':')
                {
                    StringBuilder sb = new StringBuilder(512); int len = sb.Capacity;
                    if (WNetGetConnection(path.Substring(0, 2), sb, ref len) == 0) return sb.ToString().TrimEnd('\\') + path.Substring(2);
                }
            }
            catch { }
            return path;
        }

        // openvr_api.dll, actions.json and oscstats.vrmanifest are built into the exe; write any that are
        // missing next to it, so copying just OscStats.exe somewhere still works.
        internal static readonly string[] SteamVrFiles = { "openvr_api.dll", "actions.json", "oscstats.vrmanifest",
                @"bindings\oculus_touch.json", @"bindings\knuckles.json", @"bindings\vive_controller.json",
                @"bindings\holographic_controller.json", @"bindings\hpmotioncontroller.json", @"bindings\vd_hand_controller.json",
                @"bindings\pico_controller.json", @"bindings\frame_controller.json" };

        static void EnsureFiles(string baseDir)
        {
            System.Reflection.Assembly asm = typeof(Program).Assembly;
            foreach (string n in SteamVrFiles)
            {
                string path = Path.Combine(baseDir, n);
                try
                {
                    // Keep the user's existing action manifest and controller bindings.
                    if (File.Exists(path)) continue;
                    using (Stream s = asm.GetManifestResourceStream("OscStats." + n.Replace('\\', '.')))
                    {
                        if (s == null) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        using (FileStream file = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) s.CopyTo(file);
                    }
                    Engine.Log("Restored missing " + n + ".");
                }
                catch (Exception e) { Engine.Log("Couldn't write " + n + " (" + e.Message + "). SteamVR features may not work."); }
            }
        }

        static bool SameBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        internal static bool EnsureSteamVrManifestAdditions(string actionsPath)
        {
            var json = new JavaScriptSerializer();
            string contents = File.ReadAllText(actionsPath);
            var manifest = json.Deserialize<Dictionary<string, object>>(contents);
            object raw;
            if (manifest == null || !manifest.TryGetValue("default_bindings", out raw) || !(raw is ArrayList)) return false;
            var bindings = (ArrayList)raw;
            bool changed = false;
            foreach (string type in new[] { "pico_controller", "frame_controller" })
            {
                string relativePath = "bindings/" + type + ".json";
                if (!File.Exists(Path.Combine(Path.GetDirectoryName(actionsPath), relativePath))) continue;
                bool found = false;
                foreach (object entry in bindings)
                {
                    var binding = entry as Dictionary<string, object>;
                    object controller;
                    if (binding != null && binding.TryGetValue("controller_type", out controller) && type.Equals(controller))
                    { found = true; break; }
                }
                if (found) continue;
                bindings.Add(new Dictionary<string, object> { { "controller_type", type }, { "binding_url", relativePath } });
                changed = true;
            }
            object definitions;
            if (manifest.TryGetValue("actions", out definitions) && definitions is ArrayList)
            {
                var entries = (ArrayList)definitions;
                var additions = new Dictionary<string, string>
                {
                    { "/actions/oscstats/in/InstancePlayers", "VRChat: open the instance player list" },
                    { "/actions/oscstats/in/OpenDesktop", "Open Desktop" },
                    { "/actions/oscstats/in/OpenMenu", "Open / close the OSC Stats menu" }
                };
                foreach (var addition in additions)
                {
                    bool exists = false;
                    foreach (object entry in entries)
                    {
                        var action = entry as Dictionary<string, object>;
                        object name;
                        if (action != null && action.TryGetValue("name", out name) && string.Equals(Convert.ToString(name), addition.Key, StringComparison.OrdinalIgnoreCase))
                        { exists = true; break; }
                    }
                    if (exists) continue;
                    entries.Add(new Dictionary<string, object> { { "name", addition.Key }, { "type", "boolean" }, { "requirement", "optional" } });
                    object localizations;
                    if (manifest.TryGetValue("localization", out localizations) && localizations is ArrayList)
                        foreach (object entry in (ArrayList)localizations)
                        {
                            var language = entry as Dictionary<string, object>;
                            object tag;
                            if (language != null && !language.ContainsKey(addition.Key) && language.TryGetValue("language_tag", out tag) && "en_US".Equals(tag))
                                language[addition.Key] = addition.Value;
                        }
                    changed = true;
                }
            }
            if (!changed) return false;
            string temporary = actionsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, json.Serialize(manifest), new UTF8Encoding(false));
                if (!string.Equals(contents, File.ReadAllText(actionsPath), StringComparison.Ordinal)) return false;
                File.Replace(temporary, actionsPath, null);
                return true;
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        static bool RestartElevated(bool enabled, string[] args)
        {
            if (!enabled || Array.IndexOf(args, "--desktop-admin") >= 0) return false;
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return false;
            string options = "--wait --desktop-admin" + (Array.IndexOf(args, "--vr") >= 0 ? " --vr" : "");
            try
            {
                using (Process child = Process.Start(new ProcessStartInfo(Application.ExecutablePath, options)
                    { UseShellExecute = true, Verb = "runas" }))
                    return child != null;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Engine.Log("Desktop administrator launch did not start: " + ex.Message);
                return false;
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--maintenance") return AppMaintenance.Run(args);
            if (args.Length > 0 && args[0] == "--install-setup") return AppMaintenance.RunSetup(args);
            bool wait = Array.IndexOf(args, "--wait") >= 0;
            bool created;
            Mutex mutex = new Mutex(true, "OscStats_SingleInstance", out created);
            if (!created)
            {
                bool got = false;
                try { got = mutex.WaitOne(wait ? 8000 : 0); } catch (AbandonedMutexException) { got = true; }
                if (!got && Array.IndexOf(args, "--vr") >= 0) return 0; // SteamVR started it while it's already running
                if (!got)
                {
                    MessageBox.Show("OSC Stats is already running. Look for it in the system tray.", "OSC Stats",
                                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }
            }

            try { SetProcessDPIAware(); } catch { }
            try { SetCurrentProcessExplicitAppUserModelID("OSCStats.Desktop"); } catch { }
            // a bug in one control shouldn't close the whole app (and pull your playspace / calibration with it)
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => { try { Engine.Log("Window error (kept running): " + e.Exception.GetType().Name + ": " + e.Exception.Message); } catch { } };
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (System.Drawing.Graphics g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) Theme.Scale = g.DpiX / 96f;

            string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OSCStats", "logs");
            UiLog log = new UiLog(logDir);
            Console.SetOut(log);
            string build = typeof(Program).Module.ModuleVersionId.ToString("N").Substring(0, 12);
            Engine.Log("OSC Stats " + Updater.CurrentText + " (build " + build + ", " + (Environment.Is64BitProcess ? "x64" : "x86") + ").");
            Engine.Log("Executable: " + Application.ExecutablePath);
            if (!string.IsNullOrEmpty(log.FileError)) Engine.Log("Could not open " + Path.Combine(logDir, "log.txt") + ": " + log.FileError);
            else Engine.Log("Logging to " + Path.Combine(logDir, "log.txt") + ".");
            DebugLog.Init(logDir, "OSC Stats " + Updater.CurrentText + " (build " + build + ") started " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

            PopupMedia.EnableModernTls();   // every web request in the app (APIs, previews) gets TLS 1.2 / 1.3
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            EnsureFiles(baseDir);
            try { EnsureSteamVrManifestAdditions(Path.Combine(baseDir, "actions.json")); }
            catch (Exception e) { Engine.Log("Could not update the SteamVR action manifest: " + e.Message); }
            string cfgPath = Path.Combine(baseDir, "config.json");
            ConfigStore store;
            try { store = new ConfigStore(cfgPath); }
            catch (Exception e)
            {
                Engine.Log("Could not open config.json: " + e.Message);
                MessageBox.Show("OSC Stats could not open its settings.\n\n" + e.Message, "OSC Stats", MessageBoxButtons.OK, MessageBoxIcon.Error);
                log.Dispose();
                return 1;
            }
            if (VrDesktop.Available && RestartElevated(store.GetBool("ui.desktopAdmin", false), args))
            {
                log.Dispose();
                mutex.ReleaseMutex();
                mutex.Dispose();
                return 0;
            }
            try { store.Save(); } catch (Exception e) { Engine.Log("Could not write config.json: " + e.Message); }
            // your colors (Options → Colors)
            Theme.Apply(store);

            Engine engine = new Engine(baseDir);
            engine.Start();
            Application.Run(new MainForm(engine, store, log));
            log.Dispose();
            GC.KeepAlive(mutex);
            return 0;
        }
    }
}
