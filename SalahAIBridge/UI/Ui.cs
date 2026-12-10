using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

using ArcGIS.Desktop.Framework;

namespace SalahAIBridge
{
    /// <summary>
    /// The look and the manners shared by every dialog of the add-in, in one place (it used to be copied
    /// into four files, each with a hard-coded dark palette):
    /// <list type="bullet">
    /// <item>the palette follows ArcGIS Pro's theme (light, dark, high contrast);</item>
    /// <item>every window is owned by Pro's main window, so it opens over Pro, on Pro's monitor, and can
    /// never hide behind it;</item>
    /// <item>messages are Pro's own message boxes; an error is one sentence with the raw detail one click
    /// away, never a stack trace in the user's face.</item>
    /// </list>
    /// </summary>
    internal static class Ui
    {
        public static readonly FontFamily Font = new("Segoe UI");

        public static bool Dark
        {
            get
            {
                try { return FrameworkApplication.ApplicationTheme != ApplicationTheme.Default; }
                catch { return false; }
            }
        }

        // -- palette -------------------------------------------------------------------------------------
        public static Brush Bg => Hex(Dark ? "#252526" : "#F7F8F8");
        public static Brush InputBg => Hex(Dark ? "#1E1E1E" : "#FFFFFF");
        public static Brush Text => Hex(Dark ? "#FFFFFF" : "#202020");
        public static Brush Muted => Hex(Dark ? "#AAAAAA" : "#5F6368");
        public static Brush Line => Hex(Dark ? "#3E3E42" : "#C9CED4");
        public static Brush Accent => Hex(Dark ? "#0A84D0" : "#0079C1");
        public static Brush Quiet => Hex(Dark ? "#3E3E42" : "#E3E6EA");
        public static Brush QuietText => Hex(Dark ? "#FFFFFF" : "#202020");
        public static Brush Good => Hex(Dark ? "#6CCB5F" : "#1E7B34");
        public static Brush Bad => Hex(Dark ? "#FF8A80" : "#B3261E");

