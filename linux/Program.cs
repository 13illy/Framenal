// Framenal for Linux: entry point, app setup and where settings live.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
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
            FontLibrary.LoadOwnHarfBuzz();
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp()
        {
            return AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .With(new X11PlatformOptions { WmClass = "framenal" });
        }
    }

    // The text-shaping library (HarfBuzz) ships inside Framenal, but the system's FreeType can load the
    // system's own copy too: it does when it builds the font cache, so on a first launch with no cache
    // (SteamOS keeps none system-wide). The bundled copy's calls to its own functions then land in the
    // system copy, and the mix crashes ("free(): invalid pointer"). Loading the bundled copy first with
    // RTLD_DEEPBIND makes it always use its own functions. Best effort: on any failure, start as before.
    static class FontLibrary
    {
        const int RTLD_NOW = 2, RTLD_DEEPBIND = 8;

        [DllImport("libc.so.6", EntryPoint = "dlopen")]
        static extern IntPtr DlOpen(string file, int mode);

        public static void LoadOwnHarfBuzz()
        {
            if (!OperatingSystem.IsLinux()) return;
            try
            {
                var dirs = (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string ?? "") + Path.PathSeparator + AppContext.BaseDirectory;
                foreach (var dir in dirs.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                {
                    var lib = Path.Combine(dir, "libHarfBuzzSharp.so");
                    if (File.Exists(lib)) { DlOpen(lib, RTLD_NOW | RTLD_DEEPBIND); return; }
                }
            }
            catch { }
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
