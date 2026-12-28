using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace EnglishReader
{
    /// <summary>
    /// Non-activating floating card. Text is painted directly for predictable typography;
    /// only two small buttons are real controls.
    /// </summary>
    internal sealed class ReaderPopup : Form
    {
        private enum PopupMode { Word, Sentence, Notice }

        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int ContentWidthDip = 406;
        private const int PadDip = 18;
        private const int ButtonHeightDip = 36;
        private const int PrimaryWidthDip = 96;
        private const int SecondaryWidthDip = 68;
        private const int SentenceLingerMs = 1400;

        private readonly float _scale;
        private readonly RoundedButton _primaryButton;
        private readonly RoundedButton _secondaryButton;
        private readonly Timer _dismissTimer;
        private readonly Timer _fadeTimer;
        private readonly Font _titleFont;
        private readonly Font _phoneticFont;
        private readonly Font _definitionFont;
        private readonly Font _sentenceFont;
        private readonly Font _translationFont;
        private readonly Font _tagFont;
        private readonly Font _noteFont;
        private readonly Font _footerFont;
        private readonly Font _buttonFont;

        private PopupMode _mode;
        private string _title = "";
        private string _phonetic = "";
        private string _definition = "";
        private string _sentence = "";
        private string _translation = "";
        private string _translationNote = "";
        private string _idleNote = "";
        private bool _isWord;
        private bool _isPlaying;
        private bool _loading;
        private bool _noteWarning;
        private bool _isWarningNotice;
        private int _remainingMs;
        private int _holdMs;
        private bool _hovering;
        private bool _fadeClosing;
        private Region _lastRegion;
        private int _scrollOffset;
        private int _contentHeight;
        private int _maxScroll;
        private Rectangle _viewportRect;

        private Rectangle _tagRect;
        private Rectangle _titleRect;
        private Rectangle _phoneticRect;
        private Rectangle _bodyRect;
        private Rectangle _dividerLineRect;
        private Rectangle _translationRect;
        private Rectangle _noteRect;

        public event EventHandler PlayRequested;

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        public ReaderPopup()
        {
            using (Graphics screen = Graphics.FromHwnd(IntPtr.Zero))
            {
                _scale = Math.Max(1f, screen.DpiX / 96f);
            }
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Surface;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Text = "EnglishReader 朗读卡片";
            Width = Px(ContentWidthDip);
            Height = Px(150);

            _titleFont = Theme.EnglishFont(20f, FontStyle.Bold);
            _phoneticFont = Theme.EnglishFont(10.2f, FontStyle.Regular);
            _definitionFont = Theme.UiFont(10.5f, FontStyle.Regular);
            _sentenceFont = Theme.EnglishFont(12.8f, FontStyle.Regular);
            _translationFont = Theme.UiFont(10.5f, FontStyle.Regular);
            _tagFont = Theme.UiFont(8.8f, FontStyle.Bold);
            _noteFont = Theme.UiFont(9.2f, FontStyle.Regular);
            _footerFont = Theme.UiFont(8.8f, FontStyle.Regular);
            _buttonFont = Theme.UiFont(9.8f, FontStyle.Bold);

            _primaryButton = new RoundedButton(true, Theme.Surface);
            _primaryButton.Font = _buttonFont;
            _primaryButton.Height = Px(ButtonHeightDip);
            _primaryButton.Radius = _primaryButton.Height / 2;
            _primaryButton.Click += PrimaryButton_Click;

            _secondaryButton = new RoundedButton(false, Theme.Surface);
            _secondaryButton.Font = _buttonFont;
            _secondaryButton.Height = Px(ButtonHeightDip);
            _secondaryButton.Radius = _secondaryButton.Height / 2;
            _secondaryButton.Text = "关闭";
            _secondaryButton.Click += SecondaryButton_Click;

            Controls.Add(_primaryButton);
            Controls.Add(_secondaryButton);

            _dismissTimer = new Timer();
            _dismissTimer.Interval = 100;
            _dismissTimer.Tick += DismissTimer_Tick;
            _fadeTimer = new Timer();
            _fadeTimer.Interval = 24;
            _fadeTimer.Tick += FadeTimer_Tick;
            Opacity = 1.0;
        }

        private int Px(float dip)
        {
            return (int)Math.Round(dip * _scale);
        }

        public void ShowWord(WordInfo info, int holdMs, bool autoDismiss)
        {
            _mode = PopupMode.Word;
            _isWord = true;
            _isPlaying = false;
            _isWarningNotice = false;
            _title = info.Word ?? "";
            _phonetic = BuildPhonetic(info);
            _definition = string.IsNullOrWhiteSpace(info.Definition) ? "暂未查到简明释义" : info.Definition.Trim();
            _sentence = "";
            _translation = "";
            _translationNote = "";
            if (info.Source == "youdao") _idleNote = "释义来自有道词典";
            else if (info.Source == "loading") _idleNote = "正在查询音标与释义…";
            else if (info.Source == "error") _idleNote = "词典暂时不可用";
            else _idleNote = "";
            _loading = info.Source == "loading";
            LayoutAndShow(holdMs, autoDismiss);
        }

        public void ShowSentence(string sentence, string translation, string translationNote, bool noteWarning, int holdMs, bool autoDismiss)
        {
            _mode = PopupMode.Sentence;
            _isWord = false;
            _isPlaying = false;
            _isWarningNotice = false;
            _title = "";
            _phonetic = "";
            _definition = "";
            _sentence = sentence ?? "";
            _translation = translation ?? "";
            _translationNote = translationNote ?? "";
            _noteWarning = noteWarning;
            _idleNote = string.IsNullOrEmpty(_translation) ? "" : "译文由 MyMemory 提供";
            _loading = string.IsNullOrEmpty(_translation) && !noteWarning && !string.IsNullOrWhiteSpace(translationNote);
            LayoutAndShow(holdMs, autoDismiss);
        }

        /// <summary>Late dictionary result: refresh content without resetting the dismiss timer.</summary>
        public void UpdateWord(WordInfo info)
        {
            if (_mode != PopupMode.Word) return;
            bool wasLoading = _loading;
            _title = info.Word ?? "";
            _phonetic = BuildPhonetic(info);
            _definition = string.IsNullOrWhiteSpace(info.Definition) ? "暂未查到简明释义" : info.Definition.Trim();
            if (info.Source == "youdao") _idleNote = "释义来自有道词典";
            else if (info.Source == "loading") _idleNote = "正在查询音标与释义…";
            else if (info.Source == "error") _idleNote = "词典暂时不可用";
            else _idleNote = "";
            _loading = info.Source == "loading";
            BuildLayout();
            if (wasLoading && !_loading && !_isPlaying) _remainingMs = _holdMs;
            KeepWithinScreen();
            _primaryButton.Text = _isPlaying ? "■ 停止" : "▶ 朗读";
            Invalidate(true);
        }

        /// <summary>Late translation result: refresh content without resetting the dismiss timer.</summary>
        public void UpdateSentence(string sentence, string translation, string translationNote, bool noteWarning)
        {
            if (_mode != PopupMode.Sentence) return;
            bool wasLoading = _loading;
            _sentence = sentence ?? "";
            _translation = translation ?? "";
            _translationNote = translationNote ?? "";
            _noteWarning = noteWarning;
            _idleNote = string.IsNullOrEmpty(translation) ? "" : "译文由 MyMemory 提供";
            _loading = string.IsNullOrEmpty(_translation) && !noteWarning && !string.IsNullOrWhiteSpace(translationNote);
            _scrollOffset = 0;
            BuildLayout();
            if (wasLoading && !_loading && !_isPlaying) _remainingMs = _holdMs;
            KeepWithinScreen();
            _primaryButton.Text = _isPlaying ? "■ 停止" : "▶ 朗读";
            Invalidate(true);
        }

        public void ShowNotice(string title, string body, bool warn, int holdMs, bool autoDismiss)
        {
            _mode = PopupMode.Notice;
            _isWord = false;
            _isPlaying = false;
            _isWarningNotice = warn;
            _title = title ?? "";
            _phonetic = "";
            _definition = "";
            _sentence = body ?? "";
            _translation = "";
            _translationNote = "";
            _idleNote = "";
            _loading = false;
            LayoutAndShow(holdMs, autoDismiss);
        }

        public void SetPlaying(bool playing)
        {
            if (_mode == PopupMode.Notice) return;
            if (_isPlaying == playing) return;
            _isPlaying = playing;
            _primaryButton.Text = playing ? "■ 停止" : (_isWord ? "▶ 朗读" : "▶ 朗读");
            if (!playing && _mode == PopupMode.Sentence && !_loading)
            {
                // A sentence stays briefly after its voice ends, then fades out.
                _remainingMs = Math.Min(_remainingMs, SentenceLingerMs);
            }
            Invalidate();
        }

        public bool IsPlayingShown { get { return _isPlaying; } }

        private static string CleanPhone(string phone)
        {
            if (string.IsNullOrWhiteSpace(phone)) return "";
            string p = phone.Trim();
            if (p.StartsWith("/", StringComparison.Ordinal) && p.EndsWith("/", StringComparison.Ordinal) && p.Length > 2) return p;
            return "/" + p + "/";
        }

        private static string BuildPhonetic(WordInfo info)
        {
            string us = CleanPhone(info.UsPhone);
            string uk = CleanPhone(info.UkPhone);
            if (us.Length > 0 && uk.Length > 0) return "美 " + us + "    英 " + uk;
            if (us.Length > 0) return "美 " + us;
            if (uk.Length > 0) return "英 " + uk;
            return "";
        }

        private void BuildLayout()
        {
            int width = Px(ContentWidthDip);
            int pad = Px(PadDip);
            int contentWidth = width - pad * 2;
            int y = Px(17);
            TextFormatFlags wrapFlags = TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak;
            _tagRect = Rectangle.Empty;
            _titleRect = Rectangle.Empty;
            _phoneticRect = Rectangle.Empty;
            _bodyRect = Rectangle.Empty;
            _dividerLineRect = Rectangle.Empty;
            _translationRect = Rectangle.Empty;
            _noteRect = Rectangle.Empty;
            _viewportRect = Rectangle.Empty;
            _contentHeight = 0;
            _maxScroll = 0;
            _scrollOffset = 0;
            int buttonY;
            int totalHeight;

            if (_mode == PopupMode.Word)
            {
                Size titleSize = TextRenderer.MeasureText(_title, _titleFont, new Size(contentWidth, int.MaxValue), wrapFlags | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                int titleHeight = titleSize.Height;
                _titleRect = new Rectangle(pad, y, contentWidth, titleHeight);
                y += titleHeight;
                if (_phonetic.Length > 0)
                {
                    y += Px(1);
                    int phHeight = TextRenderer.MeasureText(_phonetic, _phoneticFont, new Size(contentWidth, int.MaxValue), wrapFlags | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis).Height;
                    _phoneticRect = new Rectangle(pad, y, contentWidth, phHeight);
                    y += phHeight;
                }
                y += Px(9);
                int maxDefHeight = Px(108);
                string fittedDef = FitToHeight(_definition, _definitionFont, contentWidth, maxDefHeight, wrapFlags);
                int defHeight = TextRenderer.MeasureText(fittedDef, _definitionFont, new Size(contentWidth, int.MaxValue), wrapFlags).Height;
                _definition = fittedDef;
                _bodyRect = new Rectangle(pad, y, contentWidth, defHeight);
                y += defHeight + Px(15);
                buttonY = y;
                totalHeight = buttonY + Px(ButtonHeightDip) + Px(16);
                _primaryButton.Text = "▶ 朗读";
                _secondaryButton.Visible = true;
            }
            else if (_mode == PopupMode.Sentence)
            {
                Size tagSize = TextRenderer.MeasureText("英文原句", _tagFont, new Size(contentWidth, int.MaxValue), TextFormatFlags.NoPadding);
                int tagHeight = Px(21);
                int tagWidth = tagSize.Width + Px(16);
                _tagRect = new Rectangle(pad, y, tagWidth, tagHeight);
                y += tagHeight + Px(9);
                int viewportTop = y;
                int naturalY = y;
                // No truncation here: long selections keep the complete original and translation.
                int sentenceHeight = string.IsNullOrEmpty(_sentence) ? 0 : TextRenderer.MeasureText(_sentence, _sentenceFont, new Size(contentWidth, int.MaxValue), wrapFlags).Height;
                _bodyRect = new Rectangle(pad, naturalY, contentWidth, sentenceHeight);
                naturalY += sentenceHeight + Px(11);
                _dividerLineRect = new Rectangle(pad, naturalY, contentWidth, 1);
                naturalY += Px(11);
                if (!string.IsNullOrWhiteSpace(_translation))
                {
                    int th = TextRenderer.MeasureText(_translation, _translationFont, new Size(contentWidth, int.MaxValue), wrapFlags).Height;
                    _translationRect = new Rectangle(pad, naturalY, contentWidth, th);
                    naturalY += th;
                }
                if (!string.IsNullOrWhiteSpace(_translationNote))
                {
                    if (_translationRect.Height > 0) naturalY += Px(6);
                    int nh = TextRenderer.MeasureText(_translationNote, _noteFont, new Size(contentWidth, int.MaxValue), wrapFlags).Height;
                    _noteRect = new Rectangle(pad, naturalY, contentWidth, nh);
                    naturalY += nh;
                }
                if (_translationRect.Height == 0 && _noteRect.Height == 0) naturalY += Px(1);
                int contentBottom = naturalY;
                _contentHeight = Math.Max(0, contentBottom - viewportTop);
                int desiredHeight = contentBottom + Px(15) + Px(ButtonHeightDip) + Px(16);
                Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
                int maxHeight = Math.Max(Px(250), area.Height - Px(16));
                if (desiredHeight > maxHeight)
                {
                    // Tall content is shown in a scrollable viewport, with the buttons pinned below it.
                    totalHeight = maxHeight;
                    buttonY = maxHeight - Px(16) - Px(ButtonHeightDip);
                    int viewportBottom = buttonY - Px(12);
                    int viewportHeight = Math.Max(Px(72), viewportBottom - viewportTop);
                    _viewportRect = new Rectangle(pad, viewportTop, contentWidth, viewportHeight);
                    _maxScroll = Math.Max(0, _contentHeight - viewportHeight);
                }
                else
                {
                    totalHeight = desiredHeight;
                    buttonY = contentBottom + Px(15);
                    _viewportRect = new Rectangle(pad, viewportTop, contentWidth, _contentHeight);
                    _maxScroll = 0;
                }
                _primaryButton.Text = "▶ 朗读";
                _secondaryButton.Visible = true;
            }
            else
            {
                using (Font noticeTitleFont = Theme.UiFont(12f, FontStyle.Bold))
                {
                    _title = FitToHeight(_title, noticeTitleFont, contentWidth, Px(56), wrapFlags);
                    int titleHeight = TextRenderer.MeasureText(_title, noticeTitleFont, new Size(contentWidth, Px(56)), wrapFlags).Height;
                    _titleRect = new Rectangle(pad, y, contentWidth, titleHeight);
                }
                y += _titleRect.Height + Px(8);
                _sentence = FitToHeight(_sentence, _definitionFont, contentWidth, Px(112), wrapFlags);
                int bh = TextRenderer.MeasureText(_sentence, _definitionFont, new Size(contentWidth, int.MaxValue), wrapFlags).Height;
                _bodyRect = new Rectangle(pad, y, contentWidth, bh);
                y += bh + Px(16);
                buttonY = y;
                totalHeight = buttonY + Px(ButtonHeightDip) + Px(16);
                _primaryButton.Text = "知道了";
                _secondaryButton.Visible = false;
            }

            int primaryWidth = Px(PrimaryWidthDip);
            int secondaryWidth = Px(SecondaryWidthDip);
            int gap = Px(8);
            ClientSize = new Size(width, totalHeight);
            UpdateWindowRegion();

            int right = width - pad;
            _primaryButton.Bounds = new Rectangle(right - primaryWidth, buttonY, primaryWidth, Px(ButtonHeightDip));
            // Control.Visible reports the effective (parent-inclusive) state. While the popup
            // is hidden for layout this is false, so do not use it to decide whether to set
            // the secondary button's bounds: otherwise it remains at the default (0, 0).
            _secondaryButton.Bounds = new Rectangle(right - primaryWidth - gap - secondaryWidth, buttonY, secondaryWidth, Px(ButtonHeightDip));
        }

        private void LayoutAndShow(int holdMs, bool autoDismiss)
        {
            BuildLayout();
            _fadeTimer.Stop();
            _dismissTimer.Stop();
            Opacity = 1.0;
            _fadeClosing = false;
            _hovering = false;
            _holdMs = Math.Max(0, holdMs);
            _remainingMs = _holdMs;
            if (!Visible) Show();
            Invalidate(true);
            if (autoDismiss && holdMs > 0) _dismissTimer.Start();
        }

        private void KeepWithinScreen()
        {
            if (!Visible) return;
            Rectangle area = Screen.FromRectangle(Bounds).WorkingArea;
            int margin = Px(8);
            int minX = area.Left + margin;
            int maxX = area.Right - margin - Width;
            int minY = area.Top + margin;
            int maxY = area.Bottom - margin - Height;
            if (maxX < minX) { minX = area.Left; maxX = Math.Max(area.Left, area.Right - Width); }
            if (maxY < minY) { minY = area.Top; maxY = Math.Max(area.Top, area.Bottom - Height); }
            int x = Math.Max(minX, Math.Min(maxX, Left));
            int y = Math.Max(minY, Math.Min(maxY, Top));
            if (x != Left || y != Top) Location = new Point(x, y);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (_mode == PopupMode.Sentence && _maxScroll > 0)
            {
                int lines = SystemInformation.MouseWheelScrollLines;
                if (lines <= 0) lines = 4;
                int delta = -(e.Delta * Math.Max(1, lines) * Px(26)) / 120;
                int next = Math.Max(0, Math.Min(_maxScroll, _scrollOffset + delta));
                if (next != _scrollOffset)
                {
                    _scrollOffset = next;
                    Invalidate();
                }
                return;
            }
            base.OnMouseWheel(e);
        }

        private string FitToHeight(string text, Font font, int width, int maxHeight, TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(text)) return "";
            Size natural = TextRenderer.MeasureText(text, font, new Size(width, int.MaxValue), flags);
            if (natural.Height <= maxHeight) return text;
            int low = 0;
            int high = text.Length;
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                int safe = mid;
                if (safe > 0 && safe < text.Length && char.IsHighSurrogate(text[safe - 1])) safe--;
                string candidate = text.Substring(0, safe).TrimEnd() + "…";
                if (TextRenderer.MeasureText(candidate, font, new Size(width, int.MaxValue), flags).Height <= maxHeight) low = mid;
                else high = safe - 1;
            }
            int cut = low;
            if (cut > 0 && cut < text.Length && char.IsHighSurrogate(text[cut - 1])) cut--;
            return text.Substring(0, cut).TrimEnd() + "…";
        }

        private void UpdateWindowRegion()
        {
            int radius = Px(17);
            using (GraphicsPath path = UiDrawing.RoundedRect(new RectangleF(0, 0, Width, Height), radius))
            {
                Region region = new Region(path);
                Region old = _lastRegion;
                _lastRegion = region;
                Region = region;
                if (old != null) old.Dispose();
            }
        }

        public void PlaceNear(Point anchor)
        {
            Screen screen = Screen.FromPoint(anchor);
            Rectangle area = screen.WorkingArea;
            int margin = Px(8);
            int minX = area.Left + margin;
            int maxX = area.Right - margin - Width;
            int minY = area.Top + margin;
            int maxY = area.Bottom - margin - Height;
            if (maxX < minX) { minX = area.Left; maxX = Math.Max(area.Left, area.Right - Width); }
            if (maxY < minY) { minY = area.Top; maxY = Math.Max(area.Top, area.Bottom - Height); }
            int offset = Px(16);
            int x = anchor.X - Width / 2;
            int y = anchor.Y + offset;
            if (y + Height > maxY) y = anchor.Y - Height - offset;
            x = Math.Max(minX, Math.Min(maxX, x));
            y = Math.Max(minY, Math.Min(maxY, y));
            Location = new Point(x, y);
        }

        public void Dismiss()
        {
            if (!Visible) return;
            _dismissTimer.Stop();
            _fadeClosing = true;
            _fadeTimer.Start();
        }

        public void DismissNow()
        {
            _dismissTimer.Stop();
            _fadeTimer.Stop();
            _fadeClosing = false;
            Opacity = 1.0;
            if (Visible) Hide();
        }

        private void PrimaryButton_Click(object sender, EventArgs e)
        {
            if (_mode == PopupMode.Notice)
            {
                Dismiss();
                return;
            }
            EventHandler handler = PlayRequested;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void SecondaryButton_Click(object sender, EventArgs e)
        {
            Dismiss();
        }

        private void DismissTimer_Tick(object sender, EventArgs e)
        {
            if (!Visible || _fadeClosing) { _dismissTimer.Stop(); return; }
            bool inside = Bounds.Contains(Cursor.Position);
            if (inside)
            {
                _hovering = true;
                _remainingMs = _holdMs;
                return;
            }
            if (_hovering)
            {
                _hovering = false;
                _remainingMs = _holdMs;
            }
            // Neither a pending lookup/translation nor an active reading fades out the card.
            if (_isPlaying || _loading) return;
            _remainingMs -= _dismissTimer.Interval;
            if (_remainingMs <= 0) Dismiss();
        }

        private void FadeTimer_Tick(object sender, EventArgs e)
        {
            if (!_fadeClosing || !Visible) { _fadeTimer.Stop(); return; }
            double next = Opacity - 0.11;
            if (next <= 0.02)
            {
                _fadeTimer.Stop();
                _fadeClosing = false;
                Opacity = 1.0;
                Hide();
                return;
            }
            Opacity = next;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Surface);
            using (GraphicsPath border = UiDrawing.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Px(17)))
            using (Pen pen = new Pen(Theme.Border, 1f))
            {
                g.DrawPath(pen, border);
            }
            TextFormatFlags wrapFlags = TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak;

            if (_mode == PopupMode.Word)
            {
                if (_titleRect.Height > 0)
                {
                    TextRenderer.DrawText(g, _title, _titleFont, _titleRect, Theme.Ink, wrapFlags | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                }
                if (_phoneticRect.Height > 0)
                {
                    TextRenderer.DrawText(g, _phonetic, _phoneticFont, _phoneticRect, Theme.Muted, wrapFlags | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                }
                if (_bodyRect.Height > 0)
                {
                    TextRenderer.DrawText(g, _definition, _definitionFont, _bodyRect, Theme.InkSoft, wrapFlags);
                }
            }
            else if (_mode == PopupMode.Sentence)
            {
                using (GraphicsPath tagPath = UiDrawing.RoundedRect(_tagRect, Px(10)))
                using (SolidBrush tagBrush = new SolidBrush(Theme.AccentSoft))
                {
                    g.FillPath(tagBrush, tagPath);
                    TextRenderer.DrawText(g, "英文原句", _tagFont, _tagRect, Theme.Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
                // TextRenderer draws through GDI and does not reliably honor a GDI+ clip
                // rectangle. Paint the text into a viewport-sized offscreen bitmap instead,
                // then blit that bitmap: the bounds guarantee nothing can bleed behind
                // the pinned footer and buttons on tall, scrollable passages.
                if (_viewportRect.Width > 0 && _viewportRect.Height > 0)
                {
                    using (Bitmap viewport = new Bitmap(_viewportRect.Width, _viewportRect.Height))
                    using (Graphics vg = Graphics.FromImage(viewport))
                    {
                        vg.Clear(Theme.Surface);
                        Rectangle body = OffsetRect(_bodyRect, -_scrollOffset);
                        Rectangle divider = OffsetRect(_dividerLineRect, -_scrollOffset);
                        Rectangle translation = OffsetRect(_translationRect, -_scrollOffset);
                        Rectangle note = OffsetRect(_noteRect, -_scrollOffset);
                        int dx = -_viewportRect.Left;
                        int dy = -_viewportRect.Top;
                        body.Offset(dx, dy);
                        divider.Offset(dx, dy);
                        translation.Offset(dx, dy);
                        note.Offset(dx, dy);
                        if (body.Height > 0)
                        {
                            TextRenderer.DrawText(vg, _sentence, _sentenceFont, body, Theme.Ink, wrapFlags);
                        }
                        if (divider.Height > 0)
                        {
                            using (SolidBrush line = new SolidBrush(Theme.Border))
                                vg.FillRectangle(line, divider);
                        }
                        if (translation.Height > 0)
                        {
                            TextRenderer.DrawText(vg, _translation, _translationFont, translation, Theme.InkSoft, wrapFlags);
                        }
                        if (note.Height > 0)
                        {
                            TextRenderer.DrawText(vg, _translationNote, _noteFont, note, _noteWarning ? Theme.Warning : Theme.Muted, wrapFlags);
                        }
                        g.DrawImageUnscaled(viewport, _viewportRect.Left, _viewportRect.Top);
                    }
                }
                if (_maxScroll > 0) DrawScrollIndicator(g);
            }
            else
            {
                using (Font titleFont = Theme.UiFont(12f, FontStyle.Bold))
                {
                    TextRenderer.DrawText(g, _title, titleFont, _titleRect, _isWarningNotice ? Theme.Warning : Theme.Ink, wrapFlags);
                }
                if (_bodyRect.Height > 0)
                {
                    TextRenderer.DrawText(g, _sentence, _definitionFont, _bodyRect, Theme.InkSoft, wrapFlags);
                }
            }

            if (_mode != PopupMode.Notice)
            {
                string footer;
                Color footerColor;
                if (_isPlaying)
                {
                    footer = "正在朗读 · Esc 停止";
                    footerColor = Theme.Accent;
                }
                else
                {
                    footer = _idleNote;
                    footerColor = Theme.Muted;
                }
                if (!string.IsNullOrEmpty(footer))
                {
                    if (_maxScroll > 0) footer = "滚轮查看全文 · " + footer;
                    int buttonsLeft = _primaryButton.Left - Px(12);
                    int footerWidth = buttonsLeft - Px(PadDip) - Px(10);
                    if (footerWidth > Px(60))
                    {
                        Rectangle footerRect = new Rectangle(Px(PadDip), _primaryButton.Top, footerWidth, _primaryButton.Height);
                        TextRenderer.DrawText(g, footer, _footerFont, footerRect, footerColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
                    }
                }
            }
        }

        private static Rectangle OffsetRect(Rectangle rect, int dy)
        {
            if (rect.IsEmpty) return rect;
            return new Rectangle(rect.X, rect.Y + dy, rect.Width, rect.Height);
        }

        private void DrawScrollIndicator(Graphics g)
        {
            if (_maxScroll <= 0 || _contentHeight <= 0 || _viewportRect.Height <= 0) return;
            int barWidth = Math.Max(Px(4), 3);
            int right = Width - Px(8);
            if (right - barWidth < _viewportRect.Right) right = _viewportRect.Right + barWidth;
            Rectangle track = new Rectangle(right - barWidth, _viewportRect.Top, barWidth, _viewportRect.Height);
            using (GraphicsPath trackPath = UiDrawing.RoundedRect(track, Math.Max(1, barWidth / 2)))
            using (SolidBrush trackBrush = new SolidBrush(Color.FromArgb(235, 240, 247)))
                g.FillPath(trackBrush, trackPath);
            int thumbHeight = (int)Math.Round((double)track.Height * _viewportRect.Height / _contentHeight);
            thumbHeight = Math.Max(Math.Min(track.Height, Px(30)), Math.Min(track.Height, thumbHeight));
            int travel = Math.Max(0, track.Height - thumbHeight);
            int thumbY = track.Top + (travel == 0 ? 0 : (int)Math.Round((double)travel * _scrollOffset / _maxScroll));
            Rectangle thumb = new Rectangle(track.X, thumbY, track.Width, thumbHeight);
            using (GraphicsPath thumbPath = UiDrawing.RoundedRect(thumb, Math.Max(1, barWidth / 2)))
            using (SolidBrush thumbBrush = new SolidBrush(Color.FromArgb(180, Theme.Accent)))
                g.FillPath(thumbBrush, thumbPath);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _dismissTimer.Stop();
                _fadeTimer.Stop();
                _dismissTimer.Dispose();
                _fadeTimer.Dispose();
                _titleFont.Dispose();
                _phoneticFont.Dispose();
                _definitionFont.Dispose();
                _sentenceFont.Dispose();
                _translationFont.Dispose();
                _tagFont.Dispose();
                _noteFont.Dispose();
                _footerFont.Dispose();
                _buttonFont.Dispose();
                if (_lastRegion != null)
                {
                    _lastRegion.Dispose();
                    _lastRegion = null;
                }
            }
            base.Dispose(disposing);
        }
    }
}
