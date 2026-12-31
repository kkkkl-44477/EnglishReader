using System;
using System.Collections.Generic;
using System.Drawing;

namespace EnglishReader
{
    public sealed class AppConfig
    {
        public string Hotkey { get; set; }
        public bool AutoStart { get; set; }
        public bool AutoSpeak { get; set; }
        public int Rate { get; set; }
        public int Volume { get; set; }
        public string VoiceName { get; set; }
        public int PopupSeconds { get; set; }

        public AppConfig()
        {
            Hotkey = "Ctrl+Alt+D";
            AutoStart = true;
            AutoSpeak = true;
            Rate = 0;
            Volume = 100;
            VoiceName = "";
            PopupSeconds = 4;
        }

        public AppConfig Clone()
        {
            AppConfig c = new AppConfig();
            c.Hotkey = Hotkey;
            c.AutoStart = AutoStart;
            c.AutoSpeak = AutoSpeak;
            c.Rate = Rate;
            c.Volume = Volume;
            c.VoiceName = VoiceName;
            c.PopupSeconds = PopupSeconds;
            return c;
        }

        public void Sanitize()
        {
            if (string.IsNullOrWhiteSpace(Hotkey)) Hotkey = "Ctrl+Alt+D";
            Hotkey = Hotkey.Trim();
            if (Rate < -10) Rate = -10;
            if (Rate > 10) Rate = 10;
            if (Volume < 0) Volume = 0;
            if (Volume > 100) Volume = 100;
            if (VoiceName == null) VoiceName = "";
            if (PopupSeconds < 2) PopupSeconds = 4;
            if (PopupSeconds > 12) PopupSeconds = 12;
        }
    }

    public sealed class WordInfo
    {
        public string Word { get; set; }
        public string UsPhone { get; set; }
        public string UkPhone { get; set; }
        public string Definition { get; set; }
        public string Source { get; set; }

        public WordInfo()
        {
            Word = "";
            UsPhone = "";
            UkPhone = "";
            Definition = "";
            Source = "";
        }
    }

    public sealed class WordCacheEntry
    {
        public WordInfo Info { get; set; }
        public DateTime FetchedAtUtc { get; set; }
    }

    public sealed class TranslationCacheEntry
    {
        public string Translation { get; set; }
        public DateTime FetchedAtUtc { get; set; }
    }

    public sealed class CacheData
    {
        public Dictionary<string, WordCacheEntry> Words { get; set; }
        public Dictionary<string, TranslationCacheEntry> Translations { get; set; }

        public CacheData()
        {
            Words = new Dictionary<string, WordCacheEntry>(StringComparer.OrdinalIgnoreCase);
            Translations = new Dictionary<string, TranslationCacheEntry>(StringComparer.Ordinal);
        }
    }

    public sealed class VoiceOption
    {
        public string Name { get; set; }
        public string Culture { get; set; }
        public string Gender { get; set; }
        public string Display { get; set; }

        public override string ToString()
        {
            return Display;
        }
    }

    public sealed class WordLookupResult
    {
        public bool Success { get; set; }
        public WordInfo Info { get; set; }
        public string Error { get; set; }
    }

    public sealed class TranslationOutcome
    {
        public bool Success { get; set; }
        public bool Partial { get; set; }
        public string Translation { get; set; }
        public string Error { get; set; }

        public TranslationOutcome()
        {
            Translation = "";
            Error = "";
        }
    }

    public sealed class SpeechDoneEventArgs : EventArgs
    {
        public bool Cancelled { get; private set; }

        public SpeechDoneEventArgs(bool cancelled)
        {
            Cancelled = cancelled;
        }
    }

    public enum SelectionKind
    {
        Invalid,
        Word,
        Sentence
    }

    public enum CaptureFailure
    {
        None,
        NoText,
        ClipboardBusy,
        Skipped,
        Error
    }

    public sealed class SelectionInfo
    {
        public SelectionKind Kind { get; set; }
        public string Display { get; set; }
        public string Word { get; set; }

        public SelectionInfo()
        {
            Display = "";
            Word = "";
        }
    }

    public sealed class CaptureOutcome
    {
        public bool Success { get; set; }
        public string Text { get; set; }
        public CaptureFailure Failure { get; set; }
        public string Message { get; set; }

        public CaptureOutcome()
        {
            Text = "";
            Message = "";
        }
    }

    public sealed class CaptureOptions
    {
        public string DataDirectory { get; set; }
        public bool AutoStartArgument { get; set; }
    }
}
