using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Speech.Synthesis;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using EnglishReader;

namespace EnglishReaderTests
{
    internal static class Runner
    {
        private static int passed;
        private static int failed;

        private static void Check(bool condition, string name)
        {
            if (condition)
            {
                passed++;
                Console.WriteLine("PASS " + name);
            }
            else
            {
                failed++;
                Console.WriteLine("FAIL " + name);
            }
        }

        private static void Equal<T>(T expected, T actual, string name)
        {
            Check(EqualityComparer<T>.Default.Equals(expected, actual), name + (EqualityComparer<T>.Default.Equals(expected, actual) ? "" : " | expected=" + expected + " actual=" + actual));
        }

        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            if (args.Length > 0 && args[0] == "--screenshot-active")
            {
                Console.WriteLine("screenshot-active=" + (ScreenshotToolGuard.IsScreenshotActive() ? "true" : "false"));
                return 0;
            }
            string temp = Path.Combine(Path.GetTempPath(), "EnglishReaderTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            Logger.Initialize(Path.Combine(temp, "logs"));
            try
            {
                TestRules();
                TestCaptureGuards();
                TestStores(Path.Combine(temp, "stores"));
                TestOnline();
                TestSpeech();
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine("FAIL unexpected exception: " + ex.ToString());
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch { }
            }
            Console.WriteLine("RESULT passed=" + passed + " failed=" + failed);
            return failed == 0 ? 0 : 1;
        }

        private static void TestRules()
        {
            string word;
            Check(TextRules.TryNormalizeAutoWord("  “Hello,” ", out word) && word == "Hello", "auto word strips punctuation");
            Check(TextRules.TryNormalizeAutoWord("don't", out word) && word == "don't", "auto word keeps apostrophe");
            Check(TextRules.TryNormalizeAutoWord("don’t", out word) && word == "don't", "auto word normalizes curly apostrophe");
            Check(TextRules.TryNormalizeAutoWord("state-of-the-art", out word) && word == "state-of-the-art", "auto word keeps compound");
            Check(!TextRules.TryNormalizeAutoWord("two words", out word), "auto rejects phrase");
            Check(!TextRules.TryNormalizeAutoWord("hello world", out word), "auto rejects two separate words");
            Check(!TextRules.TryNormalizeAutoWord("12345", out word), "auto rejects digits only");
            Check(!TextRules.TryNormalizeAutoWord("word-", out word), "auto rejects trailing hyphen");
            Check(!TextRules.TryNormalizeAutoWord("-word", out word), "auto rejects leading hyphen");
            Check(!TextRules.TryNormalizeAutoWord("a--b", out word), "auto rejects repeated hyphen");
            Check(!TextRules.TryNormalizeAutoWord("a'b'c", out word), "auto rejects multiple apostrophes");
            Check(!TextRules.TryNormalizeAutoWord("你好", out word), "auto rejects Chinese");
            Check(TextRules.TryNormalizeAutoWord("café", out word) && word == "café", "auto accepts accented Latin word");
            Check(TextRules.TryNormalizeAutoWord("we're", out word) && word == "we're", "auto accepts contraction");

            SelectionKind k = TextRules.ClassifySelection("hello").Kind;
            Equal(SelectionKind.Word, k, "classify word");
            k = TextRules.ClassifySelection("Hello, world! This is a test.").Kind;
            Equal(SelectionKind.Sentence, k, "classify sentence");
            k = TextRules.ClassifySelection("你好 world").Kind;
            Equal(SelectionKind.Invalid, k, "classify mixed Chinese invalid");
            k = TextRules.ClassifySelection("你好，世界。").Kind;
            Equal(SelectionKind.Invalid, k, "classify Chinese invalid");
            k = TextRules.ClassifySelection("...!!!").Kind;
            Equal(SelectionKind.Invalid, k, "classify punctuation only invalid");
            k = TextRules.ClassifySelection("word1").Kind;
            Equal(SelectionKind.Word, k, "classify alphanumeric as word");
            k = TextRules.ClassifySelection("2026").Kind;
            Equal(SelectionKind.Invalid, k, "classify numbers invalid");
            k = TextRules.ClassifySelection("hello\nworld").Kind;
            Equal(SelectionKind.Sentence, k, "classify multiline English as sentence");
            string rawLong = "";
            for (int i = 0; i < 1800; i++) rawLong += "word ";
            SelectionInfo longInfo = TextRules.ClassifySelection(rawLong.Trim());
            Equal(SelectionKind.Sentence, longInfo.Kind, "long selection classified as sentence");
            Check(longInfo.Display.Length > 8000, "long selection preserved without truncation");
            Check(TextRules.CanAutoRead(TextRules.ClassifySelection("hello")), "auto reads a single word");
            Check(TextRules.CanAutoRead(TextRules.ClassifySelection("Hello, world! This is a test.")), "auto reads a normal sentence");
            string limitSentence = new string('a', TextRules.AutomaticSentenceMaxChars);
            Check(TextRules.CanAutoRead(TextRules.ClassifySelection(limitSentence)), "auto reads a sentence at the length limit");
            Check(!TextRules.CanAutoRead(TextRules.ClassifySelection(limitSentence + "b")), "auto leaves an overly long sentence to the hotkey");
            Check(!TextRules.CanAutoRead(TextRules.ClassifySelection("你好，世界。")), "auto never reads invalid text");
            Check(!TextRules.CanAutoRead(longInfo), "auto skips the long selection used for hotkey reading");
            Equal("Hello world again", TextRules.NormalizeWhitespace("  Hello\r\n\tworld   again  "), "normalize whitespace");
            Equal("'hello'", TextRules.WordCacheKey("  'Hello' "), "word key preserves interior apostrophe lowercases");
            Equal("Hello world", TextRules.TranslationCacheKey(" Hello\n world "), "translation key normalizes");
        }

