// Framenal for Android: SSH done in-process with SSH.NET, since Android has no ssh program.
// Framenal makes its own key, installs it once with the headset password (never stored), then logs in with the key.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace Framenal
{
    // A terminal session on the headset: SSH.NET's ShellStream, or the simulator's fake one.
    interface IShell : IDisposable
    {
        event Action<byte[]> Data; // output, on any thread
        event Action Closed;
        void Send(byte[] bytes);
        void Resize(int cols, int rows);
    }

    class SshShell : IShell
    {
        readonly ShellStream s;
        public event Action<byte[]> Data;
        public event Action Closed;
        public SshShell(ShellStream stream)
        {
            s = stream;
            s.DataReceived += delegate(object o, ShellDataEventArgs e) { var d = Data; if (d != null) d(e.Data); };
            s.Closed += delegate { var c = Closed; if (c != null) c(); };
        }
        public void Send(byte[] b) { s.Write(b, 0, b.Length); s.Flush(); }
        public void Resize(int cols, int rows) { s.ChangeWindowSize((uint)cols, (uint)rows, 0, 0); }
        public void Dispose() { s.Dispose(); }
    }

    // Everything that talks to a headset goes through here, so the simulator build (Sim.cs) can stand in for it.
    class Remote : IDisposable
    {
        public const string User = "steamos";
        readonly string dir;
        SshClient client;
        string clientHost;

        public Remote(string dataDir) { dir = dataDir; }

        string KeyPath { get { return Path.Combine(dir, "framenal_rsa"); } }
        string KnownHostsPath { get { return Path.Combine(dir, "known_hosts.txt"); } }

        // Framenal's key, made on first use. RSA because .NET makes it with no extra library.
        public string PrivateKeyPem()
        {
            if (!File.Exists(KeyPath))
                using (var rsa = RSA.Create(3072))
                {
                    File.WriteAllText(KeyPath + ".tmp", rsa.ExportRSAPrivateKeyPem());
                    File.Move(KeyPath + ".tmp", KeyPath, true); // whole or not at all, if the app is killed mid-write
                }
            return File.ReadAllText(KeyPath);
        }

        // The authorized_keys line for a PEM key: "ssh-rsa <base64> framenal-android".
        public static string PublicKeyLine(string pem)
        {
            using (var rsa = RSA.Create())
            {
                rsa.ImportFromPem(pem);
                var p = rsa.ExportParameters(false);
                var blob = new MemoryStream();
                WriteSsh(blob, Encoding.ASCII.GetBytes("ssh-rsa"), false);
                WriteSsh(blob, p.Exponent, true);
                WriteSsh(blob, p.Modulus, true);
                return "ssh-rsa " + Convert.ToBase64String(blob.ToArray()) + " framenal-android";
            }
        }

        // An SSH "string" (4-byte big-endian length + bytes); an mpint gets a 0 byte first if its top bit is set.
        static void WriteSsh(Stream s, byte[] data, bool mpint)
        {
            int skip = 0;
            if (mpint) while (skip < data.Length - 1 && data[skip] == 0) skip++;
            bool pad = mpint && (data[skip] & 0x80) != 0;
            int len = data.Length - skip + (pad ? 1 : 0);
            s.Write(new[] { (byte)(len >> 24), (byte)(len >> 16), (byte)(len >> 8), (byte)len }, 0, 4);
            if (pad) s.WriteByte(0);
            s.Write(data, skip, data.Length - skip);
        }

        // Trust a headset's key the first time, then refuse a different one (ssh's accept-new).
        public static bool TrustHostKey(Dictionary<string, string> known, string host, string fingerprint)
        {
            string saved;
            if (known.TryGetValue(host, out saved)) return saved == fingerprint;
            known[host] = fingerprint;
            return true;
        }

        Dictionary<string, string> LoadKnown()
        {
            var d = new Dictionary<string, string>();
            if (File.Exists(KnownHostsPath))
                foreach (var line in File.ReadAllLines(KnownHostsPath))
                {
                    var parts = line.Split(' ');
                    if (parts.Length == 2) d[parts[0]] = parts[1];
                }
            return d;
        }

        ConnectionInfo Info(string host, AuthenticationMethod auth)
        {
            return new ConnectionInfo(host, 22, User, auth) { Timeout = TimeSpan.FromSeconds(8) };
        }

        SshClient Open(ConnectionInfo info, string host)
        {
            var known = LoadKnown();
            var c = new SshClient(info);
            bool changed = false;
            c.HostKeyReceived += delegate(object s, HostKeyEventArgs e)
            {
                e.CanTrust = TrustHostKey(known, host, e.FingerPrintSHA256);
                changed = !e.CanTrust;
                if (e.CanTrust) File.WriteAllLines(KnownHostsPath, known.Select(k => k.Key + " " + k.Value));
            };
            c.KeepAliveInterval = TimeSpan.FromSeconds(30);
            try { c.Connect(); }
            catch (SshConnectionException) when (changed)
            {
                c.Dispose();
                throw new InvalidOperationException("The headset's identity changed since last time. If you reset or replaced it, " +
                    "delete " + host + " from " + KnownHostsPath + " (or clear the app's data) and connect again.");
            }
            catch { c.Dispose(); throw; }
            return c;
        }

        // Logs in with Framenal's key. Throws SshAuthenticationException when the headset doesn't know the key yet.
        public virtual void Connect(string host)
        {
            if (client != null && client.IsConnected && clientHost == host) return;
            Disconnect();
            using (var key = new PrivateKeyFile(new MemoryStream(Encoding.ASCII.GetBytes(PrivateKeyPem()))))
                client = Open(Info(host, new PrivateKeyAuthenticationMethod(User, key)), host);
            clientHost = host;
        }

        // Logs in once with the password and adds Framenal's key to the headset, like the PC wizard's key step.
        public virtual void InstallKey(string host, string password)
        {
            var parts = PublicKeyLine(PrivateKeyPem()).Split(' ');
            string script =
                "mkdir -p ~/.ssh && touch ~/.ssh/authorized_keys && " +
                "(grep -qF '" + parts[1] + "' ~/.ssh/authorized_keys || echo '" + parts[0] + " " + parts[1] + " framenal-android' >> ~/.ssh/authorized_keys) && " +
                "chmod go-w ~ && chmod 700 ~/.ssh && chmod 600 ~/.ssh/authorized_keys";
            using (var c = Open(Info(host, new PasswordAuthenticationMethod(User, password)), host))
            using (var cmd = c.RunCommand(script))
                if (cmd.ExitStatus != 0) throw new InvalidOperationException("Couldn't add the key on the headset: " + cmd.Error);
        }

        // Runs one command with no terminal, streaming output lines. Returns the exit code, or null if stopped.
        public virtual async Task<int?> Run(string command, Action<string, bool> line, CancellationToken stop)
        {
            using (var cmd = client.CreateCommand(command))
            {
                var run = cmd.ExecuteAsync(stop);
                var pumps = Task.WhenAll(Pump(cmd.OutputStream, false, line), Pump(cmd.ExtendedOutputStream, true, line));
                try { await run; }
                catch (OperationCanceledException) { return null; }
                await pumps;
                return cmd.ExitStatus;
            }
        }

        // An interactive shell with a terminal (pty), for sudo, top and anything else that asks questions.
        public virtual IShell OpenShell(string host, int cols, int rows)
        {
            Connect(host);
            return new SshShell(client.CreateShellStream("xterm-256color", (uint)cols, (uint)rows, 0, 0, 64 * 1024));
        }

        // Finding headsets on the Wi-Fi.
        public virtual FindResult Find(List<string> names) { return Ssh.FindHost(names); }
        public virtual bool Reachable(string host) { return Ssh.Reachable(host, 22, 2500); }

        static async Task Pump(Stream s, bool isError, Action<string, bool> line)
        {
            using (var r = new StreamReader(s, Encoding.UTF8))
            {
                string l;
                while ((l = await r.ReadLineAsync()) != null) line(Ssh.AnsiCodes.Replace(l, "") + "\n", isError);
            }
        }

        public virtual void Disconnect()
        {
            if (client != null) client.Dispose();
            client = null;
        }

        public void Dispose() { Disconnect(); }
    }
}
