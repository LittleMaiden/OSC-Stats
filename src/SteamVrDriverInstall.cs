using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace OscStats
{
    static class SteamVrDriverInstall
    {
        public const string Manifest = "driver.vrdrivermanifest";
        static readonly string driverRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"OSC Stats\drivers");

        public static string DirectoryFor(string driver) { return Path.Combine(driverRoot, driver); }

        public static string RegistrationTool(string runtime)
        {
            if (string.IsNullOrEmpty(runtime)) return null;
            string tool = Path.Combine(runtime, @"bin\win64\vrpathreg.exe");
            return File.Exists(tool) ? tool : null;
        }

        public static string Register(string tool, string directory)
        {
            var start = new ProcessStartInfo(tool, "adddriver \"" + directory + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using (Process process = Process.Start(start))
            {
                if (!process.WaitForExit(3000)) return "SteamVR's driver registration tool timed out.";
                if (process.ExitCode != 0) return "SteamVR's driver registration tool returned " + process.ExitCode + ".";
            }
            return null;
        }

        public static void InstallFile(string path, byte[] bytes)
        {
            if (File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(bytes)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, bytes);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { File.Delete(temporary); }
        }
    }
}
