using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace MediaAudioExtractor
{
    // ------------------------------------------------------------------
    //  KX-9 单主题调色板与绘制小工具（固定军机风，不跟随系统明暗）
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

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            if (r.Width <= 0 || r.Height <= 0) { return p; }
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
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
            using (SolidBrush b = new SolidBrush(color))
            {
                g.DrawString(text, font, b, -sz.Width / 2f, -sz.Height / 2f);
            }
            g.Restore(st);
        }

        /// <summary>带字距的钢印文字（军用设备标签的排印风格）。</summary>
        public static void Tracked(Graphics g, string text, Font font, Color color, Point origin, int tracking)
        {
            float x = origin.X;
            for (int i = 0; i < text.Length; i++)
            {
                string ch = text.Substring(i, 1);
                if (ch == " ") { x += TextRenderer.MeasureText(g, " ", font).Width * 0.6f + tracking; continue; }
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
    }

    /// <summary>键帽样式（塑料键 / 琥珀键 / 红色大键 / 分段键）。</summary>
    internal enum KxKeyKind { Plastic, Amber, Red, Segment }
}
