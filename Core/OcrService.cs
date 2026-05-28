using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Tesseract;
// Disambiguate: both System.Drawing.Imaging and Tesseract expose `ImageFormat` / `PixelFormat`.
using GdiImageFormat = System.Drawing.Imaging.ImageFormat;
using GdiPixelFormat = System.Drawing.Imaging.PixelFormat;

namespace TextLift.Core
{
    /// <summary>
    /// OCR via Tesseract with an image preprocessing pipeline tuned for screen grabs.
    ///
    /// Pipeline per grab:
    ///   1. Upscale screen text (~96 DPI) toward Tesseract's preferred ~300 DPI, but by an
    ///      INTEGER factor capped at 6× so tiny grabs don't get blown up into a mushy blur.
    ///   2. Convert to grayscale, detect a dark theme (mean brightness &lt; 128) and invert
    ///      if needed — Tesseract expects dark text on a light background.
    ///   3. Keep the image as high-resolution GRAYSCALE (no hard Otsu threshold). Tesseract's
    ///      own adaptive binarizer keeps thin strokes on small/anti-aliased text that a global
    ///      threshold tends to erase (e.g. the stem of a capital "T").
    ///   4. Surround the image with a white "quiet zone" margin — Tesseract is markedly more
    ///      accurate when text isn't flush against the image edge.
    ///   5. Recognize with LstmOnly + an auto-selected page-segmentation mode (single line vs
    ///      block, from the region's aspect ratio) and preserve_interword_spaces=1.
    ///
    /// Engine instances aren't thread-safe, so a single lock serializes recognition.
    /// </summary>
    public static class OcrService
    {
        // Target resolution for the longest side after upscaling, and a hard cap on how many
        // times we'll enlarge a small grab (beyond this, bicubic upscaling just adds blur).
        private const int UpscaleTargetMinDim = 2400;
        private const int MaxUpscaleFactor = 6;

        private static readonly object _lock = new object();
        private static TesseractEngine _engine;
        private static string _engineLang;

        public static Task<string> RecognizeAsync(Bitmap bitmap, string langCode)
        {
            if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));
            if (string.IsNullOrWhiteSpace(langCode)) langCode = "eng";

            if (!TessdataManager.IsInstalled(langCode))
                return Task.FromResult(string.Empty);

            // Pick the segmentation mode from the ORIGINAL region shape before we pad/scale it.
            var psm = ChoosePsm(bitmap.Width, bitmap.Height);

            // Bitmap isn't thread-safe — run the preprocessing pipeline on the calling
            // thread and pass the encoded PNG bytes to the threadpool.
            byte[] pngBytes;
            using (var prepared = PrepareForOcr(bitmap))
            using (var ms = new MemoryStream())
            {
                prepared.Save(ms, GdiImageFormat.Png);
                pngBytes = ms.ToArray();
            }

