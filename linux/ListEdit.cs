// Framenal quick commands, edited inside the app: Add (one command, from a short form) and Edit list (the whole file).
using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Framenal
{
    partial class MainWindow
    {
        // A small themed dialog with Save and Cancel at the bottom. save() returns null to close, or a problem to show.
        Task<bool> ListDialog(string title, double width, Control body, Func<string> save)
        {
            var w = new Window
            {
                Title = L.T(title), Icon = Icon, Width = width, SizeToContent = SizeToContent.Height, CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ui.B(Ui.Bg), ShowInTaskbar = false,
                FontFamily = Ui.Font, FontSize = Ui.UiSize,
                FlowDirection = L.Rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            };
            var problem = Ui.Label("", Ui.ErrText);
            problem.TextWrapping = TextWrapping.Wrap;
            var saveBtn = new FlatButton(L.T("SAVE"), true);
            var cancelBtn = new FlatButton(L.T("Cancel"), false);
            bool saved = false;
            saveBtn.Click += delegate
            {
                string why = save();
                if (why == null) { saved = true; w.Close(); } else problem.Text = why;
            };
            cancelBtn.Click += delegate { w.Close(); };
            w.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape) { w.Close(); e.Handled = true; } };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancelBtn, saveBtn } };
            var nav = new DockPanel { Margin = new Thickness(22, 0, 22, 20) };
            DockPanel.SetDock(buttons, Dock.Right);
            nav.Children.Add(buttons);
            nav.Children.Add(problem);
            var root = new DockPanel();
            DockPanel.SetDock(nav, Dock.Bottom);
            root.Children.Add(nav);
            body.Margin = new Thickness(22, 20, 22, 18);
            root.Children.Add(body);
            w.Content = root;
            return w.ShowDialog(this).ContinueWith(t => saved, TaskScheduler.FromCurrentSynchronizationContext());
        }

        static CheckBox Option(string text)
        {
            return new CheckBox { Content = L.T(text), Foreground = Ui.B(Ui.Text), FontFamily = Ui.Font, FontSize = Ui.UiSize };
        }

        // Add one quick command, with whatever's in the command box filled in.
        async void AddQuickCommand()
        {
            var name = Ui.MakeInput(Ui.CmdSize);
            var command = Ui.MakeInput(Ui.CmdSize);
            command.Text = (cmdBox.Text ?? "").Trim();
            command.FlowDirection = FlowDirection.LeftToRight;
            var inWindow = Option("Open it in its own terminal window (sudo, prompts, top)");
            var confirm = Option("Ask before running");
            var body = new StackPanel { Spacing = 8, Children = {
                Ui.Label(L.T("NAME"), Ui.Muted, true), name, Ui.Label(L.T("COMMAND"), Ui.Muted, true), command, inWindow, confirm } };
            name.AttachedToVisualTree += delegate { name.Focus(); };
            if (await ListDialog("Add a quick command", 600, body,
                    () => QuickCommands.Add(commandsFile, name.Text, command.Text, confirm.IsChecked == true, inWindow.IsChecked == true)))
                LoadQuickCommands();
        }

        // The whole list as text, one "Label | command" per line, with the file's own help at the top.
        async void EditQuickCommands()
        {
            string text;
            try { LoadQuickCommands(); text = File.ReadAllText(commandsFile); } // loading first writes the default list if there isn't one
            catch (Exception ex) { Append(L.F("Couldn't read commands.txt: {0}", ex.Message) + "\n", Ui.ErrText); return; }
            var editor = new TextBox
            {
                Text = text, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, Height = 460, FontFamily = Ui.Font, FontSize = Ui.MonoSize, FlowDirection = FlowDirection.LeftToRight,
                CornerRadius = new CornerRadius(0), BorderThickness = new Thickness(1), VerticalContentAlignment = VerticalAlignment.Top,
            };
            editor.AttachedToVisualTree += delegate { editor.Focus(); };
            if (await ListDialog("Quick commands", 900, editor, delegate
                {
                    try { File.WriteAllText(commandsFile, editor.Text ?? ""); return null; }
                    catch (Exception ex) { return L.F("Couldn't save it: {0}", ex.Message); }
                }))
                LoadQuickCommands();
        }
    }
}
