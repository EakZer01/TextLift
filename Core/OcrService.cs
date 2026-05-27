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
    ///   1. Upscale to ≥ 2400 px on the longest side with bicubic — screen text is
    ///      ~96 DPI; Tesseract's training assumes ~300 DPI.
    ///   2. Convert to grayscale, build histogram, detect dark theme (avg brightness
    ///      &lt; 128). Invert if dark — Tesseract expects dark text on light background.
    ///   3. Otsu binarization — push pixels to pure black/white so anti-aliasing and
    ///      syntax-highlight color shifts don't fool the recognizer.
    ///   4. Hand to a cached TesseractEngine running LstmOnly + PSM SingleBlock with
    ///      preserve_interword_spaces=1 (keeps code indentation) and user_defined_dpi=300.
    ///
    /// Engine instances aren't thread-safe, so a single lock serializes recognition.
    /// </summary>
    public static class OcrService
    {
        private const int UpscaleTargetMinDim = 2400;

        private static readonly object _lock = new object();
        private static TesseractEngine _engine;
        private static string _engineLang;

        public static Task<string> RecognizeAsync(Bitmap bitmap, string langCode)
        {
            if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));
            if (string.IsNullOrWhiteSpace(langCode)) langCode = "eng";

            if (!TessdataManager.IsInstalled(langCode))
                return Task.FromResult(string.Empty);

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
                    using (var page = engine.Process(pix, PageSegMode.SingleBlock))
                    {
                        return page.GetText() ?? string.Empty;
                    }
                }
            });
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
            {
                return GrayscaleAutoInvertBinarize(scaled);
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

            var scale = (double)UpscaleTargetMinDim / maxDim;
            var newW = Math.Max(1, (int)Math.Round(src.Width * scale));
            var newH = Math.Max(1, (int)Math.Round(src.Height * scale));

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
        /// One-pass grayscale + histogram, dark-theme detection by mean brightness,
        /// invert if dark, then Otsu's method to pick a binarization threshold.
        /// Returns a 24bpp B/W bitmap at 300 DPI.
        /// </summary>
        private static Bitmap GrayscaleAutoInvertBinarize(Bitmap src)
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
            var hist = new int[256];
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
                    hist[lum]++;
                    sum += lum;
                }
            }

            int total = w * h;
            bool isDark = (sum / total) < 128;
            if (isDark)
            {
                for (int i = 0; i < gray.Length; i++) gray[i] = (byte)(255 - gray[i]);
                Array.Clear(hist, 0, hist.Length);
                for (int i = 0; i < gray.Length; i++) hist[gray[i]]++;
            }

            // Otsu's method — pick threshold maximizing between-class variance.
            long sumAll = 0;
            for (int i = 0; i < 256; i++) sumAll += (long)i * hist[i];
            long sumB = 0;
            int wB = 0;
            double maxVar = -1;
            int threshold = 128;
            for (int t = 0; t < 256; t++)
            {
                wB += hist[t];
                if (wB == 0) continue;
                int wF = total - wB;
                if (wF == 0) break;
                sumB += (long)t * hist[t];
                double mB = (double)sumB / wB;
                double mF = (double)(sumAll - sumB) / wF;
                double between = (double)wB * wF * (mB - mF) * (mB - mF);
                if (between > maxVar) { maxVar = between; threshold = t; }
            }

            // Produce 24bpp B/W output. 24bpp is well-supported by Leptonica/Tesseract.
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
                    byte v = gray[grayRow + x] > threshold ? (byte)255 : (byte)0;
                    int i = rowStart + x * 3;
                    outBuf[i] = v; outBuf[i + 1] = v; outBuf[i + 2] = v;
                }
            }
            Marshal.Copy(outBuf, 0, outData.Scan0, outBuf.Length);
            output.UnlockBits(outData);
            output.SetResolution(300f, 300f);
            return output;
        }
    }
}
