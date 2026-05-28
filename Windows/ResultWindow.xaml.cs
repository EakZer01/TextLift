using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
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
            var words = TextProcessing.WordCount(text);
            CountText.Text = $"{text.Length} chars · {words} words · {lines} lines";
        }

        // ---------- Core actions ----------

        private void CopyButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(Editor.Text))
            {
                SetStatus("Nothing to copy");
                return;
            }
            SetStatus(ClipboardService.SetText(Editor.Text) ? "Copied to clipboard" : "Copy failed");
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
                    Logger.Error("Save failed", ex);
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

        // ---------- Post-processing (Ctrl+Z reverts each transform) ----------

        private void JoinLinesButton_Click(object sender, RoutedEventArgs e)
            => ApplyTransform(TextProcessing.JoinWrappedLines, "Joined wrapped lines");

        private void TrimButton_Click(object sender, RoutedEventArgs e)
            => ApplyTransform(t => TextProcessing.CollapseSpaces(TextProcessing.TrimLines(t)), "Trimmed whitespace");

        private void RemoveBlankButton_Click(object sender, RoutedEventArgs e)
            => ApplyTransform(TextProcessing.RemoveBlankLines, "Removed blank lines");

        private void ApplyTransform(Func<string, string> transform, string status)
        {
            if (string.IsNullOrEmpty(Editor.Text)) { SetStatus("Nothing to process"); return; }
            // SelectAll + SelectedText assignment keeps the TextBox undo stack intact so Ctrl+Z works.
            Editor.SelectAll();
            Editor.SelectedText = transform(Editor.Text);
            Editor.SelectionLength = 0;
            Editor.CaretIndex = 0;
            SetStatus(status);
        }

        // ---------- Translate ----------

        private void TranslateButton_Click(object sender, RoutedEventArgs e)
        {
            var text = Editor.SelectionLength > 0 ? Editor.SelectedText : Editor.Text;
            if (string.IsNullOrWhiteSpace(text)) { SetStatus("Nothing to translate"); return; }

            // Google Translate caps the query in the URL; keep it well under the limit.
            const int max = 4000;
            if (text.Length > max) text = text.Substring(0, max);

            var target = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            if (string.IsNullOrWhiteSpace(target)) target = "en";

            var url = "https://translate.google.com/?sl=auto&tl=" + target +
                      "&op=translate&text=" + Uri.EscapeDataString(text);
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                SetStatus("Opened Google Translate");
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to open translate URL", ex);
                SetStatus("Couldn't open browser: " + ex.Message);
            }
        }

        // ---------- Find ----------

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                OpenFindBar();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && FindBar.Visibility == Visibility.Visible)
            {
                CloseFindBar();
                e.Handled = true;
            }
        }

        private void FindButton_Click(object sender, RoutedEventArgs e) => OpenFindBar();
        private void FindClose_Click(object sender, RoutedEventArgs e) => CloseFindBar();

        private void OpenFindBar()
        {
            FindBar.Visibility = Visibility.Visible;
            if (Editor.SelectionLength > 0) FindText.Text = Editor.SelectedText;
            FindText.Focus();
            FindText.SelectAll();
        }

        private void CloseFindBar()
        {
            FindBar.Visibility = Visibility.Collapsed;
            FindStatus.Text = "";
            Editor.Focus();
        }

        private void FindText_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { FindNextFrom(Editor.SelectionStart + Editor.SelectionLength); e.Handled = true; }
        }

        private void FindText_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            // Live search from the top as the user types.
            FindNextFrom(0);
        }

        private void FindNext_Click(object sender, RoutedEventArgs e)
            => FindNextFrom(Editor.SelectionStart + Editor.SelectionLength);

        private void FindNextFrom(int startIndex)
        {
            var needle = FindText.Text ?? "";
            if (needle.Length == 0) { FindStatus.Text = ""; return; }

            var hay = Editor.Text ?? "";
            if (startIndex < 0 || startIndex > hay.Length) startIndex = 0;

            var idx = hay.IndexOf(needle, startIndex, StringComparison.OrdinalIgnoreCase);
            if (idx < 0 && startIndex > 0) // wrap around
                idx = hay.IndexOf(needle, 0, StringComparison.OrdinalIgnoreCase);

            if (idx < 0)
            {
                FindStatus.Text = "No matches";
                return;
            }

            Editor.Select(idx, needle.Length);
            // Scroll the match into view without stealing focus from the find box.
            Editor.ScrollToLine(Editor.GetLineIndexFromCharacterIndex(idx));
            FindStatus.Text = "Match";
        }

        private void SetStatus(string text) => StatusText.Text = text;
    }
}
