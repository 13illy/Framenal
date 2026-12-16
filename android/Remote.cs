// Framenal for Android: SSH done in-process with SSH.NET, since Android has no ssh program.
// Framenal makes its own key, installs it once with the headset password (never stored), then logs in with the key.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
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

    // An address found by the sweep, with its host key (src/Core.cs's FindResult stays as the PC apps use it).
    class SweepResult : FindResult { public string Fingerprint; }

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

        protected Dictionary<string, string> LoadKnown()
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

        protected void SaveKnown(Dictionary<string, string> known)
        {
            File.WriteAllLines(KnownHostsPath, known.Select(k => k.Key + " " + k.Value));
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
                if (e.CanTrust) SaveKnown(known);
            };
            c.KeepAliveInterval = TimeSpan.FromSeconds(30);
            try { c.Connect(); }
            catch (SshConnectionException) when (changed)
            {
                c.Dispose();
                throw new InvalidOperationException(L.F("The headset's identity changed since last time. If you reset or replaced it, delete {0} from {1} (or clear the app's data) and connect again.", host, KnownHostsPath));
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
                if (cmd.ExitStatus != 0) throw new InvalidOperationException(L.F("Couldn't add the key on the headset: {0}", cmd.Error));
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

        // ---------- the headset on another network, like this phone's own hotspot ----------
        // There, the saved IP is from the old network and .local names don't resolve (the phone looks names up over
        // mobile data). So: try port 22 on every address of the subnets this phone is on, and know a paired headset by
        // its host key, never by its name or address.

        // Every IPv4 address on this phone's subnets (Wi-Fi, and its hotspot when it's on), at most a /24 each.
        public virtual List<string> LocalSubnetHosts()
        {
            var hosts = new List<string>();
            foreach (var a in LocalAddresses())
                foreach (var h in SubnetHosts(a.Item1, a.Item2))
                    if (!hosts.Contains(h)) hosts.Add(h);
            return hosts;
        }

        // The addresses on one subnet, without the network and broadcast addresses and without our own. Wider than a /24
        // counts as the /24 around our address (a sweep stays under 5 s).
        public static List<string> SubnetHosts(IPAddress own, int prefix)
        {
            var hosts = new List<string>();
            if (own.AddressFamily != AddressFamily.InterNetwork || prefix > 30) return hosts;
            if (prefix < 24) prefix = 24;
            var b = own.GetAddressBytes();
            uint me = (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
            uint size = 1u << (32 - prefix), net = me & ~(size - 1);
            for (uint a = net + 1; a < net + size - 1; a++)
                if (a != me) hosts.Add((a >> 24) + "." + ((a >> 16) & 255) + "." + ((a >> 8) & 255) + "." + (a & 255));
            return hosts;
        }

        // This phone's IPv4 addresses with their prefix length, from every interface that isn't down or loopback
        // (wlan0, and the hotspot's ap0 / swlan0 / wlan1 / softap0). .NET first; if it sees none, Android's own list.
        static List<Tuple<IPAddress, int>> LocalAddresses()
        {
            var list = new List<Tuple<IPAddress, int>>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus == OperationalStatus.Down || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var u in ni.GetIPProperties().UnicastAddresses)
                        if (u.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(u.Address))
                        {
                            int prefix = 24;
                            try { prefix = u.PrefixLength; } catch { }
                            list.Add(Tuple.Create(u.Address, prefix));
                        }
                }
            }
            catch { }
#if ANDROID
            if (list.Count == 0)
                try
                {
                    var all = Java.Net.NetworkInterface.NetworkInterfaces;
                    while (all != null && all.HasMoreElements)
                    {
                        var ni = (Java.Net.NetworkInterface)all.NextElement();
                        if (!ni.IsUp || ni.IsLoopback) continue;
                        foreach (var ia in ni.InterfaceAddresses)
                        {
                            IPAddress ip;
                            if (ia.Address is Java.Net.Inet4Address && IPAddress.TryParse(ia.Address.HostAddress, out ip))
                                list.Add(Tuple.Create(ip, (int)ia.NetworkPrefixLength));
                        }
                    }
                }
                catch { }
#endif
            return list;
        }

        // The SHA-256 fingerprint of the host key at this address, or null. The handshake is stopped before logging in,
        // and known_hosts.txt is never written.
        public virtual string HostKeyFingerprint(string ip)
        {
            string fp = null;
            try
            {
                var info = new ConnectionInfo(ip, 22, User, new NoneAuthenticationMethod(User)) { Timeout = TimeSpan.FromSeconds(3) };
                using (var c = new SshClient(info))
                {
                    c.HostKeyReceived += delegate(object s, HostKeyEventArgs e) { fp = e.FingerPrintSHA256; e.CanTrust = false; };
                    c.Connect();
                }
            }
            catch { } // refusing the key always ends here
            return fp;
        }

        // Every address on this phone's subnets that answers SSH, with its host key. 64 tries at a time, 400 ms each.
        public virtual List<SweepResult> Sweep()
        {
            var open = new List<string>();
            using (var gate = new SemaphoreSlim(64))
                Task.WaitAll(LocalSubnetHosts().Select(async ip =>
                {
                    await gate.WaitAsync();
                    try { if (await AnswersSsh(ip, 400)) lock (open) open.Add(ip); }
                    finally { gate.Release(); }
                }).ToArray());
            var found = open.Select(ip => Task.Run(() => new SweepResult { Name = ip, Ip = ip, PortOpen = true, Fingerprint = HostKeyFingerprint(ip) })).ToArray();
            Task.WaitAll(found);
            return found.Select(t => t.Result).OrderBy(r => IPAddress.Parse(r.Ip).GetAddressBytes().Aggregate(0L, (n, x) => n * 256 + x)).ToList();
        }

        static async Task<bool> AnswersSsh(string ip, int timeoutMs)
        {
            using (var c = new TcpClient(AddressFamily.InterNetwork))
            {
                var connect = c.ConnectAsync(IPAddress.Parse(ip), 22);
                if (await Task.WhenAny(connect, Task.Delay(timeoutMs)) != connect) return false; // closing the socket ends the try
                try { await connect; return true; } catch { return false; }
            }
        }

        // A paired headset that no longer answers at oldHost: its new address on this phone's subnets, found by the host key
        // saved when it was paired, or null. An SSH server with any other key is never taken for it.
        public virtual string FindMoved(string oldHost)
        {
            string fp;
            if (!LoadKnown().TryGetValue(oldHost, out fp)) return null;
            var hit = Sweep().FirstOrDefault(r => r.Fingerprint == fp && r.Ip != oldHost);
            return hit == null ? null : hit.Ip;
        }

        // The headset moved: its saved host key now belongs to the new address.
        public void MoveHost(string oldHost, string newHost)
        {
            var known = LoadKnown();
            string fp;
            if (!known.TryGetValue(oldHost, out fp)) return;
            known.Remove(oldHost);
            known[newHost] = fp;
            SaveKnown(known);
        }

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