            return Task.Run(() =>
            {
                lock (_lock)
                {
                    var engine = GetEngine(langCode);
                    using (var pix = Pix.LoadFromMemory(pngBytes))
                    using (var page = engine.Process(pix, psm))
                    {
                        return page.GetText() ?? string.Empty;
                    }
                }
            });
        }

        /// <summary>
        /// A very wide, short region is almost certainly a single line of text; treat it as
        /// such (PSM 7) so Tesseract doesn't hunt for a multi-line layout that isn't there.
        /// Everything else is handled as a uniform block (PSM 6).
        /// </summary>
        private static PageSegMode ChoosePsm(int srcW, int srcH)
        {
            if (srcW <= 0 || srcH <= 0) return PageSegMode.SingleBlock;
            return (double)srcW / srcH >= 8.0 ? PageSegMode.SingleLine : PageSegMode.SingleBlock;
        }

        private static TesseractEngine GetEngine(string lang)
        {
            // Caller already holds _lock.
            if (_engine != null && _engineLang == lang) return _engine;

            _engine?.Dispose();
            _engine = new TesseractEngine(TessdataManager.TessdataPath, lang, EngineMode.LstmOnly);
            _engine.DefaultPageSegMode = PageSegMode.SingleBlock;
            // Preserve repeated spaces — critical for code indentation, also helpful for tables.
            _engine.SetVariable("preserve_interword_spaces", "1");
            // We feed images that are effectively 300 DPI after upscale + SetResolution.
            _engine.SetVariable("user_defined_dpi", "300");
            _engineLang = lang;
            return _engine;
        }

        public static void ResetEngine()
        {
            lock (_lock)
            {
                _engine?.Dispose();
                _engine = null;
                _engineLang = null;
            }
        }

        // ------------------------ Preprocessing ------------------------

        private static Bitmap PrepareForOcr(Bitmap source)
        {
            using (var argb = ToArgb(source))
            using (var scaled = MaybeUpscale(argb))
            using (var gray = GrayscaleAutoInvert(scaled))
            {
                return AddQuietZone(gray);
            }
        }

        /// <summary>Canonicalize to 32bpp ARGB so the pixel loops have one format to handle.</summary>
        private static Bitmap ToArgb(Bitmap src)
        {
            var argb = new Bitmap(src.Width, src.Height, GdiPixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(argb))
                g.DrawImage(src, 0, 0, src.Width, src.Height);
            return argb;
        }

        /// <summary>
        /// Enlarge small grabs by a whole-number factor (2×–6×) toward the target resolution.
        /// Integer scaling with high-quality bicubic keeps glyph edges crisp; an arbitrary
        /// fractional blow-up of a tiny region (e.g. 20×) just produces a soft, smeared image.
        /// Images already at/above the target are left at native size, tagged 300 DPI.
        /// </summary>
        private static Bitmap MaybeUpscale(Bitmap src)
        {
            var maxDim = Math.Max(src.Width, src.Height);
            if (maxDim >= UpscaleTargetMinDim)
            {
                var copy = new Bitmap(src.Width, src.Height, GdiPixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(copy)) g.DrawImage(src, 0, 0);
                copy.SetResolution(300f, 300f);
                return copy;
            }

            var factor = (int)Math.Ceiling((double)UpscaleTargetMinDim / maxDim);
            factor = Math.Max(2, Math.Min(MaxUpscaleFactor, factor));

            var newW = src.Width * factor;
            var newH = src.Height * factor;

            var resized = new Bitmap(newW, newH, GdiPixelFormat.Format32bppArgb);
            resized.SetResolution(300f, 300f);
            using (var g = Graphics.FromImage(resized))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.DrawImage(src, 0, 0, newW, newH);
            }
            return resized;
        }

        /// <summary>
        /// One-pass grayscale + mean-brightness dark-theme detection; invert if the source is
        /// light-on-dark. Returns a 24bpp grayscale bitmap at 300 DPI — deliberately NOT
        /// binarized, so Tesseract's adaptive thresholder can keep faint/thin strokes.
        /// </summary>
        private static Bitmap GrayscaleAutoInvert(Bitmap src)
        {
            int w = src.Width, h = src.Height;
            var rect = new Rectangle(0, 0, w, h);

            // Read source pixels (32bpp ARGB, BGRA layout in memory).
            var srcData = src.LockBits(rect, ImageLockMode.ReadOnly, GdiPixelFormat.Format32bppArgb);
            int srcStride = srcData.Stride;
            var srcBuf = new byte[srcStride * h];
            Marshal.Copy(srcData.Scan0, srcBuf, 0, srcBuf.Length);
            src.UnlockBits(srcData);

            var gray = new byte[w * h];
            long sum = 0;
            for (int y = 0; y < h; y++)
            {
                int rowStart = y * srcStride;
                int grayRow = y * w;
                for (int x = 0; x < w; x++)
                {
                    int i = rowStart + x * 4;
                    int b = srcBuf[i];
                    int g = srcBuf[i + 1];
                    int r = srcBuf[i + 2];
                    // ITU-R BT.601 luma
                    int lum = (r * 299 + g * 587 + b * 114) / 1000;
                    gray[grayRow + x] = (byte)lum;
                    sum += lum;
                }
            }

            int total = w * h;
            bool isDark = (sum / total) < 128;
            if (isDark)
                for (int i = 0; i < gray.Length; i++) gray[i] = (byte)(255 - gray[i]);

            // Emit 24bpp gray (R=G=B). 24bpp is well-supported by Leptonica/Tesseract.
            var output = new Bitmap(w, h, GdiPixelFormat.Format24bppRgb);
            var outData = output.LockBits(rect, ImageLockMode.WriteOnly, GdiPixelFormat.Format24bppRgb);
            int outStride = outData.Stride;
            var outBuf = new byte[outStride * h];
            for (int y = 0; y < h; y++)
            {
                int rowStart = y * outStride;
                int grayRow = y * w;
                for (int x = 0; x < w; x++)
                {
                    byte v = gray[grayRow + x];
                    int i = rowStart + x * 3;
                    outBuf[i] = v; outBuf[i + 1] = v; outBuf[i + 2] = v;
                }
            }
            Marshal.Copy(outBuf, 0, outData.Scan0, outBuf.Length);
            output.UnlockBits(outData);
            output.SetResolution(300f, 300f);
            return output;
        }

        /// <summary>
        /// Paste the image onto a larger white canvas so there's a blank margin (quiet zone)
        /// on every side. The grayscale step already guarantees dark-on-light, so white is the
        /// correct background. Margin scales with image size, clamped to 16–60 px.
        /// </summary>
        private static Bitmap AddQuietZone(Bitmap src)
        {
            int maxDim = Math.Max(src.Width, src.Height);
            int margin = Math.Min(60, Math.Max(16, (int)Math.Round(maxDim * 0.04)));

            var padded = new Bitmap(src.Width + margin * 2, src.Height + margin * 2, GdiPixelFormat.Format24bppRgb);
            padded.SetResolution(300f, 300f);
            using (var g = Graphics.FromImage(padded))
            {
                g.Clear(System.Drawing.Color.White);
                // Unscaled keeps the prepared pixels 1:1 (no extra resampling).
                g.DrawImageUnscaled(src, margin, margin);
            }
            return padded;
        }
    }
}
