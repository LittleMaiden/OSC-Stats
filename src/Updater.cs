// Update check against the GitHub Releases of the OSC Stats repo. Nothing is downloaded or changed unless the
// person chooses "Update". The update: download the release zip, unpack it, then a small helper script waits for
// OSC Stats to close, copies the new files over (config.json is never touched) and starts it again. (C# 5)
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace OscStats
{
    public class UpdateInfo
    {
        public string Tag;          // "v1.1.0"
        public Version Version;
        public string Notes;        // release text
        public string ZipUrl;       // the release's .zip asset
        public string PageUrl;      // release page on GitHub
    }

    public static class Updater
    {
        public const string Repo = "LittleMaiden/OSC-Stats";
        public static Version Current { get { return typeof(Updater).Assembly.GetName().Version; } }
        public static string CurrentText { get { Version v = Current; return v.Major + "." + v.Minor + "." + v.Build; } }

        // The latest release, if it's newer than this copy; null if not (or if GitHub can't be reached).
        // error = why the check failed, or null.
        public static UpdateInfo Check(out string error)
        {
            error = null;
            try
            {
                PopupMedia.EnableModernTls();
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + Repo + "/releases/latest");
                req.UserAgent = "OSC-Stats-Updater"; req.Accept = "application/vnd.github+json"; req.Timeout = 10000; req.ReadWriteTimeout = 10000;
                string json;
                try
                {
                    using (WebResponse resp = req.GetResponse()) using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) json = sr.ReadToEnd();
                }
                catch (WebException we)
                {
                    HttpWebResponse r = we.Response as HttpWebResponse;
                    if (r != null && r.StatusCode == HttpStatusCode.NotFound) { error = "no releases yet"; return null; }
                    throw;
                }
                Dictionary<string, object> d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                UpdateInfo u = new UpdateInfo();
                u.Tag = Convert.ToString(d["tag_name"]);
                u.Notes = d.ContainsKey("body") && d["body"] != null ? Convert.ToString(d["body"]) : "";
                u.PageUrl = d.ContainsKey("html_url") ? Convert.ToString(d["html_url"]) : "https://github.com/" + Repo + "/releases";
                Match m = Regex.Match(u.Tag, @"(\d+)\.(\d+)(?:\.(\d+))?");
                if (!m.Success) { error = "the latest release (" + u.Tag + ") has no version number"; return null; }
                u.Version = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
                if (d.ContainsKey("assets") && d["assets"] is ArrayList)
                    foreach (object o in (ArrayList)d["assets"])
                    {
                        Dictionary<string, object> a = o as Dictionary<string, object>;
                        if (a == null) continue;
                        string name = Convert.ToString(a["name"]), url = Convert.ToString(a["browser_download_url"]);
                        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && url.StartsWith("https://github.com/" + Repo + "/releases/download/", StringComparison.OrdinalIgnoreCase))
                        { u.ZipUrl = url; break; }
                    }
                Version cur = new Version(Current.Major, Current.Minor, Current.Build);
                if (u.Version <= cur) return null;
                if (u.ZipUrl == null) { error = "release " + u.Tag + " has no .zip to install"; return null; }
                return u;
            }
            catch (Exception e) { error = "couldn't reach GitHub (" + e.Message + ")"; return null; }
        }

        // Downloads and unpacks the update, then starts the helper that swaps the files once OSC Stats has closed.
        // Returns null when ready (the caller then quits the app), or what went wrong.
        public static string Prepare(UpdateInfo u, string appDir, Action<string> progress)
        {
            try
            {
                string work = Path.Combine(Path.GetTempPath(), "OSC Stats update");
                try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch { }
                Directory.CreateDirectory(work);
                string zip = Path.Combine(work, "update.zip");
                progress("Downloading " + u.Tag + "…");
                PopupMedia.EnableModernTls();
                WebRequest req = WebRequest.Create(u.ZipUrl);
                req.Timeout = 30000;
                HttpWebRequest hreq = req as HttpWebRequest;
                if (hreq != null) { hreq.UserAgent = "OSC-Stats-Updater"; hreq.ReadWriteTimeout = 30000; }
                using (WebResponse resp = req.GetResponse()) using (Stream s = resp.GetResponseStream()) using (FileStream f = File.Create(zip))
                {
                    byte[] buf = new byte[65536]; int r; long total = 0;
                    while ((r = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        f.Write(buf, 0, r); total += r;
                        if (total > 200L * 1024 * 1024) return "the download is unexpectedly large; update cancelled";
                    }
                }
                progress("Unpacking…");
                string unpack = Path.Combine(work, "files");
                ZipFile.ExtractToDirectory(zip, unpack);
                // the zip holds an "OSC Stats" folder; find the folder with OscStats.exe in it
                string[] exes = Directory.GetFiles(unpack, "OscStats.exe", SearchOption.AllDirectories);
                if (exes.Length == 0) return "the release zip doesn't contain OscStats.exe";
                string src = Path.GetDirectoryName(exes[0]);
                foreach (string cfg in Directory.GetFiles(src, "config.json", SearchOption.AllDirectories)) File.Delete(cfg);   // never replace your settings

                // helper: wait for this process to exit, copy the new files in, start OSC Stats again
                int pid = Process.GetCurrentProcess().Id;
                string dst = appDir.TrimEnd('\\');
                string cmd = Path.Combine(work, "apply-update.cmd");
                File.WriteAllText(cmd,
                    "@echo off\r\n" +
                    "set n=0\r\n" +
                    ":wait\r\n" +
                    "tasklist /FI \"PID eq " + pid + "\" 2>nul | find \"" + pid + "\" >nul\r\n" +
                    "if errorlevel 1 goto go\r\n" +
                    "set /a n+=1\r\n" +
                    "if %n% GEQ 60 goto go\r\n" +
                    "ping -n 2 127.0.0.1 >nul\r\n" +
                    "goto wait\r\n" +
                    ":go\r\n" +
                    "robocopy \"" + src + "\" \"" + dst + "\" /E /XF config.json config.json.bak actions.json /XD bindings /R:5 /W:1 /NFL /NDL /NJH /NJS /NP >nul\r\n" +
                    "start \"\" /D \"" + dst + "\" \"" + Path.Combine(dst, "OscStats.exe") + "\" --updated\r\n", Encoding.Default);
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"");
                psi.CreateNoWindow = true; psi.UseShellExecute = false; psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
                progress("Installing " + u.Tag + ": OSC Stats restarts in a moment.");
                return null;
            }
            catch (Exception e) { return e.Message; }
        }
    }
}
