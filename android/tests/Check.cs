using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace Framenal
{
    static class Check
    {
        static int Main(string[] args)
        {
            var dir = Path.Combine(Path.GetTempPath(), "framenal-android-check");
            Directory.CreateDirectory(dir);
            var remote = new Remote(dir);

            // The key line's shape. Whether a real server accepts it is the pairing check below.
            string pem = remote.PrivateKeyPem();
            var line = Remote.PublicKeyLine(pem).Split(' ');
            Assert(line[0] == "ssh-rsa" && line.Length == 3, "key line shape");

            var known = new Dictionary<string, string>();
            Assert(Remote.TrustHostKey(known, "h", "A"), "first key trusted");
            Assert(Remote.TrustHostKey(known, "h", "A"), "same key trusted");
            Assert(!Remote.TrustHostKey(known, "h", "B"), "changed key refused");

            if (args.Length == 2)
            {
                remote.InstallKey(args[0], args[1]);
                remote.Connect(args[0]);
                var outText = new StringBuilder();
                int? code = remote.Run("echo hi; echo oops >&2; exit 3", (t, e) => outText.Append(e ? "E:" : "O:").Append(t), CancellationToken.None).Result;
                Assert(code == 3 && outText.ToString().Contains("O:hi") && outText.ToString().Contains("E:oops"), "run over ssh: " + code + " " + outText);
                var cts = new CancellationTokenSource(1000);
                Assert(remote.Run("sleep 30", (t, e) => { }, cts.Token).Result == null, "stop");
            }
            Console.WriteLine("All checks passed.");
            return 0;
        }

        static void Assert(bool ok, string what)
        {
            if (!ok) { Console.WriteLine("FAILED: " + what); Environment.Exit(1); }
        }
    }
}
