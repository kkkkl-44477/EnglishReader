using System;
using System.Globalization;
using System.Text;

namespace EnglishReader
{
    /// <summary>
    /// Pure text classification and normalization. No UI or network dependencies.
    /// </summary>
    public static class TextRules
    {
        public static string CleanText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            StringBuilder sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c == '\u200B' || c == '\u200C' || c == '\u200D' || c == '\uFEFF' || c == '\u00AD') continue;
                if (c == '\u2019' || c == '\u02BC') { sb.Append('\''); continue; }
                if (c == '\u2010' || c == '\u2011') { sb.Append('-'); continue; }
                if (c == '\u00A0' || c == '\u202F' || c == '\u2007') { sb.Append(' '); continue; }
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static bool IsAsciiLetter(char c)
        {
            return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
        }

        private static bool IsAsciiDigit(char c)
        {
            return c >= '0' && c <= '9';
        }

        private static bool IsLatinLetter(char c)
        {
            if (IsAsciiLetter(c)) return true;
            if ((c >= '\u00C0' && c <= '\u024F') || (c >= '\u1E00' && c <= '\u1EFF'))
                return char.IsLetter(c);
            return false;
        }

        private static bool IsWordChar(char c)
        {
            return IsAsciiLetter(c) || IsAsciiDigit(c) || IsLatinLetter(c);
        }

        private static bool IsWordSeparator(char c)
        {
            return c == '\'' || c == '-';
        }

        /// <summary>
        /// Accepts exactly one English word, possibly wrapped in quotes/punctuation.
        /// Internal apostrophes and hyphens are preserved. Multiple words are rejected.
        /// </summary>
        public static bool TryNormalizeAutoWord(string raw, out string word)
        {
            word = "";
            if (string.IsNullOrEmpty(raw)) return false;
            string s = CleanText(raw).Trim();
            if (s.Length == 0 || s.Length > 96) return false;
            int start = 0;
            int end = s.Length;
            // Strip wrapping punctuation and spaces, but never silently strip a
            // leading/trailing hyphen or apostrophe. Those are validated below.
            while (start < end && !IsWordChar(s[start]) && !IsWordSeparator(s[start])) start++;
            while (end > start && !IsWordChar(s[end - 1]) && !IsWordSeparator(s[end - 1])) end--;
            if (start >= end) return false;
            // Anything outside the candidate must be neutral wrapping, not text
            // from another script. This prevents "你好 world" becoming "world".
            for (int i = 0; i < start; i++)
            {
                if (char.IsLetterOrDigit(s[i])) return false;
            }
            for (int i = end; i < s.Length; i++)
            {
                if (char.IsLetterOrDigit(s[i])) return false;
            }
            string token = s.Substring(start, end - start);
            if (token.Length > 80) return false;
            bool hasLetter = false;
            bool previousWasSeparator = false;
            int apostropheCount = 0;
            for (int i = 0; i < token.Length; i++)
            {
                char c = token[i];
                if (IsWordChar(c))
                {
                    if (char.IsLetter(c)) hasLetter = true;
                    previousWasSeparator = false;
                }
                else if (IsWordSeparator(c))
                {
                    if (i == 0 || i == token.Length - 1 || previousWasSeparator) return false;
                    if (c == '\'' && ++apostropheCount > 1) return false;
                    previousWasSeparator = true;
                }
                else
                {
                    return false;
                }
            }
            if (!hasLetter) return false;
            word = token;
            return true;
        }

        /// <summary>
        /// Classifies a hotkey selection. A single word uses the dictionary view; any
        /// other English selection (including arbitrarily long text) is a sentence.
        /// Non-English text is rejected conservatively.
        /// </summary>
        public static SelectionInfo ClassifySelection(string raw)
        {
            SelectionInfo info = new SelectionInfo();
            info.Kind = SelectionKind.Invalid;
            if (string.IsNullOrEmpty(raw)) return info;
            string cleaned = CleanText(raw).Trim();
            if (cleaned.Length == 0) return info;

            string word;
            if (TryNormalizeAutoWord(cleaned, out word))
            {
                info.Kind = SelectionKind.Word;
                info.Word = word;
                info.Display = word;
                return info;
            }

            bool hasLatinLetter = false;
            for (int i = 0; i < cleaned.Length; i++)
            {
                char c = cleaned[i];
                if (char.IsWhiteSpace(c)) continue;
                if (c >= 32 && c <= 126)
                {
                    if (IsAsciiLetter(c)) hasLatinLetter = true;
                    continue;
                }
                if (IsLatinLetter(c))
                {
                    hasLatinLetter = true;
                    continue;
                }
                if (char.IsHighSurrogate(c) || char.IsLowSurrogate(c)) return info;
                UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(c);
                if (category == UnicodeCategory.ConnectorPunctuation ||
                    category == UnicodeCategory.DashPunctuation ||
                    category == UnicodeCategory.OpenPunctuation ||
                    category == UnicodeCategory.ClosePunctuation ||
                    category == UnicodeCategory.InitialQuotePunctuation ||
                    category == UnicodeCategory.FinalQuotePunctuation ||
                    category == UnicodeCategory.OtherPunctuation ||
                    category == UnicodeCategory.CurrencySymbol ||
                    category == UnicodeCategory.MathSymbol ||
                    category == UnicodeCategory.ModifierSymbol ||
                    category == UnicodeCategory.OtherSymbol)
                    continue;
                return info;
            }
            if (!hasLatinLetter) return info;
            info.Kind = SelectionKind.Sentence;
            info.Display = cleaned;
            return info;
        }

        /// <summary>
        /// Maximum length (in characters) of a sentence that automatic mouse selection
        /// may read and translate. Longer passages stay available through the manual hotkey.
        /// </summary>
        public const int AutomaticSentenceMaxChars = 500;

        /// <summary>
        /// Decides whether a mouse-selected text is read automatically: any single word,
        /// or a sentence up to AutomaticSentenceMaxChars. Invalid or empty text is never read.
        /// </summary>
        public static bool CanAutoRead(SelectionInfo selection)
        {
            if (selection == null) return false;
            if (selection.Kind == SelectionKind.Word) return true;
            if (selection.Kind == SelectionKind.Sentence && selection.Display != null &&
                selection.Display.Length <= AutomaticSentenceMaxChars) return true;
            return false;
        }

        /// <summary>
        /// Collapses all whitespace to single spaces and trims. Used for TTS and network queries.
        /// </summary>
        public static string NormalizeWhitespace(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string cleaned = CleanText(text);
            StringBuilder sb = new StringBuilder(cleaned.Length);
            bool pendingSpace = false;
            for (int i = 0; i < cleaned.Length; i++)
            {
                char c = cleaned[i];
                if (char.IsWhiteSpace(c))
                {
                    if (sb.Length > 0) pendingSpace = true;
                    continue;
                }
                if (pendingSpace)
                {
                    sb.Append(' ');
                    pendingSpace = false;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        public static string WordCacheKey(string word)
        {
            return CleanText(word).Trim().ToLowerInvariant();
        }

        public static string TranslationCacheKey(string normalizedQuery)
        {
            return NormalizeWhitespace(normalizedQuery);
        }
    }
}
