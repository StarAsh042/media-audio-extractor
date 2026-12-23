using System;
using System.Drawing;
using System.Drawing.Drawing2D;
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

        protected override void OnPaint(PaintEventArgs e) { _owner.PaintMachine(e.Graphics); }
        protected override void OnMouseDown(MouseEventArgs e) { _owner.CanvasMouseDown(e); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { _owner.CanvasMouseMove(e); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _owner.CanvasMouseUp(e); base.OnMouseUp(e); }
        protected override void OnMouseLeave(EventArgs e) { _owner.CanvasMouseLeave(); base.OnMouseLeave(e); }
        protected override void OnDoubleClick(EventArgs e) { _owner.CanvasDoubleClick(); base.OnDoubleClick(e); }
    }

    // ------------------------------------------------------------------
    //  KX-9 绘制库：静态材质（机壳/面板/铭牌/喇叭罩/走纸）与动态部件（键/旋钮/表/灯）
    // ------------------------------------------------------------------
    internal static class KxPaint
    {
        private static readonly Pen RidgePen = new Pen(Color.FromArgb(70, 20, 10, 6));
        private static readonly Pen RidgeLightPen = new Pen(Color.FromArgb(46, 205, 165, 125));

        // ---------------- 机壳 ----------------
        public static void Case(Graphics g, Size size)
        {
            int w = Math.Max(1, size.Width), h = Math.Max(1, size.Height);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rc = new Rectangle(0, 0, w, h);
            using (LinearGradientBrush b = new LinearGradientBrush(rc, Kx9.CaseLight, Kx9.CaseDark, 65f)) { g.FillRectangle(b, rc); }
            Random rnd = new Random(4242);
            using (SolidBrush grain = new SolidBrush(Color.FromArgb(10, 20, 24, 16)))
            {
                for (int i = 0; i < 320; i++)
                {
                    int x = rnd.Next(w), y = rnd.Next(h);
                    g.FillRectangle(grain, x, y, rnd.Next(1, 6), 1);
                }
            }
            using (Pen sp = new Pen(Color.FromArgb(14, 224, 226, 198), 1f))
            {
                for (int i = 0; i < 20; i++)
                {
                    int x = rnd.Next(w), y = rnd.Next(h);
                    int len = rnd.Next(10, 80);
                    g.DrawLine(sp, x, y, Math.Min(w, x + len), y + rnd.Next(-1, 2));
                }
            }
            // 多倍频斑驳 + 底部积灰：旧军漆的明暗不均
            Random mottle = new Random(8123);
            using (SolidBrush dark = new SolidBrush(Color.FromArgb(13, 18, 22, 12)))
            using (SolidBrush light = new SolidBrush(Color.FromArgb(11, 214, 218, 186)))
            {
                for (int i = 0; i < 36; i++)
                {
                    int x = mottle.Next(w), y = mottle.Next(h);
                    g.FillEllipse(i % 2 == 0 ? dark : light, x, y,
                        mottle.Next(20, 90), mottle.Next(15, 60));
                }
            }
            using (LinearGradientBrush dust = new LinearGradientBrush(
                       new Rectangle(0, h - 26, w, 26),
                       Color.FromArgb(0, 40, 34, 22), Color.FromArgb(52, 40, 34, 22), 90f))
            {
                g.FillRectangle(dust, 0, h - 26, w, 26);
            }
            using (Pen hl = new Pen(Color.FromArgb(70, 220, 224, 196)))
            {
                g.DrawLine(hl, 2, 2, w - 3, 2);
                g.DrawLine(hl, 2, 2, 2, h - 3);
            }
            using (Pen sh = new Pen(Color.FromArgb(90, 10, 12, 8)))
            {
                g.DrawLine(sh, 2, h - 3, w - 3, h - 3);
                g.DrawLine(sh, w - 3, 2, w - 3, h - 3);
            }
            Screw(g, new Point(13, 13), 11);
            Screw(g, new Point(w - 14, 13), 11);
            Screw(g, new Point(13, h - 14), 11);
            Screw(g, new Point(w - 14, h - 14), 11);

            // 左缘 DATA 布标
            Rectangle data = new Rectangle(4, 150, 20, Math.Max(80, h - 420));
            using (LinearGradientBrush db = new LinearGradientBrush(data,
                       Color.FromArgb(116, 122, 86), Color.FromArgb(68, 74, 50), 90f))
            {
                g.FillRectangle(db, data);
            }
            using (Pen dp = new Pen(Color.FromArgb(40, 30, 24)))
            {
                g.DrawRectangle(dp, data);
            }
            Kx9.VerticalText(g, "D A T A", Kx9.Stencil9, Color.FromArgb(220, 216, 176), data);
        }

        /// <summary>固定在视口上的顶栏 / 底栏钢印文字（不随内容滚动）。</summary>
        public static void Chrome(Graphics g, Size size)
        {
            int w = size.Width, h = size.Height;
            Rectangle logo = new Rectangle(28, 6, 76, 34);
            using (Pen lp = new Pen(Color.FromArgb(140, 232, 226, 196), 1.5f))
            {
                g.DrawRectangle(lp, logo);
            }
            TextRenderer.DrawText(g, "KX-9", Kx9.Mono20, new Point(logo.X + 7, logo.Y - 2),
                Color.FromArgb(232, 226, 196), TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "FIELD CHART RECORDER", Kx9.Stencil9, new Point(118, 8),
                Color.FromArgb(196, 194, 160), TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "SIGNAL SECTION · TYPE R-9", Kx9.Stencil8, new Point(118, 25),
                Color.FromArgb(168, 166, 138), TextFormatFlags.NoPrefix);
            string serial = "SER. NO. 07-114   24 V DC · 4.2 KG";
            Size ss = TextRenderer.MeasureText(g, serial, Kx9.Stencil8);
            TextRenderer.DrawText(g, serial, Kx9.Stencil8, new Point(w - ss.Width - 150, 16),
                Color.FromArgb(196, 194, 160), TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "FIELD REPAIRABLE · SIGNAL SECTION 48 kHz / 24-bit",
                Kx9.Stencil8, new Point(30, h - 24), Color.FromArgb(180, 178, 146), TextFormatFlags.NoPrefix);
            string warn = "WEATHERPROOF CASE · DO NOT EXPOSE TO SALT SPRAY";
            Size ws = TextRenderer.MeasureText(g, warn, Kx9.Stencil8);
            TextRenderer.DrawText(g, warn, Kx9.Stencil8, new Point(w - ws.Width - 24, h - 24),
                Color.FromArgb(180, 178, 146), TextFormatFlags.NoPrefix);
        }

        // ---------------- 面板 ----------------
        public static void Panel(Graphics g, Rectangle r, string title, string rightNote)
        {
            if (r.Width < 8 || r.Height < 8) { return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (LinearGradientBrush lb = new LinearGradientBrush(r, Kx9.Frame, Kx9.FrameDark, 90f)) { g.FillRectangle(lb, r); }
            using (Pen hl = new Pen(Color.FromArgb(210, 210, 196)))
            {
                g.DrawLine(hl, r.X + 1, r.Y + 1, r.Right - 2, r.Y + 1);
                g.DrawLine(hl, r.X + 1, r.Y + 1, r.X + 1, r.Bottom - 2);
            }
            using (Pen sh = new Pen(Color.FromArgb(60, 60, 50)))
            {
                g.DrawLine(sh, r.X + 1, r.Bottom - 2, r.Right - 2, r.Bottom - 2);
                g.DrawLine(sh, r.Right - 2, r.Y + 1, r.Right - 2, r.Bottom - 2);
            }
            Rectangle inner = new Rectangle(r.X + 4, r.Y + 4, r.Width - 8, r.Height - 8);
            using (LinearGradientBrush pb = new LinearGradientBrush(inner, Kx9.PanelLight, Kx9.PanelDark, 70f)) { g.FillRectangle(pb, inner); }
            Random rnd = new Random(9173);
            int dots = Math.Min(140, (inner.Width * inner.Height) / 4000);
            using (SolidBrush speck = new SolidBrush(Color.FromArgb(13, 60, 56, 36)))
            {
                for (int i = 0; i < dots; i++)
                {
                    int x = rnd.Next(inner.Left, Math.Max(inner.Left + 1, inner.Right));
                    int y = rnd.Next(inner.Top, Math.Max(inner.Top + 1, inner.Bottom));
                    g.FillRectangle(speck, x, y, rnd.Next(1, 4), 1);
                }
            }
            using (Pen edge = new Pen(Color.FromArgb(90, 50, 46, 28)))
            {
                g.DrawRectangle(edge, inner.X, inner.Y, inner.Width - 1, inner.Height - 1);
            }
            using (Pen lightEdge = new Pen(Color.FromArgb(80, 230, 222, 180)))
            {
                g.DrawLine(lightEdge, inner.X + 1, inner.Bottom - 1, inner.Right - 1, inner.Bottom - 1);
            }
            // 环境光遮蔽：靠近铝框的内侧一圈变暗（凹陷感）
            using (Pen ao1 = new Pen(Color.FromArgb(36, 40, 36, 20)))
            {
                g.DrawRectangle(ao1, inner.X + 1, inner.Y + 1, inner.Width - 2, inner.Height - 2);
                g.DrawRectangle(ao1, inner.X + 2, inner.Y + 2, inner.Width - 4, inner.Height - 4);
            }
            using (LinearGradientBrush aoTop = new LinearGradientBrush(
                       new Rectangle(inner.X, inner.Y, Math.Max(2, inner.Width), Math.Min(20, Math.Max(2, inner.Height / 3))),
                       Color.FromArgb(40, 40, 36, 20), Color.FromArgb(0, 40, 36, 20), 90f))
            {
                g.FillRectangle(aoTop, inner.X, inner.Y, inner.Width, Math.Min(20, inner.Height / 3));
            }
            // 铝框镜面高光（上沿窄亮带）
            using (LinearGradientBrush spec = new LinearGradientBrush(
                       new Rectangle(r.X, r.Y, Math.Max(2, r.Width), 7),
                       Color.FromArgb(120, 255, 255, 242), Color.FromArgb(0, 255, 255, 242), 90f))
            {
                g.FillRectangle(spec, r.X + 2, r.Y + 1, r.Width - 4, 6);
            }
            // 边角掉漆：露出底漆 / 铝底
            using (SolidBrush chip = new SolidBrush(Color.FromArgb(80, 122, 114, 90)))
            {
                g.FillEllipse(chip, inner.X - 1, inner.Y - 1, 11, 7);
                g.FillEllipse(chip, inner.Right - 10, inner.Bottom - 6, 11, 7);
            }
            // 顶部高光 + 边角磨损（搪瓷面板的层次感）
            using (Pen topHi = new Pen(Color.FromArgb(55, 240, 234, 200)))
            {
                g.DrawLine(topHi, inner.X + 2, inner.Y + 1, inner.Right - 3, inner.Y + 1);
            }
            using (SolidBrush wear = new SolidBrush(Color.FromArgb(24, 235, 228, 196)))
            {
                g.FillEllipse(wear, inner.X + 2, inner.Y + 2, 26, 14);
                g.FillEllipse(wear, inner.Right - 30, inner.Bottom - 16, 28, 14);
            }
            Screw(g, new Point(r.X + 9, r.Y + 9), 7);
            Screw(g, new Point(r.Right - 10, r.Y + 9), 7);
            Screw(g, new Point(r.X + 9, r.Bottom - 10), 7);
            Screw(g, new Point(r.Right - 10, r.Bottom - 10), 7);

            if (title.Length > 0)
            {
                Kx9.Tracked(g, title, Kx9.Stencil9, Kx9.Stencil, new Point(r.X + 13, r.Y + 5), 1);
            }
            if (rightNote.Length > 0)
            {
                Size sz = Kx9.TrackedSize(g, rightNote, Kx9.Stencil8, 1);
                Kx9.Tracked(g, rightNote, Kx9.Stencil8, Kx9.Stencil,
                    new Point(r.Right - sz.Width - 12, r.Y + 6), 1);
            }
        }

        // ---------------- 液晶显示窗 ----------------
        public static void Display(Graphics g, Rectangle r)
        {
            if (r.Width < 4 || r.Height < 4) { return; }
            g.FillRectangle(new SolidBrush(Kx9.Display), r);
            using (LinearGradientBrush b = new LinearGradientBrush(
                       new Rectangle(r.X, r.Y, r.Width, Math.Max(1, r.Height / 2)),
                       Color.FromArgb(46, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90f))
            {
                g.FillRectangle(b, r.X, r.Y, r.Width, r.Height / 2);
            }
            using (Pen scan = new Pen(Color.FromArgb(14, 0, 0, 0)))
            {
                for (int y = r.Y + 1; y < r.Bottom; y += 3) { g.DrawLine(scan, r.X, y, r.Right, y); }
            }
            using (Pen edge = new Pen(Kx9.DisplayEdge))
            {
                g.DrawRectangle(edge, r.X, r.Y, r.Width - 1, r.Height - 1);
            }
            using (Pen hl = new Pen(Color.FromArgb(50, 210, 220, 170)))
            {
                g.DrawLine(hl, r.X + 1, r.Y + 1, r.Right - 2, r.Y + 1);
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

        public static void Lamp(Graphics g, Rectangle r, bool on, Color color, string caption)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int capH = caption.Length > 0 ? 13 : 0;
            int d = Math.Min(r.Width, r.Height - capH) - 3;
            if (d < 3) { d = 3; }
            Rectangle lr = new Rectangle(r.X + (r.Width - d) / 2, r.Y + 1, d, d);
            if (on)
            {
                using (SolidBrush glow = new SolidBrush(Color.FromArgb(70, color)))
                {
                    g.FillEllipse(glow, lr.X - 3, lr.Y - 3, lr.Width + 6, lr.Height + 6);
                }
            }
            using (SolidBrush b = new SolidBrush(on ? color : Color.FromArgb(66, 66, 52)))
            {
                g.FillEllipse(b, lr);
            }
            using (Pen p = new Pen(Color.FromArgb(on ? 240 : 90, 20, 20, 14)))
            {
                g.DrawEllipse(p, lr);
            }
            using (SolidBrush hl = new SolidBrush(Color.FromArgb(on ? 160 : 40, 255, 255, 240)))
            {
                g.FillEllipse(hl, lr.X + 1, lr.Y + 1, Math.Max(1, lr.Width / 3), Math.Max(1, lr.Height / 3));
            }
            if (capH > 0)
            {
                Kx9.CenterText(g, caption, Kx9.Stencil8, on ? Kx9.Stencil : Color.FromArgb(110, 106, 82),
                    new Rectangle(r.X, r.Bottom - capH, r.Width, capH));
            }
        }

        // ---------------- 键帽 ----------------
        public static void Key(Graphics g, Rectangle r, string text, KxKeyKind kind,
                               bool enabled, bool active, bool pressed)
        {
            if (r.Width < 4 || r.Height < 4) { return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle body = new Rectangle(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
            Color top, bottom, textColor;
            switch (kind)
            {
                case KxKeyKind.Amber:
                    top = Color.FromArgb(226, 214, 172); bottom = Color.FromArgb(186, 172, 128); textColor = Kx9.PanelText;
                    break;
                case KxKeyKind.Red:
                    top = Kx9.PlayRed; bottom = Kx9.RedDark; textColor = Color.FromArgb(255, 240, 220);
                    break;
                case KxKeyKind.Segment:
                    if (active) { top = Color.FromArgb(222, 212, 172); bottom = Color.FromArgb(182, 170, 128); textColor = Kx9.PanelText; }
                    else { top = Kx9.KeyLight; bottom = Kx9.KeyDark; textColor = Kx9.KeyText; }
                    break;
                default:
                    top = Kx9.KeyLight; bottom = Kx9.KeyDark; textColor = Kx9.KeyText;
                    break;
            }
            if (!enabled)
            {
                top = Color.FromArgb(64, 68, 58);
                bottom = Color.FromArgb(44, 48, 40);
                textColor = Color.FromArgb(112, 116, 98);
            }
            int press = pressed && enabled ? 1 : 0;
            Rectangle face = new Rectangle(body.X, body.Y + press, body.Width, body.Height - 1);
            using (LinearGradientBrush lb = new LinearGradientBrush(
                       new Rectangle(face.X, face.Y, face.Width, Math.Max(2, face.Height)), top, bottom, 90f))
            {
                Kx9.FillRound(g, face, 3, lb);
            }
            using (Pen border = new Pen(enabled ? Kx9.KeyDark : Color.FromArgb(30, 32, 26)))
            {
                Kx9.DrawRound(g, face, 3, border);
            }
            using (Pen hl = new Pen(Color.FromArgb(enabled ? 90 : 30, 255, 255, 230)))
            {
                g.DrawLine(hl, face.X + 2, face.Y + 1, face.Right - 3, face.Y + 1);
            }
            // 清漆高光：上半部一层很淡的亮面
            using (LinearGradientBrush gloss = new LinearGradientBrush(
                       new Rectangle(face.X + 2, face.Y + 2, Math.Max(2, face.Width - 4), Math.Max(2, face.Height / 2)),
                       Color.FromArgb(56, 255, 255, 235), Color.FromArgb(0, 255, 255, 235), 90f))
            {
                Kx9.FillRound(g, new Rectangle(face.X + 2, face.Y + 2, face.Width - 4,
                    Math.Max(2, face.Height / 2)), 3, gloss);
            }
            Rectangle tr = new Rectangle(face.X + 2, face.Y + press, face.Width - 4, face.Height);
            Kx9.CenterText(g, text, Kx9.Ui9, Color.FromArgb(110, 0, 0, 0),
                new Rectangle(tr.X + 1, tr.Y + 1, tr.Width, tr.Height));
            Kx9.CenterText(g, text, Kx9.Ui9, textColor, tr);
        }

        // ---------------- 旋钮 ----------------
        public static void Knob(Graphics g, Rectangle r, string caption, double value, bool enabled)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int capH = caption.Length > 0 ? 18 : 0;
            int side = Math.Min(r.Width, r.Height - capH) - 10;
            if (side < 12) { return; }
            Rectangle area = new Rectangle(r.X + (r.Width - side) / 2, r.Y + 5, side, side);
            int cx = area.X + area.Width / 2, cy = area.Y + area.Height / 2;
            int radius = side / 2;

            double start = -135, sweep = 270;
            for (int i = 0; i < 11; i++)
            {
                double ang = (start + sweep * i / 10.0) * Math.PI / 180.0;
                int r1 = radius + 4;
                int r2 = radius + (i % 5 == 0 ? 9 : 6);
                using (Pen tp = new Pen(i % 5 == 0 ? Kx9.Stencil : Color.FromArgb(120, Kx9.Stencil)))
                {
                    g.DrawLine(tp, cx + (int)Math.Round(Math.Cos(ang) * r1), cy + (int)Math.Round(Math.Sin(ang) * r1),
                        cx + (int)Math.Round(Math.Cos(ang) * r2), cy + (int)Math.Round(Math.Sin(ang) * r2));
                }
            }

            using (SolidBrush sb = new SolidBrush(Color.FromArgb(60, 20, 20, 10)))
            {
                g.FillEllipse(sb, area.X + 2, area.Y + 3, area.Width, area.Height);
            }
            Rectangle body = new Rectangle(area.X, area.Y, area.Width - 2, area.Height - 2);
            using (LinearGradientBrush lb = new LinearGradientBrush(
                       new Rectangle(body.X - 4, body.Y - 4, body.Width + 8, body.Height + 8),
                       Color.FromArgb(74, 44, 30), Color.FromArgb(24, 12, 8), 55f))
            {
                g.FillEllipse(lb, body);
            }
            for (int i = 0; i < 36; i++)
            {
                double ang = i * Math.PI * 2 / 36;
                int x1 = body.X + body.Width / 2 + (int)Math.Round(Math.Cos(ang) * (body.Width / 2.0 - 3));
                int y1 = body.Y + body.Height / 2 + (int)Math.Round(Math.Sin(ang) * (body.Height / 2.0 - 3));
                int x2 = body.X + body.Width / 2 + (int)Math.Round(Math.Cos(ang) * (body.Width / 2.0 - 1));
                int y2 = body.Y + body.Height / 2 + (int)Math.Round(Math.Sin(ang) * (body.Height / 2.0 - 1));
                g.DrawLine(i % 2 == 0 ? RidgePen : RidgeLightPen, x1, y1, x2, y2);
            }
            // 圆顶主高光弧
            using (Pen dome = new Pen(Color.FromArgb(85, 255, 240, 220), 2f))
            {
                g.DrawArc(dome, body.X + 3, body.Y + 3, body.Width - 6, body.Height - 6, 200, 70);
            }
            Rectangle inner = new Rectangle(body.X + 5, body.Y + 5, body.Width - 10, body.Height - 10);
            using (LinearGradientBrush lb2 = new LinearGradientBrush(
                       new Rectangle(inner.X, inner.Y, Math.Max(2, inner.Width), Math.Max(2, inner.Height)),
                       Color.FromArgb(66, 38, 26), Color.FromArgb(20, 10, 6), 60f))
            {
                g.FillEllipse(lb2, inner);
            }
            using (LinearGradientBrush gloss = new LinearGradientBrush(
                       new Rectangle(body.X, body.Y, Math.Max(2, body.Width), Math.Max(2, body.Height / 2)),
                       Color.FromArgb(90, 255, 245, 225), Color.FromArgb(0, 255, 245, 225), 90f))
            {
                g.FillEllipse(gloss, body);
            }
            double pa = (start + sweep * value) * Math.PI / 180.0;
            int px = cx + (int)Math.Round(Math.Cos(pa) * (radius - 9));
            int py = cy + (int)Math.Round(Math.Sin(pa) * (radius - 9));
            using (Pen pp = new Pen(enabled ? Color.FromArgb(238, 226, 190) : Color.FromArgb(150, 140, 116), 2f))
            {
                g.DrawLine(pp, cx, cy, px, py);
            }
            using (SolidBrush cap = new SolidBrush(Color.FromArgb(50, 26, 18)))
            {
                g.FillEllipse(cap, cx - 3, cy - 3, 6, 6);
            }
            if (capH > 0)
            {
                Kx9.CenterText(g, caption, Kx9.Stencil8, Kx9.Stencil,
                    new Rectangle(r.X, r.Bottom - capH, r.Width, capH));
            }
        }

        // ---------------- VU 表 ----------------
        public static void Vu(Graphics g, Rectangle r, string title, double level)
        {
            if (r.Width < 20 || r.Height < 20) { return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle face = new Rectangle(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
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
            double start = -160, sweep = 140;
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
            using (Pen redArc = new Pen(Color.FromArgb(150, 40, 30), 2f))
            {
                float a0 = (float)(start + sweep * 0.8), a1 = (float)(start + sweep);
                g.DrawArc(redArc, pivotX - radius, pivotY - radius, radius * 2, radius * 2, a0, a1 - a0);
            }
            // 刻度数字（只标关键点，保持表盘干净）
            for (int i = 0; i <= 10; i += 2)
            {
                string t = i == 0 ? "-20" : i == 4 ? "-5" : i == 5 ? "0" : i == 10 ? "+3" : null;
                if (t == null) { continue; }
                double a = (start + sweep * i / 10.0) * Math.PI / 180.0;
                int tx = pivotX + (int)Math.Round(Math.Cos(a) * (radius - 14));
                int ty = pivotY + (int)Math.Round(Math.Sin(a) * (radius - 14));
                TextRenderer.DrawText(g, t, Kx9.Stencil8, new Point(tx - 6, ty - 6),
                    Color.FromArgb(76, 70, 50), TextFormatFlags.NoPrefix);
            }
            double na = (start + sweep * level) * Math.PI / 180.0;
            using (Pen nshadow = new Pen(Color.FromArgb(45, 0, 0, 0), 1.6f))
            {
                g.DrawLine(nshadow, pivotX + 1, pivotY + 1,
                    pivotX + 1 + (float)Math.Cos(na) * (radius - 2),
                    pivotY + 1 + (float)Math.Sin(na) * (radius - 2));
            }
            using (Pen needle = new Pen(Color.FromArgb(40, 34, 26), 1.6f))
            {
                g.DrawLine(needle, pivotX, pivotY,
                    pivotX + (float)Math.Cos(na) * (radius - 2), pivotY + (float)Math.Sin(na) * (radius - 2));
            }
            using (SolidBrush hub = new SolidBrush(Color.FromArgb(50, 44, 32)))
            {
                g.FillEllipse(hub, pivotX - 3, pivotY - 3, 6, 6);
            }
            using (LinearGradientBrush glass = new LinearGradientBrush(
                       new Rectangle(face.X, face.Y, Math.Max(2, face.Width), Math.Max(2, face.Height / 2)),
                       Color.FromArgb(46, 255, 255, 240), Color.FromArgb(0, 255, 255, 240), 100f))
            {
                g.FillRectangle(glass, face.X, face.Y, face.Width, face.Height / 2);
            }
            TextRenderer.DrawText(g, title, Kx9.Stencil8, new Point(face.X + 4, face.Y + 2),
                Color.FromArgb(60, 56, 40), TextFormatFlags.NoPrefix);
        }

        // ---------------- 喇叭罩 ----------------
        private static Bitmap _grilleCache;
        private static Size _grilleSize;
        private static Bitmap _grilleAsset;
        private static bool _grilleAssetTried;

        /// <summary>内嵌的离线烘焙资源（assets/ui/*.png）；缺失时返回 null 走程序化绘制。</summary>
        private static Bitmap GrilleAsset()
        {
            if (_grilleAssetTried) { return _grilleAsset; }
            _grilleAssetTried = true;
            try
            {
                using (System.IO.Stream st = typeof(KxPaint).Assembly.GetManifestResourceStream("ui/grille.png"))
                {
                    if (st != null)
                    {
                        using (Image img = Image.FromStream(st)) { _grilleAsset = new Bitmap(img); }
                    }
                }
            }
            catch (Exception) { _grilleAsset = null; }
            return _grilleAsset;
        }

        public static void Grille(Graphics g, Rectangle r)
        {
            if (r.Width < 10 || r.Height < 10) { return; }
            Bitmap baked = GrilleAsset();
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
            Bitmap bmp = new Bitmap(w, h);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int cx = w / 2, cy = h / 2;
                int outer = Math.Min(w, h) / 2 - 1;
                int ring = Math.Max(6, outer / 9);
                int mesh = outer - ring;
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
                Rectangle mr = new Rectangle(cx - mesh, cy - mesh, mesh * 2, mesh * 2);
                using (LinearGradientBrush mb = new LinearGradientBrush(mr,
                           Color.FromArgb(42, 44, 36), Color.FromArgb(14, 16, 12), 60f))
                {
                    g.FillEllipse(mb, mr);
                }
                using (SolidBrush hole = new SolidBrush(Color.FromArgb(220, 8, 10, 8)))
                using (Pen rim = new Pen(Color.FromArgb(70, 160, 164, 128)))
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
                            // 孔口下缘的受光边，让穿孔有深度
                            g.DrawArc(rim, x - 1.4f, y - 0.6f, 2.8f, 2.8f, 20, 140);
                        }
                    }
                }
                using (SolidBrush hub = new SolidBrush(Color.FromArgb(30, 32, 26)))
                {
                    g.FillEllipse(hub, cx - ring / 2, cy - ring / 2, ring, ring);
                }
            }
            return bmp;
        }

        // ---------------- 铭牌 ----------------
        public static void Plate(Graphics g, Rectangle r, string[] lines)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rc = new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1);
            using (LinearGradientBrush lb = new LinearGradientBrush(new Rectangle(r.X, r.Y, Math.Max(2, r.Width), Math.Max(2, r.Height)), Color.FromArgb(196, 194, 178), Color.FromArgb(140, 138, 122), 90f)) { g.FillRectangle(lb, rc); }
            using (Pen border = new Pen(Color.FromArgb(84, 82, 70)))
            {
                g.DrawRectangle(border, rc);
            }
            int y = r.Y + 3;
            for (int i = 0; i < lines.Length; i++)
            {
                Kx9.CenterText(g, lines[i], Kx9.Stencil8, Color.FromArgb(56, 56, 44),
                    new Rectangle(r.X + 2, y, r.Width - 4, 13));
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
            Color fill = on
                ? (enabled ? Kx9.Amber : Color.FromArgb(120, 110, 80))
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
            int kx = on ? track.Right - kd - 2 : track.X + 2;
            using (LinearGradientBrush kb = new LinearGradientBrush(
                       new Rectangle(kx, ty + 2, kd, kd),
                       Color.FromArgb(240, 236, 210), Color.FromArgb(158, 152, 118), 90f))
            {
                g.FillEllipse(kb, kx, ty + 2, kd, kd);
            }
            Rectangle tr = new Rectangle(r.X + tw + 6, r.Y, Math.Max(0, r.Width - tw - 6), r.Height);
            TextRenderer.DrawText(g, text, Kx9.Ui9, tr,
                enabled ? Kx9.PanelText : Color.FromArgb(130, 126, 100),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        // ---------------- 螺丝 ----------------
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
    }
}
