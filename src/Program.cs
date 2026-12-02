// OSC Stats entry point (C# 5).
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// The app version. Bump it for every GitHub release (the release tag is "v" + this, e.g. v1.0.0).
[assembly: System.Reflection.AssemblyVersion("1.3.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.3.0.0")]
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
        static void EnsureFiles(string baseDir)
        {
            string[] names = { "openvr_api.dll", "actions.json", "oscstats.vrmanifest",
                @"bindings\oculus_touch.json", @"bindings\knuckles.json", @"bindings\vive_controller.json",
                @"bindings\holographic_controller.json", @"bindings\hpmotioncontroller.json", @"bindings\vd_hand_controller.json" };
            System.Reflection.Assembly asm = typeof(Program).Assembly;
            foreach (string n in names)
            {
                string path = Path.Combine(baseDir, n);
                try
                {
                    byte[] embedded;
                    using (Stream s = asm.GetManifestResourceStream("OscStats." + n.Replace('\\', '.')))
                    {
                        if (s == null) continue;
                        using (MemoryStream ms = new MemoryStream()) { s.CopyTo(ms); embedded = ms.ToArray(); }
                    }
                    bool exists = File.Exists(path);
                    // the DLL is only restored when missing; the SteamVR action/app files are also refreshed
                    // when an update changed them (they hold no user settings)
                    // Default binding files contain no user settings; SteamVR stores custom bindings elsewhere.
                    // Refreshing them lets an app update add new input actions for existing installations.
                    if (exists && (n.EndsWith(".dll") || SameBytes(File.ReadAllBytes(path), embedded))) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path, embedded);
                    Engine.Log((exists ? "Updated " : "Restored missing ") + n + ".");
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

        [STAThread]
        public static int Main(string[] args)
        {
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
            if (!string.IsNullOrEmpty(log.FileError)) Engine.Log("Could not open " + Path.Combine(logDir, "log.txt") + ": " + log.FileError);
            else Engine.Log("Logging to " + Path.Combine(logDir, "log.txt") + ".");

            PopupMedia.EnableModernTls();   // every web request in the app (APIs, previews) gets TLS 1.2 / 1.3
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            EnsureFiles(baseDir);
            string cfgPath = Path.Combine(baseDir, "config.json");
            ConfigStore store = new ConfigStore(cfgPath);
            try { store.Save(); } catch (Exception e) { Engine.Log("Could not write config.json: " + e.Message); }
            // your colors (Options → Colors)
            Theme.Apply(store.GetStr("ui.colors.accent", Theme.DefAccent), store.GetStr("ui.colors.background", Theme.DefBg),
                        store.GetStr("ui.colors.panels", Theme.DefCard), store.GetStr("ui.colors.text", Theme.DefText));

            Engine engine = new Engine(baseDir);
            engine.Start();
            Application.Run(new MainForm(engine, store, log));
            log.Dispose();
            GC.KeepAlive(mutex);
            return 0;
        }
    }
}
