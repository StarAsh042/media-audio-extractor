using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MediaAudioExtractor
{
    // ------------------------------------------------------------------
    //  KX-9 单画布界面：布局 / 命中区域 / 绘制 / 鼠标路由
    //  · 整个机壳只有一个自绘 HWND（KxCanvas）
    //  · 文字输入类控件（TextBox / ComboBox / NumericUpDown / 波形）是画布的子控件
    //  · 其余按键/旋钮/表/灯都是画布上的区域，由 _hit 表路由
    // ------------------------------------------------------------------
    internal sealed partial class MainForm
    {
        // ---- 画布与命中区域 ----
        private KxCanvas _canvas;
        private readonly Dictionary<string, Rectangle> _hit = new Dictionary<string, Rectangle>();
        private string _pressed;
        private string _dragging;
        private Point _dragStart;
        private double _dragValue0;
        private float _layoutScale = 1f;

        // ---- 可交互部件的状态 ----
        private double _knobTrimValue = 0.5;
        private double _knobMonitorValue = 1.0;
        private double _knobScrubValue;
        private double _vuLShown, _vuRShown;
        private bool _lampPhonesOn, _lampPowerOn, _lampSignalOn;
        private bool _muted;
        private bool _videoVisible;
        private bool _videoEnabled;
        private string _playLabel = "▶ 播放";
        private string _downloadLabel = "① 下载音频";
        private bool _downloadEnabled, _cancelEnabled, _playEnabled, _stopEnabled, _auditionEnabled;
        private bool _markStartEnabled, _markEndEnabled, _selectAllEnabled, _exportEnabled, _fmtKeysEnabled;
        private bool _tabChart;
        private string _srcTitle = "NO SOURCE";
        private string _srcMeta = "粘贴网址或选择/拖入文件";
        private string _srcRight = "STANDBY";
        private bool _srcLamp;
        private string _downStatus = "";
        private string _exportStatus = "尚未载入音频。";
        private string _timeText = "00:00.0 / 00:00.0";
        private string _selLenText = "选区时长：0.0 秒";
        private int _progress;
        private bool _progressMarquee;

        // ---- 静态层缓存与布局矩形 ----
        private Bitmap _caseLayer, _contentLayer;
        private Size _staticSize;
        private readonly Dictionary<string, Rectangle> _hitFixed = new Dictionary<string, Rectangle>();
        private Rectangle _rcSource, _rcShaping, _rcPatch, _rcMonitor;
        private Rectangle _rcWavePanel, _rcTransport, _rcExport;
        private Rectangle _rcSrcDisplay, _rcLogDisplay, _rcTimeDisplay;
        private Rectangle _rcPatchPlate, _rcMonitorPlate, _rcGrille, _rcVuL, _rcVuR;
        private int _headerH = 56, _footerH = 36;
        private Size _lastLayoutSize;
        private bool _inSizeMove;   // 正在拖动边框/最大化动画：期间拉伸缓存，松手后再排版
        private bool _staleLayers;  // 尺寸已变但图层尚未重新烘焙（延迟到窗口稳定后）
        private System.Windows.Forms.Timer _settleTimer;
        private string _hover;
        private bool _helpMode;

        private const int ColLeftW = 320;
        private const int ColRightW = 292;
        private const int SrcH = 280;
        private const int ShapingH = 160;
        private const int BottomBoxH = 226;
        private const int TransportH = 88;

        // ================= 构建 =================
        private void BuildUi()
        {
            SuspendLayout();
            Text = "KX-9 视频音频提取器 v" + Program.AppVersion + "  —  下载整段音频 → 拖动选区试听 → 裁剪保存";
            Font = Kx9.Ui9;
            FormBorderStyle = FormBorderStyle.None;
            ClientSize = new Size(1280, 840);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = SizeFromClientSize(new Size(1240, 720));
            BackColor = Kx9.Case;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch (Exception) { }

            _canvas = new KxCanvas(this);
            _canvas.Dock = DockStyle.Fill;
            Controls.Add(_canvas);

            // ---- 真实输入控件（画布的子控件，坐标 = 窗体客户区坐标） ----
            _txtUrl = new TextBox();
            _txtUrl.TextChanged += delegate(object s, EventArgs e) { RefreshUiState(); };

            _txtOut = new TextBox();

            _txtName = new TextBox();
            _txtName.TextChanged += OnNameChanged;

            _txtLog = new TextBox();
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.WordWrap = false;
            _txtLog.Tag = "log";

            _cmbQuality = new ComboBox();
            _cmbQuality.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbQuality.Items.AddRange(new object[]
            {
                "最好音质（自动）", "标准（≤128 kbps）", "省流量（≤64 kbps）"
            });
            _cmbQuality.SelectedIndex = 0;

            _cmbFormat = new ComboBox();
            _cmbFormat.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbFormat.Items.AddRange(AudioFormats.DisplayNames());
            _cmbFormat.SelectedIndex = 0;

            _cmbBitrate = new ComboBox();
            _cmbBitrate.DropDownStyle = ComboBoxStyle.DropDownList;

            _numFadeIn = MakeNum();
            _numFadeIn.DecimalPlaces = 1;
            _numFadeIn.Increment = 0.5m;
            _numFadeIn.Minimum = 0;
            _numFadeIn.Maximum = (decimal)ExportOptions.MaxFadeSec;
            _numFadeOut = MakeNum();
            _numFadeOut.DecimalPlaces = 1;
            _numFadeOut.Increment = 0.5m;
            _numFadeOut.Minimum = 0;
            _numFadeOut.Maximum = (decimal)ExportOptions.MaxFadeSec;
            _numGain = MakeNum();
            _numGain.DecimalPlaces = 1;
            _numGain.Increment = 0.5m;
            _numGain.Minimum = (decimal)ExportOptions.MinGainDb;
            _numGain.Maximum = (decimal)ExportOptions.MaxGainDb;
            _numStart = MakeNum();
            _numStart.DecimalPlaces = 1;
            _numStart.Increment = 1;
            _numStart.Maximum = 100000;
            _numStart.ValueChanged += OnSelectionNumbers;
            _numEnd = MakeNum();
            _numEnd.DecimalPlaces = 1;
            _numEnd.Increment = 1;
            _numEnd.Maximum = 100000;
            _numEnd.ValueChanged += OnSelectionNumbers;

            // 状态载体：绘制由画布完成，保留 CheckBox 以复用既有逻辑与自检接口
            _chkLowCut = new CheckBox();
            _chkLowCut.Text = "低切 80Hz";
            _chkLowCut.Size = new Size(1, 1);
            _chkLowCut.Location = new Point(0, 0);
            _chkLowCut.Visible = false;
            _chkLoudnorm = new CheckBox();
            _chkLoudnorm.Text = "响度标准化";
            _chkLoudnorm.Size = new Size(1, 1);
            _chkLoudnorm.Location = new Point(2, 0);
            _chkLoudnorm.Visible = false;

            _wave = new WaveformView();
            _wave.SelectionChanged += OnWaveSelection;
            _wave.SeekRequested += OnWaveSeek;
            _wave.ViewChanged += OnWaveViewChanged;
            _wave.PositionPreview += delegate(object s, EventArgs e) { UpdateTimeLabel(); };

            _canvas.Controls.AddRange(new Control[] { _txtUrl, _txtOut, _txtName, _txtLog,
                                                      _cmbQuality, _cmbFormat, _cmbBitrate,
                                                      _numFadeIn, _numFadeOut, _numGain,
                                                      _numStart, _numEnd,
                                                      _chkLowCut, _chkLoudnorm, _wave });

            // 格式/滤镜联动
            PopulateBitrateChoices(0);
            _cmbFormat.SelectedIndexChanged += OnFormatChanged;
            _numFadeIn.ValueChanged += OnExportOptionChanged;
            _numFadeOut.ValueChanged += OnExportOptionChanged;
            _numGain.ValueChanged += delegate
            {
                _knobTrimValue = ((double)_numGain.Value + 24.0) / 48.0;
                if (_canvas != null) { _canvas.Invalidate(); }
            };
            _numGain.ValueChanged += OnExportOptionChanged;
            _chkLowCut.CheckedChanged += OnExportOptionChanged;
            _chkLoudnorm.CheckedChanged += OnExportOptionChanged;

            Resize += delegate { if (!_inSizeMove) { LayoutKx9(); } };

            // 尺寸稳定后再重新烘焙图层（最大化/还原先立即拉伸旧图层，避免卡顿）
            _settleTimer = new System.Windows.Forms.Timer();
            _settleTimer.Interval = 160;
            _settleTimer.Tick += delegate
            {
                _settleTimer.Stop();
                _staleLayers = false;
                if (_canvas != null) { _canvas.Invalidate(); }
                if (_profiling) { Prof("settle tick（开始烘焙）"); }
            };
            ResumeLayout(false);
            PerformLayout();
            LayoutKx9();
        }

        private static NumericUpDown MakeNum()
        {
            NumericUpDown n = new NumericUpDown();
            n.Size = new Size(64, 23);
            return n;
        }

        // ================= 自适应布局 =================
        private float UiScale()
        {
            float s = 1f;
            try
            {
                using (Graphics g = CreateGraphics()) { s = g.DpiX / 96f; }
            }
            catch (Exception) { }
            if (s <= 0 || s > 4) { s = 1f; }
            return s;
        }

        private static int Px(int v, float s) { return (int)Math.Round(v * s); }

        private void LayoutKx9()
        {
            if (_canvas == null || _wave == null) { return; }
            System.Diagnostics.Stopwatch prof = _profiling ? System.Diagnostics.Stopwatch.StartNew() : null;
            float s = UiScale();
            _layoutScale = s;
            _headerH = Px(56, s);
            _footerH = Px(36, s);

            int leftX = Px(28, s);
            int colH = Math.Max(Px(720, s), ClientSize.Height - _headerH - _footerH);
            _rcSource = new Rectangle(leftX, _headerH, Px(ColLeftW, s), Px(SrcH, s));
            _rcShaping = new Rectangle(leftX, _rcSource.Bottom + Px(10, s), Px(ColLeftW, s), Px(ShapingH, s));
            _rcPatch = new Rectangle(leftX, _rcShaping.Bottom + Px(10, s), Px(ColLeftW, s),
                                     colH - Px(SrcH + ShapingH + 20, s));

            int centerX = leftX + Px(ColLeftW, s);
            int centerW = Math.Max(Px(576, s),
                ClientSize.Width - Px(52, s) - Px(ColLeftW, s) - Px(ColRightW, s));
            _rcWavePanel = new Rectangle(centerX, _headerH, centerW, colH - Px(BottomBoxH, s));
            _rcTransport = new Rectangle(centerX, _rcWavePanel.Bottom, centerW, Px(TransportH, s));
            _rcExport = new Rectangle(centerX, _rcTransport.Bottom + Px(10, s), centerW,
                                     colH - Px(BottomBoxH, s) - Px(TransportH, s) - Px(10, s));
            _rcMonitor = new Rectangle(centerX + centerW, _headerH, Px(ColRightW, s), colH);

            _hit.Clear();

            // ---------- 01 SOURCE ----------
            _rcSrcDisplay = new Rectangle(_rcSource.X + Px(10, s), _rcSource.Y + Px(28, s),
                                          _rcSource.Width - Px(20, s), Px(80, s));
            Place(_txtUrl, _rcSource.X + Px(10, s), _rcSource.Y + Px(112, s), _rcSource.Width - Px(114, s), Px(23, s));
            Hit("paste", _rcSource.X + Px(222, s), _rcSource.Y + Px(111, s), Px(88, s), Px(25, s));
            Hit("download", _rcSource.X + Px(10, s), _rcSource.Y + Px(142, s), Px(112, s), Px(28, s));
            Hit("video", _rcSource.X + Px(126, s), _rcSource.Y + Px(142, s), Px(92, s), Px(28, s));
            Hit("cancel", _rcSource.X + Px(222, s), _rcSource.Y + Px(142, s), Px(88, s), Px(28, s));
            Place(_cmbQuality, _rcSource.X + Px(52, s), _rcSource.Y + Px(174, s), Px(148, s), Px(25, s));
            Place(_txtOut, _rcSource.X + Px(10, s), _rcSource.Y + Px(202, s), _rcSource.Width - Px(94, s), Px(23, s));
            Hit("browse", _rcSource.X + Px(242, s), _rcSource.Y + Px(201, s), Px(68, s), Px(25, s));

            // ---------- 02 SHAPING ----------
            Place(_numFadeIn, _rcShaping.X + Px(46, s), _rcShaping.Y + Px(26, s), Px(64, s), Px(23, s));
            Place(_numFadeOut, _rcShaping.X + Px(170, s), _rcShaping.Y + Px(26, s), Px(64, s), Px(23, s));
            Place(_numGain, _rcShaping.X + Px(46, s), _rcShaping.Y + Px(56, s), Px(64, s), Px(23, s));
            Hit("lowcut", _rcShaping.X + Px(12, s), _rcShaping.Y + Px(86, s), Px(104, s), Px(22, s));
            Hit("loudnorm", _rcShaping.X + Px(128, s), _rcShaping.Y + Px(86, s), Px(110, s), Px(22, s));
            Hit("knobTrim", _rcShaping.X + Px(250, s), _rcShaping.Y + Px(72, s), Px(58, s), Px(76, s));

            // ---------- 03 PATCH ----------
            int plateY = _rcPatch.Bottom - Px(44, s);
            _rcPatchPlate = new Rectangle(_rcPatch.X + Px(10, s), plateY, _rcPatch.Width - Px(20, s), Px(34, s));
            int logH = Math.Max(Px(50, s), plateY - Px(6, s) - _rcPatch.Y - Px(28, s));
            _rcLogDisplay = new Rectangle(_rcPatch.X + Px(10, s), _rcPatch.Y + Px(28, s),
                                          _rcPatch.Width - Px(20, s), logH);
            Place(_txtLog, _rcLogDisplay.X + Px(8, s), _rcLogDisplay.Y + Px(22, s),
                  _rcLogDisplay.Width - Px(16, s), Math.Max(Px(20, s), logH - Px(30, s)));

            // ---------- 中列：走纸 ----------
            int wpW = _rcWavePanel.Width, wpH = _rcWavePanel.Height;
            Hit("tabWave", _rcWavePanel.X + Px(12, s), _rcWavePanel.Y + Px(12, s), Px(104, s), Px(26, s));
            Hit("tabChart", _rcWavePanel.X + Px(122, s), _rcWavePanel.Y + Px(12, s), Px(88, s), Px(26, s));
            Rectangle waveRc = new Rectangle(_rcWavePanel.X + Px(12, s), _rcWavePanel.Y + Px(46, s),
                Math.Max(Px(120, s), wpW - Px(24, s)),
                Math.Max(Px(80, s), wpH - Px(46, s) - Px(66, s)));
            if (_wave.Bounds != waveRc) { _wave.Bounds = waveRc; }

            int rowA = _rcWavePanel.Bottom - Px(62, s);
            int rowB = _rcWavePanel.Bottom - Px(31, s);
            Place(_numStart, _rcWavePanel.X + Px(48, s), rowA, Px(74, s), Px(23, s));
            Place(_numEnd, _rcWavePanel.X + Px(162, s), rowA, Px(74, s), Px(23, s));
            Hit("selectAll", _rcWavePanel.X + Px(244, s), rowA, Px(64, s), Px(28, s));
            Hit("focusSel", _rcWavePanel.X + Px(312, s), rowA, Px(78, s), Px(28, s));
            Hit("goStart", _rcWavePanel.X + Px(394, s), rowA, Px(82, s), Px(28, s));

            Hit("markStart", _rcWavePanel.X + Px(12, s), rowB, Px(92, s), Px(28, s));
            Hit("markEnd", _rcWavePanel.X + Px(108, s), rowB, Px(92, s), Px(28, s));
            Hit("zoomOut", _rcWavePanel.X + Px(204, s), rowB, Px(44, s), Px(28, s));
            Hit("zoomIn", _rcWavePanel.X + Px(252, s), rowB, Px(44, s), Px(28, s));
            Hit("fitAll", _rcWavePanel.X + Px(300, s), rowB, Px(60, s), Px(28, s));

            // ---------- 中列：传输排 ----------
            int ty = _rcTransport.Y + Px(22, s);
            Hit("rew", _rcTransport.X + Px(12, s), ty, Px(46, s), Px(42, s));
            Hit("play", _rcTransport.X + Px(64, s), ty, Px(68, s), Px(42, s));
            Hit("stop", _rcTransport.X + Px(138, s), ty, Px(46, s), Px(42, s));
            Hit("fwd", _rcTransport.X + Px(190, s), ty, Px(46, s), Px(42, s));
            _rcTimeDisplay = new Rectangle(_rcTransport.X + Px(244, s), _rcTransport.Y + Px(20, s),
                                           Px(160, s), Px(50, s));
            int scrubX = _rcTransport.Right - Px(10, s) - Px(58, s);
            Hit("knobScrub", scrubX, _rcTransport.Y + Px(14, s), Px(58, s), Px(66, s));
            Hit("audition", scrubX - Px(8, s) - Px(66, s), ty, Px(66, s), Px(42, s));

            // ---------- 中列：导出行 ----------
            int ew = _rcExport.Width;
            for (int i = 0; i < AudioFormats.All.Length; i++)
            {
                Hit("fmt" + i, _rcExport.X + Px(12 + i * 55, s), _rcExport.Y + Px(26, s), Px(50, s), Px(26, s));
            }
            Place(_cmbFormat, _rcExport.X + Px(288, s), _rcExport.Y + Px(26, s), Px(78, s), Px(25, s));
            Place(_cmbBitrate, _rcExport.X + Px(372, s), _rcExport.Y + Px(26, s), Px(72, s), Px(25, s));
            Place(_txtName, _rcExport.X + Px(12, s), _rcExport.Y + Px(58, s), ew - Px(110, s), Px(23, s));
            Hit("openDir", _rcExport.Right - Px(12, s) - Px(80, s), _rcExport.Y + Px(57, s), Px(80, s), Px(25, s));
            Hit("export", _rcExport.Right - Px(12, s) - Px(124, s), _rcExport.Y + Px(90, s), Px(124, s), Px(32, s));

            // ---------- 右列：MONITOR ----------
            _rcVuL = new Rectangle(_rcMonitor.X + Px(10, s), _rcMonitor.Y + Px(28, s), Px(128, s), Px(92, s));
            _rcVuR = new Rectangle(_rcMonitor.X + Px(146, s), _rcMonitor.Y + Px(28, s), Px(128, s), Px(92, s));
            _rcGrille = new Rectangle(_rcMonitor.X + Px(34, s), _rcMonitor.Y + Px(148, s), Px(224, s), Px(224, s));
            Hit("knobMonitor", _rcMonitor.X + Px(70, s), _rcMonitor.Y + Px(380, s), Px(152, s), Px(142, s));
            Hit("lampPhones", _rcMonitor.X + Px(16, s), _rcMonitor.Y + Px(536, s), Px(64, s), Px(40, s));

            _rcMonitorPlate = new Rectangle(_rcMonitor.X + Px(10, s), _rcMonitor.Bottom - Px(46, s),
                                            _rcMonitor.Width - Px(20, s), Px(36, s));

            // ---------- 窗口键（固定在视口右上角） ----------
            int kw = Px(30, s), kh = Px(22, s);
            int kx = ClientSize.Width - Px(24, s) - kw;
            _hitFixed.Clear();
            _hitFixed["winClose"] = new Rectangle(kx, Px(12, s), kw, kh);
            _hitFixed["winMax"] = new Rectangle(kx - Px(6, s) - kw, Px(12, s), kw, kh);
            _hitFixed["winMin"] = new Rectangle(kx - Px(12, s) - kw * 2, Px(12, s), kw, kh);
            _hitFixed["help"] = new Rectangle(kx - Px(18, s) - kw * 3, Px(12, s), kw, kh);

            // 画布的最小可滚动区域：内容按虚拟坐标排布，小窗口时统一滚动
            int needW = _rcMonitor.Right + Px(24, s);
            int needH = _headerH + colH + _footerH;
            Size min = new Size(Math.Max(_canvas.ClientSize.Width, needW),
                                Math.Max(_canvas.ClientSize.Height, needH));
            if (_canvas.AutoScrollMinSize != min) { _canvas.AutoScrollMinSize = min; }

            if (_lastLayoutSize != ClientSize)
            {
                _lastLayoutSize = ClientSize;
                if (_caseLayer != null)
                {
                    // 先继续拉伸旧图层，等窗口尺寸稳定后再烘焙
                    _staleLayers = true;
                    if (_settleTimer != null)
                    {
                        _settleTimer.Stop();
                        _settleTimer.Start();
                    }
                }
            }
            _canvas.Invalidate();
            if (prof != null)
            {
                prof.Stop();
                Prof("LayoutKx9 " + ClientSize.Width + "x" + ClientSize.Height +
                     " = " + prof.ElapsedMilliseconds + " ms");
            }
        }

        private static readonly bool _profiling =
            Environment.GetEnvironmentVariable("MAE_PROFILE") == "1";

        private static void Prof(string line)
        {
            try
            {
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mae-profile.txt"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + "  " + line + Environment.NewLine);
            }
            catch (Exception) { }
        }

        private static void ProfStep(string label, System.Diagnostics.Stopwatch sw)
        {
            if (sw == null) { return; }
            long ms = sw.ElapsedMilliseconds;
            Prof("  step " + label + " = " + ms + " ms");
            sw.Restart();
        }

        private void Place(Control c, int x, int y, int w, int h)
        {
            Rectangle r = new Rectangle(x, y, Math.Max(1, w), Math.Max(1, h));
            if (c.Bounds != r) { c.Bounds = r; }
        }

        private void Hit(string id, int x, int y, int w, int h)
        {
            _hit[id] = new Rectangle(x, y, w, h);
        }

        private Rectangle R(string id)
        {
            Rectangle r;
            return _hit.TryGetValue(id, out r) ? r : Rectangle.Empty;
        }

        // ================= 绘制 =================
        internal void PaintMachine(Graphics g)
        {
            if (_canvas == null || _hit.Count == 0) { return; }
            System.Diagnostics.Stopwatch prof = _profiling ? System.Diagnostics.Stopwatch.StartNew() : null;
            long bakeMs = -1;
            bool stretch = (_inSizeMove || _staleLayers) && _caseLayer != null && _staticSize != ClientSize;
            if (stretch)
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.DrawImage(_caseLayer, new Rectangle(Point.Empty, ClientSize));
            }
            else
            {
                System.Diagnostics.Stopwatch bake = _profiling ? System.Diagnostics.Stopwatch.StartNew() : null;
                EnsureLayers();
                if (bake != null) { bake.Stop(); bakeMs = bake.ElapsedMilliseconds; }
                if (_caseLayer != null) { g.DrawImageUnscaled(_caseLayer, 0, 0); }
            }

            Point scroll = _canvas.AutoScrollPosition;
            GraphicsState st = g.Save();
            g.TranslateTransform(scroll.X, scroll.Y);
            if (stretch && _contentLayer != null)
            {
                g.DrawImage(_contentLayer, new Rectangle(Point.Empty, ClientSize));
            }
            else if (!stretch && _contentLayer != null)
            {
                g.DrawImageUnscaled(_contentLayer, 0, 0);
            }
            PaintDynamic(g);
            g.Restore(st);

            KxPaint.Chrome(g, ClientSize);
            KxPaint.Key(g, RF("winMin"), "–", KxKeyKind.Plastic, true, false, _pressed == "winMin");
            KxPaint.Key(g, RF("winMax"), "□", KxKeyKind.Plastic, true, false, _pressed == "winMax");
            KxPaint.Key(g, RF("winClose"), "✕", KxKeyKind.Plastic, true, false, _pressed == "winClose");
            KxPaint.Key(g, RF("help"), "?", KxKeyKind.Plastic, true, _helpMode, _pressed == "help");
            if (_helpMode) { PaintHelp(g); }
            if (prof != null)
            {
                prof.Stop();
                Prof("Paint stretch=" + stretch + " bake=" + bakeMs +
                     " total=" + prof.ElapsedMilliseconds + " ms");
            }
        }

        /// <summary>F1 帮助模式：压暗全屏并描边所有可交互区域。</summary>
        private void PaintHelp(Graphics g)
        {
            using (SolidBrush dim = new SolidBrush(Color.FromArgb(165, 8, 12, 6)))
            {
                g.FillRectangle(dim, ClientRectangle);
            }
            using (Pen hp = new Pen(Color.FromArgb(235, Kx9.Amber), 2f))
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(34, Kx9.Amber)))
            {
                foreach (KeyValuePair<string, Rectangle> kv in _hit)
                {
                    Kx9.FillRound(g, kv.Value, 4, fill);
                    Kx9.DrawRound(g, kv.Value, 4, hp);
                }
                foreach (KeyValuePair<string, Rectangle> kv in _hitFixed)
                {
                    Kx9.FillRound(g, kv.Value, 4, fill);
                    Kx9.DrawRound(g, kv.Value, 4, hp);
                }
                // 真实子控件（输入框、下拉、数值、波形、日志）也描边
                Point scroll = _canvas.AutoScrollPosition;
                foreach (Control c in _canvas.Controls)
                {
                    if (!c.Visible || c.Width < 8 || c.Height < 8) { continue; }
                    Rectangle cr = c.Bounds;
                    cr.Offset(scroll);
                    cr.Inflate(2, 2);
                    Kx9.DrawRound(g, cr, 4, hp);
                }
            }
            string hint = "琥珀色描边 = 可点击 / 可拖动 · 按 F1 或点击任意处退出";
            Size sz = TextRenderer.MeasureText(g, hint, Kx9.Ui9);
            Rectangle box = new Rectangle((Width - sz.Width) / 2 - 12, Height - 66, sz.Width + 24, 30);
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(225, 24, 32, 24))) { g.FillRectangle(bg, box); }
            using (Pen bp = new Pen(Kx9.Amber)) { g.DrawRectangle(bp, box); }
            Kx9.CenterText(g, hint, Kx9.Ui9, Kx9.Amber, box);
        }

        private Rectangle RF(string id)
        {
            Rectangle r;
            return _hitFixed.TryGetValue(id, out r) ? r : Rectangle.Empty;
        }

        private void PaintDynamic(Graphics g)
        {
            // ---- 显示窗文字 ----
            DrawSourceDisplay(g);
            DrawTimeText(g);
            DrawProgress(g);
            DrawTrimCaption(g);

            // ---- SOURCE ----
            KxPaint.Key(g, R("paste"), "粘贴", KxKeyKind.Plastic, _txtUrl.Enabled, false, _pressed == "paste");
            KxPaint.Key(g, R("download"), _downloadLabel, KxKeyKind.Plastic, _downloadEnabled, false, _pressed == "download");
            if (_videoVisible)
            {
                KxPaint.Key(g, R("video"), "下载视频", KxKeyKind.Plastic, _videoEnabled, false, _pressed == "video");
            }
            KxPaint.Key(g, R("cancel"), "取消", KxKeyKind.Plastic, _cancelEnabled, false, _pressed == "cancel");
            KxPaint.Key(g, R("browse"), "浏览…", KxKeyKind.Plastic, _txtOut.Enabled, false, _pressed == "browse");

            // ---- SHAPING ----
            KxPaint.Toggle(g, R("lowcut"), _chkLowCut.Checked, _chkLowCut.Enabled, "低切 80Hz");
            KxPaint.Toggle(g, R("loudnorm"), _chkLoudnorm.Checked, _chkLoudnorm.Enabled, "响度标准化");
            KxPaint.Knob(g, R("knobTrim"), "TRIM", _knobTrimValue, true);

            // ---- 走纸区 ----
            KxPaint.Key(g, R("tabWave"), "WAVEFORM", KxKeyKind.Amber, true, !_tabChart, _pressed == "tabWave");
            KxPaint.Key(g, R("tabChart"), "CHART", KxKeyKind.Plastic, true, _tabChart, _pressed == "tabChart");
            KxPaint.Key(g, R("markStart"), "起点=播放头", KxKeyKind.Plastic, _markStartEnabled, false, _pressed == "markStart");
            KxPaint.Key(g, R("markEnd"), "终点=播放头", KxKeyKind.Plastic, _markEndEnabled, false, _pressed == "markEnd");
            KxPaint.Key(g, R("zoomOut"), "－", KxKeyKind.Plastic, true, false, _pressed == "zoomOut");
            KxPaint.Key(g, R("zoomIn"), "＋", KxKeyKind.Plastic, true, false, _pressed == "zoomIn");
            KxPaint.Key(g, R("fitAll"), "全览", KxKeyKind.Plastic, true, false, _pressed == "fitAll");
            KxPaint.Key(g, R("selectAll"), "全选", KxKeyKind.Plastic, _selectAllEnabled, false, _pressed == "selectAll");
            KxPaint.Key(g, R("focusSel"), "聚焦选区", KxKeyKind.Plastic, true, false, _pressed == "focusSel");
            KxPaint.Key(g, R("goStart"), "回到开头", KxKeyKind.Plastic, true, false, _pressed == "goStart");

            // ---- 传输排 ----
            KxPaint.Key(g, R("rew"), "◀ 1s", KxKeyKind.Plastic, _wave.HasAudio, false, _pressed == "rew");
            KxPaint.Key(g, R("play"), _playLabel, KxKeyKind.Red, _playEnabled, false, _pressed == "play");
            KxPaint.Key(g, R("stop"), "■", KxKeyKind.Plastic, _stopEnabled, false, _pressed == "stop");
            KxPaint.Key(g, R("fwd"), "1s ▶", KxKeyKind.Plastic, _wave.HasAudio, false, _pressed == "fwd");
            KxPaint.Key(g, R("audition"), "试听", KxKeyKind.Plastic, _auditionEnabled, false, _pressed == "audition");
            KxPaint.Knob(g, R("knobScrub"), "SCRUB", _knobScrubValue, _wave.HasAudio);

            // ---- 导出行 ----
            for (int i = 0; i < AudioFormats.All.Length; i++)
            {
                bool active = _cmbFormat.SelectedIndex == i;
                KxPaint.Key(g, R("fmt" + i), AudioFormats.All[i].Id.ToUpperInvariant(),
                    KxKeyKind.Segment, _fmtKeysEnabled, active, _pressed == "fmt" + i);
            }
            KxPaint.Key(g, R("openDir"), "打开文件夹", KxKeyKind.Plastic, true, false, _pressed == "openDir");
            KxPaint.Key(g, R("export"), "⤓ 导出选区", KxKeyKind.Red, _exportEnabled, false, _pressed == "export");

            // ---- MONITOR ----
            KxPaint.Vu(g, _rcVuL, "L", _vuLShown);
            KxPaint.Vu(g, _rcVuR, "R", _vuRShown);
            KxPaint.Knob(g, R("knobMonitor"), "MONITOR LEVEL", _knobMonitorValue, true);
            KxPaint.Lamp(g, R("lampPhones"), _lampPhonesOn, Kx9.Lamp, "PHONES");
            float s = _layoutScale;
            KxPaint.Lamp(g, new Rectangle(_rcMonitor.X + Px(104, s), _rcMonitor.Y + Px(536, s), Px(64, s), Px(40, s)),
                _lampPowerOn, Kx9.Lamp, "POWER");
            KxPaint.Lamp(g, new Rectangle(_rcMonitor.X + Px(192, s), _rcMonitor.Y + Px(536, s), Px(64, s), Px(40, s)),
                _lampSignalOn, Kx9.PlayRed, "SIGNAL");

            // 悬停高亮：一眼看出当前可交互的元素
            if (_hover != null && !_helpMode)
            {
                Rectangle hr = R(_hover);
                if (hr == Rectangle.Empty) { hr = RF(_hover); }
                if (hr != Rectangle.Empty)
                {
                    using (Pen hp = new Pen(Color.FromArgb(190, Kx9.Amber), 2f))
                    {
                        Kx9.DrawRound(g, new Rectangle(hr.X + 1, hr.Y + 1, hr.Width - 3, hr.Height - 3), 4, hp);
                    }
                }
            }
        }

        private void EnsureLayers()
        {
            if (_caseLayer != null && _contentLayer != null && _staticSize == ClientSize) { return; }
            if (_caseLayer != null) { _caseLayer.Dispose(); _caseLayer = null; }
            if (_contentLayer != null) { _contentLayer.Dispose(); _contentLayer = null; }

            _caseLayer = new Bitmap(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height));
            using (Graphics g = Graphics.FromImage(_caseLayer))
            {
                KxPaint.Case(g, ClientSize);
            }

            _contentLayer = new Bitmap(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height));
            using (Graphics g = Graphics.FromImage(_contentLayer))
            {
                float s = _layoutScale;
                System.Diagnostics.Stopwatch step = _profiling ? System.Diagnostics.Stopwatch.StartNew() : null;
                KxPaint.Panel(g, _rcSource, "01 SOURCE · 来源", "INPUT");
                ProfStep("panel source", step);
                KxPaint.Panel(g, _rcShaping, "02 SHAPING · 处理", "SIGNAL");
                ProfStep("panel shaping", step);
                KxPaint.Panel(g, _rcPatch, "03 PATCH · 状态", "LINE OUT");
                ProfStep("panel patch", step);
                KxPaint.Panel(g, _rcWavePanel, "", "");
                ProfStep("panel wave", step);
                KxPaint.Panel(g, _rcTransport, "", "");
                ProfStep("panel transport", step);
                KxPaint.Panel(g, _rcExport, "EXPORT · 导出", "MASTER");
                ProfStep("panel export", step);
                KxPaint.Panel(g, _rcMonitor, "04 MONITOR · 监听", "OUT");
                ProfStep("panel monitor", step);

                KxPaint.Display(g, _rcSrcDisplay);
                KxPaint.Display(g, _rcLogDisplay);
                KxPaint.DisplayCaption(g, _rcLogDisplay, "LINE OUT", "LOG");
                KxPaint.Display(g, _rcTimeDisplay);
                KxPaint.DisplayCaption(g, _rcTimeDisplay, "ELAPSED / TOTAL", "");
                ProfStep("displays", step);

                KxPaint.Plate(g, _rcPatchPlate,
                    new string[] { "KX-9 FIELD RECORDER", "INPUT +18 DBU · OUTPUT +4 DBU · SER. 07-114" });
                KxPaint.Plate(g, _rcMonitorPlate,
                    new string[] { "KX-9 FIELD RADIO CO.", "TYPE R-9 · SER. 07-114 · 24 V DC" });
                ProfStep("plates", step);
                KxPaint.Grille(g, _rcGrille);
                ProfStep("grille", step);

                // 静态说明文字
                Caption(g, "音质", _rcSource.X + Px(10, s), _rcSource.Y + Px(176, s));
                Caption(g, "支持 mp3 / m4a / wav / flac / opus / mp4 等",
                    _rcSource.X + Px(10, s), _rcSource.Y + Px(250, s), Px(300, s));
                Caption(g, "淡入", _rcShaping.X + Px(12, s), _rcShaping.Y + Px(28, s));
                Caption(g, "秒", _rcShaping.X + Px(112, s), _rcShaping.Y + Px(28, s));
                Caption(g, "淡出", _rcShaping.X + Px(136, s), _rcShaping.Y + Px(28, s));
                Caption(g, "秒", _rcShaping.X + Px(236, s), _rcShaping.Y + Px(28, s));
                Caption(g, "增益", _rcShaping.X + Px(12, s), _rcShaping.Y + Px(58, s));
                Caption(g, "dB", _rcShaping.X + Px(112, s), _rcShaping.Y + Px(58, s));
                Caption(g, "顺序：低切→增益→响度→淡入→淡出",
                    _rcShaping.X + Px(12, s), _rcShaping.Y + Px(116, s), Px(230, s));

                // 波形区顶部：同步说明 + 选区数值标签
                RightCaption(g, "48 KHZ · 24-BIT · SYNC", _rcWavePanel.Right - Px(22, s), _rcWavePanel.Y + Px(16, s));
                Caption(g, "起始", _rcWavePanel.X + Px(12, s), _rcWavePanel.Bottom - Px(58, s));
                Caption(g, "结束", _rcWavePanel.X + Px(126, s), _rcWavePanel.Bottom - Px(58, s));

                // 监视器
                CenterCaption(g, "SPEAKER 8Ω · 5W", new Rectangle(_rcMonitor.X + Px(10, s),
                    _rcMonitor.Y + Px(128, s), _rcMonitor.Width - Px(20, s), Px(20, s)));
            }
            _staticSize = ClientSize;
        }
        private static void Caption(Graphics g, string text, int x, int y)
        {
            TextRenderer.DrawText(g, text, Kx9.Ui8, new Point(x, y), Kx9.PanelText, TextFormatFlags.NoPrefix);
        }

        private static void Caption(Graphics g, string text, int x, int y, int w)
        {
            TextRenderer.DrawText(g, text, Kx9.Ui8, new Rectangle(x, y, w, 20), Kx9.PanelText,
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        private static void RightCaption(Graphics g, string text, int right, int y)
        {
            Size sz = TextRenderer.MeasureText(g, text, Kx9.Stencil8);
            TextRenderer.DrawText(g, text, Kx9.Stencil8, new Point(right - sz.Width, y),
                Kx9.PanelText, TextFormatFlags.NoPrefix);
        }

        private static void CenterCaption(Graphics g, string text, Rectangle r)
        {
            Kx9.CenterText(g, text, Kx9.Stencil8, Kx9.PanelText, r);
        }

        private void DrawSourceDisplay(Graphics g)
        {
            Rectangle d = _rcSrcDisplay;
            TextRenderer.DrawText(g, _srcTitle, Kx9.Ui9Bold,
                new Rectangle(d.X + 8, d.Y + 14, d.Width - 16, 20), Kx9.DisplayText,
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, _srcMeta, Kx9.Ui8,
                new Rectangle(d.X + 8, d.Y + 36, d.Width - 16, 16), Kx9.DisplayMuted,
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, _downStatus, Kx9.Ui8,
                new Rectangle(d.X + 8, d.Y + 54, d.Width - 42, 18), Kx9.Amber,
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            Size rs = TextRenderer.MeasureText(g, _srcRight, Kx9.Stencil8);
            TextRenderer.DrawText(g, _srcRight, Kx9.Stencil8,
                new Point(d.Right - rs.Width - 8, d.Y + 4), Kx9.DisplayMuted, TextFormatFlags.NoPrefix);
            KxLampPaint(g, new Rectangle(d.Right - 26, d.Bottom - 20, 9, 9), _srcLamp, Kx9.Lamp);
        }

        private static void KxLampPaint(Graphics g, Rectangle r, bool on, Color color)
        {
            if (on)
            {
                using (SolidBrush glow = new SolidBrush(Color.FromArgb(70, color)))
                {
                    g.FillEllipse(glow, r.X - 2, r.Y - 2, r.Width + 4, r.Height + 4);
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
        }

        private void DrawTimeText(Graphics g)
        {
            Rectangle td = _rcTimeDisplay;
            string pos = _timeText, tot = "";
            int k = _timeText.IndexOf(" / ", StringComparison.Ordinal);
            if (k >= 0)
            {
                pos = _timeText.Substring(0, k);
                tot = _timeText.Substring(k + 3);
            }
            TextRenderer.DrawText(g, pos, Kx9.Mono12,
                new Rectangle(td.X + 8, td.Y + 15, td.Width - 16, 24), Kx9.Amber,
                TextFormatFlags.NoPrefix | TextFormatFlags.Left);
            if (tot.Length > 0)
            {
                TextRenderer.DrawText(g, "TOTAL " + tot, Kx9.Stencil8,
                    new Rectangle(td.X + 8, td.Y + 35, td.Width - 16, 12), Kx9.DisplayMuted,
                    TextFormatFlags.NoPrefix | TextFormatFlags.Right);
            }
        }

        private void DrawProgress(Graphics g)
        {
            float s = _layoutScale;
            Rectangle r = new Rectangle(_rcSource.X + Px(10, s), _rcSource.Y + Px(230, s),
                                        _rcSource.Width - Px(20, s), Px(16, s));
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(38, 44, 32))) { g.FillRectangle(tb, r); }
            if (_progressMarquee)
            {
                int w = Math.Max(40, r.Width / 4);
                int off = (int)(Environment.TickCount % 1200) * (r.Width + w) / 1200 - w;
                Rectangle m = Rectangle.Intersect(new Rectangle(r.X + off, r.Y, w, r.Height), r);
                using (SolidBrush b = new SolidBrush(Kx9.Amber)) { g.FillRectangle(b, m); }
            }
            else if (_progress > 0)
            {
                int w = (int)Math.Round(r.Width * (_progress / 100.0));
                using (SolidBrush b = new SolidBrush(Kx9.Amber)) { g.FillRectangle(b, r.X, r.Y, w, r.Height); }
            }
            using (Pen p = new Pen(Color.FromArgb(96, 102, 78))) { g.DrawRectangle(p, r); }
        }

        private void DrawTrimCaption(Graphics g)
        {
            float s = _layoutScale;
            Rectangle od = R("openDir");
            int x = od.Right + Px(6, s);
            int w = _rcExport.Right - Px(12, s) - x;
            TextRenderer.DrawText(g, _selLenText, Kx9.Ui8, new Rectangle(x, _rcExport.Y + Px(60, s), Math.Max(40, w), 20),
                Color.FromArgb(112, 108, 82), TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            Rectangle ex = R("export");
            TextRenderer.DrawText(g, _exportStatus, Kx9.Ui8,
                new Rectangle(_rcExport.X + Px(12, s), _rcExport.Y + Px(94, s),
                              Math.Max(80, ex.Left - Px(12, s) - Px(10, s) - _rcExport.X), 20),
                Color.FromArgb(112, 108, 82), TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        // ================= 鼠标路由 =================
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        private const int WM_NCLBUTTONDOWN = 0x00A1;

        private string HitId(Point p)
        {
            foreach (KeyValuePair<string, Rectangle> kv in _hitFixed)
            {
                if (kv.Value.Contains(p)) { return kv.Key; }
            }
            Point v = new Point(p.X - _canvas.AutoScrollPosition.X, p.Y - _canvas.AutoScrollPosition.Y);
            foreach (KeyValuePair<string, Rectangle> kv in _hit)
            {
                if (kv.Value.Contains(v)) { return kv.Key; }
            }
            return null;
        }

        private int NonClientHit(Point p)
        {
            // 只允许从顶部标题区拖动窗口；边框不再缩放（尺寸固定，仅最大化/还原）
            if (p.Y >= 0 && p.Y < _headerH) { return 2; }
            return 1;
        }

        private void BeginSystemDrag(int hit, Point client)
        {
            Point sp = PointToScreen(client);
            IntPtr lp = (IntPtr)((sp.Y << 16) | (sp.X & 0xFFFF));
            ReleaseCapture();
            SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)hit, lp);
        }

        internal void CanvasMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) { return; }
            if (_helpMode)
            {
                _helpMode = false;
                _canvas.Invalidate();
                return;
            }
            string id = HitId(e.Location);
            if (id != null)
            {
                _pressed = id;
                if (id == "knobScrub" || id == "knobMonitor" || id == "knobTrim")
                {
                    _dragging = id;
                    _dragStart = e.Location;
                    _dragValue0 = id == "knobScrub" ? _knobScrubValue
                                : id == "knobMonitor" ? _knobMonitorValue : _knobTrimValue;
                }
                _canvas.Invalidate();
                return;
            }
            int hit = NonClientHit(e.Location);
            if (hit != 1) { BeginSystemDrag(hit, e.Location); }
        }

        internal void CanvasMouseMove(MouseEventArgs e)
        {
            if (_dragging != null)
            {
                double v = _dragValue0 + (_dragStart.Y - e.Y) / 120.0;
                if (v < 0) { v = 0; }
                if (v > 1) { v = 1; }
                if (_dragging == "knobScrub") { _knobScrubValue = v; }
                else if (_dragging == "knobMonitor")
                {
                    _knobMonitorValue = v;
                    _muted = false;
                    _player.SetVolume(v);
                }
                else
                {
                    _knobTrimValue = v;
                    _numGain.Value = ClampNumeric(v * 48.0 - 24.0, _numGain.Minimum, _numGain.Maximum);
                }
                _canvas.Invalidate();
                return;
            }
            string id = HitId(e.Location);
            if (id != _hover) { _hover = id; _canvas.Invalidate(); }
            Cursor want = id != null ? Cursors.Hand
                        : NonClientHit(e.Location) == 2 ? Cursors.SizeAll
                        : Cursors.Default;
            if (_canvas.Cursor != want) { _canvas.Cursor = want; }
        }

        internal void CanvasMouseUp(MouseEventArgs e)
        {
            if (_dragging != null)
            {
                if (_dragging == "knobScrub" && _wave.Duration > 0)
                {
                    SeekTo(_knobScrubValue * _wave.Duration);
                }
                _dragging = null;
            }
            else if (_pressed != null && HitId(e.Location) == _pressed)
            {
                InvokeKey(_pressed);
            }
            _pressed = null;
            _canvas.Invalidate();
        }

        internal void CanvasMouseLeave()
        {
            _hover = null;
            if (_pressed != null || _dragging != null)
            {
                _pressed = null;
                _dragging = null;
            }
            _canvas.Invalidate();
        }

        internal void CanvasDoubleClick()
        {
            Point p = _canvas.PointToClient(MousePosition);
            if (p.Y >= 0 && p.Y < _headerH && HitId(p) == null) { OnToggleMaximize(); }
        }

        private void InvokeKey(string id)
        {
            if (id == "winMin") { WindowState = FormWindowState.Minimized; return; }
            if (id == "winMax") { OnToggleMaximize(); return; }
            if (id == "winClose") { Close(); return; }
            if (id == "help") { _helpMode = !_helpMode; _canvas.Invalidate(); return; }
            if (id == "tabWave") { SetWaveTab(false); return; }
            if (id == "tabChart") { SetWaveTab(true); return; }
            if (id.StartsWith("fmt", StringComparison.Ordinal))
            {
                int idx;
                if (int.TryParse(id.Substring(3), out idx) && idx >= 0 && idx < AudioFormats.All.Length)
                {
                    _cmbFormat.SelectedIndex = idx;
                }
                return;
            }
            if (id == "lowcut") { _chkLowCut.Checked = !_chkLowCut.Checked; return; }
            if (id == "loudnorm") { _chkLoudnorm.Checked = !_chkLoudnorm.Checked; return; }
            if (id == "lampPhones")
            {
                _muted = !_muted;
                _player.SetVolume(_muted ? 0 : _knobMonitorValue);
                UpdateVu();
                return;
            }
            if (id == "paste") { OnPaste(null, EventArgs.Empty); return; }
            if (id == "browse") { OnBrowse(null, EventArgs.Empty); return; }
            if (id == "download") { if (_downloadEnabled) { OnDownload(null, EventArgs.Empty); } return; }
            if (id == "video") { if (_videoEnabled) { OnDownloadVideo(null, EventArgs.Empty); } return; }
            if (id == "cancel") { if (_cancelEnabled) { OnCancel(null, EventArgs.Empty); } return; }
            if (id == "play") { if (_playEnabled) { OnPlayPause(null, EventArgs.Empty); } return; }
            if (id == "stop") { if (_stopEnabled) { OnStop(null, EventArgs.Empty); } return; }
            if (id == "audition") { if (_auditionEnabled) { OnAudition(null, EventArgs.Empty); } return; }
            if (id == "rew") { SeekTo(_wave.Position - 1.0); return; }
            if (id == "fwd") { SeekTo(_wave.Position + 1.0); return; }
            if (id == "markStart") { OnMarkStart(null, EventArgs.Empty); return; }
            if (id == "markEnd") { OnMarkEnd(null, EventArgs.Empty); return; }
            if (id == "zoomOut") { OnZoomOut(null, EventArgs.Empty); return; }
            if (id == "zoomIn") { OnZoomIn(null, EventArgs.Empty); return; }
            if (id == "fitAll") { OnFitAll(null, EventArgs.Empty); return; }
            if (id == "selectAll") { OnSelectAll(null, EventArgs.Empty); return; }
            if (id == "focusSel") { OnFitSelection(null, EventArgs.Empty); return; }
            if (id == "goStart") { OnGoStart(null, EventArgs.Empty); return; }
            if (id == "openDir") { OnOpenFolder(null, EventArgs.Empty); return; }
            if (id == "export") { if (_exportEnabled) { OnExport(null, EventArgs.Empty); } return; }
        }

        private void SetWaveTab(bool chart)
        {
            _tabChart = chart;
            if (_wave != null) { _wave.ChartMode = chart; _wave.Invalidate(); }
            if (_canvas != null) { _canvas.Invalidate(); }
        }

        // ================= 状态同步 =================
        private void SyncFormatKeys()
        {
            if (_canvas != null) { _canvas.Invalidate(); }
        }

        private void UpdateSourceDisplay()
        {
            if (_canvas == null) { return; }
            string raw = _txtUrl == null ? "" : (_txtUrl.Text ?? "").Trim();
            if (_session != null && !string.IsNullOrEmpty(_session.Title)) { _srcTitle = _session.Title; }
            else if (raw.Length > 0)
            {
                _srcTitle = raw;
                try
                {
                    string fn = System.IO.Path.GetFileName(raw);
                    if (!string.IsNullOrEmpty(fn)) { _srcTitle = fn; }
                }
                catch (Exception) { }
            }
            else { _srcTitle = "NO SOURCE"; }
            _srcMeta = _session != null
                ? Fmt.Clock(_session.Duration) + "  " + (_session.FormatNote == null ? "" : _session.FormatNote)
                : "粘贴网址或选择/拖入文件";
            _srcRight = _session != null ? "48 KHZ · 24-BIT" : "STANDBY";
            _srcLamp = _session != null;
            _canvas.Invalidate();
        }

        private void UpdateVu()
        {
            if (_canvas == null) { return; }
            double level = 0;
            float[] pk = _wave.Peaks;
            if (pk != null && pk.Length > 0 && _wave.Duration > 0)
            {
                int i = (int)Math.Round(_wave.Position / _wave.Duration * (pk.Length - 1));
                if (i < 0) { i = 0; }
                if (i >= pk.Length) { i = pk.Length - 1; }
                level = pk[i];
                if (level < 0) { level = 0; }
                if (level > 1) { level = 1; }
                level = Math.Sqrt(level);
            }
            _vuLShown = AdvanceVu(_vuLShown, level);
            _vuRShown = AdvanceVu(_vuRShown, level * 0.85);
            _lampPhonesOn = _player.IsOpen && !_muted;
            _lampPowerOn = _toolsReady || _session != null;
            _lampSignalOn = _player.IsPlaying || _busy;
            if (_wave.Duration > 0) { _knobScrubValue = _wave.Position / _wave.Duration; }
            _canvas.Invalidate();
        }

        private static double AdvanceVu(double shown, double target)
        {
            double v = target > shown ? shown + (target - shown) * 0.55 : shown + (target - shown) * 0.16;
            if (v < 0) { v = 0; }
            if (v > 1) { v = 1; }
            return v;
        }

        private void SetDownStatus(string s) { _downStatus = s ?? ""; if (_canvas != null) { _canvas.Invalidate(); } }
        private void SetExportStatus(string s) { _exportStatus = s ?? ""; if (_canvas != null) { _canvas.Invalidate(); } }
        private void SetTimeText(string s) { _timeText = s ?? ""; if (_canvas != null) { _canvas.Invalidate(); } }
        private void SetSelLenText(string s) { _selLenText = s ?? ""; if (_canvas != null) { _canvas.Invalidate(); } }

        private void SetProgress(int pct)
        {
            _progressMarquee = pct < 0;
            if (pct >= 0) { _progress = pct > 100 ? 100 : pct; }
            if (_canvas != null) { _canvas.Invalidate(); }
        }

        private void SetProgressMarquee(bool marquee)
        {
            _progressMarquee = marquee;
            if (_canvas != null) { _canvas.Invalidate(); }
        }

        private void SetProgressValue(int v)
        {
            _progress = v < 0 ? 0 : (v > 100 ? 100 : v);
            if (_canvas != null) { _canvas.Invalidate(); }
        }

        private void OnToggleMaximize()
        {
            if (WindowState == FormWindowState.Maximized)
            {
                WindowState = FormWindowState.Normal;
            }
            else
            {
                MaximizedBounds = Screen.FromControl(this).WorkingArea;
                WindowState = FormWindowState.Maximized;
            }
        }

        internal void ProbeToggleMaximize() { OnToggleMaximize(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_settleTimer != null) { _settleTimer.Dispose(); _settleTimer = null; }
                if (_caseLayer != null) { _caseLayer.Dispose(); _caseLayer = null; }
                if (_contentLayer != null) { _contentLayer.Dispose(); _contentLayer = null; }
            }
            base.Dispose(disposing);
        }
    }
}
