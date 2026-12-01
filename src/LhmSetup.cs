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
            string cfg = Path.Combine(Path.GetDirectoryName(exe), "LibreHardwareMonitor.config");
            XmlDocument doc = new XmlDocument();
            try { if (File.Exists(cfg)) doc.Load(cfg); } catch { doc = new XmlDocument(); }
            if (doc.DocumentElement == null) doc.LoadXml("<?xml version=\"1.0\" encoding=\"utf-8\"?><configuration><appSettings /></configuration>");
            XmlNode app = doc.SelectSingleNode("/configuration/appSettings");
            if (app == null) { app = doc.CreateElement("appSettings"); doc.DocumentElement.AppendChild(app); }
            Set(doc, app, "runWebServerMenuItem", "true");
            Set(doc, app, "listenerPort", port.ToString());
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

        // LHM always asks for admin (UAC prompt).
        public static bool Start(string exe)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe);
                psi.UseShellExecute = true; psi.WorkingDirectory = Path.GetDirectoryName(exe);
                Process.Start(psi);
                return true;
            }
            catch (Exception e) { Engine.Log("LibreHardwareMonitor didn't start: " + e.Message); return false; }
        }
    }
}
