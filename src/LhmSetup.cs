// Finds, installs (winget), configures and starts LibreHardwareMonitor (C# 5).
using System;
using System.Diagnostics;
using System.IO;
using System.Xml;

namespace OscStats
{
    public static class LhmSetup
    {
        public const string WingetId = "LibreHardwareMonitor.LibreHardwareMonitor";
        public const string ReleasesUrl = "https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases";

        public static bool IsRunning()
        {
            Process[] ps = Process.GetProcessesByName("LibreHardwareMonitor");
            bool r = ps.Length > 0;
            foreach (Process p in ps) p.Dispose();
            return r;
        }

        public static bool IsReachable(string url)
        {
            try
            {
                System.Net.HttpWebRequest req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
                req.Timeout = 1500; req.Method = "GET";
                using (System.Net.WebResponse resp = req.GetResponse()) return true;
            }
            catch { return false; }
        }

        // Looks in the winget package folder, Program Files and next to OSC Stats.
        public static string FindExe(string baseDir)
        {
            try
            {
                string pk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WinGet\Packages");
                if (Directory.Exists(pk))
                    foreach (string d in Directory.GetDirectories(pk, "LibreHardwareMonitor.LibreHardwareMonitor*"))
                        foreach (string f in Directory.GetFiles(d, "LibreHardwareMonitor.exe", SearchOption.AllDirectories)) return f;
            }
            catch { }
            string[] guesses = {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"LibreHardwareMonitor\LibreHardwareMonitor.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"LibreHardwareMonitor\LibreHardwareMonitor.exe"),
                Path.Combine(baseDir, @"LibreHardwareMonitor\LibreHardwareMonitor.exe"),
            };
            foreach (string g in guesses) if (File.Exists(g)) return g;
            return null;
        }

