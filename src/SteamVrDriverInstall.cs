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

        public static string Unregister(string tool, string directory)
        {
            var start = new ProcessStartInfo(tool, "removedriver \"" + directory + "\"")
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

        // Removes every SteamVR driver OSC Stats installed (Space Drag, its built-in Space Calibrator driver) from SteamVR and disk.
        // Drivers installed separately (e.g. the official Space Calibrator) are left alone.
        public static string UninstallAll(string runtime, out int removed)
        {
            removed = 0;
            string[] directories = Directory.Exists(driverRoot) ? Directory.GetDirectories(driverRoot) : new string[0];
            if (directories.Length == 0) return null;   // nothing to remove
            if (ProcessUtil.IsRunning("vrserver")) return "Exit SteamVR, then uninstall the drivers.";
            string tool = RegistrationTool(runtime);
            foreach (string directory in directories)
            {
                if (tool != null)
                {
                    string error = Unregister(tool, directory);
                    if (error != null) return error;
                }
                try { Directory.Delete(directory, true); }
                catch (IOException) { return "Couldn't remove " + directory + ". Close any program using it and try again."; }
                catch (UnauthorizedAccessException) { return "Couldn't remove " + directory + ". Close any program using it and try again."; }
                removed++;
            }
            try { if (Directory.GetFileSystemEntries(driverRoot).Length == 0) Directory.Delete(driverRoot); } catch { }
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
