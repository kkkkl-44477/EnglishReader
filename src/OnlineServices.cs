using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace EnglishReader
{
    internal static class HttpTransport
    {
        private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 EnglishReader/1.0";

        static HttpTransport()
        {
            // .NET Framework defaults to older TLS versions on some Windows builds.
            // Both dictionary and translation endpoints require modern TLS.
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            ServicePointManager.Expect100Continue = false;
        }

        public static string Get(string url, int timeoutMs)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.Timeout = timeoutMs;
            request.ReadWriteTimeout = timeoutMs;
            request.KeepAlive = false;
            request.UserAgent = UserAgent;
            request.Accept = "application/json, text/plain, */*";
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (WebResponse response = request.GetResponse())
            using (Stream stream = response.GetResponseStream())
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                return reader.ReadToEnd();
            }
        }

        public static string Describe(Exception ex)
        {
            WebException web = ex as WebException;
            if (web != null)
            {
                if (web.Status == WebExceptionStatus.Timeout) return "请求超时";
                WebResponse response = web.Response;
                if (response != null)
                {
                    try
                    {
                        HttpWebResponse http = (HttpWebResponse)response;
                        return "HTTP " + ((int)http.StatusCode).ToString(CultureInfo.InvariantCulture);
                    }
                    catch
                    {
                        return "网络请求失败";
                    }
                }
                if (web.Status == WebExceptionStatus.NameResolutionFailure || web.Status == WebExceptionStatus.ConnectFailure)
                    return "网络不可用";
                return "网络请求失败（" + web.Status.ToString() + "）";
            }
            return ex.Message;
        }
    }

    public sealed class YoudaoDictionaryClient
    {
        private const int TimeoutMs = 7000;
        private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer();

        public WordLookupResult Lookup(string word)
        {
            WordLookupResult result = new WordLookupResult();
            string display = TextRules.CleanText(word).Trim();
            if (display.Length == 0)
            {
                result.Error = "空单词";
                return result;
            }
            try
            {
                string url = "https://dict.youdao.com/jsonapi?q=" + Uri.EscapeDataString(display);
                string json = HttpTransport.Get(url, TimeoutMs);
                string parseError;
                WordInfo info = ParseDictionaryJson(json, display, out parseError);
                if (info == null || (string.IsNullOrEmpty(info.UsPhone) && string.IsNullOrEmpty(info.UkPhone) && string.IsNullOrEmpty(info.Definition)))
                {
                    result.Error = parseError.Length > 0 ? parseError : "词典暂未收录该词";
                    return result;
                }
                result.Success = true;
                result.Info = info;
                return result;
            }
            catch (Exception ex)
            {
                result.Error = HttpTransport.Describe(ex);
                return result;
            }
        }

        public static WordInfo ParseDictionaryJson(string json, string requestedWord, out string error)
        {
            error = "";
            IDictionary<string, object> root = null;
            try
            {
                root = Serializer.DeserializeObject(json) as IDictionary<string, object>;
            }
            catch (Exception ex)
            {
                error = "词典返回格式异常";
                Logger.Warn("Dictionary: JSON parse failed; detail=" + ex.Message);
                return null;
            }
            if (root == null)
            {
                error = "词典返回格式异常";
                return null;
            }

            string usPhone = "";
            string ukPhone = "";
            List<string> rawDefinitions = new List<string>();

            object ecObject;
            if (root.TryGetValue("ec", out ecObject))
            {
                IDictionary<string, object> ec = AsDictionary(ecObject);
                IDictionary<string, object> wordEntry = FirstDictionary(ec, "word");
                if (wordEntry != null)
                {
                    usPhone = GetString(wordEntry, "usphone").Trim();
                    ukPhone = GetString(wordEntry, "ukphone").Trim();
                    object[] trs = GetArray(wordEntry, "trs");
                    if (trs != null)
                    {
                        for (int t = 0; t < trs.Length; t++)
                        {
                            IDictionary<string, object> trsEntry = AsDictionary(trs[t]);
                            object[] trArray = GetArray(trsEntry, "tr");
                            if (trArray == null) continue;
                            for (int k = 0; k < trArray.Length; k++)
                            {
                                IDictionary<string, object> tr = AsDictionary(trArray[k]);
                                IDictionary<string, object> l = AsDictionary(GetValue(tr, "l"));
                                object meaning = GetValue(l, "i");
                                object[] meaningArray = meaning as object[];
                                if (meaningArray != null)
                                {
                                    for (int m = 0; m < meaningArray.Length; m++)
                                    {
                                        if (meaningArray[m] != null) rawDefinitions.Add(Convert.ToString(meaningArray[m], CultureInfo.InvariantCulture));
                                    }
                                }
                                else if (meaning is string)
                                {
                                    rawDefinitions.Add((string)meaning);
                                }
                            }
                        }
                    }
                }
            }

            // No phonetic in ec (often proper nouns): try the simpler word block.
            if (usPhone.Length == 0 && ukPhone.Length == 0)
            {
                object simpleObject;
                if (root.TryGetValue("simple", out simpleObject))
                {
                    IDictionary<string, object> simple = AsDictionary(simpleObject);
                    IDictionary<string, object> simpleWord = FirstDictionary(simple, "word");
                    if (simpleWord != null)
                    {
                        string us = GetString(simpleWord, "usphone").Trim();
                        string uk = GetString(simpleWord, "ukphone").Trim();
                        if (us.Length > 0) usPhone = us;
                        if (uk.Length > 0) ukPhone = uk;
                    }
                }
            }

            string definition = BuildConciseDefinition(rawDefinitions);

            // Last resort for Chinese meaning: the human web-translation block.
            List<string> webMeanings = new List<string>();
            object webObject;
            if (root.TryGetValue("web_trans", out webObject))
            {
                IDictionary<string, object> web = AsDictionary(webObject);
                object[] translations = GetArray(web, "web-translation");
                IDictionary<string, object> chosen = null;
                if (translations != null)
                {
                    for (int i = 0; i < translations.Length; i++)
                    {
                        IDictionary<string, object> item = AsDictionary(translations[i]);
                        if (item == null) continue;
                        if (chosen == null) chosen = item;
                        string key = GetString(item, "key").Trim();
                        if (string.Equals(key, requestedWord, StringComparison.OrdinalIgnoreCase))
                        {
                            chosen = item;
                            break;
                        }
                    }
                }
                object[] trans = GetArray(chosen, "trans");
                if (trans != null)
                {
                    for (int i = 0; i < trans.Length && webMeanings.Count < 3; i++)
                    {
                        IDictionary<string, object> item = AsDictionary(trans[i]);
                        string value = GetString(item, "value").Trim();
                        if (value.Length > 0 && !webMeanings.Contains(value)) webMeanings.Add(value);
                    }
                }
            }
            if (definition.Length == 0 && webMeanings.Count > 0)
            {
                string fallback = string.Join("；", webMeanings.ToArray());
                if (fallback.Length > 88) fallback = fallback.Substring(0, 87) + "…";
                definition = fallback;
            }

            WordInfo info = new WordInfo();
            info.Word = requestedWord;
            info.UsPhone = CleanPhone(usPhone);
            info.UkPhone = CleanPhone(ukPhone);
            info.Definition = definition;
            info.Source = "youdao";
            if (info.UsPhone.Length == 0 && info.UkPhone.Length == 0 && info.Definition.Length == 0)
            {
                error = "词典暂未收录该词";
                return null;
            }
            return info;
        }

        private static string CleanPhone(string phone)
        {
            if (string.IsNullOrEmpty(phone)) return "";
            string cleaned = Regex.Replace(phone.Trim(), @"\s+", " ");
            return cleaned.Trim('/', '[', ']', ' ');
        }

        /// <summary>
        /// Keeps at most two parts of speech and three senses per part.
        /// </summary>
        public static string BuildConciseDefinition(IEnumerable<string> rawDefinitions)
        {
            List<string> lines = new List<string>();
            if (rawDefinitions == null) return "";
            foreach (string raw in rawDefinitions)
            {
                if (lines.Count >= 2) break;
                if (string.IsNullOrEmpty(raw)) continue;
                string clean = WebUtility.HtmlDecode(raw).Replace('\u00A0', ' ');
                clean = Regex.Replace(clean, @"<[^<>\s]{1,20}>", "");
                clean = Regex.Replace(clean, @"\s+", " ").Trim();
                if (clean.Length == 0) continue;
                string[] senses = Regex.Split(clean, @"[；;]");
                List<string> kept = new List<string>();
                for (int i = 0; i < senses.Length && kept.Count < 3; i++)
                {
                    string sense = senses[i].Trim().Trim('；', ';', ' ').Trim();
                    if (sense.Length == 0) continue;
                    if (kept.Contains(sense)) continue;
                    kept.Add(sense);
                }
                if (kept.Count == 0) continue;
                string line = string.Join("；", kept.ToArray());
                if (line.Length > 88) line = line.Substring(0, 87).TrimEnd() + "…";
                if (!lines.Contains(line)) lines.Add(line);
            }
            return string.Join("\n", lines.ToArray());
        }

        private static IDictionary<string, object> AsDictionary(object value)
        {
            return value as IDictionary<string, object>;
        }

        private static IDictionary<string, object> FirstDictionary(IDictionary<string, object> parent, string key)
        {
            object[] items = GetArray(parent, key);
            if (items == null) return null;
            for (int i = 0; i < items.Length; i++)
            {
                IDictionary<string, object> item = AsDictionary(items[i]);
                if (item != null) return item;
            }
            return null;
        }

        private static object GetValue(IDictionary<string, object> dictionary, string key)
        {
            if (dictionary == null) return null;
            object value;
            if (dictionary.TryGetValue(key, out value)) return value;
            return null;
        }

        private static object[] GetArray(IDictionary<string, object> dictionary, string key)
        {
            return GetValue(dictionary, key) as object[];
        }

        private static string GetString(IDictionary<string, object> dictionary, string key)
        {
            object value = GetValue(dictionary, key);
            if (value == null) return "";
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        }
    }

    internal sealed class OnlineServiceException : Exception
    {
        public OnlineServiceException(string message) : base(message) { }
    }

    public sealed class MyMemoryTranslationClient
    {
        public const int MaxChunkCharacters = 450;
        private const int TimeoutMs = 10000;
        private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer();

        public TranslationOutcome Translate(string text, Func<bool> stillWanted)
        {
            TranslationOutcome outcome = new TranslationOutcome();
            string normalized = TextRules.NormalizeWhitespace(text);
            if (normalized.Length == 0)
            {
                outcome.Error = "没有可翻译的内容";
                return outcome;
            }
            List<string> chunks = SplitForTranslation(normalized, MaxChunkCharacters);
            List<string> parts = new List<string>();
            for (int i = 0; i < chunks.Count; i++)
            {
                if (stillWanted != null && !stillWanted())
                {
                    outcome.Error = "已取消";
                    outcome.Translation = string.Concat(parts.ToArray());
                    outcome.Partial = parts.Count > 0;
                    return outcome;
                }
                try
                {
                    string translated = TranslateChunk(chunks[i]);
                    parts.Add(translated);
                }
                catch (Exception ex)
                {
                    string reason;
                    if (ex is OnlineServiceException) reason = ex.Message;
                    else reason = HttpTransport.Describe(ex);
                    Logger.Warn("Translation: chunk failed; index=" + i.ToString() + "; count=" + chunks.Count.ToString() + "; reason=" + reason);
                    if (parts.Count > 0)
                    {
                        outcome.Partial = true;
                        outcome.Translation = string.Concat(parts.ToArray());
                        outcome.Error = "部分内容未能翻译（" + reason + "）";
                        return outcome;
                    }
                    outcome.Error = reason;
                    return outcome;
                }
            }
            if (parts.Count == 0)
            {
                outcome.Error = "翻译服务没有返回结果";
                return outcome;
            }
            outcome.Success = true;
            outcome.Translation = string.Concat(parts.ToArray());
            return outcome;
        }

        private string TranslateChunk(string chunk)
        {
            string url = "https://api.mymemory.translated.net/get?q=" + Uri.EscapeDataString(chunk) + "&langpair=en%7Czh-CN";
            string json = HttpTransport.Get(url, TimeoutMs);
            IDictionary<string, object> root = null;
            try
            {
                root = Serializer.DeserializeObject(json) as IDictionary<string, object>;
            }
            catch
            {
                throw new OnlineServiceException("翻译服务返回格式异常");
            }
            if (root == null) throw new OnlineServiceException("翻译服务返回格式异常");

            object statusObject;
            int status = 0;
            if (root.TryGetValue("responseStatus", out statusObject) && statusObject != null)
            {
                int.TryParse(Convert.ToString(statusObject, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out status);
            }
            string details = "";
            object detailsObject;
            if (root.TryGetValue("responseDetails", out detailsObject) && detailsObject != null)
                details = Convert.ToString(detailsObject, CultureInfo.InvariantCulture) ?? "";
            bool quotaFinished = false;
            object quotaObject;
            if (root.TryGetValue("quotaFinished", out quotaObject) && quotaObject != null)
            {
                string q = quotaObject.ToString();
                quotaFinished = string.Equals(q, "true", StringComparison.OrdinalIgnoreCase);
            }
            object dataObject;
            string translated = "";
            if (root.TryGetValue("responseData", out dataObject))
            {
                IDictionary<string, object> data = AsDictionary(dataObject);
                if (data != null)
                {
                    object translatedObject;
                    if (data.TryGetValue("translatedText", out translatedObject) && translatedObject != null)
                        translated = Convert.ToString(translatedObject, CultureInfo.InvariantCulture) ?? "";
                }
            }
            if (status != 200)
            {
                string upperDetails = details.ToUpperInvariant();
                if (quotaFinished || upperDetails.Contains("USAGE LIMIT") || upperDetails.Contains("QUOTA"))
                    throw new OnlineServiceException("免费翻译额度暂时用尽，请稍后再试");
                if (upperDetails.Contains("QUERY LENGTH"))
                    throw new OnlineServiceException("翻译内容超过服务的单次长度限制");
                if (status == 429)
                    throw new OnlineServiceException("翻译请求过于频繁，请稍后再试");
                if (status == 403)
                    throw new OnlineServiceException("翻译服务暂时拒绝了请求（" + status.ToString(CultureInfo.InvariantCulture) + "）");
                if (status == 0) throw new OnlineServiceException("翻译服务返回状态异常");
                throw new OnlineServiceException("翻译服务暂时不可用（状态 " + status.ToString(CultureInfo.InvariantCulture) + "）");
            }
            translated = WebUtility.HtmlDecode(translated).Trim();
            if (translated.Length == 0) throw new OnlineServiceException("翻译服务没有返回译文");
            if (string.Equals(translated, details, StringComparison.OrdinalIgnoreCase) && details.IndexOf("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new OnlineServiceException("免费翻译额度暂时用尽，请稍后再试");
            return translated;
        }

        /// <summary>
        /// Splits normalized English text into chunks no longer than maxChars.
        /// Sentence-ending punctuation is preferred, then whitespace, then a safe hard cut.
        /// Concatenating returned chunks with single spaces reconstructs the normalized input.
        /// </summary>
        public static List<string> SplitForTranslation(string text, int maxChars)
        {
            if (maxChars < 20) throw new ArgumentOutOfRangeException("maxChars");
            string normalized = TextRules.NormalizeWhitespace(text);
            List<string> chunks = new List<string>();
            int start = 0;
            while (start < normalized.Length)
            {
                int remaining = normalized.Length - start;
                if (remaining <= maxChars)
                {
                    string tail = normalized.Substring(start).Trim();
                    if (tail.Length > 0) chunks.Add(tail);
                    break;
                }
                int limit = start + maxChars;
                int cut = FindCut(normalized, start, limit, maxChars);
                if (cut <= start) cut = limit;
                if (cut > start + 1 && cut < normalized.Length && char.IsHighSurrogate(normalized[cut - 1]) && char.IsLowSurrogate(normalized[cut])) cut--;
                string piece = normalized.Substring(start, cut - start).Trim();
                if (piece.Length > 0) chunks.Add(piece);
                start = cut;
                while (start < normalized.Length && normalized[start] == ' ') start++;
            }
            return chunks;
        }

        private static int FindCut(string s, int start, int limit, int maxChars)
        {
            int sentenceLowerBound = start + Math.Max(1, maxChars / 2);
            for (int i = limit - 1; i >= sentenceLowerBound; i--)
            {
                char c = s[i];
                if (c == '.' || c == '!' || c == '?' || c == ';' || c == '。' || c == '！' || c == '？' || c == '；')
                {
                    if (i + 1 >= s.Length || s[i + 1] == ' ') return i + 1;
                }
            }
            for (int i = limit - 1; i > start; i--)
            {
                if (s[i] == ' ') return i;
            }
            return limit;
        }

        private static IDictionary<string, object> AsDictionary(object value)
        {
            return value as IDictionary<string, object>;
        }
    }
}
