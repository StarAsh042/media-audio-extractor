using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace MediaAudioExtractor
{
    // ------------------------------------------------------------------
    //  单画布：整个 KX-9 机壳只有这一个自绘 HWND，
    //  鼠标事件按命中区域表路由给主窗体（见 MainForm.Kx9Ui.cs）。
    //  画布本身可滚动：窗口小于内容最小尺寸时，绘制的面板与真实输入控件
    //  一起滚动（内容按虚拟坐标绘制，命中测试同样换算）。
    // ------------------------------------------------------------------
    internal sealed class KxCanvas : Panel
    {
        private readonly MainForm _owner;

        public KxCanvas(MainForm owner)
        {
            _owner = owner;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoScroll = true;
            BackColor = Kx9.Case;
        }

        protected override void OnPaint(PaintEventArgs e) { _owner.PaintMachine(e.Graphics, e.ClipRectangle); }
        protected override void OnMouseDown(MouseEventArgs e) { _owner.CanvasMouseDown(e); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { _owner.CanvasMouseMove(e); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _owner.CanvasMouseUp(e); base.OnMouseUp(e); }
        protected override void OnMouseLeave(EventArgs e) { _owner.CanvasMouseLeave(); base.OnMouseLeave(e); }
    }

    // ------------------------------------------------------------------
    //  日志框：去掉系统浅色滚动条后，用画布自绘滚动条；
    //  这里在滚动/滚轮/按键消息之后通知画布刷新滑块位置。
    // ------------------------------------------------------------------
    internal sealed class KxLogBox : TextBox
    {
        public Action Scrolled;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (Scrolled == null) { return; }
            int msg = m.Msg;
            if (msg == 0x0115 || msg == 0x020A || msg == 0x0100 || msg == 0x0101 || msg == 0x0102 ||
                msg == 0x00B1 || msg == 0x00B6)
            {
                Scrolled();
            }
        }
    }

    // ------------------------------------------------------------------
    //  数值框右侧的上下微调摇杆：覆盖系统 NumericUpDown 的白色箭头，
    //  由画布绘制成 LCD 风格；点击上半/下半各步进一次（状态仍走 NumericUpDown）。
    // ------------------------------------------------------------------
    internal sealed class KxRocker : Control
    {
        private readonly NumericUpDown _target;
        private int _pressed;   // 0 无，1 上，2 下
        private bool _hover;

        public KxRocker(NumericUpDown target)
        {
            _target = target;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Kx9.Display;
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle rc = ClientRectangle;
            if (rc.Width < 2 || rc.Height < 4) { return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool en = _target != null && _target.Enabled && Enabled;
            // 暗色阳极化小滚轮：上亮下暗的金属面 + 中缝压线
            using (LinearGradientBrush bg = new LinearGradientBrush(
                       new Rectangle(0, 0, Math.Max(2, rc.Width), Math.Max(2, rc.Height)),
                       en ? Color.FromArgb(70, 81, 88) : Color.FromArgb(42, 49, 53),
                       en ? Color.FromArgb(31, 38, 42) : Color.FromArgb(27, 33, 36), 90f))
            {
                g.FillRectangle(bg, rc);
            }
            using (Pen groove = new Pen(Kx9.WellEdge))
            {
                g.DrawLine(groove, 0, 0, 0, rc.Height - 1);
            }
            using (Pen hi = new Pen(Color.FromArgb(en ? 40 : 16, 255, 255, 255)))
            {
                g.DrawLine(hi, 1, 1, 1, rc.Height - 2);
                g.DrawLine(hi, 1, 0, rc.Width - 2, 0);
            }
            int half = rc.Height / 2;
            // 中缝：上沿压暗、下沿受光
            using (Pen sepD = new Pen(Color.FromArgb(120, 0, 0, 0)))
            {
                g.DrawLine(sepD, 1, half, rc.Width - 1, half);
            }
            using (Pen sepL = new Pen(Color.FromArgb(26, 255, 255, 255)))
            {
                g.DrawLine(sepL, 1, half + 1, rc.Width - 1, half + 1);
            }
            if (_pressed == 1 && en)
            {
                using (LinearGradientBrush b = new LinearGradientBrush(
                           new Rectangle(1, 0, Math.Max(2, rc.Width - 1), Math.Max(2, half)),
                           Color.FromArgb(96, Kx9.Amber), Color.FromArgb(34, Kx9.Amber), 90f))
                {
                    g.FillRectangle(b, 1, 0, rc.Width - 1, half);
                }
            }
            else if (_pressed == 2 && en)
            {
                using (LinearGradientBrush b = new LinearGradientBrush(
                           new Rectangle(1, half, Math.Max(2, rc.Width - 1), Math.Max(2, rc.Height - half)),
                           Color.FromArgb(96, Kx9.Amber), Color.FromArgb(34, Kx9.Amber), 90f))
                {
                    g.FillRectangle(b, 1, half, rc.Width - 1, rc.Height - half);
                }
            }
            int mx = rc.X + rc.Width / 2;
            int cy = rc.Y + rc.Height / 2;
            Color topC = !en ? Color.FromArgb(86, 98, 104)
                        : _pressed == 1 ? Kx9.AmberHot
                        : _hover ? Kx9.DisplayText : Color.FromArgb(160, 172, 178);
            Color botC = !en ? Color.FromArgb(86, 98, 104)
                        : _pressed == 2 ? Kx9.AmberHot
                        : _hover ? Kx9.DisplayText : Color.FromArgb(160, 172, 178);
            int tri = Math.Max(3, Math.Min(4, rc.Width / 4));
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(130, 0, 0, 0)))
            {
                g.FillPolygon(sh, new Point[] {
                    new Point(mx - tri, cy - 1), new Point(mx + tri, cy - 1), new Point(mx, cy - 5) });
                g.FillPolygon(sh, new Point[] {
                    new Point(mx - tri, cy + 3), new Point(mx + tri, cy + 3), new Point(mx, cy + 7) });
            }
            using (SolidBrush ab = new SolidBrush(topC))
            {
                g.FillPolygon(ab, new Point[] {
                    new Point(mx - tri, cy - 2), new Point(mx + tri, cy - 2), new Point(mx, cy - 6) });
            }
            using (SolidBrush ab = new SolidBrush(botC))
            {
                g.FillPolygon(ab, new Point[] {
                    new Point(mx - tri, cy + 2), new Point(mx + tri, cy + 2), new Point(mx, cy + 6) });
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || _target == null || !_target.Enabled || !Enabled) { return; }
            _pressed = e.Y < Height / 2 ? 1 : 2;
            if (_pressed == 1) { _target.UpButton(); } else { _target.DownButton(); }
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_pressed != 0) { _pressed = 0; Invalidate(); }
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            _pressed = 0;
            Invalidate();
        }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    }

    // ------------------------------------------------------------------
    //  KX-9 绘制库：静态材质（机壳/面板/铭牌/喇叭罩/走纸）与动态部件（键/旋钮/表/灯）
    //  光向统一：主光来自左上（冷白），右下有很弱的环境反弹光；
    //  材质全部用多层渐变 + 内阴影 + 高光 + 微纹理叠出实体感（PBR 风格）。
    // ------------------------------------------------------------------
    internal static class KxPaint
    {
        private static readonly Dictionary<string, Bitmap> _assets = new Dictionary<string, Bitmap>();
        private static readonly Dictionary<string, Bitmap> _matCache = new Dictionary<string, Bitmap>();
        private static TextureBrush _metalTex, _paperTex;
        private const int KeyPad = 4;
        private const int KnobPad = 12;

        // ---------------- 颜色/渐变/光照小工具 ----------------
        private static int Clamp255(int v) { return v < 0 ? 0 : (v > 255 ? 255 : v); }

        private static Color Shift(Color c, int d)
        {
            return Color.FromArgb(Clamp255(c.R + d), Clamp255(c.G + d), Clamp255(c.B + d));
        }

        private static Color WithA(Color c, int a)
        {
            return Color.FromArgb(Clamp255(a), c.R, c.G, c.B);
        }

        private static Color Mix(Color a, Color b, float t)
        {
            if (t < 0f) { t = 0f; }
            if (t > 1f) { t = 1f; }
            return Color.FromArgb(
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        private static Rectangle Grow(Rectangle r, int d)
        {
            return new Rectangle(r.X - d, r.Y - d, r.Width + d * 2, r.Height + d * 2);
        }

        private static LinearGradientBrush Grad(Rectangle r, Color[] colors, float[] pos, float angle)
        {
            int w = Math.Max(2, r.Width), h = Math.Max(2, r.Height);
            LinearGradientBrush b = new LinearGradientBrush(
                new Rectangle(r.X, r.Y, w, h), colors[0], colors[colors.Length - 1], angle);
            if (colors.Length > 2)
            {
                ColorBlend cb = new ColorBlend(colors.Length);
                cb.Colors = colors;
                cb.Positions = pos;
                b.InterpolationColors = cb;
            }
            return b;
        }

        private static void FillGrad(Graphics g, Rectangle r, int radius, Color[] colors, float[] pos, float angle)
        {
            if (r.Width <= 0 || r.Height <= 0) { return; }
            using (LinearGradientBrush b = Grad(r, colors, pos, angle))
            {
                if (radius > 0) { Kx9.FillRound(g, r, radius, b); }
                else { g.FillRectangle(b, r); }
            }
        }

        /// <summary>椭圆径向光斑：中心色按 positions/factors 向边缘色衰减。</summary>
        private static void Bloom(Graphics g, Rectangle r, Color center, Color edge,
                                  float[] pos, float[] factors)
        {
            BloomAt(g, r, new PointF(r.X + r.Width / 2f, r.Y + r.Height / 2f), center, edge, pos, factors);
        }

        private static void BloomAt(Graphics g, Rectangle r, PointF center, Color centerCol, Color edgeCol,
                                    float[] pos, float[] factors)
        {
            if (r.Width <= 0 || r.Height <= 0) { return; }
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(r);
                using (PathGradientBrush pg = new PathGradientBrush(p))
                {
                    pg.CenterPoint = center;
                    pg.CenterColor = centerCol;
                    pg.SurroundColors = new[] { edgeCol };
                    if (pos != null && factors != null)
                    {
                        int n = Math.Min(pos.Length, factors.Length);
                        if (n > 0)
                        {
                            // GDI+ 的 PathGradientBrush.Blend：position 0=中心、1=边界，
                            // 而 factor 0 取 CenterColor、1 取 SurroundColor，与调用方
                            // “factors=中心色占比（1=中心最亮、0=边缘透明）”约定相反，这里取反。
                            Blend bl = new Blend(n);
                            float[] np = new float[n];
                            float[] nf = new float[n];
                            for (int i = 0; i < n; i++)
                            {
                                np[i] = Math.Max(0f, Math.Min(1f, pos[i]));
                                nf[i] = 1f - Math.Max(0f, Math.Min(1f, factors[i]));
                            }
                            bl.Positions = np;
                            bl.Factors = nf;
                            pg.Blend = bl;
                        }
                    }
                    g.FillPath(pg, p);
                }
            }
        }

        // ---------------- 缓存位图内的亚像素平滑小字 ----------------
        private static readonly StringFormat InkFmt = MakeInkFmt();

        private static StringFormat MakeInkFmt()
        {
            StringFormat sf = (StringFormat)StringFormat.GenericTypographic.Clone();
            sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
            return sf;
        }

        /// <summary>在缓存位图上用 GDI+ 灰度抗锯齿画小字（GDI 合成粗体在深底/浅底小字号下容易糊）。</summary>
        private static void InkText(Graphics g, string text, Font font, Color color, float x, float y)
        {
            TextRenderingHint old = g.TextRenderingHint;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (SolidBrush b = new SolidBrush(color))
            {
                g.DrawString(text, font, b, x, y, InkFmt);
            }
            g.TextRenderingHint = old;
        }

        private static SizeF InkSize(Graphics g, string text, Font font)
        {
            TextRenderingHint old = g.TextRenderingHint;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            SizeF sz = g.MeasureString(text, font, 1000, InkFmt);
            g.TextRenderingHint = old;
            return sz;
        }

        private static void InkTextCenter(Graphics g, string text, Font font, Color color, RectangleF r)
        {
            TextRenderingHint old = g.TextRenderingHint;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (SolidBrush b = new SolidBrush(color))
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags |= StringFormatFlags.NoWrap;
                g.DrawString(text, font, b, r, sf);
            }
            g.TextRenderingHint = old;
        }

        private static readonly float[] Decay3 = { 0f, 0.55f, 1f };
        private static readonly float[] DecayF3 = { 1f, 0.42f, 0f };
        private static readonly float[] Decay4 = { 0f, 0.35f, 0.70f, 1f };
        private static readonly float[] DecayF4 = { 1f, 0.62f, 0.26f, 0f };
        private static readonly float[] Linear3 = { 0f, 0.55f, 1f };
        private static readonly float[] LinearF3 = { 1f, 0.45f, 0f };

        /// <summary>圆角内阴影：顶部/左侧压暗，右下带环境光反弹的轻微暗边。</summary>
        private static void InnerShade(Graphics g, Rectangle r, int radius, int depth, int alpha, bool bottom)
        {
            if (depth <= 0 || alpha <= 0 || r.Width < 4 || r.Height < 4) { return; }
            int d = Math.Min(depth, Math.Min(r.Width, r.Height) / 2);
            using (GraphicsPath p = Kx9.Round(r, radius))
            {
                GraphicsState st = g.Save();
                g.SetClip(p, CombineMode.Intersect);
                using (LinearGradientBrush b = new LinearGradientBrush(
                           new Rectangle(r.X, r.Y, Math.Max(2, r.Width), Math.Max(2, d)),
                           Color.FromArgb(alpha, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90f))
                {
                    g.FillRectangle(b, r.X, r.Y, r.Width, d);
                }
                using (LinearGradientBrush b = new LinearGradientBrush(
                           new Rectangle(r.X, r.Y, Math.Max(2, d), Math.Max(2, r.Height)),
                           Color.FromArgb(alpha * 3 / 4, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 0f))
                {
                    g.FillRectangle(b, r.X, r.Y, d, r.Height);
                }
                if (bottom)
                {
                    using (LinearGradientBrush b = new LinearGradientBrush(
                               new Rectangle(r.X, r.Bottom - d, Math.Max(2, r.Width), Math.Max(2, d)),
                               Color.FromArgb(0, 0, 0, 0), Color.FromArgb(alpha * 2 / 3, 0, 0, 0), 90f))
                    {
                        g.FillRectangle(b, r.X, r.Bottom - d, r.Width, d);
                    }
                    using (LinearGradientBrush b = new LinearGradientBrush(
                               new Rectangle(r.Right - d, r.Y, Math.Max(2, d), Math.Max(2, r.Height)),
                               Color.FromArgb(0, 0, 0, 0), Color.FromArgb(alpha / 2, 0, 0, 0), 0f))
                    {
                        g.FillRectangle(b, r.Right - d, r.Y, d, r.Height);
                    }
                }
                g.Restore(st);
            }
        }

        /// <summary>受光面上沿的 1px 渐变高光线（左亮右淡）。</summary>
        private static void TopLine(Graphics g, Rectangle r, int radius, int y, int aLeft, int aRight)
        {
            int x1 = r.X + radius, x2 = r.Right - radius;
            if (x2 - x1 < 2) { return; }
            if (aLeft < 0) { aLeft = 0; }
            if (aRight < 0) { aRight = 0; }
            if (aLeft > 255) { aLeft = 255; }
            if (aRight > 255) { aRight = 255; }
            using (LinearGradientBrush b = new LinearGradientBrush(
                       new Rectangle(x1, y, Math.Max(2, x2 - x1), 2),
                       Color.FromArgb(aLeft, 255, 255, 255), Color.FromArgb(aRight, 255, 255, 255), 0f))
            using (Pen p = new Pen(b, 1f))
            {
                g.DrawLine(p, x1, y, x2 - 1, y);
            }
        }

        /// <summary>底部环境反弹光：很淡的冷色/暖色边线。</summary>
        private static void BottomLine(Graphics g, Rectangle r, int radius, int y, int aLeft, int aRight, Color c)
        {
            int x1 = r.X + radius, x2 = r.Right - radius;
            if (x2 - x1 < 2) { return; }
            if (aLeft < 0) { aLeft = 0; }
            if (aRight < 0) { aRight = 0; }
            using (LinearGradientBrush b = new LinearGradientBrush(
                       new Rectangle(x1, y, Math.Max(2, x2 - x1), 2),
                       Color.FromArgb(Clamp255(aLeft), c.R, c.G, c.B),
                       Color.FromArgb(Clamp255(aRight), c.R, c.G, c.B), 0f))
            using (Pen p = new Pen(b, 1f))
            {
                g.DrawLine(p, x1, y, x2 - 1, y);
            }
        }

        private static void LeftLine(Graphics g, Rectangle r, int radius, int x, int y0, int y1, int aTop, int aBot, Color c)
        {
            if (y1 - y0 < 2) { return; }
            using (LinearGradientBrush b = new LinearGradientBrush(
                       new Rectangle(x, y0, 2, Math.Max(2, y1 - y0)),
                       Color.FromArgb(Clamp255(aTop), c.R, c.G, c.B),
                       Color.FromArgb(Clamp255(aBot), c.R, c.G, c.B), 90f))
            using (Pen p = new Pen(b, 1f))
            {
                g.DrawLine(p, x, y0, x, y1 - 1);
            }
        }

        // ---------------- 内嵌材质资源 / 程序化回落 ----------------
        private static Bitmap LoadAsset(string name)
        {
            Bitmap bmp;
            if (_assets.TryGetValue(name, out bmp)) { return bmp; }
            bmp = null;
            try
            {
                using (System.IO.Stream st = typeof(KxPaint).Assembly.GetManifestResourceStream("ui/" + name + ".png"))
                {
                    if (st != null)
                    {
                        using (Image img = Image.FromStream(st)) { bmp = new Bitmap(img); }
                    }
                }
            }
            catch (Exception) { bmp = null; }
            _assets[name] = bmp;
            return bmp;
        }

        /// <summary>离线烘焙贴图缺失时的程序化回落（同样平铺无缝）。</summary>
        private static Bitmap FallbackTile(bool paper)
        {
            int n = 96;
            Bitmap bmp = new Bitmap(n, n, PixelFormat.Format32bppArgb);
            Random rnd = new Random(paper ? 5150 : 8086);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                for (int i = 0; i < (paper ? 220 : 320); i++)
                {
                    int x = rnd.Next(n), y = rnd.Next(n), len = rnd.Next(3, 22);
                    bool light = rnd.NextDouble() < (paper ? 0.45 : 0.54);
                    Color c = paper
                        ? (light ? Color.FromArgb(rnd.Next(10, 28), 255, 250, 236) : Color.FromArgb(rnd.Next(8, 22), 108, 88, 58))
                        : (light ? Color.FromArgb(rnd.Next(8, 26), 240, 246, 250) : Color.FromArgb(rnd.Next(8, 24), 0, 0, 0));
                    using (Pen p = new Pen(c, 1f))
                    {
                        g.DrawLine(p, x, y, x + len, y + (paper ? rnd.Next(-1, 2) : 0));
                    }
                }
            }
            return bmp;
        }

        private static TextureBrush MetalTex()
        {
            if (_metalTex != null) { return _metalTex; }
            Bitmap bmp = LoadAsset("metal-grain");
            if (bmp == null) { bmp = FallbackTile(false); }
            _metalTex = new TextureBrush(bmp, WrapMode.Tile);
            return _metalTex;
        }

        private static TextureBrush PaperTex()
        {
            if (_paperTex != null) { return _paperTex; }
            Bitmap bmp = LoadAsset("paper-fiber");
            if (bmp == null) { bmp = FallbackTile(true); }
            _paperTex = new TextureBrush(bmp, WrapMode.Tile);
            return _paperTex;
        }

        internal static void MetalTexture(Graphics g, Rectangle r)
        {
            g.FillRectangle(MetalTex(), r);
        }

        internal static void PaperTexture(Graphics g, Rectangle r)
        {
            g.FillRectangle(PaperTex(), r);
        }

        // ---------------- 机壳 ----------------
        public static void Case(Graphics g, Size size)
        {
            int w = Math.Max(1, size.Width), h = Math.Max(1, size.Height);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rc = new Rectangle(0, 0, w, h);
            // 深枪灰铸铝机壳：左上受光 → 中段 → 右下暗部
            FillGrad(g, rc, 0,
                new[] { Color.FromArgb(66, 75, 80), Color.FromArgb(56, 64, 69),
                        Color.FromArgb(45, 52, 57), Color.FromArgb(35, 41, 45) },
                new[] { 0f, 0.34f, 0.68f, 1f }, 58f);

            // 冷色主光斑（左上）+ 极弱暖色环境反弹（右下）
            Bloom(g, new Rectangle(-w / 5, -h / 4, w * 4 / 5, h * 3 / 4),
                Color.FromArgb(38, 196, 216, 228), Color.FromArgb(0, 196, 216, 228), Decay3, DecayF3);
            Bloom(g, new Rectangle(w * 3 / 5, h * 1 / 2, w * 1 / 2, h * 3 / 4),
                Color.FromArgb(18, 190, 164, 126), Color.FromArgb(0, 190, 164, 126), Decay3, DecayF3);

            // 金属拉丝微纹理
            MetalTexture(g, rc);

            // 右侧/底部收暗（体积感）
            FillGrad(g, rc, 0,
                new[] { Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(46, 0, 0, 0) },
                new[] { 0f, 0.58f, 1f }, 58f);

            // 7px 内缩压边（unit::before）：压槽 + 下缘受光
            Rectangle seam = new Rectangle(7, 7, w - 15, h - 15);
            using (Pen inset = new Pen(Color.FromArgb(150, 8, 11, 13)))
            {
                g.DrawRectangle(inset, seam);
            }
            using (Pen seamHi = new Pen(Color.FromArgb(26, 255, 255, 255)))
            {
                g.DrawLine(seamHi, 9, 8, w - 10, 8);
                g.DrawLine(seamHi, 8, 9, 8, h - 10);
            }
            using (Pen seamLo = new Pen(Color.FromArgb(36, 255, 255, 255)))
            {
                g.DrawLine(seamLo, 9, h - 8, w - 10, h - 8);
                g.DrawLine(seamLo, w - 8, 9, w - 8, h - 10);
            }
            // 外沿：深色边框 + 上/左高光 + 下/右暗边
            using (Pen edge = new Pen(Kx9.FrameDark))
            {
                g.DrawRectangle(edge, 0, 0, w - 1, h - 1);
            }
            TopLine(g, new Rectangle(0, 0, w, h), 9, 1, 50, 18);
            LeftLine(g, rc, 0, 1, 9, h - 9, 34, 0, Color.White);
            using (Pen sh = new Pen(Color.FromArgb(150, 0, 0, 0)))
            {
                g.DrawLine(sh, 8, h - 2, w - 9, h - 2);
                g.DrawLine(sh, w - 2, 8, w - 2, h - 9);
            }

            // 四角护角钢板
            CornerPlate(g, 0, 0, 30, 30, 0);
            CornerPlate(g, w - 30, 0, 30, 30, 1);
            CornerPlate(g, 0, h - 30, 30, 30, 2);
            CornerPlate(g, w - 30, h - 30, 30, 30, 3);
            Screw(g, new Point(13, 13), 11);
            Screw(g, new Point(w - 14, 13), 11);
            Screw(g, new Point(13, h - 14), 11);
            Screw(g, new Point(w - 14, h - 14), 11);

            // 左缘 DATA 铭牌：内嵌暗槽 + 压边 + 竖排刻字
            Rectangle data = new Rectangle(4, 150, 20, Math.Max(80, h - 420));
            FillGrad(g, data, 1,
                new[] { Color.FromArgb(12, 16, 18), Color.FromArgb(38, 45, 50), Color.FromArgb(23, 29, 33) },
                new[] { 0f, 0.45f, 1f }, 90f);
            MetalTexture(g, new Rectangle(data.X + 1, data.Y + 1, data.Width - 2, data.Height - 2));
            using (Pen dp = new Pen(Color.FromArgb(8, 11, 13)))
            {
                g.DrawRectangle(dp, data);
            }
            using (Pen dh = new Pen(Color.FromArgb(42, 255, 255, 255)))
            {
                g.DrawLine(dh, data.X + 1, data.Bottom - 1, data.Right - 2, data.Bottom - 1);
            }
            using (Pen dd = new Pen(Color.FromArgb(120, 0, 0, 0)))
            {
                g.DrawLine(dd, data.X + 2, data.Y + 1, data.Right - 3, data.Y + 1);
            }
            Kx9.VerticalText(g, "D A T A", Kx9.Stencil9, Color.FromArgb(192, 170, 182, 188), data);
        }

        private static void CornerPlate(Graphics g, int x, int y, int w, int h, int corner)
        {
            Rectangle rc = new Rectangle(x, y, w, h);
            // 护角略高出机壳：左上亮、右下暗
            FillGrad(g, rc, 0,
                new[] { Color.FromArgb(68, 78, 84), Color.FromArgb(48, 56, 61), Color.FromArgb(31, 37, 41) },
                new[] { 0f, 0.5f, 1f }, corner == 0 || corner == 3 ? 55f : 125f);
            MetalTexture(g, new Rectangle(x + 1, y + 1, w - 2, h - 2));
            using (Pen edge = new Pen(Color.FromArgb(7, 10, 12)))
            {
                // 靠内侧的两条边压暗（外沿与机壳边重合）
                if (corner < 2) { g.DrawLine(edge, x, y + h - 1, x + w - 1, y + h - 1); }
                else { g.DrawLine(edge, x, y, x + w - 1, y); }
                if (corner % 2 == 0) { g.DrawLine(edge, x + w - 1, y, x + w - 1, y + h - 1); }
                else { g.DrawLine(edge, x, y, x, y + h - 1); }
            }
            using (Pen hl = new Pen(Color.FromArgb(48, 255, 255, 255)))
            {
                if (corner < 2) { g.DrawLine(hl, x + 2, y + 1, x + w - 3, y + 1); }
                else { g.DrawLine(hl, x + 2, y + h - 2, x + w - 3, y + h - 2); }
            }
            using (Pen lh = new Pen(Color.FromArgb(26, 255, 255, 255)))
            {
                if (corner % 2 == 0) { g.DrawLine(lh, x + 1, y + 2, x + 1, y + h - 3); }
                else { g.DrawLine(lh, x + w - 2, y + 2, x + w - 2, y + h - 3); }
            }
        }

        // ---------------- 顶栏 / 底栏钢印 ----------------
        public static void Chrome(Graphics g, Size size)
        {
            Chrome(g, size, 56, 36);
        }

        public static void Chrome(Graphics g, Size size, int headerH, int footerH)
        {
            int w = size.Width, h = size.Height;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // ---- 顶栏：暗色拉丝铝控制条（.top）----
            Rectangle bar = new Rectangle(24, 8, Math.Max(160, w - 48), Math.Max(30, headerH - 14));
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(42, 0, 0, 0)))
            {
                Kx9.FillRound(g, new Rectangle(bar.X + 1, bar.Y + 4, bar.Width, bar.Height), 2, sh);
            }
            using (SolidBrush sh2 = new SolidBrush(Color.FromArgb(52, 0, 0, 0)))
            {
                Kx9.FillRound(g, new Rectangle(bar.X, bar.Y + 2, bar.Width, bar.Height), 2, sh2);
            }
            FillGrad(g, bar, 2,
                new[] { Color.FromArgb(66, 76, 82), Color.FromArgb(50, 59, 64),
                        Color.FromArgb(37, 44, 48), Color.FromArgb(27, 32, 36) },
                new[] { 0f, 0.30f, 0.68f, 1f }, 90f);
            using (GraphicsPath bp = Kx9.Round(bar, 2))
            {
                GraphicsState st = g.Save();
                g.SetClip(bp, CombineMode.Intersect);
                MetalTexture(g, bar);
                // 顶部冷白受光带 + 左端光斑
                using (LinearGradientBrush lb = new LinearGradientBrush(
                           new Rectangle(bar.X, bar.Y, Math.Max(2, bar.Width), Math.Max(2, bar.Height / 2 + 2)),
                           Color.FromArgb(26, 206, 224, 234), Color.FromArgb(0, 206, 224, 234), 90f))
                {
                    g.FillRectangle(lb, bar.X, bar.Y, bar.Width, bar.Height / 2 + 2);
                }
                Bloom(g, new Rectangle(bar.X - 20, bar.Y - 16, 360, bar.Height + 12),
                    Color.FromArgb(22, 230, 242, 248), Color.FromArgb(0, 230, 242, 248), Decay3, DecayF3);
                g.Restore(st);
            }
            using (Pen be = new Pen(Color.FromArgb(8, 11, 13)))
            {
                Kx9.DrawRound(g, new Rectangle(bar.X, bar.Y, bar.Width - 1, bar.Height - 1), 2, be);
            }
            TopLine(g, bar, 2, bar.Y + 1, 58, 24);
            BottomLine(g, bar, 2, bar.Bottom - 2, 12, 24, Color.FromArgb(206, 222, 232));

            // 六角徽标（金属压边 + 深色嵌面 + 波形条）
            int ey = bar.Y + (bar.Height - 32) / 2;
            Rectangle hex = new Rectangle(34, ey, 32, 32);
            Point[] outer = new Point[] {
                new Point(hex.X + hex.Width / 2, hex.Y),
                new Point(hex.Right - 1, hex.Y + hex.Height / 4),
                new Point(hex.Right - 1, hex.Y + hex.Height * 3 / 4),
                new Point(hex.X + hex.Width / 2, hex.Bottom - 1),
                new Point(hex.X + 1, hex.Y + hex.Height * 3 / 4),
                new Point(hex.X + 1, hex.Y + hex.Height / 4)
            };
            using (LinearGradientBrush hb = new LinearGradientBrush(
                       new Rectangle(hex.X, hex.Y, hex.Width, hex.Height),
                       Color.FromArgb(198, 212, 220), Color.FromArgb(88, 102, 110), 55f))
            {
                g.FillPolygon(hb, outer);
            }
            // 内嵌暗面
            float f = 0.80f;
            float mx = hex.X + hex.Width / 2f, my = hex.Y + hex.Height / 2f;
            Point[] inner = new Point[6];
            for (int i = 0; i < 6; i++)
            {
                inner[i] = new Point(
                    (int)Math.Round(mx + (outer[i].X - mx) * f),
                    (int)Math.Round(my + (outer[i].Y - my) * f));
            }
            using (LinearGradientBrush ib = new LinearGradientBrush(
                       new Rectangle(hex.X + 5, hex.Y + 5, Math.Max(2, hex.Width - 10), Math.Max(2, hex.Height - 10)),
                       Color.FromArgb(56, 67, 74), Color.FromArgb(21, 27, 31), 70f))
            {
                g.FillPolygon(ib, inner);
            }
            using (Pen hpen = new Pen(Color.FromArgb(155, 232, 240, 244), 1.2f))
            {
                hpen.LineJoin = LineJoin.Round;
                g.DrawPolygon(hpen, outer);
            }
            using (Pen hpen2 = new Pen(Color.FromArgb(40, 8, 11, 13), 1f))
            {
                hpen2.LineJoin = LineJoin.Round;
                g.DrawPolygon(hpen2, inner);
            }
            int[] bars = { 6, 12, 8, 16, 6 };
            using (Pen bsh = new Pen(Color.FromArgb(110, 0, 0, 0), 2f))
            using (Pen bp = new Pen(Color.FromArgb(236, 230, 214), 2f))
            {
                bp.StartCap = LineCap.Round; bp.EndCap = LineCap.Round;
                bsh.StartCap = LineCap.Round; bsh.EndCap = LineCap.Round;
                for (int i = 0; i < bars.Length; i++)
                {
                    int bx = hex.X + 8 + i * 4;
                    g.DrawLine(bsh, bx, hex.Y + 17 - bars[i] / 2, bx, hex.Y + 17 + bars[i] / 2);
                    g.DrawLine(bp, bx, hex.Y + 16 - bars[i] / 2, bx, hex.Y + 16 + bars[i] / 2);
                }
            }
            // 品牌文字（先落一道暗影再压主字）
            TextRenderer.DrawText(g, "MAE", Kx9.Mono20, new Point(79, bar.Y + 9),
                Color.FromArgb(150, 0, 0, 0), TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "MAE", Kx9.Mono20, new Point(78, bar.Y + 8),
                Color.FromArgb(239, 234, 220), TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "FIELD CHART RECORDER", Kx9.Stencil9, new Point(146, bar.Y + 8),
                Color.FromArgb(140, 0, 0, 0), TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "FIELD CHART RECORDER", Kx9.Stencil9, new Point(146, bar.Y + 7),
                Color.FromArgb(234, 229, 215), TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "SIGNAL SECTION · TYPE R-9", Kx9.Stencil8, new Point(146, bar.Y + 23),
                Color.FromArgb(164, 178, 184), TextFormatFlags.NoPrefix);

            string serial = "SER. NO. 07-114   24 V DC · 4.2 KG";
            Size ss = TextRenderer.MeasureText(g, serial, Kx9.Stencil8);
            int serialRight = Math.Max(146 + 250, w - 140);
            TextRenderer.DrawText(g, serial, Kx9.Stencil8, new Point(serialRight - ss.Width, bar.Y + (bar.Height - ss.Height) / 2),
                Color.FromArgb(164, 178, 184), TextFormatFlags.NoPrefix);

            // ---- 底栏文字 ----
            int fy = h - Math.Max(20, footerH - 12);
            TextRenderer.DrawText(g, "FIELD REPAIRABLE · SIGNAL SECTION 48 kHz / 24-bit",
                Kx9.Stencil8, new Point(30, fy), Kx9.FooterText, TextFormatFlags.NoPrefix);
            string warn = "WEATHERPROOF CASE · DO NOT EXPOSE TO SALT SPRAY";
            Size ws = TextRenderer.MeasureText(g, warn, Kx9.Stencil8);
            TextRenderer.DrawText(g, warn, Kx9.Stencil8, new Point(w - ws.Width - 30, fy),
                Kx9.FooterText, TextFormatFlags.NoPrefix);
        }

        // ---------------- 面板 ----------------
        public static void Panel(Graphics g, Rectangle r, string title, string rightNote)
        {
            Panel(g, r, title, "", rightNote);
        }

        public static void Panel(Graphics g, Rectangle r, string title, string subtitle, string rightNote)
        {
            if (r.Width < 8 || r.Height < 8) { return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle body = new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1);
            const int rad = 2;

            // 落在机壳上的多层软投影
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(34, 0, 0, 0)))
            {
                Kx9.FillRound(g, new Rectangle(body.X + 1, body.Y + 4, body.Width, body.Height), rad, sh);
            }
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(46, 0, 0, 0)))
            {
                Kx9.FillRound(g, new Rectangle(body.X + 1, body.Y + 2, body.Width, body.Height), rad, sh);
            }

            // 喷砂枪灰铝面板：上亮下暗
            FillGrad(g, body, rad,
                new[] { Color.FromArgb(67, 77, 83), Color.FromArgb(56, 65, 70),
                        Color.FromArgb(46, 54, 59), Color.FromArgb(37, 44, 48) },
                new[] { 0f, 0.30f, 0.66f, 1f }, 90f);

            using (GraphicsPath bp = Kx9.Round(body, rad))
            {
                GraphicsState st = g.Save();
                g.SetClip(bp, CombineMode.Intersect);
                // 左上受光 → 右下渐暗的斜向环境光
                using (LinearGradientBrush sheen = new LinearGradientBrush(
                           new Rectangle(body.X, body.Y, Math.Max(2, body.Width), Math.Max(2, body.Height)),
                           Color.FromArgb(26, 212, 228, 238), Color.FromArgb(0, 212, 228, 238), 50f))
                {
                    ColorBlend cb = new ColorBlend(3);
                    cb.Colors = new[] { Color.FromArgb(26, 212, 228, 238), Color.FromArgb(0, 212, 228, 238),
                                        Color.FromArgb(26, 0, 0, 0) };
                    cb.Positions = new[] { 0f, 0.42f, 1f };
                    sheen.InterpolationColors = cb;
                    g.FillRectangle(sheen, body);
                }
                MetalTexture(g, body);
                g.Restore(st);
            }

            // 内阴影 / 内高光 / 描边
            InnerShade(g, body, rad, 7, 56, true);
            TopLine(g, body, rad, body.Y + 1, 62, 16);

            // 标题栏（.ph）：略亮的拉丝金属压条
            bool hasHeader = title.Length > 0 || rightNote.Length > 0;
            int ph = 25;
            if (hasHeader && r.Height > 34)
            {
                Rectangle head = new Rectangle(body.X + 1, body.Y + 1, body.Width - 2, ph);
                using (GraphicsPath bp = Kx9.Round(body, rad))
                {
                    GraphicsState st = g.Save();
                    g.SetClip(bp, CombineMode.Intersect);
                    FillGrad(g, head, 0,
                        new[] { Color.FromArgb(80, 92, 99), Color.FromArgb(66, 77, 83),
                                Color.FromArgb(57, 67, 72), Color.FromArgb(51, 60, 65) },
                        new[] { 0f, 0.35f, 0.72f, 1f }, 90f);
                    MetalTexture(g, head);
                    using (LinearGradientBrush hl = new LinearGradientBrush(
                               new Rectangle(head.X, head.Y, Math.Max(2, head.Width), 8),
                               Color.FromArgb(20, 230, 242, 248), Color.FromArgb(0, 230, 242, 248), 90f))
                    {
                        g.FillRectangle(hl, head.X, head.Y, head.Width, 8);
                    }
                    g.Restore(st);
                }
                TopLine(g, new Rectangle(head.X, head.Y, head.Width, head.Height), 3, head.Y + 1, 46, 12);
                // 压条下沿：深缝 + 下方细亮边
                using (Pen pl = new Pen(Color.FromArgb(165, 0, 0, 0)))
                {
                    g.DrawLine(pl, r.X + 1, r.Y + ph, r.Right - 2, r.Y + ph);
                }
                using (Pen phl = new Pen(Color.FromArgb(30, 255, 255, 255)))
                {
                    g.DrawLine(phl, r.X + 2, r.Y + ph + 1, r.Right - 3, r.Y + ph + 1);
                }
            }
            using (Pen border = new Pen(Kx9.Frame))
            {
                Kx9.DrawRound(g, body, rad, border);
            }
            using (Pen lip = new Pen(Color.FromArgb(28, 196, 214, 224)))
            {
                g.DrawLine(lip, r.X + 4, r.Bottom - 1, r.Right - 5, r.Bottom - 1);
            }

            // 角螺丝（压在标题栏之上，带沉孔阴影）
            Screw(g, new Point(r.X + 9, r.Y + 9), 7);
            Screw(g, new Point(r.Right - 10, r.Y + 9), 7);
            Screw(g, new Point(r.X + 9, r.Bottom - 10), 7);
            Screw(g, new Point(r.Right - 10, r.Bottom - 10), 7);

            if (title.Length > 0)
            {
                Kx9.Tracked(g, title, Kx9.Stencil9, Color.FromArgb(140, 0, 0, 0),
                    new Point(r.X + 16, r.Y + 7), 1);
                Kx9.Tracked(g, title, Kx9.Stencil9, Kx9.Title, new Point(r.X + 15, r.Y + 6), 1);
                if (!string.IsNullOrEmpty(subtitle))
                {
                    Size ts = TextRenderer.MeasureText(g, title, Kx9.Stencil9);
                    TextRenderer.DrawText(g, subtitle, Kx9.Ui8,
                        new Point(r.X + 15 + ts.Width + 6, r.Y + 8), Kx9.StencilDim,
                        TextFormatFlags.NoPrefix);
                }
            }
            if (rightNote.Length > 0)
            {
                Size sz = Kx9.TrackedSize(g, rightNote, Kx9.Stencil8, 1);
                Kx9.Tracked(g, rightNote, Kx9.Stencil8, Kx9.StencilDim,
                    new Point(r.Right - sz.Width - 14, r.Y + 8), 1);
            }
        }

        // ---------------- 液晶显示窗 ----------------
        public static void Display(Graphics g, Rectangle r)
        {
            if (r.Width < 4 || r.Height < 4) { return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle box = new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1);
            int rad = box.Width >= 8 && box.Height >= 8 ? 3 : 1;
            FillGrad(g, box, rad,
                new[] { Color.FromArgb(22, 28, 32), Color.FromArgb(31, 38, 42),
                        Color.FromArgb(37, 45, 50), Color.FromArgb(28, 35, 39) },
                new[] { 0f, 0.35f, 0.72f, 1f }, 90f);
            using (GraphicsPath bp = Kx9.Round(box, rad))
            {
                GraphicsState st = g.Save();
                g.SetClip(bp, CombineMode.Intersect);
                // LCD 细扫描线
                using (Pen scan = new Pen(Color.FromArgb(11, 0, 0, 0)))
                {
                    for (int y = box.Y + 1; y < box.Bottom; y += 3) { g.DrawLine(scan, box.X, y, box.Right, y); }
                }
                // 玻璃反射：左上柔光 + 斜向反光带
                using (LinearGradientBrush glass = new LinearGradientBrush(
                           new Rectangle(box.X, box.Y, Math.Max(2, box.Width), Math.Max(2, box.Height)),
                           Color.FromArgb(26, 190, 214, 224), Color.FromArgb(0, 190, 214, 224), 32f))
                {
                    ColorBlend cb = new ColorBlend(3);
                    cb.Colors = new[] { Color.FromArgb(28, 190, 214, 224), Color.FromArgb(0, 190, 214, 224),
                                        Color.FromArgb(0, 190, 214, 224) };
                    cb.Positions = new[] { 0f, 0.42f, 1f };
                    glass.InterpolationColors = cb;
                    g.FillRectangle(glass, box);
                }
                using (SolidBrush band = new SolidBrush(Color.FromArgb(10, 225, 238, 244)))
                {
                    Point[] bpoly = new Point[] {
                        new Point(box.X + box.Width * 56 / 100, box.Y),
                        new Point(box.X + box.Width * 74 / 100, box.Y),
                        new Point(box.X + box.Width * 42 / 100, box.Bottom),
                        new Point(box.X + box.Width * 24 / 100, box.Bottom)
                    };
                    g.FillPolygon(band, bpoly);
                }
                // 深度内阴影：屏幕嵌在面板里
                using (LinearGradientBrush top = new LinearGradientBrush(
                           new Rectangle(box.X, box.Y, Math.Max(2, box.Width), Math.Max(2, Math.Min(10, box.Height / 2 + 1))),
                           Color.FromArgb(120, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90f))
                {
                    g.FillRectangle(top, box.X, box.Y, box.Width, Math.Min(10, box.Height / 2 + 1));
                }
                using (LinearGradientBrush left = new LinearGradientBrush(
                           new Rectangle(box.X, box.Y, 5, Math.Max(2, box.Height)),
                           Color.FromArgb(64, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 0f))
                {
                    g.FillRectangle(left, box.X, box.Y, 5, box.Height);
                }
                g.Restore(st);
            }
            using (Pen edge = new Pen(Kx9.DisplayEdge))
            {
                Kx9.DrawRound(g, box, rad, edge);
            }
            // 顶部玻璃内高光 + 底部凹槽反光沿
            TopLine(g, box, rad, box.Y + 1, 30, 8);
            using (Pen recess = new Pen(Color.FromArgb(46, 196, 214, 224)))
            {
                g.DrawLine(recess, r.X + 3, r.Bottom - 1, r.Right - 4, r.Bottom - 1);
            }
            using (Pen recess2 = new Pen(Color.FromArgb(30, 196, 214, 224)))
            {
                g.DrawLine(recess2, r.Right - 1, r.Y + 3, r.Right - 1, r.Bottom - 4);
            }
        }

        public static void DisplayCaption(Graphics g, Rectangle r, string caption, string rightTop)
        {
            if (caption.Length > 0)
            {
                TextRenderer.DrawText(g, caption, Kx9.Stencil8, new Point(r.X + 8, r.Y + 4),
                    Kx9.DisplayMuted, TextFormatFlags.NoPrefix);
            }
            if (rightTop.Length > 0)
            {
                Size sz = TextRenderer.MeasureText(g, rightTop, Kx9.Stencil8);
                TextRenderer.DrawText(g, rightTop, Kx9.Stencil8,
                    new Point(r.Right - sz.Width - 8, r.Y + 4), Kx9.DisplayMuted, TextFormatFlags.NoPrefix);
            }
        }

        // ---------------- 输入控件井框：给原生 TextBox / NumericUpDown 一圈立体沉槽 ----------------
        public static void InputWell(Graphics g, Rectangle controlBounds, bool enabled)
        {
            if (controlBounds.Width < 6 || controlBounds.Height < 6) { return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle well = Rectangle.Inflate(controlBounds, 2, 2);
            int rad = 2;
            // 外圈倒角：上暗下亮，读作面板上切出的沉槽
            FillGrad(g, well, rad,
                enabled
                    ? new[] { Color.FromArgb(15, 19, 22), Color.FromArgb(38, 46, 51), Color.FromArgb(60, 71, 77) }
                    : new[] { Color.FromArgb(17, 21, 24), Color.FromArgb(30, 37, 41), Color.FromArgb(42, 50, 55) },
                new[] { 0f, 0.62f, 1f }, 90f);
            using (Pen edge = new Pen(Kx9.WellEdge))
            {
                Kx9.DrawRound(g, well, rad, edge);
            }
            Rectangle rim = Rectangle.Inflate(controlBounds, 1, 1);
            using (Pen rimPen = new Pen(Color.FromArgb(205, 0, 0, 0)))
            {
                Kx9.DrawRound(g, rim, 1, rimPen);
            }
            TopLine(g, well, rad, well.Bottom - 1, 38, 30);
            using (Pen hi = new Pen(Color.FromArgb(enabled ? 64 : 26, 216, 232, 240)))
            {
                g.DrawLine(hi, well.X + 3, well.Bottom - 1, well.Right - 4, well.Bottom - 1);
            }
        }

        // ---------------- 指示灯 ----------------
        public static void Lamp(Graphics g, Rectangle r, bool on, Color color, string caption)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int capH = caption.Length > 0 ? 13 : 0;
            int d = Math.Min(r.Width, r.Height - capH) - 9;
            if (d < 3) { d = 3; }
            int cx = r.X + r.Width / 2;
            int cy = r.Y + 3 + d / 2;
            Rectangle lr = new Rectangle(cx - d / 2, cy - d / 2, d, d);

            // 点亮时的环境辉光（先画在金属座圈外）
            if (on)
            {
                int gd = d + 18;
                Bloom(g, new Rectangle(cx - gd / 2, cy - gd / 2, gd, gd),
                    WithA(color, 68), WithA(color, 0), Decay3, DecayF3);
                int gd2 = d + 8;
                Bloom(g, new Rectangle(cx - gd2 / 2, cy - gd2 / 2, gd2, gd2),
                    WithA(color, 74), WithA(color, 0), Decay3, DecayF3);
            }
            // 座圈投影
            using (SolidBrush bsh = new SolidBrush(Color.FromArgb(85, 0, 0, 0)))
            {
                g.FillEllipse(bsh, lr.X - 4, lr.Y - 1, d + 8, d + 8);
            }
            // 枪灰金属座圈
            Rectangle bez = new Rectangle(lr.X - 3, lr.Y - 3, lr.Width + 6, lr.Height + 6);
            using (LinearGradientBrush bb = new LinearGradientBrush(bez,
                       Color.FromArgb(154, 168, 176), Color.FromArgb(24, 30, 34), 52f))
            {
                ColorBlend cb = new ColorBlend(4);
                cb.Colors = new[] { Color.FromArgb(156, 170, 178), Color.FromArgb(88, 101, 109),
                                    Color.FromArgb(42, 51, 56), Color.FromArgb(17, 22, 25) };
                cb.Positions = new[] { 0f, 0.30f, 0.68f, 1f };
                bb.InterpolationColors = cb;
                g.FillEllipse(bb, bez);
            }
            using (Pen bp = new Pen(Color.FromArgb(8, 11, 13)))
            {
                g.DrawEllipse(bp, bez);
            }
            using (Pen bh = new Pen(Color.FromArgb(128, 235, 244, 250)))
            {
                Pen arc = new Pen(Color.FromArgb(128, 235, 244, 250), 1f);
                g.DrawArc(arc, bez.X + 1, bez.Y + 1, bez.Width - 2, bez.Height - 2, 196, 72);
                arc.Dispose();
            }
            using (Pen bl = new Pen(Color.FromArgb(52, 190, 214, 226)))
            {
                g.DrawArc(bl, bez.X + 1, bez.Y + 1, bez.Width - 2, bez.Height - 2, 20, 70);
            }
            // 座圈内唇投影
            using (Pen inner = new Pen(Color.FromArgb(170, 0, 0, 0)))
            {
                g.DrawEllipse(inner, lr.X - 1, lr.Y - 1, lr.Width + 2, lr.Height + 2);
            }

            if (on)
            {
                // 点亮的透镜：左上亮斑 → 饱和本色 → 右下暗缘
                Color hot = Mix(color, Color.White, 0.62f);
                Color mid = Mix(color, Color.White, 0.12f);
                Color deep = Mix(color, Color.Black, 0.52f);
                using (GraphicsPath lp = new GraphicsPath())
                {
                    lp.AddEllipse(lr);
                    using (PathGradientBrush pg = new PathGradientBrush(lp))
                    {
                        pg.CenterPoint = new PointF(lr.X + d * 0.38f, lr.Y + d * 0.34f);
                        pg.CenterColor = hot;
                        pg.SurroundColors = new[] { deep };
                        Blend bl = new Blend(3);
                        bl.Positions = new[] { 0f, 0.45f, 1f };
                        bl.Factors = new[] { 0f, 0.60f, 1f };
                        pg.Blend = bl;
                        g.FillPath(pg, lp);
                    }
                }
                // 中段饱和光
                BloomAt(g, lr, new PointF(cx, cy + d * 0.08f), WithA(mid, 120), WithA(mid, 0), Decay3, DecayF3);
                // 高光点
                using (SolidBrush hl = new SolidBrush(Color.FromArgb(190, 255, 255, 255)))
                {
                    g.FillEllipse(hl, lr.X + d * 0.22f, lr.Y + d * 0.18f, Math.Max(1.4f, d * 0.24f), Math.Max(1.2f, d * 0.18f));
                }
            }
            else
            {
                BloomAt(g, lr, new PointF(lr.X + d * 0.38f, lr.Y + d * 0.34f),
                    Color.FromArgb(42, 50, 55), Color.FromArgb(9, 12, 14), Decay3, DecayF3);
                // 未点亮镜片仍有微弱镀膜反光
                using (Pen cr = new Pen(Color.FromArgb(86, 255, 255, 255)))
                {
                    Pen arc = new Pen(Color.FromArgb(86, 214, 228, 236), 1.1f);
                    g.DrawArc(arc, lr.X + 1.4f, lr.Y + 1.4f, lr.Width - 2.8f, lr.Height - 2.8f, 200, 68);
                    arc.Dispose();
                }
                using (SolidBrush hl = new SolidBrush(Color.FromArgb(58, 225, 238, 246)))
                {
                    g.FillEllipse(hl, lr.X + d * 0.24f, lr.Y + d * 0.22f, Math.Max(1.2f, d * 0.18f), Math.Max(1f, d * 0.14f));
                }
            }
            using (Pen p = new Pen(on ? Color.FromArgb(225, 20, 13, 8) : Color.FromArgb(175, 8, 10, 12)))
            {
                g.DrawEllipse(p, lr);
            }
            if (capH > 0)
            {
                Color cc = on ? Mix(Kx9.StencilBright, color, 0.25f) : Color.FromArgb(120, 133, 140);
                Kx9.CenterText(g, caption, Kx9.Stencil8, cc,
                    new Rectangle(r.X, r.Bottom - capH, r.Width, capH));
            }
        }

        // ---------------- 键帽 ----------------
        // 物理键帽：光滑塑料注塑面（受光顶面渐变 + 柔光高光斑 + 倒角高光 + 落影 + 硬底唇，无纹理）；
        // 材质按尺寸/类型/状态缓存成位图，动态绘制只贴图 + 写字 + 画选中点。
        public static void Key(Graphics g, Rectangle r, string text, KxKeyKind kind,
                               bool enabled, bool active, bool pressed)
        {
            if (r.Width < 4 || r.Height < 4) { return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;

            string ck = "k|" + r.Width + "|" + r.Height + "|" + (int)kind + "|" + (enabled ? 1 : 0) + "|" +
                        (active ? 1 : 0) + "|" + (pressed ? 1 : 0);
            Bitmap mat;
            if (!_matCache.TryGetValue(ck, out mat))
            {
                mat = BuildKeyMaterial(r.Width, r.Height, kind, enabled, active, pressed);
                _matCache[ck] = mat;
            }
            g.DrawImageUnscaled(mat, r.X - KeyPad, r.Y - KeyPad);

            // ---- 文字（动态） ----
            int lipH = kind == KxKeyKind.Execute ? 4 : (kind == KxKeyKind.Segment || kind == KxKeyKind.Load || kind == KxKeyKind.Amber) ? 2 : 3;
            if (kind == KxKeyKind.Segment && active) { lipH = 2; }
            if (lipH > Math.Max(1, (r.Height - 1) / 4)) { lipH = Math.Max(1, (r.Height - 1) / 4); }
            bool down = pressed && enabled;
            int travel = down ? Math.Max(1, Math.Min(2, lipH)) : 0;
            Rectangle face = new Rectangle(r.X, r.Y + travel, r.Width - 1, Math.Max(2, r.Height - 1 - lipH));

            Color textColor;
            bool bold = false;
            bool amber = active;
            switch (kind)
            {
                case KxKeyKind.Red: bold = true; textColor = Kx9.SelectedText; amber = false; break;
                case KxKeyKind.Execute: bold = true; textColor = Kx9.ExecuteText; amber = false; break;
                case KxKeyKind.Load: bold = true; textColor = Kx9.LoadText; amber = false; break;
                case KxKeyKind.Segment:
                    if (active) { textColor = Kx9.SelectedText; amber = false; }
                    else { textColor = Kx9.KeyTextDim; amber = false; }
                    break;
                case KxKeyKind.Amber: textColor = Kx9.AmberHot; break;
                default:
                    textColor = amber ? Kx9.AmberHot : Kx9.KeyText;
                    break;
            }
            if (!enabled)
            {
                textColor = Color.FromArgb(121, 134, 140);
                bold = kind == KxKeyKind.Execute || kind == KxKeyKind.Red || kind == KxKeyKind.Load;
            }
            Rectangle tr = new Rectangle(face.X + 3, face.Y, Math.Max(1, face.Width - 6), face.Height);
            Font font = bold ? Kx9.Ui9Bold : Kx9.Ui9;
            Kx9.CenterText(g, text, font, Color.FromArgb(enabled ? 120 : 70, 0, 0, 0),
                new Rectangle(tr.X, tr.Y + 1, tr.Width, tr.Height));
            Kx9.CenterText(g, text, font, textColor, tr);
        }

        private static Bitmap BuildKeyMaterial(int w, int h, KxKeyKind kind, bool enabled, bool active, bool pressed)
        {
            int bw = w + KeyPad * 2, bh = h + KeyPad * 2;
            Bitmap bmp = new Bitmap(bw, bh, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(KeyPad, KeyPad);

                Color[] faceCols;
                float[] facePos;
                float inset = 0.13f, gloss = 0.10f;
                int lipH = 3, rad = 2;
                bool selDot = false, castShadow = false, lacquer = false;
                Color edge, lip;

                switch (kind)
                {
                    case KxKeyKind.Red:
                        faceCols = new[] { Color.FromArgb(134, 76, 60), Color.FromArgb(110, 61, 48),
                                           Color.FromArgb(88, 47, 37), Color.FromArgb(70, 36, 28), Color.FromArgb(54, 27, 21) };
                        facePos = new[] { 0f, 0.10f, 0.45f, 0.86f, 1f };
                        edge = Kx9.SelectedEdge; lip = Kx9.KeyDark; inset = 0.18f; gloss = 0.20f;
                        lipH = 3; lacquer = true; rad = 3;
                        break;
                    case KxKeyKind.Execute:
                        faceCols = new[] { Color.FromArgb(232, 108, 86), Color.FromArgb(202, 80, 63),
                                           Color.FromArgb(168, 59, 46), Color.FromArgb(132, 39, 30), Color.FromArgb(104, 30, 23) };
                        facePos = new[] { 0f, 0.10f, 0.46f, 0.86f, 1f };
                        edge = Kx9.ExecuteEdge; lip = Kx9.ExecuteLip; inset = 0.28f; gloss = 0.28f;
                        lipH = 4; castShadow = true; lacquer = true; rad = 3;
                        break;
                    case KxKeyKind.Segment:
                        if (active)
                        {
                            faceCols = new[] { Color.FromArgb(134, 76, 60), Color.FromArgb(110, 61, 48),
                                               Color.FromArgb(88, 47, 37), Color.FromArgb(70, 36, 28), Color.FromArgb(54, 27, 21) };
                            facePos = new[] { 0f, 0.10f, 0.45f, 0.86f, 1f };
                            edge = Kx9.SelectedEdge; inset = 0.18f; gloss = 0.22f; lip = Kx9.KeyDark;
                            lipH = 2; selDot = true; lacquer = true;
                        }
                        else
                        {
                            faceCols = new[] { Color.FromArgb(88, 100, 107), Color.FromArgb(74, 85, 92),
                                               Color.FromArgb(62, 72, 78), Color.FromArgb(51, 60, 65), Color.FromArgb(40, 48, 52) };
                            facePos = new[] { 0f, 0.12f, 0.46f, 0.86f, 1f };
                            edge = Kx9.KeyDark; lip = Kx9.KeyDark; inset = 0.11f; gloss = 0.10f; lipH = 2;
                        }
                        break;
                    case KxKeyKind.Load:
                        faceCols = new[] { Color.FromArgb(124, 137, 144), Color.FromArgb(102, 114, 121),
                                           Color.FromArgb(86, 98, 104), Color.FromArgb(63, 73, 78), Color.FromArgb(48, 57, 62) };
                        facePos = new[] { 0f, 0.12f, 0.46f, 0.86f, 1f };
                        edge = Kx9.LoadEdge; lip = Kx9.LoadEdge; inset = 0.20f; gloss = 0.16f; lipH = 2;
                        break;
                    case KxKeyKind.Amber:
                        faceCols = new[] { Color.FromArgb(100, 80, 44), Color.FromArgb(78, 62, 34),
                                           Color.FromArgb(62, 49, 27), Color.FromArgb(44, 35, 19), Color.FromArgb(31, 25, 14) };
                        facePos = new[] { 0f, 0.12f, 0.46f, 0.86f, 1f };
                        edge = Kx9.HotEdge; lip = Kx9.HotEdge; inset = 0.12f; gloss = 0.10f; lipH = 2;
                        break;
                    default:
                        if (active)
                        {
                            faceCols = new[] { Color.FromArgb(100, 80, 44), Color.FromArgb(78, 62, 34),
                                               Color.FromArgb(62, 49, 27), Color.FromArgb(44, 35, 19), Color.FromArgb(31, 25, 14) };
                            facePos = new[] { 0f, 0.12f, 0.46f, 0.86f, 1f };
                            edge = Kx9.HotEdge; lip = Kx9.HotEdge; inset = 0.10f; gloss = 0.08f; lipH = 2;
                        }
                        else
                        {
                            faceCols = new[] { Color.FromArgb(102, 114, 121), Color.FromArgb(86, 97, 104),
                                               Color.FromArgb(70, 80, 87), Color.FromArgb(54, 63, 68), Color.FromArgb(42, 50, 54) };
                            facePos = new[] { 0f, 0.12f, 0.46f, 0.86f, 1f };
                            edge = Kx9.KeyDark; lip = Kx9.KeyDark; inset = 0.13f; gloss = 0.10f; lipH = 3;
                            if (h >= 38) { rad = 3; }
                        }
                        break;
                }
                if (!enabled)
                {
                    faceCols = new[] { Color.FromArgb(57, 65, 70), Color.FromArgb(51, 58, 62),
                                       Color.FromArgb(46, 53, 57), Color.FromArgb(40, 46, 49), Color.FromArgb(34, 40, 43) };
                    facePos = new[] { 0f, 0.12f, 0.46f, 0.86f, 1f };
                    edge = Color.FromArgb(13, 17, 19);
                    lip = Color.FromArgb(12, 16, 18);
                    inset = 0.055f; gloss = 0.03f; selDot = false; lacquer = false;
                    castShadow = kind == KxKeyKind.Execute;
                }
                if (lipH > Math.Max(1, (h - 1) / 4)) { lipH = Math.Max(1, (h - 1) / 4); }

                bool down = pressed && enabled;
                Rectangle body = new Rectangle(0, 0, w - 1, h - 1);
                int faceH = Math.Max(2, body.Height - lipH);
                int travel = down ? Math.Max(1, Math.Min(2, lipH)) : 0;
                Rectangle face = new Rectangle(body.X, body.Y + travel, body.Width, faceH);

                // ---- 落在面板上的接触阴影 ----
                using (SolidBrush sh = new SolidBrush(Color.FromArgb(56, 0, 0, 0)))
                {
                    Kx9.FillRound(g, new Rectangle(body.X + 1, body.Y + 2, body.Width, body.Height), rad, sh);
                }
                if (castShadow)
                {
                    using (SolidBrush sh = new SolidBrush(Color.FromArgb(56, 0, 0, 0)))
                    {
                        Kx9.FillRound(g, new Rectangle(body.X + 1, body.Y + 4, body.Width, body.Height), rad, sh);
                    }
                    using (SolidBrush sh = new SolidBrush(Color.FromArgb(36, 0, 0, 0)))
                    {
                        Kx9.FillRound(g, new Rectangle(body.X + 1, body.Y + 6, body.Width, body.Height), rad, sh);
                    }
                }

                // ---- 底唇（键帽侧壁）----
                using (LinearGradientBrush lb = new LinearGradientBrush(
                           new Rectangle(0, 0, Math.Max(2, body.Width), Math.Max(2, body.Height)),
                           Shift(lip, 10), Shift(lip, -4), 90f))
                {
                    Kx9.FillRound(g, body, rad, lb);
                }
                using (Pen lipEdge = new Pen(Shift(lip, -2)))
                {
                    Kx9.DrawRound(g, body, rad, lipEdge);
                }

                // ---- 键帽面 ----
                FillGrad(g, face, rad, faceCols, facePos, 90f);

                using (GraphicsPath fp = Kx9.Round(face, rad))
                {
                    GraphicsState st = g.Save();
                    g.SetClip(fp, CombineMode.Intersect);

                    // 光滑塑料：不叠纹理，只保留渐变与柔光（inset + 材质光泽）
                    // 左上主光柔光罩（inset + 材质光泽）
                    int sheenA = (int)Math.Round(255f * (inset * 0.9f + gloss));
                    if (down) { sheenA = sheenA * 40 / 100; }
                    using (LinearGradientBrush sheen = new LinearGradientBrush(
                               new Rectangle(face.X, face.Y, Math.Max(2, face.Width), Math.Max(2, face.Height)),
                               WithA(Color.FromArgb(225, 240, 248), sheenA), WithA(Color.FromArgb(225, 240, 248), 0), 38f))
                    {
                        ColorBlend cb = new ColorBlend(4);
                        cb.Colors = new[] { WithA(Color.FromArgb(225, 240, 248), sheenA),
                                            WithA(Color.FromArgb(225, 240, 248), sheenA * 55 / 100),
                                            WithA(Color.FromArgb(225, 240, 248), sheenA * 14 / 100),
                                            WithA(Color.FromArgb(225, 240, 248), 0) };
                        cb.Positions = new[] { 0f, 0.28f, 0.62f, 1f };
                        sheen.InterpolationColors = cb;
                        g.FillRectangle(sheen, face);
                    }

                    // 底部内阴影（键帽弧面收暗）
                    using (LinearGradientBrush bot = new LinearGradientBrush(
                               new Rectangle(face.X, face.Y, Math.Max(2, face.Width), Math.Max(2, face.Height)),
                               Color.FromArgb(0, 0, 0, 0), Color.FromArgb(down ? 68 : 52, 0, 0, 0), 90f))
                    {
                        ColorBlend cb = new ColorBlend(3);
                        cb.Colors = new[] { Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0, 0, 0, 0),
                                            Color.FromArgb(down ? 68 : 52, 0, 0, 0) };
                        cb.Positions = new[] { 0f, 0.52f, 1f };
                        bot.InterpolationColors = cb;
                        g.FillRectangle(bot, face);
                    }

                    // 左上柔和高光斑（漆面键更亮）
                    if (enabled && !down && face.Width >= 18 && face.Height >= 12)
                    {
                        int bloomA = lacquer ? (kind == KxKeyKind.Execute ? 62 : 46) : 26;
                        if (kind == KxKeyKind.Load) { bloomA = 34; }
                        Rectangle hl = new Rectangle(
                            face.X + (int)(face.Width * 0.06f), face.Y - (int)(face.Height * 0.20f),
                            (int)(face.Width * 0.72f), (int)(face.Height * 0.62f));
                        Bloom(g, hl, Color.FromArgb(bloomA, 255, 250, 242), Color.FromArgb(0, 255, 250, 242),
                            Decay3, DecayF3);
                    }

                    // 按下：顶部加深的按压阴影
                    if (down)
                    {
                        using (LinearGradientBrush press = new LinearGradientBrush(
                                   new Rectangle(face.X, face.Y, Math.Max(2, face.Width), Math.Max(2, Math.Min(8, face.Height))),
                                   Color.FromArgb(94, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90f))
                        {
                            g.FillRectangle(press, face.X, face.Y, face.Width, Math.Min(8, face.Height));
                        }
                    }
                    g.Restore(st);
                }

                // 外描边 + 内倒角高光线
                using (Pen border = new Pen(edge))
                {
                    Kx9.DrawRound(g, face, rad, border);
                }
                int hiA = (int)Math.Round(255f * inset + 26f);
                if (kind == KxKeyKind.Execute) { hiA = 104; }
                else if (kind == KxKeyKind.Red || (kind == KxKeyKind.Segment && active)) { hiA = 78; }
                else if (kind == KxKeyKind.Load) { hiA = 78; }
                else if (kind == KxKeyKind.Amber || (kind == KxKeyKind.Plastic && active)) { hiA = 48; }
                if (!enabled) { hiA = 28; }
                if (down) { hiA = hiA * 45 / 100; }
                TopLine(g, face, rad, face.Y + 1, hiA, hiA * 42 / 100);
                LeftLine(g, face, rad, face.X + 1, face.Y + rad, face.Y + (int)(face.Height * 0.72f),
                    hiA * 55 / 100, 0, Color.White);
                // 键帽面底沿的内收暗线
                using (Pen low = new Pen(Color.FromArgb(down ? 70 : 90, 0, 0, 0)))
                {
                    g.DrawLine(low, face.X + rad + 1, face.Bottom - 2, face.Right - rad - 2, face.Bottom - 2);
                }
                // 键帽面投在底唇上的接触阴影 + 底唇外沿反光
                int lipRows = Math.Min(2, lipH);
                if (lipRows > 0)
                {
                    Rectangle cast = new Rectangle(body.X + 1, face.Bottom, Math.Max(1, body.Width - 2), lipRows);
                    using (LinearGradientBrush cb = new LinearGradientBrush(
                               new Rectangle(cast.X, cast.Y, Math.Max(2, cast.Width), Math.Max(2, lipRows)),
                               Color.FromArgb(150, 0, 0, 0), Color.FromArgb(36, 0, 0, 0), 90f))
                    {
                        g.FillRectangle(cb, cast);
                    }
                }
                BottomLine(g, body, rad, body.Bottom - 2, enabled ? 18 : 8, enabled ? 44 : 18,
                    Color.FromArgb(206, 222, 232));

                // 选中指示小灯（右上角 4×4，带微辉光与镜面点）
                if (selDot)
                {
                    Rectangle dot = new Rectangle(face.Right - 8, face.Y + 4, 4, 4);
                    int dcx = dot.X + 2, dcy = dot.Y + 2;
                    Bloom(g, new Rectangle(dcx - 6, dcy - 6, 12, 12),
                        Color.FromArgb(84, Kx9.SelectedDot), Color.FromArgb(0, Kx9.SelectedDot), Decay3, DecayF3);
                    using (SolidBrush ring = new SolidBrush(Color.FromArgb(70, 20, 8, 5)))
                    {
                        Kx9.FillRound(g, new Rectangle(dot.X - 1, dot.Y - 1, dot.Width + 2, dot.Height + 2), 1, ring);
                    }
                    using (LinearGradientBrush db = new LinearGradientBrush(
                               dot, Color.FromArgb(255, 190, 166), Kx9.SelectedDot, 90f))
                    {
                        Kx9.FillRound(g, dot, 1, db);
                    }
                    using (SolidBrush sp = new SolidBrush(Color.FromArgb(190, 255, 244, 238)))
                    {
                        g.FillRectangle(sp, dot.X + 1, dot.Y + 1, 1, 1);
                    }
                }
            }
            return bmp;
        }

        // ---------------- 自绘循环选择器 ----------------
        public static void Selector(Graphics g, Rectangle r, string text, string caption, bool enabled)
        {
            if (r.Width < 8 || r.Height < 6) { return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle body = new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1);
            // 外围沉槽倒角（上暗下亮）
            FillGrad(g, body, 2,
                new[] { Color.FromArgb(13, 17, 19), Color.FromArgb(36, 44, 48), Color.FromArgb(58, 68, 74) },
                new[] { 0f, 0.60f, 1f }, 90f);
            using (Pen bezEdge = new Pen(Kx9.WellEdge))
            {
                Kx9.DrawRound(g, body, 2, bezEdge);
            }
            Rectangle face = new Rectangle(body.X + 1, body.Y + 1, body.Width - 2, body.Height - 2);
            FillGrad(g, face, 1,
                new[] { Color.FromArgb(22, 28, 32), Color.FromArgb(31, 38, 42), Color.FromArgb(37, 45, 50) },
                new[] { 0f, 0.55f, 1f }, 90f);
            using (Pen edge = new Pen(Kx9.DisplayEdge))
            {
                Kx9.DrawRound(g, face, 1, edge);
            }
            // 显示面玻璃反光 + 内阴影
            using (GraphicsPath fp = Kx9.Round(face, 1))
            {
                GraphicsState st = g.Save();
                g.SetClip(fp, CombineMode.Intersect);
                using (LinearGradientBrush gl = new LinearGradientBrush(
                           new Rectangle(face.X, face.Y, Math.Max(2, face.Width), Math.Max(2, face.Height / 2 + 2)),
                           Color.FromArgb(20, 196, 220, 230), Color.FromArgb(0, 196, 220, 230), 90f))
                {
                    g.FillRectangle(gl, face.X, face.Y, face.Width, face.Height / 2 + 2);
                }
                g.Restore(st);
            }
            InnerShade(g, face, 1, 4, 84, false);
            TopLine(g, face, 1, face.Y + 1, 26, 6);

            // 右侧上下箭头：金属小按键区
            int arrowW = Math.Min(18, face.Height);
            Rectangle ar = new Rectangle(face.Right - arrowW, face.Y + 1, arrowW, face.Height - 2);
            using (LinearGradientBrush ab = new LinearGradientBrush(ar,
                       enabled ? Color.FromArgb(64, 75, 82) : Color.FromArgb(42, 50, 55),
                       enabled ? Color.FromArgb(38, 46, 51) : Color.FromArgb(29, 36, 40), 90f))
            {
                g.FillRectangle(ab, ar);
            }
            using (Pen groove = new Pen(Color.FromArgb(170, 0, 0, 0)))
            {
                g.DrawLine(groove, ar.X, ar.Y, ar.X, ar.Bottom - 1);
            }
            using (Pen grooveHi = new Pen(Color.FromArgb(30, 255, 255, 255)))
            {
                g.DrawLine(grooveHi, ar.X + 1, ar.Y, ar.X + 1, ar.Bottom - 1);
            }
            int cx = ar.X + ar.Width / 2, cy = ar.Y + ar.Height / 2;
            Color ac = enabled ? Color.FromArgb(186, 198, 204) : Color.FromArgb(74, 86, 92);
            using (SolidBrush ash = new SolidBrush(Color.FromArgb(130, 0, 0, 0)))
            {
                g.FillPolygon(ash, new Point[] {
                    new Point(cx - 3, cy - 1), new Point(cx + 5, cy - 1), new Point(cx + 1, cy - 5) });
                g.FillPolygon(ash, new Point[] {
                    new Point(cx - 3, cy + 4), new Point(cx + 5, cy + 4), new Point(cx + 1, cy + 8) });
            }
            using (SolidBrush ab = new SolidBrush(ac))
            {
                g.FillPolygon(ab, new Point[] {
                    new Point(cx - 4, cy - 2), new Point(cx + 4, cy - 2), new Point(cx, cy - 6) });
                g.FillPolygon(ab, new Point[] {
                    new Point(cx - 4, cy + 3), new Point(cx + 4, cy + 3), new Point(cx, cy + 7) });
            }
            int capW = 0;
            if (!string.IsNullOrEmpty(caption))
            {
                Size cs = TextRenderer.MeasureText(g, caption, Kx9.Stencil8);
                capW = cs.Width + 7;
                TextRenderer.DrawText(g, caption, Kx9.Stencil8,
                    new Rectangle(face.X + 6, face.Y, cs.Width, face.Height),
                    enabled ? Kx9.DisplayMuted : Color.FromArgb(72, 84, 90),
                    TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            }
            Rectangle tr = new Rectangle(face.X + 6 + capW, face.Y,
                Math.Max(1, face.Width - 12 - capW - arrowW), face.Height);
            Kx9.CenterText(g, text ?? "", Kx9.Ui9, Color.FromArgb(130, 0, 0, 0),
                new Rectangle(tr.X, tr.Y + 1, tr.Width, tr.Height));
            TextRenderer.DrawText(g, text ?? "", Kx9.Ui9, tr,
                enabled ? Kx9.DisplayText : Color.FromArgb(98, 110, 116),
                TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter |
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
        // ---------------- 旋钮 ----------------
        public static void Knob(Graphics g, Rectangle r, string caption, double value, bool enabled,
                                bool scaleNumbers = false)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int capH = caption.Length > 0 ? 18 : 0;
            int side = Math.Min(r.Width, r.Height - capH) - 10;
            if (side < 12) { return; }
            string ck = "n|" + r.Width + "|" + r.Height + "|" + (enabled ? 1 : 0) + "|" +
                        (scaleNumbers ? 1 : 0) + "|" + caption;
            Bitmap mat;
            if (!_matCache.TryGetValue(ck, out mat))
            {
                mat = BuildKnobBase(r.Width, r.Height, enabled, scaleNumbers, caption ?? "");
                _matCache[ck] = mat;
            }
            g.DrawImageUnscaled(mat, r.X - KnobPad, r.Y - KnobPad);

            // ---- 动态指针 + 中心铆帽 ----
            Rectangle area = new Rectangle((r.Width - side) / 2, 5, side, side);
            float cx = r.X + area.X + side / 2f;
            float cy = r.Y + area.Y + side / 2f;
            float R = side / 2f;
            double pa = (135.0 + 270.0 * value) * Math.PI / 180.0;
            float tipR = Math.Max(2f, R - 9f);
            float px = cx + (float)Math.Cos(pa) * tipR;
            float py = cy + (float)Math.Sin(pa) * tipR;

            // 嵌槽暗线 + 漆白指针
            using (Pen groove = new Pen(Color.FromArgb(170, 0, 0, 0), 3.6f))
            {
                groove.StartCap = LineCap.Round; groove.EndCap = LineCap.Round;
                g.DrawLine(groove, cx, cy, px, py);
            }
            Color pointerCol = enabled ? Color.FromArgb(242, 238, 224) : Color.FromArgb(126, 138, 144);
            using (Pen pp = new Pen(pointerCol, 2f))
            {
                pp.StartCap = LineCap.Round; pp.EndCap = LineCap.Round;
                g.DrawLine(pp, cx, cy, px, py);
            }
            if (enabled)
            {
                using (Pen gl = new Pen(Color.FromArgb(70, 0, 0, 0), 1f))
                {
                    gl.StartCap = LineCap.Round; gl.EndCap = LineCap.Round;
                    g.DrawLine(gl, cx + 1f, cy + 1.2f, px + 1f, py + 1.2f);
                }
            }
            // 中心铆帽
            RectangleF hubF = new RectangleF(cx - 4f, cy - 4f, 8f, 8f);
            using (SolidBrush hs = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
            {
                g.FillEllipse(hs, cx - 4f, cy - 3f, 8.5f, 8.5f);
            }
            Rectangle hubI = new Rectangle((int)Math.Round(cx - 4f), (int)Math.Round(cy - 4f), 8, 8);
            using (LinearGradientBrush hb = new LinearGradientBrush(
                       hubI, enabled ? Color.FromArgb(146, 160, 168) : Color.FromArgb(82, 94, 100),
                       Color.FromArgb(20, 25, 28), 55f))
            {
                g.FillEllipse(hb, hubF);
            }
            using (Pen he = new Pen(Color.FromArgb(8, 11, 13), 1f))
            {
                g.DrawEllipse(he, hubF);
            }
            using (Pen hh = new Pen(Color.FromArgb(126, 235, 244, 250), 1f))
            {
                g.DrawArc(hh, cx - 2.4f, cy - 2.4f, 4.8f, 4.8f, 200, 74);
            }
        }

        private static Bitmap BuildKnobBase(int w, int h, bool enabled, bool scaleNumbers, string caption)
        {
            int bw = w + KnobPad * 2, bh = h + KnobPad * 2;
            Bitmap bmp = new Bitmap(bw, bh, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int capH = caption.Length > 0 ? 18 : 0;
                int side = Math.Min(w, h - capH) - 10;
                if (side < 12) { return bmp; }
                Rectangle area = new Rectangle((w - side) / 2, 5, side, side);
                float cx = area.X + side / 2f, cy = area.Y + side / 2f, R = side / 2f;

                g.TranslateTransform(KnobPad, KnobPad);

                // 落在面板上的柔影
                BloomAt(g, new Rectangle(area.X - 6, area.Y - 2, side + 12, side + 14),
                    new PointF(cx + 2f, cy + 4f), Color.FromArgb(148, 0, 0, 0), Color.FromArgb(0, 0, 0, 0),
                    Decay3, DecayF3);

                // 外圈滚花刻度（21 档，明暗浮雕）
                Color tickMain = enabled ? Kx9.Stencil : Color.FromArgb(94, 106, 112);
                Color tickMinor = enabled ? Color.FromArgb(118, 131, 138) : Color.FromArgb(76, 88, 94);
                for (int i = 0; i <= 20; i++)
                {
                    bool major = (i % 5) == 0;
                    double ang = (135.0 + 270.0 * i / 20.0) * Math.PI / 180.0;
                    float r1 = R + 4.5f, r2 = R + (major ? 9.5f : 6.5f);
                    float x1 = cx + (float)Math.Cos(ang) * r1, y1 = cy + (float)Math.Sin(ang) * r1;
                    float x2 = cx + (float)Math.Cos(ang) * r2, y2 = cy + (float)Math.Sin(ang) * r2;
                    using (Pen sh = new Pen(Color.FromArgb(160, 0, 0, 0), major ? 2f : 1.4f))
                    {
                        g.DrawLine(sh, x1, y1 + 1f, x2, y2 + 1f);
                    }
                    using (Pen tp = new Pen(major ? tickMain : tickMinor, major ? 1.6f : 1.1f))
                    {
                        g.DrawLine(tp, x1, y1, x2, y2);
                    }
                }

                // 外圈：车削铝环（左上冷光 → 右下深影）
                RectangleF bodyR = new RectangleF(area.X, area.Y, side, side);
                Rectangle bodyI = new Rectangle(area.X, area.Y, side, side);
                using (LinearGradientBrush ring = new LinearGradientBrush(bodyI,
                           Color.FromArgb(174, 188, 196), Color.FromArgb(14, 18, 21), 55f))
                {
                    ColorBlend cb = new ColorBlend(5);
                    cb.Colors = new[] { Color.FromArgb(178, 192, 200), Color.FromArgb(112, 127, 135),
                                        Color.FromArgb(62, 74, 81), Color.FromArgb(28, 35, 40), Color.FromArgb(11, 14, 17) };
                    cb.Positions = new[] { 0f, 0.20f, 0.48f, 0.78f, 1f };
                    ring.InterpolationColors = cb;
                    g.FillEllipse(ring, bodyR);
                }
                // 滚花齿纹
                for (int i = 0; i < 48; i++)
                {
                    double ang = i * Math.PI * 2.0 / 48.0;
                    bool light = (i & 1) == 0;
                    float x1 = cx + (float)Math.Cos(ang) * (R - 3.2f);
                    float y1 = cy + (float)Math.Sin(ang) * (R - 3.2f);
                    float x2 = cx + (float)Math.Cos(ang) * (R - 0.9f);
                    float y2 = cy + (float)Math.Sin(ang) * (R - 0.9f);
                    using (Pen kp = new Pen(light ? Color.FromArgb(68, 236, 246, 252) : Color.FromArgb(132, 0, 0, 0),
                                              light ? 1f : 1.2f))
                    {
                        g.DrawLine(kp, x1, y1, x2, y2);
                    }
                }
                // 外环高光弧 / 反弹光弧 / 外沿
                RectangleF hilo = new RectangleF(cx - R + 2.2f, cy - R + 2.2f, (R - 2.2f) * 2f, (R - 2.2f) * 2f);
                using (Pen ha = new Pen(Color.FromArgb(enabled ? 148 : 72, 238, 247, 252), 1.5f))
                {
                    g.DrawArc(ha, hilo, 198f, 76f);
                }
                using (Pen ba = new Pen(Color.FromArgb(enabled ? 76 : 36, 150, 178, 192), 1.2f))
                {
                    g.DrawArc(ba, hilo, 16f, 72f);
                }
                using (Pen be = new Pen(Color.FromArgb(232, 7, 10, 12), 1.2f))
                {
                    g.DrawEllipse(be, new RectangleF(area.X + 0.6f, area.Y + 0.6f, side - 1.2f, side - 1.2f));
                }

                // 内凹金属环槽（外环与顶盖之间）
                RectangleF moat = new RectangleF(cx - R + 4.6f, cy - R + 4.6f, (R - 4.6f) * 2f, (R - 4.6f) * 2f);
                using (Pen md = new Pen(Color.FromArgb(160, 0, 0, 0), 1.6f))
                {
                    g.DrawEllipse(md, moat);
                }
                using (Pen mh = new Pen(Color.FromArgb(64, 222, 236, 244), 1f))
                {
                    g.DrawArc(mh, new RectangleF(moat.X + 1f, moat.Y + 1f, moat.Width - 2f, moat.Height - 2f), 26f, 110f);
                }

                // 顶盖：黑色阳极化圆顶
                RectangleF capR = new RectangleF(area.X + 6f, area.Y + 6f, side - 12f, side - 12f);
                using (GraphicsPath cp = new GraphicsPath())
                {
                    cp.AddEllipse(capR);
                    using (PathGradientBrush pg = new PathGradientBrush(cp))
                    {
                        pg.CenterPoint = new PointF(cx - R * 0.24f, cy - R * 0.30f);
                        pg.CenterColor = enabled ? Color.FromArgb(108, 124, 134) : Color.FromArgb(66, 78, 85);
                        pg.SurroundColors = new[] { enabled ? Color.FromArgb(13, 17, 20) : Color.FromArgb(12, 16, 18) };
                        Blend bl = new Blend(3);
                        bl.Positions = new[] { 0f, 0.54f, 1f };
                        bl.Factors = new[] { 0f, 0.48f, 1f };
                        pg.Blend = bl;
                        g.FillPath(pg, cp);
                    }
                    // 顶盖上下明暗塑形
                    GraphicsState st = g.Save();
                    g.SetClip(cp, CombineMode.Intersect);
                    Rectangle capI = new Rectangle((int)capR.X, (int)capR.Y, (int)capR.Width, (int)capR.Height);
                    FillGrad(g, capI, 0,
                        new[] { Color.FromArgb(enabled ? 34 : 16, 226, 240, 248),
                                Color.FromArgb(0, 226, 240, 248),
                                Color.FromArgb(0, 0, 0, 0),
                                Color.FromArgb(enabled ? 94 : 64, 0, 0, 0) },
                        new[] { 0f, 0.28f, 0.56f, 1f }, 90f);
                    // 车削同心细纹
                    for (int k = 1; k <= 3; k++)
                    {
                        float inset = 2.4f * k;
                        using (Pen gp = new Pen(Color.FromArgb(k % 2 == 0 ? 16 : 12, 255, 255, 255), 1f))
                        {
                            g.DrawEllipse(gp, new RectangleF(capR.X + inset, capR.Y + inset,
                                Math.Max(2f, capR.Width - inset * 2f), Math.Max(2f, capR.Height - inset * 2f)));
                        }
                    }
                    // 柔光罩高光
                    int hw = (int)(R * 0.98f), hh = (int)(R * 0.62f);
                    Rectangle soft = new Rectangle((int)(cx - R * 0.60f), (int)(cy - R * 0.68f), Math.Max(4, hw), Math.Max(4, hh));
                    Bloom(g, soft, Color.FromArgb(enabled ? 66 : 28, 255, 252, 244), Color.FromArgb(0, 255, 252, 244),
                        Decay3, DecayF3);
                    g.Restore(st);
                }
                using (Pen ce = new Pen(Color.FromArgb(215, 5, 8, 10), 1.2f))
                {
                    g.DrawEllipse(ce, capR);
                }
                RectangleF crisp = new RectangleF(capR.X + 1.8f, capR.Y + 1.8f, capR.Width - 3.6f, capR.Height - 3.6f);
                using (Pen cha = new Pen(Color.FromArgb(enabled ? 132 : 60, 236, 246, 252), 1.5f))
                {
                    g.DrawArc(cha, crisp, 202f, 70f);
                }
                using (Pen cba = new Pen(Color.FromArgb(enabled ? 76 : 34, 124, 154, 170), 1.1f))
                {
                    g.DrawArc(cba, crisp, 18f, 68f);
                }

                // 文字：刻度数字 / 标题（重置变换后直接按位图坐标写）
                g.ResetTransform();
                if (scaleNumbers)
                {
                    for (int i = 0; i <= 10; i += 2)
                    {
                        double ang = (135.0 + 270.0 * i / 10.0) * Math.PI / 180.0;
                        float tx = cx + (float)Math.Cos(ang) * (R + 15f) + KnobPad;
                        float ty = cy + (float)Math.Sin(ang) * (R + 15f) + KnobPad;
                        string label = i.ToString();
                        Size sz = TextRenderer.MeasureText(g, label, Kx9.Stencil8);
                        Point at = new Point((int)Math.Round(tx - sz.Width / 2f), (int)Math.Round(ty - sz.Height / 2f));
                        TextRenderer.DrawText(g, label, Kx9.Stencil8, new Point(at.X + 1, at.Y + 1),
                            Color.FromArgb(150, 0, 0, 0), TextFormatFlags.NoPrefix);
                        TextRenderer.DrawText(g, label, Kx9.Stencil8, at,
                            enabled ? Color.FromArgb(180, 193, 200) : Color.FromArgb(98, 110, 116),
                            TextFormatFlags.NoPrefix);
                    }
                }
                if (capH > 0)
                {
                    Kx9.CenterText(g, caption, Kx9.Stencil8,
                        enabled ? Color.FromArgb(180, 193, 200) : Color.FromArgb(102, 114, 120),
                        new Rectangle(KnobPad, KnobPad + h - capH, w, capH));
                }
            }
            return bmp;
        }

        // ---------------- VU 表 ----------------
        private static void VuGeom(Rectangle r, out int pivotX, out int pivotY, out int radius)
        {
            Rectangle face = new Rectangle(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
            pivotX = face.X + face.Width / 2;
            pivotY = face.Bottom - 6;
            radius = Math.Min(face.Width / 2 - 20, face.Height - 30);
            if (radius < 10) { radius = 10; }
        }

        public static void Vu(Graphics g, Rectangle r, string title, double level)
        {
            if (r.Width < 20 || r.Height < 20) { return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            string ck = "v|" + r.Width + "|" + r.Height + "|" + title;
            Bitmap face;
            if (!_matCache.TryGetValue(ck, out face))
            {
                face = BuildVuFace(r.Width, r.Height, title);
                _matCache[ck] = face;
            }
            g.DrawImageUnscaled(face, r.X, r.Y);

            int pivotX, pivotY, radius;
            VuGeom(r, out pivotX, out pivotY, out radius);
            double na = (-160.0 + 140.0 * level) * Math.PI / 180.0;
            float tipX = pivotX + (float)Math.Cos(na) * (radius - 2f);
            float tipY = pivotY + (float)Math.Sin(na) * (radius - 2f);

            // 指针：落在表盘上的细影 + 墨黑针体（根部略粗）
            using (Pen nshadow = new Pen(Color.FromArgb(58, 0, 0, 0), 1.8f))
            {
                nshadow.StartCap = LineCap.Round; nshadow.EndCap = LineCap.Round;
                g.DrawLine(nshadow, pivotX + 1.4f, pivotY + 2f, tipX + 1.4f, tipY + 2f);
            }
            using (Pen needle = new Pen(Color.FromArgb(31, 27, 20), 1.9f))
            {
                needle.StartCap = LineCap.Round; needle.EndCap = LineCap.Round;
                g.DrawLine(needle, pivotX, pivotY, tipX, tipY);
            }
            using (Pen ncore = new Pen(Color.FromArgb(100, 90, 76), 0.9f))
            {
                g.DrawLine(ncore, pivotX, pivotY,
                    pivotX + (float)Math.Cos(na) * (radius * 0.55f), pivotY + (float)Math.Sin(na) * (radius * 0.55f));
            }

            // 中心轴承帽（金属小圆帽 + 高光）
            using (SolidBrush hs = new SolidBrush(Color.FromArgb(90, 0, 0, 0)))
            {
                g.FillEllipse(hs, pivotX - 3.6f, pivotY - 2.4f, 8.6f, 8.6f);
            }
            using (LinearGradientBrush hub = new LinearGradientBrush(
                       new Rectangle(pivotX - 4, pivotY - 4, 9, 9),
                       Color.FromArgb(112, 106, 92), Color.FromArgb(22, 19, 15), 55f))
            {
                g.FillEllipse(hub, pivotX - 4f, pivotY - 4f, 8.6f, 8.6f);
            }
            using (Pen he = new Pen(Color.FromArgb(13, 11, 8), 1f))
            {
                g.DrawEllipse(he, pivotX - 4f, pivotY - 4f, 8.6f, 8.6f);
            }
            using (SolidBrush hd = new SolidBrush(Color.FromArgb(150, 244, 236, 218)))
            {
                g.FillEllipse(hd, pivotX - 2.2f, pivotY - 2.3f, 2.4f, 2.0f);
            }
        }

        private static Bitmap BuildVuFace(int w, int h, string title)
        {
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                // 外框（沉入面板的深色表框）
                Rectangle outer = new Rectangle(0, 0, w - 1, h - 1);
                FillGrad(g, outer, 2,
                    new[] { Color.FromArgb(54, 64, 70), Color.FromArgb(28, 34, 38), Color.FromArgb(14, 18, 20) },
                    new[] { 0f, 0.45f, 1f }, 90f);
                Rectangle face = new Rectangle(1, 1, w - 2, h - 2);
                // 象牙色表盘纸：左上受光 → 右下略旧
                FillGrad(g, face, 1,
                    new[] { Color.FromArgb(243, 238, 225), Color.FromArgb(232, 226, 211),
                            Color.FromArgb(221, 214, 197), Color.FromArgb(206, 198, 178) },
                    new[] { 0f, 0.34f, 0.70f, 1f }, 58f);

                using (GraphicsPath fp = Kx9.Round(face, 1))
                {
                    GraphicsState st = g.Save();
                    g.SetClip(fp, CombineMode.Intersect);
                    PaperTexture(g, face);
                    // 左上油灯暖光
                    Bloom(g, new Rectangle(face.X - face.Width / 4, face.Y - face.Height / 3,
                        face.Width, face.Height),
                        Color.FromArgb(46, 255, 250, 232), Color.FromArgb(0, 255, 250, 232), Decay3, DecayF3);
                    // 右下角暗角 + 玻璃内阴影
                    Bloom(g, new Rectangle(face.X + face.Width / 3, face.Y + face.Height / 2,
                        face.Width * 3 / 4, face.Height * 3 / 4),
                        Color.FromArgb(34, 88, 66, 38), Color.FromArgb(0, 88, 66, 38), Decay3, DecayF3);
                    g.Restore(st);
                }
                InnerShade(g, face, 1, Math.Max(5, h / 9), 108, true);

                int pivotX, pivotY, radius;
                VuGeom(new Rectangle(0, 0, w, h), out pivotX, out pivotY, out radius);

                // 刻度弧：主线 + 红区
                RectangleF arcR = new RectangleF(pivotX - radius, pivotY - radius,
                    radius * 2f, radius * 2f);
                using (Pen baseArc = new Pen(Color.FromArgb(196, 64, 54, 41), 1.4f))
                {
                    g.DrawArc(baseArc, arcR, -160f, 140f);
                }
                using (Pen redArc = new Pen(Color.FromArgb(232, 174, 60, 44), 2.5f))
                {
                    g.DrawArc(redArc, arcR, -48f, 28f);
                }
                // 刻度线
                for (int i = 0; i <= 10; i++)
                {
                    double a = (-160.0 + 140.0 * i / 10.0) * Math.PI / 180.0;
                    bool red = i >= 8;
                    bool major = (i % 5) == 0;
                    float r1 = radius - 4f;
                    float r2 = r1 - (major ? 6.4f : 3.6f);
                    using (Pen tp = new Pen(red ? Color.FromArgb(210, 174, 62, 44) : Color.FromArgb(220, 52, 44, 34),
                                            major ? 1.7f : 1.05f))
                    {
                        g.DrawLine(tp, pivotX + (float)Math.Cos(a) * r1, pivotY + (float)Math.Sin(a) * r1,
                            pivotX + (float)Math.Cos(a) * r2, pivotY + (float)Math.Sin(a) * r2);
                    }
                }
                // 关键刻度数字（3 个，落在弧线外侧，避开指针与红区）
                int[] idxs = { 0, 5, 10 };
                string[] labels = { "-20", "-5", "+3" };
                float labelR = radius + 11f;
                for (int k = 0; k < idxs.Length; k++)
                {
                    int i = idxs[k];
                    double a = (-160.0 + 140.0 * i / 10.0) * Math.PI / 180.0;
                    float tx = pivotX + (float)Math.Cos(a) * labelR;
                    float ty = pivotY + (float)Math.Sin(a) * labelR;
                    InkTextCenter(g, labels[k], Kx9.Stencil7,
                        i >= 8 ? Color.FromArgb(176, 58, 42) : Color.FromArgb(80, 68, 50),
                        new RectangleF(tx - 20f, ty - 8f, 40f, 16f));
                }
                // 标题
                InkText(g, title, Kx9.Stencil8, Color.FromArgb(62, 53, 40), face.X + 4f, face.Y + 1f);

                // 玻璃罩：柔和竖向反光 + 斜向反光带
                using (GraphicsPath fp = Kx9.Round(face, 1))
                {
                    GraphicsState st = g.Save();
                    g.SetClip(fp, CombineMode.Intersect);
                    using (LinearGradientBrush gl = new LinearGradientBrush(
                               new Rectangle(face.X, face.Y, Math.Max(2, face.Width), Math.Max(2, face.Height)),
                               Color.FromArgb(30, 255, 255, 250), Color.FromArgb(0, 255, 255, 250), 90f))
                    {
                        ColorBlend cb = new ColorBlend(3);
                        cb.Colors = new[] { Color.FromArgb(36, 255, 255, 250), Color.FromArgb(10, 255, 255, 250),
                                            Color.FromArgb(0, 255, 255, 250) };
                        cb.Positions = new[] { 0f, 0.36f, 1f };
                        gl.InterpolationColors = cb;
                        g.FillRectangle(gl, face);
                    }
                    Point[] band = new Point[] {
                        new Point(face.X + face.Width * 48 / 100, face.Y),
                        new Point(face.X + face.Width * 72 / 100, face.Y),
                        new Point(face.X + face.Width * 30 / 100, face.Bottom),
                        new Point(face.X + face.Width * 12 / 100, face.Bottom)
                    };
                    using (LinearGradientBrush gb = new LinearGradientBrush(
                               new Rectangle(face.X, face.Y, Math.Max(2, face.Width), Math.Max(2, face.Height)),
                               Color.FromArgb(22, 255, 255, 252), Color.FromArgb(0, 255, 255, 252), 90f))
                    {
                        g.FillPolygon(gb, band);
                    }
                    // 玻璃左上边缘细亮线
                    using (Pen gl2 = new Pen(Color.FromArgb(66, 255, 255, 250)))
                    {
                        g.DrawLine(gl2, face.X + 3, face.Y + 1, face.X + face.Width / 3, face.Y + 1);
                    }
                    g.Restore(st);
                }
                // 内压边与外框高光
                using (Pen edge = new Pen(Color.FromArgb(23, 20, 16), 1.4f))
                {
                    Kx9.DrawRound(g, face, 1, edge);
                }
                BottomLine(g, outer, 2, h - 2, 14, 34, Color.FromArgb(196, 214, 224));
                using (Pen oe = new Pen(Color.FromArgb(8, 11, 13)))
                {
                    Kx9.DrawRound(g, outer, 2, oe);
                }
            }
            return bmp;
        }

        // ---------------- 喇叭罩 ----------------
        private static Bitmap _grilleCache;
        private static Size _grilleSize;

        public static void Grille(Graphics g, Rectangle r)
        {
            if (r.Width < 10 || r.Height < 10) { return; }
            Bitmap baked = LoadAsset("grille");
            if (baked != null)
            {
                InterpolationMode old = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(baked, r);
                g.InterpolationMode = old;
                return;
            }
            if (_grilleCache == null || _grilleSize != r.Size)
            {
                if (_grilleCache != null) { _grilleCache.Dispose(); }
                _grilleCache = BakeGrille(r.Size);
                _grilleSize = r.Size;
            }
            g.DrawImageUnscaled(_grilleCache, r.Location);
        }

        private static Bitmap BakeGrille(Size size)
        {
            int w = Math.Max(10, size.Width), h = Math.Max(10, size.Height);
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int cx = w / 2, cy = h / 2;
                int outer = Math.Min(w, h) / 2 - 1;
                int ring = Math.Max(6, outer / 9);
                int mesh = outer - ring;
                using (LinearGradientBrush lb = new LinearGradientBrush(
                           new Rectangle(cx - outer, cy - outer, outer * 2, outer * 2),
                           Color.FromArgb(120, 132, 140), Color.FromArgb(36, 43, 47), 55f))
                {
                    g.FillEllipse(lb, cx - outer, cy - outer, outer * 2, outer * 2);
                }
                using (Pen hl = new Pen(Color.FromArgb(110, 220, 228, 232)))
                {
                    g.DrawArc(hl, cx - outer + 1, cy - outer + 1, outer * 2 - 2, outer * 2 - 2, 190, 120);
                }
                Rectangle mr = new Rectangle(cx - mesh, cy - mesh, mesh * 2, mesh * 2);
                using (LinearGradientBrush mb = new LinearGradientBrush(mr,
                           Color.FromArgb(32, 38, 42), Color.FromArgb(10, 13, 14), 60f))
                {
                    g.FillEllipse(mb, mr);
                }
                using (SolidBrush hole = new SolidBrush(Color.FromArgb(220, 6, 8, 9)))
                using (Pen rim = new Pen(Color.FromArgb(60, 160, 172, 180)))
                {
                    for (int rad = 4; rad < mesh - 2; rad += 5)
                    {
                        double step = Math.Max(6.0, 5.0 / Math.Max(0.2, rad / 40.0));
                        for (double a = 0; a < 360; a += step)
                        {
                            double rr = a * Math.PI / 180.0;
                            int x = cx + (int)Math.Round(Math.Cos(rr) * rad);
                            int y = cy + (int)Math.Round(Math.Sin(rr) * rad);
                            g.FillEllipse(hole, x - 1, y - 1, 2.4f, 2.4f);
                            g.DrawArc(rim, x - 1.4f, y - 0.6f, 2.8f, 2.8f, 20, 140);
                        }
                    }
                }
                using (SolidBrush hub = new SolidBrush(Color.FromArgb(26, 31, 35)))
                {
                    g.FillEllipse(hub, cx - ring / 2, cy - ring / 2, ring, ring);
                }
            }
            return bmp;
        }

        // ---------------- 监听响应铭牌（填充监控列下方留白） ----------------
        /// <summary>RESPONSE 铭牌的听感关键频率刻度（Hz），与竖网格线一一对应。</summary>
        public static readonly double[] ResponseTicksHz = { 20.0, 100.0, 1000.0, 5000.0, 20000.0 };

        /// <summary>把频率映射到 RESPONSE 对数横轴位置 0..1（静态层与动态层共用）。</summary>
        public static double ResponseT(double hz)
        {
            double span = Math.Log(SpectrumTap.BandHighHz / SpectrumTap.BandLowHz);
            double t = Math.Log(hz / SpectrumTap.BandLowHz) / span;
            if (t < 0) { t = 0; }
            if (t > 1) { t = 1; }
            return t;
        }

        /// <summary>第 band 个对数频段的中心频率（Hz）。</summary>
        public static double ResponseBandCenterHz(int band)
        {
            return SpectrumTap.BandLowHz *
                   Math.Pow(SpectrumTap.BandHighHz / SpectrumTap.BandLowHz,
                            (band + 0.5) / SpectrumTap.Bands);
        }

        /// <summary>RESPONSE 刻度的短标签。</summary>
        public static string ResponseTickLabel(double hz)
        {
            if (hz >= 20000.0) { return "20k"; }
            if (hz >= 5000.0) { return "5k"; }
            if (hz >= 1000.0) { return "1k"; }
            if (hz >= 100.0) { return "100"; }
            return "20";
        }

        public static void ResponsePlate(Graphics g, Rectangle r)
        {
            if (r.Width < 140 || r.Height < 64) { return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // 压在面板上的小投影
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
            {
                Kx9.FillRound(g, new Rectangle(r.X + 1, r.Y + 2, r.Width - 1, r.Height - 1), 3, sh);
            }
            // 象牙色亚光纸面：左上亮、右下旧
            FillGrad(g, r, 3,
                new[] { Color.FromArgb(241, 236, 220), Color.FromArgb(228, 222, 205),
                        Color.FromArgb(215, 208, 189), Color.FromArgb(202, 194, 174) },
                new[] { 0f, 0.34f, 0.70f, 1f }, 58f);
            using (GraphicsPath pp = Kx9.Round(r, 3))
            {
                GraphicsState st = g.Save();
                g.SetClip(pp, CombineMode.Intersect);
                PaperTexture(g, r);
                Bloom(g, new Rectangle(r.X - r.Width / 4, r.Y - r.Height / 3, r.Width, r.Height),
                    Color.FromArgb(46, 255, 250, 234), Color.FromArgb(0, 255, 250, 234), Decay3, DecayF3);
                g.Restore(st);
            }
            InnerShade(g, r, 3, 7, 58, true);
            using (Pen edge = new Pen(Color.FromArgb(18, 23, 25)))
            {
                Kx9.DrawRound(g, r, 3, edge);
            }
            using (Pen hi = new Pen(Color.FromArgb(128, 255, 255, 255)))
            {
                g.DrawLine(hi, r.X + 4, r.Y + 1, r.Right - 5, r.Y + 1);
            }
            BottomLine(g, r, 3, r.Bottom - 1, 20, 44, Color.FromArgb(196, 214, 224));

            // 双线压印内框
            using (Pen inEdge = new Pen(Color.FromArgb(84, 92, 76, 52)))
            {
                g.DrawRectangle(inEdge, r.X + 4, r.Y + 4, r.Width - 9, r.Height - 9);
            }
            using (Pen inHi = new Pen(Color.FromArgb(64, 255, 250, 236)))
            {
                g.DrawRectangle(inHi, r.X + 5, r.Y + 5, r.Width - 11, r.Height - 11);
            }
            Screw(g, new Point(r.X + 9, r.Y + 9), 5);
            Screw(g, new Point(r.Right - 10, r.Y + 9), 5);
            Screw(g, new Point(r.X + 9, r.Bottom - 10), 5);
            Screw(g, new Point(r.Right - 10, r.Bottom - 10), 5);

            InkText(g, "RESPONSE", Kx9.Stencil8, Color.FromArgb(62, 51, 36), r.X + 16f, r.Y + 6f);

            Rectangle chart = ResponseChartRect(r);
            // 窄缩放下只保留两端刻度，避免中间数字挤在一起
            bool simpleTicks = chart.Width < 120;
            using (Pen grid = new Pen(Color.FromArgb(70, 107, 92, 66)))
            {
                for (int i = 0; i < ResponseTicksHz.Length; i++)
                {
                    if (simpleTicks && i > 0 && i < ResponseTicksHz.Length - 1) { continue; }
                    int gx = chart.X + (int)Math.Round(ResponseT(ResponseTicksHz[i]) * (chart.Width - 1));
                    g.DrawLine(grid, gx, chart.Y, gx, chart.Bottom);
                }
                for (int i = 0; i <= 2; i++)
                {
                    int gy = chart.Y + chart.Height * i / 2;
                    g.DrawLine(grid, chart.X, gy, chart.Right, gy);
                }
            }
            Color axInk = Color.FromArgb(84, 70, 48);
            float labelY = chart.Bottom + 2f;
            for (int i = 0; i < ResponseTicksHz.Length; i++)
            {
                if (simpleTicks && i > 0 && i < ResponseTicksHz.Length - 1) { continue; }
                double hz = ResponseTicksHz[i];
                float cx = chart.X + (float)ResponseT(hz) * (chart.Width - 1);
                const float boxW = 32f;
                float left = cx - boxW / 2f;
                if (left < r.X + 4f) { left = r.X + 4f; }
                if (left + boxW > r.Right - 4f) { left = r.Right - 4f - boxW; }
                InkTextCenter(g, ResponseTickLabel(hz), Kx9.Stencil8, axInk,
                    new RectangleF(left, labelY, boxW, 14f));
            }
        }

        /// <summary>RESPONSE 铭牌内曲线区域的矩形（与 ResponsePlate 的排版保持一致）。</summary>
        public static Rectangle ResponseChartRect(Rectangle plate)
        {
            return new Rectangle(plate.X + 24, plate.Y + 24, plate.Width - 48,
                                 Math.Max(16, plate.Height - 48));
        }

        /// <summary>
        /// RESPONSE 曲线：<paramref name="bands"/> 为 0..1 的对数频段分布（低→高），
        /// null 时画静态校准平线。<paramref name="note"/> 是右上角的状态小字（LIVE / AVG / HOLD）。
        /// 纸面与网格属于静态层，这里只画红墨曲线，因此可以高频重绘。
        /// </summary>
        public static void ResponseCurve(Graphics g, Rectangle plate, Rectangle chart,
                                         float[] bands, string note)
        {
            if (chart.Width < 8 || chart.Height < 6) { return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (note != null)
            {
                SizeF ns = InkSize(g, note, Kx9.Stencil8);
                float nx = plate.Right - 16f - ns.Width;
                float ny = plate.Y + 6f;
                InkText(g, note, Kx9.Stencil8, Color.FromArgb(120, 96, 64), nx, ny);
                if (note == "LIVE")
                {
                    using (SolidBrush dot = new SolidBrush(Color.FromArgb(210, 168, 60, 44)))
                    {
                        g.FillEllipse(dot, nx - 7f, ny + 3f, 4.2f, 4.2f);
                    }
                }
            }

            int count = bands == null ? 41 : bands.Length;
            if (count < 2) { return; }
            Point[] pts = new Point[count];
            for (int i = 0; i < count; i++)
            {
                double u = i / (double)(count - 1);
                double t = (bands != null && bands.Length == SpectrumTap.Bands)
                         ? ResponseT(ResponseBandCenterHz(i)) : u;
                double gain;
                if (bands == null)
                {
                    if (u < 0.13) { double q = (0.13 - u) / 0.13; gain = 0.84 - q * q * 0.62; }
                    else if (u > 0.85) { double q = (u - 0.85) / 0.15; gain = 0.84 - q * q * 0.62; }
                    else { gain = 0.84 - Math.Abs(u - 0.49) * 0.05; }
                }
                else
                {
                    gain = bands[i];
                }
                if (gain < 0) { gain = 0; }
                if (gain > 1) { gain = 1; }
                int px = chart.X + (int)Math.Round(t * (chart.Width - 1));
                int py = chart.Bottom - 2 - (int)Math.Round(gain * (chart.Height - 4));
                pts[i] = new Point(px, py);
            }

            // 曲线下方的淡墨晕染：读的是「能量分布」而不只是一条线
            if (bands != null)
            {
                using (GraphicsPath area = new GraphicsPath())
                {
                    area.AddLines(pts);
                    area.AddLine(pts[pts.Length - 1].X, chart.Bottom - 1, pts[0].X, chart.Bottom - 1);
                    area.CloseFigure();
                    using (SolidBrush wash = new SolidBrush(Color.FromArgb(30, 168, 60, 44)))
                    {
                        g.FillPath(wash, area);
                    }
                }
            }

            // 红墨曲线：先落淡影再画主线，像真的印在纸上
            using (Pen inkSh = new Pen(Color.FromArgb(50, 70, 30, 20), 2.2f))
            {
                inkSh.LineJoin = LineJoin.Round;
                Point[] shp = new Point[pts.Length];
                for (int i = 0; i < pts.Length; i++) { shp[i] = new Point(pts[i].X, pts[i].Y + 1); }
                g.DrawLines(inkSh, shp);
            }
            using (Pen bleed = new Pen(Color.FromArgb(38, 168, 60, 44), 3.2f))
            {
                bleed.LineJoin = LineJoin.Round;
                g.DrawLines(bleed, pts);
            }
            using (Pen curve = new Pen(Color.FromArgb(228, 168, 60, 44), 1.8f))
            {
                curve.LineJoin = LineJoin.Round;
                g.DrawLines(curve, pts);
            }
        }

        // ---------------- 铭牌 ----------------
        public static void Plate(Graphics g, Rectangle r, string[] lines)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rc = new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1);
            // 蚀刻金属铭牌：略高出面板的拉丝牌
            FillGrad(g, rc, 2,
                new[] { Color.FromArgb(61, 72, 78), Color.FromArgb(46, 55, 60),
                        Color.FromArgb(35, 42, 47), Color.FromArgb(26, 32, 36) },
                new[] { 0f, 0.34f, 0.70f, 1f }, 90f);
            using (GraphicsPath bp = Kx9.Round(rc, 2))
            {
                GraphicsState st = g.Save();
                g.SetClip(bp, CombineMode.Intersect);
                MetalTexture(g, rc);
                using (LinearGradientBrush sl = new LinearGradientBrush(
                           new Rectangle(rc.X, rc.Y, Math.Max(2, rc.Width), Math.Max(2, rc.Height)),
                           Color.FromArgb(20, 220, 236, 244), Color.FromArgb(0, 220, 236, 244), 35f))
                {
                    g.FillRectangle(sl, rc);
                }
                g.Restore(st);
            }
            InnerShade(g, rc, 2, 5, 60, true);
            using (Pen border = new Pen(Color.FromArgb(9, 12, 14)))
            {
                Kx9.DrawRound(g, rc, 2, border);
            }
            TopLine(g, rc, 2, rc.Y + 1, 50, 10);
            BottomLine(g, rc, 2, rc.Bottom - 2, 8, 22, Color.FromArgb(196, 214, 224));
            int y = r.Y + 3;
            for (int i = 0; i < lines.Length; i++)
            {
                Color ink = i == 0 ? Color.FromArgb(224, 225, 214) : Color.FromArgb(146, 160, 166);
                Rectangle tr = new Rectangle(r.X + 2, y, r.Width - 4, 13);
                Kx9.CenterText(g, lines[i], Kx9.Stencil8, Color.FromArgb(150, 0, 0, 0),
                    new Rectangle(tr.X, tr.Y + 1, tr.Width, tr.Height));
                Kx9.CenterText(g, lines[i], Kx9.Stencil8, ink, tr);
                y += 13;
            }
        }

        // ---------------- 拨杆开关 ----------------
        public static void Toggle(Graphics g, Rectangle r, bool on, bool enabled, string text)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int tw = 30, th = 14;
            int ty = r.Y + Math.Max(0, (r.Height - th) / 2);
            Rectangle track = new Rectangle(r.X + 1, ty, tw, th);
            // 沉槽导轨：上暗下亮的倒角 + 开关暖色内晕
            if (enabled && on)
            {
                FillGrad(g, track, 3,
                    new[] { Color.FromArgb(84, 61, 26), Color.FromArgb(52, 39, 20), Color.FromArgb(35, 27, 15) },
                    new[] { 0f, 0.5f, 1f }, 90f);
            }
            else
            {
                FillGrad(g, track, 3,
                    enabled
                        ? new[] { Color.FromArgb(12, 16, 18), Color.FromArgb(26, 32, 36), Color.FromArgb(43, 51, 56) }
                        : new[] { Color.FromArgb(18, 22, 25), Color.FromArgb(26, 32, 35), Color.FromArgb(34, 40, 44) },
                    new[] { 0f, 0.55f, 1f }, 90f);
            }
            using (Pen border = new Pen(Kx9.WellEdge))
            {
                Kx9.DrawRound(g, track, 3, border);
            }
            InnerShade(g, track, 3, 4, 92, false);
            using (Pen trackHi = new Pen(Color.FromArgb(enabled && on ? 84 : 38, 196, 216, 228)))
            {
                g.DrawLine(trackHi, track.X + 3, track.Bottom - 1, track.Right - 4, track.Bottom - 1);
            }

            int kd = th - 4;
            int kx = on ? track.Right - kd - 2 : track.X + 2;
            Rectangle knob = new Rectangle(kx, ty + 2, kd, kd);
            // 拨块投影
            using (SolidBrush ks = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
            {
                Kx9.FillRound(g, new Rectangle(knob.X, knob.Y + 1, knob.Width, knob.Height), 2, ks);
            }
            Color kt, kb;
            if (!enabled)
            {
                kt = Color.FromArgb(92, 104, 110); kb = Color.FromArgb(50, 59, 64);
            }
            else if (on)
            {
                kt = Color.FromArgb(236, 242, 245); kb = Color.FromArgb(150, 163, 170);
            }
            else
            {
                kt = Color.FromArgb(212, 222, 228); kb = Color.FromArgb(119, 132, 139);
            }
            FillGrad(g, knob, 2,
                new[] { kt, Mix(kt, kb, 0.55f), kb }, new[] { 0f, 0.5f, 1f }, 90f);
            using (Pen ke = new Pen(Color.FromArgb(10, 13, 15)))
            {
                Kx9.DrawRound(g, knob, 2, ke);
            }
            if (enabled)
            {
                TopLine(g, knob, 2, knob.Y + 1, 112, 40);
            }
            Rectangle tr = new Rectangle(r.X + tw + 6, r.Y, Math.Max(0, r.Width - tw - 6), r.Height);
            TextRenderer.DrawText(g, text, Kx9.Ui9, tr,
                enabled ? Kx9.PanelText : Color.FromArgb(112, 124, 130),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        // ---------------- 螺丝 ----------------
        public static void Screw(Graphics g, Point p, int size)
        {
            if (size < 3) { return; }
            float r = size / 2f;
            RectangleF rf = new RectangleF(p.X - r, p.Y - r, size, size);
            // 沉孔阴影 + 右下孔沿反光
            using (SolidBrush seat = new SolidBrush(Color.FromArgb(112, 0, 0, 0)))
            {
                g.FillEllipse(seat, p.X - r - 0.6f, p.Y - r - 0.1f, size + 1.6f, size + 1.6f);
            }
            using (Pen lip = new Pen(Color.FromArgb(52, 220, 234, 242), 0.8f))
            {
                g.DrawArc(lip, p.X - r - 0.5f, p.Y - r, size + 1.4f, size + 1.4f, 18f, 84f);
            }
            // 不锈钢圆头：左上冷光 → 右下暗
            Rectangle ri = new Rectangle((int)Math.Round(p.X - r), (int)Math.Round(p.Y - r), size, size);
            using (LinearGradientBrush b = new LinearGradientBrush(
                       ri, Color.FromArgb(218, 227, 232), Color.FromArgb(30, 37, 42), 52f))
            {
                ColorBlend cb = new ColorBlend(4);
                cb.Colors = new[] { Color.FromArgb(224, 232, 236), Color.FromArgb(150, 163, 170),
                                    Color.FromArgb(75, 87, 94), Color.FromArgb(28, 34, 38) };
                cb.Positions = new[] { 0f, 0.34f, 0.70f, 1f };
                b.InterpolationColors = cb;
                g.FillEllipse(b, rf);
            }
            // 头部高光弧
            float ins = Math.Max(0.7f, size / 10f);
            using (Pen hl = new Pen(Color.FromArgb(150, 255, 255, 255), Math.Max(0.8f, size / 12f)))
            {
                g.DrawArc(hl, p.X - r + ins, p.Y - r + ins, size - ins * 2f, size - ins * 2f, 198f, 72f);
            }
            // 一字槽：暗槽 + 下沿受光
            float rad = 28f * (float)Math.PI / 180f;
            float dx = (float)Math.Cos(rad) * size * 0.30f;
            float dy = (float)Math.Sin(rad) * size * 0.30f;
            using (Pen slot = new Pen(Color.FromArgb(10, 14, 16), Math.Max(1f, size / 8f)))
            {
                slot.StartCap = LineCap.Round; slot.EndCap = LineCap.Round;
                g.DrawLine(slot, p.X - dx, p.Y - dy, p.X + dx, p.Y + dy);
            }
            using (Pen slh = new Pen(Color.FromArgb(76, 255, 255, 255), Math.Max(0.7f, size / 20f)))
            {
                g.DrawLine(slh, p.X - dx * 0.9f, p.Y - dy * 0.9f + 1.1f, p.X + dx * 0.9f, p.Y + dy * 0.9f + 1.1f);
            }
            // 外沿压暗
            using (Pen rim = new Pen(Color.FromArgb(190, 8, 11, 13), Math.Max(0.9f, size / 12f)))
            {
                g.DrawEllipse(rim, rf);
            }
        }

    }
}
