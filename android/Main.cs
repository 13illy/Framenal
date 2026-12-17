// Framenal for Android: app entry points and the one screen.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content.PM;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Platform;
using Avalonia.Interactivity;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.TextInput;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Renci.SshNet.Common;

namespace Framenal
{
    [Android.App.Application]
    class AndroidApp : AvaloniaAndroidApplication<App>
    {
        protected AndroidApp(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer) { }
    }

#if SIM
    [Activity(Label = "SIM Framenal", Theme = "@style/Theme.Framenal", Icon = "@drawable/icon_sim", MainLauncher = true,
#else
    [Activity(Label = "Framenal", Theme = "@style/Theme.Framenal", Icon = "@drawable/icon", MainLauncher = true,
#endif
        ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.UiMode | ConfigChanges.KeyboardHidden
                               | ConfigChanges.Locale | ConfigChanges.LayoutDirection)]
    class MainActivity : AvaloniaMainActivity
    {
        protected override void OnCreate(Android.OS.Bundle state)
        {
            base.OnCreate(state);
            OffScreen.Activity = this; // MainView reads the window's insets from it before the first OnResume
            // Android 12+ fades its launch screen out; drop it at once instead, so its logo runs straight into the splash's.
            if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.S) SplashScreen.SetOnExitAnimationListener(new DropLaunchScreen());
        }

        // The phone's language changed while the app runs: follow it, unless a language was picked in Settings.
        public override void OnConfigurationChanged(Android.Content.Res.Configuration config)
        {
            base.OnConfigurationChanged(config);
            if (!config.Locales.IsEmpty) MainView.PhoneLanguageChanged(config.Locales.Get(0).ToLanguageTag());
        }

        // Held until the splash has drawn its first frame (Splash calls SplashDrawn), so the logo never blinks out.
        static Android.Window.SplashScreenView launchScreen;
        static bool splashDrawn;

        public static void SplashDrawn()
        {
            splashDrawn = true;
            var v = launchScreen;
            launchScreen = null;
            if (v != null) v.Post(delegate { v.Remove(); });
        }

        class DropLaunchScreen : Java.Lang.Object, Android.Window.ISplashScreenOnExitAnimationListener
        {
            public void OnSplashScreenExit(Android.Window.SplashScreenView view)
            {
                if (splashDrawn) { view.Remove(); return; }
                launchScreen = view;
                view.PostDelayed(SplashDrawn, 3000); // never leave it up, whatever happens
            }
        }

        protected override void OnResume()
        {
            base.OnResume();
            OffScreen.Activity = this;
            OffScreen.Away = false;
            OffScreen.StopKeepingRunning();
            if (OffScreen.Resumed != null) OffScreen.Resumed();
        }

        protected override void OnPause()
        {
            OffScreen.Away = true;
            if (OffScreen.Running != null) OffScreen.KeepRunning(OffScreen.Running); // still visible here, so Android allows it
            base.OnPause();
        }
    }

    class App : Avalonia.Application
    {
        public override void Initialize()
        {
            RequestedThemeVariant = ThemeVariant.Dark;
            Styles.Add(new FluentTheme());
            Ui.Apply(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            var single = ApplicationLifetime as ISingleViewApplicationLifetime;
            L.Use(Settings.Load(MainView.SettingsPath).Language, Java.Util.Locale.Default.ToLanguageTag());
            var splash = new Splash(new MainView());
            // MainView pads itself by exactly what the bars cover (see OnAttachedToVisualTree); Avalonia's own safe-area
            // padding came on top of Android's and doubled the gaps at the top and bottom.
            TopLevel.SetAutoSafeAreaPadding(splash, false);
            if (single != null) single.MainView = splash;
            base.OnFrameworkInitializationCompleted();
        }
    }

    class MainView : UserControl
    {
        public const double Touch = 44; // Android's minimum comfortable touch height, in dp

        static readonly string Dir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        public static readonly string SettingsPath = Path.Combine(Dir, "settings.txt");

#if SIM
        readonly Remote remote = new SimRemote(Dir); // the simulator build: fake headsets, no network
        public const string AppName = "Framenal SIM";
#else
        readonly Remote remote = new Remote(Dir);
        public const string AppName = "Framenal";
#endif
        readonly Settings settings = Settings.Load(SettingsPath);
        readonly TextBox hostBox = Input("Headset IP address, e.g. 192.168.1.50");
        readonly TerminalScreen terminal;
        readonly Dot dot = new Dot { Margin = new Thickness(0, 0, 8, 0) };
        readonly TextBlock status = Ui.Label(L.T("not connected"), Ui.Muted);
        readonly FlatButton connectBtn = Big(new FlatButton(L.T("CONNECT"), true)), setupBtn = Big(new FlatButton(L.T("Setup"), false)),
                            settingsBtn = Big(new FlatButton("\u2699", false)), pickBtn = Big(new FlatButton("\u25BE", false)),
                            updateBtn = Big(new FlatButton(L.T("Update"), true) { IsVisible = false });
        static readonly string HeadsetsPath = Path.Combine(Dir, "headsets.txt"); // headsets that connected: address, tab, name
        static readonly string FoundPath = Path.Combine(Dir, "commands-found"); // the Commands tab has been opened once
        static readonly string CommandsPath = Path.Combine(Dir, "commands.txt");
        readonly StackPanel quick = new StackPanel { Spacing = 8 };
        readonly TextBox listEditor = new TextBox
        {
            FontFamily = Ui.Font, FontSize = Ui.UiSize, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, IsVisible = false
        };
        readonly FlatButton editBtn = Big(new FlatButton(L.T("Edit list"), false)), cancelEditBtn = Big(new FlatButton(L.T("Cancel"), false)),
                            addBtn = Big(new FlatButton(L.T("Add"), true));
        // Add one quick command: a name, a command (paste it in), and the two options the list file's ! and > stand for.
        readonly TextBox addName = Input("Name, e.g. Restart Steam"), addCommand = Input("Command (hold to paste)");
        readonly CheckBox addConfirm = new CheckBox { Content = L.T("Ask before running"), Foreground = Ui.B(Ui.Text) };
        readonly TextBlock addError = Ui.Label("", Ui.ErrText);
        StackPanel addForm;
        readonly SplitView drawer = new SplitView
        {
            DisplayMode = SplitViewDisplayMode.Overlay, PanePlacement = SplitViewPanePlacement.Right, OpenPaneLength = 300,
            PaneBackground = Brushes.Transparent, UseLightDismissOverlayMode = true // the dark is on paneBox, so it slides with the list
        };
        bool busy;

        readonly Control main;
        readonly Grid topBar; // the title and address rows, hidden while typing on a short (landscape) screen

        // Every app button: phone height, and a light tap when pressed (Key buzz in Settings).
        public static FlatButton Big(FlatButton b) { b.Height = Touch; b.Click += delegate { Prefs.Buzz(false); }; return b; }

        // A box's grey hint, in the app's language. Arabic hints are marked right to left, since boxes for commands and
        // addresses are left to right and would jumble the words.
        public static string Hint(string en) { return L.Rtl ? "\u202B" + L.T(en) + "\u202C" : L.T(en); }

        public static TextBox Input(string placeholder)
        {
            var box = Ui.MakeInput(Ui.CmdSize);
            box.Height = box.MinHeight = Touch;
            box.PlaceholderText = Hint(placeholder);
            // Commands, not prose: no auto-capitals or autocorrect from the phone keyboard.
            TextInputOptions.SetAutoCapitalization(box, false);
            TextInputOptions.SetShowSuggestions(box, false);
            return box;
        }

        // Hides what's typed in a box, on screen and from the phone keyboard: a password keyboard shows no suggestions
        // strip and learns nothing.
        // A password box: a password keyboard (no suggestions strip, learns nothing) and, if dots, dots on screen.
        public static void Secret(TextBox box, bool password, bool dots)
        {
            box.PasswordChar = dots ? '\u2022' : '\0';
            if (IsSecret(box) == password) return;
            TextInputOptions.SetContentType(box, password ? TextInputContentType.Password : TextInputContentType.Normal);
            TextInputOptions.SetIsSensitive(box, password);
            // The keyboard only reads these when a box gains focus, so make it take a fresh look at a box that already has it.
            if (box.IsFocused)
            {
                InputMethod.SetIsInputMethodEnabled(box, false);
                InputMethod.SetIsInputMethodEnabled(box, true);
            }
        }

        public static bool IsSecret(TextBox box) { return TextInputOptions.GetContentType(box) == TextInputContentType.Password; }

        // A button that leaves focus (and so the phone keyboard) where it is, for buttons used while typing.
        public static FlatButton KeepsKeyboard(FlatButton b) { b.Focusable = false; return b; }

        public MainView()
        {
            current = this;
            Background = Ui.B(Ui.Bg);
            Prefs.Load();
            hostBox.Text = settings.Host == "frame" ? "" : settings.Host; // "frame" is the PC apps' ssh shortcut; no shortcut here
            terminal = new TerminalScreen(remote);
            terminal.Ended += delegate
            {
                OffScreen.Running = null;
                SetStatus("not connected", Ui.Muted);
                Print(L.Mono("\n[the shell closed. Tap Connect to open a new one.]\n"), Ui.Muted);
            };

            connectBtn.Click += delegate { Connect(); };
            setupBtn.Click += delegate { OpenSetup(0, Host); };
            settingsBtn.Click += delegate { OpenSettings(); };
            pickBtn.Click += delegate { PickHeadset(); };
            pickBtn.IsVisible = Headsets().Count > 0;
            MaskHost();
            hostBox.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; Connect(); } };

            editBtn.Click += delegate { if (listEditor.IsVisible) SaveList(); else if (addForm.IsVisible) SaveAdd(); else EditList(); };
            addBtn.Click += delegate { StartAdd(); };
            addError.TextWrapping = TextWrapping.Wrap;
            addForm = new StackPanel { Spacing = 10, IsVisible = false, Children = {
                Ui.Label(L.T("Name"), Ui.Muted, true), addName, Ui.Label(L.T("Command"), Ui.Muted, true), addCommand, addConfirm, addError } };
            HoldForMenu(addCommand, new MenuItem[] { Item("Paste", delegate { addCommand.Paste(); }), Item("Select all", delegate { addCommand.SelectAll(); }) });
            HoldForMenu(addName, new MenuItem[] { Item("Paste", delegate { addName.Paste(); }) });
            cancelEditBtn.Click += delegate { ShowList(); };
            LoadQuickCommands();

            var title = Row(new StackPanel { Orientation = Orientation.Horizontal, Children = {
                Ui.Label(AppName, Ui.Amber, true, Ui.HeadingSize), new Border { Width = 16 }, dot, status } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { updateBtn, setupBtn, settingsBtn } });
            var hostRow = Row(hostBox, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { pickBtn, connectBtn } });
            topBar = new Grid { Children = { title, hostRow } };

            // The main screen is the shell: the terminal with its key bar and typing box under it.
            var root = new DockPanel();
            DockPanel.SetDock(topBar, Dock.Top);
            topBar.Margin = new Thickness(0, 6, 0, 8);
            root.Children.Add(topBar);
            // A tab on the right edge, a quarter of the way down the terminal, says the quick commands are there: tap it, or
            // swipe in from the right. Once you've opened them, it shrinks to a thin amber line.
            var label = new Border
            {
                Background = Ui.B(Ui.Amber), CornerRadius = L.Rtl ? new CornerRadius(0, 6, 6, 0) : new CornerRadius(6, 0, 0, 6), Padding = new Thickness(4, 12),
                Child = new LayoutTransformControl { LayoutTransform = new RotateTransform(-90), Child = Ui.Label((L.Rtl ? "\u203A " : "\u2039 ") + L.T("Commands"), Ui.Bg, true) }
            };
            // Arabic: on the left edge, where its drawer opens. (The terminal under it stays left to right.)
            var edge = L.Rtl ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            var sliver = new Border { Background = Ui.B(Ui.Amber), Width = 4, Height = 90, HorizontalAlignment = edge };
            var tab = new Panel
            {
                Background = Brushes.Transparent, MinWidth = 40, MinHeight = 120, // a finger-sized target even as a sliver
                HorizontalAlignment = edge, VerticalAlignment = VerticalAlignment.Top, Children = { label, sliver }
            };
            bool found = File.Exists(FoundPath);
            label.IsVisible = !found;
            sliver.IsVisible = found;
            // On press, not tap: with the keyboard up, a tap's first touch only takes focus from the typing box.
            // The finger lifting afterwards lands on the drawer's dismiss layer: skip that release, or it closes again at once.
            tab.AddHandler(PointerPressedEvent, delegate(object s, PointerPressedEventArgs e) { e.Handled = true; drawer.IsPaneOpen = true; swiped = true; },
                           RoutingStrategies.Tunnel, true);
            terminal.Screen.Children.Add(tab);
            // A quarter down; with the keyboard up (a short terminal) nearer the top.
            terminal.Screen.SizeChanged += delegate(object s, SizeChangedEventArgs e)
            {
                bool keyboard = TopLevel.GetTopLevel(this)?.InputPane?.State == InputPaneState.Open;
                tab.Margin = new Thickness(0, e.NewSize.Height / (keyboard ? 12 : 4), 0, 0);
            };
            drawer.PaneOpened += delegate
            {
                if (sliver.IsVisible) return;
                label.IsVisible = false;
                sliver.IsVisible = true;
                try { File.WriteAllText(FoundPath, ""); } catch { }
            };
            root.Children.Add(terminal);
            // The quick commands live in a drawer on the right.
            var paneButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { addBtn, editBtn, cancelEditBtn } };
            cancelEditBtn.IsVisible = false;
            var pane = new DockPanel { Margin = new Thickness(14) };
            var paneTitle = Ui.Label(L.T("Quick commands"), Ui.Amber, true, Ui.TitleSize);
            paneTitle.Margin = new Thickness(0, 0, 0, 12);
            DockPanel.SetDock(paneTitle, Dock.Top);
            DockPanel.SetDock(paneButtons, Dock.Bottom);
            paneButtons.Margin = new Thickness(0, 12, 0, 0);
            pane.Children.Add(paneTitle);
            pane.Children.Add(paneButtons);
            pane.Children.Add(new Panel { Children = { new ScrollViewer { Content = quick }, listEditor, new ScrollViewer { Content = addForm, Background = Ui.B(Ui.Bg), [!IsVisibleProperty] = addForm[!IsVisibleProperty] } } });
            var paneBox = new Border { Background = Ui.B(Ui.Bg), BorderBrush = Ui.B(Ui.LineAccent), BorderThickness = new Thickness(1, 0, 0, 0), Child = pane };
            drawer.Pane = paneBox;
            SlideDrawer(paneBox);
            drawer.Content = root;
            // Arabic mirrors the whole screen (title, buttons, the drawer comes from the left), but the terminal, its keys and
            // the address box stay left to right: commands and addresses read that way. MainView itself stays left to right
            // so its padding for the bars and the camera cutout lands on the right sides.
            if (L.Rtl)
            {
                drawer.FlowDirection = FlowDirection.RightToLeft;
                terminal.FlowDirection = hostBox.FlowDirection = FlowDirection.LeftToRight;
            }
            EdgeSwipeOpens(drawer);
            // Portrait stacks the title over the address; landscape puts them side by side to save height;
            // wide screens (tablets) keep the commands drawer open beside the terminal.
            SizeChanged += delegate
            {
                bool wide = Bounds.Width > Bounds.Height;
                SideBySide(topBar, title, hostRow, wide);
                hostRow.Margin = wide ? new Thickness(16, 0, 0, 0) : new Thickness(0, 10, 0, 0);
                // A little more room at the edges of a tablet, and above its taskbar's rounded top edge.
                root.Margin = Bounds.Width >= 600 ? new Thickness(16, 16, 16, 28) : new Thickness(8);
                bool tablet = Bounds.Width >= 900;
                drawer.DisplayMode = tablet ? SplitViewDisplayMode.Inline : SplitViewDisplayMode.Overlay;
                drawer.IsPaneOpen = tablet;
                tab.IsVisible = !tablet;
            };
            main = drawer;
            Content = drawer;