        public static SolidColorBrush Hex(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        public static Window Owner
        {
            get
            {
                try { return FrameworkApplication.Current?.MainWindow; }
                catch { return null; }
            }
        }

        // -- controls ------------------------------------------------------------------------------------
        public static TextBlock Label(string text, double size = 12, bool muted = false, Thickness? margin = null,
            bool bold = false) => new()
        {
            Text = text, Foreground = muted ? Muted : Text, FontFamily = Font, FontSize = size,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap, Margin = margin ?? new Thickness(0),
        };

        public static TextBox Input(string text, string tooltip = null) => new()
        {
            Text = text ?? "", Background = InputBg, Foreground = Text, BorderBrush = Line,
            BorderThickness = new Thickness(1), Padding = new Thickness(6, 4, 6, 4),
            FontSize = 13, FontFamily = Font, CaretBrush = Text, ToolTip = tooltip,
        };

        public static PasswordBox Secret() => new()
        {
            Background = InputBg, Foreground = Text, BorderBrush = Line,
            BorderThickness = new Thickness(1), Padding = new Thickness(6, 4, 6, 4),
            FontSize = 13, FontFamily = Font, CaretBrush = Text,
        };

        public static ComboBox Combo(IEnumerable<string> items, int selected = 0, double width = double.NaN)
        {
            var combo = new ComboBox { FontFamily = Font, FontSize = 13, Width = width, VerticalAlignment = VerticalAlignment.Center };
            foreach (var item in items) combo.Items.Add(item);
            combo.SelectedIndex = selected;
            return combo;
        }

        /// <summary>
        /// The caption of a check box or radio button as a TextBlock. A plain string is parsed for an access
        /// key: the layer "roads_clip" was shown as "roadsclip" with the c underlined (seen in the Publish
        /// dialog), and layer names with underscores are the usual case.
        /// </summary>
        private static TextBlock Caption(string text) => new()
        {
            Text = text, FontFamily = Font, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis,
        };

        public static CheckBox Check(string text, bool on = false, string tooltip = null) => new()
        {
            Content = Caption(text), IsChecked = on, Foreground = Text, FontFamily = Font, FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center, ToolTip = tooltip,
        };

        public static RadioButton Radio(string text, string group, bool on = false) => new()
        {
            Content = Caption(text), GroupName = group, IsChecked = on, Foreground = Text, FontFamily = Font, FontSize = 13,
            Margin = new Thickness(0, 0, 14, 4),
        };

        public static Button Primary(string text, double width = 150) =>
            PillButton.Create(text, width, 30, Accent, Brushes.White, isDefault: true);

        public static Button Secondary(string text, double width = 90, bool isCancel = false) =>
            PillButton.Create(text, width, 30, Quiet, QuietText, isCancel: isCancel);

        /// <summary>A right-aligned row of buttons, the primary one first, 10 px apart.</summary>
        public static StackPanel Buttons(params Button[] buttons)
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 18, 0, 0),
            };
            for (int i = 0; i < buttons.Length; i++)
            {
                if (i > 0) buttons[i].Margin = new Thickness(10, 0, 0, 0);
                row.Children.Add(buttons[i]);
            }
            return row;
        }

        /// <summary>A text box with a "Browse…" button that picks a folder.</summary>
        public static (Grid row, TextBox box) FolderRow(string path)
        {
            var box = Input(path);
            var browse = PillButton.Create("Browse…", 86, 28, Quiet, QuietText);
            browse.Margin = new Thickness(8, 0, 0, 0);
            browse.Click += (_, _) =>
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder" };
                try
                {
                    if (System.IO.Directory.Exists(box.Text)) dialog.InitialDirectory = box.Text;
                    else if (System.IO.Directory.Exists(System.IO.Path.GetDirectoryName(box.Text) ?? ""))
                        dialog.InitialDirectory = System.IO.Path.GetDirectoryName(box.Text);
                }
                catch { /* an odd path: start wherever Windows likes */ }
                if (dialog.ShowDialog(Owner) == true) box.Text = dialog.FolderName;
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(box, 0);
            Grid.SetColumn(browse, 1);
            grid.Children.Add(box);
            grid.Children.Add(browse);
            return (grid, box);
        }

        /// <summary>A clickable link.</summary>
        public static TextBlock Link(string text, Action onClick, double size = 12, Thickness? margin = null)
        {
            var link = new Hyperlink(new Run(text)) { Foreground = Accent };
            link.Click += (_, _) => onClick();
            return new TextBlock(link)
            {
                FontSize = size, FontFamily = Font, Margin = margin ?? new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand, TextWrapping = TextWrapping.Wrap,
            };
        }

        /// <summary>Text the user can select and copy (a path, an id, an address).</summary>
        public static TextBox Copyable(string text, double size = 12) => new()
        {
            Text = text, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            Foreground = Muted, FontFamily = Font, FontSize = size, TextWrapping = TextWrapping.Wrap,
            Padding = new Thickness(0),
        };

        // -- windows -------------------------------------------------------------------------------------
        /// <summary>A dialog with ArcGIS Pro's own window chrome (title bar in the theme's colours).</summary>
        public static Window Dialog(string title, UIElement content, double width, double maxHeight = 740)
        {
            var window = new ArcGIS.Desktop.Framework.Controls.ProWindow
            {
                SaveWindowPosition = false,
                Title = title,
                Content = new Border
                {
                    Background = Bg, Padding = new Thickness(18),
                    Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content },
                },
                Width = width, MaxHeight = maxHeight, SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, Background = Bg, ShowInTaskbar = false,
            };
            Attach(window);
            return window;
        }

        /// <summary>Own the window by Pro's main window and centre it there (or on screen without one).</summary>
        public static void Attach(Window window)
        {
            var owner = Owner;
            if (owner != null && owner.IsLoaded && !ReferenceEquals(owner, window))
            {
                window.Owner = owner;
                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
        }

        // -- messages ------------------------------------------------------------------------------------
        public static void Info(string message, string title = "Salah MCP") =>
            ArcGIS.Desktop.Framework.Dialogs.MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

        public static void Warn(string message, string title = "Salah MCP") =>
            ArcGIS.Desktop.Framework.Dialogs.MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

        public static bool Confirm(string message, string title = "Salah MCP") =>
            ArcGIS.Desktop.Framework.Dialogs.MessageBox.Show(message, title, MessageBoxButton.OKCancel,
                MessageBoxImage.Question) == MessageBoxResult.OK;

        /// <summary>One sentence for the user; the raw detail (a traceback, a server reply) behind "Details".</summary>
        public static void Error(string message, string details = null, string title = "Salah MCP")
        {
            details = details?.Trim();
            if (string.IsNullOrEmpty(details) || details.Length < 220 && !details.Contains('\n'))
            {
                ArcGIS.Desktop.Framework.Dialogs.MessageBox.Show(
                    string.IsNullOrEmpty(details) ? message : message + "\n\n" + details, title,
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var panel = new StackPanel();
            panel.Children.Add(Label(message, 13, margin: new Thickness(0, 0, 0, 10)));
            var box = new TextBox
            {
                Text = details, IsReadOnly = true, Background = InputBg, Foreground = Text, BorderBrush = Line,
                BorderThickness = new Thickness(1), FontFamily = new FontFamily("Consolas"), FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = 260, Padding = new Thickness(6),
            };
            var expander = new Expander
            {
                Header = new TextBlock { Text = "Details", Foreground = Muted, FontFamily = Font, FontSize = 12 },
                Content = box, IsExpanded = false, Margin = new Thickness(0, 0, 0, 4),
            };
            panel.Children.Add(expander);
            var copy = Secondary("Copy details", 110);
            var close = Primary("Close", 90);
            panel.Children.Add(Buttons(close, copy));
            var window = Dialog(title, panel, 520);
            copy.Click += (_, _) => { try { Clipboard.SetText(details); } catch { /* clipboard busy */ } };
            close.Click += (_, _) => window.Close();
            window.ShowDialog();
        }

        /// <summary>A toast in ArcGIS Pro's notification area: for work that finished while the user was elsewhere.</summary>
        public static void Notify(string title, string message)
        {
            try
            {
                FrameworkApplication.AddNotification(new Notification
                {
                    Title = title, Message = message,
                    ImageSource = Application.Current.Resources["ToastLicensing32"] as ImageSource,
                });
            }
            catch { /* notifications are a nicety */ }
        }

        public static void OpenUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch { /* no browser registered: nothing useful to say */ }
        }

        public static void OpenFolder(string path)
        {
            try
            {
                if (System.IO.Directory.Exists(path))
                    Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = true });
            }
            catch { /* ignore */ }
        }

        /// <summary>The 32 hexadecimal characters of a portal item id, from an id or from a pasted item URL.</summary>
        public static string ItemId(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var match = System.Text.RegularExpressions.Regex.Match(text, "[0-9a-fA-F]{32}");
            return match.Success ? match.Value.ToLowerInvariant() : null;
        }

        public static List<string> ItemIds(string text) =>
            System.Text.RegularExpressions.Regex.Matches(text ?? "", "[0-9a-fA-F]{32}")
                .Select(m => m.Value.ToLowerInvariant()).Distinct().ToList();
    }

    /// <summary>
    /// The window shown while Python works. It is modeless and owned by Pro, shows what is happening, and
    /// has a Cancel button that really stops the work (it kills the child process), so a hung publish no
    /// longer needs the Task Manager.
    /// </summary>
    internal sealed class ProgressWindow
    {
        private readonly Window _window;
        private readonly TextBlock _label;
        private bool _closed;

        public ProgressWindow(string title, string message, Action onCancel)
        {
            _label = Ui.Label(message, 13, margin: new Thickness(0, 0, 0, 14));
            var panel = new StackPanel();
            panel.Children.Add(_label);
            panel.Children.Add(new ProgressBar
            {
                IsIndeterminate = true, Height = 8, Foreground = Ui.Accent, Background = Ui.InputBg,
                BorderThickness = new Thickness(0),
            });
            var cancel = Ui.Secondary("Cancel", 90);
            var hide = Ui.Secondary("Hide", 80);
            hide.ToolTip = "Keep working in ArcGIS Pro; a notification tells you when this is done.";
            panel.Children.Add(Ui.Buttons(hide, cancel));

            _window = new ArcGIS.Desktop.Framework.Controls.ProWindow
            {
                SaveWindowPosition = false,
                Title = title,
                Content = new Border { Background = Ui.Bg, Padding = new Thickness(20), Child = panel },
                Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.CanMinimize,
                Background = Ui.Bg, ShowInTaskbar = true, Topmost = false,
            };
            Ui.Attach(_window);
            cancel.Click += (_, _) =>
            {
                cancel.IsEnabled = false;
                Report("Cancelling…");
                try { onCancel?.Invoke(); } catch { /* the process is already gone */ }
            };
            hide.Click += (_, _) => { WasHidden = true; _window.WindowState = WindowState.Minimized; };
            // closing the window with X does not stop the work silently: it only hides it
            _window.Closing += (_, e) =>
            {
                if (_closed) return;
                e.Cancel = true;
                WasHidden = true;
                _window.WindowState = WindowState.Minimized;
            };
            _window.Show();
        }

        /// <summary>True when the user sent the window away: tell them with a notification when the work ends.</summary>
        public bool WasHidden { get; private set; }

        public void Report(string message)
        {
            if (_closed) return;
            if (_window.Dispatcher.CheckAccess()) _label.Text = message;
            else _window.Dispatcher.BeginInvoke(new Action(() => { if (!_closed) _label.Text = message; }));
        }

        public void Close()
        {
            _closed = true;
            try { _window.Close(); } catch { /* already closed */ }
        }
    }
}
