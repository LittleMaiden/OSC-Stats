using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using Valve.VR;

namespace OscStats
{
    enum MaintenanceAction { Reinstall, Repair, Uninstall }

    static class AppMaintenance
    {
        const string HelperName = "OscStatsMaintenance.exe";
        const string HelperPrefix = "oscstats-maintenance-";
        const string AppName = "OscStats.exe";
        static readonly string InstallDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OSC Stats");
        static readonly string[] PackageFiles = {
            "OSCStats.ico", "OSCStats.png", "README.md", "LICENSE",
            "THIRD_PARTY_NOTICES.txt", "Run as admin (desktop FPS).bat"
        };

        public static string Description(MaintenanceAction action)
        {
            switch (action)
            {
                case MaintenanceAction.Reinstall:
                    return "Replace this version with a fresh copy of its application files. Your settings and controller bindings are kept. OSC Stats will restart.";
                case MaintenanceAction.Repair:
                    return "Restore missing application files and refresh the executable and OpenVR library. Your settings and existing bindings are kept. OSC Stats will restart.";
                default:
                    return "Close OSC Stats and remove this copy of the app. Your settings, logs and separately installed tracking drivers are kept.";
            }
        }

        public static void Start(MaintenanceAction action)
        {
            string exe = Application.ExecutablePath;
            string work = Path.Combine(Path.GetTempPath(), HelperPrefix + Guid.NewGuid().ToString("N"));
            string helper = Path.Combine(work, HelperName);
            Directory.CreateDirectory(work);
            try
            {
                File.Copy(exe, helper);
                using (Process parent = Process.GetCurrentProcess())
                using (Process.Start(new ProcessStartInfo(helper,
                    "--maintenance " + action + " " + parent.Id + " \"" + exe + "\"")
                    { UseShellExecute = false, WorkingDirectory = work })) { }
            }
            catch
            {
                File.Delete(helper);
                Directory.Delete(work);
                throw;
            }
        }

