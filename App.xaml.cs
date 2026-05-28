using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using TextLift.Core;
using TextLift.Models;
using TextLift.Windows;
using Application = System.Windows.Application;

namespace TextLift
{
    public partial class App : Application
    {
        private NotifyIcon _tray;
        private HotkeyManager _hotkey;
        private SettingsWindow _settingsWindow;
        private OverlayWindow _overlay;
        private bool _busy;

        public static AppSettings Settings { get; private set; }

        private void Application_Startup(object sender, StartupEventArgs e)
        {
            MigrateLegacyAppDataFolder();

            Settings = SettingsService.Load();

            // Migrate any legacy BCP-47 language tag (from the Windows.Media.Ocr era)
            // to a Tesseract ISO code before anything else reads Settings.Language.
            var normalized = TextLift.Core.TessdataManager.NormalizeLanguageCode(Settings.Language);
            if (!string.Equals(normalized, Settings.Language, StringComparison.Ordinal))
            {
                Settings.Language = normalized;
                SettingsService.Save(Settings);
            }

            _hotkey = new HotkeyManager();
            _hotkey.HotkeyPressed += (_, __) => Dispatcher.Invoke(StartGrab);
            _hotkey.Register(Settings.HotkeyModifiers, Settings.HotkeyKey);

            InitTray();

            // Reflect StartWithWindows setting into the registry on every launch — keeps
            // the registry honest if the exe was moved.
            StartupService.SetEnabled(Settings.StartWithWindows);

            // Always open the main UI on launch; the user hides it to the tray explicitly.
            ShowSettings();
        }

        /// <summary>
        /// One-shot rename of the per-user data folder from the project's old name.
        /// Preserves user-downloaded .traineddata files and settings across the rename.
        /// </summary>
        private static void MigrateLegacyAppDataFolder()
        {
            try
            {
                var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                var oldDir = Path.Combine(appData, "TextGrabberLite");
                var newDir = Path.Combine(appData, "TextLift");
                if (Directory.Exists(oldDir) && !Directory.Exists(newDir))
                    Directory.Move(oldDir, newDir);
            }
            catch { /* best-effort — never block startup over a migration hiccup */ }
        }

        private void InitTray()
        {
            _tray = new NotifyIcon
            {
                Icon = LoadTrayIcon(),
                Visible = true,
                Text = "TextLift"
            };

            var menu = new ContextMenuStrip();
            menu.Items.Add("Grab Now", null, (s, e) => StartGrab());
            menu.Items.Add("Settings…", null, (s, e) => ShowSettings());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, (s, e) => Shutdown());
            _tray.ContextMenuStrip = menu;

            _tray.DoubleClick += (s, e) => ShowSettings();
        }

        private static Icon LoadTrayIcon()
        {
            try
            {
                var uri = new Uri("pack://application:,,,/Resources/tray_icon.ico", UriKind.Absolute);
                var info = Application.GetResourceStream(uri);
                if (info != null)
                    using (info.Stream)
                        return new Icon(info.Stream);
            }
            catch { /* fall through */ }

            // Fallback: use the executable's own icon so the tray icon is never blank.
            try
            {
                var exe = Assembly.GetEntryAssembly()?.Location;
                if (!string.IsNullOrWhiteSpace(exe))
                    return Icon.ExtractAssociatedIcon(exe);
            }
            catch { /* ignore */ }

            return SystemIcons.Application;
        }

        private bool _trayTipShown;

        /// <summary>
        /// Show a one-time balloon tip letting the user know the app is still alive in
        /// the tray after they hide/minimize the window. Shown once per session only.
        /// </summary>
        public void NotifyHiddenToTray()
        {
            if (_tray == null || _trayTipShown) return;
            _trayTipShown = true;
            _tray.ShowBalloonTip(
                2500,
                "TextLift is still running",
                "The app is in the system tray. Double-click the tray icon to reopen, or use your hotkey to grab text.",
                ToolTipIcon.Info);
        }

        public void ShowSettings()
        {
            if (_settingsWindow == null)
            {
                _settingsWindow = new SettingsWindow();
                _settingsWindow.Closed += (s, e) => _settingsWindow = null;
            }
            _settingsWindow.Show();
            // Restore from a minimized (hidden-to-tray) state and bring to the foreground.
            if (_settingsWindow.WindowState == WindowState.Minimized)
                _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
            _settingsWindow.Topmost = true;
            _settingsWindow.Topmost = false;
            _settingsWindow.Focus();
        }

        public void StartGrab()
        {
            if (_busy) return;
            if (_overlay != null) return;

            _overlay = new OverlayWindow();
            _overlay.RegionSelected += async (s, rectScreenPx) =>
            {
                _overlay.Close();
                _overlay = null;
                await ProcessRegionAsync(rectScreenPx);
            };
            _overlay.Cancelled += (s, e) =>
            {
                _overlay.Close();
                _overlay = null;
            };
            _overlay.Show();
            _overlay.Activate();
        }

        private async Task ProcessRegionAsync(System.Drawing.Rectangle rect)
        {
            if (rect.Width < 3 || rect.Height < 3) return;

            _busy = true;
            UpdateTrayStatus("Capturing…");
            try
            {
                Bitmap bmp;
                try { bmp = ScreenCaptureService.Capture(rect); }
                catch { bmp = null; }

                if (bmp == null) return;

                // Guard: if the configured language isn't installed, fail loud instead
                // of silently returning an empty string from the engine.
                if (!Core.TessdataManager.IsInstalled(Settings.Language))
                {
                    if (Settings.ShowToast)
                        ToastWindow.ShowToast(
                            $"Language '{Settings.Language}' not installed — open Settings to download it.",
                            success: false);
                    return;
                }

                string text;
                using (bmp)
                {
                    text = await OcrService.RecognizeAsync(bmp, Settings.Language);
                }

                if (string.IsNullOrWhiteSpace(text))
                {
                    if (Settings.ShowToast)
                        ToastWindow.ShowToast("No text detected", success: false);
                    return;
                }

                ClipboardService.SetText(text);

                if (Settings.ShowResultWindow)
                    ResultWindow.ShowText(text, Settings.Language);

                if (Settings.ShowToast)
                    ToastWindow.ShowToast(Truncate(text, 40), success: true);
            }
            catch (Exception ex)
            {
                if (Settings.ShowToast)
                    ToastWindow.ShowToast("OCR failed: " + ex.Message, success: false);
            }
            finally
            {
                _busy = false;
                UpdateTrayStatus(null);
            }
        }

        private void UpdateTrayStatus(string status)
        {
            if (_tray == null) return;
            _tray.Text = string.IsNullOrEmpty(status) ? "TextLift" : "TextLift — " + status;
        }

        private static string Truncate(string text, int max)
        {
            text = text.Replace('\n', ' ').Replace('\r', ' ').Trim();
            return text.Length <= max ? text : text.Substring(0, max - 1) + "…";
        }

        /// <summary>
        /// Called by SettingsWindow after a settings change so the new hotkey takes effect.
        /// </summary>
        public void ApplySettings(AppSettings settings)
        {
            Settings = settings;
            SettingsService.Save(settings);
            _hotkey.Register(settings.HotkeyModifiers, settings.HotkeyKey);
            StartupService.SetEnabled(settings.StartWithWindows);
        }

        private void Application_Exit(object sender, ExitEventArgs e)
        {
            try { _hotkey?.Dispose(); } catch { }
            if (_tray != null)
            {
                _tray.Visible = false;
                _tray.Dispose();
                _tray = null;
            }
        }
    }
}
