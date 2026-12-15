// Framenal translations, shared by the Windows, Linux and Android apps. C# 5 syntax only.
// The English text is the key: L.T("Connect") returns the translation, or the English if there isn't one.
// Translations live in lang/<code>.txt (embedded as lang.<code>.txt), one line each: English<TAB>translation.
// \n in a line means a new line. Lines starting with # are comments.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace Framenal
{
    static class L
    {
        public static readonly string[] Codes = { "en", "es", "fr", "de", "pt", "ru", "zh", "ja", "ko", "ar" };
        public static readonly string[] Names = { "English", "Español", "Français", "Deutsch", "Português", "Русский", "中文 (简体)", "日本語", "한국어", "العربية" };

        public static string Code = "en";
        public static bool Rtl { get { return Code == "ar"; } }
        public static string CurrentName { get { return Names[Array.IndexOf(Codes, Code)]; } }
        static Dictionary<string, string> map = new Dictionary<string, string>();

        // choice: a code from Codes, or "" to follow the system. system: the OS language when the caller knows it (Android).
        public static void Use(string choice, string system)
        {
            string c = Pick(choice);
            if (c == null) c = Pick(system ?? SystemLanguage());
            Code = c ?? "en";
            map = new Dictionary<string, string>();
            if (Code == "en") return;
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("lang." + Code + ".txt"))
                using (var r = new StreamReader(s, Encoding.UTF8))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        int tab = line.IndexOf('\t');
                        if (tab <= 0 || line.StartsWith("#")) continue;
                        string to = line.Substring(tab + 1).Trim();
                        if (to.Length > 0) map[line.Substring(0, tab).Replace("\\n", "\n")] = to.Replace("\\n", "\n");
                    }
                }
            }
            catch { Code = "en"; }
        }

        // "pt_BR.UTF-8", "zh-Hans", "de" -> a code from Codes, or null.
        // Traditional Chinese (zh-TW, zh-HK, zh-MO, zh-Hant) gets English: we only have Simplified.
        static string Pick(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return null;
            string two = tag.Trim().ToLowerInvariant();
            if (two.StartsWith("zh") && !two.Contains("hans") && (two.Contains("hant") || two.Contains("tw") || two.Contains("hk") || two.Contains("mo"))) return null;
            if (two.Length > 2) two = two.Substring(0, 2);
            return Array.IndexOf(Codes, two) >= 0 ? two : null;
        }

        static string SystemLanguage()
        {
            // Linux runs with invariant globalization, so read the usual variables there.
            foreach (var v in new[] { "LANGUAGE", "LC_ALL", "LC_MESSAGES", "LANG" })
            {
                string e = Environment.GetEnvironmentVariable(v);
                if (!string.IsNullOrEmpty(e) && e != "C" && !e.StartsWith("C.") && e != "POSIX") return e.Split(':')[0];
            }
            return CultureInfo.CurrentUICulture.Name;
        }

        // The translation of an English string. Leading and trailing new lines are kept outside the lookup.
        public static string T(string en)
        {
            if (map.Count == 0 || string.IsNullOrEmpty(en)) return en;
            string core = en.Trim('\n');
            string to;
            if (!map.TryGetValue(core, out to)) return en;
            int lead = en.Length - en.TrimStart('\n').Length, trail = en.Length - en.TrimEnd('\n').Length;
            return new string('\n', lead) + to + new string('\n', trail);
        }

        // Splits a list block ("1. a\n2. b" or "- a\n\n- b", already translated) into its items, without the
        // numbers or dashes, for the setup wizard's lists that draw their own.
        public static string[] ListItems(string block)
        {
            var items = new List<string>();
            foreach (string line in (block ?? "").Split('\n'))
            {
                string t = System.Text.RegularExpressions.Regex.Replace(line.Trim(), @"^(?:[-•・*]|\d+[.)．、])\s*", "");
                if (t.Length > 0) items.Add(t);
            }
            return items.ToArray();
        }

        // T, then string.Format: L.F("Update to {0} available", v).
        public static string F(string en, params object[] args) { return string.Format(T(en), args); }

        // For text printed into a terminal: a terminal can't join Arabic letters, so right-to-left languages get English.
        public static string Mono(string en) { return Rtl ? en : T(en); }
        public static string MonoF(string en, params object[] args) { return string.Format(Mono(en), args); }
    }
}
