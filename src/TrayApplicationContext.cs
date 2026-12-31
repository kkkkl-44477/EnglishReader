using System;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace EnglishReader
{
    internal sealed class TrayApplicationContext : ApplicationContext
    {
        private const int AutoWordDebounceMs = 88;
        private static readonly TimeSpan TranslationTtl = TimeSpan.FromDays(7);

        private readonly string _dataDir;
        private readonly string _exePath;
        private readonly ConfigStore _configStore;
        private readonly CacheStore _cacheStore;
        private readonly SpeechService _speech;
        private SpeechService _previewSpeech;
        private readonly YoudaoDictionaryClient _dictionary;
        private readonly MyMemoryTranslationClient _translator;
        private readonly SynchronizationContext _ui;
        private readonly Icon _trayIconImage;
        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _menu;
        private readonly ToolStripMenuItem _autoSpeakMenuItem;
        private readonly ToolStripMenuItem _autoStartMenuItem;
        private readonly ToolStripMenuItem _hotkeyInfoMenuItem;
        private readonly MessageWindow _messageWindow;
        private readonly LowLevelMouseHook _mouseHook;
        private readonly LowLevelKeyboardHook _keyboardHook;
        private readonly ReaderPopup _popup;
        private readonly System.Windows.Forms.Timer _debounceTimer;

        private AppConfig _config;
        private HotkeySpec _registeredSpec;
        private bool _hotkeyRegistered;
        private SettingsForm _settingsForm;
        private Point _pendingMousePoint;
        private bool _capturing;
        private bool _speaking;
        private string _currentSpeechText = "";
        private int _requestId;
        private volatile bool _disposed;
        private bool _cleaned;
        private bool _exiting;

        public TrayApplicationContext(string dataDir, string exePath)
        {
            _dataDir = dataDir;
            _exePath = exePath;
            _ui = SynchronizationContext.Current;
            if (_ui == null)
            {
                _ui = new WindowsFormsSynchronizationContext();
                SynchronizationContext.SetSynchronizationContext(_ui);
            }
            _dictionary = new YoudaoDictionaryClient();
            _translator = new MyMemoryTranslationClient();

            _configStore = new ConfigStore(_dataDir);
            _config = _configStore.Load();
            _config.Sanitize();
            HotkeySpec initialSpec;
            string parseError;
            if (!HotkeyParser.TryParse(_config.Hotkey, out initialSpec, out parseError))
            {
                Logger.Warn("Stored hotkey was invalid; resetting to default. " + parseError);
                _config.Hotkey = "Ctrl+Alt+D";
                HotkeyParser.TryParse(_config.Hotkey, out initialSpec, out parseError);
            }
            _registeredSpec = initialSpec;
            _cacheStore = new CacheStore(_dataDir);

            try
            {
                bool enabled = AutostartManager.IsEnabled(_exePath);
                if (enabled != _config.AutoStart) AutostartManager.Apply(_config.AutoStart, _exePath);
            }
            catch (Exception ex)
            {
                Logger.Warn("Autostart synchronization skipped: " + ex.Message);
            }

            _speech = new SpeechService();
            _speech.Completed += Speech_Completed;
            try { _speech.Apply(_config); }
            catch (Exception ex) { Logger.Warn("Voice configuration could not be applied: " + ex.Message); }

            _trayIconImage = TrayIconFactory.Create();
            _menu = new ContextMenuStrip();
            _menu.Font = Theme.UiFont(9.2f, FontStyle.Regular);
            _menu.ShowImageMargin = false;
            _menu.ShowCheckMargin = true;

            ToolStripMenuItem settingsItem = new ToolStripMenuItem("打开设置…");
            settingsItem.Font = Theme.UiFont(9.2f, FontStyle.Bold);
            settingsItem.Click += delegate { ShowSettings(); };
            _menu.Items.Add(settingsItem);

            _autoSpeakMenuItem = new ToolStripMenuItem("选中后自动朗读");
            _autoSpeakMenuItem.Checked = _config.AutoSpeak;
            _autoSpeakMenuItem.Click += delegate { ToggleAutoSpeak(); };
            _menu.Items.Add(_autoSpeakMenuItem);

            _autoStartMenuItem = new ToolStripMenuItem("开机自动启动");
            _autoStartMenuItem.Checked = _config.AutoStart;
            _autoStartMenuItem.Click += delegate { ToggleAutoStart(); };
            _menu.Items.Add(_autoStartMenuItem);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem clipboardItem = new ToolStripMenuItem("朗读剪贴板中的英文");
            clipboardItem.Click += delegate { ReadFromClipboard(); };
            _menu.Items.Add(clipboardItem);

            ToolStripMenuItem previewItem = new ToolStripMenuItem("试听当前发音");
            previewItem.Click += delegate { PreviewSavedVoice(); };
            _menu.Items.Add(previewItem);

            ToolStripMenuItem clearCacheItem = new ToolStripMenuItem("清空查询缓存");
            clearCacheItem.Click += delegate { ClearQueryCache(); };
            _menu.Items.Add(clearCacheItem);

            _menu.Items.Add(new ToolStripSeparator());

            _hotkeyInfoMenuItem = new ToolStripMenuItem();
            _hotkeyInfoMenuItem.Enabled = false;
            _menu.Items.Add(_hotkeyInfoMenuItem);

            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出 EnglishReader");
            exitItem.Click += delegate { ExitApplication(); };
            _menu.Items.Add(exitItem);

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _trayIconImage;
            _trayIcon.Text = "EnglishReader · 英语划词朗读";
            _trayIcon.ContextMenuStrip = _menu;
            _trayIcon.Visible = true;
            _trayIcon.MouseDoubleClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowSettings();
            };
            _trayIcon.BalloonTipClicked += delegate { ShowSettings(); };

            _popup = new ReaderPopup();
            _popup.PlayRequested += Popup_PlayRequested;

            _debounceTimer = new System.Windows.Forms.Timer();
            _debounceTimer.Interval = AutoWordDebounceMs;
            _debounceTimer.Tick += DebounceTimer_Tick;

            _messageWindow = new MessageWindow();
            _messageWindow.HotkeyPressed += delegate { OnHotkeyPressed(); };

            _mouseHook = new LowLevelMouseHook();
            _mouseHook.AutoCandidate += OnAutoCandidate;

            _keyboardHook = new LowLevelKeyboardHook();
            _keyboardHook.EscapePressed += OnEscapePressed;

            bool registered = TryRegisterHotkey(_registeredSpec, out parseError);
            if (!registered)
            {
                Logger.Warn("Initial hotkey registration failed: " + parseError);
                UpdateTrayMenuState();
                ShowBalloon("快捷键暂未生效", parseError + "\n可在托盘右键菜单的“打开设置”里更换。", ToolTipIcon.Warning);
            }
            else
            {
                UpdateTrayMenuState();
                Logger.Info("EnglishReader started. dataDir=" + _dataDir + ", hotkey=" + _registeredSpec.Canonical + ", autoSpeak=" + _config.AutoSpeak);
            }
        }

        private void UpdateTrayMenuState()
        {
            if (_autoSpeakMenuItem != null) _autoSpeakMenuItem.Checked = _config.AutoSpeak;
            if (_autoStartMenuItem != null) _autoStartMenuItem.Checked = _config.AutoStart;
            if (_hotkeyInfoMenuItem != null)
            {
                if (_hotkeyRegistered) _hotkeyInfoMenuItem.Text = "朗读快捷键：" + _registeredSpec.Canonical;
                else _hotkeyInfoMenuItem.Text = "警告：快捷键 " + _registeredSpec.Canonical + " 未生效";
            }
        }

        private bool TryRegisterHotkey(HotkeySpec spec, out string error)
        {
            error = null;
            if (_hotkeyRegistered) return true;
            bool ok = NativeMethods.RegisterHotKey(_messageWindow.Handle, MessageWindow.HotkeyId, spec.Modifiers | HotkeyParser.MOD_NOREPEAT, spec.VirtualKey);
            if (ok)
            {
                _hotkeyRegistered = true;
                return true;
            }
            int code = Marshal.GetLastWin32Error();
            error = "快捷键 " + spec.Canonical + " 注册失败，可能已被其他程序占用，请在设置中更换一个组合键。";
            Logger.Warn("RegisterHotKey failed. code=" + code + ", hotkey=" + spec.Canonical);
            return false;
        }

        private void UnregisterCurrentHotkey()
        {
            if (!_hotkeyRegistered) return;
            try
            {
                if (!NativeMethods.UnregisterHotKey(_messageWindow.Handle, MessageWindow.HotkeyId))
                    Logger.Warn("UnregisterHotKey returned false. code=" + Marshal.GetLastWin32Error());
            }
            catch (Exception ex) { Logger.Warn("UnregisterHotKey failed: " + ex.Message); }
            _hotkeyRegistered = false;
        }

        private void OnHotkeyPressed()
        {
            if (_disposed || _exiting) return;
            TriggerCapture(Cursor.Position, false);
        }

        private void OnAutoCandidate(Point point)
        {
            if (_disposed || _exiting || !_config.AutoSpeak) return;
            if (ScreenshotToolGuard.IsScreenshotActive())
            {
                Logger.Info("Auto capture ignored: screenshot tool active");
                return;
            }
            if (_popup.Visible && _popup.Bounds.Contains(point)) return;
            if (_settingsForm != null && !_settingsForm.IsDisposed && _settingsForm.Bounds.Contains(point)) return;
            _pendingMousePoint = point;
            _debounceTimer.Stop();
            _debounceTimer.Start();
        }

        private void DebounceTimer_Tick(object sender, EventArgs e)
        {
            _debounceTimer.Stop();
            if (_disposed || _exiting || !_config.AutoSpeak) return;
            if (ScreenshotToolGuard.IsScreenshotActive())
            {
                Logger.Info("Auto capture skipped after debounce: screenshot tool active");
                return;
            }
            TriggerCapture(_pendingMousePoint, true);
        }

        private void TriggerCapture(Point anchor, bool automatic)
        {
            if (_disposed || _exiting) return;
            if (automatic && !_config.AutoSpeak) return;
            if (automatic && ScreenshotToolGuard.IsScreenshotActive())
            {
                Logger.Info("Selection capture skipped: screenshot tool active");
                return;
            }
            if (_capturing) return;
            _capturing = true;
            Logger.Info("Selection capture started. automatic=" + automatic);
            CaptureService.CaptureAsync(automatic, delegate(CaptureOutcome outcome)
            {
                PostUi(delegate
                {
                    _capturing = false;
                    if (_disposed || _exiting) return;
                    OnCaptureCompleted(outcome, anchor, automatic);
                });
            });
        }

        private void OnCaptureCompleted(CaptureOutcome outcome, Point anchor, bool automatic)
        {
            if (automatic && !_config.AutoSpeak) return;
            if (!outcome.Success)
            {
                Logger.Info("Selection capture had no usable text. failure=" + outcome.Failure + ", automatic=" + automatic);
                if (automatic) return;
                if (outcome.Failure == CaptureFailure.NoText)
                {
                    ShowErrorNotice("没有读到选中的英文", "请先在任意程序中选中英文单词或句子，再按 " + _registeredSpec.Canonical + "。", anchor);
                }
                else
                {
                    string message = string.IsNullOrEmpty(outcome.Message) ? "读取选区时出现问题，请稍后重试。" : outcome.Message;
                    ShowErrorNotice("暂时无法读取选区", message, anchor);
                }
                return;
            }
            ProcessText(outcome.Text, anchor, automatic);
        }

        private void ReadFromClipboard()
        {
            if (_disposed || _exiting) return;
            string text = null;
            try
            {
                if (Clipboard.ContainsText(TextDataFormat.UnicodeText)) text = Clipboard.GetText(TextDataFormat.UnicodeText);
            }
            catch (ExternalException ex)
            {
                Logger.Warn("Clipboard read failed: " + ex.Message);
                ShowErrorNotice("剪贴板暂时不可用", "剪贴板正被其他程序占用，请稍后再试。", Cursor.Position);
                return;
            }
            if (string.IsNullOrWhiteSpace(text))
            {
                ShowErrorNotice("剪贴板里没有文字", "先从别处复制一段英文，再使用这个菜单项。", Cursor.Position);
                return;
            }
            ProcessText(text, Cursor.Position, false);
        }

        private void ProcessText(string raw, Point anchor, bool automatic)
        {
            SelectionInfo selection = TextRules.ClassifySelection(raw);
            if (selection.Kind == SelectionKind.Invalid)
            {
                Logger.Info("Captured selection was not eligible English text. automatic=" + automatic);
                if (automatic)
                {
                    if (!string.IsNullOrWhiteSpace(raw))
                    {
                        // A quiet hint for a real selection in Chinese or another unsupported language.
                        ShowNotice("仅支持英文朗读", "当前选中的内容不含可朗读的英文。中文等其他语言不会朗读。", anchor, 2200);
                    }
                }
                else
                    ShowErrorNotice("这段内容不在朗读范围内", "目前支持英文单词、短语或句子，并且需要包含英文字母。", anchor);
                return;
            }
            if (automatic)
            {
                // Automatic mouse capture handles a single word or a normal-length sentence.
                if (selection.Kind == SelectionKind.Word)
                {
                    ReadWord(selection, anchor, true);
                    return;
                }
                if (selection.Kind == SelectionKind.Sentence)
                {
                    if (TextRules.CanAutoRead(selection))
                    {
                        ReadSentence(selection, anchor);
                    }
                    else
                    {
                        // Do not start a long TTS/translation job by accident; the selection is kept.
                        Logger.Info("Automatic sentence selection skipped; too long. length=" + selection.Display.Length);
                        ShowNotice("选中内容较长", "已保留选区。按 " + _registeredSpec.Canonical + " 可朗读并翻译全文。", anchor, 2600);
                    }
                    return;
                }
                return;
            }
            // Manual hotkey or the clipboard item: no word or character limit.
            // The full selected text is sent to speech and to translation.
            if (selection.Kind == SelectionKind.Word) ReadWord(selection, anchor, false);
            else ReadSentence(selection, anchor);
        }

        private void StopSpeechOnly()
        {
            try { _speech.Stop(); } catch (Exception ex) { Logger.Warn("Stopping speech failed: " + ex.Message); }
            _speaking = false;
            _popup.SetPlaying(false);
        }

        private int NextRequestId()
        {
            unchecked { _requestId++; }
            return _requestId;
        }

        private void ShowErrorNotice(string title, string body, Point anchor)
        {
            ShowNotice(title, body, anchor, 3000);
        }

        private void ShowNotice(string title, string body, Point anchor, int minimumHoldMs)
        {
            if (_disposed || _exiting) return;
            NextRequestId();
            StopSpeechOnly();
            int hold = Math.Max(minimumHoldMs, PopupMs());
            _popup.ShowNotice(title, body, true, hold, true);
            _popup.PlaceNear(anchor);
        }

        private int PopupMs()
        {
            int seconds = Math.Max(2, Math.Min(12, _config.PopupSeconds));
            return seconds * 1000;
        }

        private void ReadWord(SelectionInfo selection, Point anchor, bool automatic)
        {
            StopSpeechOnly();
            int id = NextRequestId();
            string word = selection.Display;
            string key = TextRules.WordCacheKey(word);
            _currentSpeechText = word;
            WordCacheEntry cached = _cacheStore.GetWord(key);
            Logger.Info("Reading word. automatic=" + automatic + ", cached=" + (cached != null && cached.Info != null) + ", length=" + word.Length);
            if (cached != null && cached.Info != null)
            {
                WordInfo cachedInfo = new WordInfo();
                cachedInfo.Word = word;
                cachedInfo.UsPhone = cached.Info.UsPhone;
                cachedInfo.UkPhone = cached.Info.UkPhone;
                cachedInfo.Definition = cached.Info.Definition;
                cachedInfo.Source = "youdao";
                _popup.ShowWord(cachedInfo, PopupMs(), true);
                _popup.PlaceNear(anchor);
                StartSpeakingCurrent();
                return;
            }

            WordInfo pending = new WordInfo();
            pending.Word = word;
            pending.Definition = "正在查询音标和释义…";
            pending.Source = "loading";
            _popup.ShowWord(pending, PopupMs(), true);
            _popup.PlaceNear(anchor);
            StartSpeakingCurrent();

            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                WordLookupResult result;
                try { result = _dictionary.Lookup(word); }
                catch (Exception ex)
                {
                    Logger.Warn("Dictionary lookup worker failed: " + ex.Message);
                    result = new WordLookupResult();
                    result.Success = false;
                    result.Error = "词典暂时不可用";
                }
                if (result != null && result.Success && result.Info != null)
                {
                    try { _cacheStore.PutWord(key, result.Info); }
                    catch (Exception ex) { Logger.Warn("Word cache write failed: " + ex.Message); }
                }
                PostUi(delegate { OnWordLookupCompleted(id, word, result); });
            });
        }

        private void OnWordLookupCompleted(int id, string displayWord, WordLookupResult result)
        {
            if (_disposed || id != _requestId) return;
            WordInfo info;
            if (result != null && result.Success && result.Info != null)
            {
                info = new WordInfo();
                info.Word = displayWord;
                info.UsPhone = result.Info.UsPhone;
                info.UkPhone = result.Info.UkPhone;
                info.Definition = result.Info.Definition;
                info.Source = "youdao";
                Logger.Info("Dictionary lookup succeeded.");
            }
            else
            {
                info = new WordInfo();
                info.Word = displayWord;
                info.Definition = "暂未查到简明释义，仍可离线朗读。";
                info.Source = "error";
                Logger.Info("Dictionary lookup unavailable.");
            }
            _popup.UpdateWord(info);
        }

        private void ReadSentence(SelectionInfo selection, Point anchor)
        {
            StopSpeechOnly();
            int id = NextRequestId();
            string sentence = selection.Display;
            _currentSpeechText = sentence;
            string cacheKey = TextRules.TranslationCacheKey(sentence);
            TranslationCacheEntry cached = _cacheStore.GetTranslation(cacheKey);
            bool cacheUsable = cached != null && !string.IsNullOrWhiteSpace(cached.Translation) &&
                               (DateTime.UtcNow - cached.FetchedAtUtc) <= TranslationTtl && (DateTime.UtcNow - cached.FetchedAtUtc) >= TimeSpan.Zero;
            Logger.Info("Reading sentence. length=" + sentence.Length + ", translationCached=" + cacheUsable);
            if (cacheUsable)
            {
                _popup.ShowSentence(sentence, cached.Translation, "", false, PopupMs(), true);
                _popup.PlaceNear(anchor);
                StartSpeakingCurrent();
                return;
            }

            _popup.ShowSentence(sentence, "", "正在获取中文译文…", false, PopupMs(), true);
            _popup.PlaceNear(anchor);
            StartSpeakingCurrent();

            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                TranslationOutcome outcome;
                try
                {
                    outcome = _translator.Translate(sentence, delegate { return !_disposed && Volatile.Read(ref _requestId) == id; });
                }
                catch (Exception ex)
                {
                    Logger.Warn("Translation worker failed: " + ex.Message);
                    outcome = new TranslationOutcome();
                    outcome.Success = false;
                    outcome.Partial = false;
                    outcome.Error = "翻译暂时不可用";
                }
                if (outcome != null && outcome.Success && !string.IsNullOrWhiteSpace(outcome.Translation))
                {
                    try { _cacheStore.PutTranslation(cacheKey, outcome.Translation); }
                    catch (Exception ex) { Logger.Warn("Translation cache write failed: " + ex.Message); }
                }
                PostUi(delegate { OnTranslationCompleted(id, outcome); });
            });
        }

        private void OnTranslationCompleted(int id, TranslationOutcome outcome)
        {
            if (_disposed || id != _requestId) return;
            string translation = outcome == null ? "" : (outcome.Translation ?? "");
            string note;
            bool warning;
            if (outcome != null && outcome.Success && !string.IsNullOrWhiteSpace(translation))
            {
                note = "";
                warning = false;
                Logger.Info("Translation succeeded. length=" + translation.Length);
            }
            else if (outcome != null && outcome.Partial && !string.IsNullOrWhiteSpace(translation))
            {
                note = "部分内容未能翻译，已显示其余译文。";
                warning = true;
                Logger.Info("Translation partially succeeded. length=" + translation.Length);
            }
            else
            {
                note = "翻译暂时不可用，仍可离线朗读英文。";
                warning = true;
                translation = "";
                Logger.Info("Translation unavailable. reason=" + (outcome == null ? "null" : (outcome.Error ?? "")));
            }
            _popup.UpdateSentence(_currentSpeechText, translation, note, warning);
        }

        private void StartSpeakingCurrent()
        {
            if (string.IsNullOrWhiteSpace(_currentSpeechText))
            {
                StopSpeechOnly();
                return;
            }
            string error;
            bool ok;
            try { ok = _speech.Speak(_currentSpeechText, out error); }
            catch (Exception ex)
            {
                ok = false;
                error = "离线语音暂时无法播放，请检查系统的语音组件。";
                Logger.Error("Speech start exception: " + ex.Message);
            }
            if (!ok)
            {
                Logger.Warn("Speech start failed.");
                _speaking = false;
                _popup.SetPlaying(false);
                ShowErrorNotice("离线语音暂时不可用", string.IsNullOrEmpty(error) ? "请检查 Windows 的英文语音包和音频输出设备。" : error, Cursor.Position);
                return;
            }
            _speaking = true;
            _popup.SetPlaying(true);
        }

        private void Popup_PlayRequested(object sender, EventArgs e)
        {
            if (_disposed || _exiting) return;
            if (_speaking)
            {
                StopSpeechOnly();
                Logger.Info("Speech stopped by popup button.");
                return;
            }
            StartSpeakingCurrent();
        }

        private void Speech_Completed(object sender, SpeechDoneEventArgs e)
        {
            if (_disposed || _exiting) return;
            _speaking = false;
            _popup.SetPlaying(false);
            Logger.Info("Speech finished. cancelled=" + (e != null && e.Cancelled));
        }

        private void OnEscapePressed()
        {
            if (_disposed || _exiting) return;
            bool hadPopup = _popup.Visible;
            bool wasSpeaking = _speaking;
            if (!wasSpeaking && !hadPopup) return;
            NextRequestId();
            if (wasSpeaking || _speaking) StopSpeechOnly();
            if (hadPopup) _popup.Dismiss();
            if (wasSpeaking || hadPopup) Logger.Info("Escape dismissed active reading.");
        }

        private void ToggleAutoSpeak()
        {
            if (_disposed || _exiting) return;
            bool next = !_config.AutoSpeak;
            AppConfig proposed = _config.Clone();
            proposed.AutoSpeak = next;
            try
            {
                _configStore.Save(proposed);
                _config = proposed;
                UpdateTrayMenuState();
                if (!next) _debounceTimer.Stop();
                Logger.Info("AutoSpeak toggled to " + next);
            }
            catch (Exception ex)
            {
                Logger.Warn("Saving AutoSpeak preference failed: " + ex.Message);
                ShowBalloon("无法保存这项设置", "自动朗读的开关未能保存：" + ex.Message, ToolTipIcon.Warning);
            }
        }

        private void ToggleAutoStart()
        {
            if (_disposed || _exiting) return;
            AppConfig proposed = _config.Clone();
            proposed.AutoStart = !_config.AutoStart;
            string error = ApplySettings(proposed);
            if (error != null)
            {
                Logger.Warn("Toggling autostart from tray failed: " + error);
                ShowBalloon("无法切换开机自启", error, ToolTipIcon.Warning);
            }
        }

        private void ClearQueryCache()
        {
            if (_disposed || _exiting) return;
            try
            {
                int removed = _cacheStore.Clear();
                Logger.Info("Query cache cleared from tray. entries=" + removed);
                ShowBalloon("查询缓存已清空", removed > 0 ? "已删除 " + removed + " 条本机缓存记录。" : "当前没有需要清理的缓存记录。", ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                Logger.Warn("Clearing query cache failed: " + ex.Message);
                ShowBalloon("无法清空缓存", "清理查询缓存时遇到问题：" + ex.Message, ToolTipIcon.Warning);
            }
        }

        private void PreviewSavedVoice()
        {
            string error = PreviewVoice(_config.Clone());
            if (error != null) ShowBalloon("试听暂时无法播放", error, ToolTipIcon.Warning);
        }

        private string PreviewVoice(AppConfig proposed)
        {
            if (_disposed || _exiting) return "程序正在退出，无法试听。";
            if (proposed == null) return "没有可用的语音设置。";
            StopPreviewSpeech();
            // A preview takes over the audio output cleanly from any active reading.
            NextRequestId();
            if (_speaking) StopSpeechOnly();
            try { _popup.Dismiss(); } catch { }
            SpeechService preview = null;
            try
            {
                AppConfig selected = proposed.Clone();
                selected.Sanitize();
                preview = new SpeechService();
                preview.Completed += Preview_Completed;
                preview.Apply(selected);
                string error;
                if (!preview.Speak("Hello! This is a preview of your English reading voice.", out error))
                {
                    preview.Completed -= Preview_Completed;
                    preview.Dispose();
                    return string.IsNullOrEmpty(error) ? "请检查系统的英文语音和音频输出设备。" : error;
                }
                _previewSpeech = preview;
                Logger.Info("Voice preview started. rate=" + selected.Rate + ", volume=" + selected.Volume);
                return null;
            }
            catch (Exception ex)
            {
                if (preview != null)
                {
                    try { preview.Completed -= Preview_Completed; } catch { }
                    try { preview.Dispose(); } catch { }
                }
                Logger.Warn("Voice preview failed: " + ex.Message);
                return "试听时遇到问题：" + ex.Message;
            }
        }

        private void StopPreviewSpeech()
        {
            SpeechService preview = _previewSpeech;
            _previewSpeech = null;
            if (preview == null) return;
            try { preview.Completed -= Preview_Completed; } catch { }
            try { preview.Stop(); } catch { }
            try { preview.Dispose(); } catch { }
        }

        private void Preview_Completed(object sender, SpeechDoneEventArgs e)
        {
            SpeechService preview = sender as SpeechService;
            if (preview == null) return;
            if (ReferenceEquals(_previewSpeech, preview)) _previewSpeech = null;
            try { preview.Completed -= Preview_Completed; } catch { }
            try { preview.Dispose(); } catch { }
            Logger.Info("Voice preview finished.");
        }

        private string SettingsCaptureGate(bool recording)
        {
            if (_disposed || _exiting) return "程序正在退出，无法修改快捷键。";
            if (recording)
            {
                if (!_hotkeyRegistered) return null;
                try
                {
                    if (!NativeMethods.UnregisterHotKey(_messageWindow.Handle, MessageWindow.HotkeyId))
                    {
                        int code = Marshal.GetLastWin32Error();
                        Logger.Warn("Could not pause hotkey for recording. code=" + code);
                        return "无法暂停当前快捷键，请关闭设置后重试。";
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn("Could not pause hotkey for recording: " + ex.Message);
                    return "无法暂停当前快捷键，请关闭设置后重试。";
                }
                _hotkeyRegistered = false;
                UpdateTrayMenuState();
                return null;
            }
            if (_hotkeyRegistered) return null;
            string error;
            if (!TryRegisterHotkey(_registeredSpec, out error))
            {
                UpdateTrayMenuState();
                return error;
            }
            UpdateTrayMenuState();
            return null;
        }

        private string ApplySettings(AppConfig proposed)
        {
            if (_disposed || _exiting) return "程序正在退出，无法保存设置。";
            StopPreviewSpeech();
            HotkeySpec newSpec;
            string parseError;
            if (!HotkeyParser.TryParse(proposed.Hotkey, out newSpec, out parseError)) return parseError;
            AppConfig candidate = proposed.Clone();
            candidate.Hotkey = newSpec.Canonical;
            candidate.Sanitize();

            bool oldAutoStart = _config.AutoStart;
            HotkeySpec oldSpec = _registeredSpec;
            bool oldHotkeyRegistered = _hotkeyRegistered;

            try
            {
                AutostartManager.Apply(candidate.AutoStart, _exePath);
            }
            catch (Exception ex)
            {
                Logger.Warn("Saving autostart setting failed: " + ex.Message);
                return "无法更新开机自启设置：" + ex.Message;
            }

            if (_hotkeyRegistered)
            {
                try
                {
                    if (!NativeMethods.UnregisterHotKey(_messageWindow.Handle, MessageWindow.HotkeyId))
                        Logger.Warn("UnregisterHotKey before change returned false. code=" + Marshal.GetLastWin32Error());
                }
                catch (Exception ex) { Logger.Warn("UnregisterHotKey before change failed: " + ex.Message); }
                _hotkeyRegistered = false;
            }

            string registerError = null;
            bool newRegistered = TryRegisterHotkey(newSpec, out registerError);
            if (!newRegistered)
            {
                try { AutostartManager.Apply(oldAutoStart, _exePath); }
                catch (Exception ex) { Logger.Warn("Autostart rollback failed: " + ex.Message); }
                _registeredSpec = oldSpec;
                _hotkeyRegistered = false;
                if (oldHotkeyRegistered)
                {
                    string restoreError;
                    if (!TryRegisterHotkey(oldSpec, out restoreError))
                    {
                        Logger.Warn("Old hotkey could not be restored: " + restoreError);
                        UpdateTrayMenuState();
                        return registerError + " 原快捷键也未能恢复，请重新打开设置再试。";
                    }
                }
                UpdateTrayMenuState();
                return registerError;
            }
            _registeredSpec = newSpec;

            try
            {
                _configStore.Save(candidate);
            }
            catch (Exception ex)
            {
                Logger.Warn("Saving settings failed, rolling back runtime state: " + ex.Message);
                UnregisterCurrentHotkey();
                _registeredSpec = oldSpec;
                if (oldHotkeyRegistered)
                {
                    string restoreError;
                    if (!TryRegisterHotkey(oldSpec, out restoreError)) Logger.Warn("Old hotkey restore after save failure failed: " + restoreError);
                }
                try { AutostartManager.Apply(oldAutoStart, _exePath); }
                catch (Exception rollbackEx) { Logger.Warn("Autostart rollback after save failure failed: " + rollbackEx.Message); }
                UpdateTrayMenuState();
                return "无法保存设置到 D 盘：" + ex.Message;
            }

            _config = candidate;
            try { _speech.Apply(_config); }
            catch (Exception ex) { Logger.Warn("Applying new speech settings failed: " + ex.Message); }
            UpdateTrayMenuState();
            Logger.Info("Settings saved. hotkey=" + _registeredSpec.Canonical + ", autoStart=" + _config.AutoStart + ", autoSpeak=" + _config.AutoSpeak + ", rate=" + _config.Rate + ", volume=" + _config.Volume + ", popupSeconds=" + _config.PopupSeconds);
            return null;
        }

        private void ShowSettings()
        {
            if (_disposed || _exiting) return;
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.Activate();
                return;
            }
            try
            {
                SettingsForm form = new SettingsForm(_config, _speech.GetVoices(), SettingsCaptureGate, ApplySettings, PreviewVoice, _trayIconImage);
                _settingsForm = form;
                try { form.ShowDialog(); }
                finally
                {
                    _settingsForm = null;
                    StopPreviewSpeech();
                    form.Dispose();
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Opening settings failed: " + ex.Message);
                ShowBalloon("无法打开设置", "设置窗口遇到问题：" + ex.Message, ToolTipIcon.Error);
            }
        }

        private void ShowBalloon(string title, string text, ToolTipIcon icon)
        {
            if (_disposed || _trayIcon == null) return;
            try
            {
                _trayIcon.BalloonTipTitle = title;
                _trayIcon.BalloonTipText = text;
                _trayIcon.BalloonTipIcon = icon;
                _trayIcon.ShowBalloonTip(5200);
            }
            catch (Exception ex) { Logger.Warn("Tray balloon failed: " + ex.Message); }
        }

        private void PostUi(Action action)
        {
            if (_disposed || _exiting) return;
            try
            {
                _ui.Post(delegate(object state)
                {
                    if (_disposed || _exiting) return;
                    try { action(); }
                    catch (Exception ex) { Logger.Error("UI callback failed: " + ex); }
                }, null);
            }
            catch (Exception ex)
            {
                Logger.Warn("Could not post UI callback: " + ex.Message);
            }
        }

        public void ExitApplication()
        {
            if (_cleaned) return;
            _exiting = true;
            Logger.Info("EnglishReader exit requested.");
            Cleanup();
            ExitThread();
        }

        private void Cleanup()
        {
            if (_cleaned) return;
            _cleaned = true;
            _disposed = true;
            NextRequestId();
            try { if (_debounceTimer != null) { _debounceTimer.Stop(); _debounceTimer.Dispose(); } } catch { }
            try { if (_mouseHook != null) { _mouseHook.AutoCandidate -= OnAutoCandidate; _mouseHook.Dispose(); } } catch { }
            try { if (_keyboardHook != null) { _keyboardHook.EscapePressed -= OnEscapePressed; _keyboardHook.Dispose(); } } catch { }
            try
            {
                if (_messageWindow != null)
                {
                    UnregisterCurrentHotkey();
                    _messageWindow.Dispose();
                }
            }
            catch { }
            try
            {
                if (_speech != null)
                {
                    _speech.Completed -= Speech_Completed;
                    _speech.Stop();
                    _speech.Dispose();
                }
            }
            catch { }
            try { if (_popup != null) { _popup.DismissNow(); _popup.Dispose(); } } catch { }
            StopPreviewSpeech();
            try
            {
                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                }
            }
            catch { }
            try { if (_menu != null) _menu.Dispose(); } catch { }
            try { if (_trayIconImage != null) _trayIconImage.Dispose(); } catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Cleanup();
            base.Dispose(disposing);
        }
    }
}
