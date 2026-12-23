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
        // 参考 retro-2-chart-recorder：石板灰机壳 + 米色走纸 + 墨色 + 砖红 + 琥珀
        public static readonly Color Case = Color.FromArgb(44, 50, 54);          // #2C3236 机壳
        public static readonly Color CaseDark = Color.FromArgb(27, 32, 35);      // #1B2023 深缝
        public static readonly Color CaseLight = Color.FromArgb(67, 75, 80);     // #434B50 机壳顶光
        public static readonly Color Panel = Color.FromArgb(62, 70, 75);         // #3E464B 面板
        public static readonly Color PanelDark = Color.FromArgb(43, 50, 54);     // #2B3236 面板底
        public static readonly Color PanelLight = Color.FromArgb(49, 56, 60);    // #31383C 面板中
        public static readonly Color Frame = Color.FromArgb(13, 17, 19);         // #0D1113 面板描边
        public static readonly Color FrameDark = Color.FromArgb(11, 14, 16);     // #0B0E10 机壳描边
        public static readonly Color PanelText = Color.FromArgb(217, 212, 199);  // #D9D4C7 主文字
        public static readonly Color Stencil = Color.FromArgb(155, 167, 173);    // #9BA7AD 钢印标签
        public static readonly Color StencilDim = Color.FromArgb(136, 149, 156); // #88959C 面板副标/右注
        public static readonly Color StencilBright = Color.FromArgb(190, 201, 207); // #BEC9CF 受光钢印
        public static readonly Color FooterText = Color.FromArgb(124, 137, 143); // #7C898F 底栏钢印
        public static readonly Color Title = Color.FromArgb(201, 210, 214);      // #C9D2D6 面板标题
        public static readonly Color Display = Color.FromArgb(32, 39, 43);       // #20272B 液晶底
        public static readonly Color DisplayEdge = Color.FromArgb(9, 12, 14);    // #090C0E 液晶边
        public static readonly Color DisplayText = Color.FromArgb(226, 222, 210);// #E2DED2 液晶主字
        public static readonly Color DisplayMuted = Color.FromArgb(128, 141, 148); // #808D94 液晶暗字
        public static readonly Color Amber = Color.FromArgb(217, 164, 65);       // #D9A441 琥珀
        public static readonly Color AmberHot = Color.FromArgb(235, 192, 106);   // #EBC06A 琥珀亮
        public static readonly Color Red = Color.FromArgb(178, 58, 46);          // #B23A2E 砖红
        public static readonly Color RedLight = Color.FromArgb(212, 90, 72);     // #D45A48 砖红亮
        public static readonly Color RedDark = Color.FromArgb(138, 42, 32);      // #8A2A20 砖红暗
        public static readonly Color KeyBack = Color.FromArgb(49, 57, 61);       // #31393D 键底
        public static readonly Color KeyLight = Color.FromArgb(74, 84, 90);      // #4A545A 键顶
        public static readonly Color KeyDark = Color.FromArgb(12, 16, 18);       // #0C1012 键边/底唇
        public static readonly Color KeyText = Color.FromArgb(195, 204, 208);    // #C3CCD0 键字
        public static readonly Color KeyTextDim = Color.FromArgb(174, 185, 190); // #AEB9BE 格式键字
        public static readonly Color LoadTop = Color.FromArgb(92, 102, 108);     // #5C666C 加载键顶
        public static readonly Color LoadBack = Color.FromArgb(59, 68, 73);      // #3B4449 加载键底
        public static readonly Color LoadEdge = Color.FromArgb(16, 20, 22);      // #101416 加载键边
        public static readonly Color LoadText = Color.FromArgb(227, 224, 212);   // #E3E0D4 加载键字
        public static readonly Color SelectedTop = Color.FromArgb(106, 58, 46);  // #6A3A2E 选中键顶
        public static readonly Color SelectedBack = Color.FromArgb(74, 39, 31);  // #4A271F 选中键底
        public static readonly Color SelectedEdge = Color.FromArgb(23, 11, 8);   // #170B08 选中键边
        public static readonly Color SelectedText = Color.FromArgb(255, 200, 182); // #FFC8B6 选中键字
        public static readonly Color SelectedDot = Color.FromArgb(240, 122, 98); // #F07A62 选中指示点
        public static readonly Color HotBack = Color.FromArgb(58, 46, 26);       // #3A2E1A 热键底
        public static readonly Color HotEdge = Color.FromArgb(18, 13, 5);        // #120D05 热键边
        public static readonly Color ExecuteTop = Color.FromArgb(194, 74, 59);   // #C24A3B 执行键顶
        public static readonly Color ExecuteEdge = Color.FromArgb(26, 10, 7);    // #1A0A07 执行键边
        public static readonly Color ExecuteLip = Color.FromArgb(22, 8, 6);      // #160806 执行键唇
        public static readonly Color ExecuteText = Color.FromArgb(246, 227, 216); // #F6E3D8 执行键字
        public static readonly Color Paper = Color.FromArgb(217, 211, 194);      // #D9D3C2 走纸
        public static readonly Color PaperLight = Color.FromArgb(226, 220, 203); // #E2DCCB 走纸亮
        public static readonly Color PaperDark = Color.FromArgb(208, 200, 180);  // #D0C8B4 走纸暗
        public static readonly Color PaperLine = Color.FromArgb(140, 124, 92);   // #8C7C5C 走纸线
        public static readonly Color Ink = Color.FromArgb(42, 38, 32);           // #2A2620 墨
        public static readonly Color Orange = Color.FromArgb(178, 58, 46);       // #B23A2E 选区
        public static readonly Color PlayRed = Color.FromArgb(178, 58, 46);      // #B23A2E 播放头/信号
        public static readonly Color Lamp = Color.FromArgb(242, 196, 106);       // #F2C46A 指示灯
        public static readonly Color Well = Color.FromArgb(20, 25, 28);          // #14191C 井槽
        public static readonly Color WellEdge = Color.FromArgb(7, 9, 10);        // #07090A 井槽边

        // ---- 字体（进程内共享，不释放） ----
        private static Font _ui9, _ui9b, _ui8, _stencil7, _stencil8, _stencil9, _stencil11, _mono11, _mono12, _mono14, _mono20;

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
        public static Font Stencil7 { get { if (_stencil7 == null) { _stencil7 = StencilFont(7F, FontStyle.Bold); } return _stencil7; } }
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

        /// <summary>带字距的钢印文字。
        /// 说明：逐字绘制在内存位图上非常慢（约 1ms/字），因此这里一次性绘制，
        /// 窄体钢印字形本身已提供军用标签的观感；tracking 参数保留以兼容调用点。</summary>
        public static void Tracked(Graphics g, string text, Font font, Color color, Point origin, int tracking)
        {
            TextRenderer.DrawText(g, text, font, origin, color, TextFormatFlags.NoPrefix);
        }

        public static Size TrackedSize(Graphics g, string text, Font font, int tracking)
        {
            Size sz = TextRenderer.MeasureText(g, text, font);
            return new Size(Math.Max(0, sz.Width - tracking), sz.Height);
        }
    }

    /// <summary>键帽样式（石板键 / 热键 / 砖红播放键 / 分段格式键 / 大红执行键 / 加载键）。</summary>
    internal enum KxKeyKind { Plastic, Amber, Red, Segment, Execute, Load }
}