        public static int Run(string[] args)
        {
            MaintenanceAction action;
            int parentId;
            if (args.Length != 4 || !Enum.TryParse(args[1], out action) || !Enum.IsDefined(typeof(MaintenanceAction), action) ||
                !int.TryParse(args[2], out parentId) || !IsHelper()) return 1;

            try
            {
                string exe = Path.GetFullPath(args[3]);
                string target = Path.GetDirectoryName(exe);
                if (!File.Exists(exe)) throw new IOException("OSC Stats.exe was not found in the selected folder.");
                WaitForExit(parentId);
                bool installed = string.Equals(exe, Path.Combine(InstallDir, AppName), StringComparison.OrdinalIgnoreCase);
                if (action == MaintenanceAction.Uninstall)
                {
                    Uninstall(target, exe, installed);
                    MessageBox.Show("OSC Stats was uninstalled. Your settings were kept.", "OSC Stats", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    RestoreApplication(target, exe, installed, action == MaintenanceAction.Reinstall, Application.ExecutablePath);
                    using (Process.Start(new ProcessStartInfo(exe, "--wait") { WorkingDirectory = target })) { }
                }
                return 0;
            }
            catch (Exception e)
            {
                MessageBox.Show(action + " could not finish.\n\n" + e.Message, "OSC Stats", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            finally { RemoveHelperOnExit(); }
        }

        static void WaitForExit(int id)
        {
            Process parent;
            try { parent = Process.GetProcessById(id); }
            catch (ArgumentException) { return; }
            using (parent)
                if (!parent.WaitForExit(30000)) throw new IOException("OSC Stats is still running. Close it and try again.");
        }

        static void Restore(string target, string file, string resource, bool replace)
        {
            string path = Path.Combine(target, file);
            if (!replace && File.Exists(path)) return;
            string directory = Path.GetDirectoryName(path);
            if (directory != target && Directory.Exists(directory) &&
                (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("The bindings folder is linked to another location.");
            using (Stream source = typeof(Program).Assembly.GetManifestResourceStream(resource))
            using (MemoryStream bytes = new MemoryStream())
            {
                if (source == null) throw new IOException("The application payload is missing " + file + ".");
                source.CopyTo(bytes);
                SteamVrDriverInstall.InstallFile(path, bytes.ToArray());
            }
        }

        static void RestoreApplication(string target, string exe, bool installed, bool reinstall, string payloadExe)
        {
            foreach (string file in Program.SteamVrFiles)
                Restore(target, file, "OscStats." + file.Replace('\\', '.'),
                    file == "openvr_api.dll" || (reinstall && file == "oscstats.vrmanifest"));
            if (installed)
                foreach (string file in PackageFiles)
                    Restore(target, file, "OscStats.Package." + file, reinstall);
            SteamVrDriverInstall.InstallFile(exe, File.ReadAllBytes(payloadExe));
        }

        static void Uninstall(string target, string exe, bool installed)
        {
            RemoveSteamVrManifest(target);
            string bindings = Path.Combine(target, "bindings");
            bool localBindings = Directory.Exists(bindings) && (File.GetAttributes(bindings) & FileAttributes.ReparsePoint) == 0;
            foreach (string file in Program.SteamVrFiles)
                if (localBindings || !file.StartsWith(@"bindings\", StringComparison.Ordinal))
                    File.Delete(Path.Combine(target, file));
            if (localBindings && Directory.GetFileSystemEntries(bindings).Length == 0) Directory.Delete(bindings);
            if (installed)
            {
                foreach (string file in PackageFiles) File.Delete(Path.Combine(target, file));
                string programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "OSC Stats");
                if (Directory.Exists(programs))
                {
                    File.Delete(Path.Combine(programs, "OSC Stats.lnk"));
                    if (Directory.GetFileSystemEntries(programs).Length == 0) Directory.Delete(programs);
                }
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (Directory.Exists(desktop)) File.Delete(Path.Combine(desktop, "OSC Stats.lnk"));
            }
            File.Delete(exe);
            if (Directory.GetFileSystemEntries(target).Length == 0) Directory.Delete(target);
        }

        static void RemoveSteamVrManifest(string target)
        {
            string manifest = Path.Combine(target, "oscstats.vrmanifest");
            if (!File.Exists(manifest)) return;
            Restore(Path.GetDirectoryName(Application.ExecutablePath), "openvr_api.dll", "OscStats.openvr_api.dll", true);
            try
            {
                EVRInitError error = EVRInitError.None;
                OpenVR.Init(ref error, EVRApplicationType.VRApplication_Utility);
                if (error == EVRInitError.None)
                {
                    try { if (OpenVR.Applications != null) OpenVR.Applications.RemoveApplicationManifest(manifest); }
                    finally { OpenVR.Shutdown(); }
                }
            }
            catch (DllNotFoundException) { }
            catch (BadImageFormatException) { }
        }

        static bool IsHelper()
        {
            DirectoryInfo work = new DirectoryInfo(Path.GetDirectoryName(Application.ExecutablePath));
            Guid id;
            return string.Equals(Path.GetFileName(Application.ExecutablePath), HelperName, StringComparison.OrdinalIgnoreCase) &&
                work.Name.StartsWith(HelperPrefix, StringComparison.Ordinal) &&
                Guid.TryParseExact(work.Name.Substring(HelperPrefix.Length), "N", out id) &&
                string.Equals(work.Parent.FullName, Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        static void RemoveHelperOnExit()
        {
            // A running Windows executable can only be deleted after its process has exited.
            string work = Path.GetFileName(Path.GetDirectoryName(Application.ExecutablePath));
            string command = "/d /c ping -n 3 127.0.0.1 >nul & del /q " + work + "\\" + HelperName +
                " & if exist " + work + "\\openvr_api.dll del /q " + work + "\\openvr_api.dll & rd " + work;
            try
            {
                using (Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), command)
                    { WorkingDirectory = Path.GetTempPath(), UseShellExecute = false, CreateNoWindow = true })) { }
            }
            catch (System.ComponentModel.Win32Exception) { }
        }
    }
}
