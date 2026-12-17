// Framenal for Android: the settings behind the cog. Kept in their own file next to settings.txt (which the PC apps share).
using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Framenal
{
    static class Prefs
    {
        static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "android-settings.txt");
        public static bool ShowPasswords;      // show-passwords: password prompts show what you type (not dots), and password=... in a line shows (not blocks)
        public static bool ShowSecrets = true;  // hide-secrets turns it off: then a token or key in a line shows as blocks in the box
        public static bool ShowIps = true;      // hide-ips turns it off: then IP addresses show as blocks too (for screen recording or streaming)
        public static bool WheelBuzz = true;    // no-wheel-buzz: a light tick for each step of the scroll wheel
        public static bool KeyBuzz = true;      // no-key-buzz: a light tap for the key bar, every button, menu item and switch
        public static bool WheelCounter = true; // no-wheel-counter turns it off: "3/12" by the wheel while going back through history
        public static bool ResetInMenu;         // reset-in-menu: Reset view goes in the hold menu instead of a button over the terminal

        public static void Load()
        {
            try
            {
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    if (line.Trim() == "show-passwords") ShowPasswords = true;
                    if (line.Trim() == "hide-secrets") ShowSecrets = false;
                    if (line.Trim() == "no-wheel-counter") WheelCounter = false;
                    if (line.Trim() == "no-wheel-buzz") WheelBuzz = false;
                    if (line.Trim() == "hide-ips") ShowIps = false;
                    if (line.Trim() == "no-key-buzz") KeyBuzz = false;
                    if (line.Trim() == "reset-in-menu") ResetInMenu = true;
                }
            }
            catch { } // no file yet: the defaults
        }

        public static void Save()
        {
            try { File.WriteAllText(FilePath, (ShowPasswords ? "show-passwords\n" : "") + (ShowSecrets ? "" : "hide-secrets\n") +
                (WheelCounter ? "" : "no-wheel-counter\n") + (WheelBuzz ? "" : "no-wheel-buzz\n") + (KeyBuzz ? "" : "no-key-buzz\n") + (ShowIps ? "" : "hide-ips\n") + (ResetInMenu ? "reset-in-menu\n" : "")); } catch { }
        }

        // A light buzz: a tick for the wheel, a tap for a key. Follows the phone's own touch-vibration setting.
        public static void Buzz(bool wheel)
        {
            if (!(wheel ? WheelBuzz : KeyBuzz) || OffScreen.Activity == null) return;
            try
            {
                OffScreen.Activity.Window.DecorView.PerformHapticFeedback(
                    wheel ? Android.Views.FeedbackConstants.ClockTick : Android.Views.FeedbackConstants.KeyboardTap);
            }
            catch { }
        }

        // Passwords in a line (Show passwords): password=..., sshpass -p ..., curl -u user:..., scheme://user:...@ (the value only).
        static readonly Regex Password = new Regex(
            @"\b(?:pass(?:word|wd)?|pwd)\b\s*[=: ]\s*(?<v>[^\s'""]+)|\bsshpass\s+-p\s*(?<v>\S+)|\s-u\s*[^\s:]+:(?<v>\S+)|://[^/\s:@]+:(?<v>[^@\s]+)@",
            RegexOptions.IgnoreCase);
        // Other secrets in a line (Show secrets off): token ..., secret=..., api_key=..., bearer ... (the value only).
        static readonly Regex Secret = new Regex(@"\b(?:token|secret|api[_-]?key|bearer)\b\s*[=: ]\s*(?<v>[^\s'""]+)", RegexOptions.IgnoreCase);
        // IPv4, and IPv6 written in full or with :: (not clock times like 08:30:53). Same as Privacy.Ip in src/Session.cs.
        static readonly Regex Ip = new Regex(
            @"(?<v>\b\d{1,3}(?:\.\d{1,3}){3}\b|\b(?:[0-9a-f]{1,4}:){7}[0-9a-f]{1,4}\b|\b[0-9a-f]{1,4}(?::[0-9a-f]{1,4})*::(?:[0-9a-f]{1,4}(?::[0-9a-f]{1,4})*)?\b)",
            RegexOptions.IgnoreCase);

        // The line as it should show: each character of a secret (and of an IP address, if asked) as a block. Same length.
        public static string Mask(string line)
        {
            if (string.IsNullOrEmpty(line)) return line;
            var c = line.ToCharArray();
            Action<Regex> hide = r =>
            {
                foreach (Match m in r.Matches(line))
                    foreach (Capture v in m.Groups["v"].Captures)
                        for (int i = v.Index; i < v.Index + v.Length; i++) c[i] = '\u2588';
            };
            if (!ShowPasswords) hide(Password);
            if (!ShowSecrets) hide(Secret);
            if (!ShowIps) hide(Ip);
            return new string(c);
        }
    }
}
