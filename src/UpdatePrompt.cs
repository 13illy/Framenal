// Framenal update prompts: checks for a newer release when the app opens, offers it in a dialog,
// and shows the current version (with a "check for updates" link) under the quick commands.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace Framenal
{
    partial class MainForm
    {
        Label versionLink;
        ReleaseInfo pendingUpdate;
        bool checkingUpdates;

        Label BuildVersionLink()
        {
            versionLink = new Label();
            versionLink.AutoSize = true; // a fixed 230 px clipped "check for updates" on scaled screens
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
            SetVersionText(UpdateCheck.Idle);
            tips.SetToolTip(versionLink, UpdateCheck.IdleTip);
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
            if (manual) SetVersionText(UpdateCheck.Checking);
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
            var r = UpdateCheck.Decide(latest, error, manual, settings.SkippedVersion);
            pendingUpdate = r.Pending;
            SetVersionText(r.LinkText);
            if (r.Tip != null) tips.SetToolTip(versionLink, r.Tip);
            if (r.Message != null) Append(r.Message, Theme.Of(r.MessageTone));
            // Don't pile a dialog on top of the setup wizard or another window; the link stays lit instead.
            if (r.Offer && (manual || OwnedForms.Length == 0)) ShowUpdate(latest);
        }

        void ShowUpdate(ReleaseInfo release)
        {
            using (var dlg = new UpdateDialog(release))
            {
                dlg.Icon = Icon;
                var result = dlg.ShowDialog(this);
                if (result == DialogResult.Ignore)
                {
                    settings.SkippedVersion = release.Version;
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
        readonly ReleaseInfo release;
        readonly FlatButton updateBtn, laterBtn, skipBtn;
        readonly Label status;
        volatile bool busy;

        public UpdateDialog(ReleaseInfo release)
        {
            this.release = release;
            Text = L.T("Framenal update");
            if (L.Rtl) { RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; }
            ClientSize = new Size(620, 460);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Ui;
            Theme.DarkTitleBar(this);

            var title = new Label { AutoSize = true, Font = Theme.Title, ForeColor = Theme.Amber, Location = new Point(24, 22),
                                    Text = L.F("Framenal {0} is available", release.Version) };
            var sub = new Label { AutoSize = true, ForeColor = Theme.Muted, Location = new Point(24, 52),
                                  Text = L.F("You have {0}. Your settings and quick commands are kept.", AppVersion.Current) };
            var notesLabel = new Label { AutoSize = true, Font = Theme.UiBold, ForeColor = Theme.Muted, Location = new Point(24, 92), Text = L.T("WHAT'S NEW") };

            var notesHolder = new BufferedPanel { Location = new Point(24, 116), Size = new Size(572, 236), Padding = new Padding(12, 10, 4, 10) };
            notesHolder.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var p = new Pen(Theme.Line)) e.Graphics.DrawRectangle(p, 0, 0, notesHolder.Width - 1, notesHolder.Height - 1);
            };
            var notes = new RichTextBox
            {
                Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Theme.Bg,
                ForeColor = Theme.Text, Font = Theme.Ui, DetectUrls = false, TabStop = false, RightToLeft = RightToLeft.No,
                Text = string.IsNullOrEmpty(release.Notes.Trim()) ? L.T("No release notes.") : release.Notes.Replace("\r\n", "\n").Trim()
            };
            Theme.DarkScrollbars(notes);
            notesHolder.Controls.Add(notes);

            var page = new Label { AutoSize = true, ForeColor = Theme.Dim, Cursor = Cursors.Hand, Location = new Point(24, 362),
                                   Text = L.T("See the release on GitHub") };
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
            updateBtn = new FlatButton(L.T(canInstall ? "UPDATE NOW" : "OPEN DOWNLOAD PAGE"), true);
            laterBtn = new FlatButton(L.T("Later"), false);
            skipBtn = new FlatButton(L.T("Skip this version"), false);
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

        void StartUpdate()
        {
            busy = true;
            updateBtn.Enabled = laterBtn.Enabled = skipBtn.Enabled = false;
            ShowStatus(L.T("Downloading..."), Theme.Muted);
            var t = new Thread(delegate()
            {
                try
                {
                    string path = Updater.Download(release, delegate(int pct)
                    {
                        if (pct >= 0) ShowStatus(L.T("Downloading...") + " " + pct + "%", Theme.Muted);
                    });
                    ShowStatus(L.T("Starting the installer..."), Theme.Muted);
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                    Finish(DialogResult.OK);
                }
                catch (Exception ex)
                {
                    ShowStatus(L.F("Update failed: {0}", ex.Message), Theme.ErrText);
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
