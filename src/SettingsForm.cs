using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace EnglishReader
{
    /// <summary>
    /// Native settings window. The form never writes storage itself: ApplyCallback validates
    /// and commits the proposed configuration, returning null on success or a readable error.
    /// </summary>
    internal sealed class SettingsForm : Form
    {
        private readonly float _scale;
        private readonly AppConfig _current;
        private readonly Func<bool, string> _captureGate;
        private readonly Func<AppConfig, string> _applyCallback;
        private readonly Func<AppConfig, string> _previewCallback;
        private readonly Icon _ownedIcon;
        private readonly Panel _header;
        private readonly ComboBox _voiceCombo;
        private readonly RoundedButton _previewButton;
        private readonly TrackBar _rateTrack;
        private readonly TrackBar _volumeTrack;
        private readonly Label _rateValue;
        private readonly Label _volumeValue;
        private readonly CheckBox _autoSpeakCheck;
        private readonly TextBox _hotkeyBox;
        private readonly RoundedButton _recordButton;
        private readonly Label _hotkeyStatus;
        private readonly NumericUpDown _secondsBox;
        private readonly CheckBox _autoStartCheck;
        private readonly Label _errorLabel;
        private readonly RoundedButton _saveButton;
        private readonly RoundedButton _cancelButton;

        private bool _recording;
        private HotkeySpec _selectedSpec;
        private bool _hasSpec;

        public SettingsForm(AppConfig current, IList<VoiceOption> voices, Func<bool, string> captureGate, Func<AppConfig, string> applyCallback, Func<AppConfig, string> previewCallback, Icon icon)
        {
            _current = current.Clone();
            _captureGate = captureGate;
            _applyCallback = applyCallback;
            _previewCallback = previewCallback;
            if (icon != null)
            {
                _ownedIcon = (Icon)icon.Clone();
                Icon = _ownedIcon;
            }
            using (Graphics screen = Graphics.FromHwnd(IntPtr.Zero))
                _scale = Math.Max(1f, screen.DpiX / 96f);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            Text = "EnglishReader · 设置";
            KeyPreview = true;
            Font = Theme.UiFont(9.5f, FontStyle.Regular);
            ClientSize = new Size(Px(548), Px(622));
            DoubleBuffered = true;

            _header = new Panel();
            _header.Location = new Point(0, 0);
            _header.Size = new Size(ClientSize.Width, Px(84));
            _header.Paint += Header_Paint;
            Controls.Add(_header);

            Label sectionRead = MakeSectionLabel("朗读", 30, 92);
            Controls.Add(sectionRead);

            Label voiceLabel = MakeRowLabel("离线声音", 30, 123);
            Controls.Add(voiceLabel);

            _voiceCombo = new ComboBox();
            _voiceCombo.Name = "VoiceCombo";
            _voiceCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _voiceCombo.FlatStyle = FlatStyle.Flat;
            _voiceCombo.Font = Theme.UiFont(9.4f, FontStyle.Regular);
            _voiceCombo.ForeColor = Theme.Ink;
            _voiceCombo.BackColor = Color.White;
            _voiceCombo.Bounds = new Rectangle(Px(150), Px(118), Px(292), Px(29));
            _voiceCombo.Items.Add("自动选择（推荐）");
            _voiceLookup = new Dictionary<string, VoiceOption>();
            int selectedVoiceIndex = 0;
            if (voices != null)
            {
                for (int i = 0; i < voices.Count; i++)
                {
                    VoiceOption voice = voices[i];
                    _voiceCombo.Items.Add(voice.Display);
                    _voiceLookup[voice.Display] = voice;
                    if (!string.IsNullOrEmpty(_current.VoiceName) && string.Equals(voice.Name, _current.VoiceName, StringComparison.OrdinalIgnoreCase))
                        selectedVoiceIndex = i + 1;
                }
            }
            _voiceCombo.SelectedIndex = selectedVoiceIndex;
            Controls.Add(_voiceCombo);

            _previewButton = new RoundedButton(false, Color.White);
            _previewButton.Name = "PreviewVoiceButton";
            _previewButton.Font = Theme.UiFont(9.1f, FontStyle.Bold);
            _previewButton.Text = "试听";
            _previewButton.Bounds = new Rectangle(Px(448), Px(116), Px(74), Px(32));
            _previewButton.Radius = _previewButton.Height / 2;
            _previewButton.Click += PreviewButton_Click;
            Controls.Add(_previewButton);

            Label rateLabel = MakeRowLabel("语速", 30, 164);
            Controls.Add(rateLabel);
            _rateTrack = new TrackBar();
            _rateTrack.Name = "RateTrack";
            _rateTrack.Minimum = -10;
            _rateTrack.Maximum = 10;
            _rateTrack.TickFrequency = 5;
            _rateTrack.SmallChange = 1;
            _rateTrack.LargeChange = 2;
            _rateTrack.AutoSize = false;
            _rateTrack.TickStyle = TickStyle.None;
            _rateTrack.BackColor = Color.White;
            _rateTrack.Bounds = new Rectangle(Px(144), Px(156), Px(272), Px(34));
            _rateTrack.Value = Math.Max(-10, Math.Min(10, _current.Rate));
            _rateTrack.ValueChanged += RateTrack_ValueChanged;
            Controls.Add(_rateTrack);
            _rateValue = new Label();
            _rateValue.AutoSize = false;
            _rateValue.Bounds = new Rectangle(Px(426), Px(164), Px(96), Px(24));
            _rateValue.TextAlign = ContentAlignment.MiddleLeft;
            _rateValue.ForeColor = Theme.InkSoft;
            _rateValue.Font = Theme.UiFont(9.2f, FontStyle.Regular);
            Controls.Add(_rateValue);
            RateTrack_ValueChanged(_rateTrack, EventArgs.Empty);

            Label volumeLabel = MakeRowLabel("音量", 30, 203);
            Controls.Add(volumeLabel);
            _volumeTrack = new TrackBar();
            _volumeTrack.Name = "VolumeTrack";
            _volumeTrack.Minimum = 0;
            _volumeTrack.Maximum = 100;
            _volumeTrack.TickFrequency = 10;
            _volumeTrack.SmallChange = 5;
            _volumeTrack.LargeChange = 10;
            _volumeTrack.AutoSize = false;
            _volumeTrack.TickStyle = TickStyle.None;
            _volumeTrack.BackColor = Color.White;
            _volumeTrack.Bounds = new Rectangle(Px(144), Px(195), Px(272), Px(34));
            _volumeTrack.Value = Math.Max(0, Math.Min(100, _current.Volume));
            _volumeTrack.ValueChanged += VolumeTrack_ValueChanged;
            Controls.Add(_volumeTrack);
            _volumeValue = new Label();
            _volumeValue.AutoSize = false;
            _volumeValue.Bounds = new Rectangle(Px(426), Px(203), Px(96), Px(24));
            _volumeValue.TextAlign = ContentAlignment.MiddleLeft;
            _volumeValue.ForeColor = Theme.InkSoft;
            _volumeValue.Font = Theme.UiFont(9.2f, FontStyle.Regular);
            Controls.Add(_volumeValue);
            _volumeValue.Text = _volumeTrack.Value + "%";

            _autoSpeakCheck = new CheckBox();
            _autoSpeakCheck.Name = "AutoSpeakCheck";
            _autoSpeakCheck.Text = "选中后自动朗读（双击或拖选英文后自动触发）";
            _autoSpeakCheck.AutoSize = false;
            _autoSpeakCheck.FlatStyle = FlatStyle.Standard;
            _autoSpeakCheck.BackColor = Color.White;
            _autoSpeakCheck.ForeColor = Theme.Ink;
            _autoSpeakCheck.Font = Theme.UiFont(9.4f, FontStyle.Regular);
            _autoSpeakCheck.Bounds = new Rectangle(Px(148), Px(235), Px(374), Px(25));
            _autoSpeakCheck.Checked = _current.AutoSpeak;
            Controls.Add(_autoSpeakCheck);

            Label autoNote = new Label();
            autoNote.AutoSize = false;
            autoNote.Text = "关闭后仍可用快捷键朗读；双击或拖选不会再自动触发。";
            autoNote.ForeColor = Theme.Muted;
            autoNote.Font = Theme.UiFont(8.8f, FontStyle.Regular);
            autoNote.Bounds = new Rectangle(Px(168), Px(260), Px(352), Px(22));
            Controls.Add(autoNote);

            Panel dividerOne = MakeDivider(30, 291, 488);
            Controls.Add(dividerOne);

            Label sectionKeys = MakeSectionLabel("快捷键与弹出卡片", 30, 304);
            Controls.Add(sectionKeys);

            Label hotkeyLabel = MakeRowLabel("朗读快捷键", 30, 340);
            Controls.Add(hotkeyLabel);

            _hotkeyBox = new TextBox();
            _hotkeyBox.Name = "HotkeyBox";
            _hotkeyBox.ReadOnly = true;
            _hotkeyBox.TabStop = false;
            _hotkeyBox.BorderStyle = BorderStyle.FixedSingle;
            _hotkeyBox.BackColor = Color.FromArgb(244, 247, 251);
            _hotkeyBox.ForeColor = Theme.Ink;
            _hotkeyBox.Font = Theme.EnglishFont(10.5f, FontStyle.Bold);
            _hotkeyBox.Bounds = new Rectangle(Px(150), Px(335), Px(202), Px(30));
            HotkeySpec initialSpec;
            string parseError;
            if (HotkeyParser.TryParse(_current.Hotkey, out initialSpec, out parseError))
            {
                _selectedSpec = initialSpec;
                _hasSpec = true;
                _hotkeyBox.Text = initialSpec.Canonical;
            }
            else
            {
                _hotkeyBox.Text = _current.Hotkey ?? "";
            }
            Controls.Add(_hotkeyBox);

            _recordButton = new RoundedButton(false, Color.White);
            _recordButton.Name = "RecordHotkeyButton";
            _recordButton.Font = Theme.UiFont(9.1f, FontStyle.Bold);
            _recordButton.Text = "重新设置";
            _recordButton.Bounds = new Rectangle(Px(360), Px(334), Px(114), Px(32));
            _recordButton.Radius = _recordButton.Height / 2;
            _recordButton.Click += RecordButton_Click;
            Controls.Add(_recordButton);

            _hotkeyStatus = new Label();
            _hotkeyStatus.AutoSize = false;
            _hotkeyStatus.Font = Theme.UiFont(8.8f, FontStyle.Regular);
            _hotkeyStatus.ForeColor = Theme.Muted;
            _hotkeyStatus.Bounds = new Rectangle(Px(150), Px(372), Px(372), Px(38));
            _hotkeyStatus.Text = "支持 Ctrl、Alt、Shift、Win 与字母、数字或 F1–F12 的组合。";
            Controls.Add(_hotkeyStatus);

            Label secondsLabel = MakeRowLabel("卡片自动消失", 30, 421);
            Controls.Add(secondsLabel);
            _secondsBox = new NumericUpDown();
            _secondsBox.Name = "PopupSecondsBox";
            _secondsBox.Minimum = 2;
            _secondsBox.Maximum = 12;
            _secondsBox.Value = Math.Max(2, Math.Min(12, _current.PopupSeconds));
            _secondsBox.BorderStyle = BorderStyle.FixedSingle;
            _secondsBox.Font = Theme.EnglishFont(10.5f, FontStyle.Regular);
            _secondsBox.ForeColor = Theme.Ink;
            _secondsBox.BackColor = Color.White;
            _secondsBox.Bounds = new Rectangle(Px(150), Px(416), Px(72), Px(29));
            Controls.Add(_secondsBox);
            Label secondsHint = new Label();
            secondsHint.AutoSize = false;
            secondsHint.Text = "秒后淡出 · 加载/朗读时保持，悬停不消失";
            secondsHint.ForeColor = Theme.Muted;
            secondsHint.Font = Theme.UiFont(9f, FontStyle.Regular);
            secondsHint.Bounds = new Rectangle(Px(236), Px(421), Px(284), Px(24));
            Controls.Add(secondsHint);

            Panel dividerTwo = MakeDivider(30, 460, 488);
            Controls.Add(dividerTwo);

            Label sectionStartup = MakeSectionLabel("启动与后台", 30, 474);
            Controls.Add(sectionStartup);

            _autoStartCheck = new CheckBox();
            _autoStartCheck.Name = "AutoStartCheck";
            _autoStartCheck.Text = "登录 Windows 后自动启动英文朗读";
            _autoStartCheck.AutoSize = false;
            _autoStartCheck.BackColor = Color.White;
            _autoStartCheck.ForeColor = Theme.Ink;
            _autoStartCheck.Font = Theme.UiFont(9.4f, FontStyle.Regular);
            _autoStartCheck.Bounds = new Rectangle(Px(148), Px(504), Px(374), Px(25));
            _autoStartCheck.Checked = _current.AutoStart;
            Controls.Add(_autoStartCheck);

            Label trayNote = new Label();
            trayNote.AutoSize = false;
            trayNote.Text = "关闭设置后程序仍在通知区域运行；右键托盘图标可退出。";
            trayNote.ForeColor = Theme.Muted;
            trayNote.Font = Theme.UiFont(8.8f, FontStyle.Regular);
            trayNote.Bounds = new Rectangle(Px(168), Px(530), Px(356), Px(22));
            Controls.Add(trayNote);

            _errorLabel = new Label();
            _errorLabel.Name = "ErrorLabel";
            _errorLabel.AutoSize = false;
            _errorLabel.ForeColor = Theme.Error;
            _errorLabel.BackColor = Color.White;
            _errorLabel.Font = Theme.UiFont(8.9f, FontStyle.Regular);
            _errorLabel.Bounds = new Rectangle(Px(30), Px(566), Px(280), Px(38));
            Controls.Add(_errorLabel);

            _saveButton = new RoundedButton(true, Color.White);
            _saveButton.Name = "SaveButton";
            _saveButton.Font = Theme.UiFont(9.6f, FontStyle.Bold);
            _saveButton.Text = "保存";
            _saveButton.Bounds = new Rectangle(Px(414), Px(563), Px(104), Px(38));
            _saveButton.Radius = _saveButton.Height / 2;
            _saveButton.Click += SaveButton_Click;
            Controls.Add(_saveButton);

            _cancelButton = new RoundedButton(false, Color.White);
            _cancelButton.Name = "CancelButton";
            _cancelButton.Font = Theme.UiFont(9.6f, FontStyle.Bold);
            _cancelButton.Text = "取消";
            _cancelButton.Bounds = new Rectangle(Px(320), Px(563), Px(84), Px(38));
            _cancelButton.Radius = _cancelButton.Height / 2;
            _cancelButton.Click += CancelButton_Click;
            Controls.Add(_cancelButton);
        }

        private int Px(float dip)
        {
            return (int)Math.Round(dip * _scale);
        }

        private Label MakeSectionLabel(string text, int xDip, int yDip)
        {
            Label label = new Label();
            label.AutoSize = true;
            label.Text = text;
            label.Font = Theme.UiFont(9.2f, FontStyle.Bold);
            label.ForeColor = Theme.Accent;
            label.Location = new Point(Px(xDip), Px(yDip));
            return label;
        }

        private Label MakeRowLabel(string text, int xDip, int yDip)
        {
            Label label = new Label();
            label.AutoSize = false;
            label.Text = text;
            label.Font = Theme.UiFont(9.5f, FontStyle.Regular);
            label.ForeColor = Theme.InkSoft;
            label.Bounds = new Rectangle(Px(xDip), Px(yDip), Px(116), Px(25));
            label.TextAlign = ContentAlignment.MiddleLeft;
            return label;
        }

        private Panel MakeDivider(int xDip, int yDip, int widthDip)
        {
            Panel divider = new Panel();
            divider.BackColor = Theme.Border;
            divider.Bounds = new Rectangle(Px(xDip), Px(yDip), Px(widthDip), 1);
            return divider;
        }

        private void RateTrack_ValueChanged(object sender, EventArgs e)
        {
            int v = _rateTrack.Value;
            if (v == 0) _rateValue.Text = "正常（0）";
            else if (v > 0) _rateValue.Text = "较快（+" + v + "）";
            else _rateValue.Text = "较慢（" + v + "）";
        }

        private void VolumeTrack_ValueChanged(object sender, EventArgs e)
        {
            _volumeValue.Text = _volumeTrack.Value + "%";
        }

        private string SetRecording(bool recording)
        {
            if (_recording == recording) return null;
            string err = null;
            if (_captureGate != null)
            {
                try { err = _captureGate(recording); }
                catch (Exception ex) { err = "快捷键状态切换失败：" + ex.Message; }
            }
            _recording = recording;
            if (recording)
            {
                _recordButton.Text = "请按组合键…";
                _hotkeyBox.Text = "等待输入…";
                SetHotkeyStatus("请直接按下新的组合键，例如 Ctrl+Alt+D；按 Esc 取消。", Theme.Accent);
                _errorLabel.Text = "";
            }
            else
            {
                _recordButton.Text = "重新设置";
                if (_hasSpec) _hotkeyBox.Text = _selectedSpec.Canonical;
                else _hotkeyBox.Text = _current.Hotkey ?? "";
            }
            if (!string.IsNullOrEmpty(err))
            {
                SetHotkeyStatus(err, Theme.Error);
                _errorLabel.Text = err;
            }
            return err;
        }

        private void SetHotkeyStatus(string text, Color color)
        {
            _hotkeyStatus.Text = text;
            _hotkeyStatus.ForeColor = color;
        }

        private void RecordButton_Click(object sender, EventArgs e)
        {
            if (_recording)
            {
                SetRecording(false);
                SetHotkeyStatus("已取消设置，仍使用原来的快捷键。", Theme.Muted);
                return;
            }
            _errorLabel.Text = "";
            string err = SetRecording(true);
            if (err == null) Focus();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (!_recording)
            {
                base.OnKeyDown(e);
                return;
            }
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Escape)
            {
                SetRecording(false);
                SetHotkeyStatus("已取消设置，仍使用原来的快捷键。", Theme.Muted);
                return;
            }
            bool pureModifier = e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.LShiftKey || e.KeyCode == Keys.RShiftKey ||
                                e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.LControlKey || e.KeyCode == Keys.RControlKey ||
                                e.KeyCode == Keys.Menu || e.KeyCode == Keys.LMenu || e.KeyCode == Keys.RMenu ||
                                e.KeyCode == Keys.LWin || e.KeyCode == Keys.RWin;
            if (pureModifier) return;

            string keyName = null;
            if (e.KeyCode >= Keys.A && e.KeyCode <= Keys.Z) keyName = e.KeyCode.ToString();
            else if (e.KeyCode >= Keys.D0 && e.KeyCode <= Keys.D9) keyName = ((char)('0' + (e.KeyCode - Keys.D0))).ToString();
            else if (e.KeyCode >= Keys.F1 && e.KeyCode <= Keys.F12) keyName = "F" + (e.KeyCode - Keys.F1 + 1);
            if (keyName == null)
            {
                SetHotkeyStatus("这个按键不支持，请用字母、数字或 F1–F12 作为主键。", Theme.Warning);
                return;
            }
            uint modifiers = 0;
            if ((Control.ModifierKeys & Keys.Control) == Keys.Control) modifiers |= HotkeyParser.MOD_CONTROL;
            if ((Control.ModifierKeys & Keys.Alt) == Keys.Alt) modifiers |= HotkeyParser.MOD_ALT;
            if ((Control.ModifierKeys & Keys.Shift) == Keys.Shift) modifiers |= HotkeyParser.MOD_SHIFT;
            bool winDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LWIN) & 0x8000) != 0 ||
                           (NativeMethods.GetAsyncKeyState(NativeMethods.VK_RWIN) & 0x8000) != 0;
            if (winDown) modifiers |= HotkeyParser.MOD_WIN;
            if (modifiers == 0)
            {
                SetHotkeyStatus("请至少按住 Ctrl、Alt、Shift 或 Win 中的一个，再按主键。", Theme.Warning);
                return;
            }
            string text = HotkeyParser.Format(modifiers, keyName);
            HotkeySpec spec;
            string error;
            if (!HotkeyParser.TryParse(text, out spec, out error))
            {
                SetHotkeyStatus(error, Theme.Warning);
                return;
            }
            _selectedSpec = spec;
            _hasSpec = true;
            SetRecording(false);
            _hotkeyBox.Text = spec.Canonical;
            SetHotkeyStatus("新快捷键为 " + spec.Canonical + "，点击“保存”后生效。", Color.FromArgb(21, 128, 61));
        }

        protected override void OnDeactivate(EventArgs e)
        {
            if (_recording)
            {
                SetRecording(false);
                SetHotkeyStatus("窗口失去焦点，快捷键设置已取消。", Theme.Muted);
            }
            base.OnDeactivate(e);
        }

        private void SaveButton_Click(object sender, EventArgs e)
        {
            _errorLabel.Text = "";
            _errorLabel.ForeColor = Theme.Error;
            if (_recording) SetRecording(false);
            string validationError;
            AppConfig proposed = BuildProposed(out validationError);
            if (!string.IsNullOrEmpty(validationError))
            {
                _errorLabel.Text = validationError;
                return;
            }
            string error = null;
            try
            {
                if (_applyCallback != null) error = _applyCallback(proposed);
            }
            catch (Exception ex)
            {
                error = "保存设置时出现异常：" + ex.Message;
            }
            if (!string.IsNullOrEmpty(error))
            {
                _errorLabel.Text = error;
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        }

        private AppConfig BuildProposed(out string error)
        {
            error = null;
            HotkeySpec spec;
            string parseError;
            if (!_hasSpec || !HotkeyParser.TryParse(_hotkeyBox.Text, out spec, out parseError))
            {
                error = "请先设置一个有效的朗读快捷键。";
                return null;
            }
            AppConfig proposed = _current.Clone();
            proposed.Hotkey = spec.Canonical;
            proposed.AutoSpeak = _autoSpeakCheck.Checked;
            proposed.AutoStart = _autoStartCheck.Checked;
            proposed.Rate = _rateTrack.Value;
            proposed.Volume = _volumeTrack.Value;
            proposed.PopupSeconds = (int)_secondsBox.Value;
            int selected = _voiceCombo.SelectedIndex;
            if (selected <= 0) proposed.VoiceName = "";
            else
            {
                VoiceOption chosen = null;
                // Resolve display text through the same list the callback uses.
                string display = _voiceCombo.SelectedItem as string;
                chosen = _voiceLookup != null && _voiceLookup.ContainsKey(display ?? "") ? _voiceLookup[display ?? ""] : null;
                if (chosen == null)
                {
                    error = "所选声音已不可用，请重新选择。";
                    return null;
                }
                proposed.VoiceName = chosen.Name;
            }
            proposed.Sanitize();
            return proposed;
        }

        private void PreviewButton_Click(object sender, EventArgs e)
        {
            if (_recording) SetRecording(false);
            _errorLabel.Text = "";
            _errorLabel.ForeColor = Theme.Error;
            string validationError;
            AppConfig proposed = BuildProposed(out validationError);
            if (!string.IsNullOrEmpty(validationError))
            {
                _errorLabel.Text = validationError;
                return;
            }
            string error = null;
            try
            {
                if (_previewCallback != null) error = _previewCallback(proposed);
            }
            catch (Exception ex)
            {
                error = "试听时出现异常：" + ex.Message;
            }
            if (!string.IsNullOrEmpty(error))
            {
                _errorLabel.ForeColor = Theme.Error;
                _errorLabel.Text = error;
                return;
            }
            _errorLabel.ForeColor = Theme.Accent;
            _errorLabel.Text = "正在按当前选项试听…";
        }

        private Dictionary<string, VoiceOption> _voiceLookup;

        private void CancelButton_Click(object sender, EventArgs e)
        {
            if (_recording) SetRecording(false);
            DialogResult = DialogResult.Cancel;
            Close();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_recording) SetRecording(false);
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _ownedIcon != null) _ownedIcon.Dispose();
            base.Dispose(disposing);
        }

        private void Header_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = _header.ClientRectangle;
            using (LinearGradientBrush bg = new LinearGradientBrush(r, Color.FromArgb(232, 241, 255), Color.FromArgb(250, 252, 255), LinearGradientMode.Horizontal))
                g.FillRectangle(bg, r);
            RectangleF iconRect = new RectangleF(Px(28), Px(21), Px(42), Px(42));
            using (GraphicsPath iconPath = UiDrawing.RoundedRect(iconRect, Px(12)))
            using (LinearGradientBrush iconBrush = new LinearGradientBrush(iconRect, Color.FromArgb(59, 130, 246), Color.FromArgb(29, 78, 216), 60f))
                g.FillPath(iconBrush, iconPath);
            using (SolidBrush white = new SolidBrush(Color.White))
            {
                PointF[] speaker = new PointF[]
                {
                    new PointF(Px(39), Px(38)), new PointF(Px(45), Px(38)), new PointF(Px(53), Px(31.5f)),
                    new PointF(Px(53), Px(52.5f)), new PointF(Px(45), Px(46)), new PointF(Px(39), Px(46))
                };
                g.FillPolygon(white, speaker);
                using (Pen wave = new Pen(Color.White, Px(2.4f)))
                {
                    wave.StartCap = LineCap.Round;
                    wave.EndCap = LineCap.Round;
                    g.DrawArc(wave, new RectangleF(Px(52), Px(34.5f), Px(11), Px(15)), -48f, 96f);
                }
            }
            using (Font titleFont = Theme.EnglishFont(18.5f, FontStyle.Bold))
            using (Font subFont = Theme.UiFont(9.1f, FontStyle.Regular))
            {
                TextRenderer.DrawText(g, "EnglishReader", titleFont, new Rectangle(Px(84), Px(16), Px(280), Px(35)), Theme.Ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, "轻轻一划，英文自然读出来", subFont, new Rectangle(Px(86), Px(49), Px(280), Px(24)), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            Rectangle pill = new Rectangle(Px(366), Px(28), Px(154), Px(28));
            using (GraphicsPath pillPath = UiDrawing.RoundedRect(pill, Px(14)))
            using (SolidBrush pillBrush = new SolidBrush(Color.FromArgb(223, 234, 255)))
                g.FillPath(pillBrush, pillPath);
            using (Font pillFont = Theme.UiFont(8.4f, FontStyle.Bold))
                TextRenderer.DrawText(g, "本机运行 · 离线语音", pillFont, pill, Theme.Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            using (Pen line = new Pen(Color.FromArgb(221, 232, 248), 1f))
                g.DrawLine(line, 0, _header.Height - 1, _header.Width, _header.Height - 1);
        }
    }
}
