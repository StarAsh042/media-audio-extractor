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

        /// <summary>走纸底色（渐变 + 纤维颗粒 + 边缘老化），按尺寸缓存，避免每帧重画。</summary>
        private Bitmap PaperBitmap()
        {
            Rectangle rc = ClientRectangle;
            if (_paper != null && _paperSize == rc.Size) { return _paper; }
            if (_paper != null) { _paper.Dispose(); }
            int w = Math.Max(1, rc.Width), h = Math.Max(1, rc.Height);
            _paper = new Bitmap(w, h);
            using (Graphics g = Graphics.FromImage(_paper))
            {
                using (LinearGradientBrush lb = new LinearGradientBrush(
                           new Rectangle(0, 0, w, h),
                           Color.FromArgb(223, 214, 179), Color.FromArgb(201, 191, 155), 90f))
                {
                    g.FillRectangle(lb, new Rectangle(0, 0, w, h));
                }
                Random rnd = new Random(4711);
                int dots = Math.Max(40, Math.Min(360, w * h / 2600));
                using (SolidBrush grain = new SolidBrush(Color.FromArgb(10, 120, 104, 68)))
                {
                    for (int i = 0; i < dots; i++)
                    {
                        int x = rnd.Next(w), y = rnd.Next(h);
                        g.FillRectangle(grain, x, y, rnd.Next(1, 3), 1);
                    }
                }
                int band = Math.Max(2, h / 7);
                using (LinearGradientBrush edge = new LinearGradientBrush(
                           new Rectangle(0, h - band, w, band),
                           Color.FromArgb(0, 120, 100, 60), Color.FromArgb(46, 120, 100, 60), 90f))
                {
                    g.FillRectangle(edge, 0, h - band, w, band);
                }
            }
            _paperSize = rc.Size;
            return _paper;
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
        private float[] _keyPeaks;
        private double _keyViewStart, _keyViewEnd, _keyPeakStart, _keyPeakEnd, _keyDecoded, _keyDuration;
        private bool _keyChart, _keyHasAudio;

        private bool BaseCacheValid()
        {
            return _baseCache != null && _baseSize == ClientSize
                && ReferenceEquals(_keyPeaks, Peaks)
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
            using (Pen grid = new Pen(_theme.Ruler))
            using (Pen major = new Pen(Color.FromArgb(130, _theme.Ruler)))
            {
                for (int x = Pad, i = 0; x <= Pad + w; x += 32, i++)
                {
                    g.DrawLine(i % 5 == 0 ? major : grid, x, plotTop, x, plotBottom);
                }
                for (int y = plotTop, i = 0; y <= plotBottom; y += 32, i++)
                {
                    g.DrawLine(i % 5 == 0 ? major : grid, Pad, y, Pad + w, y);
                }
            }
            using (SolidBrush hole = new SolidBrush(Color.FromArgb(110, 90, 84, 60)))
            {
                for (int y = plotTop + 4; y < plotBottom - 2; y += 14)
                {
                    g.FillEllipse(hole, 3, y, 4, 4);
                    g.FillEllipse(hole, rc.Width - 7, y, 4, 4);
                }
            }
            using (SolidBrush hb = new SolidBrush(Color.FromArgb(150, _theme.RulerText)))
            {
                g.DrawString("KX-9 RECORDER · CH 1", _stencil, hb, Pad + 2, 2);
                string chart = "CHART 50 mm/s";
                SizeF csz = g.MeasureString(chart, _stencil);
                g.DrawString(chart, _stencil, hb, rc.Width - Pad - csz.Width, 2);
            }
            using (Pen border = new Pen(_theme.Ruler))
            {
                g.DrawRectangle(border, Pad - 1, plotTop - 1, w + 1, plotBottom - plotTop + 1);
            }

            if (!HasAudio || Peaks == null || Peaks.Length == 0 || Duration <= 0)
            {
                using (SolidBrush dim = new SolidBrush(_theme.Muted))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString("尚未获取音频 —— 请先在第 1 步下载网址，或载入本地文件",
                                 Font, dim, new RectangleF(Pad, plotTop, w, plotBottom - plotTop), sf);
                }
                return;
            }

            int mid = (plotTop + plotBottom) / 2;
            int half = (plotBottom - plotTop) / 2 - 2;
            int n = Peaks.Length;
            double ps = PeakStart, pe = PeakEnd;
            if (pe <= ps) { pe = ps + 1; }

            // 只画「已解码」的那一段：解码是流式的，波形随解码进度从左往右长出来
            int drawnW = (int)Math.Round(w * (DecodedFraction < 0 ? 0 : (DecodedFraction > 1 ? 1 : DecodedFraction)));
            if (drawnW < 0) { drawnW = 0; }
            if (drawnW > w) { drawnW = w; }

            if (drawnW >= 2)
            {
                Point[] top = new Point[drawnW];
                Point[] bot = new Point[drawnW];
                for (int x = 0; x < drawnW; x++)
                {
                    double t = ViewStart + (x / (double)w) * Span;
                    int i = (int)((t - ps) / (pe - ps) * n);
                    if (i < 0) { i = 0; }
                    if (i >= n) { i = n - 1; }
                    int h = (int)Math.Round(Peaks[i] * half);
                    if (h < 1) { h = 1; }
                    top[x] = new Point(Pad + x, mid - h);
                    bot[x] = new Point(Pad + x, mid + h);
                }
                using (Pen edge = new Pen(_theme.WaveBar, 1f))
                {
                    if (ChartMode)
                    {
                        g.DrawLines(edge, top);
                    }
                    else
                    {
                        // 实心包络：一次填充多边形，再描上下包络线（比逐像素画快得多）
                        Point[] poly = new Point[drawnW * 2];
                        Array.Copy(top, poly, drawnW);
                        for (int i = 0; i < drawnW; i++) { poly[drawnW + i] = bot[drawnW - 1 - i]; }
                        using (SolidBrush wave = new SolidBrush(Color.FromArgb(150, _theme.WaveBar)))
                        {
                            g.FillPolygon(wave, poly);
                        }
                        g.DrawLines(edge, top);
                        g.DrawLines(edge, bot);
                    }
                }
            }

            // 尚未解码的部分画一条淡基线，示意"这里还没画完"
            if (drawnW < w)
            {
                using (Pen rest = new Pen(_theme.Ruler))
                {
                    g.DrawLine(rest, Pad + drawnW, mid, Pad + w, mid);
                }
            }

            // 刻度尺：步长含 0.1/0.2/0.5 秒；<1 秒按 0.1 秒精度显示；按文字宽度跳过重叠标签
            using (Pen tick = new Pen(_theme.Ruler))
            using (SolidBrush tl = new SolidBrush(_theme.RulerText))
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
                    string s = TickLabel(tv, step);
                    SizeF sz = g.MeasureString(s, Font);
                    float tx = x - sz.Width / 2;
                    if (tx < 0) { tx = 0; }
                    if (tx + sz.Width > rc.Width) { tx = Math.Max(0, rc.Width - sz.Width); }
                    if (tx < lastRight + 4) { continue; }
                    g.DrawString(s, Font, tl, tx, plotBottom + 6);
                    lastRight = tx + sz.Width;
                }
            }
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

            using (SolidBrush shade = new SolidBrush(Color.FromArgb(_theme.DimAlpha, _theme.DimColor)))
            {
                int leftW = Math.Min(Math.Max(xs - Pad, 0), w);
                if (leftW > 0) { g.FillRectangle(shade, Pad, plotTop, leftW, plotBottom - plotTop); }
                int rightX = Math.Max(xe, Pad);
                if (rightX < Pad + w) { g.FillRectangle(shade, rightX, plotTop, Pad + w - rightX, plotBottom - plotTop); }
            }
            using (SolidBrush sel = new SolidBrush(Color.FromArgb(_theme.SelFillAlpha,
                                                                   _theme.SelEdge.R, _theme.SelEdge.G, _theme.SelEdge.B)))
            {
                int a = Math.Max(xs, Pad), b = Math.Min(xe, Pad + w);
                if (b > a) { g.FillRectangle(sel, a, plotTop, b - a, plotBottom - plotTop); }
            }
            // 橙色 TRIM 括号：两端的竖线 + 上下短横
            using (Pen selPen = new Pen(_theme.SelEdge, 1.6f))
            {
                g.DrawLine(selPen, xs, plotTop, xs, plotBottom);
                g.DrawLine(selPen, xe, plotTop, xe, plotBottom);
                int cap = Math.Min(12, Math.Max(0, (xe - xs) / 2));
                g.DrawLine(selPen, xs, plotTop, xs + cap, plotTop);
                g.DrawLine(selPen, xs, plotBottom, xs + cap, plotBottom);
                g.DrawLine(selPen, xe - cap, plotTop, xe, plotTop);
                g.DrawLine(selPen, xe - cap, plotBottom, xe, plotBottom);
            }

            DrawHandle(g, xs, plotTop, plotBottom, true);
            DrawHandle(g, xe, plotTop, plotBottom, false);

            int xp = XAt(Position);
            if (xp >= Pad - 2 && xp <= Pad + w + 2)
            {
                using (Pen ph = new Pen(_theme.Playhead, 2f))
                {
                    g.DrawLine(ph, xp, plotTop - 4, xp, plotBottom + 4);
                }
                using (SolidBrush phb = new SolidBrush(_theme.Playhead))
                {
                    g.FillPolygon(phb, new Point[] {
                        new Point(xp - 5, plotTop - 4), new Point(xp + 5, plotTop - 4), new Point(xp, plotTop + 4)
                    });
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
            using (SolidBrush b = new SolidBrush(_theme.Handle))
            {
                g.FillRectangle(b, x - 1, top, 2, bottom - top);
                g.FillRectangle(b, x - 4, top, 8, 7);
                Point[] tri = isStart
                    ? new Point[] { new Point(x - 4, top + 7), new Point(x + 4, top + 7), new Point(x, top + 12) }
                    : new Point[] { new Point(x - 4, top + 7), new Point(x + 4, top + 7), new Point(x, top + 12) };
                g.FillPolygon(b, tri);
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
