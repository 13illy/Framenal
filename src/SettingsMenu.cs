// Framenal settings (the Settings button, top right), like the Android app's: your headsets (switch, rename, forget,
// add one), privacy, updates and language. Each change is saved straight away.
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Framenal
{
    partial class MainForm
    {
        const int SetPad = 24, SetRowW = 600 - 2 * SetPad - 20; // room for the scrollbar

        void OpenSettings()
        {
            string switchTo = null;
            bool addOne = false;
            var f = new Form
            {
                Text = L.T("Settings"), ClientSize = new Size(600, 640), FormBorderStyle = FormBorderStyle.FixedSingle, MaximizeBox = false,
                MinimizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, BackColor = Theme.Bg,
                ForeColor = Theme.Text, Font = Theme.Ui, KeyPreview = true, Icon = Icon
            };
            if (L.Rtl) { f.RightToLeft = RightToLeft.Yes; f.RightToLeftLayout = true; }
            Theme.DarkTitleBar(f);
            f.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) f.Close(); };

            var body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(0, 4, 0, 16) };
            Theme.DarkScrollbars(body);

            body.Controls.Add(SetGroup("Headsets"));
            var heads = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Margin = Padding.Empty };
            body.Controls.Add(heads);
            Action fill = null;
            fill = delegate
            {
                heads.Controls.Clear();
                string current;
                int port;
                Ssh.ResolveTarget(Host(), out current, out port);
                var list = Headsets.Load(headsetsFile);
                if (list.Count == 0)
                    heads.Controls.Add(SetNote("No headsets yet. Each Frame that connects is added here."));
                foreach (var h in list)
                {
                    string address = h[0];
                    heads.Controls.Add(HeadsetRow(h[1] == address ? "" : h[1], address, address == current,
                        delegate { switchTo = address; f.Close(); },
                        delegate { Headsets.Forget(headsetsFile, address); fill(); pickBtn.Visible = Headsets.Load(headsetsFile).Count > 0; LayoutHeader(); }));
                }
                var add = new FlatButton(L.T("+ Add another headset"), false) { Margin = new Padding(SetPad, 12, 0, 4) };
                add.Click += delegate { addOne = true; f.Close(); };
                heads.Controls.Add(add);
            };
            fill();

            body.Controls.Add(SetGroup("Privacy"));
            body.Controls.Add(SwitchRow("Hide IP addresses", "IP addresses show as ███ in the output and the HOST box, for screen recording. Ctrl+C still copies the real text.",
                settings.HideIps, delegate(bool v) { settings.HideIps = v; PrivacyChanged(); fill(); }));
            body.Controls.Add(SwitchRow("Hide secrets (passwords, tokens, keys)", "password=…, token=… and api_key=… in the output show as ███.",
                settings.HideSecrets, delegate(bool v) { settings.HideSecrets = v; PrivacyChanged(); }));

            body.Controls.Add(SetGroup("Updates"));
            body.Controls.Add(SwitchRow("Check for updates when Framenal opens", "Looks for a newer version on GitHub. Clicking the version number checks any time.",
                settings.AutoUpdateCheck, delegate(bool v) { settings.AutoUpdateCheck = v; SaveSettings(); }));

            body.Controls.Add(SetGroup("Language"));
            var lang = new FlatButton(L.CurrentName + "  ▾", false) { Margin = new Padding(SetPad, 4, 0, 4) };
            lang.Click += delegate { LanguageMenu(lang); };
            body.Controls.Add(lang);
            body.Controls.Add(SetNote("Framenal restarts in the language you pick."));

            var nav = new BufferedPanel { Dock = DockStyle.Bottom, Height = 64 };
            nav.Paint += delegate(object s, PaintEventArgs e) { using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, 0, nav.Width, 0); };
            var done = new FlatButton(L.T("Done"), true);
            done.Location = new Point(600 - SetPad - done.Width, (nav.Height - 32) / 2);
            done.Click += delegate { f.Close(); };
            var ver = new Label { AutoSize = true, ForeColor = Theme.Dim, Location = new Point(SetPad, 24), Text = "Framenal " + AppVersion.Current };
            nav.Controls.Add(done);
            nav.Controls.Add(ver);

            f.Controls.Add(body);
            f.Controls.Add(nav);
            f.Shown += delegate { f.ActiveControl = done; }; // not the first name box, which would select its text
            using (f) f.ShowDialog(this);
            if (switchTo != null) SwitchHeadset(switchTo);
            else if (addOne) OpenSetup();
        }

        static Label SetGroup(string name)
        {
            return new Label { AutoSize = true, Font = Theme.UiBold, ForeColor = Theme.Amber, Text = L.T(name).ToUpperInvariant(), Margin = new Padding(SetPad, 22, 0, 6) };
        }

        static Label SetNote(string text)
        {
            return new Label { AutoSize = false, Size = new Size(SetRowW, 22), ForeColor = Theme.Muted, Text = L.T(text), Margin = new Padding(SetPad, 6, 0, 0) };
        }

        // A setting as a row: its name, a line under it, and a square switch on the right. Click anywhere on the row.
        static Control SwitchRow(string title, string sub, bool on, Action<bool> set)
        {
            var row = new BufferedPanel { Size = new Size(SetRowW, 82), Margin = new Padding(SetPad, 0, 0, 0), Cursor = Cursors.Hand };
            var sw = new SquareSwitch(L.T(title)) { Checked = on };
            sw.Location = new Point(SetRowW - sw.Width, (row.Height - sw.Height) / 2);
            var t = new Label { AutoSize = false, Font = Theme.UiBold, ForeColor = Theme.Text, Text = L.T(title), Location = new Point(0, 12), Size = new Size(SetRowW - sw.Width - 20, 20) };
            var d = new Label { AutoSize = false, ForeColor = Theme.Muted, Text = L.T(sub), Location = new Point(0, 34), Size = new Size(SetRowW - sw.Width - 20, 44) };
            sw.CheckedChanged += delegate { set(sw.Checked); };
            EventHandler toggle = delegate { sw.Checked = !sw.Checked; };
            EventHandler enter = delegate { sw.Hover(true); }, leave = delegate { sw.Hover(false); };
            foreach (Control c in new Control[] { row, t, d })
            {
                if (c != row) c.Cursor = Cursors.Hand;
                c.Click += toggle;
                c.MouseEnter += enter;
                c.MouseLeave += leave;
            }
            row.Paint += delegate(object s, PaintEventArgs e) { using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, row.Height - 1, row.Width, row.Height - 1); };
            row.Controls.Add(sw);
            row.Controls.Add(t);
            row.Controls.Add(d);
            return row;
        }

        // One remembered headset: its name (type to rename it), its address, and Use / Forget.
        Control HeadsetRow(string name, string address, bool current, Action use, Action forget)
        {
            var row = new BufferedPanel { Size = new Size(SetRowW, 56), Margin = new Padding(SetPad, 0, 0, 0) };
            var box = new TextBox { Text = name, RightToLeft = RightToLeft.No };
            var input = MakeInput(box, Theme.Ui);
            input.Size = new Size(190, 32);
            input.Location = new Point(0, 12);
            tips.SetToolTip(box, L.T("Its name in your list. Type to rename it."));
            Action rename = delegate { Headsets.Rename(headsetsFile, address, box.Text); };
            box.Leave += delegate { rename(); };
            box.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { rename(); e.SuppressKeyPress = true; } };

            var forgetBtn = new FlatButton(L.T("Forget"), false);
            forgetBtn.Location = new Point(SetRowW - forgetBtn.Width, 12);
            forgetBtn.Click += delegate { forget(); };
            Control useCtl;
            if (current)
                useCtl = new Label { AutoSize = false, Font = Theme.UiBold, ForeColor = Theme.Green, Text = L.T("In use"), Size = TextRenderer.MeasureText(L.T("In use"), Theme.UiBold) };
            else
            {
                var b = new FlatButton(L.T("Use"), true);
                b.Click += delegate { use(); };
                tips.SetToolTip(b, L.T("Switch to this headset."));
                useCtl = b;
            }
            useCtl.Location = new Point(forgetBtn.Left - 8 - useCtl.Width, current ? 20 : 12);
            var addr = new Label
            {
                AutoSize = false, ForeColor = Theme.Muted, RightToLeft = RightToLeft.No, AutoEllipsis = true,
                Text = Privacy.Mask(address, settings.HideIps, false), Location = new Point(input.Right + 12, 20),
                Size = new Size(Math.Max(10, useCtl.Left - input.Right - 24), 20)
            };
            row.Paint += delegate(object s, PaintEventArgs e) { using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, row.Height - 1, row.Width, row.Height - 1); };
            row.Controls.Add(input);
            row.Controls.Add(addr);
            row.Controls.Add(useCtl);
            row.Controls.Add(forgetBtn);
            return row;
        }

        // After Hide IP addresses or Hide secrets changes (the Hide button or Settings).
        void PrivacyChanged()
        {
            SaveSettings();
            Remask(0);
            MaskHost();
            privacyBtn.Text = settings.HideIps || settings.HideSecrets ? L.T("Hidden") : L.T("Hide");
            LayoutBottom();
        }

        // Picking a language saves it and restarts Framenal in it.
        void LanguageMenu(Control anchor)
        {
            var menu = DarkMenu();
            for (int i = -1; i < L.Codes.Length; i++)
            {
                string code = i < 0 ? "" : L.Codes[i];
                var item = new ToolStripMenuItem((code == settings.Language ? "✓ " : "    ") + (i < 0 ? L.T("Same as Windows") : L.Names[i])) { ForeColor = Theme.Text };
                item.Click += delegate
                {
                    if (code == settings.Language) return;
                    settings.Language = code;
                    SaveSettings();
                    Application.Restart();
                };
                menu.Items.Add(item);
            }
            menu.Show(anchor, new Point(0, anchor.Height));
        }
    }
}
