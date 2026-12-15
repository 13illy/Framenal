// Framenal for Android: reads the terminal's current line to spot a password prompt or a choice like [Y/n].
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Framenal
{
    static class Prompts
    {
        static readonly Regex Password = new Regex(@"\b(password|passphrase|passcode|pin)( for [^:]*)?:\s*$", RegexOptions.IgnoreCase);
        // The last bracketed group with a slash in it: [Y/n], (y/N), [yes/no], (yes/no/[fingerprint]).
        static readonly Regex Choice = new Regex(@"[\[(]([^\[\]()]*/[^()]*?)[\])][^\[\]()]*$");

        // shortcut: a line ending in $, # or > is taken as a shell prompt; a custom prompt ending otherwise gets raw arrows
        public static bool IsShellPrompt(string line) { var t = (line ?? "").TrimEnd(); return t.EndsWith("$") || t.EndsWith("#") || t.EndsWith(">"); }

        public static bool IsPassword(string line) { return Password.IsMatch(line ?? ""); }

        // The answers to offer as buttons, as they should be typed, or an empty list.
        public static List<string> Choices(string line)
        {
            var m = Choice.Match((line ?? "").TrimEnd());
            if (!m.Success) return new List<string>();
            var opts = m.Groups[1].Value.Split('/')
                        .Select(o => o.Trim(' ', '[', ']', '(', ')'))
                        .Where(o => o.Length > 0 && o.Length <= 12 && !o.Contains(' '))
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return opts.Count >= 2 && opts.Count <= 5 ? opts.Select(o => o.ToLowerInvariant()).ToList() : new List<string>();
        }
    }
}