            Print(L.MonoF("Framenal {0} - a shell on your Steam Frame over SSH.", AppVersion.Current) + "\n" +
                  (L.Rtl ? "Swipe in from the left for quick commands." : L.Mono("Swipe in from the right for quick commands.")) + "\n", Ui.Muted);
            if (settings.AutoUpdateCheck && AppName == "Framenal") CheckForUpdate();
            StartWatching();
            if (!settings.SetupDone) OpenSetup(0, Host);
            else if (hostBox.Text.Length > 0) Connect();
        }

        // Asks GitHub for the newest Android release (tag android-vX.Y.Z, pre-releases too). If it's newer, an Update button
        // opens its page, where the APK downloads; Android itself installs it over this one.
        async void CheckForUpdate()
        {
            try
            {
                string json;
                using (var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("Framenal-Android/" + AppVersion.Current);
                    json = await http.GetStringAsync("https://api.github.com/repos/" + Updater.Repo + "/releases?per_page=30");
                }
                foreach (var r in (List<object>)MiniJson.Parse(json))
                {
                    var rel = (Dictionary<string, object>)r;
                    string tag = rel["tag_name"] as string ?? "";
                    if (!tag.StartsWith("android-v")) continue; // the newest Android release comes first
                    string version = tag.Substring(9);
                    if (Updater.Compare(version, AppVersion.Current) <= 0) return;
                    string page = rel["html_url"] as string;
                    Action open = delegate { var t = TopLevel.GetTopLevel(this); if (t != null) t.Launcher.LaunchUriAsync(new Uri(page)); };
                    updateBtn.Click += delegate { open(); }; // just "Update": with the version too it wrapped and clipped on a phone
                    updateBtn.IsVisible = true;
                    Print(L.MonoF("Framenal for Android {0} is out. Tap Update to download it.", version) + "\n", Ui.Amber);
                    // And ask straight away, in Android's own dialog. Later leaves the button for when they're ready.
                    if (OffScreen.Activity != null)
                        new AndroidX.AppCompat.App.AlertDialog.Builder(OffScreen.Activity)
                            .SetTitle(L.F("Update to {0} available", version))
                            .SetMessage(L.F("Framenal for Android {0} is out. Tap Update to download it.", version))
                            .SetPositiveButton(L.T("Update"), delegate { open(); })
                            .SetNegativeButton(L.T("Later"), delegate { })
                            .Show();
                    return;
                }
            }
            catch { } // shortcut: no network or GitHub down means no hint this time; it checks again next launch
        }

        // Swipe left from the right side of the screen to open the drawer, swipe right to close it. The open swipe starts
        // a little in from the edge, because the very edge belongs to Android's back gesture.
        // The theme opens the drawer by growing its width, which squashes the list for a frame or two on a phone and
        // looks like a jump. Instead it's full width at once and slides in from the right; closing slides it back out.
        void SlideDrawer(Border paneBox)
        {
            drawer.Styles.Add(new Style(x => x.OfType<SplitView>().Template().OfType<Panel>().Name("PART_PaneRoot"))
            {
                Setters = { new Setter(Avalonia.Animation.Animatable.TransitionsProperty, new Avalonia.Animation.Transitions()) }
            });
            var slide = new Avalonia.Animation.Transitions
            {
                new Avalonia.Animation.TransformOperationsTransition
                {
                    Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new Avalonia.Animation.Easings.CubicEaseOut()
                }
            };
            var outside = Avalonia.Media.Transformation.TransformOperations.Parse("translateX(300px)");
            var home = Avalonia.Media.Transformation.TransformOperations.Parse("translateX(0px)");
            bool closing = false;
            drawer.PaneOpening += delegate
            {
                paneBox.Transitions = null;
                bool slides = drawer.DisplayMode == SplitViewDisplayMode.Overlay;
                paneBox.RenderTransform = slides ? outside : home; // a tablet's inline drawer doesn't slide
                if (!slides) return;
                Dispatcher.UIThread.Post(delegate { paneBox.Transitions = slide; paneBox.RenderTransform = home; }, DispatcherPriority.Render);
            };
            drawer.PaneClosing += delegate(object s, CancelRoutedEventArgs e)
            {
                if (closing || drawer.DisplayMode != SplitViewDisplayMode.Overlay) return;
                e.Cancel = true; // close for real once it has slid out
                paneBox.Transitions = slide;
                paneBox.RenderTransform = outside;
                // It stays slid out (opening puts it back): moving it home here showed it whole for a frame before the pane hid.
                DispatcherTimer.RunOnce(delegate { closing = true; drawer.IsPaneOpen = false; closing = false; paneBox.Transitions = null; },
                                        TimeSpan.FromMilliseconds(230));
            };
        }

        bool swiped; // the drawer just opened by a swipe or a press on its tab: the release that follows isn't a tap

        void EdgeSwipeOpens(SplitView view)
        {
            Point? start = null;
            AddHandler(PointerPressedEvent, delegate(object s, PointerPressedEventArgs e)
            {
                // Measured in the drawer's own space, which Arabic mirrors: there the drawer and its edge are on the left.
                var p = e.GetPosition(view);
                swiped = false;
                var tv = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<TerminalView>().FirstOrDefault();
                bool pans = !view.IsPaneOpen && tv != null && tv.PansLeftward;
                start = Content == main && !pans && (view.IsPaneOpen || p.X > view.Bounds.Width * 0.8) ? p : (Point?)null;
            }, RoutingStrategies.Tunnel, true);
            AddHandler(PointerMovedEvent, delegate(object s, PointerEventArgs e)
            {
                if (start == null || view.DisplayMode == SplitViewDisplayMode.Inline) return;
                var d = e.GetPosition(view) - start.Value;
                if (Math.Abs(d.X) < 60 || Math.Abs(d.Y) > Math.Abs(d.X)) return;
                if (d.X < 0 != view.IsPaneOpen) { view.IsPaneOpen = d.X < 0; swiped = true; }
                start = null;
            }, RoutingStrategies.Tunnel, true);
            // The finger lifting after a swipe isn't a tap: don't let it close the drawer it just opened, or tap a button.
            AddHandler(PointerReleasedEvent, delegate(object s, PointerReleasedEventArgs e)
            {
                start = null;
                if (swiped) { swiped = false; e.Handled = true; }
            }, RoutingStrategies.Tunnel, true);
        }

        // Press and hold shows Paste / Copy, like other Android apps.
        public static void HoldForMenu(Control target, MenuItem[] items)
        {
            var menu = new MenuFlyout();
            foreach (var i in items) menu.Items.Add(i);
            target.AddHandler(HoldingEvent, delegate(object s, HoldingRoutedEventArgs e)
            {
                if (e.HoldingState != HoldingState.Started) return;
                e.Handled = true;
                menu.ShowAt(target, true);
            }, RoutingStrategies.Bubble, true);
        }

        public static MenuItem Item(string text, Action act)
        {
            var m = new MenuItem { Header = L.T(text), MinHeight = Touch };
            m.Click += delegate { Prefs.Buzz(false); act(); };
            return m;
        }

        // commands.txt in the app's own storage, written with the default list the first time.
        void LoadQuickCommands()
        {
            quick.Children.Clear();
            List<QuickCommand> list;
            try { list = QuickCommands.Load(CommandsPath); }
            catch (Exception ex) { Print(L.MonoF("Couldn't read the quick commands: {0}", ex.Message) + "\n", Ui.ErrText); return; }
            foreach (var qc in list)
            {
                var b = Big(new FlatButton(L.T(qc.Label), false) { AlignLeft = true, HorizontalAlignment = HorizontalAlignment.Stretch });
                b.Width = double.NaN;
                var item = qc;
                IDisposable confirmTimer = null;
                b.Click += delegate
                {
                    // ! commands ask first: the first tap arms the button for 3 seconds, the second runs it.
                    if (item.Confirm && confirmTimer == null)
                    {
                        b.Text = L.F("Tap again: {0}", L.T(item.Label));
                        confirmTimer = DispatcherTimer.RunOnce(delegate { b.Text = L.T(item.Label); confirmTimer = null; }, TimeSpan.FromSeconds(3));
                        return;
                    }
                    if (confirmTimer != null) { confirmTimer.Dispose(); confirmTimer = null; b.Text = L.T(item.Label); }
                    if (drawer.DisplayMode == SplitViewDisplayMode.Overlay) drawer.IsPaneOpen = false; // tablets keep it open
                    RunCommand(item.Command);
                };
                quick.Children.Add(b);
            }
        }

        void EditList()
        {
            try { listEditor.Text = File.ReadAllText(CommandsPath); } catch { listEditor.Text = QuickCommands.DefaultFileText(); }
            listEditor.IsVisible = cancelEditBtn.IsVisible = true;
            addBtn.IsVisible = false;
            editBtn.Text = L.T("Save");
        }

        // Opens the Add form, with whatever's in the command box already filled in.
        void StartAdd()
        {
            addName.Text = "";
            addCommand.Text = terminal.Typed.Trim();
            addConfirm.IsChecked = false;
            addError.IsVisible = false;
            addForm.IsVisible = cancelEditBtn.IsVisible = true;
            addBtn.IsVisible = false;
            editBtn.Text = L.T("Save");
            addName.Focus();
        }

        void SaveAdd()
        {
            string why = QuickCommands.Add(CommandsPath, addName.Text, addCommand.Text, addConfirm.IsChecked == true, false);
            if (why != null) { addError.Text = why; addError.IsVisible = true; return; }
            LoadQuickCommands();
            ShowList();
        }

        void SaveList()
        {
            try { File.WriteAllText(CommandsPath, listEditor.Text ?? ""); }
            catch (Exception ex) { Print(L.MonoF("Couldn't save the quick commands: {0}", ex.Message) + "\n", Ui.ErrText); return; }
            LoadQuickCommands();
            ShowList();
        }

        void ShowList()
        {
            listEditor.IsVisible = cancelEditBtn.IsVisible = addForm.IsVisible = false;
            addBtn.IsVisible = true;
            editBtn.Text = L.T("Edit list");
        }

        // Fit between the phone's own bars and above its keyboard, whatever their size: Android draws apps edge to edge
        // (under the status bar, the navigation bar and the keyboard), so pad by what each phone reports.
        // MainView holds every screen (terminal, setup), so this covers them all.
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            var top = TopLevel.GetTopLevel(this);
            if (top == null) return;
            // Android's back gesture leaves Settings.
            top.BackRequested += delegate(object s, RoutedEventArgs a) { if (Content == settingsPage && settingsPage != null) { Content = main; a.Handled = true; } };
            var insets = top.InsetsManager;
            // Draw behind the status bar, the navigation bar or taskbar and the camera cutout, and pad by their size (below),
            // so the app's own dark background fills the whole screen. Without it Android leaves the cutout side white in
            // landscape, and some phones and tablets put their bars over the app.
            if (insets != null) insets.DisplayEdgeToEdgePreference = true;
            var pane = top.InputPane;
            Action fit = delegate
            {
                // Pad by how far each bar, the cutout and the keyboard reach into the app's own view: Android 14 still
                // places the view between the bars on some phones even when asked for edge to edge, and padding by the
                // whole bar again left an empty band at the top and bottom. Asked fresh each time, not from the events:
                // Android sends some of them mid-animation.
                var decor = OffScreen.Activity?.Window?.DecorView;
                var view = decor?.FindViewById(Android.Resource.Id.Content);
                var all = decor == null ? null : AndroidX.Core.View.ViewCompat.GetRootWindowInsets(decor);
                if (view == null || all == null) return;
                var bars = all.GetInsets(AndroidX.Core.View.WindowInsetsCompat.Type.SystemBars() | AndroidX.Core.View.WindowInsetsCompat.Type.DisplayCutout());
                int ime = all.IsVisible(AndroidX.Core.View.WindowInsetsCompat.Type.Ime()) ? all.GetInsets(AndroidX.Core.View.WindowInsetsCompat.Type.Ime()).Bottom : 0;
                var at = new int[2];
                view.GetLocationInWindow(at);
                double scale = top.RenderScaling;
                Func<int, int, double> over = (inset, gap) => Math.Max(0, inset - gap) / scale;
                double bottomGap = decor.Height - at[1] - view.Height;
                Padding = new Thickness(over(bars.Left, at[0]), over(bars.Top, at[1]),
                                        over(bars.Right, decor.Width - at[0] - view.Width), over(Math.Max(bars.Bottom, ime), (int)bottomGap));
                // Landscape with the keyboard up leaves a strip: give it to the terminal and the typing box. On a phone that
                // means the key row goes too (it comes back when the keyboard goes), or the terminal had no room at all.
                double left = Bounds.Height - Padding.Top - Padding.Bottom;
                topBar.IsVisible = ime == 0 || left > 330;
                terminal.Keys.IsVisible = ime == 0 || left > 200;
                if (ime > 0) Dispatcher.UIThread.Post(terminal.ScrollToBottom, DispatcherPriority.Background); // the prompt, not the first lines
            };
            // After the event's own work is done (Android updates the keyboard state just after it tells us), and once more
            // when the keyboard's slide has finished.
            Action refit = delegate
            {
                Dispatcher.UIThread.Post(fit, DispatcherPriority.Background);
                DispatcherTimer.RunOnce(fit, TimeSpan.FromMilliseconds(400));
            };
            if (insets != null) insets.SafeAreaChanged += delegate { refit(); };
            if (pane != null)
                pane.StateChanged += delegate(object s, InputPaneStateEventArgs a)
                {
                    refit();
                    if (a.NewState == InputPaneState.Open) terminal.ScrollToBottom();
                };
            fit();
        }

        // Swaps the screen for the setup wizard; it comes back with the headset's address once paired.
        void OpenSetup(int startStep, string startHost)
        {
            Content = new Wizard(remote, startHost, startStep, delegate(string host)
            {
                Content = main;
                if (host == null) return;
                hostBox.Text = host;
                settings.SetupDone = true;
                Connect();
            });
        }

        // More than one Frame: every headset that connects is remembered, newest first, named by its hostname. The \u25BE
        // beside Connect lists them, and adds or forgets one.
        List<string[]> Headsets()
        {
            var list = new List<string[]>();
            try
            {
                if (File.Exists(HeadsetsPath))
                    foreach (var line in File.ReadAllLines(HeadsetsPath))
                    {
                        var p = line.Split('\t');
                        if (p[0].Length > 0) list.Add(new[] { p[0], p.Length > 1 && p[1].Length > 0 ? p[1] : p[0] });
                    }
            }
            catch (IOException) { }
            return list;
        }

        void SaveHeadsets(List<string[]> list)
        {
            try { File.WriteAllLines(HeadsetsPath, list.Select(h => h[0] + "\t" + h[1])); } catch (IOException) { }
            pickBtn.IsVisible = list.Count > 0;
        }

        async void RememberHeadset(string host)
        {
            string name = null;
            try
            {
                using (var stop = new CancellationTokenSource(5000))
                    await remote.Run("hostname", delegate(string line, bool err)
                    {
                        if (!err && name == null && line.Trim().Length > 0) name = line.Trim();
                    }, stop.Token);
            }
            catch (Exception) { }
            var list = Headsets();
            var old = list.FirstOrDefault(h => h[0] == host);
            list.RemoveAll(h => h[0] == host);
            list.Insert(0, new[] { host, name ?? (old != null ? old[1] : host) });
            SaveHeadsets(list);
        }

        void PickHeadset()
        {
            var menu = new MenuFlyout();
            foreach (var h in Headsets())
            {
                string host = h[0];
                string shown = Prefs.ShowIps ? host : new string('\u2588', host.Length);
                menu.Items.Add(Item((host == Host ? "\u2713 " : "") + h[1] + "  " + shown, delegate
                {
                    if (host == Host && terminal.IsOpen) return;
                    terminal.Close();
                    Print("\n\n--- " + h[1] + " ---\n", Ui.Muted); // the old headset's text stays above a line
                    hostBox.Text = host;
                    Connect();
                }));
            }
            menu.Items.Add(Item("+ Add another headset", delegate { terminal.Close(); OpenSetup(0, ""); }));
            if (Host.Length > 0 && Headsets().Any(h => h[0] == Host))
                menu.Items.Add(Item("Forget this headset", delegate
                {
                    var list = Headsets();
                    list.RemoveAll(h => h[0] == Host);
                    SaveHeadsets(list);
                }));
            menu.ShowAt(pickBtn);
        }

        void MaskHost() { hostBox.PasswordChar = Prefs.ShowIps ? '\0' : '\u2588'; }

        // The cog: settings as phone-style rows (a short title, a line under it, a square switch on the right; tap anywhere on the
        // row), in two groups. Saved straight away.
        void OpenSettings()
        {
            var page = new StackPanel { Margin = new Thickness(16, 8, 16, 24), MaxWidth = 720 }; // not stretched across a tablet
            Control Row(string title, string sub, bool on, Action<bool> set)
            {
                // A square switch on the right (drawn by hand: a plain Border version came up blank until tapped). Tap anywhere on the row.
                var box = new PhoneSwitch { On = on, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                var subText = Ui.Label(L.T(sub), Ui.Muted, false, 12);
                subText.TextWrapping = TextWrapping.Wrap;
                var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center,
                                            Children = { Ui.Label(L.T(title), Ui.Text, true, Ui.TitleSize), subText } };
                var row = new DockPanel { MinHeight = 64, Background = Brushes.Transparent };
                DockPanel.SetDock(box, Dock.Right);
                row.Children.Add(box);
                row.Children.Add(text);
                row.Tapped += delegate { box.On = !box.On; box.InvalidateVisual(); set(box.On); Prefs.Save(); terminal.PrefsChanged(); Prefs.Buzz(false); }; // after set: turning Key buzz on taps, off doesn't
                return new Border { BorderBrush = Ui.B(Ui.Line), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 8), Child = row };
            }
            TextBlock Group(string name)
            {
                var g = Ui.Label(L.T(name).ToUpperInvariant(), Ui.Amber, true, 12);
                g.Margin = new Thickness(0, 22, 0, 4);
                return g;
            }
            var back = Big(new FlatButton("\u2039 " + L.T("Back"), false));
            back.Click += delegate { Content = main; };
            var lang = LanguageButton();
            DockPanel.SetDock(lang, Dock.Right);
            var header = new DockPanel { Children = { lang, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14,
                                          Children = { back, Ui.Label(L.T("Settings"), Ui.Amber, true, Ui.HeadingSize) } } } };
            page.Children.Add(header);
            page.Children.Add(Group("Privacy"));
            page.Children.Add(Row("Show passwords", "Off: prompts like sudo's Password: show dots, and password=\u2026 in a line shows \u2588\u2588\u2588.", Prefs.ShowPasswords, v => Prefs.ShowPasswords = v));
            page.Children.Add(Row("Show secrets", "Off: tokens and keys in a line (token=\u2026, api_key=\u2026) show as \u2588\u2588\u2588. Copy still gives the real text.",
                                  Prefs.ShowSecrets, v => Prefs.ShowSecrets = v));
            page.Children.Add(Row("Show IP addresses", "Off: IP addresses show as \u2588\u2588\u2588 in the terminal, the typing box and the address box. Handy for screen recording.",
                                  Prefs.ShowIps, v => { Prefs.ShowIps = v; MaskHost(); }));
            page.Children.Add(Group("Scroll wheel and keys"));
            page.Children.Add(Row("History counter", "Shows where you are, like 3/12, on the wheel.", Prefs.WheelCounter, v => Prefs.WheelCounter = v));
            page.Children.Add(Row("Wheel buzz", "A light tick for each step of the wheel.", Prefs.WheelBuzz, v => Prefs.WheelBuzz = v));
            page.Children.Add(Row("Key buzz", "A light tap when you press a key, button or switch.", Prefs.KeyBuzz, v => Prefs.KeyBuzz = v));
            page.Children.Add(Group("Terminal"));
            page.Children.Add(Row("Reset view in the hold menu", "On: hold the terminal for Reset view. Off: a Reset view button shows over the terminal when you've zoomed or scrolled up.",
                                  Prefs.ResetInMenu, v => Prefs.ResetInMenu = v));
            page.Children.Add(Group("Updates"));
            page.Children.Add(Row("Check for updates when Framenal opens", "Looks for a newer version on GitHub.",
                                  settings.AutoUpdateCheck, v => { settings.AutoUpdateCheck = v; settings.Save(SettingsPath); }));
            var ver = Ui.Label(L.F("Framenal for Android {0}", AppVersion.Current), Ui.Dim, false, 12);
            ver.Margin = new Thickness(0, 24, 0, 0);
            page.Children.Add(ver);
            settingsPage = new ScrollViewer { Content = page, Background = Ui.B(Ui.Bg), FlowDirection = L.Rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
            Content = settingsPage;
        }

        Control settingsPage;

        // Called when Android's language changes. Only matters while following the phone ("Same as phone").
        public static void PhoneLanguageChanged(string phone)
        {
            Dispatcher.UIThread.Post(delegate
            {
                if (Settings.Load(SettingsPath).Language.Length > 0) return;
                string before = L.Code;
                L.Use("", phone);
                Android.Util.Log.Info("Framenal", "Language: phone '" + phone + "', showing " + L.Code);
                if (L.Code != before) Rebuild();
            });
        }

        // Draws the app's screen again from scratch, in the current language.
        // Swaps the screen inside its parent (the splash), since Android ignores a new ISingleViewApplicationLifetime.MainView.
        static void Rebuild()
        {
            var old = current;
            var parent = old == null ? null : old.Parent as Panel;
            if (parent == null) return;
            old.terminal.Close();
            parent.Children[parent.Children.IndexOf(old)] = new MainView();
        }
        static MainView current;

        // Top right of Settings: the language icon (two speech bubbles, A and 文). Picking a language saves it and
        // rebuilds the app's screen in it; "Same as phone" follows Android's language.
        Control LanguageButton()
        {
            var icon = new LanguageIcon { Width = 30, Height = 26 };
            var button = new Border { Background = Brushes.Transparent, Width = Touch, Height = Touch, Child = icon,
                                      VerticalAlignment = VerticalAlignment.Center };
            var menu = new MenuFlyout();
            for (int i = -1; i < L.Codes.Length; i++)
            {
                string code = i < 0 ? "" : L.Codes[i];
                menu.Items.Add(Item((code == settings.Language ? "\u2713 " : "") + (i < 0 ? L.T("Same as phone") : L.Names[i]), delegate
                {
                    if (code == settings.Language) return;
                    settings.Language = code;
                    settings.Save(SettingsPath);
                    L.Use(code, Java.Util.Locale.Default.ToLanguageTag());
                    Rebuild();
                }));
            }
            button.Tapped += delegate { Prefs.Buzz(false); menu.ShowAt(button); };
            ToolTip.SetTip(button, L.T("Language"));
            Avalonia.Automation.AutomationProperties.SetName(button, L.T("Language"));
            return button;
        }

        // The language icon Billy picked, drawn in amber: a small bubble with A (tail bottom left) behind a bigger one
        // with 文 (tail bottom right).
        class LanguageIcon : Control
        {
            public LanguageIcon() { FlowDirection = FlowDirection.LeftToRight; }

            public override void Render(DrawingContext g)
            {
                double s = Bounds.Width / 30; // drawn on a 30 x 26 grid
                var pen = new Pen(Ui.B(Ui.Amber), 1.6 * s) { LineJoin = PenLineJoin.Round };
                g.DrawGeometry(null, pen, Path(s, "M 11,6 L 2,6 L 2,20 L 5,20 L 5,25 L 10,20 L 14,20 L 14,17"));       // A's bubble, behind
                g.DrawGeometry(null, pen, Path(s, "M 13,1 L 29,1 L 29,16 L 26,16 L 26,21 L 21,16 L 13,16 Z"));        // 文's bubble
                Glyph(g, "A", 8 * s, 13.5 * s, 9 * s);
                Glyph(g, "\u6587", 21 * s, 8.5 * s, 10 * s);
            }

            static Geometry Path(double s, string grid)
            {
                return Geometry.Parse(System.Text.RegularExpressions.Regex.Replace(grid, @"\d+(\.\d+)?",
                    m => (double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture) * s).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }

            static void Glyph(DrawingContext g, string text, double cx, double cy, double size)
            {
                var ft = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold), size, Ui.B(Ui.Amber));
                g.DrawText(ft, new Point(cx - ft.Width / 2, cy - ft.Height / 2));
            }
        }

        // Puts a over b (two rows) or a beside b (b on the right, sized to fit).
        static void SideBySide(Grid g, Control a, Control b, bool beside)
        {
            g.RowDefinitions = new RowDefinitions(beside ? "Auto" : "Auto,Auto");
            g.ColumnDefinitions = new ColumnDefinitions(beside ? (a is TextBox ? "*,Auto" : "Auto,*") : "*");
            Grid.SetRow(b, beside ? 0 : 1);
            Grid.SetColumn(b, beside ? 1 : 0);
        }

        public static DockPanel Row(Control fill, Control right)
        {
            var row = new DockPanel();
            DockPanel.SetDock(right, Dock.Right);
            right.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(right);
            row.Children.Add(fill);
            return row;
        }

        string Host
        {
            get { return (hostBox.Text ?? "").Trim(); }
        }

        void SetStatus(string text, Color color)
        {
            status.Text = L.T(text);
            status.Foreground = Ui.B(color);
            dot.Color = color;
        }

        // Runs slow network work off the UI thread, one thing at a time.
        async Task<bool> Work(string what, Action job)
        {
            if (busy) return false;
            busy = true;
            SetStatus(what, Ui.Amber);
            try { await Task.Run(job); return true; }
            catch (SshAuthenticationException)
            {
                SetStatus("needs pairing", Ui.Red);
                OpenSetup(3, Host);
            }
            catch (Exception ex)
            {
                SetStatus("can't connect", Ui.Red);
                Print(ex.Message + "\n" + L.Mono("Check the headset is awake, on the same Wi-Fi or this phone's hotspot, and Developer Mode is on. You can also type its IP address.") + "\n", Ui.ErrText);
            }
            finally { busy = false; }
            return false;
        }

        async void Connect()
        {
            string host = Host;
            if (busy) return;
            if (!Ssh.IsSafeHost(host) || host.Contains("@")) { Print(SshRun.InvalidHost(host), Ui.ErrText); return; }
            settings.Host = host;
            settings.Save(SettingsPath);
            // Not answering where it was: it may have moved, like onto this phone's hotspot. Look for it there first.
            if (!await Task.Run(() => remote.Reachable(host)))
            {
                SetStatus("looking for the headset...", Ui.Amber);
                host = await FindMoved(host) ?? host;
            }
            if (await Work("connecting...", delegate { remote.Connect(host); }) && await OpenShell(host))
            {
                SetStatus("connected", Ui.Green);
                RememberHeadset(host);
            }
        }

        async Task<bool> OpenShell(string host)
        {
            try { await terminal.Open(host); }
            catch (Exception ex) { SetStatus("can't connect", Ui.Red); Print(L.MonoF("Couldn't open a shell: {0}", ex.Message) + "\n", Ui.ErrText); return false; }
            OffScreen.AskOnce(Dir);
            OffScreen.Running = L.F("Shell open on {0}", Prefs.Mask(host)); // the notification can be on a recording too
            return true;
        }

        // A quick command: typed at the shell's prompt, connecting first if need be.
        async void RunCommand(string command)
        {
            if (!terminal.IsOpen)
            {
                string host = Host;
                if (!Ssh.IsSafeHost(host) || host.Contains("@")) { Print(SshRun.InvalidHost(host), Ui.ErrText); return; }
                if (!await Work("connecting...", delegate { remote.Connect(host); }) || !await OpenShell(host)) return;
                SetStatus("connected", Ui.Green);
            }
            terminal.Run(command);
        }

        // Reconnecting by itself, like the PC apps: while the app is open, check every 10 seconds that the headset answers,
        // and say when it goes (asleep, off the Wi-Fi) and when it's back.
        bool? lastReachable;
        bool watching;

        void StartWatching()
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            timer.Tick += delegate { WatchTick(); };
            timer.Start();
            OffScreen.Resumed = WatchTick; // the phone may have slept: check straight away
        }

        async void WatchTick()
        {
            string host = Host;
            if (watching || busy || OffScreen.Away || !settings.SetupDone || Content != main || !Ssh.IsSafeHost(host) || host.Contains("@")) return;
            watching = true;
            bool now = await Task.Run(() => remote.Reachable(host));
            // Gone from its address: it may be on another network (this phone's hotspot). Look, at most once a minute.
            string moved = !now && DateTime.Now - lastSweep > TimeSpan.FromMinutes(1) ? await FindMoved(host) : null;
            watching = false;
            if (moved != null)
            {
                lastReachable = true;
                await Reconnect(moved, false);
                return;
            }
            bool? before = lastReachable;
            lastReachable = now;
            if (before == null || before == now || host != Host) return;
            if (!now)
            {
                SetStatus("offline (asleep?)", Ui.Red);
                Print(ReachWatch.Lost, Ui.Muted);
                return;
            }
            await Reconnect(host, true);
        }

        async Task Reconnect(string host, bool sayBack)
        {
            terminal.Close();
            remote.Disconnect(); // the old connection died with the headset's Wi-Fi
            if (await Work("reconnecting...", delegate { remote.Connect(host); }) && await OpenShell(host))
            {
                SetStatus("connected", Ui.Green);
                if (sayBack) Print(ReachWatch.Back, Ui.Muted);
            }
        }

        // Looks for a paired headset that stopped answering at host on this phone's own subnets, by its host key (Remote.FindMoved).
        // Found: everything saved for the old address moves to the new one (known_hosts.txt, the headsets list with its name,
        // the address box and settings.txt). Returns the new address, or null. The sweep runs off the UI thread.
        DateTime lastSweep;

        async Task<string> FindMoved(string host)
        {
            lastSweep = DateTime.Now;
            string ip = await Task.Run(() => { try { return remote.FindMoved(host); } catch (Exception) { return null; } });
            if (ip == null || host != Host) return null;
            remote.MoveHost(host, ip);
            var list = Headsets();
            list.RemoveAll(h => h[0] == ip); // an older entry that happened to have this address
            foreach (var h in list) if (h[0] == host) h[0] = ip;
            SaveHeadsets(list);
            hostBox.Text = ip;
            settings.Host = ip;
            settings.Save(SettingsPath);
            Print(L.MonoF("Found the headset at its new address, {0}.", Prefs.Mask(ip)) + "\n", Ui.Muted);
            return ip;
        }

        void Print(string text, Color color) { terminal.Print(text, color); }
    }

    // Android's own square switch (linux/Ui.cs has the desktop SquareSwitch, a ToggleButton): a square track and a square thumb, no rounded corners. On: amber track, dark thumb on the right.
    // Off: grey outline, grey thumb on the left. Mirrors itself in right-to-left languages, like Android's own.
    class PhoneSwitch : Control
    {
        public bool On;

        public PhoneSwitch() { Width = 50; Height = 28; }

        public override void Render(DrawingContext ctx)
        {
            var track = new Rect(1, 1, 48, 26); // the 2 dp outline, centred on the edge
            var thumb = new Rect(On ? 27 : 5, 5, 18, 18);
            if (On) ctx.FillRectangle(Ui.B(Ui.Amber), new Rect(0, 0, 50, 28));
            else ctx.DrawRectangle(new Pen(Ui.B(Ui.Muted), 2), track);
            ctx.FillRectangle(Ui.B(On ? Ui.Bg : Ui.Muted), thumb);
        }
    }
}
