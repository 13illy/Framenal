// Framenal "smarts": finished-command notifications and reconnecting by itself when the headset comes back.
// (Spotting commands that need a real terminal is TtyDetect in Core.cs, shared with the Linux build.)
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Framenal
{

    partial class MainForm
    {
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        static extern bool FlashWindowEx(ref FLASHWINFO info);

        [StructLayout(LayoutKind.Sequential)]
        struct FLASHWINFO
        {
            public uint cbSize;
            public IntPtr hwnd;
            public uint dwFlags;
            public uint uCount;
            public uint dwTimeout;
        }

        const int WatchIntervalMs = 10000;

        NotifyIcon tray;
        System.Windows.Forms.Timer watchTimer;
        bool watching;
        bool? lastReachable;
        readonly ReachWatch reach = new ReachWatch();

        // ---------- notifications ----------

        void NotifyIfBackground(SshRun run, int code)
        {
            string title = run.NotifyTitle(code);
            if (title == null || GetForegroundWindow() == Handle) return;

            var fi = new FLASHWINFO();
            fi.cbSize = (uint)Marshal.SizeOf(typeof(FLASHWINFO));
            fi.hwnd = Handle;
            fi.dwFlags = 3 | 12; // flash caption + taskbar until the window comes to the front
            FlashWindowEx(ref fi);

            if (tray == null)
            {
                tray = new NotifyIcon();
                tray.Icon = Icon;
                tray.Text = "Framenal";
                tray.BalloonTipClicked += delegate { BringBack(); };
                tray.DoubleClick += delegate { BringBack(); };
            }
            tray.Visible = true;
            tray.ShowBalloonTip(6000, title, run.ShortCommand, code == 0 ? ToolTipIcon.Info : ToolTipIcon.Warning);
        }

        void BringBack()
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        // ---------- reconnecting by itself ----------

        void StartWatching()
        {
            watchTimer = new System.Windows.Forms.Timer();
            watchTimer.Interval = WatchIntervalMs;
            watchTimer.Tick += delegate { WatchTick(); };
            watchTimer.Start();
        }

        void StopWatching()
        {
            if (watchTimer != null) watchTimer.Stop();
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
        }

        void WatchTick()
        {
            if (watching) return;
            watching = true;
            string host = Host();
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool reachable = reach.Check(host);
                try { BeginInvoke(new Action(delegate { watching = false; OnReachability(reachable); })); } catch { }
            });
        }

        void OnReachability(bool reachable)
        {
            bool? before = lastReachable;
            lastReachable = reachable;
            if (before == null || before == reachable) return;

            if (!reachable)
            {
                SetStatus("offline (asleep?)", Theme.Red);
                Append(ReachWatch.Lost, Theme.Muted);
                return;
            }

            SetStatus("reconnecting...", Theme.Amber);
            string host = Host();
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok;
                string status = ReachWatch.LoginStatus(host, out ok);
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        SetStatus(status, ok ? Theme.Green : Theme.Red);
                        if (ok) Append(ReachWatch.Back, Theme.Muted);
                    }));
                }
                catch { }
            });
        }
    }
}
