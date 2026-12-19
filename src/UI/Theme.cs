using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MediaAudioExtractor
{
    // ------------------------------------------------------------------
    //  主题：KX-9 单主题（固定暗调军机风，不跟随系统浅色/深色）
    // ------------------------------------------------------------------
    internal sealed class Theme
    {
        public bool Dark;

        public Color FormBack, Text, Muted, Accent;
        public Color InputBack, InputBorder, ButtonBack, ButtonBorder, LogBack;
        public Color WaveBack, WaveBar, Ruler, RulerText;
        public Color SelEdge, Handle, Playhead;
        public Color ProgressBar, ProgressTrack, ProgressBorder;
        public int DimAlpha;
        public Color DimColor;
        public int SelFillAlpha;

        /// <summary>
        /// 自检用：旧参数仍被接受（--dumpui/--themetest 的 light|dark），
        /// 但 KX-9 只有一套主题，该值不再影响任何颜色。
        /// </summary>
        public static bool? Force;

        public static bool SystemIsDark()
        {
            if (Force.HasValue) { return Force.Value; }
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                           @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    if (v is int) { return ((int)v) == 0; }
                }
            }
            catch (Exception) { }
            return false;
        }

        public static Theme Current()
        {
            return Kx9Theme();
        }

        /// <summary>兼容旧入口：KX-9 单主题下浅色/深色返回同一套调色板。</summary>
        public static Theme LightTheme() { return Kx9Theme(); }
        public static Theme DarkTheme() { return Kx9Theme(); }

        public static Theme Kx9Theme()
        {
            Theme t = new Theme();
            t.Dark = true;
            t.FormBack = Kx9.Case;
            t.Text = Kx9.PanelText;
            t.Muted = Color.FromArgb(92, 88, 66);
            t.Accent = Kx9.Amber;
            t.InputBack = Kx9.Display;
            t.InputBorder = Kx9.DisplayEdge;
            t.ButtonBack = Kx9.KeyBack;
            t.ButtonBorder = Kx9.KeyDark;
            t.LogBack = Kx9.Display;
            t.WaveBack = Kx9.Paper;
            t.WaveBar = Kx9.Ink;
            t.Ruler = Kx9.PaperLine;
            t.RulerText = Color.FromArgb(96, 88, 62);
            t.SelEdge = Kx9.Orange;
            t.Handle = Kx9.Orange;
            t.Playhead = Kx9.PlayRed;
            t.ProgressBar = Kx9.Amber;
            t.ProgressTrack = Color.FromArgb(38, 44, 32);
            t.ProgressBorder = Color.FromArgb(96, 102, 78);
            t.DimAlpha = 40;
            t.DimColor = Color.FromArgb(120, 110, 76);
            t.SelFillAlpha = 42;
            return t;
        }

        public Color RoleColor(string role)
        {
            if (role == "muted") { return Muted; }
            if (role == "accent") { return Accent; }
            if (role == "lcd") { return Kx9.DisplayText; }
            if (role == "lcdfaint") { return Kx9.DisplayMuted; }
            if (role == "paper") { return Kx9.Stencil; }
            return Text;
        }

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string subApp, string subIdList);

        private static void DropTheme(Control c)
        {
            try { SetWindowTheme(c.Handle, " ", " "); } catch (Exception) { }
        }

        /// <summary>把主题应用到整棵控件树。</summary>
        public void Apply(Control root)
        {
            Form f = root as Form;
            if (f != null) { f.BackColor = FormBack; f.ForeColor = Text; }

            GroupBox gb = root as GroupBox;
            if (gb != null) { gb.BackColor = Kx9.Panel; gb.ForeColor = Text; }

            Label l = root as Label;
            if (l != null)
            {
                l.BackColor = Color.Transparent;
                l.ForeColor = RoleColor(Convert.ToString(l.Tag));
            }

            TextBox tb = root as TextBox;
            if (tb != null)
            {
                tb.BackColor = LogBack;
                tb.ForeColor = Kx9.DisplayText;
                tb.BorderStyle = BorderStyle.FixedSingle;
            }

            ComboBox cb = root as ComboBox;
            if (cb != null)
            {
                cb.BackColor = InputBack;
                cb.ForeColor = Kx9.DisplayText;
                cb.FlatStyle = FlatStyle.Flat;
                // 启用视觉样式时 DropDownList 会忽略 BackColor；去掉其窗口主题后才会按我们给的颜色绘制
                if (cb.IsHandleCreated) { DropTheme(cb); }
                else { cb.HandleCreated += delegate { DropTheme(cb); }; }
            }

            NumericUpDown nu = root as NumericUpDown;
            if (nu != null)
            {
                nu.BackColor = InputBack;
                nu.ForeColor = Kx9.DisplayText;
                nu.BorderStyle = BorderStyle.FixedSingle;
            }

            CheckBox chk = root as CheckBox;
            if (chk != null)
            {
                chk.BackColor = Color.Transparent;
                chk.ForeColor = Text;
                chk.FlatStyle = FlatStyle.Flat;
            }

            Button b = root as Button;
            if (b != null && !(b is KxButton))
            {
                b.FlatStyle = FlatStyle.Flat;
                b.UseVisualStyleBackColor = false;
                b.BackColor = ButtonBack;
                b.ForeColor = Kx9.KeyText;
                b.FlatAppearance.BorderColor = ButtonBorder;
                b.FlatAppearance.MouseOverBackColor = Kx9.KeyLight;
                b.FlatAppearance.MouseDownBackColor = Kx9.KeyDark;
            }

            FlatProgress fp = root as FlatProgress;
            if (fp != null) { fp.ApplyTheme(this); }

            WaveformView wv = root as WaveformView;
            if (wv != null) { wv.ApplyTheme(this); }

            foreach (Control child in root.Controls) { Apply(child); }
        }
    }
}
