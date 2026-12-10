// Framenal update check: asks the public repo's latest GitHub Release whether a newer version exists,
// and downloads the installer for this platform. No UI and no Windows-only APIs, so the Linux build
// can share it. The version itself comes from VERSION at the repo root (build.ps1 bakes it into
// AppVersion.Current).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Framenal
{
    class ReleaseInfo
    {
        public string Version;     // "1.2.0" (tag without the leading v)
        public string Name;        // release title
        public string Notes;       // release body (markdown)
        public string PageUrl;     // release page on github.com
        public string AssetName;   // installer file for this platform, or null if the release has none
        public string AssetUrl;
        public string AssetSha256; // lower-case hex from GitHub's asset digest, or null
        public long AssetSize;
    }

    static class Updater
    {
        public const string Repo = "13illy/Framenal";
        public const string ReleasesPage = "https://github.com/" + Repo + "/releases/latest";
        const string LatestApi = "https://api.github.com/repos/" + Repo + "/releases/latest";

        // The release asset this platform updates from: the Windows installer, or the Linux tarball for
        // this CPU (Linux installs and updates through install.sh, which fetches the same tarball).
        public static string PlatformAsset
        {
            get
            {
                if (!IsUnix) return "FramenalSetup.exe";
                string arch = (Environment.GetEnvironmentVariable("HOSTTYPE") ?? "").ToLowerInvariant();
                if (arch.Length == 0) arch = Uname("-m");
                return (arch == "aarch64" || arch == "arm64") ? "framenal-linux-aarch64.tar.gz" : "framenal-linux-x86_64.tar.gz";
            }
        }

        public static bool IsUnix
        {
            get { var p = Environment.OSVersion.Platform; return p == PlatformID.Unix || p == PlatformID.MacOSX; }
        }

        static string Uname(string flag)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo("uname", flag);
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                using (var pr = System.Diagnostics.Process.Start(psi))
                {
                    string o = pr.StandardOutput.ReadToEnd().Trim().ToLowerInvariant();
                    pr.WaitForExit(2000);
                    return o;
                }
            }
            catch { return ""; }
        }

        // Returns the latest published release. Throws on network or parse errors.
        public static ReleaseInfo FetchLatest()
        {
            EnableTls12();
            var req = (HttpWebRequest)WebRequest.Create(LatestApi);
            req.UserAgent = "Framenal/" + AppVersion.Current;
            req.Accept = "application/vnd.github+json";
            req.Timeout = 15000;
            req.ReadWriteTimeout = 15000;
            string json;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                json = reader.ReadToEnd();

            var root = MiniJson.Parse(json) as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException("Unexpected reply from GitHub.");
            var info = new ReleaseInfo();
            string tag = Str(root, "tag_name");
            if (string.IsNullOrEmpty(tag)) throw new InvalidDataException("The latest release has no version tag.");
            info.Version = tag.TrimStart('v', 'V');
            info.Name = Str(root, "name") ?? ("Framenal " + info.Version);
            info.Notes = Str(root, "body") ?? "";
            info.PageUrl = Str(root, "html_url") ?? ReleasesPage;

            var assets = root.ContainsKey("assets") ? root["assets"] as List<object> : null;
            if (assets != null)
            {
                foreach (var a in assets)
                {
                    var asset = a as Dictionary<string, object>;
                    if (asset == null || !string.Equals(Str(asset, "name"), PlatformAsset, StringComparison.OrdinalIgnoreCase)) continue;
                    info.AssetName = Str(asset, "name");
                    info.AssetUrl = Str(asset, "browser_download_url");
                    string digest = Str(asset, "digest");
                    if (digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                        info.AssetSha256 = digest.Substring(7).ToLowerInvariant();
                    object size;
                    if (asset.TryGetValue("size", out size) && size is double) info.AssetSize = (long)(double)size;
                    break;
                }
            }
            return info;
        }

        public static bool IsNewer(string candidate)
        {
            return Compare(candidate, AppVersion.Current) > 0;
        }

        // Compares dotted versions numerically ("1.10.0" > "1.9.2"). Anything after '-' or '+' is ignored.
        public static int Compare(string a, string b)
        {
            int[] x = Parts(a), y = Parts(b);
            for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
            {
                int xi = i < x.Length ? x[i] : 0, yi = i < y.Length ? y[i] : 0;
                if (xi != yi) return xi < yi ? -1 : 1;
            }
            return 0;
        }

        static int[] Parts(string v)
        {
            v = (v ?? "").Trim().TrimStart('v', 'V');
            int cut = v.IndexOfAny(new[] { '-', '+', ' ' });
            if (cut >= 0) v = v.Substring(0, cut);
            var bits = v.Split('.');
            var result = new int[bits.Length];
            for (int i = 0; i < bits.Length; i++)
            {
                int n;
                result[i] = int.TryParse(bits[i], NumberStyles.None, CultureInfo.InvariantCulture, out n) ? n : 0;
            }
            return result;
        }

        // Downloads the release's installer into a temp folder and checks it against GitHub's SHA-256.
        // progress gets 0-100 (or -1 when the size is unknown). Returns the file path.
        public static string Download(ReleaseInfo release, Action<int> progress)
        {
            if (string.IsNullOrEmpty(release.AssetUrl)) throw new InvalidOperationException("This release has no " + PlatformAsset + " to download.");
            // Never run a download that can't be checked.
            if (string.IsNullOrEmpty(release.AssetSha256) || release.AssetSha256.Length != 64)
                throw new InvalidDataException("This release has no checksum, so it can't be checked. Download it from the website instead.");
            EnableTls12();
            string dir = Path.Combine(Path.GetTempPath(), "Framenal-update");
            Directory.CreateDirectory(dir);
            string ext = Path.GetExtension(release.AssetName);
            if (release.AssetName.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)) ext = ".tar.gz";
            string name = Path.GetFileName(release.AssetName);
            name = name.Substring(0, name.Length - ext.Length) + "-" + release.Version + ext;
            string path = Path.Combine(dir, name);
            string partial = path + ".part";

            var req = (HttpWebRequest)WebRequest.Create(release.AssetUrl);
            req.UserAgent = "Framenal/" + AppVersion.Current;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            using (var sha = SHA256.Create())
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var input = resp.GetResponseStream())
                using (var file = File.Create(partial))
                {
                    long total = resp.ContentLength > 0 ? resp.ContentLength : release.AssetSize;
                    long done = 0;
                    int last = -2;
                    var buf = new byte[65536];
                    int n;
                    while ((n = input.Read(buf, 0, buf.Length)) > 0)
                    {
                        file.Write(buf, 0, n);
                        sha.TransformBlock(buf, 0, n, null, 0);
                        done += n;
                        int pct = total > 0 ? (int)Math.Min(100, done * 100 / total) : -1;
                        if (pct != last && progress != null) { last = pct; progress(pct); }
                    }
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                }
                string got = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                if (got != release.AssetSha256)
                {
                    try { File.Delete(partial); } catch { }
                    throw new InvalidDataException("The download didn't match the release's checksum. Try again, or download it from the website.");
                }
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(partial, path);
            return path;
        }

        static void EnableTls12()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
        }

        static string Str(Dictionary<string, object> obj, string key)
        {
            object v;
            return obj.TryGetValue(key, out v) ? v as string : null;
        }
    }

    // Just enough JSON for the GitHub API: objects become Dictionary<string, object>, arrays List<object>,
    // numbers double, plus string, bool and null.
    static class MiniJson
    {
        public static object Parse(string text)
        {
            int i = 0;
            object v = Value(text, ref i);
            return v;
        }

        static void Ws(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        static object Value(string s, ref int i)
        {
            Ws(s, ref i);
            if (i >= s.Length) throw new InvalidDataException("Unexpected end of JSON.");
            char c = s[i];
            if (c == '{')
            {
                var obj = new Dictionary<string, object>();
                i++; Ws(s, ref i);
                if (s[i] == '}') { i++; return obj; }
                while (true)
                {
                    Ws(s, ref i);
                    string key = ReadString(s, ref i);
                    Ws(s, ref i);
                    if (s[i] != ':') throw new InvalidDataException("Expected ':' in JSON.");
                    i++;
                    obj[key] = Value(s, ref i);
                    Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return obj; }
                    throw new InvalidDataException("Expected ',' or '}' in JSON.");
                }
            }
            if (c == '[')
            {
                var list = new List<object>();
                i++; Ws(s, ref i);
                if (s[i] == ']') { i++; return list; }
                while (true)
                {
                    list.Add(Value(s, ref i));
                    Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return list; }
                    throw new InvalidDataException("Expected ',' or ']' in JSON.");
                }
            }
            if (c == '"') return ReadString(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (i == start) throw new InvalidDataException("Unexpected character in JSON.");
            return double.Parse(s.Substring(start, i - start), CultureInfo.InvariantCulture);
        }

        static string ReadString(string s, ref int i)
        {
            if (s[i] != '"') throw new InvalidDataException("Expected a string in JSON.");
            i++;
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u': sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber)); i += 4; break;
                    default: sb.Append(e); break;
                }
            }
            throw new InvalidDataException("Unterminated string in JSON.");
        }
    }
}