        private static void TestCaptureGuards()
        {
            Check(ScreenshotToolGuard.IsScreenshotProcessName("SnippingTool"), "screenshot guard recognizes SnippingTool");
            Check(ScreenshotToolGuard.IsScreenshotProcessName("snippingtool.exe"), "screenshot guard recognizes SnippingTool.exe");
            Check(ScreenshotToolGuard.IsScreenshotProcessName("ScreenClippingHost"), "screenshot guard recognizes ScreenClippingHost");
            Check(ScreenshotToolGuard.IsScreenshotProcessName("ScreenSketch"), "screenshot guard recognizes ScreenSketch");
            Check(!ScreenshotToolGuard.IsScreenshotProcessName("notepad"), "screenshot guard ignores notepad");
            Check(!ScreenshotToolGuard.IsScreenshotProcessName("WeChat"), "screenshot guard ignores general apps");
            Check(!ScreenshotToolGuard.IsScreenshotProcessName(""), "screenshot guard ignores empty process name");
            Check(ScreenshotToolGuard.IsScreenshotWindowClass("SnipOverlayRootWindow"), "screenshot guard recognizes snip overlay window class");
            Check(!ScreenshotToolGuard.IsScreenshotWindowClass("Chrome_WidgetWin_1"), "screenshot guard ignores browser window class");

            Check(ClipboardGuard.IsImageFormatName("PNG"), "clipboard guard recognizes PNG format");
            Check(ClipboardGuard.IsImageFormatName("DeviceIndependentBitmap"), "clipboard guard recognizes DIB format");
            Check(ClipboardGuard.IsImageFormatName("Bitmap"), "clipboard guard recognizes Bitmap format");
            Check(ClipboardGuard.IsImageFormatName("image/jpeg"), "clipboard guard recognizes JPEG MIME format");
            Check(!ClipboardGuard.IsImageFormatName("UnicodeText"), "clipboard guard ignores Unicode text");
            Check(!ClipboardGuard.IsImageFormatName("HTML Format"), "clipboard guard ignores HTML text");
            Check(!ClipboardGuard.IsImageFormatName(null), "clipboard guard ignores null format");
        }