        public static bool HasWinget()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("winget", "--version");
                psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true;
                using (Process p = Process.Start(psi)) { p.WaitForExit(10000); return p.ExitCode == 0; }
            }
            catch { return false; }
        }

        // Runs winget (blocking; call from a background thread). Output goes to the log.
        public static bool Install()
        {
            ProcessStartInfo psi = new ProcessStartInfo("winget",
                "install --id " + WingetId + " -e --accept-source-agreements --accept-package-agreements --disable-interactivity");
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            using (Process p = new Process())
            {
                p.StartInfo = psi;
                DataReceivedEventHandler h = delegate (object s, DataReceivedEventArgs e)
                {
                    string l = e.Data == null ? "" : e.Data.Trim();
                    // skip winget's spinner / progress bar noise
                    if (l.Length > 2 && l.IndexOfAny(new char[] { '█', '▒' }) < 0 && l != "-" && l != "\\" && l != "|" && l != "/")
                        Engine.Log("winget: " + l);
                };
                p.OutputDataReceived += h; p.ErrorDataReceived += h;
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                p.WaitForExit();
                // 0 = installed; -1978335189 (0x8A15002B) = already installed / no upgrade
                return p.ExitCode == 0 || p.ExitCode == -1978335189;
            }
        }

        // Turns on LHM's Remote Web Server (on the port from our URL) and tray behavior.
        public static void Configure(string exe, string url)
        {
            int port = 8085;
            try { port = new Uri(url).Port; } catch { }
            string cfg = Path.ChangeExtension(exe, ".config");
            XmlDocument doc = new XmlDocument();
            if (File.Exists(cfg)) doc.Load(cfg);
            else doc.LoadXml("<?xml version=\"1.0\" encoding=\"utf-8\"?><configuration><appSettings /></configuration>");
            if (doc.DocumentElement.Name != "configuration") throw new InvalidDataException("Unexpected LibreHardwareMonitor configuration format.");
            XmlNode app = doc.SelectSingleNode("/configuration/appSettings");
            if (app == null) { app = doc.CreateElement("appSettings"); doc.DocumentElement.AppendChild(app); }
            XmlElement webServer = app.SelectSingleNode("add[@key='runWebServerMenuItem']") as XmlElement;
            if (webServer == null || webServer.GetAttribute("value") != "true") Set(doc, app, "listenerIp", "127.0.0.1");
            Set(doc, app, "runWebServerMenuItem", "true");
            Set(doc, app, "listenerPort", port.ToString());
            Set(doc, app, "startMinMenuItem", "true");
            Set(doc, app, "minTrayMenuItem", "true");
            Set(doc, app, "minCloseMenuItem", "true");
            doc.Save(cfg);
        }

        static void Set(XmlDocument doc, XmlNode app, string key, string value)
        {
            XmlElement e = app.SelectSingleNode("add[@key='" + key + "']") as XmlElement;
            if (e == null) { e = doc.CreateElement("add"); e.SetAttribute("key", key); app.AppendChild(e); }
            e.SetAttribute("value", value);
        }

        public static void StartAtLaunch(string baseDir, string url)
        {
            Uri address;
            if (!Uri.TryCreate(url, UriKind.Absolute, out address)) { Engine.Log("LibreHardwareMonitor: startup skipped because the sensor URL is invalid."); return; }
            if (!address.IsLoopback) { Engine.Log("LibreHardwareMonitor: using a remote sensor URL; local startup skipped."); return; }
            if (IsRunning()) { Engine.Log("LibreHardwareMonitor: already running."); return; }
            if (IsReachable(url)) { Engine.Log("LibreHardwareMonitor: local sensor endpoint is already responding."); return; }
            string exe = FindExe(baseDir);
            if (exe == null) { Engine.Log("LibreHardwareMonitor: no local installation found for tray startup."); return; }
            try
            {
                Configure(exe, url);
                if (!IsRunning() && Start(exe, true)) Engine.Log("LibreHardwareMonitor: tray launch requested.");
            }
            catch (Exception e) { Engine.Log("Couldn't start LibreHardwareMonitor in the tray: " + e.Message); }
        }

        public static bool Start(string exe, bool silent = false)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe);
                psi.UseShellExecute = !silent; psi.WorkingDirectory = Path.GetDirectoryName(exe);
                psi.WindowStyle = ProcessWindowStyle.Minimized; psi.CreateNoWindow = silent;
                using (Process process = Process.Start(psi)) { }
                return true;
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                if (silent && e.NativeErrorCode == 740)
                {
                    if (StartExistingTask(exe)) return true;
                    Engine.Log("LibreHardwareMonitor needs administrator access. Enable Run On Windows Startup in LibreHardwareMonitor or use Options to start it.");
                }
                else Engine.Log("LibreHardwareMonitor didn't start: " + e.Message);
                return false;
            }
            catch (Exception e) { Engine.Log("LibreHardwareMonitor didn't start: " + e.Message); return false; }
        }

        // The monitor registers this elevated task when its own Run On Windows Startup option is enabled.
        static bool StartExistingTask(string exe)
        {
            const string task = @" /TN \LibreHardwareMonitor";
            string scheduler = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
            try
            {
                var query = new ProcessStartInfo(scheduler, "/Query /XML" + task) {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
                };
                using (Process p = Process.Start(query))
                {
                    var output = p.StandardOutput.ReadToEndAsync();
                    var errors = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(5000) || p.ExitCode != 0 || !System.Threading.Tasks.Task.WaitAll(new[] { output, errors }, 1000)) return false;
                    var doc = new XmlDocument { XmlResolver = null };
                    doc.LoadXml(output.Result);
                    var ns = new XmlNamespaceManager(doc.NameTable);
                    ns.AddNamespace("task", "http://schemas.microsoft.com/windows/2004/02/mit/task");
                    XmlNodeList actions = doc.SelectNodes("/task:Task/task:Actions/*", ns);
                    if (actions.Count != 1) return false;
                    XmlNode command = actions[0].SelectSingleNode("task:Command", ns);
                    XmlNode arguments = actions[0].SelectSingleNode("task:Arguments", ns);
                    if (command == null || (arguments != null && !string.IsNullOrWhiteSpace(arguments.InnerText)) ||
                        !string.Equals(command.InnerText.Trim('"'), exe, StringComparison.OrdinalIgnoreCase)) return false;
                }
                if (IsRunning()) return true;
                var run = new ProcessStartInfo(scheduler, "/Run" + task) { UseShellExecute = false, CreateNoWindow = true };
                using (Process p = Process.Start(run)) return p.WaitForExit(5000) && p.ExitCode == 0;
            }
            catch (Exception e) { Engine.Log("Couldn't run the LibreHardwareMonitor startup task: " + e.Message); return false; }
        }
    }
}
