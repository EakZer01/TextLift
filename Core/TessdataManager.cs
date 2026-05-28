using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace TextLift.Core
{
    /// <summary>
    /// Manages the per-user tessdata folder where Tesseract .traineddata language
    /// files live. Downloads from the official tesseract-ocr/tessdata GitHub repo.
    /// </summary>
    public static class TessdataManager
    {
        // tessdata_best = full-precision LSTM models. Significantly more accurate than the
        // default `tessdata` branch for scripts with combining marks (Thai, Arabic, CJK).
        // Size trade-off: Thai grows 1 MB → 7 MB, English shrinks 22 MB → 11 MB.
        private const string BaseUrl = "https://raw.githubusercontent.com/tesseract-ocr/tessdata_best/main/";

        public static readonly IReadOnlyList<LanguageInfo> KnownLanguages = new[]
        {
            new LanguageInfo("eng",     "English"),
            new LanguageInfo("tha",     "Thai"),
            new LanguageInfo("jpn",     "Japanese"),
            new LanguageInfo("jpn_vert","Japanese (Vertical)"),
            new LanguageInfo("kor",     "Korean"),
            new LanguageInfo("chi_sim", "Chinese (Simplified)"),
            new LanguageInfo("chi_tra", "Chinese (Traditional)"),
            new LanguageInfo("fra",     "French"),
            new LanguageInfo("deu",     "German"),
            new LanguageInfo("spa",     "Spanish"),
            new LanguageInfo("rus",     "Russian"),
            new LanguageInfo("ara",     "Arabic"),
            new LanguageInfo("vie",     "Vietnamese"),
            new LanguageInfo("ita",     "Italian"),
            new LanguageInfo("por",     "Portuguese"),
            new LanguageInfo("nld",     "Dutch"),
        };

        public class LanguageInfo
        {
            public string Code { get; }
            public string DisplayName { get; }
            public LanguageInfo(string code, string name) { Code = code; DisplayName = name; }
        }

        public static string TessdataPath
        {
            get
            {
                var folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "TextLift", "tessdata");
                if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
                return folder;
            }
        }

        public static string FilePathFor(string langCode)
        {
            return Path.Combine(TessdataPath, langCode + ".traineddata");
        }

        /// <summary>
        /// Map legacy BCP-47 tags (used by the old Windows.Media.Ocr backend) onto
        /// Tesseract ISO codes. Anything we don't recognize maps to "eng".
        /// </summary>
        public static string NormalizeLanguageCode(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return "eng";

            // Multi-language: normalize each part independently, dedupe, rejoin.
            if (code.Contains('+'))
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var parts = new List<string>();
                foreach (var p in code.Split('+'))
                {
                    var norm = NormalizeLanguageCode(p);
                    if (seen.Add(norm)) parts.Add(norm);
                }
                return string.Join("+", parts);
            }

            // Already a known Tesseract code → keep as-is.
            foreach (var l in KnownLanguages)
                if (string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase))
                    return l.Code;

            // BCP-47 → Tesseract migration.
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "en-US", "eng" },     { "en", "eng" },
                { "th-TH", "tha" },     { "th", "tha" },
                { "ja-JP", "jpn" },     { "ja", "jpn" },
                { "ko-KR", "kor" },     { "ko", "kor" },
                { "zh-Hans-CN", "chi_sim" }, { "zh-Hans", "chi_sim" },
                { "zh-CN", "chi_sim" }, { "zh", "chi_sim" },
                { "zh-Hant-TW", "chi_tra" }, { "zh-Hant", "chi_tra" }, { "zh-TW", "chi_tra" },
                { "fr-FR", "fra" },     { "fr", "fra" },
                { "de-DE", "deu" },     { "de", "deu" },
                { "es-ES", "spa" },     { "es", "spa" },
                { "ru-RU", "rus" },     { "ru", "rus" },
                { "ar-SA", "ara" },     { "ar", "ara" },
                { "vi-VN", "vie" },     { "vi", "vie" },
                { "it-IT", "ita" },     { "it", "ita" },
                { "pt-PT", "por" },     { "pt-BR", "por" }, { "pt", "por" },
                { "nl-NL", "nld" },     { "nl", "nld" },
            };
            return map.TryGetValue(code, out var iso) ? iso : "eng";
        }

        public static bool IsInstalled(string langCode)
        {
            if (string.IsNullOrWhiteSpace(langCode)) return false;
            // Tesseract multi-language syntax: "eng+tha" — every component must be present.
            foreach (var part in langCode.Split('+'))
            {
                var p = part.Trim();
                if (string.IsNullOrEmpty(p)) return false;
                var path = FilePathFor(p);
                if (!File.Exists(path) || new FileInfo(path).Length <= 0) return false;
            }
            return true;
        }

        public static IReadOnlyList<string> ListInstalled()
        {
            try
            {
                return Directory.GetFiles(TessdataPath, "*.traineddata")
                    .Select(Path.GetFileNameWithoutExtension)
                    .ToList();
            }
            catch { return new List<string>(); }
        }

        public static bool Delete(string langCode)
        {
            try
            {
                var path = FilePathFor(langCode);
                if (File.Exists(path)) { File.Delete(path); return true; }
                return false;
            }
            catch { return false; }
        }

        /// <summary>
        /// Download &lt;lang&gt;.traineddata from the official tessdata repo.
        /// Writes atomically (download to .part, rename on success) so a partial file
        /// can never be loaded by the OCR engine.
        /// </summary>
        public static async Task<DownloadResult> DownloadAsync(
            string langCode,
            IProgress<double> progress = null,
            CancellationToken ct = default)
        {
            var result = new DownloadResult();
            if (string.IsNullOrWhiteSpace(langCode)) { result.Error = "No language code"; return result; }

            var url = BaseUrl + langCode + ".traineddata";
            var finalPath = FilePathFor(langCode);
            var tempPath = finalPath + ".part";

            try
            {
                // GitHub requires TLS 1.2+; .NET Framework defaults are flaky.
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;

                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("TextLift/1.0");

                    using (var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                    {
                        if (resp.StatusCode == HttpStatusCode.NotFound)
                        {
                            result.Error = $"Language '{langCode}' not found on the tessdata server.";
                            return result;
                        }
                        resp.EnsureSuccessStatusCode();

                        var total = resp.Content.Headers.ContentLength ?? -1L;
                        using (var inStream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var outStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                        {
                            var buffer = new byte[81920];
                            long copied = 0;
                            int read;
                            while ((read = await inStream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false)) > 0)
                            {
                                await outStream.WriteAsync(buffer, 0, read, ct).ConfigureAwait(false);
                                copied += read;
                                if (total > 0 && progress != null)
                                    progress.Report((double)copied / total);
                            }
                            result.BytesDownloaded = copied;
                        }
                    }
                }

                // Sanity check — .traineddata files are at minimum ~100KB; an HTML error
                // page from GitHub would be much smaller.
                if (new FileInfo(tempPath).Length < 10000)
                {
                    File.Delete(tempPath);
                    result.Error = "Downloaded file is too small — server likely returned an error page.";
                    return result;
                }

                if (File.Exists(finalPath)) File.Delete(finalPath);
                File.Move(tempPath, finalPath);

                result.Success = true;
                return result;
            }
            catch (OperationCanceledException)
            {
                TryDelete(tempPath);
                result.Error = "Cancelled.";
                return result;
            }
            catch (Exception ex)
            {
                Logger.Error($"Download of '{langCode}' failed", ex);
                TryDelete(tempPath);
                result.Error = ex.Message;
                return result;
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        public class DownloadResult
        {
            public bool Success { get; set; }
            public long BytesDownloaded { get; set; }
            public string Error { get; set; }
        }
    }
}
