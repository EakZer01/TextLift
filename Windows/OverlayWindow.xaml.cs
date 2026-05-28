using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TextLift.Core;

namespace TextLift.Windows
{
    public partial class OverlayWindow : Window
    {
        private Point _start;
        private bool _dragging;

        public event EventHandler<System.Drawing.Rectangle> RegionSelected;
        public event EventHandler Cancelled;

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);
        private const int SM_XVIRTUALSCREEN = 76;
        private const int SM_YVIRTUALSCREEN = 77;
        private const int SM_CXVIRTUALSCREEN = 78;
        private const int SM_CYVIRTUALSCREEN = 79;

        public OverlayWindow()
        {
            InitializeComponent();
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            // Span the entire virtual screen (all monitors). Values from GetSystemMetrics
            // are in device pixels; we convert to WPF DIPs via the current DPI.
            var src = PresentationSource.FromVisual(this);
            var dpiScaleX = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            var dpiScaleY = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

            int xPx = GetSystemMetrics(SM_XVIRTUALSCREEN);
            int yPx = GetSystemMetrics(SM_YVIRTUALSCREEN);
            int wPx = GetSystemMetrics(SM_CXVIRTUALSCREEN);
            int hPx = GetSystemMetrics(SM_CYVIRTUALSCREEN);

            Left = xPx / dpiScaleX;
            Top = yPx / dpiScaleY;
            Width = wPx / dpiScaleX;
            Height = hPx / dpiScaleY;

            Activate();
            Focus();
            Keyboard.Focus(this);
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Cancelled?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
            }
        }

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _start = e.GetPosition(SelectionCanvas);
            _dragging = true;
            HintText.Visibility = Visibility.Collapsed;

            Canvas.SetLeft(SelectionRect, _start.X);
            Canvas.SetTop(SelectionRect, _start.Y);
            SelectionRect.Width = 0;
            SelectionRect.Height = 0;
            SelectionRect.Visibility = Visibility.Visible;

            CaptureMouse();
        }

        private void Window_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;
            var p = e.GetPosition(SelectionCanvas);
            var x = Math.Min(p.X, _start.X);
            var y = Math.Min(p.Y, _start.Y);
            var w = Math.Abs(p.X - _start.X);
            var h = Math.Abs(p.Y - _start.Y);
            Canvas.SetLeft(SelectionRect, x);
            Canvas.SetTop(SelectionRect, y);
            SelectionRect.Width = w;
            SelectionRect.Height = h;
        }

        private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();

            var x = Canvas.GetLeft(SelectionRect);
            var y = Canvas.GetTop(SelectionRect);
            var w = SelectionRect.Width;
            var h = SelectionRect.Height;

            if (w < 3 || h < 3)
            {
                // Too small to be a real selection — most likely a stray click or a
                // mis-drag. Don't tear down the overlay; reset and let the user drag
                // again immediately. Esc is the only thing that cancels.
                SelectionRect.Visibility = Visibility.Collapsed;
                HintText.Text = "Selection too small — drag a larger area  ·  Esc to cancel";
                HintText.Visibility = Visibility.Visible;
                return;
            }

            // Hide overlay UI before capture so the dashed border + dim don't leak into the image.
            SelectionRect.Visibility = Visibility.Collapsed;
            this.Visibility = Visibility.Hidden;

            // Allow Windows one paint cycle to actually hide the overlay before CopyFromScreen runs.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var rectDip = new Rect(x, y, w, h);
                var rectPx = ScreenCaptureService.WpfRectToScreenPixels(SelectionCanvas, rectDip);
                RegionSelected?.Invoke(this, rectPx);
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
    }
}
