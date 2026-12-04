// Small per-user installer for OSC Stats 1.3. Installs without elevation into LocalAppData. (C# 5)
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

[assembly: AssemblyVersion(OscStatsSetup.Program.Version + ".0")]
[assembly: AssemblyFileVersion(OscStatsSetup.Program.Version + ".0")]

namespace OscStatsSetup
{
    static class Program
    {
        internal const string Version = "1.3.6";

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

    sealed class SetupForm : Form
    {
        readonly Label status = new Label();
        readonly Button install = new Button(), cancel = new Button();
        readonly CheckBox desktop = new CheckBox();
        Icon setupIcon;

        public SetupForm()
        {
            Text = "OSC Stats " + Program.VersionText + " Setup";
            ClientSize = new Size(560, 300); MinimumSize = MaximumSize = Size;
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
            // Keep the status label clear of the action buttons. WinForms labels paint their full
            // bounds, so an overlapping transparent-looking label can cover the button text.
            status.Text = "Ready to install"; status.AutoSize = false; status.Size = new Size(250, 38); status.Location = new Point(31, 221); status.TextAlign = ContentAlignment.MiddleLeft; status.ForeColor = Color.FromArgb(160, 174, 182);
            install.Text = "Install"; install.Size = new Size(105, 38); install.Location = new Point(307, 221); install.FlatStyle = FlatStyle.Flat; install.BackColor = Color.FromArgb(45, 212, 191); install.ForeColor = Color.FromArgb(14, 19, 22); install.Font = new Font("Segoe UI Semibold", 10f);
            cancel.Text = "Cancel"; cancel.Size = new Size(105, 38); cancel.Location = new Point(421, 221); cancel.FlatStyle = FlatStyle.Flat; cancel.ForeColor = ForeColor;
            install.Click += delegate { Install(); }; cancel.Click += delegate { Close(); };
            Controls.AddRange(new Control[] { title, desc, pathTitle, path, desktop, status, install, cancel });
            AcceptButton = install; CancelButton = cancel;
        }

        void Install()
        {
            install.Enabled = cancel.Enabled = false; UseWaitCursor = true; status.Text = "Installing…"; Application.DoEvents();
            try
            {
                string target = Program.InstallDir;
                Directory.CreateDirectory(target);
                ExtractPayload(target);
                string exe = Path.Combine(target, "OscStats.exe");
                if (!File.Exists(exe)) throw new IOException("The application executable was not present in the installer payload.");

                string programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "OSC Stats");
                Directory.CreateDirectory(programs);
                CreateShortcut(Path.Combine(programs, "OSC Stats.lnk"), exe, target);
                if (desktop.Checked) CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "OSC Stats.lnk"), exe, target);

                status.Text = "Installed successfully"; UseWaitCursor = false;
                if (MessageBox.Show("OSC Stats " + Program.VersionText + " was installed to:\n\n" + target + "\n\nLaunch it now?", "OSC Stats installed", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = target });
                Close();
            }
            catch (Exception e)
            {
                UseWaitCursor = false; status.Text = "Installation failed"; install.Enabled = cancel.Enabled = true;
                MessageBox.Show("OSC Stats couldn't be installed:\n\n" + e.Message, "Installation failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        static void ExtractPayload(string target)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream payload = asm.GetManifestResourceStream("OscStats.Payload.zip"))
            {
                if (payload == null) throw new IOException("Installer payload is missing.");
                using (ZipArchive zip = new ZipArchive(payload, ZipArchiveMode.Read))
                {
                    string root = Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        string name = entry.FullName.Replace('/', '\\');
                        int slash = name.IndexOf('\\');
                        if (slash >= 0) name = name.Substring(slash + 1); // strip the portable zip's "OSC Stats" folder
                        if (string.IsNullOrEmpty(name)) continue;
                        if (string.Equals(name, "config.json", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(name, "config.json.bak", StringComparison.OrdinalIgnoreCase)) continue;
                        string output = Path.GetFullPath(Path.Combine(target, name));
                        if (!output.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("Unsafe path in installer payload.");
                        bool binding = string.Equals(name, "actions.json", StringComparison.OrdinalIgnoreCase) ||
                            name.StartsWith(@"bindings\", StringComparison.OrdinalIgnoreCase);
                        if (binding && File.Exists(output)) continue;
                        if (entry.FullName.EndsWith("/")) { Directory.CreateDirectory(output); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(output));
                        using (Stream input = entry.Open())
                        using (FileStream file = new FileStream(output, binding ? FileMode.CreateNew : FileMode.Create, FileAccess.Write, FileShare.None))
                            input.CopyTo(file);
                    }
                }
            }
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
