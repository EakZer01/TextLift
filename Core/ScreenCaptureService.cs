using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;

namespace TextLift.Core
{
    public static class ScreenCaptureService
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        static ScreenCaptureService()
        {
            // Ensure CopyFromScreen returns real device pixels on high-DPI monitors.
            try { SetProcessDPIAware(); } catch { /* ignore — may already be set via app manifest */ }
        }

        /// <summary>
        /// Capture the given screen rectangle (in device pixels) into a 32bpp ARGB bitmap.
        /// </summary>
        public static Bitmap Capture(System.Drawing.Rectangle screenRectDevicePx)
        {
            if (screenRectDevicePx.Width <= 0 || screenRectDevicePx.Height <= 0)
                return null;

            var bmp = new Bitmap(screenRectDevicePx.Width, screenRectDevicePx.Height,
                                 System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(screenRectDevicePx.Location, System.Drawing.Point.Empty, screenRectDevicePx.Size);
            }
            return bmp;
        }

        /// <summary>
        /// Convert a WPF (DIP) rectangle from the given visual to device-pixel coordinates.
        /// </summary>
        public static System.Drawing.Rectangle WpfRectToScreenPixels(UIElement reference, Rect rectDip)
        {
            // PointToScreen returns device-pixel coordinates on a per-monitor-DPI-aware process,
            // which is sufficient for CopyFromScreen (also device pixels). No manual DPI math needed.
            var topLeftScreen = reference.PointToScreen(rectDip.TopLeft);
            var bottomRightScreen = reference.PointToScreen(rectDip.BottomRight);

            var widthPx = (int)Math.Round(Math.Abs(bottomRightScreen.X - topLeftScreen.X));
            var heightPx = (int)Math.Round(Math.Abs(bottomRightScreen.Y - topLeftScreen.Y));
            var x = (int)Math.Round(Math.Min(topLeftScreen.X, bottomRightScreen.X));
            var y = (int)Math.Round(Math.Min(topLeftScreen.Y, bottomRightScreen.Y));

            return new System.Drawing.Rectangle(x, y, widthPx, heightPx);
        }
    }
}
