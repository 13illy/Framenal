// Framenal for Linux: update prompts. Mirrors src/UpdatePrompt.cs on Windows; the check itself is
// src/Updater.cs. A copy installed by install.sh updates itself in place (download, check the SHA-256,
// run its own install.sh on the download, restart). Any other copy points at the release page and the install command.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Framenal
{
    partial class MainWindow
    {
        TextBlock versionLink;
        ReleaseInfo pendingUpdate;
        bool checkingUpdates;
        bool dialogOpen;

        Control BuildVersionLink()
        {
            versionLink = Ui.Label("", Ui.Dim);
            versionLink.Cursor = new Cursor(StandardCursorType.Hand);
            versionLink.Margin = new Thickness(16, 0, 0, 10);
            versionLink.PointerReleased += delegate
            {
                if (pendingUpdate != null) ShowUpdate(pendingUpdate);
                else CheckForUpdates(true);
            };
            versionLink.PointerEntered += delegate { versionLink.Foreground = Ui.B(pendingUpdate != null ? Ui.AmberHover : Ui.Muted); };
            versionLink.PointerExited += delegate { versionLink.Foreground = Ui.B(pendingUpdate != null ? Ui.Amber : Ui.Dim); };
            SetVersionText(UpdateCheck.Idle);
            ToolTip.SetTip(versionLink, UpdateCheck.IdleTip);
            return versionLink;
        }

        void SetVersionText(string text)
        {
            versionLink.Text = text;
            versionLink.Foreground = Ui.B(pendingUpdate != null ? Ui.Amber : Ui.Dim);
        }

        // manual: the user clicked, so report "up to date" and errors, and ignore a skipped version.
        void CheckForUpdates(bool manual)
        {
            if (checkingUpdates) return;
            checkingUpdates = true;
            if (manual) SetVersionText(UpdateCheck.Checking);
            Task.Run(delegate
            {
                ReleaseInfo latest = null;
                Exception error = null;
                try { latest = Updater.FetchLatest(); }
                catch (Exception ex) { error = ex; }
                Dispatcher.UIThread.Post(delegate { UpdateCheckDone(latest, error, manual); });
            });
        }

        void UpdateCheckDone(ReleaseInfo latest, Exception error, bool manual)
        {
            checkingUpdates = false;
            var r = UpdateCheck.Decide(latest, error, manual, settings.SkippedVersion);
            pendingUpdate = r.Pending;
            SetVersionText(r.LinkText);
            if (r.Tip != null) ToolTip.SetTip(versionLink, r.Tip);
            if (r.Message != null) Append(r.Message, Ui.Of(r.MessageTone));
            // Don't pile a dialog on top of the setup wizard or another window; the link stays lit instead.
            if (r.Offer && (manual || !dialogOpen)) ShowUpdate(latest);
        }

        async void ShowUpdate(ReleaseInfo release)
        {
            if (dialogOpen) return;
            dialogOpen = true;
            var dlg = new UpdateWindow(release) { Icon = Icon };
            await dlg.ShowDialog(this);
            dialogOpen = false;
            if (dlg.Result == UpdateWindow.Outcome.Skip)
            {
                settings.SkippedVersion = release.Version;
                SaveSettings();
            }
            else if (dlg.Result == UpdateWindow.Outcome.Updated)
            {
                // The new version is in place: start it and get out of its way.
                SaveSettings();
                var err = SelfUpdate.Relaunch();
                if (err != null) Append(L.F("Updated, but couldn't restart Framenal: {0}", err) + "\n" + L.T("Open it again from your app menu.") + "\n", Ui.ErrText);
                else Close();
            }
        }
    }

    class UpdateWindow : Window
    {
        public enum Outcome { Later, Skip, Updated }
        public Outcome Result { get; private set; }

        readonly ReleaseInfo release;
        readonly FlatButton updateBtn, laterBtn, skipBtn;
        readonly TextBlock status;
        bool busy;

        public UpdateWindow(ReleaseInfo release)
        {
            this.release = release;
            Title = L.T("Framenal update");
            Width = 620;
            Height = 470;
            CanResize = false;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Ui.B(Ui.Bg);
            FontFamily = Ui.Font;
            FontSize = Ui.UiSize;
            if (L.Rtl) FlowDirection = FlowDirection.RightToLeft;

            bool inPlace = SelfUpdate.CanUpdateInPlace && !string.IsNullOrEmpty(release.AssetUrl);

            var title = Ui.Label(L.F("Framenal {0} is available", release.Version), Ui.Amber, true, Ui.TitleSize);
            var sub = Ui.Label(L.F("You have {0}. Your settings and quick commands are kept.", AppVersion.Current), Ui.Muted);
            sub.Margin = new Thickness(0, 8, 0, 22);
            var notesLabel = Ui.Label(L.T("WHAT'S NEW"), Ui.Muted, true);
            notesLabel.Margin = new Thickness(0, 0, 0, 8);

            var notes = new SelectableTextBlock
            {
                Text = string.IsNullOrEmpty((release.Notes ?? "").Trim()) ? L.T("No release notes.") : release.Notes.Replace("\r\n", "\n").Trim(),
                TextWrapping = TextWrapping.Wrap,
                FlowDirection = FlowDirection.LeftToRight, // release notes are in English
                Foreground = Ui.B(Ui.Text),
                SelectionBrush = Ui.B(Ui.LineAccent),
            };
            var notesBox = new Border
            {
                BorderBrush = Ui.B(Ui.Line),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 4, 10),
                Child = new ScrollViewer { Content = notes, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
            };

            var page = Ui.Label(L.T("See the release on GitHub"), Ui.Dim);
            page.Cursor = new Cursor(StandardCursorType.Hand);
            page.PointerReleased += delegate { Shell.Open(release.PageUrl); };
            page.PointerEntered += delegate { page.Foreground = Ui.B(Ui.Muted); };
            page.PointerExited += delegate { page.Foreground = Ui.B(Ui.Dim); };

            status = Ui.Label("", Ui.Muted);
            status.TextWrapping = TextWrapping.Wrap;
            status.HorizontalAlignment = HorizontalAlignment.Right;
            status.TextAlignment = TextAlignment.Right;
            status.MaxWidth = 380;
            if (!inPlace)
            {
                // Not installed by install.sh (or no Linux download in this release): say how to update.
                status.Text = L.T("To update, run in a terminal:");
            }

            var under = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 10, 0, 0) };
            Grid.SetColumn(status, 1);
            under.Children.Add(page);
            under.Children.Add(status);

            var body = new DockPanel { Margin = new Thickness(24, 22, 24, 12) };
            foreach (var c in new Control[] { title, sub, notesLabel }) { DockPanel.SetDock(c, Dock.Top); body.Children.Add(c); }
            DockPanel.SetDock(under, Dock.Bottom);
            body.Children.Add(under);
            if (!inPlace)
            {
                var cmd = new SelectableTextBlock
                {
                    Text = Installer.Command,
                    Foreground = Ui.B(Ui.Text),
                    FontSize = Ui.UiSize - 1,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 6, 0, 0),
                    SelectionBrush = Ui.B(Ui.LineAccent),
                };
                DockPanel.SetDock(cmd, Dock.Bottom);
                body.Children.Add(cmd);
            }
            body.Children.Add(notesBox);

            updateBtn = new FlatButton(L.T(inPlace ? "UPDATE NOW" : "OPEN DOWNLOAD PAGE"), true);
            laterBtn = new FlatButton(L.T("Later"), false) { Margin = new Thickness(0, 0, 8, 0) };
            skipBtn = new FlatButton(L.T("Skip this version"), false);
            updateBtn.Click += delegate { if (inPlace) StartUpdate(); else { Shell.Open(release.PageUrl); Close(); } };
            laterBtn.Click += delegate { Close(); };
            skipBtn.Click += delegate { Result = Outcome.Skip; Close(); };
            var navGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), Margin = new Thickness(24, 0) };
            Grid.SetColumn(laterBtn, 2);
            Grid.SetColumn(updateBtn, 3);
            navGrid.Children.Add(skipBtn);
            navGrid.Children.Add(laterBtn);
            navGrid.Children.Add(updateBtn);
            var nav = new DockPanel { Height = 64 };
            nav.Children.Add(Ui.Rule(Ui.Line, Dock.Top));
            nav.Children.Add(navGrid);
            DockPanel.SetDock(nav, Dock.Bottom);

            var root = new DockPanel();
            root.Children.Add(nav);
            root.Children.Add(body);
            Content = root;

            Closing += delegate(object s, WindowClosingEventArgs e) { if (busy) e.Cancel = true; };
        }

        void StartUpdate()
        {
            busy = true;
            updateBtn.IsEnabled = laterBtn.IsEnabled = skipBtn.IsEnabled = false;
            ShowStatus(L.T("Downloading..."), Ui.Muted);
            Task.Run(delegate
            {
                try
                {
                    string path = Updater.Download(release, delegate(int pct)
                    {
                        if (pct >= 0) ShowStatus(L.T("Downloading...") + " " + pct + "%", Ui.Muted);
                    });
                    ShowStatus(L.T("Installing..."), Ui.Muted);
                    SelfUpdate.Install(path);
                    try { File.Delete(path); } catch { }
                    Dispatcher.UIThread.Post(delegate { busy = false; Result = Outcome.Updated; Close(); });
                }
                catch (Exception ex)
                {
                    ShowStatus(L.F("Update failed: {0}", ex.Message), Ui.ErrText);
                    Dispatcher.UIThread.Post(delegate
                    {
                        busy = false;
                        updateBtn.IsEnabled = laterBtn.IsEnabled = skipBtn.IsEnabled = true;
                    });
                }
            });
        }

        void ShowStatus(string text, Color color)
        {
            Dispatcher.UIThread.Post(delegate { status.Foreground = Ui.B(color); status.Text = text; });
        }
    }

    static class Installer
    {
        public const string Command = "curl -fsSL https://raw.githubusercontent.com/" + Updater.Repo + "/main/install.sh | bash";
    }

    // Updates a copy that install.sh put in place (it marks it with a file, so a copy someone unpacked by hand
    // is never moved around) by running that copy's install.sh on the new release's tarball.
    static class SelfUpdate
    {
        public const string Marker = ".installed-by-install-sh";

        static string Dir { get { return AppInfo.InstallDir.TrimEnd('/'); } }

        public static bool CanUpdateInPlace
        {
            get
            {
                if (!Os.IsUnix) return false;
                try
                {
                    if (!File.Exists(Path.Combine(Dir, Marker)) || !File.Exists(Path.Combine(Dir, "install.sh"))) return false;
                    // The parent must be writable, since the folder is swapped for the new one.
                    var probe = Path.Combine(Path.GetDirectoryName(Dir), ".framenal-write-test");
                    File.WriteAllText(probe, "");
                    File.Delete(probe);
                    return true;
                }
                catch { return false; }
            }
        }

        // Leftover from an update that was cut off, removed on the next start.
        public static void CleanUpOld()
        {
            try { if (Directory.Exists(Dir + ".old")) Directory.Delete(Dir + ".old", true); } catch { }
            try { if (Directory.Exists(Dir + ".new")) Directory.Delete(Dir + ".new", true); } catch { }
        }

        // The download is already checked against the release's SHA-256 (Updater.Download), so install.sh
        // skips its own check. It also refreshes the app menu entry and icon. Throws with its output if it fails.
        public static void Install(string tarGz)
        {
            var psi = new ProcessStartInfo("bash") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in new[] { Path.Combine(Dir, "install.sh"), "--file", tarGz }) psi.ArgumentList.Add(a);
            using (var p = Process.Start(psi))
            {
                var err = p.StandardError.ReadToEndAsync();
                string output = p.StandardOutput.ReadToEnd() + err.Result;
                p.WaitForExit();
                if (p.ExitCode == 0) return;
                var lines = Ssh.AnsiCodes.Replace(output, "").Trim().Split('\n');
                throw new InvalidOperationException("install.sh exit " + p.ExitCode + ": " + string.Join("\n", lines.Skip(Math.Max(0, lines.Length - 4))));
            }
        }

        // Starts the (new) program. Returns null, or why it couldn't.
        public static string Relaunch()
        {
            try
            {
                using (Process.Start(new ProcessStartInfo(Path.Combine(Dir, "framenal")) { UseShellExecute = false })) { }
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }
    }
}
