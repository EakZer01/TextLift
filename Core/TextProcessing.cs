using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TextLift.Core
{
    /// <summary>
    /// Pure text transforms applied to OCR output from the result window. No UI or I/O
    /// dependencies, so each method is deterministic and unit-testable in isolation.
    ///
    /// Line endings: callers may pass text with \r\n, \r or \n. Every method normalizes
    /// to \n internally and emits \n so behavior doesn't depend on the source's newline style.
    /// </summary>
    public static class TextProcessing
    {
        private static string NormalizeNewlines(string text)
            => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');

        /// <summary>
        /// Merge lines that were wrapped mid-paragraph back into single lines. A blank
        /// line is treated as a paragraph break and preserved. Joining a line that ends
        /// with a hyphen (a hyphenated word split across lines) glues the halves with no
        /// space; otherwise a single space is inserted.
        /// </summary>
        public static string JoinWrappedLines(string text)
        {
            var lines = NormalizeNewlines(text).Split('\n');
            var sb = new StringBuilder();
            bool atParagraphStart = true;

            foreach (var raw in lines)
            {
                var line = raw.TrimEnd();

                if (line.Trim().Length == 0)
                {
                    // Blank line = paragraph break.
                    sb.Append('\n').Append('\n');
                    atParagraphStart = true;
                    continue;
                }

                if (atParagraphStart)
                {
                    sb.Append(line.TrimStart());
                    atParagraphStart = false;
                }
                else if (sb.Length > 0 && sb[sb.Length - 1] == '-')
                {
                    // De-hyphenate: "inter-\nnational" -> "international".
                    sb.Length -= 1;
                    sb.Append(line.TrimStart());
                }
                else
                {
                    sb.Append(' ').Append(line.TrimStart());
                }
            }

            // Collapse the doubled \n we used for paragraph breaks, and trim outer blanks.
            return CollapseParagraphGaps(sb.ToString()).Trim();
        }

        private static string CollapseParagraphGaps(string text)
            => Regex.Replace(text, "\n{3,}", "\n\n");

        /// <summary>Trim leading/trailing whitespace from every line, leaving content intact.</summary>
        public static string TrimLines(string text)
        {
            var lines = NormalizeNewlines(text).Split('\n').Select(l => l.Trim());
            return string.Join("\n", lines).Trim('\n');
        }

        /// <summary>Drop empty/whitespace-only lines entirely.</summary>
        public static string RemoveBlankLines(string text)
        {
            var lines = NormalizeNewlines(text)
                .Split('\n')
                .Where(l => l.Trim().Length > 0);
            return string.Join("\n", lines);
        }

        /// <summary>
        /// Normalize intra-line whitespace: every run of spaces/tabs becomes a single
        /// space (so lone tabs become spaces too), and each line is trimmed.
        /// </summary>
        public static string CollapseSpaces(string text)
        {
            var lines = NormalizeNewlines(text)
                .Split('\n')
                .Select(l => Regex.Replace(l, "[ \t]+", " ").Trim());
            return string.Join("\n", lines);
        }

        /// <summary>Count whitespace-delimited words.</summary>
        public static int WordCount(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;
            return text.Split(new[] { ' ', '\t', '\n', '\r', '\f', '\v' },
                              StringSplitOptions.RemoveEmptyEntries).Length;
        }
    }
}
