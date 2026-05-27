using System;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using TextLift.Core;

namespace TextLift.Windows
{
    public partial class ResultWindow : Window
    {
        private static ResultWindow _current;

        public ResultWindow()
        {
            InitializeComponent();
            Closed += (s, e) => { if (_current == this) _current = null; };
        }

        /// <summary>
        /// Show (or reuse) the single result window with the given text.
        /// Brings it to the foreground and selects all so the user can copy/replace immediately.
        /// </summary>
        public static void ShowText(string text, string langCode = null)
        {
            var app = Application.Current;
            if (app == null) return;

            app.Dispatcher.Invoke(() =>
            {
                if (_current == null)
                    _current = new ResultWindow();

                _current.Editor.Text = text ?? "";
                _current.UpdateCount();
                _current.Title = string.IsNullOrEmpty(langCode)
                    ? "Grabbed Text — TextLift"
                    : $"Grabbed Text ({langCode}) — TextLift";
                _current.SetStatus(string.IsNullOrEmpty(langCode) ? "Captured" : $"Captured · {langCode}");

                if (!_current.IsVisible) _current.Show();
                if (_current.WindowState == WindowState.Minimized) _current.WindowState = WindowState.Normal;
                _current.Activate();
                _current.Editor.Focus();
                _current.Editor.SelectAll();
            });
        }

        private void Editor_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            UpdateCount();
        }

        private void UpdateCount()
        {
            var text = Editor.Text ?? "";
            var lines = string.IsNullOrEmpty(text) ? 0 : text.Split('\n').Length;
            CountText.Text = $"{text.Length} chars · {lines} lines";
        }

        private void CopyButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(Editor.Text))
            {
                SetStatus("Nothing to copy");
                return;
            }
            if (ClipboardService.SetText(Editor.Text))
                SetStatus("Copied to clipboard");
            else
                SetStatus("Copy failed");
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Filter = "Text file (*.txt)|*.txt|All files (*.*)|*.*",
                FileName = "grabbed-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt"
            };
            if (dlg.ShowDialog(this) == true)
            {
                try
                {
                    File.WriteAllText(dlg.FileName, Editor.Text ?? "");
                    SetStatus("Saved to " + Path.GetFileName(dlg.FileName));
                }
                catch (Exception ex)
                {
                    SetStatus("Save failed: " + ex.Message);
                }
            }
        }

        private void ClearButton_Click(object sender, RoutedEventArgs e)
        {
            Editor.Clear();
            SetStatus("Cleared");
        }

        private void GrabAgainButton_Click(object sender, RoutedEventArgs e)
        {
            // Hide so the window doesn't appear in the next screenshot.
            Hide();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ((App)Application.Current).StartGrab();
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        private void WrapCheck_Changed(object sender, RoutedEventArgs e)
        {
            // Checked fires during XAML parse (because IsChecked="True" is set declaratively)
            // before sibling controls below WrapCheck are created — guard against null.
            if (Editor == null) return;
            Editor.TextWrapping = WrapCheck.IsChecked == true
                ? TextWrapping.Wrap
                : TextWrapping.NoWrap;
        }

        private void SetStatus(string text) => StatusText.Text = text;
    }
}