        private static void TestStores(string dir)
        {
            ConfigStore configs = new ConfigStore(dir);
            AppConfig defaults = configs.Load();
            Equal("Ctrl+Alt+D", defaults.Hotkey, "config default hotkey");
            Check(defaults.AutoStart && defaults.AutoSpeak && defaults.Rate == 0 && defaults.Volume == 100 && defaults.PopupSeconds == 4, "config defaults");
            Check(File.Exists(Path.Combine(dir, "config.json")), "config created");

            AppConfig changed = defaults.Clone();
            changed.Hotkey = "Ctrl+Shift+F9";
            changed.AutoStart = false;
            changed.AutoSpeak = false;
            changed.Rate = 77;
            changed.Volume = -5;
            changed.PopupSeconds = 50;
            changed.VoiceName = null;
            configs.Save(changed);
            AppConfig loaded = new ConfigStore(dir).Load();
            Equal("Ctrl+Shift+F9", loaded.Hotkey, "config hotkey roundtrip");
            Check(!loaded.AutoStart && !loaded.AutoSpeak, "config flags roundtrip");
            Equal(10, loaded.Rate, "rate clamps high");
            Equal(0, loaded.Volume, "volume clamps low");
            Equal(12, loaded.PopupSeconds, "popup duration clamps high");
            Equal("", loaded.VoiceName, "voice null sanitized");

            File.WriteAllText(configs.FilePath, "{ definitely not json", Encoding.UTF8);
            AppConfig recovered = new ConfigStore(dir).Load();
            Equal("Ctrl+Alt+D", recovered.Hotkey, "corrupt config quarantined and defaults restored");
            Check(Directory.GetFiles(dir, "config.json.corrupt-*").Length == 1, "corrupt config backup exists");

            CacheStore cache = new CacheStore(dir);
            WordInfo wi = new WordInfo();
            wi.Word = "hello";
            wi.Definition = "int. 你好";
            wi.UsPhone = "həˈloʊ";
            wi.Source = "test";
            cache.PutWord("hello", wi);
            cache.PutTranslation("Hello world", "你好，世界");
            Equal(1, cache.WordCount, "word cache count");
            Equal(1, cache.TranslationCount, "translation cache count");
            CacheStore reopened = new CacheStore(dir);
            Check(reopened.GetWord("hello") != null && reopened.GetWord("hello").Info.Definition == "int. 你好", "word cache persisted");
            Check(reopened.GetWord("HELLO") == null || reopened.GetWord("HELLO").Info.Word == "hello", "cache dictionary comparer tolerates case");
            Check(reopened.GetTranslation("Hello world") != null && reopened.GetTranslation("Hello world").Translation == "你好，世界", "translation cache persisted");
            Equal(2, reopened.Clear(), "cache clear count");
            Equal(0, reopened.WordCount + reopened.TranslationCount, "cache empty after clear");

            AppConfig edge = new AppConfig();
            edge.PopupSeconds = 1;
            edge.Sanitize();
            Equal(4, edge.PopupSeconds, "popup below minimum reset to default");
            edge.Rate = -99;
            edge.Volume = 999;
            edge.Hotkey = "   ";
            edge.Sanitize();
            Equal(-10, edge.Rate, "rate clamp low");
            Equal(100, edge.Volume, "volume clamp high");
            Equal("Ctrl+Alt+D", edge.Hotkey, "blank hotkey reset");
        }

