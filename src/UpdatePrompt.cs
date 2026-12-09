// Framenal update prompts: checks for a newer release when the app opens, offers it in a dialog,
// and shows the current version (with a "check for updates" link) under the quick commands.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Framenal
{
    partial class MainForm
    {
        // Saved in settings.txt
        bool autoUpdateCheck = true;  // updates=off turns the check on open off
        string skippedVersion = "";   // skip=<version> silences the prompt for that one version

        Label versionLink;
        ReleaseInfo pendingUpdate;
        bool checkingUpdates;

        Label BuildVersionLink()
        {
            versionLink = new Label();
            versionLink.AutoSize = false;
            versionLink.Size = new Size(230, 20);
            versionLink.Font = Theme.Ui;
            versionLink.ForeColor = Theme.Dim;
            versionLink.Cursor = Cursors.Hand;
            versionLink.Click += delegate
            {
                if (pendingUpdate != null) ShowUpdate(pendingUpdate);
                else CheckForUpdates(true);
            };
            versionLink.MouseEnter += delegate { versionLink.ForeColor = pendingUpdate != null ? Theme.AmberHover : Theme.Muted; };
            versionLink.MouseLeave += delegate { versionLink.ForeColor = pendingUpdate != null ? Theme.Amber : Theme.Dim; };
            SetVersionText("v" + AppVersion.Current + "  \u00b7  check for updates");
            tips.SetToolTip(versionLink, "Framenal " + AppVersion.Current + ". Click to check for a newer version.");
            return versionLink;
        }

        void SetVersionText(string text)
        {
            if (versionLink == null) return;
            if (versionLink.InvokeRequired) { versionLink.BeginInvoke(new Action<string>(SetVersionText), text); return; }
            versionLink.Text = text;
            versionLink.ForeColor = pendingUpdate != null ? Theme.Amber : Theme.Dim;
        }

        // manual: the user clicked, so report "up to date" and errors, and ignore a skipped version.
        void CheckForUpdates(bool manual)
        {
            if (checkingUpdates) return;
            checkingUpdates = true;
            if (manual) SetVersionText("v" + AppVersion.Current + "  \u00b7  checking...");
            var t = new Thread(delegate()
            {
                ReleaseInfo latest = null;
                Exception error = null;
                try { latest = Updater.FetchLatest(); }
                catch (Exception ex) { error = ex; }
                try { BeginInvoke(new Action(delegate { UpdateCheckDone(latest, error, manual); })); }
                catch { checkingUpdates = false; } // window already closed
            });
            t.IsBackground = true;
            t.Start();
        }

        void UpdateCheckDone(ReleaseInfo latest, Exception error, bool manual)
        {
            checkingUpdates = false;
            if (error != null || latest == null)
            {
                SetVersionText("v" + AppVersion.Current + "  \u00b7  check for updates");
                if (manual)
                    Append("\nCouldn't check for updates: " + (error != null ? error.Message : "no reply") +
                           "\nYou can also look at " + Updater.ReleasesPage + "\n", Theme.ErrText);
                return;
            }
            if (!Updater.IsNewer(latest.Version))
            {
                pendingUpdate = null;
                SetVersionText("v" + AppVersion.Current + "  \u00b7  up to date");
                if (manual) Append("\nFramenal " + AppVersion.Current + " is the latest version.\n", Theme.Muted);
                return;
            }

            pendingUpdate = latest;
            SetVersionText("Update to " + latest.Version + " available");
            tips.SetToolTip(versionLink, "Framenal " + latest.Version + " is out (you have " + AppVersion.Current + "). Click to see what's new.");
            bool skipped = !manual && string.Equals(skippedVersion, latest.Version, StringComparison.OrdinalIgnoreCase);
            if (skipped) return;
            Append("\nFramenal " + latest.Version + " is available (you have " + AppVersion.Current + ").\n", Theme.Amber);
            // Don't pile a dialog on top of the setup wizard or another window; the link stays lit instead.
            if (manual || OwnedForms.Length == 0) ShowUpdate(latest);
        }

        void ShowUpdate(ReleaseInfo release)
        {
            using (var dlg = new UpdateDialog(release))
            {
                dlg.Icon = Icon;
                var result = dlg.ShowDialog(this);
                if (result == DialogResult.Ignore)
                {
                    skippedVersion = release.Version;
                    SaveSettings();
                }
                else if (result == DialogResult.OK)
                {
                    // The installer is running and will replace this exe; get out of its way.
                    Close();
                }
            }
        }
    }

    class UpdateDialog : Form
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        readonly ReleaseInfo release;
        readonly FlatButton updateBtn, laterBtn, skipBtn;
        readonly Label status;
        volatile bool busy;

        public UpdateDialog(ReleaseInfo release)
        {
            this.release = release;
            Text = "Framenal update";
            ClientSize = new Size(620, 460);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Ui;

            var title = new Label { AutoSize = true, Font = Theme.Title, ForeColor = Theme.Amber, Location = new Point(24, 22),
                                    Text = "Framenal " + release.Version + " is available" };
            var sub = new Label { AutoSize = true, ForeColor = Theme.Muted, Location = new Point(24, 52),
                                  Text = "You have " + AppVersion.Current + ". Your settings and quick commands are kept." };
            var notesLabel = new Label { AutoSize = true, Font = Theme.UiBold, ForeColor = Theme.Muted, Location = new Point(24, 92), Text = "WHAT'S NEW" };

            var notesHolder = new BufferedPanel { Location = new Point(24, 116), Size = new Size(572, 236), Padding = new Padding(12, 10, 4, 10) };
            notesHolder.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var p = new Pen(Theme.Line)) e.Graphics.DrawRectangle(p, 0, 0, notesHolder.Width - 1, notesHolder.Height - 1);
            };
            var notes = new RichTextBox
            {
                Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Theme.Bg,
                ForeColor = Theme.Text, Font = Theme.Ui, DetectUrls = false, TabStop = false,
                Text = string.IsNullOrEmpty(release.Notes.Trim()) ? "No release notes." : release.Notes.Replace("\r\n", "\n").Trim()
            };
            notes.HandleCreated += delegate { try { SetWindowTheme(notes.Handle, "DarkMode_Explorer", null); } catch { } };
            notesHolder.Controls.Add(notes);

            var page = new Label { AutoSize = true, ForeColor = Theme.Dim, Cursor = Cursors.Hand, Location = new Point(24, 362),
                                   Text = "See the release on GitHub" };
            page.Click += delegate { OpenUrl(release.PageUrl); };
            page.MouseEnter += delegate { page.ForeColor = Theme.Muted; };
            page.MouseLeave += delegate { page.ForeColor = Theme.Dim; };

            status = new Label { AutoSize = false, ForeColor = Theme.Muted, Location = new Point(250, 360), Size = new Size(346, 20),
                                 TextAlign = ContentAlignment.MiddleRight };

            var nav = new BufferedPanel { Dock = DockStyle.Bottom, Height = 64 };
            nav.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, 0, nav.Width, 0);
            };
            bool canInstall = !string.IsNullOrEmpty(release.AssetUrl);
            updateBtn = new FlatButton(canInstall ? "UPDATE NOW" : "OPEN DOWNLOAD PAGE", true);
            laterBtn = new FlatButton("Later", false);
            skipBtn = new FlatButton("Skip this version", false);
            int by = (nav.Height - 32) / 2;
            updateBtn.Location = new Point(ClientSize.Width - 24 - updateBtn.Width, by);
            laterBtn.Location = new Point(updateBtn.Left - 8 - laterBtn.Width, by);
            skipBtn.Location = new Point(24, by);
            updateBtn.Click += delegate { if (canInstall) StartUpdate(); else { OpenUrl(release.PageUrl); DialogResult = DialogResult.Cancel; } };
            laterBtn.Click += delegate { DialogResult = DialogResult.Cancel; };
            skipBtn.Click += delegate { DialogResult = DialogResult.Ignore; };
            nav.Controls.Add(updateBtn);
            nav.Controls.Add(laterBtn);
            nav.Controls.Add(skipBtn);

            Controls.Add(title);
            Controls.Add(sub);
            Controls.Add(notesLabel);
            Controls.Add(notesHolder);
            Controls.Add(status);
            Controls.Add(page);
            Controls.Add(nav);
            page.BringToFront();
            AcceptButton = null;
            FormClosing += delegate(object s, FormClosingEventArgs e) { if (busy) e.Cancel = true; };
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string appName, string idList);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int on = 1;
            try { if (DwmSetWindowAttribute(Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref on, 4); }
            catch { }
        }

        void StartUpdate()
        {
            busy = true;
            updateBtn.Enabled = laterBtn.Enabled = skipBtn.Enabled = false;
            ShowStatus("Downloading...", Theme.Muted);
            var t = new Thread(delegate()
            {
                try
                {
                    string path = Updater.Download(release, delegate(int pct)
                    {
                        if (pct >= 0) ShowStatus("Downloading... " + pct + "%", Theme.Muted);
                    });
                    ShowStatus("Starting the installer...", Theme.Muted);
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                    Finish(DialogResult.OK);
                }
                catch (Exception ex)
                {
                    ShowStatus("Update failed: " + ex.Message, Theme.ErrText);
                    Finish(DialogResult.None);
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        void ShowStatus(string text, Color color)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke(new Action<string, Color>(ShowStatus), text, color); } catch { } return; }
            status.ForeColor = color;
            status.Text = text;
        }

        void Finish(DialogResult result)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke(new Action<DialogResult>(Finish), result); } catch { } return; }
            busy = false;
            if (result == DialogResult.None)
            {
                updateBtn.Enabled = laterBtn.Enabled = skipBtn.Enabled = true;
                return;
            }
            DialogResult = result;
        }

        static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }
    }
}
