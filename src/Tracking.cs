// Tracking tab helpers (C# 5):
//  - OpenVR-SmoothTracking: its SteamVR driver listens on UDP 127.0.0.1:7629 for
//      <h>START</h><HMDS>30</HMDS><ControllerS>10</ControllerS><TrackerS>30</TrackerS><lefth>1</lefth><righth>2</righth>
//    (0-100 smoothing per device type; lefth/righth = the controllers' device indexes). Same message its own app sends.
//  - OpenVR Space Calibrator's protocol 4 driver is installed separately from the OSC Stats fork.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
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

    public static class SpaceCalibrator
    {
        const string DriverName = "01spacecalibrator";
        const string DriverDll = @"bin\win64\driver_01spacecalibrator.dll";
        const string PackageUrl = "https://github.com/darkwolfie37/OpenVR-SpaceCalibrator/releases/download/oscstats-calibration-v1.5.1/OSC-Stats-Calibration-Driver-x64.zip";
        const string PackageSha256 = "820704CAF9A11813A34FF3F559C382D36A32B4FA2510C9FA83E59BD9301CE6AC";
        const int MaxPackageBytes = 1024 * 1024;
        static readonly string DriverDirectory = SteamVrDriverInstall.DirectoryFor(DriverName);

        public static bool ManagedInstalled { get { return HasDriverFiles(DriverDirectory); } }

        public static string Install(out bool useExisting)
        {
            useExisting = false;
            try
            {
                string runtime = OpenVR.RuntimePath();
                Engine.Log("Calibration driver: SteamVR runtime " + (string.IsNullOrEmpty(runtime) ? "could not be located." : "at " + runtime + "."));
                string existing = FindInstalledDriver(runtime, NormalizeDirectory(DriverDirectory));
                if (existing != null)
                {
                    Engine.Log("Calibration driver: found existing driver at " + existing + ". Checking the driver SteamVR loads.");
                    useExisting = true;
                    return null;
                }
                string vrpathreg = SteamVrDriverInstall.RegistrationTool(runtime);
                if (vrpathreg == null) return "Install and start SteamVR once before installing the calibration driver.";

                Engine.Log("Calibration driver: downloading the OSC Stats fork.");
                Dictionary<string, byte[]> payload = ReadPackage(DownloadPackage());
                Engine.Log("Calibration driver: verified the package checksum. Destination: " + DriverDirectory);
                string dllPath = Path.Combine(DriverDirectory, DriverDll);
                if (File.Exists(dllPath) && !File.ReadAllBytes(dllPath).SequenceEqual(payload[DriverDll]) && ProcessUtil.IsRunning("vrserver"))
                    return "Exit SteamVR before replacing the calibration driver.";

                foreach (var file in payload)
                    if (file.Key != SteamVrDriverInstall.Manifest)
                        SteamVrDriverInstall.InstallFile(Path.Combine(DriverDirectory, file.Key), file.Value);
                SteamVrDriverInstall.InstallFile(Path.Combine(DriverDirectory, SteamVrDriverInstall.Manifest), payload[SteamVrDriverInstall.Manifest]);
                Engine.Log("Calibration driver: registering with SteamVR.");
                return SteamVrDriverInstall.Register(vrpathreg, DriverDirectory);
            }
            catch (WebException e)
            {
                using (e.Response) return "Couldn't download the calibration driver (" + e.Message + ").";
            }
            catch (Exception e) { return e.Message; }
        }

        static byte[] DownloadPackage()
        {
            PopupMedia.EnableModernTls();
            var request = (HttpWebRequest)WebRequest.Create(PackageUrl);
            request.UserAgent = "OSC-Stats";
            request.Timeout = request.ReadWriteTimeout = 15000;
            using (WebResponse response = request.GetResponse())
            using (Stream source = response.GetResponseStream())
            using (var output = new MemoryStream())
            {
                var buffer = new byte[8192];
                int count;
                while ((count = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (output.Length + count > MaxPackageBytes) throw new InvalidDataException("The calibration driver download is too large.");
                    output.Write(buffer, 0, count);
                }
                return output.ToArray();
            }
        }

        static Dictionary<string, byte[]> ReadPackage(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "") != PackageSha256)
                    throw new InvalidDataException("The calibration driver download failed verification.");

            var payload = new Dictionary<string, byte[]>();
            using (var archive = new ZipArchive(new MemoryStream(bytes, false)))
            {
                foreach (string file in new[] { DriverDll, SteamVrDriverInstall.Manifest, @"resources\driver.vrresources", @"resources\settings\default.vrsettings", "LICENSE", "NOTICE" })
                {
                    string entryName = file == "LICENSE" || file == "NOTICE" ? file : DriverName + "\\" + file;
                    ZipArchiveEntry entry = archive.GetEntry(entryName) ?? archive.GetEntry(entryName.Replace('\\', '/'));
                    if (entry == null) throw new InvalidDataException("The calibration driver ZIP is missing " + file + ".");
                    using (Stream source = entry.Open())
                    using (var output = new MemoryStream())
                    {
                        source.CopyTo(output);
                        payload.Add(file, output.ToArray());
                    }
                }
            }
            return payload;
        }

        static bool HasDriverFiles(string path)
        {
            return File.Exists(Path.Combine(path, SteamVrDriverInstall.Manifest)) &&
                   File.Exists(Path.Combine(path, DriverDll));
        }

        static string NormalizeDirectory(string path) { return Path.GetFullPath(path).TrimEnd('\\', '/'); }

        static string FindInstalledDriver(string runtime, string exclude = null)
        {
            if (!string.IsNullOrEmpty(runtime))
            {
                string builtIn = Path.Combine(runtime, "drivers", DriverName);
                if (HasDriverFiles(builtIn)) return builtIn;
            }
            string paths = Environment.GetEnvironmentVariable("VR_PATHREG_OVERRIDE");
            if (string.IsNullOrEmpty(paths))
                paths = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"openvr\openvrpaths.vrpath");
            if (!File.Exists(paths)) return null;
            var registry = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(paths));
            object external;
            if (registry == null || !registry.TryGetValue("external_drivers", out external)) return null;
            var entries = external as System.Collections.IEnumerable;
            if (entries == null) return null;
            foreach (object entry in entries)
            {
                string path = entry as string;
                if (!string.IsNullOrEmpty(path) && HasDriverFiles(path) &&
                    !string.Equals(NormalizeDirectory(path), exclude, StringComparison.OrdinalIgnoreCase)) return path;
            }
            return null;
        }

        static readonly object driverCheckLock = new object();
        static DateTime nextDriverCheck;
        static bool externalInstalled;

        public static bool ExternalInstalled
        {
            get
            {
                lock (driverCheckLock)
                {
                    if (DateTime.UtcNow < nextDriverCheck) return externalInstalled;
                    try { externalInstalled = FindInstalledDriver(SmoothTracking.SteamVrDir(), NormalizeDirectory(DriverDirectory)) != null; }
                    catch { externalInstalled = false; }
                    nextDriverCheck = DateTime.UtcNow.AddSeconds(2);
                    return externalInstalled;
                }
            }
        }

        public static bool Installed
        {
            get
            {
                try { return FindInstalledDriver(SmoothTracking.SteamVrDir()) != null; }
                catch { return false; }
            }
        }

        public static bool Running { get { return ProcessUtil.IsRunning("SpaceCalibrator"); } }
    }
}
