using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace EnglishReader
{
    public static class Theme
    {
        public static readonly Color Ink = Color.FromArgb(24, 34, 52);
        public static readonly Color InkSoft = Color.FromArgb(51, 65, 85);
        public static readonly Color Muted = Color.FromArgb(100, 116, 139);
        public static readonly Color Accent = Color.FromArgb(37, 99, 235);
        public static readonly Color AccentHover = Color.FromArgb(29, 78, 216);
        public static readonly Color AccentPressed = Color.FromArgb(30, 64, 175);
        public static readonly Color AccentSoft = Color.FromArgb(232, 240, 255);
        public static readonly Color Surface = Color.FromArgb(250, 251, 253);
        public static readonly Color Border = Color.FromArgb(221, 228, 238);
        public static readonly Color White = Color.White;
        public static readonly Color Warning = Color.FromArgb(180, 83, 9);
        public static readonly Color WarningSoft = Color.FromArgb(255, 247, 237);
        public static readonly Color Error = Color.FromArgb(190, 45, 45);

        public static Font UiFont(float size, FontStyle style)
        {
            return new Font("Microsoft YaHei UI", size, style, GraphicsUnit.Point);
        }

        public static Font EnglishFont(float size, FontStyle style)
        {
            return new Font("Segoe UI", size, style, GraphicsUnit.Point);
        }
    }

    internal static class UiDrawing
    {
        public static GraphicsPath RoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float max = Math.Min(rect.Width, rect.Height) / 2f;
            if (radius > max) radius = max;
            if (radius <= 0.5f)
            {
                path.AddRectangle(rect);
                return path;
            }
            float diameter = radius * 2f;
            float right = rect.Right;
            float bottom = rect.Bottom;
            path.AddArc(rect.Left, rect.Top, diameter, diameter, 180, 90);
            path.AddArc(right - diameter, rect.Top, diameter, diameter, 270, 90);
            path.AddArc(right - diameter, bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(rect.Left, bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    /// <summary>
    /// Small owner-painted pill button. No focus rectangle, no hover flicker.
    /// </summary>
    public sealed class RoundedButton : Button
    {
        private Color _normalBack;
        private Color _hoverBack;
        private Color _pressedBack;
        private Color _normalFore;
        private Color _disabledBack;
        private Color _disabledFore;
        private Color _borderColor;
        private bool _hovering;
        private bool _down;
        public int Radius { get; set; }

        public RoundedButton(bool primary, Color cornerBack)
        {
            Radius = 19;
            BackColor = cornerBack;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Cursor = Cursors.Hand;
            if (primary)
            {
                _normalBack = Theme.Accent;
                _hoverBack = Theme.AccentHover;
                _pressedBack = Theme.AccentPressed;
                _normalFore = Color.White;
                _disabledBack = Color.FromArgb(191, 205, 230);
                _disabledFore = Color.FromArgb(245, 248, 255);
                _borderColor = Color.Transparent;
            }
            else
            {
                _normalBack = Color.FromArgb(237, 242, 247);
                _hoverBack = Color.FromArgb(226, 232, 240);
                _pressedBack = Color.FromArgb(203, 213, 225);
                _normalFore = Theme.InkSoft;
                _disabledBack = Color.FromArgb(241, 245, 249);
                _disabledFore = Color.FromArgb(148, 163, 184);
                _borderColor = Color.FromArgb(214, 224, 235);
            }
            ForeColor = _normalFore;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hovering = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hovering = false;
            _down = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs mevent)
        {
            if (mevent.Button == MouseButtons.Left) _down = true;
            Invalidate();
            base.OnMouseDown(mevent);
        }

        protected override void OnMouseUp(MouseEventArgs mevent)
        {
            _down = false;
            Invalidate();
            base.OnMouseUp(mevent);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            ForeColor = Enabled ? _normalFore : _disabledFore;
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            Graphics g = pevent.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            Color fill;
            if (!Enabled) fill = _disabledBack;
            else if (_down) fill = _pressedBack;
            else if (_hovering) fill = _hoverBack;
            else fill = _normalBack;
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = UiDrawing.RoundedRect(rect, Radius))
            using (SolidBrush brush = new SolidBrush(fill))
            {
                g.FillPath(brush, path);
                if (_borderColor != Color.Transparent && Enabled)
                {
                    using (Pen pen = new Pen(_borderColor, 1f))
                        g.DrawPath(pen, path);
                }
            }
            Color fore = Enabled ? _normalFore : _disabledFore;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height - 1), fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }

    internal static class TrayIconFactory
    {
        public static Icon Create()
        {
            using (Bitmap bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    using (GraphicsPath path = UiDrawing.RoundedRect(new RectangleF(1f, 1f, 30f, 30f), 9f))
                    using (LinearGradientBrush brush = new LinearGradientBrush(new PointF(2, 1), new PointF(29, 31), Color.FromArgb(59, 130, 246), Color.FromArgb(29, 78, 216)))
                    {
                        g.FillPath(brush, path);
                    }
                    using (SolidBrush white = new SolidBrush(Color.White))
                    {
                        PointF[] speaker = new PointF[]
                        {
                            new PointF(7.5f, 12.6f), new PointF(11.2f, 12.6f), new PointF(16.4f, 8.3f),
                            new PointF(16.4f, 23.7f), new PointF(11.2f, 19.4f), new PointF(7.5f, 19.4f)
                        };
                        g.FillPolygon(white, speaker);
                        using (Pen wave = new Pen(Color.White, 2.3f))
                        {
                            wave.StartCap = LineCap.Round;
                            wave.EndCap = LineCap.Round;
                            g.DrawArc(wave, new RectangleF(15.5f, 11.5f, 8.5f, 9f), -48f, 96f);
                            g.DrawArc(wave, new RectangleF(15f, 8.2f, 13f, 15.6f), -48f, 96f);
                        }
                    }
                }
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(hIcon);
                }
            }
        }
    }
}
