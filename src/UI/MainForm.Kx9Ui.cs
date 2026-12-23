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
        private double _vuPreviewLevel;
        private long _vuPreviewUntil;
        private long _vuLastTick;
        private readonly System.Windows.Forms.Timer _vuTimer = new System.Windows.Forms.Timer();
        private const double VuWindowSec = 0.06;      // 取样窗口：约 ±30ms 包络峰值
        private const double VuAttackTau = 0.045;     // 表针上升时间常数
        private const double VuReleaseTau = 0.27;     // 表针回落时间常数
        private const double VuPreviewHoldSec = 0.16; // 定位 / 拖动时预览保持时间
        private Rectangle _rcResponse, _rcResponseChart;
        private float[] _specShown, _specAvg, _specRaw;   // 平滑频谱 / 整段平均 / 取样缓冲
        private string _specFor;                          // 频谱对应的试听 WAV
        private int _specMode;                            // 0 = 平均，1 = 实时，2 = 定位保持
        private long _specAvgToken;                       // 后台平均分析序号：换会话后丢弃过期结果
        private bool _lampPhonesOn, _lampPowerOn, _lampSignalOn;
        private bool _muted;
        private bool _videoVisible;
        private bool _videoEnabled;
        private string _playLabel = "▶ 播放";
        private string _downloadLabel = "① 下载音频";
        private bool _downloadEnabled, _cancelEnabled, _playEnabled, _stopEnabled, _auditionEnabled;
        private bool _markStartEnabled, _markEndEnabled, _selectAllEnabled, _exportEnabled, _fmtKeysEnabled;
        private bool _tabChart;
        private bool _fxPreview;   // 效果预览：波形叠加处理后包络，试听套用滤镜链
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
        private int _exportProgress = -1;   // 导出进度：-1 = 隐藏，0..100 = 完成百分比

        // ---- 静态层缓存与布局矩形 ----
        private Bitmap _caseLayer, _contentLayer;
        private Size _staticSize;
        private KxRocker _rockerFadeIn, _rockerFadeOut, _rockerGain, _rockerStart, _rockerEnd;
        private readonly Dictionary<string, Rectangle> _hitFixed = new Dictionary<string, Rectangle>();
        private Rectangle _rcSource, _rcShaping, _rcPatch, _rcMonitor;
        private Rectangle _rcWavePanel, _rcTransport, _rcExport;
        private Rectangle _rcSrcDisplay, _rcLogDisplay, _rcTimeDisplay, _rcLogScroll;
        private bool _logDragging;
        private Rectangle _rcPatchPlate, _rcMonitorPlate, _rcGrille, _rcVuL, _rcVuR;
        private int _headerH = 56, _footerH = 36;
        private Size _lastLayoutSize;
        private bool _inSizeMove;   // 正在拖动窗口或系统正在调整尺寸：期间拉伸缓存，松手后再排版
        private bool _staleLayers;  // 尺寸已变但图层尚未重新烘焙（延迟到窗口稳定后）
        private System.Windows.Forms.Timer _settleTimer;
        private string _hover;
        private bool _helpMode;

        private const int ColLeftW = 320;
        private const int ColRightW = 292;
        private const int SrcH = 280;
        private const int ShapingH = 186;
        private const int BottomBoxH = 226;
        private const int TransportH = 88;

        // ================= 构建 =================
        private void BuildUi()
        {
            SuspendLayout();
            Text = "视频音频提取器 v" + Program.AppVersion + "  —  下载整段音频 → 拖动选区试听 → 裁剪保存";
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

            _txtLog = new KxLogBox();
            ((KxLogBox)_txtLog).Scrolled = delegate { if (_canvas != null) { _canvas.Invalidate(); } };
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.ScrollBars = ScrollBars.None;   // 滚动条由画布自绘（暗色）
            _txtLog.WordWrap = false;
            _txtLog.Tag = "log";

            _cmbQuality = new ComboBox();
            _cmbQuality.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbQuality.Items.AddRange(new object[]
            {
                "最好音质（自动）", "标准（≤128 kbps）", "省流量（≤64 kbps）"
            });
            _cmbQuality.SelectedIndex = 0;
            _cmbQuality.Visible = false;   // 由画布上的自绘选择器显示，ComboBox 仅作状态载体
            _cmbQuality.TabStop = false;

            _cmbFormat = new ComboBox();
            _cmbFormat.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbFormat.Items.AddRange(AudioFormats.DisplayNames());
            _cmbFormat.SelectedIndex = 0;
            _cmbFormat.Visible = false;    // 格式由导出行五个分段键直接选择
            _cmbFormat.TabStop = false;

            _cmbBitrate = new ComboBox();
            _cmbBitrate.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbBitrate.Visible = false;   // 由画布上的自绘选择器显示
            _cmbBitrate.TabStop = false;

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

            // 数值框右侧的自绘摇杆（挂在 NumericUpDown 内、盖住系统白色箭头）
            _rockerFadeIn = new KxRocker(_numFadeIn);
            _rockerFadeOut = new KxRocker(_numFadeOut);
            _rockerGain = new KxRocker(_numGain);
            _rockerStart = new KxRocker(_numStart);
            _rockerEnd = new KxRocker(_numEnd);
            _numFadeIn.Controls.Add(_rockerFadeIn);
            _numFadeOut.Controls.Add(_rockerFadeOut);
            _numGain.Controls.Add(_rockerGain);
            _numStart.Controls.Add(_rockerStart);
            _numEnd.Controls.Add(_rockerEnd);
            AttachRocker(_numFadeIn, _rockerFadeIn);
            AttachRocker(_numFadeOut, _rockerFadeOut);
            AttachRocker(_numGain, _rockerGain);
            AttachRocker(_numStart, _rockerStart);
            AttachRocker(_numEnd, _rockerEnd);

            _wave = new WaveformView();
            _wave.SelectionChanged += OnWaveSelection;
            _wave.SeekRequested += OnWaveSeek;
            _wave.ViewChanged += OnWaveViewChanged;
            _wave.PositionPreview += delegate(object s, EventArgs e) { UpdateTimeLabel(); VuPreviewAtPosition(); };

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

            // 尺寸变化（DPI/系统调整）稳定后再重新烘焙图层：先拉伸旧图层，避免卡顿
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
                                     Px(BottomBoxH, s) - Px(TransportH, s) - Px(10, s));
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
            Hit("selQuality", _rcSource.X + Px(52, s), _rcSource.Y + Px(174, s), Px(148, s), Px(25, s));
            Place(_txtOut, _rcSource.X + Px(10, s), _rcSource.Y + Px(202, s), _rcSource.Width - Px(94, s), Px(23, s));
            Hit("browse", _rcSource.X + Px(242, s), _rcSource.Y + Px(201, s), Px(68, s), Px(25, s));

            // ---------- 02 SHAPING ----------
            Place(_numFadeIn, _rcShaping.X + Px(46, s), _rcShaping.Y + Px(26, s), Px(64, s), Px(23, s));
            Place(_numFadeOut, _rcShaping.X + Px(170, s), _rcShaping.Y + Px(26, s), Px(64, s), Px(23, s));
            Place(_numGain, _rcShaping.X + Px(46, s), _rcShaping.Y + Px(56, s), Px(64, s), Px(23, s));
            PlaceRocker(_rockerFadeIn, _numFadeIn, s);
            PlaceRocker(_rockerFadeOut, _numFadeOut, s);
            PlaceRocker(_rockerGain, _numGain, s);
            Hit("lowcut", _rcShaping.X + Px(12, s), _rcShaping.Y + Px(86, s), Px(104, s), Px(22, s));
            Hit("loudnorm", _rcShaping.X + Px(128, s), _rcShaping.Y + Px(86, s), Px(110, s), Px(22, s));
            Hit("knobTrim", _rcShaping.X + Px(250, s), _rcShaping.Y + Px(72, s), Px(58, s), Px(76, s));
            Hit("fxPreview", _rcShaping.X + Px(12, s), _rcShaping.Y + Px(140, s), Px(96, s), Px(24, s));

            // ---------- 03 PATCH ----------
            int plateY = _rcPatch.Bottom - Px(44, s);
            _rcPatchPlate = new Rectangle(_rcPatch.X + Px(10, s), plateY, _rcPatch.Width - Px(20, s), Px(34, s));
            int logH = Math.Max(Px(50, s), plateY - Px(6, s) - _rcPatch.Y - Px(28, s));
            _rcLogDisplay = new Rectangle(_rcPatch.X + Px(10, s), _rcPatch.Y + Px(28, s),
                                          _rcPatch.Width - Px(20, s), logH);
            Rectangle logText = new Rectangle(_rcLogDisplay.X + Px(8, s), _rcLogDisplay.Y + Px(22, s),
                Math.Max(Px(40, s), _rcLogDisplay.Width - Px(16, s) - Px(10, s) - Px(4, s)),
                Math.Max(Px(20, s), logH - Px(30, s)));
            Place(_txtLog, logText.X, logText.Y, logText.Width, logText.Height);
            _rcLogScroll = new Rectangle(_rcLogDisplay.Right - Px(8, s) - Px(10, s), logText.Y,
                                         Px(10, s), logText.Height);
            Hit("logScroll", _rcLogScroll.X, _rcLogScroll.Y, _rcLogScroll.Width, _rcLogScroll.Height);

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
            PlaceRocker(_rockerStart, _numStart, s);
            PlaceRocker(_rockerEnd, _numEnd, s);
            Hit("selectAll", _rcWavePanel.X + Px(244, s), rowA, Px(64, s), Px(28, s));
            Hit("focusSel", _rcWavePanel.X + Px(312, s), rowA, Px(78, s), Px(28, s));
            Hit("goStart", _rcWavePanel.X + Px(394, s), rowA, Px(82, s), Px(28, s));

            Hit("markStart", _rcWavePanel.X + Px(12, s), rowB, Px(92, s), Px(28, s));
            Hit("markEnd", _rcWavePanel.X + Px(108, s), rowB, Px(92, s), Px(28, s));
            Hit("zoomOut", _rcWavePanel.X + Px(204, s), rowB, Px(60, s), Px(28, s));
            Hit("zoomIn", _rcWavePanel.X + Px(268, s), rowB, Px(60, s), Px(28, s));
            Hit("fitAll", _rcWavePanel.X + Px(332, s), rowB, Px(60, s), Px(28, s));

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
            Hit("selBitrate", _rcExport.X + Px(288, s), _rcExport.Y + Px(26, s), Px(150, s), Px(25, s));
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

            // 喇叭罩与铭牌之间的留白：放 RESPONSE 频谱铭牌（空间不足时不画）
            _rcResponse = Rectangle.Empty;
            _rcResponseChart = Rectangle.Empty;
            int gapY = _rcMonitor.Y + Px(584, s);
            int gapBottom = _rcMonitorPlate.Y - Px(12, s);
            int gapH = gapBottom - gapY;
            if (gapH >= 64)
            {
                int pw = Math.Min(_rcMonitor.Width - Px(56, s), Px(216, s));
                int ph = Math.Min(gapH, Px(92, s));
                _rcResponse = new Rectangle(_rcMonitor.X + (_rcMonitor.Width - pw) / 2,
                                            gapY + (gapH - ph) / 2, pw, ph);
                _rcResponseChart = KxPaint.ResponseChartRect(_rcResponse);
            }

            // ---------- 窗口键（固定在视口右上角） ----------
            int kw = Px(30, s), kh = Px(22, s);
            int kx = ClientSize.Width - Px(24, s) - kw;
            _hitFixed.Clear();
            _hitFixed["winClose"] = new Rectangle(kx, Px(12, s), kw, kh);
            _hitFixed["winMin"] = new Rectangle(kx - Px(6, s) - kw, Px(12, s), kw, kh);
            _hitFixed["help"] = new Rectangle(kx - Px(12, s) - kw * 2, Px(12, s), kw, kh);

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

        /// <summary>把摇杆盖到 NumericUpDown 的箭头子控件上（位置取自实际子控件边界）。</summary>
        private void PlaceRocker(KxRocker rocker, NumericUpDown num, float s)
        {
            SyncRocker(num, rocker, s);
        }

        /// <summary>NumericUpDown 在创建句柄/改边框/改尺寸时会重置原生箭头；随时把它藏起并对齐摇杆。</summary>
        private void AttachRocker(NumericUpDown num, KxRocker rocker)
        {
            EventHandler sync = delegate { SyncRocker(num, rocker, _layoutScale); };
            num.HandleCreated += sync;
            num.Layout += delegate(object s, LayoutEventArgs e) { SyncRocker(num, rocker, _layoutScale); };
            num.SizeChanged += sync;
            num.EnabledChanged += sync;
            num.VisibleChanged += sync;
            SyncRocker(num, rocker, _layoutScale);
        }

        private void SyncRocker(NumericUpDown num, KxRocker rocker, float s)
        {
            if (num == null || rocker == null) { return; }
            Rectangle sb = Rectangle.Empty;
            foreach (Control c in num.Controls)
            {
                if (c is TextBox || c is KxRocker) { continue; }
                if (c.Width > 0 && c.Height > 0)
                {
                    // 隐藏系统上下箭头：摇杆是唯一绘制者，避免原生白边与字体重叠
                    c.Visible = false;
                    sb = c.Bounds;
                    break;
                }
            }
            if (sb.Width < 4 || sb.Height < 4)
            {
                int w = Px(16, s <= 0 ? 1f : s);
                sb = new Rectangle(Math.Max(0, num.ClientSize.Width - w), 0, w, Math.Max(1, num.ClientSize.Height));
            }
            // 子控件坐标相对 NumericUpDown 本身
            sb = new Rectangle(sb.X, sb.Y, Math.Min(sb.Width, num.Width - sb.X),
                               Math.Max(1, Math.Min(sb.Height, num.Height - sb.Y)));
            if (rocker.Bounds != sb) { rocker.Bounds = sb; }
            if (rocker.Enabled != num.Enabled) { rocker.Enabled = num.Enabled; }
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
        internal void PaintMachine(Graphics g, Rectangle clip)
        {
            if (_canvas == null || _hit.Count == 0) { return; }
            System.Diagnostics.Stopwatch prof = _profiling ? System.Diagnostics.Stopwatch.StartNew() : null;
            long bakeMs = -1;
            bool stretch = (_inSizeMove || _staleLayers) && _caseLayer != null && _staticSize != ClientSize;
            Point scroll = _canvas.AutoScrollPosition;

            // 高频动画（VU 表针 / RESPONSE 频谱）只让 MONITOR 列局部失效：
            // 这时只需要重画这一列的可动部件，整窗的按键 / 文字 / 走纸都不碰。
            if (!stretch && !_helpMode && _caseLayer != null && _contentLayer != null &&
                _rcMonitor.Width > 0 && !clip.IsEmpty)
            {
                Rectangle contentClip = clip;
                contentClip.Offset(-scroll.X, -scroll.Y);
                if (_rcMonitor.Contains(contentClip))
                {
                    g.DrawImageUnscaled(_caseLayer, 0, 0);
                    GraphicsState fast = g.Save();
                    g.TranslateTransform(scroll.X, scroll.Y);
                    g.DrawImageUnscaled(_contentLayer, 0, 0);
                    PaintMonitor(g);
                    DrawHover(g);
                    g.Restore(fast);
                    if (prof != null)
                    {
                        prof.Stop();
                        Prof("Paint monitor-only total=" + prof.ElapsedMilliseconds + " ms");
                    }
                    return;
                }
            }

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
            using (SolidBrush dim = new SolidBrush(Color.FromArgb(175, 8, 11, 13)))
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
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(232, 27, 33, 36))) { g.FillRectangle(bg, box); }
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
            // ---- 输入控件嵌框（子控件覆盖内区，只露出一圈 LCD 切边） ----
            DrawInputWells(g);

            // ---- 显示窗文字 ----
            DrawSourceDisplay(g);
            DrawTimeText(g);
            DrawLogScroll(g);
            DrawProgress(g);
            DrawExportProgress(g);
            DrawTrimCaption(g);

            // ---- SOURCE ----
            KxPaint.Key(g, R("paste"), "粘贴", KxKeyKind.Load, _txtUrl.Enabled, false, _pressed == "paste");
            KxPaint.Key(g, R("download"), _downloadLabel, KxKeyKind.Plastic, _downloadEnabled, false, _pressed == "download");
            if (_videoVisible)
            {
                KxPaint.Key(g, R("video"), "下载视频", KxKeyKind.Plastic, _videoEnabled, false, _pressed == "video");
            }
            KxPaint.Key(g, R("cancel"), "取消", KxKeyKind.Plastic, _cancelEnabled, false, _pressed == "cancel");
            KxPaint.Key(g, R("browse"), "浏览…", KxKeyKind.Load, _txtOut.Enabled, false, _pressed == "browse");
            KxPaint.Selector(g, R("selQuality"), _cmbQuality.Text, "", _cmbQuality.Enabled);

            // ---- SHAPING ----
            KxPaint.Toggle(g, R("lowcut"), _chkLowCut.Checked, _chkLowCut.Enabled, "低切 80Hz");
            KxPaint.Toggle(g, R("loudnorm"), _chkLoudnorm.Checked, _chkLoudnorm.Enabled, "响度标准化");
            KxPaint.Knob(g, R("knobTrim"), "TRIM", _knobTrimValue, true);
            KxPaint.Key(g, R("fxPreview"), "效果预览", KxKeyKind.Segment, true, _fxPreview, _pressed == "fxPreview");

            // ---- 走纸区 ----
            KxPaint.Key(g, R("tabWave"), "WAVEFORM", KxKeyKind.Segment, true, !_tabChart, _pressed == "tabWave");
            KxPaint.Key(g, R("tabChart"), "CHART", KxKeyKind.Segment, true, _tabChart, _pressed == "tabChart");
            KxPaint.Key(g, R("markStart"), "起点=播放头", KxKeyKind.Plastic, _markStartEnabled, false, _pressed == "markStart");
            KxPaint.Key(g, R("markEnd"), "终点=播放头", KxKeyKind.Plastic, _markEndEnabled, false, _pressed == "markEnd");
            KxPaint.Key(g, R("zoomOut"), "缩小", KxKeyKind.Plastic, true, false, _pressed == "zoomOut");
            KxPaint.Key(g, R("zoomIn"), "放大", KxKeyKind.Plastic, true, false, _pressed == "zoomIn");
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
            KeyCaption(g, R("rew"), "REW");
            KeyCaption(g, R("play"), "PLAY");
            KeyCaption(g, R("stop"), "STOP");
            KeyCaption(g, R("fwd"), "FWD");
            KeyCaption(g, R("audition"), "AUDITION");

            // ---- 导出行 ----
            for (int i = 0; i < AudioFormats.All.Length; i++)
            {
                bool active = _cmbFormat.SelectedIndex == i;
                KxPaint.Key(g, R("fmt" + i), AudioFormats.All[i].Id.ToUpperInvariant(),
                    KxKeyKind.Segment, _fmtKeysEnabled, active, _pressed == "fmt" + i);
            }
            KxPaint.Selector(g, R("selBitrate"), _cmbBitrate.Text, "BITRATE", _cmbBitrate.Enabled);
            KxPaint.Key(g, R("openDir"), "打开文件夹", KxKeyKind.Plastic, true, false, _pressed == "openDir");
            KxPaint.Key(g, R("export"), "⤓ 导出选区", KxKeyKind.Execute, _exportEnabled, false, _pressed == "export");

            // ---- MONITOR ----
            PaintMonitor(g);

            DrawHover(g);
        }

        /// <summary>MONITOR 列的可动部件：双 VU、RESPONSE 频谱、监听旋钮、指示灯。</summary>
        private void PaintMonitor(Graphics g)
        {
            KxPaint.Vu(g, _rcVuL, "L", _vuLShown);
            KxPaint.Vu(g, _rcVuR, "R", _vuRShown);
            if (_rcResponseChart.Width > 0)
            {
                bool live;
                float[] disp = SpectrumDisplay(out live);
                string note = _specMode == 1 ? "LIVE" : (_specMode == 2 ? "HOLD" : "AVG");
                KxPaint.ResponseCurve(g, _rcResponse, _rcResponseChart, disp, disp == null ? null : note);
            }
            KxPaint.Knob(g, R("knobMonitor"), "MONITOR LEVEL", _knobMonitorValue, true, true);
            KxPaint.Lamp(g, R("lampPhones"), _lampPhonesOn, Kx9.Lamp, "PHONES");
            float s = _layoutScale;
            KxPaint.Lamp(g, new Rectangle(_rcMonitor.X + Px(104, s), _rcMonitor.Y + Px(536, s), Px(64, s), Px(40, s)),
                _lampPowerOn, Kx9.Lamp, "POWER");
            KxPaint.Lamp(g, new Rectangle(_rcMonitor.X + Px(192, s), _rcMonitor.Y + Px(536, s), Px(64, s), Px(40, s)),
                _lampSignalOn, Kx9.PlayRed, "SIGNAL");
        }

        /// <summary>悬停高亮：一眼看出当前可交互的元素。</summary>
        private void DrawHover(Graphics g)
        {
            if (_hover == null || _helpMode) { return; }
            Rectangle hr = R(_hover);
            if (hr == Rectangle.Empty) { hr = RF(_hover); }
            if (hr == Rectangle.Empty) { return; }
            using (Pen hp = new Pen(Color.FromArgb(190, Kx9.Amber), 2f))
            {
                Kx9.DrawRound(g, new Rectangle(hr.X + 1, hr.Y + 1, hr.Width - 3, hr.Height - 3), 4, hp);
            }
        }

        private void DrawInputWells(Graphics g)
        {
            if (_txtUrl != null && _txtUrl.Visible) { KxPaint.InputWell(g, _txtUrl.Bounds, _txtUrl.Enabled); }
            if (_txtOut != null && _txtOut.Visible) { KxPaint.InputWell(g, _txtOut.Bounds, _txtOut.Enabled); }
            if (_txtName != null && _txtName.Visible) { KxPaint.InputWell(g, _txtName.Bounds, _txtName.Enabled); }
            if (_numFadeIn != null && _numFadeIn.Visible) { KxPaint.InputWell(g, _numFadeIn.Bounds, _numFadeIn.Enabled); }
            if (_numFadeOut != null && _numFadeOut.Visible) { KxPaint.InputWell(g, _numFadeOut.Bounds, _numFadeOut.Enabled); }
            if (_numGain != null && _numGain.Visible) { KxPaint.InputWell(g, _numGain.Bounds, _numGain.Enabled); }
            if (_numStart != null && _numStart.Visible) { KxPaint.InputWell(g, _numStart.Bounds, _numStart.Enabled); }
            if (_numEnd != null && _numEnd.Visible) { KxPaint.InputWell(g, _numEnd.Bounds, _numEnd.Enabled); }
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
                KxPaint.Panel(g, _rcSource, "01 SOURCE", "来源", "INPUT");
                ProfStep("panel source", step);
                KxPaint.Panel(g, _rcShaping, "02 SHAPING", "处理", "SIGNAL");
                ProfStep("panel shaping", step);
                KxPaint.Panel(g, _rcPatch, "03 PATCH", "状态", "LINE OUT");
                ProfStep("panel patch", step);
                KxPaint.Panel(g, _rcWavePanel, "", "", "");
                ProfStep("panel wave", step);
                KxPaint.Panel(g, _rcTransport, "", "", "");
                ProfStep("panel transport", step);
                KxPaint.Panel(g, _rcExport, "EXPORT", "导出", "MASTER");
                ProfStep("panel export", step);
                KxPaint.Panel(g, _rcMonitor, "04 MONITOR", "监听", "OUT");
                ProfStep("panel monitor", step);

                KxPaint.Display(g, _rcSrcDisplay);
                KxPaint.Display(g, _rcLogDisplay);
                KxPaint.DisplayCaption(g, _rcLogDisplay, "LINE OUT", "LOG");
                KxPaint.Display(g, _rcTimeDisplay);
                KxPaint.DisplayCaption(g, _rcTimeDisplay, "ELAPSED / TOTAL", "");
                ProfStep("displays", step);

                KxPaint.Plate(g, _rcPatchPlate,
                    new string[] { "FIELD RECORDER", "INPUT +18 DBU · OUTPUT +4 DBU · SER. 07-114" });
                KxPaint.Plate(g, _rcMonitorPlate,
                    new string[] { "FIELD RADIO CO.", "TYPE R-9 · SER. 07-114 · 24 V DC" });
                ProfStep("plates", step);
                KxPaint.Grille(g, _rcGrille);
                ProfStep("grille", step);
                if (_rcResponse.Width > 0) { KxPaint.ResponsePlate(g, _rcResponse); }

                // 静态说明文字
                Caption(g, "音质", _rcSource.X + Px(10, s), _rcSource.Y + Px(176, s));
                Caption(g, "支持 mp3 / m4a / wav / flac / opus / mp4 等",
                    _rcSource.X + Px(18, s), _rcSource.Y + Px(248, s), Px(290, s));
                Caption(g, "淡入", _rcShaping.X + Px(12, s), _rcShaping.Y + Px(28, s));
                Caption(g, "秒", _rcShaping.X + Px(112, s), _rcShaping.Y + Px(28, s));
                Caption(g, "淡出", _rcShaping.X + Px(136, s), _rcShaping.Y + Px(28, s));
                Caption(g, "秒", _rcShaping.X + Px(236, s), _rcShaping.Y + Px(28, s));
                Caption(g, "增益", _rcShaping.X + Px(12, s), _rcShaping.Y + Px(58, s));
                Caption(g, "dB", _rcShaping.X + Px(112, s), _rcShaping.Y + Px(58, s));
                Caption(g, "顺序：低切→增益→响度→淡入→淡出",
                    _rcShaping.X + Px(12, s), _rcShaping.Y + Px(116, s), Px(230, s));
                Caption(g, "波形叠加 · 试听滤镜",
                    _rcShaping.X + Px(116, s), _rcShaping.Y + Px(150, s), Px(200, s));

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
            TextRenderer.DrawText(g, text, Kx9.Ui8, new Point(x, y), Kx9.Stencil, TextFormatFlags.NoPrefix);
        }

        private static void Caption(Graphics g, string text, int x, int y, int w)
        {
            TextRenderer.DrawText(g, text, Kx9.Ui8, new Rectangle(x, y, w, 20), Kx9.Stencil,
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        private static void RightCaption(Graphics g, string text, int right, int y)
        {
            Size sz = TextRenderer.MeasureText(g, text, Kx9.Stencil8);
            TextRenderer.DrawText(g, text, Kx9.Stencil8, new Point(right - sz.Width, y),
                Kx9.Stencil, TextFormatFlags.NoPrefix);
        }

        private static void CenterCaption(Graphics g, string text, Rectangle r)
        {
            Kx9.CenterText(g, text, Kx9.Stencil8, Kx9.Stencil, r);
        }

        /// <summary>传输键下方的钢印功能标签。</summary>
        private static void KeyCaption(Graphics g, Rectangle key, string text)
        {
            if (key == Rectangle.Empty) { return; }
            Kx9.CenterText(g, text, Kx9.Stencil8, Color.FromArgb(125, 137, 143),
                new Rectangle(key.X, key.Bottom + 1, key.Width, 13));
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
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (on)
            {
                using (SolidBrush glow = new SolidBrush(Color.FromArgb(55, color)))
                {
                    Kx9.FillRound(g, Rectangle.Inflate(r, 1, 1), 3, glow);
                }
            }
            Color top = on ? Color.FromArgb(Math.Min(255, color.R + 44), Math.Min(255, color.G + 44), Math.Min(255, color.B + 44))
                           : Color.FromArgb(23, 27, 29);
            Color bot = on ? Color.FromArgb((int)(color.R * 0.62), (int)(color.G * 0.62), (int)(color.B * 0.62))
                           : Color.FromArgb(17, 21, 23);
            using (LinearGradientBrush b = new LinearGradientBrush(
                       new Rectangle(r.X, r.Y, Math.Max(2, r.Width), Math.Max(2, r.Height)), top, bot, 90f))
            {
                Kx9.FillRound(g, r, 2, b);
            }
            using (Pen p = new Pen(on ? Color.FromArgb(220, 20, 14, 8) : Color.FromArgb(180, 9, 12, 14)))
            {
                Kx9.DrawRound(g, r, 2, p);
            }
            g.SmoothingMode = old;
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

        private const int EM_GETFIRSTVISIBLELINE = 0x00CE;
        private const int EM_LINESCROLL = 0x00B6;

        /// <summary>日志框右侧自绘滚动条：轨道 + 滑块（位置由 TextBox 首可见行计算）。</summary>
        private void DrawLogScroll(Graphics g)
        {
            if (_txtLog == null || !_txtLog.Visible) { return; }
            Rectangle track = _rcLogScroll;
            if (track.Width < 4 || track.Height < 8) { return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(20, 25, 28)))
            {
                Kx9.FillRound(g, track, 2, tb);
            }
            using (Pen tp = new Pen(Color.FromArgb(10, 13, 15)))
            {
                Kx9.DrawRound(g, track, 2, tp);
            }
            int first = 0;
            try { first = (int)SendMessage(_txtLog.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero); }
            catch (Exception) { }
            string[] lines = null;
            try { lines = _txtLog.Lines; }
            catch (Exception) { }
            int total = lines == null ? 0 : lines.Length;
            int lineH = Math.Max(1, _txtLog.Font.Height);
            int visible = Math.Max(1, _txtLog.ClientSize.Height / lineH);
            int maxFirst = Math.Max(0, total - visible);
            if (first < 0) { first = 0; }
            if (first > maxFirst) { first = maxFirst; }
            int innerH = track.Height - 4;
            int thumbH = maxFirst <= 0 ? Math.Min(innerH, 12)
                        : Math.Max(12, (int)Math.Round(innerH * (visible / (double)total)));
            if (thumbH > innerH) { thumbH = innerH; }
            int thumbY = track.Y + 2;
            if (maxFirst > 0)
            {
                thumbY += (int)Math.Round((innerH - thumbH) * (first / (double)maxFirst));
            }
            Rectangle thumb = new Rectangle(track.X + 2, thumbY, Math.Max(2, track.Width - 4), thumbH);
            bool active = _logDragging || _hover == "logScroll";
            Color tc = maxFirst <= 0 ? Color.FromArgb(70, 82, 88)
                     : active ? Kx9.Amber : Color.FromArgb(139, 151, 157);
            using (SolidBrush sb = new SolidBrush(tc))
            {
                Kx9.FillRound(g, thumb, 2, sb);
            }
            using (Pen th = new Pen(Color.FromArgb(maxFirst <= 0 ? 20 : 90, 255, 255, 255)))
            {
                g.DrawLine(th, thumb.X + 1, thumb.Y + 1, thumb.Right - 2, thumb.Y + 1);
            }
        }

        /// <summary>把日志滚到鼠标所在的纵向比例（y 为画布虚拟坐标）。</summary>
        private void ScrollLogToPoint(int y)
        {
            if (_txtLog == null || !_txtLog.Visible || _rcLogScroll.Height < 8) { return; }
            string[] lines = null;
            try { lines = _txtLog.Lines; }
            catch (Exception) { }
            int total = lines == null ? 0 : lines.Length;
            int lineH = Math.Max(1, _txtLog.Font.Height);
            int visible = Math.Max(1, _txtLog.ClientSize.Height / lineH);
            int maxFirst = Math.Max(0, total - visible);
            if (maxFirst <= 0) { return; }
            int innerH = _rcLogScroll.Height - 4;
            int thumbH = Math.Max(12, (int)Math.Round(innerH * (visible / (double)total)));
            if (thumbH > innerH) { thumbH = innerH; }
            int span = Math.Max(1, innerH - thumbH);
            int off = y - (_rcLogScroll.Y + 2) - thumbH / 2;
            double ratio = off / (double)span;
            if (ratio < 0) { ratio = 0; }
            if (ratio > 1) { ratio = 1; }
            int target = (int)Math.Round(ratio * maxFirst);
            int cur = 0;
            try { cur = (int)SendMessage(_txtLog.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero); }
            catch (Exception) { }
            int delta = target - cur;
            if (delta == 0) { return; }
            try { SendMessage(_txtLog.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)delta); }
            catch (Exception) { }
            if (_canvas != null) { _canvas.Invalidate(); }
        }

        private void DrawProgress(Graphics g)
        {
            // 空闲时不画空的进度槽（避免看着像另一个输入框）；下载/解码或完成后才显示
            if (!_progressMarquee && _progress <= 0) { return; }
            float s = _layoutScale;
            Rectangle r = new Rectangle(_rcSource.X + Px(10, s), _rcSource.Y + Px(230, s),
                                        _rcSource.Width - Px(20, s), Px(16, s));
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(20, 25, 28))) { g.FillRectangle(tb, r); }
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
            using (Pen p = new Pen(Color.FromArgb(10, 13, 15))) { g.DrawRectangle(p, r); }
        }

        /// <summary>
        /// 导出进度条：EXPORT 面板底缘的一条细琥珀色光带（状态文字左侧、导出键下方）。
        /// _exportProgress &lt; 0 时完全不画，避免空闲时留下一条空槽。
        /// </summary>
        private void DrawExportProgress(Graphics g)
        {
            if (_exportProgress < 0) { return; }
            float s = _layoutScale;
            Rectangle key = R("export");
            int x = _rcExport.X + Px(12, s);
            int right = key.Width > 0 ? key.Left - Px(10, s) : _rcExport.Right - Px(12, s);
            int w = right - x;
            if (w < 30) { return; }
            Rectangle r = new Rectangle(x, _rcExport.Bottom - Px(6, s), w, Px(3, s));
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(22, 27, 30))) { g.FillRectangle(tb, r); }
            int pct = _exportProgress;
            if (pct < 0) { pct = 0; }
            if (pct > 100) { pct = 100; }
            int fw = (int)Math.Round(r.Width * (pct / 100.0));
            if (fw > 0)
            {
                using (LinearGradientBrush b = new LinearGradientBrush(
                           new Rectangle(r.X, r.Y, Math.Max(2, fw), r.Height),
                           Kx9.AmberHot, Kx9.Amber, 0f))
                {
                    g.FillRectangle(b, new Rectangle(r.X, r.Y, fw, r.Height));
                }
            }
            using (Pen p = new Pen(Color.FromArgb(12, 15, 17))) { g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1); }
        }

        private void DrawTrimCaption(Graphics g)
        {
            float s = _layoutScale;
            // 选区时长放在导出行第一行右端（比特率选择器之后），不越过面板边界
            Rectangle sl = new Rectangle(_rcExport.X + Px(446, s), _rcExport.Y + Px(31, s),
                Math.Max(40, _rcExport.Width - Px(458, s)), Px(18, s));
            TextRenderer.DrawText(g, _selLenText, Kx9.Ui8, sl,
                Color.FromArgb(139, 151, 157),
                TextFormatFlags.NoPrefix | TextFormatFlags.Right | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis);
            Rectangle ex = R("export");
            TextRenderer.DrawText(g, _exportStatus, Kx9.Ui8,
                new Rectangle(_rcExport.X + Px(12, s), _rcExport.Y + Px(94, s),
                              Math.Max(80, ex.Left - Px(12, s) - Px(10, s) - _rcExport.X), 20),
                Kx9.Stencil, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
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
            // 只允许从顶部标题区拖动窗口；窗口固定尺寸，不可缩放/最大化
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
            if (id == "logScroll")
            {
                _logDragging = true;
                ScrollLogToPoint(e.Location.Y - _canvas.AutoScrollPosition.Y);
                _canvas.Invalidate();
                return;
            }
            if (id != null)
            {
                _pressed = id;
                if (!Silent)
                {
                    KeySoundKind? sound = ButtonSoundKind(id);
                    if (sound.HasValue) { KeySound.PlayClick(sound.Value); }
                }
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
            if (_logDragging)
            {
                ScrollLogToPoint(e.Location.Y - _canvas.AutoScrollPosition.Y);
                _canvas.Invalidate();
                return;
            }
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
            if (_logDragging)
            {
                _logDragging = false;
                _canvas.Invalidate();
                return;
            }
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
            _logDragging = false;
            if (_pressed != null || _dragging != null)
            {
                _pressed = null;
                _dragging = null;
            }
            _canvas.Invalidate();
        }

        /// <summary>
        /// 按键音只跟随当前可用的实体按键 / 开关；禁用件、旋钮拖动、日志滚动不发声。
        /// 返回值同时决定音色：普通键 / 分段键 / 开关 / 选择器 / 主操作键 / 指示灯各不相同。
        /// </summary>
        private KeySoundKind? ButtonSoundKind(string id)
        {
            if (id == null) { return null; }
            if (id.StartsWith("fmt", StringComparison.Ordinal))
            {
                return _fmtKeysEnabled ? KeySoundKind.Segment : (KeySoundKind?)null;
            }
            switch (id)
            {
                case "winMin":
                case "winClose":
                case "help":
                case "zoomOut":
                case "zoomIn":
                case "fitAll":
                case "focusSel":
                case "goStart":
                case "openDir":
                    return KeySoundKind.Plastic;
                case "stop":
                    return _stopEnabled ? KeySoundKind.Plastic : (KeySoundKind?)null;
                case "cancel":
                    return _cancelEnabled ? KeySoundKind.Plastic : (KeySoundKind?)null;
                case "paste":
                    return _txtUrl != null && _txtUrl.Enabled ? KeySoundKind.Plastic : (KeySoundKind?)null;
                case "browse":
                    return _txtOut != null && _txtOut.Enabled ? KeySoundKind.Plastic : (KeySoundKind?)null;
                case "rew":
                case "fwd":
                    return _wave != null && _wave.HasAudio ? KeySoundKind.Plastic : (KeySoundKind?)null;
                case "markStart":
                    return _markStartEnabled ? KeySoundKind.Plastic : (KeySoundKind?)null;
                case "markEnd":
                    return _markEndEnabled ? KeySoundKind.Plastic : (KeySoundKind?)null;
                case "selectAll":
                    return _selectAllEnabled ? KeySoundKind.Plastic : (KeySoundKind?)null;
                case "tabWave":
                case "tabChart":
                    return KeySoundKind.Segment;
                case "fxPreview":
                    return KeySoundKind.Toggle;
                case "lowcut":
                    return _chkLowCut != null && _chkLowCut.Enabled ? KeySoundKind.Toggle : (KeySoundKind?)null;
                case "loudnorm":
                    return _chkLoudnorm != null && _chkLoudnorm.Enabled ? KeySoundKind.Toggle : (KeySoundKind?)null;
                case "selQuality":
                    return _cmbQuality != null && _cmbQuality.Enabled && _cmbQuality.Items.Count > 0
                        ? KeySoundKind.Selector : (KeySoundKind?)null;
                case "selBitrate":
                    return _cmbBitrate != null && _cmbBitrate.Enabled && _cmbBitrate.Items.Count > 0
                        ? KeySoundKind.Selector : (KeySoundKind?)null;
                case "lampPhones":
                    return KeySoundKind.Lamp;
                case "play":
                    return _playEnabled ? KeySoundKind.Action : (KeySoundKind?)null;
                case "audition":
                    return _auditionEnabled ? KeySoundKind.Action : (KeySoundKind?)null;
                case "download":
                    return _downloadEnabled ? KeySoundKind.Action : (KeySoundKind?)null;
                case "video":
                    return _videoVisible && _videoEnabled ? KeySoundKind.Action : (KeySoundKind?)null;
                case "export":
                    return _exportEnabled ? KeySoundKind.Action : (KeySoundKind?)null;
            }
            return null;
        }

        private void InvokeKey(string id)
        {
            if (id == "winMin") { WindowState = FormWindowState.Minimized; return; }
            if (id == "winClose") { Close(); return; }
            if (id == "help") { _helpMode = !_helpMode; _canvas.Invalidate(); return; }
            if (id == "selQuality") { CycleCombo(_cmbQuality); return; }
            if (id == "selBitrate") { CycleCombo(_cmbBitrate); return; }
            if (id == "tabWave") { SetWaveTab(false); return; }
            if (id == "tabChart") { SetWaveTab(true); return; }
            if (id == "fxPreview") { ToggleFxPreview(); return; }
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

        /// <summary>画布选择器：单击循环切换隐藏 ComboBox 的选项（状态与既有逻辑共用）。</summary>
        private void CycleCombo(ComboBox cb)
        {
            if (cb == null || !cb.Enabled || cb.Items.Count == 0) { return; }
            cb.SelectedIndex = (cb.SelectedIndex + 1) % cb.Items.Count;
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
            _lampPhonesOn = _player.IsOpen && !_muted;
            _lampPowerOn = _toolsReady || _session != null;
            _lampSignalOn = _player.IsPlaying || _busy;
            if (_wave.Duration > 0) { _knobScrubValue = _wave.Position / _wave.Duration; }
            bool animating = _player.IsPlaying || _vuPreviewUntil > System.Diagnostics.Stopwatch.GetTimestamp() ||
                             _vuLShown > 0.0001 || _vuRShown > 0.0001;
            if (animating) { StartVuTimer(); }
            _canvas.Invalidate();
        }

        // ================= VU 表针动画 =================
        // 约 30fps 独立于 80ms 的走纸刷新：按播放器实时位置从整段波形包络取样，
        // 以快起慢落的时间常数逼近目标，听感上跟随波形起伏；暂停 / 停止后自然回零。

        private void StartVuTimer()
        {
            if (_vuTimer == null) { return; }
            if (!_vuTimer.Enabled)
            {
                _vuLastTick = 0;
                _vuTimer.Start();
            }
        }

        private void StopVuTimer()
        {
            if (_vuTimer != null && _vuTimer.Enabled) { _vuTimer.Stop(); }
            _vuLastTick = 0;
        }

        private void ResetVu()
        {
            StopVuTimer();
            _vuLShown = 0;
            _vuRShown = 0;
            _vuPreviewLevel = 0;
            _vuPreviewUntil = 0;
        }

        /// <summary>定位 / 拖动波形时给表针一个与当前位置包络对应的短促预览。</summary>
        private void VuPreviewAtPosition()
        {
            if (_canvas == null || _wave == null || !_wave.HasAudio || _wave.Duration <= 0) { return; }
            double sec = _wave.Position;
            if (double.IsNaN(sec) || double.IsInfinity(sec) || sec < 0) { sec = 0; }
            if (sec > _wave.Duration) { sec = _wave.Duration; }
            _vuPreviewLevel = _muted ? 0 : Math.Min(1.0, VuLevelAt(sec) * FxEnvelopeAt(sec));
            long hold = (long)Math.Round(System.Diagnostics.Stopwatch.Frequency * VuPreviewHoldSec);
            _vuPreviewUntil = System.Diagnostics.Stopwatch.GetTimestamp() + hold;
            HoldSpectrumAt(sec);
            StartVuTimer();
        }

        private void OnVuTick(object sender, EventArgs e)
        {
            if (_canvas == null || _wave == null) { StopVuTimer(); return; }
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            double dt = _vuLastTick > 0
                ? (now - _vuLastTick) / (double)System.Diagnostics.Stopwatch.Frequency
                : 0.04;
            _vuLastTick = now;
            if (dt <= 0) { dt = 0.04; }
            if (dt > 0.25) { dt = 0.25; }

            bool preview = _vuPreviewUntil > 0 && now < _vuPreviewUntil;
            bool playing = _player != null && _player.IsPlaying && _wave.HasAudio;
            double targetL = 0;
            double targetR = 0;
            bool active = false;
            if (preview)
            {
                targetL = _vuPreviewLevel;
                targetR = _vuPreviewLevel;
                active = true;
            }
            else if (playing)
            {
                double sec = _player.PositionMs / 1000.0;
                if (double.IsNaN(sec) || double.IsInfinity(sec) || sec < 0) { sec = 0; }
                double dur = _session != null && _session.Duration > 0 ? _session.Duration : _wave.Duration;
                if (dur > 0 && sec > dur) { sec = dur; }
                // 优先用播放器真实的左右声道电平（waveOut 立体声输出）；
                // MCI 等拿不到电平的后端回退到波形包络估算。
                double ml = _player.MeterLeft;
                double mr = _player.MeterRight;
                if (ml >= 0 && mr >= 0)
                {
                    targetL = _muted ? 0 : Math.Sqrt(Math.Min(1.0, ml));
                    targetR = _muted ? 0 : Math.Sqrt(Math.Min(1.0, mr));
                }
                else
                {
                    double level = Math.Min(1.0, VuLevelAt(sec) * FxEnvelopeAt(sec));
                    targetL = _muted ? 0 : level;
                    targetR = _muted ? 0 : level * 0.86;
                }
                active = true;
                if (!preview) { UpdateLiveSpectrum(sec); }
            }

            double tauL = targetL > _vuLShown ? VuAttackTau : VuReleaseTau;
            double tauR = targetR > _vuRShown ? VuAttackTau * 1.12 : VuReleaseTau * 1.15;
            double aL = 1.0 - Math.Exp(-dt / tauL);
            double aR = 1.0 - Math.Exp(-dt / tauR);
            _vuLShown += (targetL - _vuLShown) * aL;
            _vuRShown += (targetR - _vuRShown) * aR;
            if (_vuLShown < 0) { _vuLShown = 0; }
            if (_vuLShown > 1) { _vuLShown = 1; }
            if (_vuRShown < 0) { _vuRShown = 0; }
            if (_vuRShown > 1) { _vuRShown = 1; }

            bool settled = !active && _vuLShown < 0.0012 && _vuRShown < 0.0012;
            if (settled)
            {
                _vuLShown = 0;
                _vuRShown = 0;
            }
            InvalidateVu();
            if (settled)
            {
                if (_vuTimer != null) { _vuTimer.Stop(); }
                _vuLastTick = 0;
            }
        }

        /// <summary>当前播放位置对应的表针目标（0..1）：取邻近 ±30ms 的包络峰值并开方扩展低电平。</summary>
        private double VuLevelAt(double sec)
        {
            double dur = _session != null && _session.Duration > 0
                ? _session.Duration
                : (_wave != null ? _wave.Duration : 0);
            float pk = 0f;
            if (_fullPeaks != null && _fullPeaks.Length > 0 && dur > 0)
            {
                pk = SamplePeakWindow(_fullPeaks, 0, dur, sec, VuWindowSec);
            }
            else if (_wave != null && _wave.Peaks != null && _wave.Peaks.Length > 0 &&
                     _wave.PeakEnd > _wave.PeakStart)
            {
                pk = SamplePeakWindow(_wave.Peaks, _wave.PeakStart, _wave.PeakEnd, sec, VuWindowSec);
            }
            double level = Math.Sqrt(pk);
            if (level < 0) { level = 0; }
            if (level > 1) { level = 1; }
            return level;
        }

        private static float SamplePeakWindow(float[] peaks, double rangeStart, double rangeEnd,
                                              double sec, double windowSec)
        {
            if (peaks == null || peaks.Length == 0) { return 0f; }
            double span = rangeEnd - rangeStart;
            if (span <= 0.0000001 || sec < rangeStart || sec > rangeEnd) { return 0f; }
            double half = windowSec * 0.5;
            double t0 = sec - half;
            double t1 = sec + half;
            if (t0 < rangeStart) { t0 = rangeStart; }
            if (t1 > rangeEnd) { t1 = rangeEnd; }
            int n = peaks.Length;
            int i0 = (int)Math.Floor((t0 - rangeStart) / span * n);
            int i1 = (int)Math.Floor((t1 - rangeStart) / span * n);
            if (i0 < 0) { i0 = 0; }
            if (i0 >= n) { i0 = n - 1; }
            if (i1 < i0) { i1 = i0; }
            if (i1 >= n) { i1 = n - 1; }
            float max = 0f;
            for (int i = i0; i <= i1; i++)
            {
                float p = peaks[i];
                if (p > max) { max = p; }
            }
            return max;
        }

        /// <summary>只刷新两块 VU 表与 RESPONSE 曲线区域，避免 30fps 动画引发整窗重绘。</summary>
        private void InvalidateVu()
        {
            if (_canvas == null || _helpMode) { return; }
            Rectangle vu = Rectangle.Union(_rcVuL, _rcVuR);
            if (vu.Width <= 0 || vu.Height <= 0) { _canvas.Invalidate(); return; }
            vu.Inflate(8, 8);
            Point scroll = _canvas.AutoScrollPosition;
            using (Region reg = new Region(vu))
            {
                if (_rcResponse.Width > 0)
                {
                    Rectangle resp = _rcResponse;
                    resp.Inflate(8, 8);
                    reg.Union(resp);
                }
                reg.Translate(scroll.X, scroll.Y);
                _canvas.Invalidate(reg);
            }
        }

        // ================= RESPONSE 频谱 =================
        // 没有播放时显示整段平均频谱；播放时跟着播放头实时取样；
        // 暂停 / 拖动定位后保持当时的频谱（HOLD），停止后回到平均。

        private void ResetSpectrum()
        {
            _specShown = null;
            _specAvg = null;
            _specRaw = null;
            _specFor = null;
            _specMode = 0;
            _specAvgToken++;
        }

        /// <summary>载入完成后在后台算整段平均频谱（约 120 个窗，几十毫秒），结果回到 UI 线程。</summary>
        private void StartAverageSpectrum(AudioSession s)
        {
            if (s == null || string.IsNullOrEmpty(s.PreviewWav) || s.Duration <= 0) { return; }
            _specFor = s.PreviewWav;
            _specMode = 0;
            long token = ++_specAvgToken;
            string path = s.PreviewWav;
            double dur = s.Duration;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                float[] avg = new float[SpectrumTap.Bands];
                bool ok = SpectrumTap.Average(path, dur, avg, 120);
                Post(delegate
                {
                    if (token != _specAvgToken) { return; }
                    if (!ok) { return; }
                    _specAvg = avg;
                    if (_specMode == 0) { InvalidateVu(); }
                });
            });
        }

        /// <summary>播放中实时取样并做「快起慢落」平滑。</summary>
        private void UpdateLiveSpectrum(double sec)
        {
            if (_specFor == null) { return; }
            if (_specRaw == null) { _specRaw = new float[SpectrumTap.Bands]; }
            if (!SpectrumTap.SampleAt(_specFor, sec, _specRaw)) { return; }
            if (_specShown == null) { _specShown = new float[SpectrumTap.Bands]; }
            for (int i = 0; i < _specShown.Length; i++)
            {
                float cur = _specShown[i];
                float a = _specRaw[i];
                _specShown[i] = a > cur ? cur + (a - cur) * 0.62f : cur + (a - cur) * 0.24f;
            }
            _specMode = 1;
        }

        /// <summary>暂停 / 定位时一次性取样，保持在该位置的频谱。</summary>
        private void HoldSpectrumAt(double sec)
        {
            if (_specFor == null) { return; }
            float[] bands = new float[SpectrumTap.Bands];
            if (!SpectrumTap.SampleAt(_specFor, sec, bands)) { return; }
            _specShown = bands;
            _specMode = 2;
            InvalidateVu();
        }

        /// <summary>曲线显示值 0..1（按当前帧最大值归一化并开方提亮低电平）；null 为静态校准线。</summary>
        private float[] SpectrumDisplay(out bool live)
        {
            live = _specMode == 1;
            float[] src = _specMode == 0 ? _specAvg : _specShown;
            if (src == null) { return null; }
            // 效果预览开启时套上滤镜的频段权重（低切会让左侧低频段明显下落）
            float[] weights = FxSpectrumWeights();
            float max = 0.0001f;
            for (int i = 0; i < src.Length; i++)
            {
                float v = src[i];
                if (weights != null && i < weights.Length) { v *= weights[i]; }
                if (v > max) { max = v; }
            }
            float[] disp = new float[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                float v = src[i];
                if (weights != null && i < weights.Length) { v *= weights[i]; }
                double d = Math.Sqrt(v / max);
                if (d < 0) { d = 0; }
                if (d > 1) { d = 1; }
                disp[i] = (float)d;
            }
            return disp;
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

        /// <summary>导出进度（-1 也显示为空槽 0%）；HideExportProgress 隐藏整条。</summary>
        private void SetExportProgress(int v)
        {
            _exportProgress = v < 0 ? 0 : (v > 100 ? 100 : v);
            if (_canvas != null) { _canvas.Invalidate(); }
        }

        private void HideExportProgress()
        {
            if (_exportProgress < 0) { return; }
            _exportProgress = -1;
            if (_canvas != null) { _canvas.Invalidate(); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_settleTimer != null) { _settleTimer.Dispose(); _settleTimer = null; }
                if (_vuTimer != null) { _vuTimer.Stop(); _vuTimer.Dispose(); }
                if (_caseLayer != null) { _caseLayer.Dispose(); _caseLayer = null; }
                if (_contentLayer != null) { _contentLayer.Dispose(); _contentLayer = null; }
            }
            base.Dispose(disposing);
        }
    }
}
