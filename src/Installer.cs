// Small per-user installer for OSC Stats 1.3. Installs without elevation into LocalAppData. (C# 5)
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;
using OscStats;

[assembly: AssemblyVersion(OscStatsSetup.Program.Version + ".0")]
[assembly: AssemblyFileVersion(OscStatsSetup.Program.Version + ".0")]

namespace OscStatsSetup
{
    static class Program
    {
        internal const string Version = "1.4.0";

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
        }

        internal static string InstallDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OSC Stats"); } }
        internal static string VersionText { get { return Version; } }
    }

    // Installs LibreHardwareMonitor with winget (Windows Package Manager), like OSC Stats' Options does.
    static class Lhm
    {
        const string WingetId = "LibreHardwareMonitor.LibreHardwareMonitor";

        internal static string Find()
        {
            try
            {
                string packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WinGet\Packages");
                if (Directory.Exists(packages))
                    foreach (string d in Directory.GetDirectories(packages, WingetId + "*"))
                        foreach (string f in Directory.GetFiles(d, "LibreHardwareMonitor.exe", SearchOption.AllDirectories)) return f;
            }
            catch { }
            foreach (string g in new[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"LibreHardwareMonitor\LibreHardwareMonitor.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"LibreHardwareMonitor\LibreHardwareMonitor.exe"),
                Path.Combine(Program.InstallDir, @"LibreHardwareMonitor\LibreHardwareMonitor.exe") })
                if (File.Exists(g)) return g;
            return null;
        }

        // null when installed, otherwise why not. The setup window stays responsive while winget runs.
        internal static string Install()
        {
            string error = null;
            var done = new ManualResetEvent(false);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var psi = new ProcessStartInfo("winget", "install --id " + WingetId + " -e --silent --accept-source-agreements --accept-package-agreements --disable-interactivity")
                    { UseShellExecute = false, CreateNoWindow = true };
                    using (Process p = Process.Start(psi))
                    {
                        if (!p.WaitForExit(600000)) { try { p.Kill(); } catch { } error = "winget took too long"; }
                        // 0 = installed; 0x8A15002B = already installed
                        else if (p.ExitCode != 0 && p.ExitCode != -1978335189) error = "winget returned " + p.ExitCode;
                    }
                }
                catch (System.ComponentModel.Win32Exception) { error = "winget isn't available on this PC"; }
                catch (Exception e) { error = e.Message; }
                done.Set();
            });
            while (!done.WaitOne(50)) Application.DoEvents();
            if (error == null && Find() == null) error = "winget finished but LibreHardwareMonitor wasn't found";
            return error;
        }
    }

    sealed class SetupForm : Form
    {
        readonly Label status = new Label();
        readonly Button install = new Button(), cancel = new Button();
        readonly CheckBox desktop = new CheckBox(), lhm = new CheckBox();
        Icon setupIcon;

        public SetupForm()
        {
            Text = "OSC Stats " + Program.VersionText + " Setup";
            ClientSize = new Size(560, 328); MinimumSize = MaximumSize = Size;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(14, 19, 22); ForeColor = Color.FromArgb(230, 238, 242); Font = new Font("Segoe UI", 10f);
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("OscStats.SetupIcon.ico"))
                { if (s != null) { setupIcon = new Icon(s); Icon = setupIcon; } }
            }
            catch { }

            Label title = new Label { Text = "Install OSC Stats " + Program.VersionText, Font = new Font("Segoe UI Semibold", 20f), AutoSize = true, Location = new Point(28, 25) };
            Label desc = new Label { Text = "Installs OSC Stats for your Windows account. No administrator access is required.", AutoSize = true, ForeColor = Color.FromArgb(160, 174, 182), Location = new Point(31, 72) };
            Label pathTitle = new Label { Text = "Install location", AutoSize = true, Location = new Point(31, 112) };
            TextBox path = new TextBox { Text = Program.InstallDir, ReadOnly = true, Location = new Point(34, 137), Width = 492, BackColor = Color.FromArgb(25, 36, 44), ForeColor = ForeColor, BorderStyle = BorderStyle.FixedSingle };
            desktop.Text = "Create a desktop shortcut"; desktop.Checked = true; desktop.AutoSize = true; desktop.Location = new Point(31, 177);
            // LibreHardwareMonitor gives OSC Stats CPU temperature, power and clocks. Installed by default when it's missing.
            bool haveLhm = Lhm.Find() != null;
            lhm.Text = haveLhm ? "LibreHardwareMonitor is already installed" : "Install LibreHardwareMonitor (CPU temperature, power and clocks)";
            lhm.Checked = !haveLhm; lhm.Enabled = !haveLhm; lhm.AutoSize = true; lhm.Location = new Point(31, 204);
            // Keep the status label clear of the action buttons. WinForms labels paint their full
            // bounds, so an overlapping transparent-looking label can cover the button text.
            status.Text = "Ready to install"; status.AutoSize = false; status.Size = new Size(250, 38); status.Location = new Point(31, 249); status.TextAlign = ContentAlignment.MiddleLeft; status.ForeColor = Color.FromArgb(160, 174, 182);
            install.Text = "Install"; install.Size = new Size(105, 38); install.Location = new Point(307, 249); install.FlatStyle = FlatStyle.Flat; install.BackColor = Color.FromArgb(45, 212, 191); install.ForeColor = Color.FromArgb(14, 19, 22); install.Font = new Font("Segoe UI Semibold", 10f);
            cancel.Text = "Cancel"; cancel.Size = new Size(105, 38); cancel.Location = new Point(421, 249); cancel.FlatStyle = FlatStyle.Flat; cancel.ForeColor = ForeColor;
            install.Click += delegate { Install(); }; cancel.Click += delegate { Close(); };
            Controls.AddRange(new Control[] { title, desc, pathTitle, path, desktop, lhm, status, install, cancel });
            AcceptButton = install; CancelButton = cancel;
        }

        void Install()
        {
            install.Enabled = cancel.Enabled = false;
            if (!CloseRunningApp()) { install.Enabled = cancel.Enabled = true; status.Text = "Ready to install"; return; }
            UseWaitCursor = true; status.Text = "Installing…"; Application.DoEvents();
            try
            {
                string target = Program.InstallDir;
                Directory.CreateDirectory(target);
                int verified = ExtractPayload(target, SetStatus);
                status.Text = "Verified " + verified + " files"; Application.DoEvents();
                string exe = Path.Combine(target, "OscStats.exe");
                if (!File.Exists(exe)) throw new IOException("The application executable was not present in the installer payload.");

                string programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "OSC Stats");
                Directory.CreateDirectory(programs);
                CreateShortcut(Path.Combine(programs, "OSC Stats.lnk"), exe, target);
                if (desktop.Checked) CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "OSC Stats.lnk"), exe, target);

                string lhmNote = "";
                if (lhm.Checked && lhm.Enabled && Lhm.Find() == null)
                {
                    SetStatus("Installing LibreHardwareMonitor…");
                    string error = Lhm.Install();
                    lhmNote = error == null ? "\n\nLibreHardwareMonitor was installed too. OSC Stats turns on its sensor server and starts it (Windows asks for administrator permission)."
                        : "\n\nLibreHardwareMonitor wasn't installed (" + error + "). You can install it later from OSC Stats' Options.";
                }
                status.Text = "Installed successfully"; UseWaitCursor = false;
                if (PromptDialog.Ask(this, "OSC Stats installed", "OSC Stats " + Program.VersionText + " was installed to:\n\n" + target + lhmNote + "\n\nLaunch it now?", "Yes", "No") == 0)
                    Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = target });
                Close();
            }
            catch (Exception e)
            {
                UseWaitCursor = false; status.Text = "Installation failed"; install.Enabled = cancel.Enabled = true;
                MessageBox.Show("OSC Stats couldn't be installed:\n\n" + e.Message, "Installation failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        void SetStatus(string text) { status.Text = text; Application.DoEvents(); }

        // OSC Stats must not be running while its files are replaced. Asks first; false = the user said no
        // (or it couldn't be closed), and nothing is installed.
        bool CloseRunningApp()
        {
            Process[] running = Process.GetProcessesByName("OscStats");
            try
            {
                if (running.Length == 0) return true;
                if (PromptDialog.Ask(this, "OSC Stats is running",
                    "OSC Stats is open right now. It has to be closed before its files can be updated.\n\n" +
                    "Close OSC Stats and continue? Your settings and keybinds are kept.", "Close and install", "Cancel") != 0)
                    return false;
                UseWaitCursor = true; SetStatus("Closing OSC Stats…");
                // politely first (it saves its settings on exit), then end it
                foreach (Process p in running) try { p.CloseMainWindow(); } catch { }
                foreach (Process p in running)
                {
                    try
                    {
                        if (!p.WaitForExit(6000)) { p.Kill(); p.WaitForExit(5000); }
                    }
                    catch (InvalidOperationException) { }   // already gone
                    catch (System.ComponentModel.Win32Exception) { }
                }
                UseWaitCursor = false;
                foreach (Process p in running)
                {
                    bool exited;
                    try { exited = p.HasExited; } catch { exited = true; }
                    if (!exited)
                    {
                        MessageBox.Show(this, "OSC Stats couldn't be closed. Close it yourself (including from the system tray) and run Setup again.",
                            "OSC Stats is still running", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return false;
                    }
                }
                Thread.Sleep(500);   // let Windows release its files
                return true;
            }
            finally { foreach (Process p in running) p.Dispose(); }
        }

        // User files that are never replaced: settings always, keybinds once they exist.
        static bool IsUserConfig(string name)
        {
            return string.Equals(name, "config.json", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "config.json.bak", StringComparison.OrdinalIgnoreCase);
        }

        static bool IsBinding(string name)
        {
            return string.Equals(name, "actions.json", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(@"bindings\", StringComparison.OrdinalIgnoreCase);
        }

        // Unpacks the app. Each file is written next to its place, checked against the installer's SHA-256 and only
        // then moved in, so a failed copy never leaves a broken file. All files are checked once more at the end.
        // Returns the number of verified files.
        static int ExtractPayload(string target, Action<string> progress)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            var expected = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            using (Stream payload = asm.GetManifestResourceStream("OscStats.Payload.zip"))
            {
                if (payload == null) throw new IOException("Installer payload is missing.");
                using (ZipArchive zip = new ZipArchive(payload, ZipArchiveMode.Read))
                {
                    string root = Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    int done = 0, total = zip.Entries.Count;
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        done++;
                        string name = entry.FullName.Replace('/', '\\');
                        int slash = name.IndexOf('\\');
                        if (slash >= 0) name = name.Substring(slash + 1); // strip the portable zip's "OSC Stats" folder
                        if (string.IsNullOrEmpty(name) || IsUserConfig(name)) continue;
                        string output = Path.GetFullPath(Path.Combine(target, name));
                        if (!output.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("Unsafe path in installer payload.");
                        if (IsBinding(name) && File.Exists(output)) continue;   // your keybinds stay
                        if (entry.FullName.EndsWith("/")) { Directory.CreateDirectory(output); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(output));
                        progress("Installing " + done + " of " + total + "…");
                        byte[] hash;
                        using (Stream input = entry.Open())
                        using (var sha = SHA256.Create())
                        using (var buffer = new MemoryStream())
                        {
                            input.CopyTo(buffer);
                            byte[] data = buffer.ToArray();
                            hash = sha.ComputeHash(data);
                            WriteVerified(output, data, hash, name);
                        }
                        expected[output] = hash;
                    }
                }
            }
            // final check of everything that was installed
            progress("Checking files…");
            var bad = new List<string>();
            foreach (KeyValuePair<string, byte[]> file in expected)
                if (!File.Exists(file.Key) || !Same(HashFile(file.Key), file.Value)) bad.Add(file.Key.Substring(target.Length).TrimStart('\\'));
            if (bad.Count > 0)
                throw new IOException("These files didn't match after installing (another program may have changed them):\n" +
                    string.Join("\n", bad.ToArray()) + "\n\nRun Setup again.");
            return expected.Count;
        }

        // Write to a temporary file beside the target, check its hash, then swap it in. Retries while the old file is
        // still locked (an app that is just closing).
        static void WriteVerified(string output, byte[] data, byte[] hash, string name)
        {
            string temp = output + ".oscstats-new";
            Exception last = null;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    File.WriteAllBytes(temp, data);
                    if (!Same(HashFile(temp), hash)) throw new IOException(name + " was not written correctly.");
                    if (File.Exists(output)) File.Delete(output);
                    File.Move(temp, output);
                    if (!Same(HashFile(output), hash)) throw new IOException(name + " doesn't match after installing.");
                    return;
                }
                catch (IOException e) { last = e; }
                catch (UnauthorizedAccessException e) { last = e; }
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                Thread.Sleep(400 * (attempt + 1));
            }
            throw new IOException("Couldn't install " + name + ": " + (last == null ? "unknown error" : last.Message));
        }

        static byte[] HashFile(string path)
        {
            using (var sha = SHA256.Create())
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                return sha.ComputeHash(file);
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static void CreateShortcut(string shortcutPath, string exe, string workingDirectory)
        {
            Type type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return;
            object shell = null, shortcut = null;
            try
            {
                shell = Activator.CreateInstance(type);
                shortcut = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
                Type st = shortcut.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { exe });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDirectory });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { exe + ",0" });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "OSC Stats" });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            finally
            {
                if (shortcut != null && Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
                if (shell != null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && setupIcon != null) { setupIcon.Dispose(); setupIcon = null; }
            base.Dispose(disposing);
        }
    }
}
