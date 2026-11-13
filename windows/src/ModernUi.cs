using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HaitNet
{
    internal static class Ui
    {
        public static readonly Color Surface = Hex(0xF2F6F5);
        public static readonly Color Ink = Hex(0x142D2B);
        public static readonly Color Muted = Hex(0x516D68);
        public static readonly Color Border = Hex(0xDCE8E4);
        public static readonly Color Tint = Hex(0xEAF5F1);
        public static readonly Color Accent = Hex(0x067563);

        public static Color Hex(int rgb)
        {
            return Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        }

        public static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            if (r.Width <= 0 || r.Height <= 0) return p;
            int d = Math.Max(1, radius * 2);
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    /// <summary>白色圆角卡片。</summary>
    internal class Card : Panel
    {
        public int Radius = 16;
        public Color BorderColor = Ui.Border;
        public Color FillColor = Color.White;

        public Card()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = Ui.RoundRect(r, Radius))
            {
                using (SolidBrush b = new SolidBrush(FillColor)) e.Graphics.FillPath(b, path);
                using (Pen p = new Pen(BorderColor, 1f)) e.Graphics.DrawPath(p, path);
            }
        }
    }

    internal class HeaderPanel : Panel
    {
        public HeaderPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Rectangle r = ClientRectangle;
            if (r.Width <= 0 || r.Height <= 0) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = Ui.RoundRect(new Rectangle(0, 0, Width - 1, Height - 1), 24))
            using (var brush = new LinearGradientBrush(r, Ui.Hex(0x0B3531), Ui.Hex(0x104E43), 10f))
                e.Graphics.FillPath(brush, path);
            var center = new Point(Width - 228, Height / 2);
            using (var pen = new Pen(Color.FromArgb(23, 163, 239, 214), 1))
            {
                foreach (int diameter in new[] { 114, 172, 230, 288 })
                    e.Graphics.DrawEllipse(pen, center.X - diameter / 2, center.Y - diameter / 2, diameter, diameter);
            }
            base.OnPaint(e);
        }
    }

    /// <summary>圆角按钮（主色 / 描边两种）。</summary>
    internal class RoundButton : Control
    {
        public bool Accent = true;
        public int Radius = 10;
        public Color AccentColor = Ui.Accent;
        public Color BorderColor = Ui.Border;
        public Color TextColor = Ui.Ink;
        public Color FillColor = Color.White;
        public Color HoverColor = Ui.Tint;
        public bool Ghost;
        public string Glyph = "";

        private bool _hover;
        private bool _down;

        public RoundButton()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            Height = 40;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!e.Handled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter))
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                OnClick(EventArgs.Empty);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);

            Color back;
            Color fore;
            if (!Enabled)
            {
                back = Accent ? Ui.Hex(0xD4E4DF) : FillColor;
                fore = Ui.Hex(0x78938C);
            }
            else if (Accent)
            {
                back = _down ? Darken(AccentColor, 0.12f) : (_hover ? Lighten(AccentColor, 0.08f) : AccentColor);
                fore = TextColor;
            }
            else
            {
                back = _down ? Darken(HoverColor, .04f) : (_hover ? HoverColor : FillColor);
                fore = TextColor;
            }

            using (GraphicsPath path = Ui.RoundRect(r, Radius))
            {
                using (SolidBrush b = new SolidBrush(back)) e.Graphics.FillPath(b, path);
                if (Focused || (!Accent && !Ghost))
                {
                    using (Pen p = new Pen(Focused ? Ui.Hex(0x4AB79B) : BorderColor)) e.Graphics.DrawPath(p, path);
                }
            }

            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            if (Glyph.Length > 0)
            {
                int textWidth = TextRenderer.MeasureText(Text, Font).Width;
                int left = Math.Max(6, Text.Length == 0 ? (Width - 14) / 2 : (Width - textWidth - 24) / 2);
                using (var pen = new Pen(fore, 1.55f))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    int y = Height / 2;
                    if (Glyph == "arrow")
                    {
                        e.Graphics.DrawLine(pen, left, y, left + 12, y);
                        e.Graphics.DrawLines(pen, new[] { new Point(left + 7, y - 5), new Point(left + 12, y), new Point(left + 7, y + 5) });
                    }
                    else
                    {
                        e.Graphics.DrawArc(pen, left, y - 3, 14, 12, 218, 104);
                        e.Graphics.DrawArc(pen, left + 3, y, 8, 7, 220, 100);
                        using (var dot = new SolidBrush(fore)) e.Graphics.FillEllipse(dot, left + 6, y + 3, 3, 3);
                    }
                }
                if (Text.Length == 0) return;
                r = new Rectangle(left + 20, r.Y, Math.Min(textWidth + 5, Width - left - 20), r.Height);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, r, fore, flags);
        }

        private static Color Lighten(Color c, float f)
        {
            return Color.FromArgb(c.A,
                Math.Min(255, (int)(c.R + (255 - c.R) * f)),
                Math.Min(255, (int)(c.G + (255 - c.G) * f)),
                Math.Min(255, (int)(c.B + (255 - c.B) * f)));
        }

        private static Color Darken(Color c, float f)
        {
            return Color.FromArgb(c.A, (int)(c.R * (1 - f)), (int)(c.G * (1 - f)), (int)(c.B * (1 - f)));
        }
    }

    /// <summary>分段选择器（运营商四选一）。</summary>
    internal class Segment : Control
    {
        public string[] Items = new string[0];
        private int _selectedIndex;
        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set { _selectedIndex = value; Invalidate(); }
        }

        private int _hoverIndex = -1;

        public Segment()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Font = new Font("Microsoft YaHei UI", 9F);
            Height = 40;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = HitTest(e.X);
            if (idx != _hoverIndex) { _hoverIndex = idx; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hoverIndex = -1;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            int idx = HitTest(e.X);
            if (idx >= 0 && idx != SelectedIndex)
            {
                SelectedIndex = idx;
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        private int HitTest(int x)
        {
            if (Items.Length == 0) return -1;
            int w = Width / Items.Length;
            int idx = x / Math.Max(1, w);
            return idx < 0 ? 0 : (idx >= Items.Length ? Items.Length - 1 : idx);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);

            using (GraphicsPath bg = Ui.RoundRect(r, 10))
            {
                using (SolidBrush b = new SolidBrush(Ui.Tint)) e.Graphics.FillPath(b, bg);
                using (Pen p = new Pen(Ui.Hex(0xE2E8F0))) e.Graphics.DrawPath(p, bg);
            }

            if (Items.Length == 0) return;
            int segW = Width / Items.Length;
            for (int i = 0; i < Items.Length; i++)
            {
                Rectangle cell = new Rectangle(i * segW + 3, 3, segW - 6, Height - 7);
                if (i == SelectedIndex)
                {
                    using (GraphicsPath sel = Ui.RoundRect(cell, 8))
                    {
                        using (SolidBrush b = new SolidBrush(Color.White)) e.Graphics.FillPath(b, sel);
                        using (Pen p = new Pen(Ui.Border)) e.Graphics.DrawPath(p, sel);
                    }
                }
                Color fg = i == SelectedIndex ? Ui.Accent : Ui.Muted;
                TextRenderer.DrawText(e.Graphics, Items[i], Font, cell, fg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }

    /// <summary>圆角输入框容器，内部是原生 TextBox（去掉边框）。</summary>
    internal class RoundTextBox : Panel
    {
        private readonly TextBox _box;
        private bool _focused;
        private RoundButton _action;

        public TextBox Inner { get { return _box; } }

        public RoundTextBox()
        {
            DoubleBuffered = true;
            BackColor = Color.White;
            Height = 40;
            _box = new TextBox();
            _box.BorderStyle = BorderStyle.None;
            _box.Font = new Font("Microsoft YaHei UI", 10F);
            _box.BackColor = Color.White;
            _box.ForeColor = Ui.Ink;
            _box.Enter += delegate { _focused = true; Invalidate(); };
            _box.Leave += delegate { _focused = false; Invalidate(); };
            Controls.Add(_box);
            Resize += delegate { LayoutBox(); };
            LayoutBox();
        }

        private void LayoutBox()
        {
            _box.Left = 12;
            _box.Width = Math.Max(10, Width - (_action == null ? 24 : 78));
            if (_action != null) _action.Bounds = new Rectangle(Width - 61, 4, 56, Math.Max(16, Height - 8));
            _box.Top = Math.Max(0, (Height - _box.PreferredHeight) / 2);
        }

        public RoundButton AddAction(string text, string name, EventHandler click)
        {
            _action = new RoundButton { Text = text, AccessibleName = name, Accent = false,
                Ghost = true, TextColor = Ui.Accent, Radius = 7 };
            _action.Click += click;
            Controls.Add(_action);
            LayoutBox();
            return _action;
        }

        public override string Text
        {
            get { return _box.Text; }
            set { _box.Text = value; }
        }

        public bool UseSystemPasswordChar
        {
            get { return _box.UseSystemPasswordChar; }
            set { _box.UseSystemPasswordChar = value; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = Ui.RoundRect(r, 10))
            {
                using (SolidBrush b = new SolidBrush(Color.White)) e.Graphics.FillPath(b, path);
                using (Pen p = new Pen(_focused ? Ui.Accent : Ui.Hex(0xE2E8F0), _focused ? 1.6f : 1f))
                    e.Graphics.DrawPath(p, path);
            }
        }
    }

    /// <summary>开关。</summary>
    internal class ToggleSwitch : Control
    {
        private bool _checked;
        public bool Checked
        {
            get { return _checked; }
            set { _checked = value; Invalidate(); }
        }

        public ToggleSwitch()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.CheckButton;
            Height = 26;
            Width = 46;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space) { Checked = !Checked; e.SuppressKeyPress = true; }
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            Checked = !Checked;
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle track = new Rectangle(0, 2, Width - 1, Height - 5);
            using (GraphicsPath p = Ui.RoundRect(track, track.Height / 2))
            {
                using (SolidBrush b = new SolidBrush(_checked ? Ui.Accent : Ui.Hex(0xBED2CA)))
                    e.Graphics.FillPath(b, p);
            }
            int d = Height - 8;
            int x = _checked ? Width - d - 3 : 3;
            using (SolidBrush b = new SolidBrush(Color.White))
                e.Graphics.FillEllipse(b, new Rectangle(x, 3, d, d));
        }
    }

    /// <summary>状态圆点。</summary>
    internal class StatusDot : Control
    {
        public Color DotColor = Ui.Hex(0x94A3B8);

        public StatusDot()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.UserPaint, true);
            SetStyle(ControlStyles.AllPaintingInWmPaint, true);
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
            Size = new Size(10, 10);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(DotColor))
                e.Graphics.FillEllipse(b, 0, 0, Width - 1, Height - 1);
        }
    }
}
