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
    //  波形控件：显示波形 + 选区操作杆 + 播放头，可拖动/框选/刻度尺拖动定位
    // ------------------------------------------------------------------
    internal sealed class WaveformView : Control
    {
        public float[] Peaks;
        public double DecodedFraction = 1;   // 已解码进度 0..1；<1 时只画到该比例（渐进绘制）
        public double Duration;
        public double SelStart;
        public double SelEnd;
        public double Position;
        public bool HasAudio;

        public double ViewStart;      // 可见时间窗
        public double ViewEnd;
        public double PeakStart;      // Peaks 覆盖的时间范围
        public double PeakEnd;
        /// <summary>true = 线条记录图（CHART），false = 实心包络（WAVEFORM）。</summary>
        public bool ChartMode;

        public event EventHandler SelectionChanged;
        public event EventHandler SeekRequested;
        public event EventHandler ViewChanged;
        /// <summary>播放头位置预览变化（拖动/刻度尺拖动过程中，未提交 Seek）。</summary>
        public event EventHandler PositionPreview;

        /// <summary>效果预览：在原包络上叠加处理后的包络（原包络变浅）。</summary>
        public bool FxPreview;
        /// <summary>处理后的包络，长度与 <see cref="Peaks"/> 相同、时间范围一致。</summary>
        public float[] FxPeaks;

        private enum Drag { None, PendingClick, NewSelection, Start, End, Body, Scrub }
        private Drag _drag = Drag.None;
        private double _dragOffset;
        private int _downX;
        private double _downT;
        private bool _panning;
        private int _panX;
        private double _panA, _panB;
        private bool _viewChangedDuringDrag;   // 交互期间视图变过 → 结束后需补一次包络重算

        private const int Pad = 10;
        private const int RulerH = 20;
        private const int Grab = 7;
        private const int DragThreshold = 4;   // 超过 4px 才算拖动框选，否则按单击处理
        private Theme _theme = Theme.LightTheme();
        private readonly Font _stencil = new Font("Consolas", 7.5f);

        public WaveformView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            BackColor = _theme.WaveBack;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public void ApplyTheme(Theme t)
        {
            _theme = t;
            BackColor = t.WaveBack;
            Invalidate();
        }

        private double Span
        {
            get
            {
                double s = ViewEnd - ViewStart;
                return s <= 0.001 ? 1 : s;
            }
        }

        public void ResetView(double duration)
        {
            Duration = duration;
            ViewStart = 0;
            ViewEnd = duration <= 0 ? 1 : duration;
            PeakStart = 0;
            PeakEnd = ViewEnd;
        }

        private void SetView(double a, double b)
        {
            if (Duration <= 0) { return; }
            double minSpan = 0.5;
            if (b - a < minSpan) { b = a + minSpan; }
            if (a < 0) { b -= a; a = 0; }
            if (b > Duration) { a -= (b - Duration); b = Duration; }
            if (a < 0) { a = 0; }
            if (b - a > Duration) { b = a + Duration; }
            if (Math.Abs(a - ViewStart) < 0.0005 && Math.Abs(b - ViewEnd) < 0.0005) { return; }
            ViewStart = a;
            ViewEnd = b;
            if (IsInteracting) { _viewChangedDuringDrag = true; }
            EventHandler h = ViewChanged;
            if (h != null) { h(this, EventArgs.Empty); }
            Invalidate();
        }

        /// <summary>以 center 为中心缩放（factor&gt;1 放大）。</summary>
        public void ZoomAt(double factor, double center)
        {
            if (Duration <= 0) { return; }
            double span = Span / factor;
            if (span > Duration) { span = Duration; }
            if (span < 0.5) { span = 0.5; }
            double a = center - span / 2.0;
            SetView(a, a + span);
        }

        public void FitAll() { if (Duration > 0) { SetView(0, Duration); } }

        /// <summary>是否正处于交互中（右键平移，或拖动操作杆/选区/播放头）。</summary>
        public bool IsInteracting { get { return _panning || _drag != Drag.None; } }

        /// <summary>自检用：模拟一次「右键拖动」平移，走与真实拖动相同的分支。</summary>
        internal void SimulatePanStep(double dt)
        {
            bool saved = _panning;
            _panning = true;
            try { SetView(ViewStart + dt, ViewEnd + dt); }
            finally { _panning = saved; }
        }

        /// <summary>自检用：SeekRequested 触发次数（一次鼠标手势 ≤1 次）。</summary>
        internal int SeekRequestedCount { get; private set; }
        internal int PositionPreviewCount { get; private set; }
        internal void ResetSeekCounter() { SeekRequestedCount = 0; }
        internal void ResetPreviewCounter() { PositionPreviewCount = 0; }

        /// <summary>自检用：模拟在刻度尺上按下并拖动 60 步后松开（拖动中只预览位置，松开才 Seek 一次）。</summary>
        internal void SimulateScrubDrag(int steps, double fromSec, double toSec)
        {
            if (!HasAudio || Duration <= 0 || steps < 1) { return; }
            int h = ClientSize.Height;
            if (h <= 0) { return; }
            int y = h - 2;
            int x0 = XAt(fromSec);
            int x1 = XAt(toSec);
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, x0, y, 0));
            for (int i = 1; i <= steps; i++)
            {
                int x = x0 + (int)Math.Round((x1 - x0) * (i / (double)steps));
                OnMouseMove(new MouseEventArgs(MouseButtons.Left, 0, x, y, 0));
            }
            OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, x1, y, 0));
        }

        /// <summary>自检用：模拟在波形区按住左键从 x0 拖到 x1（超过阈值后成为框选，不触发 Seek）。</summary>
        internal void SimulateLeftDrag(int steps, int x0, int x1, int y)
        {
            if (!HasAudio || Duration <= 0 || steps < 1) { return; }
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, x0, y, 0));
            for (int i = 1; i <= steps; i++)
            {
                int x = x0 + (int)Math.Round((x1 - x0) * (i / (double)steps));
                OnMouseMove(new MouseEventArgs(MouseButtons.Left, 0, x, y, 0));
            }
            OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, x1, y, 0));
        }

        /// <summary>自检用：模拟一次左键单击（空区定位播放头）。</summary>
        internal void SimulateClick(int x, int y)
        {
            if (!HasAudio || Duration <= 0) { return; }
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
            OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
        }

        public void FitSelection()
        {
            if (Duration <= 0) { return; }
            double len = SelEnd - SelStart;
            if (len <= Limits.MinClipSeconds) { len = Limits.MinClipSeconds; }
            double margin = Math.Max(1.0, len * 0.35);
            double a = SelStart - margin;
            double b = SelEnd + margin;
            if (a < 0) { a = 0; }
            if (b > Duration) { b = Duration; }
            SetView(a, b);
        }

        private double TimeAt(int x)
        {
            int w = ClientSize.Width - Pad * 2;
            if (w <= 10 || Duration <= 0) { return 0; }
            double t = ViewStart + (x - Pad) / (double)w * Span;
            if (t < 0) { t = 0; }
            if (t > Duration) { t = Duration; }
            return t;
        }

        private int XAt(double t)
        {
            int w = ClientSize.Width - Pad * 2;
            if (Duration <= 0) { return Pad; }
            return Pad + (int)Math.Round((t - ViewStart) / Span * w);
        }

        private int PlotBottom { get { return ClientSize.Height - RulerH - 4; } }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!HasAudio || Duration <= 0) { return; }
            Focus();
            if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Middle)
            {
                _panning = true;
                _panX = e.X;
                _panA = ViewStart;
                _panB = ViewEnd;
                Cursor = Cursors.SizeAll;
                return;
            }
            if (e.Button != MouseButtons.Left) { return; }

            // 刻度尺区域：拖动播放头（过程只预览位置，松开才提交 Seek）
            if (e.Y > PlotBottom)
            {
                _drag = Drag.Scrub;
                _downX = e.X;
                Cursor = Cursors.IBeam;
                SetScrubPosition(TimeAt(e.X));
                return;
            }

            int xs = XAt(SelStart), xe = XAt(SelEnd);
            if (Math.Abs(e.X - xs) <= Grab)
            {
                _drag = Drag.Start;
            }
            else if (Math.Abs(e.X - xe) <= Grab)
            {
                _drag = Drag.End;
            }
            else if (e.X > xs && e.X < xe)
            {
                _drag = Drag.Body;
                _dragOffset = TimeAt(e.X) - SelStart;
            }
            else
            {
                // 空白处：按下先记为待定，松开不动 = 单击定位；移动超过阈值 = 框选新选区
                _drag = Drag.PendingClick;
                _downX = e.X;
                _downT = TimeAt(e.X);
            }
        }

        private void SetScrubPosition(double t)
        {
            if (t < 0) { t = 0; }
            if (t > Duration) { t = Duration; }
            Position = t;
            RaisePositionPreview();
            Invalidate();
        }

        private void SetNewSelection(double t)
        {
            if (t < 0) { t = 0; }
            if (t > Duration) { t = Duration; }
            double a = Math.Min(_downT, t);
            double b = Math.Max(_downT, t);
            SelStart = a;
            SelEnd = b;
            RaiseSelection();
            Invalidate();
        }

        private void FinalizeNewSelection()
        {
            double min = Limits.MinClipSeconds;
            if (SelEnd - SelStart < min)
            {
                if (Duration >= min)
                {
                    if (SelStart + min <= Duration) { SelEnd = SelStart + min; }
                    else { SelEnd = Duration; SelStart = Math.Max(0, Duration - min); }
                }
                else
                {
                    SelStart = 0;
                    SelEnd = Duration;
                }
                RaiseSelection();
                Invalidate();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!HasAudio) { return; }
            double t = TimeAt(e.X);
            ZoomAt(e.Delta > 0 ? 1.5 : (1.0 / 1.5), t);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!HasAudio || Duration <= 0) { return; }

            if (_panning)
            {
                int w = Math.Max(10, ClientSize.Width - Pad * 2);
                double dt = -(e.X - _panX) / (double)w * (_panB - _panA);
                SetView(_panA + dt, _panB + dt);
                return;
            }

            if (_drag != Drag.None)
            {
                double t = TimeAt(e.X);
                if (_drag == Drag.Scrub)
                {
                    SetScrubPosition(t);
                    return;
                }
                if (_drag == Drag.PendingClick)
                {
                    if (Math.Abs(e.X - _downX) > DragThreshold)
                    {
                        _drag = Drag.NewSelection;
                        Cursor = Cursors.IBeam;
                        SetNewSelection(t);
                    }
                    return;
                }
                if (_drag == Drag.NewSelection)
                {
                    SetNewSelection(t);
                    return;
                }
                if (_drag == Drag.Start)
                {
                    SelStart = Math.Min(t, SelEnd - Limits.MinClipSeconds);
                    if (SelStart < 0) { SelStart = 0; }
                }
                else if (_drag == Drag.End)
                {
                    SelEnd = Math.Max(t, SelStart + Limits.MinClipSeconds);
                    if (SelEnd > Duration) { SelEnd = Duration; }
                }
                else if (_drag == Drag.Body)
                {
                    double len = SelEnd - SelStart;
                    double ns = t - _dragOffset;
                    if (ns < 0) { ns = 0; }
                    if (ns + len > Duration) { ns = Duration - len; }
                    SelStart = ns;
                    SelEnd = ns + len;
                }
                RaiseSelection();
                Invalidate();
                return;
            }

            if (e.Y > PlotBottom)
            {
                Cursor = Cursors.IBeam;
                return;
            }
            int xs2 = XAt(SelStart), xe2 = XAt(SelEnd);
            if (Math.Abs(e.X - xs2) <= Grab || Math.Abs(e.X - xe2) <= Grab) { Cursor = Cursors.SizeWE; }
            else if (e.X > xs2 && e.X < xe2) { Cursor = Cursors.SizeAll; }
            else { Cursor = Cursors.Hand; }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool restore = _viewChangedDuringDrag;
            Drag d = _drag;
            _drag = Drag.None;
            _panning = false;
            _viewChangedDuringDrag = false;

            if (d == Drag.PendingClick && e.Button == MouseButtons.Left)
            {
                SetScrubPosition(_downT);
                RaiseSeek();
            }
            else if (d == Drag.Scrub && e.Button == MouseButtons.Left)
            {
                SetScrubPosition(TimeAt(e.X));
                RaiseSeek();
            }
            else if (d == Drag.NewSelection && e.Button == MouseButtons.Left)
            {
                FinalizeNewSelection();
            }

            if (restore)
            {
                // 交互结束：按最终视图补一次包络重算（拖动过程中刻意跳过了，以保证手感）
                EventHandler h = ViewChanged;
                if (h != null) { h(this, EventArgs.Empty); }
            }
        }

        private void RaiseSelection() { EventHandler h = SelectionChanged; if (h != null) { h(this, EventArgs.Empty); } }
        private void RaiseSeek()
        {
            SeekRequestedCount++;
            EventHandler h = SeekRequested;
            if (h != null) { h(this, EventArgs.Empty); }
        }
        private void RaisePositionPreview()
        {
            PositionPreviewCount++;
            EventHandler h = PositionPreview;
            if (h != null) { h(this, EventArgs.Empty); }
        }

        private Bitmap _paper;
        private Size _paperSize;

        /// <summary>走纸底色（渐变 + 内嵌纤维贴图 + 走纸纹 + 斑驳 + 四边嵌入阴影），按尺寸缓存，避免每帧重画。</summary>
        private Bitmap PaperBitmap()
        {
            Rectangle rc = ClientRectangle;
            if (_paper != null && _paperSize == rc.Size) { return _paper; }
            if (_paper != null) { _paper.Dispose(); }
            int w = Math.Max(1, rc.Width), h = Math.Max(1, rc.Height);
            _paper = new Bitmap(w, h);
            using (Graphics g = Graphics.FromImage(_paper))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle full = new Rectangle(0, 0, w, h);
                // 象牙色道林纸：左上受光 → 右下微旧
                using (LinearGradientBrush lb = new LinearGradientBrush(full,
                           Color.FromArgb(237, 231, 215), Color.FromArgb(202, 193, 171), 56f))
                {
                    g.FillRectangle(lb, full);
                }
                // 内嵌纸纤维贴图（与机身面板同一套烘焙材质）
                KxPaint.PaperTexture(g, full);
                // 左上暖光游走（台灯从左上打来）
                using (LinearGradientBrush light = new LinearGradientBrush(full,
                           Color.FromArgb(52, 255, 250, 232), Color.FromArgb(0, 255, 250, 232), 52f))
                {
                    g.FillRectangle(light, full);
                }
                // 细横向走纸纹：1px 暗线 + 邻行纸白高光，形成压痕
                using (Pen scan = new Pen(Color.FromArgb(10, 70, 55, 35)))
                {
                    for (int y = 0; y < h; y += 4) { g.DrawLine(scan, 0, y, w, y); }
                }
                using (Pen scanHi = new Pen(Color.FromArgb(8, 255, 250, 235)))
                {
                    for (int y = 2; y < h; y += 4) { g.DrawLine(scanHi, 0, y, w, y); }
                }
                // 纸面轻微黄斑（foxing）与粗纤维点
                Random rnd = new Random(4711);
                int spots = Math.Max(4, Math.Min(14, w * h / 42000));
                using (SolidBrush spot = new SolidBrush(Color.FromArgb(16, 132, 102, 58)))
                {
                    for (int i = 0; i < spots; i++)
                    {
                        int sx = rnd.Next(w), sy = rnd.Next(h);
                        int sr = rnd.Next(12, 40);
                        for (int k = 0; k < 3; k++)
                        {
                            int inset = k * sr / 6;
                            spot.Color = Color.FromArgb(5 + k * 4, 132, 102, 58);
                            g.FillEllipse(spot, sx - sr / 2 + inset, sy - sr / 2 + inset,
                                Math.Max(1, sr - inset * 2), Math.Max(1, sr - inset * 2));
                        }
                    }
                }
                int dots = Math.Max(40, Math.Min(420, w * h / 2200));
                using (SolidBrush grain = new SolidBrush(Color.FromArgb(12, 100, 84, 58)))
                using (SolidBrush grainL = new SolidBrush(Color.FromArgb(15, 255, 251, 238)))
                {
                    for (int i = 0; i < dots; i++)
                    {
                        int x = rnd.Next(w), y = rnd.Next(h);
                        g.FillRectangle(rnd.NextDouble() < 0.55 ? grain : grainL, x, y, rnd.Next(1, 4), 1);
                    }
                }
                // 底边暗角 + 右下角受潮泛黄
                int edgeBand = Math.Min(h, Math.Max(8, h / 5));
                RectGrad(g, new Rectangle(0, h - edgeBand, w, edgeBand), 90f,
                         0, 124, 98, 56, 76, 124, 98, 56);
                using (LinearGradientBrush corner = new LinearGradientBrush(full,
                           Color.FromArgb(0, 104, 82, 48), Color.FromArgb(40, 104, 82, 48), 52f))
                {
                    g.FillRectangle(corner, full);
                }
                // 四边内阴影（纸张嵌在机壳窗内，上/左被边框遮挡更深）
                int topBand = Math.Min(10, Math.Max(1, h));
                RectGrad(g, new Rectangle(0, 0, w, topBand), 90f, 96, 22, 17, 11, 0, 22, 17, 11);
                int leftBand = Math.Min(7, Math.Max(1, w));
                RectGrad(g, new Rectangle(0, 0, leftBand, h), 0f, 66, 22, 17, 11, 0, 22, 17, 11);
                int rightBand = Math.Min(4, Math.Max(1, w));
                RectGrad(g, new Rectangle(w - rightBand, 0, rightBand, h), 0f, 0, 22, 17, 11, 46, 22, 17, 11);
                int botBand = Math.Min(5, Math.Max(1, h));
                RectGrad(g, new Rectangle(0, h - botBand, w, botBand), 90f, 0, 22, 17, 11, 60, 22, 17, 11);
            }
            _paperSize = rc.Size;
            return _paper;
        }

        /// <summary>线性透明渐变填充小工具（方向角 0=左→右，90=上→下）。</summary>
        private static void RectGrad(Graphics g, Rectangle r, float angle,
                                     int a0, int cr0, int cg0, int cb0, int a1, int cr1, int cg1, int cb1)
        {
            if (r.Width < 2 || r.Height < 2) { return; }
            using (LinearGradientBrush b = new LinearGradientBrush(r,
                       Color.FromArgb(a0, cr0, cg0, cb0), Color.FromArgb(a1, cr1, cg1, cb1), angle))
            {
                g.FillRectangle(b, r);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_paper != null) { _paper.Dispose(); _paper = null; }
                if (_baseCache != null) { _baseCache.Dispose(); _baseCache = null; }
            }
            base.Dispose(disposing);
        }

        // ---- 底图缓存：网格/包络/刻度只在数据或视图变化时重画，播放头/选区单独叠加 ----
        private Bitmap _baseCache;
        private Size _baseSize;
        private float[] _keyPeaks, _keyFxPeaks;
        private double _keyViewStart, _keyViewEnd, _keyPeakStart, _keyPeakEnd, _keyDecoded, _keyDuration;
        private bool _keyChart, _keyHasAudio, _keyFx;

        private bool BaseCacheValid()
        {
            return _baseCache != null && _baseSize == ClientSize
                && ReferenceEquals(_keyPeaks, Peaks)
                && ReferenceEquals(_keyFxPeaks, FxPeaks)
                && _keyFx == FxPreview
                && _keyViewStart == ViewStart && _keyViewEnd == ViewEnd
                && _keyPeakStart == PeakStart && _keyPeakEnd == PeakEnd
                && _keyDecoded == DecodedFraction && _keyDuration == Duration
                && _keyChart == ChartMode && _keyHasAudio == HasAudio;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (!BaseCacheValid())
            {
                if (_baseCache != null) { _baseCache.Dispose(); }
                _baseCache = new Bitmap(Math.Max(1, Width), Math.Max(1, Height));
                using (Graphics bg = Graphics.FromImage(_baseCache)) { PaintBase(bg); }
                _baseSize = ClientSize;
                _keyPeaks = Peaks;
                _keyFxPeaks = FxPeaks;
                _keyFx = FxPreview;
                _keyViewStart = ViewStart; _keyViewEnd = ViewEnd;
                _keyPeakStart = PeakStart; _keyPeakEnd = PeakEnd;
                _keyDecoded = DecodedFraction; _keyDuration = Duration;
                _keyChart = ChartMode; _keyHasAudio = HasAudio;
            }
            g.DrawImageUnscaled(_baseCache, 0, 0);
            PaintOverlay(g);
        }

        private void PaintBase(Graphics g)
        {
            Rectangle rc = ClientRectangle;
            g.DrawImageUnscaled(PaperBitmap(), 0, 0);

            int plotTop = 18;
            int plotBottom = rc.Height - RulerH - 4;
            int w = rc.Width - Pad * 2;
            if (w <= 10 || plotBottom <= plotTop) { return; }

            // 走纸网格 + 打孔边 + 页眉
            Color rk = _theme.Ruler;
            g.SmoothingMode = SmoothingMode.None;
            using (Pen micro = new Pen(Color.FromArgb(26, rk.R, rk.G, rk.B)))
            using (Pen grid = new Pen(Color.FromArgb(62, rk.R, rk.G, rk.B)))
            using (Pen major = new Pen(Color.FromArgb(128, rk.R, rk.G, rk.B)))
            using (Pen majorHi = new Pen(Color.FromArgb(46, 255, 250, 232)))
            {
                // 半格细线 + 一格线 + 五格主线（带右下 1px 压痕高光）
                for (int x = Pad, i = 0; x <= Pad + w; x += 16, i++)
                {
                    if (i % 10 == 0)
                    {
                        g.DrawLine(major, x, plotTop, x, plotBottom);
                        g.DrawLine(majorHi, x + 1, plotTop, x + 1, plotBottom);
                    }
                    else if ((i % 2) == 0) { g.DrawLine(grid, x, plotTop, x, plotBottom); }
                    else { g.DrawLine(micro, x, plotTop, x, plotBottom); }
                }
                for (int y = plotTop, i = 0; y <= plotBottom; y += 16, i++)
                {
                    if (i % 10 == 0)
                    {
                        g.DrawLine(major, Pad, y, Pad + w, y);
                        g.DrawLine(majorHi, Pad, y + 1, Pad + w, y + 1);
                    }
                    else if ((i % 2) == 0) { g.DrawLine(grid, Pad, y, Pad + w, y); }
                    else { g.DrawLine(micro, Pad, y, Pad + w, y); }
                }
                // 主线交点十字记号
                for (int x = Pad, i = 0; x <= Pad + w; x += 16, i++)
                {
                    if (i % 10 != 0) { continue; }
                    for (int y = plotTop, j = 0; y <= plotBottom; y += 16, j++)
                    {
                        if (j % 10 != 0) { continue; }
                        g.DrawLine(majorHi, x - 2, y, x + 2, y);
                        g.DrawLine(majorHi, x, y - 2, x, y + 2);
                    }
                }
            }
            // 打孔边：冲孔暗芯 + 右下纸白反光（看起来真有孔）
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush hole = new SolidBrush(Color.FromArgb(150, 62, 48, 31)))
            using (SolidBrush holeHi = new SolidBrush(Color.FromArgb(120, 255, 250, 234)))
            {
                for (int y = plotTop + 4; y < plotBottom - 2; y += 14)
                {
                    g.FillEllipse(hole, 3.2f, y + 0.3f, 4.2f, 4.2f);
                    g.FillEllipse(holeHi, 4.4f, y + 2.9f, 1.8f, 1.1f);
                    g.FillEllipse(hole, rc.Width - 7.6f, y + 0.3f, 4.2f, 4.2f);
                    g.FillEllipse(holeHi, rc.Width - 6.4f, y + 2.9f, 1.8f, 1.1f);
                }
            }
            g.SmoothingMode = SmoothingMode.None;
            using (SolidBrush hb = new SolidBrush(Color.FromArgb(198, _theme.RulerText)))
            using (SolidBrush hbBleed = new SolidBrush(Color.FromArgb(40, _theme.RulerText)))
            {
                string leftHead = "FIELD RECORDER · CH 1";
                g.DrawString(leftHead, _stencil, hbBleed, Pad + 2.6f, 2.6f);
                g.DrawString(leftHead, _stencil, hb, Pad + 2, 2);
                string chart = "CHART 50 mm/s";
                SizeF csz = g.MeasureString(chart, _stencil);
                g.DrawString(chart, _stencil, hbBleed, rc.Width - Pad - csz.Width + 0.6f, 2.6f);
                g.DrawString(chart, _stencil, hb, rc.Width - Pad - csz.Width, 2);
            }
            using (Pen border = new Pen(Color.FromArgb(186, rk.R, rk.G, rk.B)))
            {
                g.DrawRectangle(border, Pad - 1, plotTop - 1, w + 1, plotBottom - plotTop + 1);
            }
            // 纸窗压边：外缘 1px 深线
            using (Pen rim = new Pen(Color.FromArgb(224, 16, 20, 22)))
            {
                g.DrawRectangle(rim, 0, 0, rc.Width - 1, rc.Height - 1);
            }

            if (!HasAudio || Peaks == null || Peaks.Length == 0 || Duration <= 0)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (SolidBrush dim = new SolidBrush(Color.FromArgb(200, _theme.RulerText)))
                using (SolidBrush dimHi = new SolidBrush(Color.FromArgb(110, 255, 250, 234)))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    RectangleF tr = new RectangleF(Pad, plotTop, w, plotBottom - plotTop);
                    RectangleF trHi = new RectangleF(Pad, plotTop + 1f, w, plotBottom - plotTop);
                    g.DrawString("尚未获取音频 —— 请先在第 1 步下载网址，或载入本地文件",
                                 Font, dimHi, trHi, sf);
                    g.DrawString("尚未获取音频 —— 请先在第 1 步下载网址，或载入本地文件",
                                 Font, dim, tr, sf);
                }
                return;
            }

            int mid = (plotTop + plotBottom) / 2;
            int half = (plotBottom - plotTop) / 2 - 2;

            // 只画「已解码」的那一段：解码是流式的，波形随解码进度从左往右长出来
            int drawnW = (int)Math.Round(w * (DecodedFraction < 0 ? 0 : (DecodedFraction > 1 ? 1 : DecodedFraction)));
            if (drawnW < 0) { drawnW = 0; }
            if (drawnW > w) { drawnW = w; }

            // 中心零线：点划墨线，给记录笔迹一个基准
            using (Pen axis = new Pen(Color.FromArgb(64, rk.R, rk.G, rk.B), 1f))
            {
                axis.DashStyle = DashStyle.Dot;
                g.DrawLine(axis, Pad, mid, Pad + w, mid);
            }

            if (drawnW >= 2)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                bool fx = FxPreview && FxPeaks != null && FxPeaks.Length > 0;
                // 效果预览：老包络先画淡，再把处理后的包络叠在上面
                if (fx) { PaintEnvelope(g, Peaks, w, drawnW, mid, half, ChartMode, 0.28f); }
                PaintEnvelope(g, fx ? FxPeaks : Peaks, w, drawnW, mid, half, ChartMode, 1f);
                g.SmoothingMode = SmoothingMode.None;
            }

            // 尚未解码的部分画一条淡基线，示意"这里还没画完"
            if (drawnW < w)
            {
                using (Pen rest = new Pen(Color.FromArgb(120, rk.R, rk.G, rk.B)))
                {
                    g.DrawLine(rest, Pad + drawnW, mid, Pad + w, mid);
                }
            }

            // 刻度尺：步长含 0.1/0.2/0.5 秒；<1 秒按 0.1 秒精度显示；按文字宽度跳过重叠标签
            using (Pen tick = new Pen(Color.FromArgb(210, rk.R, rk.G, rk.B)))
            using (SolidBrush tl = new SolidBrush(_theme.RulerText))
            using (SolidBrush tlHi = new SolidBrush(Color.FromArgb(90, 255, 250, 234)))
            {
                double step = NiceStep(Span, w);
                double first = Math.Ceiling(ViewStart / step - 1e-9) * step;
                float lastRight = float.NegativeInfinity;
                for (double t = first; t <= ViewEnd + step * 1e-6; t += step)
                {
                    if (t < -1e-9) { continue; }
                    double tv = t < 0 ? 0 : t;
                    int x = XAt(tv);
                    g.DrawLine(tick, x, plotBottom + 1, x, plotBottom + 5);
                    // 刻度小圆帽
                    g.FillRectangle(tick.Brush, x - 1, plotBottom + 5, 2, 2);
                    string s = TickLabel(tv, step);
                    SizeF sz = g.MeasureString(s, Font);
                    float tx = x - sz.Width / 2;
                    if (tx < 0) { tx = 0; }
                    if (tx + sz.Width > rc.Width) { tx = Math.Max(0, rc.Width - sz.Width); }
                    if (tx < lastRight + 4) { continue; }
                    g.DrawString(s, Font, tlHi, tx, plotBottom + 7f);
                    g.DrawString(s, Font, tl, tx, plotBottom + 6);
                    lastRight = tx + sz.Width;
                }
            }
        }

        /// <summary>
        /// 画一层包络。<paramref name="alpha"/> 是整体不透明度系数（0..1）：
        /// 效果预览时原包络用低系数画淡，处理后的包络用 1.0 叠在上面。
        /// </summary>
        private void PaintEnvelope(Graphics g, float[] peaks, int w, int drawnW,
                                   int mid, int half, bool chart, float alpha)
        {
            if (peaks == null || peaks.Length == 0 || drawnW < 2) { return; }
            double ps = PeakStart, pe = PeakEnd;
            if (pe <= ps) { pe = ps + 1; }
            int pn = peaks.Length;
            Point[] top = new Point[drawnW];
            Point[] bot = new Point[drawnW];
            for (int x = 0; x < drawnW; x++)
            {
                double t = ViewStart + (x / (double)w) * Span;
                int i = (int)((t - ps) / (pe - ps) * pn);
                if (i < 0) { i = 0; }
                if (i >= pn) { i = pn - 1; }
                int h = (int)Math.Round(peaks[i] * half);
                if (h < 1) { h = 1; }
                top[x] = new Point(Pad + x, mid - h);
                bot[x] = new Point(Pad + x, mid + h);
            }
            Color ink = _theme.WaveBar;
            if (chart)
            {
                // 线条记录图（CHART）：不填墨，只留一条峰值描线，像记录笔划过的墨迹
                using (Pen bleed = new Pen(Scaled(24, ink, alpha), 2.8f))
                using (Pen edge = new Pen(Scaled(255, ink, alpha), 1.4f))
                {
                    bleed.LineJoin = LineJoin.Round;
                    edge.LineJoin = LineJoin.Round;
                    g.DrawLines(bleed, top);
                    g.DrawLines(edge, top);
                }
            }
            else
            {
                // 实心包络（WAVEFORM）：淡墨填充 + 洇纸淡边 + 墨色上下包络线
                using (Pen bleed = new Pen(Scaled(28, ink, alpha), 3.4f))
                using (Pen edge = new Pen(Scaled(255, ink, alpha), 1.5f))
                {
                    bleed.LineJoin = LineJoin.Round;
                    edge.LineJoin = LineJoin.Round;
                    Point[] poly = new Point[drawnW * 2];
                    Array.Copy(top, poly, drawnW);
                    for (int i = 0; i < drawnW; i++) { poly[drawnW + i] = bot[drawnW - 1 - i]; }
                    using (SolidBrush wave = new SolidBrush(Scaled(44, ink, alpha)))
                    {
                        g.FillPolygon(wave, poly);
                    }
                    g.DrawLines(bleed, top);
                    g.DrawLines(bleed, bot);
                    g.DrawLines(edge, top);
                    g.DrawLines(edge, bot);
                }
            }
        }

        private static Color Scaled(int baseAlpha, Color c, float mul)
        {
            int a = (int)Math.Round(baseAlpha * mul);
            if (a < 0) { a = 0; }
            if (a > 255) { a = 255; }
            return Color.FromArgb(a, c.R, c.G, c.B);
        }

        private void PaintOverlay(Graphics g)
        {
            Rectangle rc = ClientRectangle;
            int plotTop = 18;
            int plotBottom = rc.Height - RulerH - 4;
            int w = rc.Width - Pad * 2;
            if (w <= 10 || plotBottom <= plotTop) { return; }
            // 空状态只剩走纸底图与提示，不画选区括号/播放头（避免左缘出现一条孤立橙线）
            if (!HasAudio || Peaks == null || Peaks.Length == 0 || Duration <= 0) { return; }

            int xs = XAt(SelStart), xe = XAt(SelEnd);
            if (xe - xs < 2) { xe = xs + 2; }

            g.SmoothingMode = SmoothingMode.AntiAlias;
            int plotH = plotBottom - plotTop;
            Color se = _theme.SelEdge;

            // 选区外：压暗走纸（保留纸纹），略带纵向明暗
            using (SolidBrush shade = new SolidBrush(Color.FromArgb(_theme.DimAlpha, _theme.DimColor)))
            {
                int leftW = Math.Min(Math.Max(xs - Pad, 0), w);
                if (leftW > 0) { g.FillRectangle(shade, Pad, plotTop, leftW, plotH); }
                int rightX = Math.Max(xe, Pad);
                if (rightX < Pad + w) { g.FillRectangle(shade, rightX, plotTop, Pad + w - rightX, plotH); }
            }
            // 选区内：琥珀透明罩（上亮下暗，如光从左上扫过）
            int a = Math.Max(xs, Pad), b = Math.Min(xe, Pad + w);
            if (b > a)
            {
                int s0 = _theme.SelFillAlpha + 14;
                int s1 = _theme.SelFillAlpha > 8 ? _theme.SelFillAlpha - 6 : 0;
                using (LinearGradientBrush sel = new LinearGradientBrush(
                           new Rectangle(a, plotTop, Math.Max(2, b - a), Math.Max(2, plotH)),
                           Color.FromArgb(s0, se.R, se.G, se.B), Color.FromArgb(s1, se.R, se.G, se.B), 90f))
                {
                    g.FillRectangle(sel, a, plotTop, b - a, plotH);
                }
                int glW = Math.Min(16, b - a);
                using (LinearGradientBrush gl = new LinearGradientBrush(
                           new Rectangle(a, plotTop, Math.Max(2, glW), Math.Max(2, plotH)),
                           Color.FromArgb(36, se.R, se.G, se.B), Color.FromArgb(0, se.R, se.G, se.B), 0f))
                {
                    g.FillRectangle(gl, a, plotTop, glW, plotH);
                }
            }
            // 选区边界：落影 + 细红边 + 上下短横括号（带深色衬边）
            using (Pen sideShadow = new Pen(Color.FromArgb(42, 0, 0, 0), 2.2f))
            {
                g.DrawLine(sideShadow, xs + 1.2f, plotTop, xs + 1.2f, plotBottom);
                g.DrawLine(sideShadow, xe + 1.2f, plotTop, xe + 1.2f, plotBottom);
            }
            using (Pen sidePen = new Pen(Color.FromArgb(178, se.R, se.G, se.B), 1f))
            {
                g.DrawLine(sidePen, xs, plotTop, xs, plotBottom);
                g.DrawLine(sidePen, xe, plotTop, xe, plotBottom);
            }
            int cap = Math.Min(12, Math.Max(0, (xe - xs) / 2));
            using (Pen selSh = new Pen(Color.FromArgb(66, 0, 0, 0), 3.2f))
            using (Pen selPen = new Pen(se, 1.8f))
            using (Pen selHi = new Pen(Color.FromArgb(110, 255, 246, 220), 0.9f))
            {
                selSh.StartCap = LineCap.Round; selSh.EndCap = LineCap.Round;
                selPen.StartCap = LineCap.Round; selPen.EndCap = LineCap.Round;
                g.DrawLine(selSh, xs + 1, plotTop + 1.4f, xs + cap, plotTop + 1.4f);
                g.DrawLine(selSh, xs + 1, plotBottom + 1.4f, xs + cap, plotBottom + 1.4f);
                g.DrawLine(selSh, xe - cap, plotTop + 1.4f, xe, plotTop + 1.4f);
                g.DrawLine(selSh, xe - cap, plotBottom + 1.4f, xe, plotBottom + 1.4f);
                g.DrawLine(selPen, xs, plotTop, xs + cap, plotTop);
                g.DrawLine(selPen, xs, plotBottom, xs + cap, plotBottom);
                g.DrawLine(selPen, xe - cap, plotTop, xe, plotTop);
                g.DrawLine(selPen, xe - cap, plotBottom, xe, plotBottom);
                g.DrawLine(selHi, xs + 1.5f, plotTop - 0.7f, xs + Math.Max(2, cap - 1), plotTop - 0.7f);
                g.DrawLine(selHi, xe - Math.Max(2, cap - 1), plotTop - 0.7f, xe - 1.5f, plotTop - 0.7f);
            }

            DrawHandle(g, xs, plotTop, plotBottom, true);
            DrawHandle(g, xe, plotTop, plotBottom, false);

            int xp = XAt(Position);
            if (xp >= Pad - 2 && xp <= Pad + w + 2)
            {
                // 记录笔：投影 + 洇纸墨线 + 拉丝金属笔头 + 红色笔尖
                using (Pen phSh = new Pen(Color.FromArgb(32, 0, 0, 0), 2.4f))
                {
                    g.DrawLine(phSh, xp + 1.4f, plotTop + 11, xp + 1.4f, plotBottom + 4);
                }
                using (Pen phBleed = new Pen(Color.FromArgb(42, 58, 50, 38), 3.2f))
                using (Pen ph = new Pen(Color.FromArgb(196, 46, 38, 28), 1.1f))
                {
                    g.DrawLine(phBleed, xp, plotTop + 10, xp, plotBottom + 4);
                    g.DrawLine(ph, xp, plotTop + 10, xp, plotBottom + 4);
                }
                Rectangle body = new Rectangle(xp - 8, plotTop - 7, 16, 19);
                using (SolidBrush psh = new SolidBrush(Color.FromArgb(34, 0, 0, 0)))
                {
                    Kx9.FillRound(g, new Rectangle(body.X, body.Y + 2, body.Width, body.Height), 3, psh);
                }
                using (SolidBrush psh2 = new SolidBrush(Color.FromArgb(74, 0, 0, 0)))
                {
                    Kx9.FillRound(g, new Rectangle(body.X + 1, body.Y + 2, body.Width, body.Height), 3, psh2);
                }
                using (SolidBrush tipSh = new SolidBrush(Color.FromArgb(44, 0, 0, 0)))
                {
                    Kx9.FillRound(g, new Rectangle(xp - 4, body.Bottom + 1, 10, 7), 2, tipSh);
                }
                using (GraphicsPath bp = Kx9.Round(body, 3))
                {
                    using (LinearGradientBrush pb = new LinearGradientBrush(body,
                               Color.FromArgb(156, 168, 174), Color.FromArgb(54, 63, 68), 90f))
                    {
                        g.FillPath(pb, bp);
                    }
                    GraphicsState st = g.Save();
                    g.SetClip(bp, CombineMode.Intersect);
                    KxPaint.MetalTexture(g, body);
                    // 左侧受光
                    using (LinearGradientBrush side = new LinearGradientBrush(body,
                               Color.FromArgb(68, 238, 247, 252), Color.FromArgb(0, 238, 247, 252), 0f))
                    {
                        g.FillRectangle(side, body.X, body.Y, body.Width / 3 + 1, body.Height);
                    }
                    // 下缘压暗
                    using (LinearGradientBrush low = new LinearGradientBrush(body,
                               Color.FromArgb(0, 0, 0, 0), Color.FromArgb(88, 0, 0, 0), 90f))
                    {
                        g.FillRectangle(low, body.X, body.Y + body.Height / 2, body.Width, body.Height - body.Height / 2);
                    }
                    // 车削细槽
                    using (Pen gv = new Pen(Color.FromArgb(56, 0, 0, 0), 1f))
                    {
                        g.DrawLine(gv, body.X + 2, body.Y + 8.5f, body.Right - 2, body.Y + 8.5f);
                    }
                    using (Pen gvH = new Pen(Color.FromArgb(48, 255, 255, 255), 1f))
                    {
                        g.DrawLine(gvH, body.X + 2, body.Y + 9.6f, body.Right - 2, body.Y + 9.6f);
                    }
                    g.Restore(st);
                }
                using (Pen pe = new Pen(Color.FromArgb(240, 9, 12, 14), 1f))
                {
                    Kx9.DrawRound(g, body, 3, pe);
                }
                using (Pen phl = new Pen(Color.FromArgb(122, 255, 255, 255), 1f))
                {
                    g.DrawLine(phl, body.X + 3, body.Y + 1.4f, body.Right - 4, body.Y + 1.4f);
                }
                // 红色笔尖（亮面 → 暗面 + 左棱高光）
                Point[] tip = new Point[] {
                    new Point(xp - 4, body.Bottom - 1), new Point(xp + 4, body.Bottom - 1), new Point(xp, body.Bottom + 5)
                };
                using (LinearGradientBrush tipB = new LinearGradientBrush(
                           new Rectangle(xp - 5, body.Bottom - 1, 10, 7),
                           Color.FromArgb(238, 108, 62, 48), _theme.Playhead, 90f))
                {
                    g.FillPolygon(tipB, tip);
                }
                using (Pen tpe = new Pen(Color.FromArgb(214, 20, 10, 8), 1f))
                {
                    g.DrawPolygon(tpe, tip);
                }
                using (Pen tph = new Pen(Color.FromArgb(146, 255, 220, 204), 0.9f))
                {
                    g.DrawLine(tph, xp - 2.2f, body.Bottom - 0.2f, xp, body.Bottom + 2.2f);
                }
            }
        }
        internal static string TickLabel(double t, double step)
        {
            if (step < 1.0) { return Fmt.Clock(t); }
            return Fmt.Len(t);
        }

        private void DrawHandle(Graphics g, int x, int top, int bottom, bool isStart)
        {
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // 夹臂投影
            using (Pen sh = new Pen(Color.FromArgb(36, 0, 0, 0), 3f))
            {
                g.DrawLine(sh, x + 1.3f, top + 5, x + 1.3f, bottom - 5);
            }
            // 深色衬边 + 琥珀主杆 + 左缘高光
            using (Pen barDark = new Pen(Color.FromArgb(168, 24, 16, 8), 3.2f))
            {
                g.DrawLine(barDark, x, top + 5, x, bottom - 5);
            }
            using (Pen bar = new Pen(_theme.Handle, 1.8f))
            {
                g.DrawLine(bar, x, top + 5, x, bottom - 5);
            }
            using (Pen barHi = new Pen(Color.FromArgb(150, 255, 246, 220), 0.9f))
            {
                g.DrawLine(barHi, x - 0.7f, top + 6, x - 0.7f, bottom - 6);
            }
            DrawClampHead(g, new Rectangle(x - 8, top - 4, 16, 11));
            DrawClampHead(g, new Rectangle(x - 8, bottom - 7, 16, 11));
            g.SmoothingMode = old;
        }

        private void DrawClampHead(Graphics g, Rectangle r)
        {
            // 1) 接触投影：柔层 + 硬层
            using (SolidBrush soft = new SolidBrush(Color.FromArgb(30, 0, 0, 0)))
            {
                Kx9.FillRound(g, new Rectangle(r.X, r.Y + 2, r.Width, r.Height), 3, soft);
            }
            using (SolidBrush hard = new SolidBrush(Color.FromArgb(68, 0, 0, 0)))
            {
                Kx9.FillRound(g, new Rectangle(r.X + 1, r.Y + 2, r.Width - 1, r.Height - 1), 2, hard);
            }
            // 2) 拉丝金属底 + 倒角 + 描边
            using (GraphicsPath path = Kx9.Round(r, 2))
            {
                using (LinearGradientBrush b = new LinearGradientBrush(r,
                           Color.FromArgb(150, 162, 168), Color.FromArgb(48, 56, 61), 90f))
                {
                    g.FillPath(b, path);
                }
                GraphicsState st = g.Save();
                g.SetClip(path, CombineMode.Intersect);
                KxPaint.MetalTexture(g, r);
                using (LinearGradientBrush gloss = new LinearGradientBrush(r,
                           Color.FromArgb(72, 236, 246, 252), Color.FromArgb(0, 236, 246, 252), 90f))
                {
                    g.FillRectangle(gloss, r.X, r.Y, r.Width, Math.Max(2, r.Height / 2));
                }
                using (LinearGradientBrush low = new LinearGradientBrush(r,
                           Color.FromArgb(0, 0, 0, 0), Color.FromArgb(70, 0, 0, 0), 90f))
                {
                    g.FillRectangle(low, r.X, r.Y + r.Height / 2, r.Width, r.Height - r.Height / 2);
                }
                using (Pen under = new Pen(Color.FromArgb(62, 196, 214, 224), 1f))
                {
                    g.DrawLine(under, r.X + 2, r.Bottom - 1.3f, r.Right - 2, r.Bottom - 1.3f);
                }
                g.Restore(st);
                using (Pen hi = new Pen(Color.FromArgb(146, 255, 255, 255), 0.9f))
                {
                    g.DrawLine(hi, r.X + 3f, r.Y + 1.4f, r.Right - 3f, r.Y + 1.4f);
                }
                using (Pen e = new Pen(Color.FromArgb(238, 9, 12, 14), 1f))
                {
                    g.DrawPath(e, path);
                }
            }
            // 3) 中央深槽 + 琥珀嵌条 + 下唇高光
            float sy = r.Y + r.Height * 0.5f;
            using (Pen slot = new Pen(Color.FromArgb(178, 4, 6, 8), 2.6f))
            {
                g.DrawLine(slot, r.X + 4.2f, sy, r.Right - 4.2f, sy);
            }
            using (Pen slotHi = new Pen(Color.FromArgb(70, 232, 242, 248), 0.9f))
            {
                g.DrawLine(slotHi, r.X + 4.4f, sy + 1.6f, r.Right - 4.4f, sy + 1.6f);
            }
            using (Pen insert = new Pen(Color.FromArgb(240, _theme.SelEdge), 1.2f))
            {
                g.DrawLine(insert, r.X + 4.6f, sy - 0.3f, r.Right - 4.6f, sy - 0.3f);
            }
        }

        internal static double NiceStep(double duration, int width)
        {
            double[] steps = { 0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600 };
            double target = duration / Math.Max(2.0, width / 90.0);
            for (int i = 0; i < steps.Length; i++)
            {
                if (steps[i] >= target) { return steps[i]; }
            }
            return steps[steps.Length - 1];
        }
    }
}
