using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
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
        const string StagedSetup = "selected-setup.exe";
        const long SetupSizeLimit = 200L * 1024 * 1024;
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

        internal static Version SetupVersion(string path)
        {
            return LoadSetup(path, false).Version;
        }

        internal static void StartSetup(string setup, Version version)
        {
            string executable = Application.ExecutablePath;
            string work = Path.Combine(Path.GetTempPath(), HelperPrefix + Guid.NewGuid().ToString("N"));
            string helper = Path.Combine(work, HelperName);
            string staged = Path.Combine(work, StagedSetup);
            Directory.CreateDirectory(work);
            try
            {
                File.Copy(executable, helper);
                File.Copy(setup, staged);
                if (SetupVersion(staged) != version) throw new IOException("The selected setup file changed. Select it again.");
                using (Process parent = Process.GetCurrentProcess())
                using (Process.Start(new ProcessStartInfo(helper, "--install-setup " + parent.Id + " \"" + executable + "\"")
                    { UseShellExecute = false, WorkingDirectory = work })) { }
            }
            catch
            {
                File.Delete(staged);
                File.Delete(helper);
                Directory.Delete(work);
                throw;
            }
        }

        internal static int RunSetup(string[] args)
        {
            int parent;
            if (args.Length != 3 || !int.TryParse(args[1], out parent) || !IsHelper()) return 1;
            try
            {
                string executable = Path.GetFullPath(args[2]);
                if (!File.Exists(executable)) throw new IOException("The current OSC Stats executable was not found.");
                WaitForExit(parent);
                string setup = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), StagedSetup);
                ApplySetup(setup, executable);
                using (Process.Start(new ProcessStartInfo(executable, "--wait") { WorkingDirectory = Path.GetDirectoryName(executable) })) { }
                return 0;
            }
            catch (Exception e)
            {
                MessageBox.Show("The selected version could not be installed.\n\n" + e.Message, "OSC Stats Setup",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            finally { RemoveHelperOnExit(); }
        }

        internal static void ApplySetup(string setup, string executable)
        {
            SetupPackage package = LoadSetup(setup, true);
            string target = Path.GetDirectoryName(executable);
            var written = new System.Collections.Generic.Stack<System.Collections.Generic.KeyValuePair<string, byte[]>>();
            try
            {
                foreach (var file in package.Files)
                {
                    string path = Path.Combine(target, file.Key);
                    byte[] previous = File.Exists(path) ? File.ReadAllBytes(path) : null;
                    SteamVrDriverInstall.InstallFile(path, file.Value);
                    written.Push(new System.Collections.Generic.KeyValuePair<string, byte[]>(path, previous));
                }
                SteamVrDriverInstall.InstallFile(executable, package.Application);
            }
            catch
            {
                while (written.Count != 0)
                {
                    var file = written.Pop();
                    if (file.Value == null) File.Delete(file.Key);
                    else SteamVrDriverInstall.InstallFile(file.Key, file.Value);
                }
                throw;
            }
        }

        static SetupPackage LoadSetup(string path, bool includeFiles)
        {
            // Reflection-only loads of the same version cannot coexist reliably in a single AppDomain.
            var domain = AppDomain.CreateDomain("OSC Stats setup inspection");
            try
            {
                var reader = (SetupReader)domain.CreateInstanceFromAndUnwrap(typeof(AppMaintenance).Assembly.Location, typeof(SetupReader).FullName);
                return reader.Read(path, includeFiles);
            }
            finally { AppDomain.Unload(domain); }
        }

        [Serializable]
        public sealed class SetupPackage
        {
            public Version Version;
            public byte[] Application;
            public readonly System.Collections.Generic.Dictionary<string, byte[]> Files = new System.Collections.Generic.Dictionary<string, byte[]>();
        }

        public sealed class SetupReader : MarshalByRefObject
        {
            public SetupPackage Read(string path, bool includeFiles)
            {
                var file = new FileInfo(path);
                if (!file.Exists || !string.Equals(file.Extension, ".exe", StringComparison.OrdinalIgnoreCase) || file.Length > SetupSizeLimit)
                    throw new IOException("Choose an OSC Stats Setup executable.");
                var installer = Assembly.ReflectionOnlyLoad(File.ReadAllBytes(file.FullName));
                using (Stream payload = installer.GetManifestResourceStream("OscStats.Payload.zip"))
                {
                    if (payload == null) throw new IOException("The selected executable has no OSC Stats setup payload.");
                    using (var archive = new ZipArchive(payload, ZipArchiveMode.Read))
                    {
                        string root = "OSC Stats/";
                        ZipArchiveEntry entry = archive.GetEntry(root + AppName);
                        if (entry == null) { root = ""; entry = archive.GetEntry(AppName); }
                        if (entry == null) throw new IOException("The setup payload is missing OscStats.exe.");
                        byte[] executable = ReadPayloadFile(entry);
                        AssemblyName name = Assembly.ReflectionOnlyLoad(executable).GetName();
                        if (!string.Equals(name.Name, "OscStats", StringComparison.OrdinalIgnoreCase) ||
                            name.Version != installer.GetName().Version)
                            throw new IOException("The application version does not match the setup file.");
                        var package = new SetupPackage { Version = name.Version };
                        if (!includeFiles) return package;
                        package.Application = executable;
                        foreach (string filename in new[] { "openvr_api.dll", "oscstats.vrmanifest" }) AddPackageFile(archive, root, filename, package);
                        foreach (string filename in PackageFiles) AddPackageFile(archive, root, filename, package);
                        return package;
                    }
                }
            }

            static void AddPackageFile(ZipArchive archive, string root, string filename, SetupPackage package)
            {
                ZipArchiveEntry entry = archive.GetEntry(root + filename);
                if (entry != null) package.Files.Add(filename, ReadPayloadFile(entry));
            }
        }

        static byte[] ReadPayloadFile(ZipArchiveEntry entry)
        {
            if (entry.Length > SetupSizeLimit) throw new IOException("The setup payload contains an unexpectedly large file.");
            using (var target = new MemoryStream())
            using (Stream input = entry.Open()) { input.CopyTo(target); return target.ToArray(); }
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
                " & if exist " + work + "\\openvr_api.dll del /q " + work + "\\openvr_api.dll" +
                " & if exist " + work + "\\" + StagedSetup + " del /q " + work + "\\" + StagedSetup + " & rd " + work;
            try
            {
                using (Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), command)
                    { WorkingDirectory = Path.GetTempPath(), UseShellExecute = false, CreateNoWindow = true })) { }
            }
            catch (System.ComponentModel.Win32Exception) { }
        }
    }
}
