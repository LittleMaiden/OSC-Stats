// Tracking tab helpers (C# 5):
//  - OpenVR-SmoothTracking: its SteamVR driver listens on UDP 127.0.0.1:7629 for
//      <h>START</h><HMDS>30</HMDS><ControllerS>10</ControllerS><TrackerS>30</TrackerS><lefth>1</lefth><righth>2</righth>
//    (0-100 smoothing per device type; lefth/righth = the controllers' device indexes). Same message its own app sends.
//  - SpaceCalibrator: installs the Space Calibrator driver built into OscStats.exe (protocol 4).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Valve.VR;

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

    // The Space Calibrator driver is built into OscStats.exe: pushrax's OpenVR-SpaceCalibrator driver, extended to
    // protocol 4 (native\spacecalibrator-driver). Nothing is downloaded. It's installed to
    // %LOCALAPPDATA%\OSC Stats\drivers\01spacecalibrator and registered with SteamVR.
    public static class SpaceCalibrator
    {
        const string DriverName = "01spacecalibrator";
        const string DriverDll = @"bin\win64\driver_01spacecalibrator.dll";
        static readonly string DriverDirectory = SteamVrDriverInstall.DirectoryFor(DriverName);
        // file in the driver folder -> resource name in OscStats.exe
        static readonly string[,] BuiltIn =
        {
            { DriverDll, "OscStats.SpaceCalibrator.driver.dll" },
            { SteamVrDriverInstall.Manifest, "OscStats.SpaceCalibrator.driver.vrdrivermanifest" },
            { @"resources\driver.vrresources", "OscStats.SpaceCalibrator.driver.vrresources" },
            { @"resources\settings\default.vrsettings", "OscStats.SpaceCalibrator.default.vrsettings" },
            { "LICENSE", "OscStats.SpaceCalibrator.LICENSE" },
        };

        public static bool ManagedInstalled { get { return HasDriverFiles(DriverDirectory); } }

        static byte[] builtInDll;
        static byte[] BuiltInDll { get { return builtInDll ?? (builtInDll = ReadBuiltIn()[DriverDll]); } }

        static readonly object driverCheckLock = new object();
        static DateTime nextDriverCheck;
        static bool upToDate;

        // the installed driver is the one built into this version of OSC Stats
        public static bool UpToDate
        {
            get
            {
                lock (driverCheckLock)
                {
                    if (DateTime.UtcNow < nextDriverCheck) return upToDate;
                    try
                    {
                        string dll = Path.Combine(DriverDirectory, DriverDll);
                        upToDate = File.Exists(dll) && File.ReadAllBytes(dll).SequenceEqual(BuiltInDll);
                    }
                    catch { upToDate = false; }
                    nextDriverCheck = DateTime.UtcNow.AddSeconds(2);
                    return upToDate;
                }
            }
        }

        static Dictionary<string, byte[]> ReadBuiltIn()
        {
            var payload = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            System.Reflection.Assembly asm = typeof(SpaceCalibrator).Assembly;
            for (int i = 0; i < BuiltIn.GetLength(0); i++)
                using (Stream source = asm.GetManifestResourceStream(BuiltIn[i, 1]))
                {
                    if (source == null) throw new InvalidDataException("This copy of OSC Stats is missing its calibration driver (" + BuiltIn[i, 0] + ").");
                    using (var output = new MemoryStream()) { source.CopyTo(output); payload.Add(BuiltIn[i, 0], output.ToArray()); }
                }
            return payload;
        }

        // Installs (or repairs / updates) the built-in driver. note: anything else the user should know.
        public static string Install(out string note)
        {
            note = null;
            try
            {
                string runtime = OpenVR.RuntimePath();
                Engine.Log("Calibration driver: SteamVR runtime " + (string.IsNullOrEmpty(runtime) ? "could not be located." : "at " + runtime + "."));
                string vrpathreg = SteamVrDriverInstall.RegistrationTool(runtime);
                if (vrpathreg == null) return "Install and start SteamVR once before installing the calibration driver.";

                Dictionary<string, byte[]> payload = ReadBuiltIn();
                Engine.Log("Calibration driver: installing the built-in driver to " + DriverDirectory);
                string dllPath = Path.Combine(DriverDirectory, DriverDll);
                if (File.Exists(dllPath) && !File.ReadAllBytes(dllPath).SequenceEqual(payload[DriverDll]) && ProcessUtil.IsRunning("vrserver"))
                    return "Exit SteamVR, then install the calibration driver again (the old one is still loaded).";

                foreach (var file in payload)
                    if (file.Key != SteamVrDriverInstall.Manifest)
                        SteamVrDriverInstall.InstallFile(Path.Combine(DriverDirectory, file.Key), file.Value);
                SteamVrDriverInstall.InstallFile(Path.Combine(DriverDirectory, SteamVrDriverInstall.Manifest), payload[SteamVrDriverInstall.Manifest]);
                lock (driverCheckLock) nextDriverCheck = DateTime.MinValue;
                Engine.Log("Calibration driver: registering with SteamVR.");
                string error = SteamVrDriverInstall.Register(vrpathreg, DriverDirectory);
                if (error != null) return error;
                note = SetOthersAside(runtime, vrpathreg);
                return null;
            }
            catch (Exception e) { return e.Message; }
        }

        // SteamVR should load the built-in driver, not another Space Calibrator driver with the same name:
        // other registered copies are unregistered (their files are left alone).
        static string SetOthersAside(string runtime, string vrpathreg)
        {
            string ours = NormalizeDirectory(DriverDirectory);
            string inSteamVr = null;
            foreach (string other in OtherDrivers(runtime, ours))
            {
                if (!string.IsNullOrEmpty(runtime) && string.Equals(NormalizeDirectory(other), NormalizeDirectory(Path.Combine(runtime, "drivers", DriverName)), StringComparison.OrdinalIgnoreCase))
                { inSteamVr = other; continue; }
                string error = SteamVrDriverInstall.Unregister(vrpathreg, other);
                Engine.Log("Calibration driver: " + (error == null ? "unregistered the separately installed copy at " + other + " so SteamVR loads the built-in one."
                                                                   : "couldn't unregister the separately installed copy at " + other + ": " + error));
            }
            if (inSteamVr == null) return null;
            Engine.Log("Calibration driver: another copy is in SteamVR's own drivers folder (" + inSteamVr + ").");
            return "Space Calibrator's own driver is also in SteamVR's drivers folder. Uninstall Space Calibrator in Windows Settings → Apps so SteamVR uses the built-in one.";
        }

        // Called at start: an installed driver from an older OSC Stats (or the old download) is replaced while SteamVR is closed.
        public static void UpdateIfOutdated()
        {
            try
            {
                if (!ManagedInstalled || UpToDate) return;
                if (ProcessUtil.IsRunning("vrserver")) { Engine.Log("Calibration driver: an older driver is installed; it's updated the next time OSC Stats starts while SteamVR is closed (or use Install driver)."); return; }
                string note;
                string error = Install(out note);
                Engine.Log("Calibration driver: " + (error == null ? "updated to the built-in driver." + (note != null ? " " + note : "") : "couldn't update (" + error + ")"));
            }
            catch (Exception e) { Engine.Log("Calibration driver: couldn't check for an update (" + e.Message + ")"); }
        }

        static bool HasDriverFiles(string path)
        {
            return File.Exists(Path.Combine(path, SteamVrDriverInstall.Manifest)) &&
                   File.Exists(Path.Combine(path, DriverDll));
        }

        static string NormalizeDirectory(string path) { return Path.GetFullPath(path).TrimEnd('\\', '/'); }

        static List<string> OtherDrivers(string runtime, string exclude)
        {
            var found = new List<string>();
            if (!string.IsNullOrEmpty(runtime))
            {
                string builtIn = Path.Combine(runtime, "drivers", DriverName);
                if (HasDriverFiles(builtIn)) found.Add(builtIn);
            }
            string paths = Environment.GetEnvironmentVariable("VR_PATHREG_OVERRIDE");
            if (string.IsNullOrEmpty(paths))
                paths = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"openvr\openvrpaths.vrpath");
            if (!File.Exists(paths)) return found;
            var registry = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(paths));
            object external;
            if (registry == null || !registry.TryGetValue("external_drivers", out external)) return found;
            var entries = external as System.Collections.IEnumerable;
            if (entries == null) return found;
            foreach (object entry in entries)
            {
                string path = entry as string;
                if (!string.IsNullOrEmpty(path) && HasDriverFiles(path) &&
                    !string.Equals(NormalizeDirectory(path), exclude, StringComparison.OrdinalIgnoreCase)) found.Add(path);
            }
            return found;
        }

        public static bool Installed
        {
            get
            {
                if (ManagedInstalled) return true;
                try { return OtherDrivers(SmoothTracking.SteamVrDir(), NormalizeDirectory(DriverDirectory)).Count > 0; }
                catch { return false; }
            }
        }

        public static bool Running { get { return ProcessUtil.IsRunning("SpaceCalibrator"); } }
    }
}
