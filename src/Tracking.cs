// Tracking tab helpers (C# 5):
//  - OpenVR-SmoothTracking: its SteamVR driver listens on UDP 127.0.0.1:7629 for
//      <h>START</h><HMDS>30</HMDS><ControllerS>10</ControllerS><TrackerS>30</TrackerS><lefth>1</lefth><righth>2</righth>
//    (0-100 smoothing per device type; lefth/righth = the controllers' device indexes). Same message its own app sends.
//  - Space Calibrator (hyblocker's, Steam app 3368750): found and opened from here; the calibration itself runs in it.
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace OscStats
{
    public static class SmoothTracking
    {
        public const int DriverPort = 7629;

        // SteamVR's folder: from OpenVR's runtime list, else Steam's default library
        public static string SteamVrDir()
        {
            try
            {
                string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"openvr\openvrpaths.vrpath");
                if (File.Exists(p))
                {
                    Match m = Regex.Match(File.ReadAllText(p), "\"runtime\"\\s*:\\s*\\[\\s*\"([^\"]+)\"");
                    if (m.Success) { string dir = Regex.Unescape(m.Groups[1].Value); if (Directory.Exists(dir)) return dir; }
                }
            }
            catch { }
            return @"C:\Program Files (x86)\Steam\steamapps\common\SteamVR";
        }

        public static bool DriverInstalled
        {
            get { return File.Exists(Path.Combine(SteamVrDir(), @"drivers\SmoothTracking\bin\win64\driver_SmoothTracking.dll")); }
        }

        public static void Send(int hmd, int controllers, int trackers, int left, int right)
        {
            string msg = "<h>START</h><HMDS>" + hmd + "</HMDS><ControllerS>" + controllers + "</ControllerS><TrackerS>" + trackers +
                         "</TrackerS><lefth>" + left + "</lefth><righth>" + right + "</righth>";
            byte[] b = Encoding.ASCII.GetBytes(msg);
            using (UdpClient u = new UdpClient()) u.Send(b, b.Length, "127.0.0.1", DriverPort);
        }

        // the SmoothTracking app's own settings (Documents\OpenVR-SmoothTracking\pz.ini), kept in step so both agree
        static string IniPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"OpenVR-SmoothTracking\pz.ini"); } }

        public static bool ReadIni(out int hmd, out int controllers, out int trackers)
        {
            hmd = controllers = trackers = -1;
            try
            {
                if (!File.Exists(IniPath)) return false;
                foreach (string line in File.ReadAllLines(IniPath))
                {
                    Match m = Regex.Match(line, @"^\s*(HMD_s|Controller_s|Tracker_s)\s*=\s*(\d+)");
                    if (!m.Success) continue;
                    int v = int.Parse(m.Groups[2].Value);
                    if (m.Groups[1].Value == "HMD_s") hmd = v; else if (m.Groups[1].Value == "Controller_s") controllers = v; else trackers = v;
                }
                return hmd >= 0 && controllers >= 0 && trackers >= 0;
            }
            catch { return false; }
        }

        public static void WriteIni(int hmd, int controllers, int trackers)
        {
            try
            {
                if (!Directory.Exists(Path.GetDirectoryName(IniPath))) return;   // only when the SmoothTracking app is set up
                File.WriteAllText(IniPath, "[PLAYMOD]\r\nHMD_s=" + hmd + "\r\nController_s=" + controllers + "\r\nTracker_s=" + trackers + "\r\n", Encoding.ASCII);
            }
            catch { }
        }
    }

    public static class SpaceCalibrator
    {
        // its driver folder (also where SpaceCalibrator.exe is): registered in OpenVR's external drivers, or Steam's default
        public static string Dir()
        {
            try
            {
                string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"openvr\openvrpaths.vrpath");
                if (File.Exists(p))
                    foreach (Match m in Regex.Matches(File.ReadAllText(p), "\"([^\"]*spacecalibrator[^\"]*)\"", RegexOptions.IgnoreCase))
                    {
                        string dir = Regex.Unescape(m.Groups[1].Value);
                        if (File.Exists(Path.Combine(dir, "SpaceCalibrator.exe"))) return dir;
                    }
            }
            catch { }
            string d2 = Path.Combine(SmoothTracking.SteamVrDir(), @"..\01spacecalibrator");
            return File.Exists(Path.Combine(d2, "SpaceCalibrator.exe")) ? Path.GetFullPath(d2) : null;
        }

        public static bool Installed { get { return Dir() != null; } }
        public static bool Running { get { return Process.GetProcessesByName("SpaceCalibrator").Length > 0; } }

        public static string Open()
        {
            string dir = Dir();
            if (dir == null) return "Space Calibrator isn't installed (it's free on Steam).";
            try
            {
                if (!Running) Process.Start(new ProcessStartInfo(Path.Combine(dir, "SpaceCalibrator.exe")) { WorkingDirectory = dir, UseShellExecute = true });
                return null;
            }
            catch (Exception e) { return e.Message; }
        }
    }
}
