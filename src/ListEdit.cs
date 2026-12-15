// Framenal quick commands, edited inside the app: Add (one command, from a short form) and Edit list (the whole file).
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Framenal
{
    partial class MainForm
    {
        // A small themed dialog with Save and Cancel at the bottom. save() returns null to close, or a problem to show.
        static Form ListDialog(string title, Size size, Control[] body, Func<string> save)
        {
            var f = new Form
            {
                Text = L.T(title), ClientSize = size, FormBorderStyle = FormBorderStyle.FixedSingle, MaximizeBox = false, MinimizeBox = false,
                ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, BackColor = Theme.Bg, ForeColor = Theme.Text, Font = Theme.Ui
            };
            if (L.Rtl) { f.RightToLeft = RightToLeft.Yes; f.RightToLeftLayout = true; }
            Theme.DarkTitleBar(f);
            var nav = new BufferedPanel { Dock = DockStyle.Bottom, Height = 64 };
            nav.Paint += delegate(object s, PaintEventArgs e) { using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, 0, nav.Width, 0); };
            var problem = new Label { AutoSize = false, ForeColor = Theme.ErrText, Location = new Point(24, 22), Size = new Size(size.Width - 250, 20) };
            var saveBtn = new FlatButton(L.T("SAVE"), true);
            var cancelBtn = new FlatButton(L.T("Cancel"), false);
            int by = (nav.Height - 32) / 2;
            saveBtn.Location = new Point(size.Width - 24 - saveBtn.Width, by);
            cancelBtn.Location = new Point(saveBtn.Left - 8 - cancelBtn.Width, by);
            saveBtn.Click += delegate
            {
                string why = save();
                if (why == null) f.DialogResult = DialogResult.OK; else problem.Text = why;
            };
            cancelBtn.Click += delegate { f.DialogResult = DialogResult.Cancel; };
            nav.Controls.Add(problem);
            nav.Controls.Add(saveBtn);
            nav.Controls.Add(cancelBtn);
            f.Controls.AddRange(body);
            f.Controls.Add(nav);
            return f;
        }

        static Label FieldLabel(string text, int y)
        {
            return new Label { AutoSize = true, Font = Theme.UiBold, ForeColor = Theme.Muted, Location = new Point(24, y), Text = L.T(text) };
        }

        static CheckBox Option(string text, int y)
        {
            return new CheckBox { AutoSize = true, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat, Location = new Point(24, y), Text = L.T(text) };
        }

        // Add one quick command, with whatever's in the command box filled in.
        void AddQuickCommand()
        {
            var name = new TextBox();
            var command = new TextBox { Text = cmdBox.Text.Trim(), RightToLeft = RightToLeft.No };
            var nameInput = MakeInput(name, Theme.Mono);
            var commandInput = MakeInput(command, Theme.Mono);
            nameInput.Location = new Point(24, 44); nameInput.Size = new Size(552, 32);
            commandInput.Location = new Point(24, 110); commandInput.Size = new Size(552, 32);
            var inWindow = Option("Open it in its own terminal window (sudo, prompts, top)", 158);
            var confirm = Option("Ask before running", 186);
            var body = new Control[] { FieldLabel("NAME", 20), nameInput, FieldLabel("COMMAND", 86), commandInput, inWindow, confirm };
            using (var f = ListDialog("Add a quick command", new Size(600, 290), body,
                       () => QuickCommands.Add(commandsFile, name.Text, command.Text, confirm.Checked, inWindow.Checked)))
            {
                f.Shown += delegate { name.Focus(); };
                if (f.ShowDialog(this) == DialogResult.OK) LoadQuickCommands();
            }
        }

        // The whole list as text, one "Label | command" per line, with the file's own help at the top.
        void EditQuickCommands()
        {
            string text;
            try { LoadQuickCommands(); text = File.ReadAllText(commandsFile); } // loading first writes the default list if there isn't one
            catch (Exception ex) { Append(L.F("Couldn't read commands.txt: {0}", ex.Message) + "\n", Theme.ErrText); return; }
            var editor = new TextBox
            {
                Multiline = true, AcceptsReturn = true, AcceptsTab = false, WordWrap = false, ScrollBars = ScrollBars.Both,
                BorderStyle = BorderStyle.None, BackColor = Theme.Input, ForeColor = Theme.Text, Font = Theme.Mono, RightToLeft = RightToLeft.No,
                Location = new Point(24, 20), Size = new Size(852, 456), Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n")
            };
            Theme.DarkScrollbars(editor);
            using (var f = ListDialog("Quick commands", new Size(900, 560), new Control[] { editor }, delegate
                   {
                       try { File.WriteAllText(commandsFile, editor.Text); return null; }
                       catch (Exception ex) { return L.F("Couldn't save it: {0}", ex.Message); }
                   }))
            {
                f.Shown += delegate { editor.SelectionStart = editor.TextLength; editor.SelectionLength = 0; editor.Focus(); };
                if (f.ShowDialog(this) == DialogResult.OK) LoadQuickCommands();
            }
        }
    }
}
