// Framenal for Linux: entry point, app setup and where settings live.
using System;
using System.IO;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Framenal
{
    static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length > 0 && (args[0] == "--version" || args[0] == "-v"))
            {
                Console.WriteLine("Framenal " + AppVersion.Current);
                return 0;
            }
            SelfUpdate.CleanUpOld();
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp()
        {
            return AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .With(new X11PlatformOptions { WmClass = "framenal" });
        }
    }

    static class AppInfo
    {
        // The folder the program runs from. install.sh puts it in ~/.local/share/framenal.
        public static string InstallDir
        {
            get { return Path.GetDirectoryName(Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "framenal")); }
        }

        // ~/.config/framenal (settings.txt, commands.txt). The install folder may not be writable.
        public static string ConfigDir
        {
            get
            {
                var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
                if (string.IsNullOrEmpty(xdg))
                    xdg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
                var dir = Path.Combine(xdg, "framenal");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        // ~/.cache/framenal, for the helper script the setup wizard runs in a terminal.
        public static string CacheDir
        {
            get
            {
                var xdg = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
                if (string.IsNullOrEmpty(xdg))
                    xdg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
                var dir = Path.Combine(xdg, "framenal");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        static Bitmap logo;
        public static Bitmap Logo
        {
            get
            {
                if (logo == null)
                {
                    using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("framenal.png"))
                        if (s != null) logo = new Bitmap(s);
                }
                return logo;
            }
        }

        public static WindowIcon Icon
        {
            get
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("framenal.png"))
                    return s != null ? new WindowIcon(s) : null;
            }
        }
    }

    class App : Application
    {
        public override void Initialize()
        {
            RequestedThemeVariant = ThemeVariant.Dark;
            Styles.Add(new FluentTheme());
            Ui.Apply(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            var desktop = ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
            if (desktop != null) desktop.MainWindow = new MainWindow();
            base.OnFrameworkInitializationCompleted();
        }
    }
}
