// Framenal "smarts": finished-command notifications and reconnecting by itself when the headset comes back.
// (Spotting commands that need a real terminal is TtyDetect in Core.cs, shared with the Linux build.)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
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

        const int NotifyAfterSeconds = 10;
        const int WatchIntervalMs = 10000;

        NotifyIcon tray;
        System.Windows.Forms.Timer watchTimer;
        bool watching;
        bool? lastReachable;
        string resolvedFor, resolvedHost;
        int resolvedPort = 22;

        // ---------- notifications ----------

        void NotifyIfBackground(string command, int code, DateTime started)
        {
            if ((DateTime.Now - started).TotalSeconds < NotifyAfterSeconds) return;
            if (GetForegroundWindow() == Handle) return;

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
            string shortCmd = command.Length > 120 ? command.Substring(0, 117) + "..." : command;
            tray.ShowBalloonTip(6000,
                code == 0 ? "Command finished" : "Command failed (exit " + code + ")",
                shortCmd, code == 0 ? ToolTipIcon.Info : ToolTipIcon.Warning);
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
                bool reachable = false;
                try
                {
                    if (resolvedFor != host)
                    {
                        string name; int port;
                        Ssh.ResolveTarget(host, out name, out port);
                        resolvedHost = name;
                        resolvedPort = port;
                        resolvedFor = host;
                    }
                    reachable = resolvedHost != null && Ssh.Reachable(resolvedHost, resolvedPort, 2500);
                }
                catch { }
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
                Append("\nLost the headset: it's asleep, off, or off the Wi-Fi. Framenal will reconnect when it's back.\n", Theme.Muted);
                return;
            }

            SetStatus("reconnecting...", Theme.Amber);
            string host = Host();
            ThreadPool.QueueUserWorkItem(delegate
            {
                string detail;
                bool ok = Ssh.TestLogin(host, out detail);
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        if (ok)
                        {
                            SetStatus("connected", Theme.Green);
                            Append("\nThe headset is back: reconnected.\n", Theme.Muted);
                        }
                        else if (detail != null && detail.Contains("Permission denied"))
                        {
                            SetStatus("needs key setup", Theme.Red);
                        }
                        else
                        {
                            SetStatus("can't connect", Theme.Red);
                        }
                    }));
                }
                catch { }
            });
        }
    }
}
