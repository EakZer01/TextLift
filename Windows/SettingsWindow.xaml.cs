using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TextLift.Core;

namespace TextLift.Windows
{
    public partial class SettingsWindow : Window
    {
        private bool _loading = true;
        private bool _captureHotkey;

        public class LanguageItem
        {
            public string Code { get; set; }
            public string DisplayName { get; set; }
        }

        public SettingsWindow()
        {
            InitializeComponent();
            Loaded += (s, e) => Populate();
        }

        private void Populate()
        {
            _loading = true;
            var settings = App.Settings;

            // Belt-and-suspenders migration. App startup also normalizes, but if the user
            // hand-edits settings.json or upgrades partially, catch it here too.
            var normalized = TessdataManager.NormalizeLanguageCode(settings.Language);
            if (!string.Equals(normalized, settings.Language, StringComparison.Ordinal))
            {
                settings.Language = normalized;
                ((App)Application.Current).ApplySettings(settings);
                OcrService.ResetEngine();
            }

            var installed = new HashSet<string>(TessdataManager.ListInstalled(), StringComparer.OrdinalIgnoreCase);
            var items = new List<LanguageItem>();
            foreach (var lang in TessdataManager.KnownLanguages)
            {
                var label = installed.Contains(lang.Code)
                    ? lang.DisplayName + "  ✓"
                    : lang.DisplayName + "  (not installed)";
                items.Add(new LanguageItem { Code = lang.Code, DisplayName = label });
            }

            LanguageBox.ItemsSource = items;

            // Restore multi-language selection from the saved code (e.g. "eng+tha").
            var currentParts = new HashSet<string>(
                (settings.Language ?? "").Split('+').Select(p => p.Trim()),
                StringComparer.OrdinalIgnoreCase);
            LanguageBox.SelectedItems.Clear();
            foreach (var item in items)
            {
                if (currentParts.Contains(item.Code))
                    LanguageBox.SelectedItems.Add(item);
            }
            if (LanguageBox.SelectedItems.Count == 0 && items.Count > 0)
                LanguageBox.SelectedItems.Add(items[0]);

            UpdateLanguageHint(installed);

            HotkeyBox.Text = FormatHotkey(settings.HotkeyModifiers, settings.HotkeyKey);
            HotkeyHint.Text = "";

            StartupCheck.IsChecked = settings.StartWithWindows;
            ToastCheck.IsChecked = settings.ShowToast;
            SoundCheck.IsChecked = settings.PlaySound;
            ResultWindowCheck.IsChecked = settings.ShowResultWindow;
            TrayCheck.IsChecked = settings.RunInTray;
            SelectThemeItem(settings.Theme);

            _loading = false;
            SetStatus($"Ready · active OCR language: {settings.Language}", ready: true);
        }

        private void UpdateLanguageHint(HashSet<string> installed)
        {
            var selected = LanguageBox.SelectedItems.Cast<LanguageItem>().ToList();
            if (selected.Count == 0)
            {
                LanguageHint.Text = "Pick at least one language.";
                InstallLangButton.Visibility = Visibility.Collapsed;
                return;
            }

            var missing = selected.Where(s => !installed.Contains(s.Code)).ToList();
            if (missing.Count > 0)
            {
                LanguageHint.Text = missing.Count == 1
                    ? $"\"{TessdataManager.KnownLanguages.First(k => k.Code == missing[0].Code).DisplayName}\" not downloaded yet. Click Download (~5-15 MB)."
                    : $"{missing.Count} languages not downloaded yet. Click Download to fetch them all.";
                InstallLangButton.Content = "Download";
                InstallLangButton.Visibility = Visibility.Visible;
            }
            else
            {
                LanguageHint.Text = selected.Count > 1
                    ? "Multi-language OCR active. Tip: for best accuracy, pick only the language(s) you're grabbing — extra languages can add misreads."
                    : "Ready. Click Re-download to refresh the .traineddata file.";
                InstallLangButton.Content = "Re-download";
                InstallLangButton.Visibility = Visibility.Visible;
            }
        }

        private static string FormatHotkey(string mods, string key)
        {
            if (string.IsNullOrWhiteSpace(mods)) return key ?? "";
            return mods.Replace("+", " + ") + " + " + key;
        }

        // ---------- Event handlers ----------

        private void LanguageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;

            var codes = LanguageBox.SelectedItems
                .Cast<LanguageItem>()
                .Select(i => i.Code)
                .ToList();

            if (codes.Count == 0)
            {
                // Don't persist an empty language; just hint and wait.
                LanguageHint.Text = "Pick at least one language.";
                InstallLangButton.Visibility = Visibility.Collapsed;
                SetStatus("No language selected", ready: false);
                return;
            }

            var combined = string.Join("+", codes);
            var settings = App.Settings;
            settings.Language = combined;
            ((App)Application.Current).ApplySettings(settings);
            OcrService.ResetEngine();

            var installed = new HashSet<string>(TessdataManager.ListInstalled(), StringComparer.OrdinalIgnoreCase);
            UpdateLanguageHint(installed);
            SetStatus($"Ready · active OCR language: {combined}", ready: true);
        }

