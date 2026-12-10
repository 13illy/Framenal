// Framenal for Linux: update prompts. Mirrors src/UpdatePrompt.cs on Windows; the check itself is
// src/Updater.cs. A copy installed by install.sh updates itself in place (download, check the SHA-256,
// swap the folder, restart). Any other copy points at the release page and the install command.
using System;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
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
        // Saved in settings.txt
        bool autoUpdateCheck = true;  // updates=off turns the check on open off
        string skippedVersion = "";   // skip=<version> silences the prompt for that one version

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
            SetVersionText("v" + AppVersion.Current + "  ·  check for updates");
            ToolTip.SetTip(versionLink, "Framenal " + AppVersion.Current + ". Click to check for a newer version.");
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
            if (manual) SetVersionText("v" + AppVersion.Current + "  ·  checking...");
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
            if (error != null || latest == null)
            {
                SetVersionText("v" + AppVersion.Current + "  ·  check for updates");
                if (manual)
                    Append("\nCouldn't check for updates: " + (error != null ? error.Message : "no reply") +
                           "\nYou can also look at " + Updater.ReleasesPage + "\n", Ui.ErrText);
                return;
            }
            if (!Updater.IsNewer(latest.Version))
            {
                pendingUpdate = null;
                SetVersionText("v" + AppVersion.Current + "  ·  up to date");
                if (manual) Append("\nFramenal " + AppVersion.Current + " is the latest version.\n", Ui.Muted);
                return;
            }

            pendingUpdate = latest;
            SetVersionText("Update to " + latest.Version + " available");
            ToolTip.SetTip(versionLink, "Framenal " + latest.Version + " is out (you have " + AppVersion.Current + "). Click to see what's new.");
            bool skipped = !manual && string.Equals(skippedVersion, latest.Version, StringComparison.OrdinalIgnoreCase);
            if (skipped) return;
            Append("\nFramenal " + latest.Version + " is available (you have " + AppVersion.Current + ").\n", Ui.Amber);
            // Don't pile a dialog on top of the setup wizard or another window; the link stays lit instead.
            if (manual || !dialogOpen) ShowUpdate(latest);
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
                skippedVersion = release.Version;
                SaveSettings();
            }
            else if (dlg.Result == UpdateWindow.Outcome.Updated)
            {
                // The new version is in place: start it and get out of its way.
                SaveSettings();
                var err = SelfUpdate.Relaunch();
                if (err != null) Append("Updated, but couldn't restart Framenal: " + err + "\nOpen it again from your app menu.\n", Ui.ErrText);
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
            Title = "Framenal update";
            Width = 620;
            Height = 470;
            CanResize = false;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Ui.B(Ui.Bg);
            FontFamily = Ui.Font;
            FontSize = Ui.UiSize;

            bool inPlace = SelfUpdate.CanUpdateInPlace && !string.IsNullOrEmpty(release.AssetUrl);

            var title = Ui.Label("Framenal " + release.Version + " is available", Ui.Amber, true, Ui.TitleSize);
            var sub = Ui.Label("You have " + AppVersion.Current + ". Your settings and quick commands are kept.", Ui.Muted);
            sub.Margin = new Thickness(0, 8, 0, 22);
            var notesLabel = Ui.Label("WHAT'S NEW", Ui.Muted, true);
            notesLabel.Margin = new Thickness(0, 0, 0, 8);

            var notes = new SelectableTextBlock
            {
                Text = string.IsNullOrEmpty((release.Notes ?? "").Trim()) ? "No release notes." : release.Notes.Replace("\r\n", "\n").Trim(),
                TextWrapping = TextWrapping.Wrap,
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

            var page = Ui.Label("See the release on GitHub", Ui.Dim);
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
                status.Text = "To update, run in a terminal:";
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

            updateBtn = new FlatButton(inPlace ? "UPDATE NOW" : "OPEN DOWNLOAD PAGE", true);
            laterBtn = new FlatButton("Later", false) { Margin = new Thickness(0, 0, 8, 0) };
            skipBtn = new FlatButton("Skip this version", false);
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
            ShowStatus("Downloading...", Ui.Muted);
            Task.Run(delegate
            {
                try
                {
                    string path = Updater.Download(release, delegate(int pct)
                    {
                        if (pct >= 0) ShowStatus("Downloading... " + pct + "%", Ui.Muted);
                    });
                    ShowStatus("Installing...", Ui.Muted);
                    SelfUpdate.Install(path);
                    try { File.Delete(path); } catch { }
                    Dispatcher.UIThread.Post(delegate { busy = false; Result = Outcome.Updated; Close(); });
                }
                catch (Exception ex)
                {
                    ShowStatus("Update failed: " + ex.Message, Ui.ErrText);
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

    // Replaces the install folder with a new release's tarball. Only for copies install.sh put in place,
    // which it marks with a file, so a copy someone unpacked by hand is never moved around.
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
                    if (!File.Exists(Path.Combine(Dir, Marker))) return false;
                    // The parent must be writable, since the folder is swapped for the new one.
                    var probe = Path.Combine(Path.GetDirectoryName(Dir), ".framenal-write-test");
                    File.WriteAllText(probe, "");
                    File.Delete(probe);
                    return true;
                }
                catch { return false; }
            }
        }

        // Leftover from the last update, removed on the next start.
        public static void CleanUpOld()
        {
            try { if (Directory.Exists(Dir + ".old")) Directory.Delete(Dir + ".old", true); } catch { }
            try { if (Directory.Exists(Dir + ".new")) Directory.Delete(Dir + ".new", true); } catch { }
        }

        public static void Install(string tarGz)
        {
            string dir = Dir, stage = dir + ".new", old = dir + ".old";
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            Directory.CreateDirectory(stage);
            using (var file = File.OpenRead(tarGz))
            using (var gz = new GZipStream(file, CompressionMode.Decompress))
                TarFile.ExtractToDirectory(gz, stage, true);

            // The tarball holds one folder, framenal/, with the program in it.
            string inner = Path.Combine(stage, "framenal");
            if (!File.Exists(Path.Combine(inner, "framenal"))) throw new InvalidDataException("The download doesn't contain Framenal.");
            File.WriteAllText(Path.Combine(inner, Marker), "Installed by Framenal's install.sh; lets Framenal update itself.\n");

            if (Directory.Exists(old)) Directory.Delete(old, true);
            Directory.Move(dir, old);
            try { Directory.Move(inner, dir); }
            catch
            {
                Directory.Move(old, dir); // put the working copy back
                throw;
            }
            try { Directory.Delete(stage, true); } catch { }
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
