using System;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Application = System.Windows.Application;

namespace TextLift.Windows
{
    public partial class ToastWindow : Window
    {
        private static ToastWindow _current;

        public ToastWindow()
        {
            InitializeComponent();
        }

        public static void ShowToast(string previewText, bool success)
        {
            var app = Application.Current;
            if (app == null) return;

            app.Dispatcher.Invoke(() =>
            {
                // Only one toast at a time — replace the previous one.
                _current?.Close();

                var w = new ToastWindow();
                if (success)
                {
                    w.IconText.Text = "✓";
                    w.IconText.Foreground = System.Windows.Media.Brushes.LimeGreen;
                    w.TitleText.Text = "Copied!";
                    w.PreviewText.Text = previewText ?? "";
                    w.PreviewText.Visibility = string.IsNullOrEmpty(previewText) ? Visibility.Collapsed : Visibility.Visible;
                }
                else
                {
                    w.IconText.Text = "!";
                    w.IconText.Foreground = System.Windows.Media.Brushes.Orange;
                    w.TitleText.Text = previewText ?? "Something went wrong";
                    w.PreviewText.Visibility = Visibility.Collapsed;
                }

                _current = w;

                // Position bottom-right of primary working area (avoids the taskbar).
                w.Opacity = 0;
                w.Show();
                w.UpdateLayout();

                var work = Screen.PrimaryScreen.WorkingArea;
                var src = PresentationSource.FromVisual(w);
                var scaleX = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                var scaleY = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

                var workWidthDip = work.Width / scaleX;
                var workHeightDip = work.Height / scaleY;
                var workLeftDip = work.Left / scaleX;
                var workTopDip = work.Top / scaleY;

                w.Left = workLeftDip + workWidthDip - w.ActualWidth - 20;
                w.Top = workTopDip + workHeightDip - w.ActualHeight - 20;

                w.AnimateAndAutoClose();
            });
        }

        private void AnimateAndAutoClose()
        {
            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160));
            BeginAnimation(OpacityProperty, fadeIn);

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                var fadeOut = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(220));
                fadeOut.Completed += (_, __) =>
                {
                    if (_current == this) _current = null;
                    Close();
                };
                BeginAnimation(OpacityProperty, fadeOut);
            };
            timer.Start();
        }
    }
}
