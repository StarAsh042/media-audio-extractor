using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace MediaAudioExtractor
{
    // ------------------------------------------------------------------
    //  KX-9 野战走纸记录仪：单主题调色板 + 自绘控件
    //  （静态材质由 GDI+ 程序化绘制并缓存为位图，动态元素实时绘制）
    // ------------------------------------------------------------------
    internal static class Kx9
    {
        public static readonly Color Case = Color.FromArgb(74, 82, 68);
        public static readonly Color CaseDark = Color.FromArgb(48, 54, 43);
        public static readonly Color CaseLight = Color.FromArgb(102, 110, 90);
        public static readonly Color Panel = Color.FromArgb(174, 164, 122);
        public static readonly Color PanelDark = Color.FromArgb(142, 132, 94);
        public static readonly Color PanelLight = Color.FromArgb(192, 182, 138);
        public static readonly Color Frame = Color.FromArgb(154, 154, 140);
        public static readonly Color FrameDark = Color.FromArgb(92, 92, 80);
        public static readonly Color PanelText = Color.FromArgb(58, 60, 42);
        public static readonly Color Stencil = Color.FromArgb(66, 68, 50);
        public static readonly Color Display = Color.FromArgb(24, 32, 24);
        public static readonly Color DisplayEdge = Color.FromArgb(10, 14, 10);
        public static readonly Color DisplayText = Color.FromArgb(186, 202, 132);
        public static readonly Color DisplayMuted = Color.FromArgb(120, 136, 94);
        public static readonly Color Amber = Color.FromArgb(255, 188, 74);
        public static readonly Color Red = Color.FromArgb(188, 46, 32);
        public static readonly Color RedDark = Color.FromArgb(124, 28, 18);
        public static readonly Color KeyBack = Color.FromArgb(56, 62, 48);
        public static readonly Color KeyLight = Color.FromArgb(80, 88, 68);
        public static readonly Color KeyDark = Color.FromArgb(30, 34, 25);
        public static readonly Color KeyText = Color.FromArgb(214, 210, 172);
        public static readonly Color Paper = Color.FromArgb(214, 205, 170);
        public static readonly Color PaperLine = Color.FromArgb(188, 178, 142);
        public static readonly Color Ink = Color.FromArgb(52, 56, 42);
        public static readonly Color Orange = Color.FromArgb(208, 116, 30);
        public static readonly Color PlayRed = Color.FromArgb(196, 58, 42);
        public static readonly Color Lamp = Color.FromArgb(255, 196, 84);

        // ---- 字体（进程内共享，不释放） ----
        private static Font _ui9, _ui9b, _ui8, _stencil8, _stencil9, _stencil11, _mono11, _mono12, _mono14, _mono20;

        private static bool FamilyExists(string name)
        {
            using (InstalledFontCollection col = new InstalledFontCollection())
            {
                FontFamily[] fams = col.Families;
                for (int i = 0; i < fams.Length; i++)
                {
                    if (string.Equals(fams[i].Name, name, StringComparison.OrdinalIgnoreCase)) { return true; }
                }
            }
            return false;
        }

        /// <summary>优先使用军用窄体钢印字体，缺失时退回 Consolas。</summary>
        private static Font StencilFont(float size, FontStyle style)
        {
            string[] prefer = { "Bahnschrift SemiCondensed", "Bahnschrift", "Consolas" };
            for (int i = 0; i < prefer.Length; i++)
            {
                if (FamilyExists(prefer[i]))
                {
                    try { return new Font(prefer[i], size, style); }
                    catch (Exception) { }
                }
            }
            return new Font("Microsoft Sans Serif", size, style);
        }

        public static Font Ui9 { get { if (_ui9 == null) { _ui9 = new Font("Microsoft YaHei UI", 9F); } return _ui9; } }
        public static Font Ui9Bold { get { if (_ui9b == null) { _ui9b = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold); } return _ui9b; } }
        public static Font Ui8 { get { if (_ui8 == null) { _ui8 = new Font("Microsoft YaHei UI", 8F); } return _ui8; } }
        public static Font Stencil8 { get { if (_stencil8 == null) { _stencil8 = StencilFont(8F, FontStyle.Bold); } return _stencil8; } }
        public static Font Stencil9 { get { if (_stencil9 == null) { _stencil9 = StencilFont(9F, FontStyle.Bold); } return _stencil9; } }
        public static Font Stencil11 { get { if (_stencil11 == null) { _stencil11 = StencilFont(11F, FontStyle.Bold); } return _stencil11; } }
        public static Font Mono11 { get { if (_mono11 == null) { _mono11 = new Font("Consolas", 11F, FontStyle.Bold); } return _mono11; } }
        public static Font Mono12 { get { if (_mono12 == null) { _mono12 = new Font("Consolas", 12F, FontStyle.Bold); } return _mono12; } }
        public static Font Mono14 { get { if (_mono14 == null) { _mono14 = new Font("Consolas", 14F, FontStyle.Bold); } return _mono14; } }
        public static Font Mono20 { get { if (_mono20 == null) { _mono20 = new Font("Consolas", 20F, FontStyle.Bold); } return _mono20; } }

        /// <summary>带字距的钢印文字（军用设备标签的排印风格）。</summary>
        public static void Tracked(Graphics g, string text, Font font, Color color, Point origin, int tracking)
        {
            float x = origin.X;
            for (int i = 0; i < text.Length; i++)
            {
                string ch = text.Substring(i, 1);
                if (ch == " ") { x += g.MeasureString(" ", font).Width * 0.6f + tracking; continue; }
                TextRenderer.DrawText(g, ch, font, new Point((int)Math.Round(x), origin.Y), color,
                    TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                x += TextRenderer.MeasureText(g, ch, font, Size.Empty, TextFormatFlags.NoPadding).Width + tracking;
            }
        }

        public static Size TrackedSize(Graphics g, string text, Font font, int tracking)
        {
            int w = 0;
            for (int i = 0; i < text.Length; i++)
            {
                w += TextRenderer.MeasureText(g, text.Substring(i, 1), font, Size.Empty,
                    TextFormatFlags.NoPadding).Width + tracking;
            }
            return new Size(Math.Max(0, w - tracking), font.Height);
        }

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            if (r.Width <= 0 || r.Height <= 0) { return p; }
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, Rectangle r, int radius, Brush b)
        {
            using (GraphicsPath p = Round(r, radius)) { g.FillPath(b, p); }
        }

        public static void DrawRound(Graphics g, Rectangle r, int radius, Pen pen)
        {
            using (GraphicsPath p = Round(r, radius)) { g.DrawPath(pen, p); }
        }

        /// <summary>金属螺丝（机壳四角与面板共用）。</summary>
        public static void Screw(Graphics g, Point p, int size)
        {
            Rectangle r = new Rectangle(p.X - size / 2, p.Y - size / 2, size, size);
            using (LinearGradientBrush b = new LinearGradientBrush(r,
                       Color.FromArgb(190, 190, 176), Color.FromArgb(92, 92, 80), 45f))
            {
                g.FillEllipse(b, r);
            }
            using (Pen slot = new Pen(Color.FromArgb(58, 58, 48)))
            {
                g.DrawLine(slot, p.X - size / 3, p.Y, p.X + size / 3, p.Y);
            }
            using (Pen rim = new Pen(Color.FromArgb(70, 30, 30, 24)))
            {
                g.DrawEllipse(rim, r);
            }
        }

        /// <summary>在矩形内画居中的无前缀文字。</summary>
        public static void CenterText(Graphics g, string text, Font font, Color color, Rectangle r)
        {
            TextRenderer.DrawText(g, text, font, r, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        /// <summary>垂直（逆时针 90°）绘制布标文字。</summary>
        public static void VerticalText(Graphics g, string text, Font font, Color color, Rectangle r)
        {
            GraphicsState st = g.Save();
            g.TranslateTransform(r.X + r.Width / 2f, r.Y + r.Height / 2f);
            g.RotateTransform(-90f);
            SizeF sz = g.MeasureString(text, font);
            g.DrawString(text, font, new SolidBrush(color), -sz.Width / 2f, -sz.Height / 2f);
            g.Restore(st);
        }
    }

    // ------------------------------------------------------------------
    //  面板：拉丝铝框 + 卡其搪瓷内面板 + 钢印标题
    // ------------------------------------------------------------------
    internal sealed class KxPanel : Panel
    {
        public string Title = "";
        public string RightNote = "";
        private Bitmap _cache;
        private Size _cacheSize;

        public KxPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Kx9.Panel;
            Padding = new Padding(10, 26, 10, 10);
            Font = Kx9.Ui9;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (_cache == null || _cacheSize != Size)
            {
                if (_cache != null) { _cache.Dispose(); }
                _cache = Bake(Size);
                _cacheSize = Size;
            }
            e.Graphics.DrawImageUnscaled(_cache, 0, 0);
        }

        private static Bitmap Bake(Size size)
        {
            int w = Math.Max(1, size.Width), h = Math.Max(1, size.Height);
            Bitmap bmp = new Bitmap(w, h);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Kx9.Frame);

                // 拉丝铝外框
                Rectangle outer = new Rectangle(0, 0, w, h);
                using (LinearGradientBrush lb = new LinearGradientBrush(outer, Kx9.Frame, Kx9.FrameDark, 90f))
                {
                    g.FillRectangle(lb, outer);
                }
                using (Pen hl = new Pen(Color.FromArgb(210, 210, 196)))
                {
                    g.DrawLine(hl, 1, 1, w - 2, 1);
                    g.DrawLine(hl, 1, 1, 1, h - 2);
                }
                using (Pen sh = new Pen(Color.FromArgb(60, 60, 50)))
                {
                    g.DrawLine(sh, 1, h - 2, w - 2, h - 2);
                    g.DrawLine(sh, w - 2, 1, w - 2, h - 2);
                }

                // 内面板（卡其搪瓷）
                Rectangle inner = new Rectangle(4, 4, w - 8, h - 8);
                using (LinearGradientBrush pb = new LinearGradientBrush(inner, Kx9.PanelLight, Kx9.PanelDark, 70f))
                {
                    g.FillRectangle(pb, inner);
                }
                // 细微纹理与污渍（固定种子，保证同一尺寸每次一致）
                Random rnd = new Random(9173);
                for (int i = 0; i < 260; i++)
                {
                    int x = rnd.Next(inner.Left, inner.Right);
                    int y = rnd.Next(inner.Top, inner.Bottom);
                    int a = rnd.Next(6, 18);
                    using (SolidBrush sb = new SolidBrush(Color.FromArgb(a, 60, 56, 36)))
                    {
                        g.FillRectangle(sb, x, y, rnd.Next(1, 4), 1);
                    }
                }
                // 内阴影（面板凹陷）
                using (Pen edge = new Pen(Color.FromArgb(90, 50, 46, 28)))
                {
                    g.DrawRectangle(edge, inner.X, inner.Y, inner.Width - 1, inner.Height - 1);
                }
                using (Pen lightEdge = new Pen(Color.FromArgb(80, 230, 222, 180)))
                {
                    g.DrawLine(lightEdge, inner.X + 1, inner.Bottom - 1, inner.Right - 1, inner.Bottom - 1);
                }
                // 四角螺丝
                DrawScrew(g, new Point(9, 9));
                DrawScrew(g, new Point(w - 10, 9));
                DrawScrew(g, new Point(9, h - 10));
                DrawScrew(g, new Point(w - 10, h - 10));
            }
            return bmp;
        }

        private static void DrawScrew(Graphics g, Point p)
        {
            Rectangle r = new Rectangle(p.X - 3, p.Y - 3, 7, 7);
            using (LinearGradientBrush b = new LinearGradientBrush(r, Color.FromArgb(180, 180, 166), Color.FromArgb(90, 90, 78), 45f))
            {
                g.FillEllipse(b, r);
            }
            using (Pen slot = new Pen(Color.FromArgb(60, 60, 50)))
            {
                g.DrawLine(slot, p.X - 2, p.Y, p.X + 2, p.Y);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Title.Length > 0)
            {
                Kx9.Tracked(e.Graphics, Title, Kx9.Stencil9, Kx9.Stencil, new Point(13, 5), 1);
            }
            if (RightNote.Length > 0)
            {
                Size sz = Kx9.TrackedSize(e.Graphics, RightNote, Kx9.Stencil8, 1);
                Kx9.Tracked(e.Graphics, RightNote, Kx9.Stencil8, Kx9.Stencil,
                    new Point(Width - sz.Width - 12, 6), 1);
            }
            base.OnPaint(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _cache != null) { _cache.Dispose(); _cache = null; }
            base.Dispose(disposing);
        }
    }

    // ------------------------------------------------------------------
    //  液晶显示窗：深绿黑底 + 扫描线 + 荧光字；可承载子控件
    // ------------------------------------------------------------------
    internal sealed class KxDisplay : Panel
    {
        public string Caption = "";
        public string RightTop = "";
        public bool LampOn;
        public string LampText = "";

        public KxDisplay()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Kx9.Display;
            Font = Kx9.Ui8;
            Padding = new Padding(8, 6, 8, 6);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle rc = ClientRectangle;
            g.Clear(Kx9.Display);
            // 玻璃内阴影
            using (LinearGradientBrush b = new LinearGradientBrush(
                       new Rectangle(0, 0, Math.Max(1, rc.Width), Math.Max(1, rc.Height / 2)),
                       Color.FromArgb(46, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90f))
            {
                g.FillRectangle(b, 0, 0, rc.Width, rc.Height / 2);
            }
            // 扫描线
            using (Pen scan = new Pen(Color.FromArgb(14, 0, 0, 0)))
            {
                for (int y = 1; y < rc.Height; y += 3) { g.DrawLine(scan, 0, y, rc.Width, y); }
            }
            using (Pen edge = new Pen(Kx9.DisplayEdge))
            {
                g.DrawRectangle(edge, 0, 0, rc.Width - 1, rc.Height - 1);
            }
            using (Pen hl = new Pen(Color.FromArgb(50, 210, 220, 170)))
            {
                g.DrawLine(hl, 1, 1, rc.Width - 2, 1);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (Caption.Length > 0)
            {
                TextRenderer.DrawText(g, Caption, Kx9.Stencil8, new Point(8, 4), Kx9.DisplayMuted,
                    TextFormatFlags.NoPrefix);
            }
            if (RightTop.Length > 0)
            {
                Size sz = TextRenderer.MeasureText(g, RightTop, Kx9.Stencil8);
                TextRenderer.DrawText(g, RightTop, Kx9.Stencil8,
                    new Point(Width - sz.Width - 8, 4), Kx9.DisplayMuted, TextFormatFlags.NoPrefix);
            }
            // 指示灯 + 文字（右下角）
            int lx = Width - 16;
            int ly = Height - 13;
            if (LampText.Length > 0)
            {
                Size sz = TextRenderer.MeasureText(g, LampText, Kx9.Stencil8);
                TextRenderer.DrawText(g, LampText, Kx9.Stencil8,
                    new Point(lx - sz.Width - 6, ly - 7), Kx9.DisplayMuted, TextFormatFlags.NoPrefix);
            }
            KxLamp.PaintLamp(g, new Rectangle(lx - 4, ly - 4, 8, 8), LampOn, Kx9.Lamp);
            base.OnPaint(e);
        }
    }

    // ------------------------------------------------------------------
    //  键帽：塑料键 / 琥珀键 / 红色大键 / 分段键
    // ------------------------------------------------------------------
    internal enum KxKeyKind { Plastic, Amber, Red, Segment }

    internal sealed class KxButton : Button
    {
        public KxKeyKind Kind = KxKeyKind.Plastic;
        public bool Active;
        private bool _down;

        public KxButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Font = Kx9.Ui9;
            ForeColor = Kx9.KeyText;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            _down = true;
            Invalidate();
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _down = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_down) { _down = false; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            Invalidate();
            base.OnTextChanged(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = ClientRectangle;
            if (r.Width < 4 || r.Height < 4) { return; }
            Rectangle body = new Rectangle(1, 1, r.Width - 2, r.Height - 2);

            Color top, bottom, text;
            switch (Kind)
            {
                case KxKeyKind.Amber:
                    top = Color.FromArgb(226, 214, 172); bottom = Color.FromArgb(186, 172, 128); text = Kx9.PanelText;
                    break;
                case KxKeyKind.Red:
                    top = Kx9.PlayRed; bottom = Kx9.RedDark; text = Color.FromArgb(255, 240, 220);
                    break;
                case KxKeyKind.Segment:
                    if (Active) { top = Color.FromArgb(222, 212, 172); bottom = Color.FromArgb(182, 170, 128); text = Kx9.PanelText; }
                    else { top = Kx9.KeyLight; bottom = Kx9.KeyDark; text = Kx9.KeyText; }
                    break;
                default:
                    top = Kx9.KeyLight; bottom = Kx9.KeyDark; text = Kx9.KeyText;
                    break;
            }
            if (!Enabled)
            {
                top = Color.FromArgb(64, 68, 58);
                bottom = Color.FromArgb(44, 48, 40);
                text = Color.FromArgb(112, 116, 98);
            }
            int press = (_down && Enabled) ? 1 : 0;
            Rectangle face = new Rectangle(body.X, body.Y + press, body.Width, body.Height - 1);

            using (LinearGradientBrush lb = new LinearGradientBrush(
                       new Rectangle(face.X, face.Y, face.Width, Math.Max(2, face.Height)),
                       top, bottom, 90f))
            {
                Kx9.FillRound(g, face, 3, lb);
            }
            using (Pen border = new Pen(Enabled ? Kx9.KeyDark : Color.FromArgb(30, 32, 26)))
            {
                Kx9.DrawRound(g, face, 3, border);
            }
            using (Pen hl = new Pen(Color.FromArgb(Enabled ? 90 : 30, 255, 255, 230)))
            {
                g.DrawLine(hl, face.X + 2, face.Y + 1, face.Right - 3, face.Y + 1);
            }

            // 文本（刻字：先画深色阴影，再画正文；按下时整体下移 1px）
            Rectangle tr = new Rectangle(face.X + 2, face.Y + press, face.Width - 4, face.Height);
            Kx9.CenterText(g, Text, Font, Color.FromArgb(110, 0, 0, 0),
                new Rectangle(tr.X + 1, tr.Y + 1, tr.Width, tr.Height));
            Kx9.CenterText(g, Text, Font, text, tr);

            if (Focused)
            {
                using (Pen fp = new Pen(Color.FromArgb(120, Kx9.Amber)))
                {
                    Kx9.DrawRound(g, new Rectangle(face.X + 1, face.Y + 1, face.Width - 3, face.Height - 3), 3, fp);
                }
            }
        }
    }

    // ------------------------------------------------------------------
    //  胶木旋钮（可交互：上下拖动改变值；不可交互时仅作装饰）
    // ------------------------------------------------------------------
    internal sealed class KxKnob : Control
    {
        public string Caption = "";
        public bool Interactive;
        public event EventHandler ValueCommitted;

        private double _value = 0.5;
        private bool _dragging;
        private int _dragY;
        private double _dragStart;

        public KxKnob()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Kx9.Stencil8;
            Cursor = Cursors.Default;
        }

        public double Value
        {
            get { return _value; }
            set
            {
                double v = value;
                if (double.IsNaN(v) || double.IsInfinity(v)) { v = 0; }
                if (v < 0) { v = 0; }
                if (v > 1) { v = 1; }
                if (Math.Abs(v - _value) < 1e-9) { return; }
                _value = v;
                Invalidate();
            }
        }

        public void SetValueSilent(double v) { Value = v; }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (Interactive && e.Button == MouseButtons.Left)
            {
                _dragging = true;
                _dragY = e.Y;
                _dragStart = _value;
                Capture = true;
                Cursor = Cursors.SizeNS;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_dragging)
            {
                double v = _dragStart + (_dragY - e.Y) / 120.0;
                Value = v;
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_dragging)
            {
                _dragging = false;
                Capture = false;
                Cursor = Interactive ? Cursors.Hand : Cursors.Default;
                EventHandler h = ValueCommitted;
                if (h != null) { h(this, EventArgs.Empty); }
            }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int capH = Caption.Length > 0 ? 18 : 0;
            int side = Math.Min(Width, Height - capH) - 10;
            if (side < 12) { return; }
            Rectangle area = new Rectangle((Width - side) / 2, 5, side, side);
            Point center = new Point(area.X + area.Width / 2, area.Y + area.Height / 2);
            int radius = side / 2;

            // 刻度
            double start = -135, sweep = 270;
            int ticks = 11;
            for (int i = 0; i < ticks; i++)
            {
                double ang = (start + sweep * i / (ticks - 1)) * Math.PI / 180.0;
                int r1 = radius + 4;
                int r2 = radius + (i % 5 == 0 ? 9 : 6);
                int x1 = center.X + (int)Math.Round(Math.Cos(ang) * r1);
                int y1 = center.Y + (int)Math.Round(Math.Sin(ang) * r1);
                int x2 = center.X + (int)Math.Round(Math.Cos(ang) * r2);
                int y2 = center.Y + (int)Math.Round(Math.Sin(ang) * r2);
                using (Pen tp = new Pen(i % 5 == 0 ? Kx9.Stencil : Color.FromArgb(120, Kx9.Stencil)))
                {
                    g.DrawLine(tp, x1, y1, x2, y2);
                }
            }

            // 旋钮底影
            Rectangle shadow = new Rectangle(area.X + 2, area.Y + 3, area.Width, area.Height);
            using (SolidBrush sb = new SolidBrush(Color.FromArgb(60, 20, 20, 10)))
            {
                g.FillEllipse(sb, shadow);
            }

            // 胶木本体
            Rectangle body = new Rectangle(area.X, area.Y, area.Width - 2, area.Height - 2);
            using (LinearGradientBrush lb = new LinearGradientBrush(
                       new Rectangle(body.X - 4, body.Y - 4, body.Width + 8, body.Height + 8),
                       Color.FromArgb(96, 54, 38), Color.FromArgb(36, 18, 12), 55f))
            {
                g.FillEllipse(lb, body);
            }
            // 边缘滚花
            for (int i = 0; i < 60; i++)
            {
                double ang = i * Math.PI * 2 / 60;
                int x1 = body.X + body.Width / 2 + (int)Math.Round(Math.Cos(ang) * (body.Width / 2 - 3));
                int y1 = body.Y + body.Height / 2 + (int)Math.Round(Math.Sin(ang) * (body.Height / 2 - 3));
                int x2 = body.X + body.Width / 2 + (int)Math.Round(Math.Cos(ang) * (body.Width / 2 - 1));
                int y2 = body.Y + body.Height / 2 + (int)Math.Round(Math.Sin(ang) * (body.Height / 2 - 1));
                using (Pen rp = new Pen(Color.FromArgb(70, 20, 10, 6)))
                {
                    g.DrawLine(rp, x1, y1, x2, y2);
                }
            }
            // 内圈
            Rectangle inner = new Rectangle(body.X + 5, body.Y + 5, body.Width - 10, body.Height - 10);
            using (LinearGradientBrush lb2 = new LinearGradientBrush(
                       new Rectangle(inner.X, inner.Y, Math.Max(2, inner.Width), Math.Max(2, inner.Height)),
                       Color.FromArgb(84, 46, 32), Color.FromArgb(30, 14, 10), 60f))
            {
                g.FillEllipse(lb2, inner);
            }
            // 清漆高光
            using (LinearGradientBrush gloss = new LinearGradientBrush(
                       new Rectangle(body.X, body.Y, Math.Max(2, body.Width), Math.Max(2, body.Height / 2)),
                       Color.FromArgb(90, 255, 245, 225), Color.FromArgb(0, 255, 245, 225), 90f))
            {
                g.FillEllipse(gloss, body);
            }
            // 指针
            double pa = (start + sweep * _value) * Math.PI / 180.0;
            int px = center.X + (int)Math.Round(Math.Cos(pa) * (radius - 9));
            int py = center.Y + (int)Math.Round(Math.Sin(pa) * (radius - 9));
            using (Pen pp = new Pen(Color.FromArgb(238, 226, 190), 2f))
            {
                g.DrawLine(pp, center.X, center.Y, px, py);
            }
            using (SolidBrush cap = new SolidBrush(Color.FromArgb(50, 26, 18)))
            {
                g.FillEllipse(cap, center.X - 3, center.Y - 3, 6, 6);
            }

            if (capH > 0)
            {
                Kx9.CenterText(g, Caption, Font, Kx9.Stencil,
                    new Rectangle(0, Height - capH, Width, capH));
            }
        }
    }

    // ------------------------------------------------------------------
    //  VU 表：奶白表盘 + 弧线刻度 + 红色区 + 指针（包络驱动）
    // ------------------------------------------------------------------
    internal sealed class VuMeter : Control
    {
        public string Title = "VU";
        private double _target;
        private double _shown;
        private double _offset;

        public VuMeter()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Kx9.Stencil8;
        }

        public double Offset { get { return _offset; } set { _offset = value; } }

        public void SetTarget(double level) { _target = level; }

        /// <summary>每帧推进指针弹道：上升快、回落慢。</summary>
        public void Advance()
        {
            double t = _target;
            if (t > _shown) { _shown += (t - _shown) * 0.55; }
            else { _shown += (t - _shown) * 0.16; }
            if (_shown < 0) { _shown = 0; }
            if (_shown > 1) { _shown = 1; }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rc = ClientRectangle;
            if (rc.Width < 20 || rc.Height < 20) { return; }
            Rectangle face = new Rectangle(1, 1, rc.Width - 2, rc.Height - 2);

            using (LinearGradientBrush lb = new LinearGradientBrush(face,
                       Color.FromArgb(238, 230, 198), Color.FromArgb(196, 186, 150), 90f))
            {
                g.FillRectangle(lb, face);
            }
            using (Pen border = new Pen(Color.FromArgb(70, 66, 48)))
            {
                g.DrawRectangle(border, face);
            }

            int pivotX = face.X + face.Width / 2;
            int pivotY = face.Bottom - 6;
            int radius = Math.Min(face.Width / 2 - 8, face.Height - 22);
            if (radius < 10) { radius = 10; }
            double start = -160, sweep = 140;   // 度（屏幕坐标，向右为 0°）

            // 刻度弧
            for (int i = 0; i <= 10; i++)
            {
                double a = (start + sweep * i / 10.0) * Math.PI / 180.0;
                bool red = i >= 8;
                using (Pen tp = new Pen(red ? Color.FromArgb(170, 40, 30) : Color.FromArgb(60, 58, 44),
                                        i % 5 == 0 ? 1.6f : 1f))
                {
                    g.DrawLine(tp,
                        pivotX + (float)Math.Cos(a) * (radius - 4), pivotY + (float)Math.Sin(a) * (radius - 4),
                        pivotX + (float)Math.Cos(a) * radius, pivotY + (float)Math.Sin(a) * radius);
                }
            }
            // 红色区弧
            using (Pen redArc = new Pen(Color.FromArgb(150, 40, 30), 2f))
            {
                float a0 = (float)(start + sweep * 0.8), a1 = (float)(start + sweep);
                g.DrawArc(redArc, pivotX - radius, pivotY - radius, radius * 2, radius * 2, a0, a1 - a0);
            }

            // 指针
            double na = (start + sweep * _shown) * Math.PI / 180.0;
            using (Pen needle = new Pen(Color.FromArgb(40, 34, 26), 1.6f))
            {
                g.DrawLine(needle, pivotX, pivotY,
                    pivotX + (float)Math.Cos(na) * (radius - 2), pivotY + (float)Math.Sin(na) * (radius - 2));
            }
            using (SolidBrush hub = new SolidBrush(Color.FromArgb(50, 44, 32)))
            {
                g.FillEllipse(hub, pivotX - 3, pivotY - 3, 6, 6);
            }

            // 玻璃反光
            using (LinearGradientBrush glass = new LinearGradientBrush(
                       new Rectangle(face.X, face.Y, Math.Max(2, face.Width), Math.Max(2, face.Height / 2)),
                       Color.FromArgb(46, 255, 255, 240), Color.FromArgb(0, 255, 255, 240), 100f))
            {
                g.FillRectangle(glass, face.X, face.Y, face.Width, face.Height / 2);
            }

            TextRenderer.DrawText(g, Title, Font, new Point(face.X + 4, face.Y + 2), Color.FromArgb(60, 56, 40),
                TextFormatFlags.NoPrefix);
        }
    }

    // ------------------------------------------------------------------
    //  喇叭罩：漆圈 + 六角穿孔钢网
    // ------------------------------------------------------------------
    internal sealed class SpeakerGrille : Control
    {
        private Bitmap _cache;
        private Size _cacheSize;

        public SpeakerGrille()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_cache == null || _cacheSize != Size)
            {
                if (_cache != null) { _cache.Dispose(); }
                _cache = Bake(Size);
                _cacheSize = Size;
            }
            e.Graphics.DrawImageUnscaled(_cache, 0, 0);
        }

        private static Bitmap Bake(Size size)
        {
            int w = Math.Max(4, size.Width), h = Math.Max(4, size.Height);
            Bitmap bmp = new Bitmap(w, h);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                int cx = w / 2, cy = h / 2;
                int outer = Math.Min(w, h) / 2 - 1;
                int ring = Math.Max(6, outer / 9);
                int mesh = outer - ring;

                // 漆圈（军绿）
                using (LinearGradientBrush lb = new LinearGradientBrush(
                           new Rectangle(cx - outer, cy - outer, outer * 2, outer * 2),
                           Color.FromArgb(120, 128, 104), Color.FromArgb(44, 50, 38), 55f))
                {
                    g.FillEllipse(lb, cx - outer, cy - outer, outer * 2, outer * 2);
                }
                using (Pen hl = new Pen(Color.FromArgb(120, 200, 204, 170)))
                {
                    g.DrawArc(hl, cx - outer + 1, cy - outer + 1, outer * 2 - 2, outer * 2 - 2, 190, 120);
                }
                // 钢网底
                Rectangle mr = new Rectangle(cx - mesh, cy - mesh, mesh * 2, mesh * 2);
                using (LinearGradientBrush mb = new LinearGradientBrush(mr,
                           Color.FromArgb(42, 44, 36), Color.FromArgb(14, 16, 12), 60f))
                {
                    g.FillEllipse(mb, mr);
                }
                // 穿孔
                for (int r = 4; r < mesh - 2; r += 5)
                {
                    double step = Math.Max(6.0, 5.0 / Math.Max(0.2, r / 40.0));
                    for (double a = 0; a < 360; a += step)
                    {
                        double rad = a * Math.PI / 180.0;
                        int x = cx + (int)Math.Round(Math.Cos(rad) * r);
                        int y = cy + (int)Math.Round(Math.Sin(rad) * r);
                        using (SolidBrush hole = new SolidBrush(Color.FromArgb(220, 8, 10, 8)))
                        {
                            g.FillEllipse(hole, x - 1, y - 1, 2.4f, 2.4f);
                        }
                        using (Pen rim = new Pen(Color.FromArgb(60, 150, 154, 120)))
                        {
                            g.DrawArc(rim, x - 1, y - 1, 2.4f, 2.4f, 200, 120);
                        }
                    }
                }
                // 中心铭牌
                using (SolidBrush hub = new SolidBrush(Color.FromArgb(30, 32, 26)))
                {
                    g.FillEllipse(hub, cx - ring / 2, cy - ring / 2, ring, ring);
                }
            }
            return bmp;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _cache != null) { _cache.Dispose(); _cache = null; }
            base.Dispose(disposing);
        }
    }

    // ------------------------------------------------------------------
    //  金属铭牌：拉丝底 + 刻字
    // ------------------------------------------------------------------
    internal sealed class KxPlate : Control
    {
        public string[] Lines = new string[0];

        public KxPlate()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Kx9.Stencil8;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rc = new Rectangle(0, 0, Width - 1, Height - 1);
            using (LinearGradientBrush lb = new LinearGradientBrush(
                       new Rectangle(0, 0, Math.Max(2, Width), Math.Max(2, Height)),
                       Color.FromArgb(196, 194, 178), Color.FromArgb(140, 138, 122), 90f))
            {
                g.FillRectangle(lb, rc);
            }
            using (Pen border = new Pen(Color.FromArgb(84, 82, 70)))
            {
                g.DrawRectangle(border, rc);
            }
            int y = 3;
            for (int i = 0; i < Lines.Length; i++)
            {
                Kx9.CenterText(g, Lines[i], Font, Color.FromArgb(56, 56, 44),
                    new Rectangle(2, y, Width - 4, 13));
                y += 13;
            }
        }
    }

    // ------------------------------------------------------------------
    //  拨杆开关（自绘 CheckBox：轨道 + 滑块，保留 Checked/Enabled API）
    // ------------------------------------------------------------------
    internal sealed class KxToggle : CheckBox
    {
        public KxToggle()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            AutoSize = false;
        }

        protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int tw = 30, th = 14;
            int ty = Math.Max(0, (Height - th) / 2);
            Rectangle track = new Rectangle(1, ty, tw, th);
            Color fill = Checked
                ? (Enabled ? Kx9.Amber : Color.FromArgb(120, 110, 80))
                : Color.FromArgb(52, 56, 43);
            using (GraphicsPath p = Kx9.Round(track, th / 2))
            using (SolidBrush b = new SolidBrush(fill))
            {
                g.FillPath(b, p);
            }
            using (Pen border = new Pen(Color.FromArgb(28, 30, 22)))
            {
                Kx9.DrawRound(g, track, th / 2, border);
            }
            int kd = th - 4;
            int kx = Checked ? track.Right - kd - 2 : track.X + 2;
            using (LinearGradientBrush kb = new LinearGradientBrush(
                       new Rectangle(kx, ty + 2, kd, kd),
                       Color.FromArgb(240, 236, 210), Color.FromArgb(158, 152, 118), 90f))
            {
                g.FillEllipse(kb, kx, ty + 2, kd, kd);
            }
            Rectangle tr = new Rectangle(tw + 6, 0, Math.Max(0, Width - tw - 6), Height);
            TextRenderer.DrawText(g, Text, Font, tr,
                Enabled ? Kx9.PanelText : Color.FromArgb(130, 126, 100),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    // ------------------------------------------------------------------
    //  无边框窗体根面板：标题区可拖动、边缘可缩放
    //  子控件里的 WM_NCHITTEST 结果不足以驱动顶层窗口，因此在按下时
    //  主动向窗体发送 WM_NCLBUTTONDOWN（HTCAPTION / HTLEFT …）。
    // ------------------------------------------------------------------
    internal sealed class KxRoot : Panel
    {
        public int CaptionHeight = 56;
        public int ResizeEdge = 6;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        private const int WM_NCLBUTTONDOWN = 0x00A1;

        /// <summary>把客户区坐标转换为非客户区命中码（1=客户区）。</summary>
        public int HitTest(Point p)
        {
            bool left = p.X < ResizeEdge;
            bool right = p.X >= ClientSize.Width - ResizeEdge;
            bool top = p.Y < ResizeEdge;
            bool bottom = p.Y >= ClientSize.Height - ResizeEdge;
            if (top && left) { return 13; }      // HTTOPLEFT
            if (top && right) { return 14; }     // HTTOPRIGHT
            if (bottom && left) { return 16; }   // HTBOTTOMLEFT
            if (bottom && right) { return 17; }  // HTBOTTOMRIGHT
            if (left) { return 10; }             // HTLEFT
            if (right) { return 11; }            // HTRIGHT
            if (top) { return 12; }              // HTTOP
            if (bottom) { return 15; }           // HTBOTTOM
            if (p.Y >= 0 && p.Y < CaptionHeight) { return 2; }  // HTCAPTION
            return 1;                           // HTCLIENT
        }

        private bool BeginSystemDrag(Point client)
        {
            int hit = HitTest(client);
            if (hit == 1) { return false; }
            Form f = FindForm();
            if (f == null) { return false; }
            Point sp = PointToScreen(client);
            IntPtr lp = (IntPtr)((sp.Y << 16) | (sp.X & 0xFFFF));
            ReleaseCapture();
            SendMessage(f.Handle, WM_NCLBUTTONDOWN, (IntPtr)hit, lp);
            return true;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && BeginSystemDrag(e.Location)) { return; }
            base.OnMouseDown(e);
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            Point p = PointToClient(MousePosition);
            if (p.Y >= 0 && p.Y < CaptionHeight && HitTest(p) == 2)
            {
                Form f = FindForm();
                MainForm mf = f as MainForm;
                if (mf != null) { mf.ProbeToggleMaximize(); return; }
            }
            base.OnDoubleClick(e);
        }
    }

    // ------------------------------------------------------------------
    //  指示灯
    // ------------------------------------------------------------------
    internal sealed class KxLamp : Control
    {
        public bool On;
        public Color LampColor = Kx9.Lamp;
        public string Caption = "";

        public KxLamp()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Kx9.Stencil8;
        }

        public static void PaintLamp(Graphics g, Rectangle r, bool on, Color color)
        {
            if (on)
            {
                using (SolidBrush glow = new SolidBrush(Color.FromArgb(70, color)))
                {
                    g.FillEllipse(glow, r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6);
                }
            }
            using (SolidBrush b = new SolidBrush(on ? color : Color.FromArgb(66, 66, 52)))
            {
                g.FillEllipse(b, r);
            }
            using (Pen p = new Pen(Color.FromArgb(on ? 240 : 90, 20, 20, 14)))
            {
                g.DrawEllipse(p, r);
            }
            using (SolidBrush hl = new SolidBrush(Color.FromArgb(on ? 160 : 40, 255, 255, 240)))
            {
                g.FillEllipse(hl, r.X + 1, r.Y + 1, Math.Max(1, r.Width / 3), Math.Max(1, r.Height / 3));
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int capH = Caption.Length > 0 ? 13 : 0;
            int d = Math.Min(Width, Height - capH) - 3;
            if (d < 3) { d = 3; }
            Rectangle r = new Rectangle((Width - d) / 2, 1, d, d);
            PaintLamp(e.Graphics, r, On, LampColor);
            if (capH > 0)
            {
                Kx9.CenterText(e.Graphics, Caption, Font, On ? Kx9.Stencil : Color.FromArgb(110, 106, 82),
                    new Rectangle(0, Height - capH, Width, capH));
            }
        }
    }
}
