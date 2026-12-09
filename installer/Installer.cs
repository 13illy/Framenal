// Framenal installer / uninstaller.
// Installs for the current Windows user only (no admin): %LOCALAPPDATA%\Programs\Framenal,
// a Start menu shortcut, and an entry in Settings > Apps > Installed apps.
// Run with /uninstall to remove it (that's what the Installed apps entry does).
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Framenal Setup")]
[assembly: AssemblyProduct("Framenal")]
[assembly: AssemblyDescription("Installs Framenal")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace Framenal.Setup
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool uninstall = args.Any(a => a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase));
            Application.Run(new SetupForm(uninstall));

            // The uninstaller can't delete itself while it runs, so a hidden cmd removes the folder
            // a couple of seconds after this process exits (started from Temp so it doesn't hold the folder).
            if (PendingFolderDelete != null)
            {
                try
                {
                    var psi = new ProcessStartInfo("cmd.exe",
                        "/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"" + PendingFolderDelete + "\"");
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    psi.WorkingDirectory = Path.GetTempPath();
                    Process.Start(psi);
                }
                catch { }
            }
            return 0;
        }

        public static string PendingFolderDelete;
    }

    static class Product
    {
        public const string Name = "Framenal";
        public const string Version = "1.0.0";
        public const string Publisher = "Framenal";
        public const string ExeName = "Framenal.exe";
        public const string UninstallerName = "Uninstall Framenal.exe";
        public const string RegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Framenal";

        public static string InstallDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name); }
        }
        public static string StartMenuShortcut
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk"); }
        }
        public static string DesktopShortcut
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk"); }
        }
        public static bool IsInstalled
        {
            get { return File.Exists(Path.Combine(InstallDir, ExeName)); }
        }
    }

    class SetupForm : Form
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        readonly bool uninstallMode;
        Image logo;
        FlowLayoutPanel content;
        BufferedPanel nav;
        FlatButton primaryBtn, cancelBtn;
        CheckBox desktopBox, launchBox;
        string mode = "start"; // start, busy, done, failed

        public SetupForm(bool uninstall)
        {
            uninstallMode = uninstall;
            Text = uninstall ? "Uninstall Framenal" : "Framenal Setup";
            ClientSize = new Size(660, 500);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Ui;

            var asm = Assembly.GetExecutingAssembly();
            try
            {
                using (var s = asm.GetManifestResourceStream("Framenal.ico")) if (s != null) Icon = new Icon(s);
                using (var s = asm.GetManifestResourceStream("logo.png")) if (s != null) logo = new Bitmap(Image.FromStream(s));
            }
            catch { }

            var header = new BufferedPanel { Dock = DockStyle.Top, Height = 76 };
            header.Paint += delegate(object sender, PaintEventArgs e)
            {
                var g = e.Graphics;
                if (logo != null)
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(logo, new Rectangle(20, 15, 46, 46));
                }
                var vc = TextFormatFlags.VerticalCenter | TextFormatFlags.Left;
                TextRenderer.DrawText(g, "FRAMENAL", Theme.Title, new Rectangle(78, 0, 200, header.Height), Theme.Text, vc);
                int w = TextRenderer.MeasureText("FRAMENAL", Theme.Title).Width;
                TextRenderer.DrawText(g, uninstallMode ? "UNINSTALL" : "SETUP  " + Product.Version, Theme.Ui,
                    new Rectangle(78 + w + 8, 0, 200, header.Height), Theme.Muted, vc);
                using (var p = new Pen(Theme.Line)) g.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1);
            };

            nav = new BufferedPanel { Dock = DockStyle.Bottom, Height = 62 };
            nav.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, 0, nav.Width, 0);
            };
            primaryBtn = new FlatButton("INSTALL", true) { Width = 140 };
            primaryBtn.Click += delegate { Primary(); };
            cancelBtn = new FlatButton("Cancel", false) { Width = 100 };
            cancelBtn.Click += delegate { Close(); };
            nav.Controls.Add(primaryBtn);
            nav.Controls.Add(cancelBtn);
            nav.Resize += delegate
            {
                int by = (nav.Height - 32) / 2;
                primaryBtn.Location = new Point(nav.Width - 20 - primaryBtn.Width, by);
                cancelBtn.Location = new Point(primaryBtn.Left - 8 - cancelBtn.Width, by);
            };

            content = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(30, 24, 24, 10)
            };

            Controls.Add(content);
            Controls.Add(nav);
            Controls.Add(header);

            if (uninstallMode) ShowUninstallStart(); else ShowInstallStart();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int on = 1;
            try { if (DwmSetWindowAttribute(Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref on, 4); } catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (mode == "busy") e.Cancel = true; // don't stop halfway through
            base.OnFormClosing(e);
        }

        // ---------- content helpers ----------

        void Clear()
        {
            while (content.Controls.Count > 0) content.Controls[0].Dispose();
        }

        void Heading(string text)
        {
            content.Controls.Add(new Label
            {
                Text = text,
                AutoSize = true,
                Font = new Font("Consolas", 14f, FontStyle.Bold),
                ForeColor = Theme.Text,
                Margin = new Padding(0, 0, 0, 14)
            });
        }

        Label Para(string text, Color color, int gapAfter)
        {
            var l = new Label { Text = text, AutoSize = true, MaximumSize = new Size(590, 0), ForeColor = color, Margin = new Padding(0, 0, 0, gapAfter) };
            content.Controls.Add(l);
            return l;
        }

        CheckBox Check(string text, bool on)
        {
            var cb = new CheckBox
            {
                Text = text,
                AutoSize = true,
                Checked = on,
                ForeColor = Theme.Text,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 4, 0, 4)
            };
            cb.FlatAppearance.BorderColor = Theme.Amber;
            cb.FlatAppearance.CheckedBackColor = Theme.Amber;
            content.Controls.Add(cb);
            return cb;
        }

        void Status(string kind, string text)
        {
            string prefix = kind == "ok" ? "ok    " : kind == "fail" ? "FAIL  " : "...   ";
            Para(prefix + text, kind == "ok" ? Theme.Green : kind == "fail" ? Theme.Red : Theme.Amber, 3);
        }

        void SetButtons(string primary, bool showCancel)
        {
            primaryBtn.Text = primary;
            primaryBtn.Visible = primary != null;
            cancelBtn.Visible = showCancel;
        }

        // ---------- install ----------

        void ShowInstallStart()
        {
            mode = "start";
            Clear();
            bool update = Product.IsInstalled;
            Heading(update ? "Update Framenal" : "Install Framenal");
            Para("Framenal sends commands to your Steam Frame's Linux terminal over SSH, with quick commands, " +
                 "a setup wizard, and a full shell window when you need one.", Theme.Text, 12);
            Para(update
                    ? "Framenal is already installed. Installing again updates it to " + Product.Version + " and keeps your settings and quick commands."
                    : "It installs for your Windows account only, so it doesn't need admin rights.", Theme.Text, 12);
            Para("Install folder:  " + Product.InstallDir, Theme.Muted, 16);
            desktopBox = Check("Add a desktop shortcut", File.Exists(Product.DesktopShortcut));
            launchBox = Check("Open Framenal when setup finishes", true);
            Para("", Theme.Muted, 6);
            Para("Framenal is an independent tool. It isn't made by, endorsed by, or affiliated with Valve.", Theme.Dim, 0);
            SetButtons(update ? "UPDATE" : "INSTALL", true);
        }

        void Primary()
        {
            if (mode == "start") { if (uninstallMode) RunUninstall(); else RunInstall(); }
            else if (mode == "done" || mode == "failed") Close();
        }

        void RunInstall()
        {
            bool wantDesktop = desktopBox.Checked, wantLaunch = launchBox.Checked;
            bool wasInstalled = Product.IsInstalled;
            if (!CloseRunningApp()) return;

            mode = "busy";
            Clear();
            Heading("Installing...");
            SetButtons(null, false);
            Refresh();

            string dir = Product.InstallDir;
            string exe = Path.Combine(dir, Product.ExeName);
            try
            {
                Directory.CreateDirectory(dir);
                // Old copies left by earlier builds.
                TryDelete(Path.Combine(dir, "Framenal.old.exe"));

                WriteResource("Framenal.exe", exe);
                WriteResource("setup-key.ps1", Path.Combine(dir, "setup-key.ps1"));
                string self = Application.ExecutablePath;
                string uninstaller = Path.Combine(dir, Product.UninstallerName);
                if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(uninstaller), StringComparison.OrdinalIgnoreCase))
                    File.Copy(self, uninstaller, true);

                MakeShortcut(Product.StartMenuShortcut, exe, dir, "Send commands to your Steam Frame over SSH");
                if (wantDesktop) MakeShortcut(Product.DesktopShortcut, exe, dir, "Send commands to your Steam Frame over SSH");
                else TryDelete(Product.DesktopShortcut);

                using (var key = Registry.CurrentUser.CreateSubKey(Product.RegKey))
                {
                    key.SetValue("DisplayName", Product.Name);
                    key.SetValue("DisplayVersion", Product.Version);
                    key.SetValue("Publisher", Product.Publisher);
                    key.SetValue("DisplayIcon", exe);
                    key.SetValue("InstallLocation", dir);
                    key.SetValue("UninstallString", "\"" + uninstaller + "\" /uninstall");
                    key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                    key.SetValue("EstimatedSize", (int)(DirSizeBytes(dir) / 1024), RegistryValueKind.DWord);
                    key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                }
            }
            catch (Exception ex)
            {
                mode = "failed";
                Clear();
                Heading("Setup didn't finish");
                Status("fail", ex.Message);
                Para("", Theme.Muted, 4);
                Para("Close Framenal if it's open and run setup again.", Theme.Muted, 0);
                SetButtons("CLOSE", false);
                return;
            }

            mode = "done";
            Clear();
            Heading(wasInstalled ? "Framenal is updated" : "Framenal is installed");
            Status("ok", (wasInstalled ? "Updated to " + Product.Version + " in " : "Installed to ") + dir);
            Status("ok", "Added to the Start menu" + (wantDesktop ? " and the desktop" : ""));
            Status("ok", "Listed in Settings > Apps > Installed apps, where you can uninstall it");
            if (!wasInstalled)
            {
                Para("", Theme.Muted, 6);
                Para("The first time Framenal opens, a short setup walks you through connecting to your headset.", Theme.Muted, 0);
            }
            SetButtons("FINISH", false);
            if (wantLaunch)
            {
                primaryBtn.Click += delegate
                {
                    try { Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = dir }); } catch { }
                };
            }
        }

        void WriteResource(string name, string path)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (s == null) throw new Exception("This setup file is damaged (" + name + " is missing).");
                string tmp = path + ".new";
                using (var f = File.Create(tmp)) s.CopyTo(f);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
        }

        // ---------- uninstall ----------

        void ShowUninstallStart()
        {
            mode = "start";
            Clear();
            Heading("Uninstall Framenal?");
            Para("This removes Framenal, its shortcuts, and its settings and quick commands list from:", Theme.Text, 6);
            Para(Product.InstallDir, Theme.Muted, 14);
            Para("Your SSH key and the \"frame\" shortcut in your SSH settings (.ssh in your user folder) are kept, " +
                 "so other tools, and Framenal if you reinstall it, can still reach the headset. Nothing on the headset is changed.",
                 Theme.Muted, 0);
            SetButtons("UNINSTALL", true);
        }

        void RunUninstall()
        {
            if (!CloseRunningApp()) return;
            mode = "busy";
            Clear();
            Heading("Uninstalling...");
            SetButtons(null, false);
            Refresh();

            string dir = Product.InstallDir;
            TryDelete(Product.StartMenuShortcut);
            TryDelete(Product.DesktopShortcut);
            try { Registry.CurrentUser.DeleteSubKeyTree(Product.RegKey, false); } catch { }

            string self = Path.GetFullPath(Application.ExecutablePath);
            if (Directory.Exists(dir))
            {
                foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    if (!string.Equals(Path.GetFullPath(f), self, StringComparison.OrdinalIgnoreCase)) TryDelete(f);
                // The uninstaller can't delete itself while it runs: remove the folder just after it exits.
                if (self.StartsWith(Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase))
                {
                    Program.PendingFolderDelete = dir;
                }
                else
                {
                    try { Directory.Delete(dir, true); } catch { }
                }
            }

            mode = "done";
            Clear();
            Heading("Framenal is uninstalled");
            Status("ok", "Removed the app, its shortcuts and its settings");
            Status("ok", "Kept your SSH key and SSH settings");
            SetButtons("CLOSE", false);
        }

        // ---------- shared ----------

        // Asks to close Framenal if it's running from the install folder. Returns false to stop.
        bool CloseRunningApp()
        {
            var running = Process.GetProcessesByName("Framenal").Where(p =>
            {
                try { return p.MainModule.FileName.StartsWith(Product.InstallDir, StringComparison.OrdinalIgnoreCase); }
                catch { return true; }
            }).ToList();
            if (running.Count == 0) return true;

            var answer = MessageBox.Show(this, "Framenal is open. Close it to continue?", Text,
                MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
            if (answer != DialogResult.OK) return false;
            foreach (var p in running)
            {
                try
                {
                    p.CloseMainWindow();
                    if (!p.WaitForExit(5000)) { p.Kill(); p.WaitForExit(3000); }
                }
                catch { }
            }
            Thread.Sleep(300);
            return true;
        }

        static void MakeShortcut(string lnk, string target, string workDir, string description)
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(shellType);
            try
            {
                object sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                var t = sc.GetType();
                t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
                t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
                t.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { description });
                t.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { target + ",0" });
                t.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                Marshal.FinalReleaseComObject(sc);
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }

        static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        static long DirSizeBytes(string dir)
        {
            try { return Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length); }
            catch { return 0; }
        }
    }
}
