// Framenal - send commands to a Steam Frame over SSH.
// Build with build.ps1 (uses the C# compiler that ships with Windows; C# 5 syntax only).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Framenal")]
[assembly: AssemblyProduct("Framenal")]
[assembly: AssemblyDescription("Send commands to a Steam Frame over SSH")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace Framenal
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    class QuickCommand
    {
        public string Label;
        public string Command;
        public bool Confirm;
        public bool InWindow;
    }

    partial class MainForm : Form
    {
        const string DefaultCommands =
@"# Framenal quick commands - one per line:   Label | command
# Put ! before the label to ask ""are you sure?"" first.
# Put > before the label to run it in its own terminal window
#   (needed for sudo, password prompts, or live programs like top).
# Save this file, then click Reload in Framenal.

Who / uptime | echo ""$(whoami)@$(hostname) - up $(uptime -p)""
Battery | for b in /sys/class/power_supply/*; do echo ""$(basename $b): $(cat $b/capacity 2>/dev/null)% $(cat $b/status 2>/dev/null)""; done
Temperatures | for z in /sys/class/thermal/thermal_zone*; do echo ""$(cat $z/type): $(( $(cat $z/temp) / 1000 )) C""; done
Disk space | df -h / /home
Memory | free -h
Top CPU processes | ps -eo pid,pcpu,pmem,etime,comm --sort=-pcpu | head -15
Network addresses | ip -brief addr
SteamOS version | cat /etc/os-release
Recent system log | journalctl -n 60 --no-pager
> Live process monitor | top
!> Reboot headset | sudo reboot
";

        static readonly Regex Ansi = new Regex(@"\x1B\[[0-9;?]*[A-Za-z]|\x1B\][^\x07]*\x07");

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string appName, string idList);

        // Header
        BufferedPanel header;
        FlatButton connectBtn, shellBtn, setupBtn;
        Panel hostInput;
        TextBox hostBox;
        Image logo;
        int statusX, hostLabelX;
        string statusText = "not checked";
        Color statusColor = Theme.Dim;

        // Body
        RichTextBox output;
        FlowLayoutPanel quickList;
        BufferedPanel bottom;
        Panel cmdInput;
        TextBox cmdBox;
        FlatButton runBtn, stopBtn, clearBtn;
        ToolTip tips = new ToolTip();

        Process proc;
        bool stopRequested;
        bool setupDone;
        string lastCommand;
        DateTime commandStarted;
        bool needsTty;
        readonly List<string> history = new List<string>();
        int historyIndex;

        readonly string appDir;
        readonly string commandsFile;
        readonly string settingsFile;

        public MainForm()
        {
            appDir = AppDomain.CurrentDomain.BaseDirectory;
            commandsFile = Path.Combine(appDir, "commands.txt");
            settingsFile = Path.Combine(appDir, "settings.txt");

            Text = "Framenal";
            Width = 1140;
            Height = 740;
            MinimumSize = new Size(1020, 520);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Ui;
            LoadImages();
            SetUpTooltips();

            BuildHeader();
            var main = BuildOutput();
            var quick = BuildQuickPanel();
            BuildBottom();

            // Last added is docked first: header, bottom, quick panel, then output fills the rest.
            Controls.Add(main);
            Controls.Add(quick);
            Controls.Add(bottom);
            Controls.Add(header);

            LoadSettings();
            LoadQuickCommands();

            Shown += delegate
            {
                LayoutHeader();
                LayoutBottom();
                Append("Framenal - runs commands on your Steam Frame over SSH.\n", Theme.Amber);
                Append("Type a command below and press Enter. Commands that need a real terminal (sudo, top,\n" +
                       "installers that ask questions) open in their own window by themselves.\n" +
                       "Ctrl+Enter always uses a window, Ctrl+Shift+Enter always runs here.\n", Theme.Muted);
                cmdBox.Focus();
                if (setupDone) TestConnection();
                else BeginInvoke(new Action(OpenSetup)); // first launch: walk through connecting
                StartWatching();
            };
            FormClosing += delegate
            {
                StopWatching();
                SaveSettings();
                if (proc != null) { try { proc.Kill(); } catch { } }
            };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int on = 1;
            try
            {
                // Dark title bar (Windows 10 2004+ uses 20, older builds 19).
                if (DwmSetWindowAttribute(Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref on, 4);
            }
            catch { }
        }

        static void DarkScrollbars(Control c)
        {
            c.HandleCreated += delegate { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } };
        }

        void LoadImages()
        {
            var asm = Assembly.GetExecutingAssembly();
            try
            {
                using (var s = asm.GetManifestResourceStream("Framenal.ico")) if (s != null) Icon = new Icon(s);
                using (var s = asm.GetManifestResourceStream("logo.png")) if (s != null) logo = new Bitmap(Image.FromStream(s));
            }
            catch { }
        }

        void SetUpTooltips()
        {
            tips.OwnerDraw = true;
            tips.Popup += delegate(object s, PopupEventArgs e)
            {
                var sz = TextRenderer.MeasureText(tips.GetToolTip(e.AssociatedControl), Theme.Ui);
                e.ToolTipSize = new Size(sz.Width + 18, sz.Height + 12);
            };
            tips.Draw += delegate(object s, DrawToolTipEventArgs e)
            {
                using (var b = new SolidBrush(Color.FromArgb(20, 18, 14))) e.Graphics.FillRectangle(b, e.Bounds);
                using (var p = new Pen(Theme.ButtonBorder)) e.Graphics.DrawRectangle(p, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
                TextRenderer.DrawText(e.Graphics, e.ToolTipText, Theme.Ui,
                    new Rectangle(9, 6, e.Bounds.Width - 18, e.Bounds.Height - 12), Theme.Text, TextFormatFlags.Left);
            };
        }

        // ---------- layout ----------

        void BuildHeader()
        {
            header = new BufferedPanel();
            header.Dock = DockStyle.Top;
            header.Height = 76;
            header.Paint += Header_Paint;
            header.Resize += delegate { LayoutHeader(); };

            connectBtn = new FlatButton("CONNECT", true);
            connectBtn.Click += delegate { TestConnection(); };
            tips.SetToolTip(connectBtn, "Check the headset is reachable and the SSH key works.");

            shellBtn = new FlatButton("Shell", false);
            shellBtn.Click += delegate { OpenShell(); };
            tips.SetToolTip(shellBtn, "Open a full interactive SSH session in its own window.");

            setupBtn = new FlatButton("Setup", false);
            setupBtn.Click += delegate { OpenSetup(); };
            tips.SetToolTip(setupBtn, "Walk through connecting this PC to the headset (Developer Mode, SSH, password-free login).");

            hostBox = new TextBox();
            hostInput = MakeInput(hostBox, Theme.Ui);
            tips.SetToolTip(hostBox, "SSH host: 'frame' (from your SSH config), or steamos@<ip address>");

            header.Controls.Add(connectBtn);
            header.Controls.Add(hostInput);
            header.Controls.Add(shellBtn);
            header.Controls.Add(setupBtn);
        }

        void LayoutHeader()
        {
            if (header == null) return;
            int by = (header.Height - 32) / 2;
            int titleW = TextRenderer.MeasureText("FRAMENAL", Theme.Title).Width;
            statusX = 74 + titleW + 12;
            int nameW = TextRenderer.MeasureText("STEAM FRAME", Theme.UiBold).Width;
            connectBtn.Location = new Point(statusX + 14 + nameW + 6, by);
            setupBtn.Location = new Point(header.Width - 16 - setupBtn.Width, by);
            shellBtn.Location = new Point(setupBtn.Left - 8 - shellBtn.Width, by);
            hostInput.Size = new Size(130, 32);
            hostInput.Location = new Point(shellBtn.Left - 14 - hostInput.Width, by);
            hostLabelX = hostInput.Left - 6 - TextRenderer.MeasureText("HOST", Theme.UiBold).Width;
            header.Invalidate();
        }

        void Header_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            int h = header.Height;
            var vc = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine;
            if (logo != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(logo, new Rectangle(16, (h - 46) / 2, 46, 46));
            }
            TextRenderer.DrawText(g, "FRAMENAL", Theme.Title, new Rectangle(74, 0, 300, h), Theme.Text, vc);
            using (var b = new SolidBrush(statusColor)) g.FillRectangle(b, statusX, h / 2 - 4, 8, 8);
            TextRenderer.DrawText(g, "STEAM FRAME", Theme.UiBold, new Rectangle(statusX + 12, 0, 200, h), Theme.Text, vc);
            int detailX = connectBtn.Right + 12;
            int detailW = Math.Max(0, hostLabelX - 12 - detailX);
            TextRenderer.DrawText(g, statusText, Theme.Ui, new Rectangle(detailX, 0, detailW, h), Theme.Muted, vc | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, "HOST", Theme.UiBold, new Rectangle(hostLabelX, 0, 60, h), Theme.Muted, vc);
            using (var p = new Pen(Theme.Line)) g.DrawLine(p, 0, h - 1, header.Width, h - 1);
        }

        Control BuildOutput()
        {
            var holder = new BufferedPanel();
            holder.Dock = DockStyle.Fill;
            holder.Padding = new Padding(22, 20, 18, 18);
            holder.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var p = new Pen(Theme.LineAccent))
                {
                    p.DashStyle = DashStyle.Dash;
                    e.Graphics.DrawRectangle(p, 14, 14, holder.Width - 29, holder.Height - 27);
                }
            };

            output = new RichTextBox();
            output.Dock = DockStyle.Fill;
            output.ReadOnly = true;
            output.BackColor = Theme.Bg;
            output.ForeColor = Theme.Text;
            output.BorderStyle = BorderStyle.None;
            output.Font = Theme.Mono;
            output.WordWrap = false;
            output.DetectUrls = false;
            DarkScrollbars(output);
            holder.Controls.Add(output);
            return holder;
        }

        Control BuildQuickPanel()
        {
            var panel = new BufferedPanel();
            panel.Dock = DockStyle.Right;
            panel.Width = 260;
            panel.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, 0, 0, panel.Height);
            };

            var title = new BufferedPanel();
            title.Dock = DockStyle.Top;
            title.Height = 40;
            title.Paint += delegate(object s, PaintEventArgs e)
            {
                TextRenderer.DrawText(e.Graphics, "QUICK COMMANDS", Theme.Ui, new Rectangle(16, 0, title.Width, title.Height),
                    Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
                using (var p = new Pen(Theme.LineAccent)) e.Graphics.DrawLine(p, 1, title.Height - 1, title.Width, title.Height - 1);
                using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, 0, 0, title.Height);
            };

            quickList = new FlowLayoutPanel();
            quickList.Dock = DockStyle.Fill;
            quickList.FlowDirection = FlowDirection.TopDown;
            quickList.WrapContents = false;
            quickList.AutoScroll = true;
            quickList.Padding = new Padding(16, 14, 4, 8);
            DarkScrollbars(quickList);

            var foot = new BufferedPanel();
            foot.Dock = DockStyle.Bottom;
            foot.Height = 52;
            var edit = new FlatButton("Edit list", false);
            edit.Location = new Point(16, 10);
            edit.Click += delegate
            {
                try { Process.Start("notepad.exe", "\"" + commandsFile + "\""); }
                catch (Exception ex) { Append(ex.Message + "\n", Theme.ErrText); }
            };
            tips.SetToolTip(edit, "Open commands.txt in Notepad. Save it, then click Reload.");
            var reload = new FlatButton("Reload", false);
            reload.Location = new Point(edit.Right + 8, 10);
            reload.Click += delegate { LoadQuickCommands(); };
            foot.Controls.Add(edit);
            foot.Controls.Add(reload);
            foot.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, 0, 0, foot.Height);
            };

            // Fill first, then edges.
            panel.Controls.Add(quickList);
            panel.Controls.Add(foot);
            panel.Controls.Add(title);
            return panel;
        }

        void BuildBottom()
        {
            bottom = new BufferedPanel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 60;
            bottom.Resize += delegate { LayoutBottom(); };
            bottom.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, 0, bottom.Width, 0);
                TextRenderer.DrawText(e.Graphics, ">", Theme.Title, new Rectangle(16, 1, 20, bottom.Height),
                    Theme.Amber, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            };

            cmdBox = new TextBox();
            cmdBox.KeyDown += CmdBox_KeyDown;
            cmdInput = MakeInput(cmdBox, new Font("Consolas", 11f));
            tips.SetToolTip(cmdBox, "Enter = run (opens a window by itself when the command needs a terminal).\n" +
                "Ctrl+Enter = always in its own window.  Ctrl+Shift+Enter = always here.  Up/Down = history.");

            runBtn = new FlatButton("RUN", true);
            runBtn.Click += delegate { RunTyped(false, false); };
            stopBtn = new FlatButton("Stop", false);
            stopBtn.Click += delegate { StopCommand(); };
            stopBtn.Enabled = false;
            clearBtn = new FlatButton("Clear", false);
            clearBtn.Click += delegate { output.Clear(); };

            bottom.Controls.Add(cmdInput);
            bottom.Controls.Add(runBtn);
            bottom.Controls.Add(stopBtn);
            bottom.Controls.Add(clearBtn);
        }

        void LayoutBottom()
        {
            if (bottom == null) return;
            int by = (bottom.Height - 32) / 2 + 1;
            clearBtn.Location = new Point(bottom.Width - 16 - clearBtn.Width, by);
            stopBtn.Location = new Point(clearBtn.Left - 8 - stopBtn.Width, by);
            runBtn.Location = new Point(stopBtn.Left - 8 - runBtn.Width, by);
            cmdInput.Location = new Point(38, by);
            cmdInput.Size = new Size(Math.Max(100, runBtn.Left - 12 - 38), 32);
        }

        internal static Panel MakeInput(TextBox tb, Font font)
        {
            var holder = new BufferedPanel();
            holder.BackColor = Theme.Input;
            holder.Size = new Size(200, 32);
            holder.Cursor = Cursors.IBeam;
            tb.BorderStyle = BorderStyle.None;
            tb.BackColor = Theme.Input;
            tb.ForeColor = Theme.Text;
            tb.Font = font;
            holder.Controls.Add(tb);
            holder.Resize += delegate
            {
                tb.Width = holder.Width - 20;
                tb.Location = new Point(10, (holder.Height - tb.Height) / 2);
            };
            holder.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var p = new Pen(tb.Focused ? Theme.Amber : Theme.ButtonBorder))
                    e.Graphics.DrawRectangle(p, 0, 0, holder.Width - 1, holder.Height - 1);
            };
            tb.GotFocus += delegate { holder.Invalidate(); };
            tb.LostFocus += delegate { holder.Invalidate(); };
            holder.Click += delegate { tb.Focus(); };
            return holder;
        }

        // ---------- settings & quick commands ----------

        void LoadSettings()
        {
            hostBox.Text = "frame";
            try
            {
                if (File.Exists(settingsFile))
                {
                    foreach (var line in File.ReadAllLines(settingsFile))
                    {
                        if (line.StartsWith("host=") && line.Length > 5) hostBox.Text = line.Substring(5).Trim();
                        if (line.Trim() == "setup=done") setupDone = true;
                    }
                }
            }
            catch { }
        }

        void SaveSettings()
        {
            try
            {
                File.WriteAllText(settingsFile, "host=" + hostBox.Text.Trim() + "\r\n" + (setupDone ? "setup=done\r\n" : ""));
            }
            catch { }
        }

        void LoadQuickCommands()
        {
            quickList.SuspendLayout();
            foreach (Control c in quickList.Controls) tips.SetToolTip(c, null);
            quickList.Controls.Clear();
            try
            {
                if (!File.Exists(commandsFile))
                    File.WriteAllText(commandsFile, DefaultCommands.Replace("\r\n", "\n").Replace("\n", "\r\n"));
                foreach (var raw in File.ReadAllLines(commandsFile))
                {
                    var qc = ParseQuick(raw);
                    if (qc == null) continue;
                    var b = new FlatButton(qc.Label, false);
                    if (qc.InWindow) b.Badge = ((char)0x2197).ToString(); // north-east arrow: opens in its own window
                    b.AlignLeft = true;
                    b.Font = Theme.Ui;
                    b.Size = new Size(218, 32);
                    b.Margin = new Padding(0, 0, 0, 6);
                    b.Tag = qc;
                    b.Click += QuickButton_Click;
                    tips.SetToolTip(b, qc.Command + (qc.InWindow ? "\n(opens in its own window)" : ""));
                    quickList.Controls.Add(b);
                }
                if (quickList.Controls.Count == 0)
                {
                    var none = new Label();
                    none.Text = "No quick commands yet";
                    none.AutoSize = true;
                    none.ForeColor = Theme.Muted;
                    quickList.Controls.Add(none);
                }
            }
            catch (Exception ex)
            {
                Append("Couldn't read commands.txt: " + ex.Message + "\n", Theme.ErrText);
            }
            quickList.ResumeLayout();
        }

        static QuickCommand ParseQuick(string raw)
        {
            if (raw == null) return null;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#")) return null;
            int bar = line.IndexOf('|');
            if (bar <= 0 || bar == line.Length - 1) return null;
            var qc = new QuickCommand();
            var label = line.Substring(0, bar).Trim();
            while (label.Length > 0 && (label[0] == '!' || label[0] == '>' || label[0] == ' '))
            {
                if (label[0] == '!') qc.Confirm = true;
                if (label[0] == '>') qc.InWindow = true;
                label = label.Substring(1);
            }
            qc.Label = label.Trim();
            qc.Command = line.Substring(bar + 1).Trim();
            if (qc.Label.Length == 0 || qc.Command.Length == 0) return null;
            return qc;
        }

        void QuickButton_Click(object sender, EventArgs e)
        {
            var qc = (QuickCommand)((Control)sender).Tag;
            if (qc.Confirm)
            {
                var answer = MessageBox.Show(this, "Run \"" + qc.Label + "\" on the headset?\n\n" + qc.Command,
                    "Framenal", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes) return;
            }
            RunCommand(qc.Command, qc.InWindow);
        }

        // ---------- command box ----------

        void CmdBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                if (e.Control && e.Shift) RunTyped(false, true);   // force: run here
                else RunTyped(e.Control, false);                   // Ctrl = force a window
            }
            else if (e.KeyCode == Keys.Up && history.Count > 0)
            {
                e.SuppressKeyPress = true;
                historyIndex = Math.Max(0, historyIndex - 1);
                cmdBox.Text = history[historyIndex];
                cmdBox.SelectionStart = cmdBox.TextLength;
            }
            else if (e.KeyCode == Keys.Down && history.Count > 0)
            {
                e.SuppressKeyPress = true;
                historyIndex = Math.Min(history.Count, historyIndex + 1);
                cmdBox.Text = historyIndex < history.Count ? history[historyIndex] : "";
                cmdBox.SelectionStart = cmdBox.TextLength;
            }
        }

        void RunTyped(bool inWindow, bool forceHere)
        {
            var cmd = cmdBox.Text.Trim();
            if (cmd.Length == 0) return;
            if (history.Count == 0 || history[history.Count - 1] != cmd) history.Add(cmd);
            historyIndex = history.Count;
            cmdBox.Clear();
            if (!inWindow && !forceHere)
            {
                var reason = TtyDetect.Reason(cmd);
                if (reason != null)
                {
                    Append("\n(" + reason + ", so this opens in its own window. Ctrl+Shift+Enter runs it here instead.)", Theme.Muted);
                    inWindow = true;
                }
            }
            RunCommand(cmd, inWindow);
        }

        // ---------- running commands ----------

        internal static string SshPath()
        {
            var p = Path.Combine(Environment.SystemDirectory, @"OpenSSH\ssh.exe");
            return File.Exists(p) ? p : "ssh.exe";
        }

        // Quote one argument using the Windows command-line rules ssh.exe parses with.
        internal static string QuoteArg(string s)
        {
            var sb = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in s)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') { sb.Append('\\', slashes * 2 + 1); sb.Append('"'); slashes = 0; continue; }
                sb.Append('\\', slashes);
                slashes = 0;
                sb.Append(c);
            }
            sb.Append('\\', slashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        // A host name, IP address or user@host. Never starts with "-", so ssh can't read it as an option.
        static readonly Regex SafeHost = new Regex(@"^[A-Za-z0-9_.@:%\[\]][A-Za-z0-9_.@:%\[\]-]*$");

        internal static bool IsSafeHost(string h)
        {
            return h != null && h.Length <= 255 && SafeHost.IsMatch(h);
        }

        string Host()
        {
            var h = hostBox.Text.Trim();
            if (h.Length == 0) { h = "frame"; hostBox.Text = h; }
            return h;
        }

        void RunCommand(string command, bool inWindow)
        {
            command = command.Trim();
            if (command.Length == 0) return;
            var host = Host();
            if (!IsSafeHost(host))
            {
                Append("\"" + host + "\" isn't a valid headset name. Use \"frame\", a host name, or an IP address.\n", Theme.ErrText);
                return;
            }
            SaveSettings();

            if (inWindow)
            {
                Append("\n" + host + " $ " + command + "   (opened in a new window)\n", Theme.Amber);
                // The bell (\a) makes Windows flash the window's taskbar button when the command ends.
                var wrapped = command + "; echo; printf '\\a'; read -n1 -s -r -p 'Done - press any key to close'";
                StartWindow("-t -- " + QuoteArg(host) + " " + QuoteArg(wrapped));
                return;
            }
            if (proc != null)
            {
                Append("A command is still running. Press Stop first.\n", Theme.ErrText);
                return;
            }

            Append("\n" + host + " $ " + command + "\n", Theme.Amber);
            var psi = new ProcessStartInfo(SshPath(),
                "-T -o BatchMode=yes -o ConnectTimeout=8 -- " + QuoteArg(host) + " " + QuoteArg(command));
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            var p = new Process();
            p.StartInfo = psi;
            bool authFailed = false;
            lastCommand = command;
            commandStarted = DateTime.Now;
            needsTty = false;
            p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                if (TtyDetect.OutputSaysNeedsTty(e.Data)) needsTty = true;
                Append(Ansi.Replace(e.Data, "") + "\n", Theme.Text);
            };
            p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                if (e.Data.Contains("Permission denied")) authFailed = true;
                if (TtyDetect.OutputSaysNeedsTty(e.Data)) needsTty = true;
                Append(Ansi.Replace(e.Data, "") + "\n", Theme.ErrText);
            };

            try { p.Start(); }
            catch (Exception ex)
            {
                Append("Couldn't start ssh: " + ex.Message + "\n", Theme.ErrText);
                return;
            }
            p.StandardInput.Close();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            proc = p;
            stopRequested = false;
            SetRunning(true);

            var waiter = new Thread(delegate()
            {
                p.WaitForExit();
                int code = p.ExitCode;
                try { BeginInvoke(new Action(delegate { Finished(code, authFailed); })); } catch { }
            });
            waiter.IsBackground = true;
            waiter.Start();
        }

        void Finished(int code, bool authFailed)
        {
            proc = null;
            SetRunning(false);
            if (stopRequested)
            {
                Append("[stopped]\n", Theme.Dim);
                return;
            }
            Append("[exit " + code + "]\n", Theme.Dim);
            if (code == 255)
            {
                if (authFailed)
                {
                    SetStatus("needs key setup", Theme.Red);
                    Append("The headset wants a password. Click Setup (top right) to set up password-free login.\n", Theme.ErrText);
                }
                else
                {
                    SetStatus("can't connect", Theme.Red);
                    Append("Couldn't reach the headset. Check it's awake, on the same Wi-Fi, and Developer Mode is on.\n" +
                           "Framenal will reconnect by itself when the headset is back.\n", Theme.ErrText);
                    lastReachable = false; // so the watcher announces it coming back
                }
                return;
            }

            SetStatus("connected", Theme.Green);
            lastReachable = true;

            // It failed because it wanted a terminal to ask questions in: run it again in a window.
            if (code != 0 && needsTty && lastCommand != null)
            {
                Append("(It stopped because it needs a real terminal, so it's running again in its own window.)\n", Theme.Muted);
                RunCommand(lastCommand, true);
                return;
            }
            if (lastCommand != null) NotifyIfBackground(lastCommand, code, commandStarted);
        }

        void StopCommand()
        {
            if (proc == null) return;
            stopRequested = true;
            try { proc.Kill(); } catch { }
        }

        void SetRunning(bool running)
        {
            runBtn.Enabled = !running;
            stopBtn.Enabled = running;
        }

        void SetStatus(string text, Color color)
        {
            statusText = text;
            statusColor = color;
            header.Invalidate();
        }

        void TestConnection()
        {
            if (proc != null) return;
            SetStatus("checking...", Theme.Amber);
            RunCommand("echo \"Connected to $(hostname) as $(whoami)\"", false);
        }

        void OpenShell()
        {
            Append("\nOpening an interactive shell on " + Host() + " in a new window.\n", Theme.Amber);
            if (!IsSafeHost(Host())) { Append("That isn't a valid headset name.\n", Theme.ErrText); return; }
            StartWindow("-- " + QuoteArg(Host()));
        }

        void StartWindow(string sshArgs)
        {
            try
            {
                var psi = new ProcessStartInfo(SshPath(), sshArgs);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                Append("Couldn't open a window: " + ex.Message + "\n", Theme.ErrText);
            }
        }

        void OpenSetup()
        {
            using (var wizard = new SetupWizard(appDir))
            {
                wizard.Icon = Icon;
                wizard.ShowDialog(this);
                if (wizard.MarkDone)
                {
                    setupDone = true;
                    if (wizard.DialogResult == DialogResult.OK) hostBox.Text = SetupWizard.Alias;
                    SaveSettings();
                }
            }
            TestConnection();
        }

        // ---------- output ----------

        void Append(string text, Color color)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string, Color>(Append), text, color); } catch { }
                return;
            }
            output.SelectionStart = output.TextLength;
            output.SelectionLength = 0;
            output.SelectionColor = color;
            output.AppendText(text);
            output.SelectionColor = output.ForeColor;
            output.ScrollToCaret();
        }
    }
}
