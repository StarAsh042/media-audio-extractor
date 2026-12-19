using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace MediaAudioExtractor
{
    // ------------------------------------------------------------------
    //  KX-9 界面重排：三列布局（左 320 / 中自适应 / 右 292）
    //  静态材质 = GDI+ 程序化烘焙位图；动态元素（波形、灯、表针）实时绘制
    //  所有自适应位置由 LayoutKx9() 在 Resize 时显式计算，不依赖 Anchor 缓存
    // ------------------------------------------------------------------
    internal sealed partial class MainForm
    {
        private KxPanel _wavePanel, _transportPanel, _exportPanel, _patchPanel, _monitorPanel;
        private KxPlate _patchPlate, _monitorPlate;
        private Control[] _rowA, _rowB;
        private Panel _colLeft, _colCenter, _colRight;
        private KxRoot _root;
        private Panel _content;

        private const int ColLeftW = 320;
        private const int ColRightW = 292;
        private const int SrcH = 280;
        private const int ShapingH = 160;
        private const int BottomBoxH = 226;
        private const int TransportH = 88;

        private void BuildUi()
        {
            SuspendLayout();
            Text = "KX-9 视频音频提取器 v" + Program.AppVersion + "  —  下载整段音频 → 拖动选区试听 → 裁剪保存";
            Font = Kx9.Ui9;
            // 无系统标题栏：自绘 KX-9 顶栏与窗口键（WM_NCHITTEST 仍支持拖动/缩放/双击最大化）
            FormBorderStyle = FormBorderStyle.None;
            ClientSize = new Size(1280, 840);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = SizeFromClientSize(new Size(1240, 720));
            BackColor = Kx9.Case;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch (Exception) { }

            KxRoot root = new KxRoot();
            _root = root;
            root.Dock = DockStyle.Fill;
            root.BackColor = Color.Transparent;

            // 滚动只作用于内容区：窗口键固定在机壳顶栏，不随内容滚动
            _content = new Panel();
            _content.BackColor = Color.Transparent;
            _content.AutoScroll = true;
            root.Controls.Add(_content);

            int colH = Math.Max(720, ClientSize.Height - 92);
            _colLeft = MakeColumn(ColLeftW, colH);
            _colRight = MakeColumn(ColRightW, colH);
            _colCenter = MakeColumn(ClientSize.Width - 52 - ColLeftW - ColRightW, colH);
            _colCenter.Padding = new Padding(12, 0, 12, 0);

            BuildLeftColumn(_colLeft);
            BuildRightColumn(_colRight);
            BuildCenterColumn(_colCenter);

            _content.Controls.Add(_colCenter);
            _content.Controls.Add(_colRight);
            _content.Controls.Add(_colLeft);

            // 自绘窗口键（放在 root 顶部右侧，标题区其余部分可拖动）
            _btnWinMin = MakeKey("–", 0, 12, 30, 22);
            _btnWinMin.Click += delegate { WindowState = FormWindowState.Minimized; };
            _btnWinMax = MakeKey("▢", 0, 12, 30, 22);
            _btnWinMax.Click += delegate { OnToggleMaximize(); };
            _btnWinClose = MakeKey("✕", 0, 12, 30, 22);
            _btnWinClose.Click += delegate { Close(); };
            _tips.SetToolTip(_btnWinMin, "最小化");
            _tips.SetToolTip(_btnWinMax, "最大化 / 还原");
            _tips.SetToolTip(_btnWinClose, "关闭");
            root.Controls.Add(_btnWinMin);
            root.Controls.Add(_btnWinMax);
            root.Controls.Add(_btnWinClose);

            Controls.Add(root);

            // 格式/滤镜联动（控件全部创建后再挂钩）
            PopulateBitrateChoices(0);
            _cmbFormat.SelectedIndexChanged += OnFormatChanged;
            _numFadeIn.ValueChanged += OnExportOptionChanged;
            _numFadeOut.ValueChanged += OnExportOptionChanged;
            _numGain.ValueChanged += delegate
            {
                if (_knobTrim != null) { _knobTrim.SetValueSilent(((double)_numGain.Value + 24.0) / 48.0); }
            };
            _numGain.ValueChanged += OnExportOptionChanged;
            _chkLowCut.CheckedChanged += OnExportOptionChanged;
            _chkLoudnorm.CheckedChanged += OnExportOptionChanged;
            SyncFormatKeys();

            Resize += delegate { LayoutKx9(); };
            ResumeLayout(false);
            PerformLayout();
            LayoutKx9();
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

        // KxRoot 双击标题区时调用（root 是子控件，不能直接依赖系统 caption 处理）
        internal void ProbeToggleMaximize() { OnToggleMaximize(); }

        private static Panel MakeColumn(int width, int height)
        {
            Panel p = new Panel();
            p.Width = width;
            p.Height = height;
            p.BackColor = Color.Transparent;
            return p;
        }

        private static Panel MakeGap(int h)
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Top;
            p.Height = h;
            p.BackColor = Color.Transparent;
            return p;
        }

        // ---------------- 左列：01 SOURCE / 02 SHAPING / 03 PATCH ----------------
        private void BuildLeftColumn(Panel col)
        {
            _patchPanel = new KxPanel();
            _patchPanel.Title = "03 PATCH";
            _patchPanel.RightNote = "LINE OUT";
            _patchPanel.Dock = DockStyle.Fill;

            KxPanel shaping = new KxPanel();
            shaping.Title = "02 SHAPING";
            shaping.RightNote = "SIGNAL";
            shaping.Dock = DockStyle.Top;
            shaping.Height = ShapingH;

            KxPanel src = new KxPanel();
            src.Title = "01 SOURCE";
            src.RightNote = "INPUT";
            src.Dock = DockStyle.Top;
            src.Height = SrcH;

            // ---- 01 SOURCE ----
            _srcDisplay = new KxDisplay();
            _srcDisplay.Location = new Point(10, 28);
            _srcDisplay.Size = new Size(300, 80);

            _lblFileInfo = new Label();
            _lblFileInfo.AutoSize = false;
            _lblFileInfo.Text = "NO SOURCE";
            _lblFileInfo.Font = Kx9.Ui9Bold;
            _lblFileInfo.Tag = "lcd";
            _lblFileInfo.Location = new Point(8, 16);
            _lblFileInfo.Size = new Size(280, 20);
            _lblFileInfo.AutoEllipsis = true;

            _lblMeta = new Label();
            _lblMeta.AutoSize = false;
            _lblMeta.Text = "粘贴网址或选择文件";
            _lblMeta.Font = Kx9.Ui8;
            _lblMeta.Tag = "lcdfaint";
            _lblMeta.Location = new Point(8, 38);
            _lblMeta.Size = new Size(280, 16);
            _lblMeta.AutoEllipsis = true;

            _lblDownStatus = new Label();
            _lblDownStatus.AutoSize = false;
            _lblDownStatus.Text = "";
            _lblDownStatus.Font = Kx9.Ui8;
            _lblDownStatus.Tag = "accent";
            _lblDownStatus.Location = new Point(8, 56);
            _lblDownStatus.Size = new Size(262, 18);
            _lblDownStatus.AutoEllipsis = true;

            _srcDisplay.Controls.AddRange(new Control[] { _lblFileInfo, _lblMeta, _lblDownStatus });

            _txtUrl = new TextBox();
            _txtUrl.Location = new Point(10, 112);
            _txtUrl.Size = new Size(206, 23);

            _btnPaste = MakeKey("粘贴", 222, 111, 88, 25);
            _btnPaste.Click += OnPaste;

            _btnDownload = MakeKey("① 下载音频", 10, 142, 112, 28);
            _btnDownload.Font = Kx9.Ui9Bold;
            _btnDownload.Click += OnDownload;

            _btnVideo = MakeKey("下载视频", 126, 142, 92, 28);
            _btnVideo.Click += OnDownloadVideo;
            _btnVideo.Visible = false;

            _btnCancel = MakeKey("取消", 222, 142, 88, 28);
            _btnCancel.Click += OnCancel;

            Label lQuality = MakeCaption("音质", 10, 176, 38);
            _cmbQuality = new ComboBox();
            _cmbQuality.Location = new Point(52, 174);
            _cmbQuality.Size = new Size(148, 23);
            _cmbQuality.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbQuality.Items.AddRange(new object[]
            {
                "最好音质（自动）", "标准（≤128 kbps）", "省流量（≤64 kbps）"
            });
            _cmbQuality.SelectedIndex = 0;

            _txtOut = new TextBox();
            _txtOut.Location = new Point(10, 202);
            _txtOut.Size = new Size(226, 23);

            _btnBrowse = MakeKey("浏览…", 242, 201, 68, 25);
            _btnBrowse.Click += OnBrowse;

            _barDown = new FlatProgress();
            _barDown.Location = new Point(10, 230);
            _barDown.Size = new Size(300, 16);

            Label lHint = MakeCaption("支持 mp3 / m4a / wav / flac / opus / mp4 等", 10, 250, 300);
            lHint.Tag = "muted";
            lHint.Font = Kx9.Ui8;

            src.Controls.AddRange(new Control[] { _srcDisplay, _txtUrl, _btnPaste,
                                                  _btnDownload, _btnVideo, _btnCancel,
                                                  lQuality, _cmbQuality, _txtOut, _btnBrowse,
                                                  _barDown, lHint });

            // ---- 02 SHAPING ----
            Label lFadeIn = MakeCaption("淡入", 12, 28, 32);
            _numFadeIn = MakeNum(46, 26, 64);
            _numFadeIn.DecimalPlaces = 1;
            _numFadeIn.Increment = 0.5m;
            _numFadeIn.Minimum = 0;
            _numFadeIn.Maximum = (decimal)ExportOptions.MaxFadeSec;
            Label lSec1 = MakeCaption("秒", 112, 28, 20);

            Label lFadeOut = MakeCaption("淡出", 136, 28, 32);
            _numFadeOut = MakeNum(170, 26, 64);
            _numFadeOut.DecimalPlaces = 1;
            _numFadeOut.Increment = 0.5m;
            _numFadeOut.Minimum = 0;
            _numFadeOut.Maximum = (decimal)ExportOptions.MaxFadeSec;
            Label lSec2 = MakeCaption("秒", 236, 28, 20);

            Label lGain = MakeCaption("增益", 12, 58, 32);
            _numGain = MakeNum(46, 56, 64);
            _numGain.DecimalPlaces = 1;
            _numGain.Increment = 0.5m;
            _numGain.Minimum = (decimal)ExportOptions.MinGainDb;
            _numGain.Maximum = (decimal)ExportOptions.MaxGainDb;
            Label lDb = MakeCaption("dB", 112, 58, 24);

            _chkLowCut = new KxToggle();
            _chkLowCut.Text = "低切 80Hz";
            _chkLowCut.Location = new Point(12, 86);
            _chkLowCut.Size = new Size(104, 22);
            _chkLowCut.FlatStyle = FlatStyle.Flat;

            _chkLoudnorm = new KxToggle();
            _chkLoudnorm.Text = "响度标准化";
            _chkLoudnorm.Location = new Point(128, 86);
            _chkLoudnorm.Size = new Size(110, 22);
            _chkLoudnorm.FlatStyle = FlatStyle.Flat;

            Label lOrder = MakeCaption("顺序：低切→增益→响度→淡入→淡出", 12, 116, 230);
            lOrder.Tag = "muted";
            lOrder.Font = Kx9.Ui8;

            _knobTrim = new KxKnob();
            _knobTrim.Caption = "TRIM";
            _knobTrim.Interactive = true;
            _knobTrim.Location = new Point(250, 72);
            _knobTrim.Size = new Size(58, 76);
            _knobTrim.Cursor = Cursors.Hand;
            _knobTrim.Value = 0.5;
            _knobTrim.ValueCommitted += delegate
            {
                double db = Math.Round(_knobTrim.Value * 48.0 - 24.0, 1, MidpointRounding.AwayFromZero);
                _numGain.Value = ClampNumeric(db, _numGain.Minimum, _numGain.Maximum);
            };
            _tips.SetToolTip(_knobTrim, "输出微调 = 增益（−24 ~ +24 dB）");

            shaping.Controls.AddRange(new Control[] { lFadeIn, _numFadeIn, lSec1,
                                                      lFadeOut, _numFadeOut, lSec2,
                                                      lGain, _numGain, lDb,
                                                      _chkLowCut, _chkLoudnorm, lOrder, _knobTrim });

            // ---- 03 PATCH ----
            _logDisplay = new KxDisplay();
            _logDisplay.Caption = "LINE OUT";
            _logDisplay.RightTop = "LOG";
            _logDisplay.Location = new Point(10, 28);
            _logDisplay.Size = new Size(300, 120);

            _txtLog = new TextBox();
            _txtLog.Location = new Point(8, 22);
            _txtLog.Size = new Size(284, 90);
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.WordWrap = false;
            _txtLog.Tag = "log";
            _logDisplay.Controls.Add(_txtLog);

            _patchPlate = new KxPlate();
            _patchPlate.Lines = new string[] { "KX-9 FIELD RECORDER", "INPUT +18 DBU · OUTPUT +4 DBU · SER. 07-114" };
            _patchPlate.Location = new Point(10, 154);
            _patchPlate.Size = new Size(300, 34);

            _patchPanel.Controls.AddRange(new Control[] { _logDisplay, _patchPlate });

            col.Controls.Add(_patchPanel);
            col.Controls.Add(MakeGap(10));
            col.Controls.Add(shaping);
            col.Controls.Add(MakeGap(10));
            col.Controls.Add(src);
        }

        // ---------------- 中列：走纸波形 + 传输排 + 导出行 ----------------
        private void BuildCenterColumn(Panel col)
        {
            Panel bottomBox = new Panel();
            bottomBox.Dock = DockStyle.Bottom;
            bottomBox.Height = BottomBoxH;
            bottomBox.BackColor = Color.Transparent;

            _exportPanel = new KxPanel();
            _exportPanel.Title = "EXPORT";
            _exportPanel.RightNote = "MASTER";
            _exportPanel.Dock = DockStyle.Fill;

            _transportPanel = new KxPanel();
            _transportPanel.Padding = new Padding(10, 8, 10, 8);
            _transportPanel.Dock = DockStyle.Top;
            _transportPanel.Height = TransportH;

            _wavePanel = new KxPanel();
            _wavePanel.Padding = new Padding(10, 10, 10, 10);
            _wavePanel.Dock = DockStyle.Fill;

            // ---- 走纸区 ----
            _btnTabWave = MakeKey("WAVEFORM", 12, 12, 104, 26, KxKeyKind.Amber);
            _btnTabChart = MakeKey("CHART", 122, 12, 88, 26, KxKeyKind.Plastic);
            _btnTabWave.Click += delegate { SetWaveTab(false); };
            _btnTabChart.Click += delegate { SetWaveTab(true); };
            Label lSync = MakeCaption("48 KHZ · 24-BIT · SYNC", 340, 16, 200);
            lSync.Tag = "muted";
            lSync.Font = Kx9.Stencil8;
            lSync.TextAlign = ContentAlignment.MiddleRight;

            _wave = new WaveformView();
            _wave.Location = new Point(12, 46);
            _wave.Size = new Size(520, 380);
            _wave.SelectionChanged += OnWaveSelection;
            _wave.SeekRequested += OnWaveSeek;
            _wave.ViewChanged += OnWaveViewChanged;
            _wave.PositionPreview += delegate(object s, EventArgs e) { UpdateTimeLabel(); };

            // 选区数值行（两行，底部对齐）
            Label lStart = MakeCaption("起始", 12, 0, 34);
            _numStart = MakeNum(48, 0, 74);
            _numStart.DecimalPlaces = 1;
            _numStart.Increment = 1;
            _numStart.Maximum = 100000;
            _numStart.ValueChanged += OnSelectionNumbers;
            Label lEnd = MakeCaption("结束", 126, 0, 34);
            _numEnd = MakeNum(162, 0, 74);
            _numEnd.DecimalPlaces = 1;
            _numEnd.Increment = 1;
            _numEnd.Maximum = 100000;
            _numEnd.ValueChanged += OnSelectionNumbers;

            _btnSelectAll = MakeKey("全选", 244, 0, 64, 28);
            _btnSelectAll.Click += OnSelectAll;
            KxButton btnFocus = MakeKey("聚焦选区", 312, 0, 78, 28);
            btnFocus.Click += OnFitSelection;
            KxButton btnZero = MakeKey("回到开头", 394, 0, 82, 28);
            btnZero.Click += OnGoStart;

            _btnMarkStart = MakeKey("起点=播放头", 12, 0, 92, 28);
            _btnMarkStart.Click += OnMarkStart;
            _btnMarkEnd = MakeKey("终点=播放头", 108, 0, 92, 28);
            _btnMarkEnd.Click += OnMarkEnd;
            KxButton btnZoomOut = MakeKey("－", 204, 0, 44, 28);
            btnZoomOut.Click += OnZoomOut;
            KxButton btnZoomIn = MakeKey("＋", 252, 0, 44, 28);
            btnZoomIn.Click += OnZoomIn;
            KxButton btnFitAll = MakeKey("全览", 300, 0, 60, 28);
            btnFitAll.Click += OnFitAll;

            _rowA = new Control[] { lStart, _numStart, lEnd, _numEnd,
                                    _btnSelectAll, btnFocus, btnZero };
            _rowB = new Control[] { _btnMarkStart, _btnMarkEnd, btnZoomOut, btnZoomIn, btnFitAll };

            _wavePanel.Controls.AddRange(new Control[] { _btnTabWave, _btnTabChart, lSync, _wave });
            _wavePanel.Controls.AddRange(_rowA);
            _wavePanel.Controls.AddRange(_rowB);

            // ---- 传输排 ----
            _btnRew = MakeKey("◀ 1s", 12, 22, 46, 42);
            _btnRew.Click += delegate { SeekTo(_wave.Position - 1.0); };
            _btnPlay = MakeKey("▶ 播放", 64, 22, 68, 42, KxKeyKind.Red);
            _btnPlay.Font = Kx9.Ui9Bold;
            _btnPlay.Click += OnPlayPause;
            _btnStop = MakeKey("■", 138, 22, 46, 42);
            _btnStop.Click += OnStop;
            _btnFwd = MakeKey("1s ▶", 190, 22, 46, 42);
            _btnFwd.Click += delegate { SeekTo(_wave.Position + 1.0); };
            _btnAudition = MakeKey("试听", 450, 22, 66, 42);
            _btnAudition.Click += OnAudition;

            KxDisplay timeDisplay = new KxDisplay();
            timeDisplay.Location = new Point(244, 20);
            timeDisplay.Size = new Size(160, 50);
            timeDisplay.Caption = "ELAPSED / TOTAL";
            _lblTime = new Label();
            _lblTime.AutoSize = false;
            _lblTime.Text = "00:00.0 / 00:00.0";
            _lblTime.Font = Kx9.Mono11;
            _lblTime.Tag = "accent";
            _lblTime.Location = new Point(8, 18);
            _lblTime.Size = new Size(144, 26);
            _lblTime.TextAlign = ContentAlignment.MiddleLeft;
            timeDisplay.Controls.Add(_lblTime);

            _knobScrub = new KxKnob();
            _knobScrub.Caption = "SCRUB";
            _knobScrub.Interactive = true;
            _knobScrub.Location = new Point(524, 14);
            _knobScrub.Size = new Size(58, 66);
            _knobScrub.Cursor = Cursors.Hand;
            _knobScrub.ValueCommitted += delegate
            {
                if (_wave.Duration > 0) { SeekTo(_knobScrub.Value * _wave.Duration); }
            };

            _transportPanel.Controls.AddRange(new Control[] { _btnRew, _btnPlay, _btnStop, _btnFwd,
                                                               timeDisplay, _btnAudition, _knobScrub });

            // ---- 导出行 ----
            _fmtKeys = new KxButton[AudioFormats.All.Length];
            for (int i = 0; i < AudioFormats.All.Length; i++)
            {
                int idx = i;
                KxButton k = MakeKey(AudioFormats.All[i].Id.ToUpperInvariant(),
                                     12 + i * 55, 26, 50, 26, KxKeyKind.Segment);
                k.Click += delegate { _cmbFormat.SelectedIndex = idx; };
                _fmtKeys[i] = k;
                _exportPanel.Controls.Add(k);
            }

            _cmbFormat = new ComboBox();
            _cmbFormat.Location = new Point(288, 26);
            _cmbFormat.Size = new Size(78, 25);
            _cmbFormat.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbFormat.Items.AddRange(AudioFormats.DisplayNames());
            _cmbFormat.SelectedIndex = 0;

            _cmbBitrate = new ComboBox();
            _cmbBitrate.Location = new Point(372, 26);
            _cmbBitrate.Size = new Size(72, 25);
            _cmbBitrate.DropDownStyle = ComboBoxStyle.DropDownList;

            _txtName = new TextBox();
            _txtName.Location = new Point(12, 58);
            _txtName.Size = new Size(300, 23);
            _txtName.TextChanged += OnNameChanged;

            _btnOpenDir = MakeKey("打开文件夹", 318, 57, 80, 25);
            _btnOpenDir.Click += OnOpenFolder;

            _lblSelLen = new Label();
            _lblSelLen.AutoSize = false;
            _lblSelLen.Text = "选区时长：0.0 秒";
            _lblSelLen.Location = new Point(404, 60);
            _lblSelLen.Size = new Size(140, 20);
            _lblSelLen.Tag = "muted";
            _lblSelLen.AutoEllipsis = true;

            _lblExportStatus = new Label();
            _lblExportStatus.AutoSize = false;
            _lblExportStatus.Text = "尚未载入音频。";
            _lblExportStatus.Location = new Point(12, 94);
            _lblExportStatus.Size = new Size(400, 20);
            _lblExportStatus.Tag = "muted";
            _lblExportStatus.AutoEllipsis = true;

            _btnExport = MakeKey("⤓ 导出选区", 418, 90, 124, 32, KxKeyKind.Red);
            _btnExport.Font = Kx9.Ui9Bold;
            _btnExport.Click += OnExport;

            _exportPanel.Controls.AddRange(new Control[] { _cmbFormat, _cmbBitrate,
                                                            _txtName, _btnOpenDir, _lblSelLen,
                                                            _lblExportStatus, _btnExport });

            bottomBox.Controls.Add(_exportPanel);
            bottomBox.Controls.Add(MakeGap(10));
            bottomBox.Controls.Add(_transportPanel);

            col.Controls.Add(_wavePanel);
            col.Controls.Add(bottomBox);
        }

        private void SetWaveTab(bool chart)
        {
            if (_wave == null) { return; }
            _wave.ChartMode = chart;
            _btnTabWave.Kind = chart ? KxKeyKind.Plastic : KxKeyKind.Amber;
            _btnTabChart.Kind = chart ? KxKeyKind.Amber : KxKeyKind.Plastic;
            _btnTabWave.Invalidate();
            _btnTabChart.Invalidate();
            _wave.Invalidate();
        }

        // ---------------- 右列：04 MONITOR ----------------
        private void BuildRightColumn(Panel col)
        {
            _monitorPanel = new KxPanel();
            _monitorPanel.Title = "04 MONITOR";
            _monitorPanel.RightNote = "OUT";
            _monitorPanel.Dock = DockStyle.Fill;

            _vuL = new VuMeter();
            _vuL.Title = "L";
            _vuL.Location = new Point(10, 28);
            _vuL.Size = new Size(128, 92);
            _vuR = new VuMeter();
            _vuR.Title = "R";
            _vuR.Offset = 1.0;
            _vuR.Location = new Point(146, 28);
            _vuR.Size = new Size(128, 92);

            Label lSpk = MakeCaption("SPEAKER 8Ω · 5W", 10, 128, 272);
            lSpk.TextAlign = ContentAlignment.MiddleCenter;
            lSpk.Font = Kx9.Stencil8;
            lSpk.Tag = "muted";

            SpeakerGrille grille = new SpeakerGrille();
            grille.Location = new Point(34, 148);
            grille.Size = new Size(224, 224);

            _knobMonitor = new KxKnob();
            _knobMonitor.Caption = "MONITOR LEVEL";
            _knobMonitor.Location = new Point(70, 380);
            _knobMonitor.Size = new Size(152, 142);
            _knobMonitor.Interactive = true;
            _knobMonitor.Value = 1.0;
            _knobMonitor.Cursor = Cursors.Hand;
            _knobMonitor.ValueCommitted += delegate
            {
                _muted = false;
                _player.SetVolume(_knobMonitor.Value);
                UpdateVu();
            };
            _tips.SetToolTip(_knobMonitor, "试听音量");

            _lampPhones = new KxLamp();
            _lampPhones.Caption = "PHONES";
            _lampPhones.Location = new Point(16, 536);
            _lampPhones.Size = new Size(64, 40);
            _lampPhones.Cursor = Cursors.Hand;
            _lampPhones.Click += delegate
            {
                _muted = !_muted;
                _player.SetVolume(_muted ? 0 : _knobMonitor.Value);
                UpdateVu();
            };
            _tips.SetToolTip(_lampPhones, "点击静音 / 恢复");

            _lampPower = new KxLamp();
            _lampPower.Caption = "POWER";
            _lampPower.Location = new Point(104, 536);
            _lampPower.Size = new Size(64, 40);

            _lampSignal = new KxLamp();
            _lampSignal.Caption = "SIGNAL";
            _lampSignal.LampColor = Kx9.PlayRed;
            _lampSignal.Location = new Point(192, 536);
            _lampSignal.Size = new Size(64, 40);

            _monitorPlate = new KxPlate();
            _monitorPlate.Lines = new string[] { "KX-9 FIELD RADIO CO.", "TYPE R-9 · SER. 07-114 · 24 V DC" };
            _monitorPlate.Location = new Point(10, 702);
            _monitorPlate.Size = new Size(272, 36);

            _monitorPanel.Controls.AddRange(new Control[] { _vuL, _vuR, lSpk, grille,
                                                            _knobMonitor, _lampPhones, _lampPower, _lampSignal,
                                                            _monitorPlate });
            col.Controls.Add(_monitorPanel);
        }

        // ---------------- 自适应布局 ----------------
        /// <summary>
        /// 当前界面相对 96 DPI / 默认字号的实际缩放。
        /// 优先从已被 WinForms 自动缩放过的控件反推（可同时覆盖 DPI 缩放与系统「文字大小」
        /// 设置），拿不到时退回 DPI。
        /// </summary>
        private float UiScale()
        {
            float s = 0f;
            try
            {
                if (_btnWinClose != null && _btnWinClose.Height > 0) { s = _btnWinClose.Height / 22f; }
            }
            catch (Exception) { }
            if (s <= 0)
            {
                try
                {
                    using (Graphics g = CreateGraphics()) { s = g.DpiX / 96f; }
                }
                catch (Exception) { }
            }
            if (s <= 0 || s > 4) { s = 1f; }
            return s;
        }

        private static int Px(int v, float s) { return (int)Math.Round(v * s); }

        private void LayoutWindowKeys(float s)
        {
            if (_btnWinClose == null || _root == null) { return; }
            int kw = _btnWinClose.Width;
            int right = _root.ClientSize.Width - Px(24, s);
            _btnWinClose.Location = new Point(right - kw, Px(12, s));
            _btnWinMax.Location = new Point(_btnWinClose.Left - Px(6, s) - kw, Px(12, s));
            _btnWinMin.Location = new Point(_btnWinMax.Left - Px(6, s) - kw, Px(12, s));
        }

        private void LayoutKx9()
        {
            if (_wavePanel == null || _wave == null) { return; }
            float s = UiScale();

            // 内容区：三列保持最小尺寸，窗口更小时由 _content 的 AutoScroll 提供滚动条
            int headerH = Px(56, s);
            int footerH = Px(36, s);
            int contentH = Math.Max(0, ClientSize.Height - headerH - footerH);
            _content.SetBounds(0, headerH, ClientSize.Width, contentH);
            int colH = Math.Max(Px(720, s), contentH);
            int centerW = Math.Max(Px(576, s),
                _content.ClientSize.Width - Px(52, s) - Px(ColLeftW, s) - Px(ColRightW, s));
            _colLeft.SetBounds(Px(28, s), 0, Px(ColLeftW, s), colH);
            _colCenter.SetBounds(_colLeft.Left + _colLeft.Width, 0, centerW, colH);
            _colRight.SetBounds(_colCenter.Left + centerW, 0, Px(ColRightW, s), colH);
            if (_root != null) { _root.CaptionHeight = headerH; }
            LayoutWindowKeys(s);
            // 内容完全放得下时把滚动位置归零，避免缩放来回后残留偏移
            if (_content.ClientSize.Width >= _colRight.Right && _content.ClientSize.Height >= colH)
            {
                _content.AutoScrollPosition = Point.Empty;
            }

            // 走纸区
            int pw = _wavePanel.ClientSize.Width;
            int ph = _wavePanel.ClientSize.Height;
            _wave.SetBounds(Px(12, s), Px(46, s),
                Math.Max(Px(120, s), pw - Px(24, s)),
                Math.Max(Px(80, s), ph - Px(46, s) - Px(66, s)));
            int rowA = ph - Px(62, s);
            int rowB = ph - Px(31, s);
            for (int i = 0; i < _rowA.Length; i++)
            {
                bool isLabel = _rowA[i] is Label;
                _rowA[i].Top = rowA + (isLabel ? Px(4, s) : 0);
            }
            for (int i = 0; i < _rowB.Length; i++) { _rowB[i].Top = rowB; }

            // 传输排：右侧控件贴右
            int tw = _transportPanel.ClientSize.Width;
            _knobScrub.Left = tw - Px(10, s) - _knobScrub.Width;
            _btnAudition.Left = _knobScrub.Left - Px(8, s) - _btnAudition.Width;

            // 导出行
            int ew = _exportPanel.ClientSize.Width;
            _btnExport.Left = ew - Px(12, s) - _btnExport.Width;
            _txtName.Width = Math.Max(Px(120, s), _btnOpenDir.Left - Px(12, s) - Px(6, s));
            _lblSelLen.Left = _btnOpenDir.Right + Px(6, s);
            _lblSelLen.Width = Math.Max(Px(60, s), ew - Px(12, s) - _lblSelLen.Left);
            _lblExportStatus.Width = Math.Max(Px(120, s), _btnExport.Left - Px(12, s) - Px(10, s));

            // 03 PATCH：日志窗随面板高度伸缩，铭牌贴底
            int pph = _patchPanel.ClientSize.Height;
            _patchPlate.Top = pph - Px(10, s) - _patchPlate.Height;
            int logH = Math.Max(Px(50, s), _patchPlate.Top - Px(6, s) - Px(28, s));
            _logDisplay.Height = logH;
            _txtLog.Height = Math.Max(Px(20, s), logH - Px(30, s));

            // 04 MONITOR：铭牌贴底
            _monitorPlate.Top = _monitorPanel.ClientSize.Height - Px(10, s) - _monitorPlate.Height;
        }

        // ---------------- 小工具 ----------------
        private static KxButton MakeKey(string text, int x, int y, int w, int h)
        {
            return MakeKey(text, x, y, w, h, KxKeyKind.Plastic);
        }

        private static KxButton MakeKey(string text, int x, int y, int w, int h, KxKeyKind kind)
        {
            KxButton b = new KxButton();
            b.Kind = kind;
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, h);
            return b;
        }

        private static Label MakeCaption(string text, int x, int y, int w)
        {
            Label l = new Label();
            l.Text = text;
            l.Location = new Point(x, y);
            l.AutoSize = w <= 0;
            if (w > 0) { l.Size = new Size(w, 20); }
            l.TextAlign = ContentAlignment.MiddleLeft;
            return l;
        }

        private static NumericUpDown MakeNum(int x, int y, int w)
        {
            NumericUpDown n = new NumericUpDown();
            n.Location = new Point(x, y);
            n.Size = new Size(w, 23);
            return n;
        }

        // ---------------- 动态部件 ----------------
        private void SyncFormatKeys()
        {
            if (_fmtKeys == null || _cmbFormat == null) { return; }
            for (int i = 0; i < _fmtKeys.Length; i++)
            {
                _fmtKeys[i].Active = i == _cmbFormat.SelectedIndex;
                _fmtKeys[i].Invalidate();
            }
        }

        private void UpdateSourceDisplay()
        {
            if (_srcDisplay == null || _lblFileInfo == null) { return; }
            string raw = _txtUrl == null ? "" : (_txtUrl.Text ?? "").Trim();
            string name;
            if (_session != null && !string.IsNullOrEmpty(_session.Title))
            {
                name = _session.Title;
            }
            else if (raw.Length > 0)
            {
                name = raw;
                try { string fn = Path.GetFileName(raw); if (!string.IsNullOrEmpty(fn)) { name = fn; } }
                catch (Exception) { }
            }
            else { name = "NO SOURCE"; }
            _lblFileInfo.Text = name;
            _lblMeta.Text = _session != null
                ? Fmt.Clock(_session.Duration) + "  " + (_session.FormatNote == null ? "" : _session.FormatNote)
                : "粘贴网址或选择/拖入文件";
            _srcDisplay.RightTop = _session != null ? "48 KHZ · 24-BIT" : "STANDBY";
            _srcDisplay.LampOn = _session != null;
            _srcDisplay.Invalidate();
        }

        /// <summary>VU 表/指示灯/SCRUB 由真实播放位置与包络驱动。</summary>
        private void UpdateVu()
        {
            if (_vuL == null || _vuR == null) { return; }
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
                level = Math.Sqrt(level);   // 抬升小信号，指针更可见（保持单调）
            }
            _vuL.SetTarget(level);
            _vuR.SetTarget(level * 0.85);
            _vuL.Advance();
            _vuR.Advance();
            _lampPhones.On = _player.IsOpen && !_muted;
            _lampPower.On = _toolsReady || _session != null;
            _lampSignal.On = _player.IsPlaying || _busy;
            if (_knobScrub != null && _wave.Duration > 0)
            {
                _knobScrub.SetValueSilent(_wave.Position / _wave.Duration);
            }
        }

        // ---------------- 机壳背景 ----------------
        private Bitmap BakeBackground(Size size)
        {
            int w = Math.Max(1, size.Width), h = Math.Max(1, size.Height);
            Bitmap bmp = new Bitmap(w, h);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle rc = new Rectangle(0, 0, w, h);
                using (LinearGradientBrush b = new LinearGradientBrush(rc, Kx9.CaseLight, Kx9.CaseDark, 65f))
                {
                    g.FillRectangle(b, rc);
                }
                // 漆面颗粒与划痕（固定种子，同一尺寸结果一致）
                Random rnd = new Random(4242);
                for (int i = 0; i < 900; i++)
                {
                    int x = rnd.Next(w), y = rnd.Next(h);
                    using (SolidBrush sb = new SolidBrush(Color.FromArgb(rnd.Next(4, 16), 20, 24, 16)))
                    {
                        g.FillRectangle(sb, x, y, rnd.Next(1, 6), 1);
                    }
                }
                for (int i = 0; i < 26; i++)
                {
                    int x = rnd.Next(w), y = rnd.Next(h);
                    int len = rnd.Next(10, 80);
                    using (Pen sp = new Pen(Color.FromArgb(rnd.Next(8, 22), 224, 226, 198), 1f))
                    {
                        g.DrawLine(sp, x, y, Math.Min(w, x + len), y + rnd.Next(-1, 2));
                    }
                }
                using (Pen hl = new Pen(Color.FromArgb(70, 220, 224, 196)))
                {
                    g.DrawLine(hl, 2, 2, w - 3, 2);
                }
                using (Pen sh = new Pen(Color.FromArgb(90, 10, 12, 8)))
                {
                    g.DrawLine(sh, 2, h - 3, w - 3, h - 3);
                }
                // 机壳倒角 + 四角螺丝
                using (Pen bev = new Pen(Color.FromArgb(90, 230, 232, 204)))
                {
                    g.DrawLine(bev, 3, 3, w - 4, 3);
                    g.DrawLine(bev, 3, 3, 3, h - 4);
                }
                using (Pen bev2 = new Pen(Color.FromArgb(110, 14, 16, 10)))
                {
                    g.DrawLine(bev2, 3, h - 4, w - 4, h - 4);
                    g.DrawLine(bev2, w - 4, 3, w - 4, h - 4);
                }
                Kx9.Screw(g, new Point(13, 13), 11);
                Kx9.Screw(g, new Point(w - 14, 13), 11);
                Kx9.Screw(g, new Point(13, h - 14), 11);
                Kx9.Screw(g, new Point(w - 14, h - 14), 11);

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

                // 顶栏
                TextRenderer.DrawText(g, "KX-9", Kx9.Mono20, new Point(30, 4),
                    Color.FromArgb(232, 226, 196), TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, "FIELD CHART RECORDER · SIGNAL SECTION · TYPE R-9",
                    Kx9.Stencil9, new Point(118, 12), Color.FromArgb(196, 194, 160), TextFormatFlags.NoPrefix);
                string serial = "SER. NO. 07-114   24 V DC · 4.2 KG";
                Size ss = TextRenderer.MeasureText(g, serial, Kx9.Stencil8);
                TextRenderer.DrawText(g, serial, Kx9.Stencil8, new Point(w - ss.Width - 150, 16),
                    Color.FromArgb(196, 194, 160), TextFormatFlags.NoPrefix);

                // 底栏
                TextRenderer.DrawText(g, "FIELD REPAIRABLE · SIGNAL SECTION 48 kHz / 24-bit",
                    Kx9.Stencil8, new Point(30, h - 24), Color.FromArgb(180, 178, 146), TextFormatFlags.NoPrefix);
                string warn = "WEATHERPROOF CASE · DO NOT EXPOSE TO SALT SPRAY";
                Size ws = TextRenderer.MeasureText(g, warn, Kx9.Stencil8);
                TextRenderer.DrawText(g, warn, Kx9.Stencil8, new Point(w - ws.Width - 24, h - 24),
                    Color.FromArgb(180, 178, 146), TextFormatFlags.NoPrefix);
            }
            return bmp;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (_bgCache == null || _bgSize != ClientSize)
            {
                if (_bgCache != null) { _bgCache.Dispose(); }
                _bgCache = BakeBackground(ClientSize);
                _bgSize = ClientSize;
            }
            e.Graphics.DrawImageUnscaled(_bgCache, 0, 0);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _bgCache != null) { _bgCache.Dispose(); _bgCache = null; }
            base.Dispose(disposing);
        }
    }
}
