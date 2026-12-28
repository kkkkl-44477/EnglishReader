using System;
using System.Collections.Generic;
using System.Globalization;
using System.Speech.Synthesis;
using System.Threading;

namespace EnglishReader
{
    /// <summary>
    /// Offline Windows SAPI speech. A fresh synthesizer is used for each utterance so a
    /// cancelled utterance can never complete the state of a newer one.
    /// </summary>
    public sealed class SpeechService : IDisposable
    {
        private readonly SynchronizationContext _ui;
        private readonly List<VoiceOption> _voices = new List<VoiceOption>();
        private SpeechSynthesizer _active;
        private string _voiceName;
        private int _rate;
        private int _volume;
        private bool _disposed;

        public event EventHandler<SpeechDoneEventArgs> Completed;

        public SpeechService()
        {
            _ui = SynchronizationContext.Current;
            if (_ui == null) _ui = new SynchronizationContext();
            _rate = 0;
            _volume = 100;
            EnumerateEnglishVoices();
        }

        private void EnumerateEnglishVoices()
        {
            try
            {
                using (SpeechSynthesizer probe = new SpeechSynthesizer())
                {
                    foreach (InstalledVoice installed in probe.GetInstalledVoices())
                    {
                        if (!installed.Enabled) continue;
                        VoiceInfo info = installed.VoiceInfo;
                        if (info == null || info.Culture == null) continue;
                        if (!string.Equals(info.Culture.TwoLetterISOLanguageName, "en", StringComparison.OrdinalIgnoreCase)) continue;
                        VoiceOption option = new VoiceOption();
                        option.Name = info.Name;
                        option.Culture = info.Culture.Name;
                        option.Gender = info.Gender.ToString();
                        string gender = "语音";
                        if (info.Gender == VoiceGender.Female) gender = "女声";
                        else if (info.Gender == VoiceGender.Male) gender = "男声";
                        option.Display = info.Name + "（" + info.Culture.DisplayName + "，" + gender + "）";
                        _voices.Add(option);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("Speech: enumerate voices failed; detail=" + ex.Message);
            }
            _voices.Sort(delegate(VoiceOption a, VoiceOption b)
            {
                int scoreA = VoiceScore(a);
                int scoreB = VoiceScore(b);
                if (scoreA != scoreB) return scoreB.CompareTo(scoreA);
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
        }

        private static int VoiceScore(VoiceOption voice)
        {
            int score = 10;
            if (voice.Culture == "en-US") score += 20;
            else if (voice.Culture == "en-GB") score += 15;
            string name = voice.Name.ToLowerInvariant();
            if (name.Contains("natural") || name.Contains("neural")) score += 50;
            string[] preferred = new string[] { "zira", "aria", "jenny", "sonia", "libby", "hazel", "ryan", "george" };
            for (int i = 0; i < preferred.Length; i++)
            {
                if (name.Contains(preferred[i]))
                {
                    score += 40 - i * 3;
                    break;
                }
            }
            if (voice.Gender == "Female") score += 2;
            return score;
        }

        public List<VoiceOption> GetVoices()
        {
            return new List<VoiceOption>(_voices);
        }

        public string CurrentVoiceName
        {
            get { return _voiceName; }
        }

        public string Rate
        {
            get { return _rate.ToString(CultureInfo.InvariantCulture); }
        }

        private string ResolveVoiceName(string requested)
        {
            if (!string.IsNullOrEmpty(requested))
            {
                for (int i = 0; i < _voices.Count; i++)
                {
                    if (string.Equals(_voices[i].Name, requested, StringComparison.OrdinalIgnoreCase)) return _voices[i].Name;
                }
            }
            return _voices.Count > 0 ? _voices[0].Name : null;
        }

        public void Apply(AppConfig config)
        {
            _voiceName = ResolveVoiceName(config.VoiceName);
            _rate = config.Rate;
            if (_rate < -10) _rate = -10;
            if (_rate > 10) _rate = 10;
            _volume = config.Volume;
            if (_volume < 0) _volume = 0;
            if (_volume > 100) _volume = 100;
        }

        public bool Speak(string text, out string error)
        {
            error = "";
            if (_disposed)
            {
                error = "语音服务已关闭。";
                return false;
            }
            if (string.IsNullOrEmpty(text))
            {
                error = "没有可朗读的文字。";
                return false;
            }
            if (string.IsNullOrEmpty(_voiceName))
            {
                error = "未检测到英文离线语音，请在 Windows 设置中安装英文语音包。";
                return false;
            }
            Stop();
            SpeechSynthesizer synth = null;
            try
            {
                synth = new SpeechSynthesizer();
                synth.SelectVoice(_voiceName);
                synth.Rate = _rate;
                synth.Volume = _volume;
                synth.SetOutputToDefaultAudioDevice();
                synth.SpeakCompleted += OnSynthCompleted;
                _active = synth;
                synth.SpeakAsync(text);
                Logger.Info("Speech: started; chars=" + text.Length.ToString(CultureInfo.InvariantCulture) + "; voice=" + _voiceName + "; rate=" + _rate.ToString(CultureInfo.InvariantCulture));
                return true;
            }
            catch (Exception ex)
            {
                Logger.Warn("Speech: start failed; type=" + ex.GetType().Name + "; detail=" + ex.Message);
                if (synth != null)
                {
                    try { synth.SpeakCompleted -= OnSynthCompleted; } catch { }
                    try { synth.Dispose(); } catch { }
                }
                if (ReferenceEquals(_active, synth)) _active = null;
                error = "离线语音暂时无法播放：" + ex.Message;
                return false;
            }
        }

        private void OnSynthCompleted(object sender, SpeakCompletedEventArgs e)
        {
            SpeechSynthesizer synth = (SpeechSynthesizer)sender;
            bool cancelled = e.Cancelled;
            if (e.Error != null) Logger.Warn("Speech: async error; detail=" + e.Error.Message);
            _ui.Post(delegate(object state)
            {
                if (!ReferenceEquals(_active, synth)) return;
                _active = null;
                try { synth.SpeakCompleted -= OnSynthCompleted; } catch { }
                try { synth.Dispose(); } catch { }
                EventHandler<SpeechDoneEventArgs> handler = Completed;
                if (handler != null) handler(this, new SpeechDoneEventArgs(cancelled));
            }, null);
        }

        public void Stop()
        {
            SpeechSynthesizer old = _active;
            _active = null;
            if (old == null) return;
            try { old.SpeakCompleted -= OnSynthCompleted; } catch { }
            try { old.SpeakAsyncCancelAll(); } catch { }
            try { old.Dispose(); } catch { }
            Logger.Info("Speech: stopped");
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }
    }
}