        private async void InstallLangButton_Click(object sender, RoutedEventArgs e)
        {
            var selected = LanguageBox.SelectedItems.Cast<LanguageItem>().ToList();
            if (selected.Count == 0) return;

            // If everything's already installed, treat the click as Re-download of the selection.
            var currentInstalled = new HashSet<string>(TessdataManager.ListInstalled(), StringComparer.OrdinalIgnoreCase);
            var toFetch = selected.Where(s => !currentInstalled.Contains(s.Code)).ToList();
            if (toFetch.Count == 0) toFetch = selected;

            InstallLangButton.IsEnabled = false;
            LanguageBox.IsEnabled = false;

            var totalSizeBytes = 0L;
            var failures = new List<string>();
            for (var i = 0; i < toFetch.Count; i++)
            {
                var item = toFetch[i];
                var label = TessdataManager.KnownLanguages.First(k => k.Code == item.Code).DisplayName;
                var index = i + 1;

                SetStatus($"Downloading {item.Code} ({index}/{toFetch.Count})…", ready: false);
                var progress = new Progress<double>(pct =>
                {
                    LanguageHint.Text = $"[{index}/{toFetch.Count}] {label} — {pct * 100:F0}%";
                });

                var result = await TessdataManager.DownloadAsync(item.Code, progress);
                if (result.Success)
                    totalSizeBytes += result.BytesDownloaded;
                else
                    failures.Add($"{label}: {result.Error}");
            }

            InstallLangButton.IsEnabled = true;
            LanguageBox.IsEnabled = true;

            OcrService.ResetEngine();
            // Repopulate refreshes installed markers AND restores the multi-selection
            // from the now-saved language string.
            Populate();

            if (failures.Count == 0)
            {
                SetStatus("Download complete", ready: true);
                MessageBox.Show(this,
                    $"Downloaded {toFetch.Count} language file(s) ({totalSizeBytes / 1024.0 / 1024.0:F1} MB total).\n" +
                    "Ready to use immediately.",
                    "Languages ready", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                SetStatus($"{failures.Count} download(s) failed", ready: true);
                MessageBox.Show(this,
                    "Some downloads failed:\n\n" + string.Join("\n", failures),
                    "Download issues", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void EditHotkeyButton_Click(object sender, RoutedEventArgs e)
        {
            _captureHotkey = true;
            HotkeyBox.Text = "Press new hotkey…";
            HotkeyHint.Text = "Hold modifiers (Ctrl/Shift/Alt/Win) then press a key.";
            HotkeyBox.Focus();
            Keyboard.Focus(HotkeyBox);
        }

        private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!_captureHotkey) return;
            e.Handled = true;

            if (e.Key == Key.Escape)
            {
                _captureHotkey = false;
                HotkeyBox.Text = FormatHotkey(App.Settings.HotkeyModifiers, App.Settings.HotkeyKey);
                HotkeyHint.Text = "Cancelled.";
                return;
            }

            if (!HotkeyManager.TryCapture(e, out var mods, out var key))
                return;

            _captureHotkey = false;

            var settings = App.Settings;
            settings.HotkeyModifiers = mods;
            settings.HotkeyKey = key;
            ((App)Application.Current).ApplySettings(settings);

            HotkeyBox.Text = FormatHotkey(mods, key);
            HotkeyHint.Text = "Hotkey updated.";
        }

        private void HotkeyBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_captureHotkey)
            {
                _captureHotkey = false;
                HotkeyBox.Text = FormatHotkey(App.Settings.HotkeyModifiers, App.Settings.HotkeyKey);
            }
        }

        private void Option_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            var settings = App.Settings;
            settings.StartWithWindows = StartupCheck.IsChecked == true;
            settings.ShowToast = ToastCheck.IsChecked == true;
            settings.PlaySound = SoundCheck.IsChecked == true;
            settings.ShowResultWindow = ResultWindowCheck.IsChecked == true;
            settings.RunInTray = TrayCheck.IsChecked == true;
            ((App)Application.Current).ApplySettings(settings);
        }

        private void SelectThemeItem(string theme)
        {
            foreach (ComboBoxItem item in ThemeBox.Items)
            {
                if (string.Equals((string)item.Tag, theme, StringComparison.OrdinalIgnoreCase))
                {
                    ThemeBox.SelectedItem = item;
                    return;
                }
            }
            ThemeBox.SelectedIndex = 0; // default: Follow Windows
        }

        private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            var tag = (ThemeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "System";
            var settings = App.Settings;
            settings.Theme = tag;
            ((App)Application.Current).ApplySettings(settings); // re-applies theme live
        }

        private void OpenLogsButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Logger.LogDirectory)
                {
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to open logs folder", ex);
                MessageBox.Show(this, "Couldn't open the logs folder:\n" + ex.Message,
                    "TextLift", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void GrabNowButton_Click(object sender, RoutedEventArgs e)
        {
            Hide();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ((App)Application.Current).StartGrab();
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        private void Window_StateChanged(object sender, EventArgs e)
        {
            // Minimize-to-tray: when the user clicks the titlebar minimize button,
            // hide the window instead of leaving a taskbar button. We deliberately do
            // NOT reset WindowState here (resetting while hidden leaves the window in a
            // broken state) — ShowSettings restores it to Normal when bringing it back.
            if (WindowState == WindowState.Minimized && App.Settings != null && App.Settings.RunInTray)
            {
                Hide();
                ((App)Application.Current).NotifyHiddenToTray();
            }
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (App.Settings != null && App.Settings.RunInTray)
            {
                e.Cancel = true;
                Hide();
                ((App)Application.Current).NotifyHiddenToTray();
            }
            else
            {
                Application.Current.Shutdown();
            }
        }

        private void SetStatus(string text, bool ready)
        {
            StatusText.Text = text;
            StatusDot.Fill = ready ? new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E))
                                    : new SolidColorBrush(Color.FromRgb(0xEA, 0xB3, 0x08));
        }
    }
}