        private static void TestOnline()
        {
            YoudaoDictionaryClient dict = new YoudaoDictionaryClient();
            foreach (string query in new string[] { "serendipity", "hello", "environment" })
            {
                WordLookupResult r = dict.Lookup(query);
                Console.WriteLine("DICT " + query + " success=" + r.Success + " us=" + (r.Info == null ? "" : r.Info.UsPhone) + " uk=" + (r.Info == null ? "" : r.Info.UkPhone) + " def=" + (r.Info == null ? r.Error : r.Info.Definition.Replace("\n", " | ")));
                Check(r.Success && r.Info != null, "dictionary lookup " + query);
                if (r.Success)
                {
                    Check(r.Info.UsPhone.Length > 0 || r.Info.UkPhone.Length > 0, "dictionary phonetic " + query);
                    Check(r.Info.Definition.Length > 0, "dictionary definition " + query);
                    Check(r.Info.Word.Equals(query, StringComparison.OrdinalIgnoreCase), "dictionary word " + query);
                }
            }
            WordLookupResult nonsense = dict.Lookup("zzzzxxyyqqasdfgh");
            Console.WriteLine("DICT nonsense success=" + nonsense.Success + " error=" + nonsense.Error);
            Check(!nonsense.Success, "dictionary nonsense graceful failure");
            WordLookupResult empty = dict.Lookup("   ");
            Check(!empty.Success, "dictionary empty rejected");

            List<string> chunks = MyMemoryTranslationClient.SplitForTranslation("First sentence here. Second sentence follows! Third question? And more words to finish.", 30);
            Equal("First sentence here. Second sentence follows! Third question? And more words to finish.", string.Join(" ", chunks.ToArray()), "split preserves content");
            Check(chunks.Count > 1, "split produces multiple chunks");
            foreach (string chunk in chunks) Check(chunk.Length <= 30, "split chunk max length: " + chunk);
            string words = "";
            for (int i = 0; i < 120; i++) words += "alpha" + i + " ";
            List<string> wordChunks = MyMemoryTranslationClient.SplitForTranslation(words.Trim(), 50);
            Check(wordChunks.Count > 10, "split long unpunctuated text");
            foreach (string chunk in wordChunks) Check(chunk.Length <= 50, "split respects hard limit: " + chunk.Length);

            MyMemoryTranslationClient mt = new MyMemoryTranslationClient();
            TranslationOutcome tr = mt.Translate("The quick brown fox jumps over the lazy dog.", delegate { return true; });
            Console.WriteLine("TRANSLATE success=" + tr.Success + " partial=" + tr.Partial + " text=" + tr.Translation + " err=" + tr.Error);
            Check(tr.Success && !tr.Partial && tr.Translation.Length > 0, "sentence translation online");
            Check(tr.Translation.IndexOf('的') >= 0 || tr.Translation.IndexOf("快") >= 0 || tr.Translation.IndexOf("狐") >= 0, "sentence translation looks Chinese");
            TranslationOutcome cancel = mt.Translate("This should be cancelled immediately.", delegate { return false; });
            Check(!cancel.Success && cancel.Error == "已取消" && !cancel.Partial, "translation honours cancellation");
            TranslationOutcome emptyTr = mt.Translate("  \r\n ", delegate { return true; });
            Check(!emptyTr.Success, "translation empty rejected");

            StringBuilder longText = new StringBuilder();
            for (int i = 0; i < 36; i++) longText.Append("The library opens at nine in the morning. ");
            string full = longText.ToString().Trim();
            TranslationOutcome multi = mt.Translate(full, delegate { return true; });
            Console.WriteLine("TRANSLATE_LONG inputChars=" + full.Length + " success=" + multi.Success + " partial=" + multi.Partial + " outputChars=" + multi.Translation.Length + " err=" + multi.Error);
            Check(multi.Translation.Length > 50, "long sentence returns translation or partial result");
        }

        private static void TestSpeech()
        {
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Normal;
            SpeechService service = new SpeechService();
            List<VoiceOption> voices = service.GetVoices();
            Console.WriteLine("VOICES count=" + voices.Count);
            foreach (VoiceOption v in voices) Console.WriteLine("VOICE " + v.Name + " | " + v.Culture + " | " + v.Display);
            Check(voices.Count > 0, "at least one offline English voice installed");
            AppConfig cfg = new AppConfig();
            cfg.VoiceName = voices.Count > 0 ? voices[0].Name : "";
            service.Apply(cfg);
            Check(!string.IsNullOrEmpty(service.CurrentVoiceName), "speech selected available voice");
            Equal("0", service.Rate, "speech rate applied");
            string error;
            bool started = service.Speak("Hello. This is an offline pronunciation test.", out error);
            Console.WriteLine("SPEECH started=" + started + " error=" + error + " voice=" + service.CurrentVoiceName);
            Check(started, "offline speech starts");
            if (started)
            {
                ManualResetEvent done = new ManualResetEvent(false);
                bool completedCancelled = true;
                service.Completed += delegate(object s, SpeechDoneEventArgs e) { completedCancelled = e.Cancelled; done.Set(); };
                DateTime deadline = DateTime.UtcNow.AddSeconds(15);
                while (!done.WaitOne(50) && DateTime.UtcNow < deadline) Application.DoEvents();
                Check(done.WaitOne(0), "offline speech completes asynchronously");
                Check(!completedCancelled, "offline speech not cancelled");
            }
            bool started2 = service.Speak("Another short sentence.", out error);
            Check(started2, "offline speech restart");
            if (started2)
            {
                service.Stop();
                Application.DoEvents();
            }
            bool badSpeak = service.Speak("", out error);
            Check(!badSpeak && error.Length > 0, "empty speech rejected with message");
            service.Dispose();
        }
    }
}
