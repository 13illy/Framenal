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

        // What the last command printed: the lines after the last line that starts with prompt (where it was typed), up to
        // the new prompt, or to the cursor while it's still running. Wrapped lines are joined again. Null if not found.
        public static string OutputAfter(XtermSharp.Terminal term, string prompt)
        {
            if (string.IsNullOrEmpty(prompt) || term.Buffers.IsAlternateBuffer) return null;
            var buf = term.Buffer;
            Func<int, string> text = i => buf.Lines[i].TranslateToString(true, 0, -1).ToString();
            int cursor = buf.YBase + buf.Y, end = IsShellPrompt(text(cursor)) ? cursor : cursor + 1, start = end - 1;
            while (start >= 0 && !text(start).StartsWith(prompt)) start--;
            if (start < 0) return null;
            while (start + 1 < end && buf.Lines[start + 1].IsWrapped) start++; // a long command wraps onto more lines
            var sb = new System.Text.StringBuilder();
            for (int i = start + 1; i < end; i++) sb.Append(i > start + 1 && !buf.Lines[i].IsWrapped ? "\n" : "").Append(text(i));
            return sb.ToString().TrimEnd() + "\n";
        }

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
