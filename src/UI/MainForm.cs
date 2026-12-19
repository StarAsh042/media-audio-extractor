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
    internal sealed partial class MainForm : Form
    {
        // 第 1 步
        private TextBox _txtUrl;
        private Button _btnPaste;
        private ComboBox _cmbQuality;
        private TextBox _txtOut;
        private Button _btnBrowse;
        private Button _btnDownload;
        private Button _btnVideo;
        private Button _btnCancel;
        private FlatProgress _barDown;
        private Label _lblDownStatus;

        // 第 2 步
        private WaveformView _wave;
        private Button _btnPlay;
        private Button _btnStop;
        private Button _btnAudition;
        private Button _btnMarkStart;
        private Button _btnMarkEnd;
        private Label _lblTime;
        private NumericUpDown _numStart;
        private NumericUpDown _numEnd;
        private Label _lblSelLen;
        private Button _btnSelectAll;

        // 第 3 步
        private ComboBox _cmbFormat;
        private ComboBox _cmbBitrate;
        private TextBox _txtName;
        private NumericUpDown _numFadeIn;
        private NumericUpDown _numFadeOut;
        private NumericUpDown _numGain;
        private CheckBox _chkLowCut;
        private CheckBox _chkLoudnorm;
        private int[] _bitrateChoices = new int[0];
        private Button _btnExport;
        private Label _lblExportStatus;

        private TextBox _txtLog;

        // KX-9 自绘部件与背景缓存
        private KxDisplay _srcDisplay;
        private Label _lblFileInfo;
        private Label _lblMeta;
        private KxDisplay _logDisplay;
        private KxButton[] _fmtKeys = new KxButton[0];
        private KxButton _btnRew;
        private KxButton _btnFwd;
        private KxButton _btnTabWave;
        private KxButton _btnTabChart;
        private KxButton _btnOpenDir;
        private KxKnob _knobScrub;
        private KxKnob _knobMonitor;
        private KxKnob _knobTrim;
        private KxButton _btnWinMin;
        private KxButton _btnWinMax;
        private KxButton _btnWinClose;
        private bool _muted;
        private readonly ToolTip _tips = new ToolTip();
        private VuMeter _vuL;
        private VuMeter _vuR;
        private KxLamp _lampPhones;
        private KxLamp _lampPower;
        private KxLamp _lampSignal;
        private Bitmap _bgCache;
        private Size _bgSize;

        private readonly Extractor _engine = new Extractor();
        private readonly Player _player = new Player();
        private readonly System.Windows.Forms.Timer _ticker = new System.Windows.Forms.Timer();

        private AudioSession _session;
        private Workspace _sessionWs;
        private float[] _fullPeaks;
        private int _peakReloadCount;      // 自检用：包络重算（读盘）次数
        private volatile bool _busy;
        private volatile bool _toolsReady;
        private bool _playerReady;
        private CancellationTokenSource _jobCts;
        private string _jobKind;           // "down" / "video" / "export"
        private bool _syncing;
        private bool _nameDirty;
        private string _lastFile;
        private string _lastFileDir;
        private bool _closing;
        private readonly object _postLock = new object();
        private readonly Queue<Action> _postQueue = new Queue<Action>();
        private readonly DownGesture _downGesture = new DownGesture();
        private readonly Stopwatch _gestureClock = Stopwatch.StartNew();
        private int _seekCommitCount;

        public MainForm()
        {
            BuildUi();
            AllowDrop = true;
            DragEnter += delegate(object s, DragEventArgs e)
            {
                if (e.Data == null) { return; }
                if (e.Data.GetDataPresent(DataFormats.FileDrop) ||
                    e.Data.GetDataPresent(DataFormats.Text)) { e.Effect = DragDropEffects.Copy; }
            };
            DragDrop += delegate(object s, DragEventArgs e)
            {
                if (e.Data == null) { return; }
                // 从资源管理器拖进来的文件走 FileDrop，拖链接文本走 Text
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                    if (files != null && files.Length > 0) { _txtUrl.Text = files[0]; }
                }
                else if (e.Data.GetDataPresent(DataFormats.Text))
                {
                    _txtUrl.Text = Convert.ToString(e.Data.GetData(DataFormats.Text));
                }
            };

            // 输入是本地文件还是网址，决定按钮文案、音质与「下载视频」是否可用
            _txtUrl.TextChanged += delegate(object s, EventArgs e) { RefreshUiState(); };

            string def = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            if (string.IsNullOrEmpty(def) || !Directory.Exists(def))
            {
                def = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            }
            _txtOut.Text = def;

            _ticker.Interval = 80;
            _ticker.Tick += OnTick;

            ApplyTheme(Theme.Current());
            SetBusy(false);
            ResetWaveUi();
            RefreshUiState();
        }

        private bool _shownOnce;

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_shownOnce) { return; }
            _shownOnce = true;
            // 组件准备改在窗体显示后启动，避免构造函数阶段就占用线程池/触发早期回调
            _lblDownStatus.Text = "正在准备内置组件（首次运行需解压约 100 MB）…";
            ThreadPool.QueueUserWorkItem(delegate { PrepareTools(); });
        }

        // ---------------- 组件准备 ----------------
        private void PrepareTools()
        {
            try
            {
                Tools.Ensure();
                Post(delegate
                {
                    _toolsReady = true;
                    _lblDownStatus.Text = "组件就绪";
                    AppendLog("内置组件已就绪：" + Tools.Dir);
                    RefreshUiState();
                });
            }
            catch (Exception ex)
            {
                Post(delegate
                {
                    _lblDownStatus.Text = "组件准备失败";
                    AppendLog("组件准备失败：" + ex.Message);
                    RefreshUiState();
                    if (!Silent)
                    {
                        MessageBox.Show(this, "内置组件解压失败：\n" + ex.Message, "错误",
                                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                });
            }
        }

        /// <summary>关闭并清理当前会话（播放器、会话工作目录、波形显示）。</summary>
        private void CloseSession()
        {
            StopPlayback();
            try { _player.Close(); } catch (Exception) { }
            _playerReady = false;
            _session = null;
            _fullPeaks = null;
            if (_sessionWs != null)
            {
                Workspace old = _sessionWs;
                _sessionWs = null;
                try { old.Dispose(); } catch (Exception) { }
            }
            ResetWaveUi();
        }

        /// <summary>任务开始时复位波形位置、选区、数值框与导出状态，避免失败后残留旧值。</summary>
        private void ResetWaveUi()
        {
            _wave.HasAudio = false;
            _wave.Peaks = null;
            _wave.DecodedFraction = 1;
            _wave.Duration = 0;
            _wave.ViewStart = 0;
            _wave.ViewEnd = 1;
            _wave.PeakStart = 0;
            _wave.PeakEnd = 1;
            _wave.SelStart = 0;
            _wave.SelEnd = 0;
            _wave.Position = 0;
            _syncing = true;
            try
            {
                _numStart.Maximum = 100000;
                _numEnd.Maximum = 100000;
                if (_numStart.Value != 0) { _numStart.Value = 0; }
                if (_numEnd.Value != 0) { _numEnd.Value = 0; }
            }
            catch (Exception) { }
            finally { _syncing = false; }
            _nameDirty = false;
            _settingName = true;
            try { _txtName.Text = ""; } catch (Exception) { }
            _settingName = false;
            _lblSelLen.Text = "选区时长：0.0 秒";
            _lblExportStatus.Text = "尚未载入音频。";
            _lblTime.Text = "00:00.0 / 00:00.0";
            UpdateTransportUi();
            _wave.Invalidate();
        }

        // ---------------- 其它界面事件 ----------------
        private void OnPaste(object sender, EventArgs e)
        {
            try
            {
                // 资源管理器「复制」文件 → 剪贴板里是文件列表，取第一个
                if (Clipboard.ContainsFileDropList())
                {
                    System.Collections.Specialized.StringCollection files = Clipboard.GetFileDropList();
                    if (files != null && files.Count > 0)
                    {
                        _txtUrl.Text = files[0];
                        return;
                    }
                }
                if (Clipboard.ContainsText())
                {
                    string t = Clipboard.GetText();
                    // 复用 SourceInput 的网址提取/尾部标点剪裁规则（不再维护第二份正则）
                    string url = SourceInput.ExtractUrl(t);
                    _txtUrl.Text = url != null ? url : SourceInput.TrimPathQuotes(t);
                }
            }
            catch (Exception) { }
        }

        private void OnBrowse(object sender, EventArgs e)
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "请选择保存位置";
                d.ShowNewFolderButton = true;
                if (Directory.Exists(_txtOut.Text)) { d.SelectedPath = _txtOut.Text; }
                if (d.ShowDialog(this) == DialogResult.OK) { _txtOut.Text = d.SelectedPath; }
            }
        }

        private void OnOpenFolder(object sender, EventArgs e)
        {
            try
            {
                string outDir = _txtOut.Text.Trim();
                string fullOut = outDir;
                try { if (outDir.Length > 0) { fullOut = Path.GetFullPath(outDir); } } catch (Exception) { }
                bool sameDir = false;
                if (!string.IsNullOrEmpty(_lastFileDir))
                {
                    string fullLast = _lastFileDir;
                    try { fullLast = Path.GetFullPath(_lastFileDir); } catch (Exception) { }
                    sameDir = string.Equals(fullLast, fullOut, StringComparison.OrdinalIgnoreCase);
                }
                // 保存位置变化后不再沿用旧目录里的 _lastFile，而是打开当前目录
                if (sameDir && !string.IsNullOrEmpty(_lastFile) && File.Exists(_lastFile))
                {
                    Process.Start("explorer.exe", "/select,\"" + _lastFile + "\"");
                    return;
                }
                if (outDir.Length > 0 && Directory.Exists(outDir))
                {
                    Process.Start("explorer.exe", "\"" + outDir + "\"");
                }
            }
            catch (Exception) { }
        }

        private void OnCancel(object sender, EventArgs e)
        {
            CancellationTokenSource cts = _jobCts;
            if (cts == null) { return; }
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { return; }
            catch (Exception) { }
            if (_jobKind == "export") { _lblExportStatus.Text = "正在取消 …"; }
            else { _lblDownStatus.Text = "正在取消 …"; }
        }

        /// <summary>当前输入是否为本地文件。</summary>
        private bool InputIsLocal()
        {
            return SourceInput.ResolveLocalFile(_txtUrl.Text) != null;
        }

        /// <summary>统一的界面状态刷新：按钮文案、音质/下载视频可用性、所有控件启用状态。</summary>
        private void RefreshUiState()
        {
            bool has = _session != null && _wave.HasAudio;
            bool idle = !_busy;
            bool tools = _toolsReady;
            bool play = has && _playerReady;
            bool local = InputIsLocal();

            string want = local ? "① 载入文件" : "① 下载音频";
            if (_btnDownload.Text != want) { _btnDownload.Text = want; }

            _txtUrl.Enabled = idle;
            _txtOut.Enabled = idle;
            _btnPaste.Enabled = idle;
            _btnBrowse.Enabled = idle;
            _cmbQuality.Enabled = idle && !local;
            _btnDownload.Enabled = idle && tools;
            _btnVideo.Enabled = idle && tools && !local;
            _btnCancel.Enabled = !idle;

            _wave.Enabled = has;
            _btnPlay.Enabled = play && idle;
            _btnStop.Enabled = play;
            _btnAudition.Enabled = play && idle;
            _btnMarkStart.Enabled = has && idle;
            _btnMarkEnd.Enabled = has && idle;
            _btnSelectAll.Enabled = has && idle;
            _numStart.Enabled = has && idle;
            _numEnd.Enabled = has && idle;

            AudioFormat fmt = SelectedFormat();
            bool bitrateAllowed = fmt != null && fmt.HasBitrate;
            _cmbFormat.Enabled = has && idle;
            _cmbBitrate.Enabled = has && idle && bitrateAllowed;
            _txtName.Enabled = has && idle;
            _numFadeIn.Enabled = has && idle;
            _numFadeOut.Enabled = has && idle;
            _numGain.Enabled = has && idle;
            _chkLowCut.Enabled = has && idle;
            _chkLoudnorm.Enabled = has && idle;
            _btnExport.Enabled = has && idle;
            if (_btnRew != null) { _btnRew.Enabled = has && idle; }
            if (_btnFwd != null) { _btnFwd.Enabled = has && idle; }
            if (_fmtKeys != null)
            {
                for (int i = 0; i < _fmtKeys.Length; i++) { _fmtKeys[i].Enabled = has && idle; }
            }
            UpdateSourceDisplay();
        }

        private void SetProgress(FlatProgress bar, int pct)
        {
            if (pct < 0)
            {
                bar.Marquee = true;
                return;
            }
            bar.Marquee = false;
            bar.Value = pct;
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
        }

        private void CancelActiveJob()
        {
            CancellationTokenSource cts = _jobCts;
            if (cts == null) { return; }
            try { cts.Cancel(); } catch (Exception) { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_busy && !Silent && !_closing)
            {
                DialogResult r = MessageBox.Show(this, "任务正在进行，确定要取消并退出吗？",
                                                 "确认退出", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) { e.Cancel = true; return; }
            }
            _closing = true;
            CancelActiveJob();
            _ticker.Stop();
            try { _player.Close(); } catch (Exception) { }
            if (_sessionWs != null)
            {
                Workspace old = _sessionWs;
                _sessionWs = null;
                try { old.Dispose(); } catch (Exception) { }
            }
            lock (_postLock) { _postQueue.Clear(); }
            base.OnFormClosing(e);
        }

        // ---------------- 隐藏功能：1.5 秒内连按三次「↓」显示「下载视频」按钮 ----------------
        // 用 ProcessCmdKey 而不是 KeyDown：焦点多半在网址输入框里，方向键会被输入框吃掉。
        // 这里只观察、不吞键（一律交回 base），所以输入框里的光标移动不受影响；
        // 自动重复（msg.LParam bit30）不计入，任何其它键或超时由 DownGesture 重置。

        /// <summary>当前获得键盘焦点的最内层控件（穿过 GroupBox / 容器）。</summary>
        private Control FocusedLeaf()
        {
            Control c = ActiveControl;
            while (c is ContainerControl)
            {
                Control inner = ((ContainerControl)c).ActiveControl;
                if (inner == null) { break; }
                c = inner;
            }
            return c;
        }

        private static bool IsTextEntryControl(Control c)
        {
            return c is TextBoxBase || c is UpDownBase || c is NumericUpDown ||
                   c is ComboBox || c is MaskedTextBox;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            Keys mods = keyData & Keys.Modifiers;

            // 隐藏手势只观察普通 ↓，不吞键
            if (key == Keys.Down && mods == Keys.None)
            {
                bool repeat = ((long)msg.LParam & 0x40000000L) != 0;
                if (_downGesture.Press(_gestureClock.ElapsedMilliseconds, repeat))
                {
                    _btnVideo.Visible = true;
                    AppendLog("已显示「下载视频」按钮（直接下载完整视频，不生成波形）。");
                    RefreshUiState();
                }
                return base.ProcessCmdKey(ref msg, keyData);
            }
            _downGesture.OtherKey();

            if (_busy || _closing) { return base.ProcessCmdKey(ref msg, keyData); }
            Control focused = FocusedLeaf();
            if (IsTextEntryControl(focused)) { return base.ProcessCmdKey(ref msg, keyData); }

            bool ctrl = (mods & Keys.Control) != 0;
            bool alt = (mods & Keys.Alt) != 0;
            bool shift = (mods & Keys.Shift) != 0;
            if (alt) { return base.ProcessCmdKey(ref msg, keyData); }

            // 空格：播放 / 暂停 / 继续（焦点在按钮上时让给按钮触发点击）
            if (key == Keys.Space && mods == Keys.None)
            {
                if (!(focused is ButtonBase) && _player.IsOpen)
                {
                    OnPlayPause(null, EventArgs.Empty);
                    return true;
                }
                return base.ProcessCmdKey(ref msg, keyData);
            }

            if (!_wave.HasAudio) { return base.ProcessCmdKey(ref msg, keyData); }

            // ← / → 移动播放头：1 秒；Shift ±5 秒；Ctrl ±0.1 秒
            if (key == Keys.Left || key == Keys.Right)
            {
                double step = 1.0;
                if (ctrl) { step = 0.1; }
                else if (shift) { step = 5.0; }
                double target = _wave.Position + (key == Keys.Right ? step : -step);
                SeekTo(target);
                return true;
            }
            if (key == Keys.Home && mods == Keys.None) { SeekTo(0); return true; }
            if (key == Keys.End && mods == Keys.None) { SeekTo(_wave.Duration); return true; }
            if (key == Keys.I && mods == Keys.None) { MarkStartAtPosition(); return true; }
            if (key == Keys.O && mods == Keys.None) { MarkEndAtPosition(); return true; }
            if ((key == Keys.Oemplus || key == Keys.Add) && !ctrl)
            {
                OnZoomIn(null, EventArgs.Empty);
                return true;
            }
            if ((key == Keys.OemMinus || key == Keys.Subtract) && !ctrl)
            {
                OnZoomOut(null, EventArgs.Empty);
                return true;
            }
            if ((key == Keys.D0 || key == Keys.NumPad0) && !ctrl)
            {
                OnFitAll(null, EventArgs.Empty);
                return true;
            }
            if (key == Keys.F && mods == Keys.None)
            {
                OnFitSelection(null, EventArgs.Empty);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---------------- 主题（跟随系统浅色 / 深色） ----------------
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        private Theme _theme;

        internal void ApplyTheme(Theme t)
        {
            _theme = t;
            t.Apply(this);
            ApplyTitleBarTheme();
            Invalidate(true);
        }

        private void ApplyTitleBarTheme()
        {
            if (!IsHandleCreated) { return; }
            try
            {
                int v = (_theme != null && _theme.Dark) ? 1 : 0;
                if (DwmSetWindowAttribute(Handle, 20, ref v, 4) != 0)
                {
                    DwmSetWindowAttribute(Handle, 19, ref v, 4);   // Win10 1809
                }
            }
            catch (Exception) { }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyTitleBarTheme();
            // Win11：圆角（无边框窗体也能有圆角与阴影）；旧系统调用失败可忽略
            try
            {
                int pref = 2;   // DWMWCP_ROUND
                DwmSetWindowAttribute(Handle, 33, ref pref, 4);
            }
            catch (Exception) { }
            FlushPostQueue();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // 无标题栏但保留系统缩放/贴边/阴影能力
                cp.Style |= 0x00040000;    // WS_THICKFRAME
                cp.Style |= 0x00010000;    // WS_MAXIMIZEBOX
                cp.Style |= 0x00020000;    // WS_MINIMIZEBOX
                cp.ClassStyle |= 0x00020000;  // CS_DROPSHADOW
                return cp;
            }
        }

        private void FlushPostQueue()
        {
            List<Action> pending;
            lock (_postLock)
            {
                if (_postQueue.Count == 0) { return; }
                pending = new List<Action>(_postQueue);
                _postQueue.Clear();
            }
            for (int i = 0; i < pending.Count; i++) { Post(pending[i]); }
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x001A)      // WM_SETTINGCHANGE：系统主题变化
            {
                string k = null;
                try { k = Marshal.PtrToStringUni(m.LParam); }
                catch (Exception) { }
                if (string.IsNullOrEmpty(k) || k == "ImmersiveColorSet" || k == "WindowMetrics")
                {
                    Theme t = Theme.Current();
                    if (_theme == null || t.Dark != _theme.Dark) { ApplyTheme(t); }
                }
            }
        }

        // ---------------- 日志与线程调度 ----------------
        /// <summary>
        /// 线程安全地把回调排到 UI 线程：
        /// 句柄已创建 → BeginInvoke；句柄未创建 → 入队等待 OnHandleCreated flush；
        /// 正在关闭/已释放 → 丢弃（返回 false，调用方可据此清理资源）。
        /// 绝不在 BeginInvoke 失败时直接在当前线程（可能是后台线程）执行。
        /// </summary>
        private bool Post(Action a)
        {
            if (a == null) { return false; }
            lock (_postLock)
            {
                if (_closing || IsDisposed || Disposing) { return false; }
                if (!IsHandleCreated)
                {
                    _postQueue.Enqueue(a);
                    return true;
                }
            }
            try
            {
                BeginInvoke(a);
                return true;
            }
            catch (ObjectDisposedException) { return false; }
            catch (InvalidOperationException)
            {
                lock (_postLock)
                {
                    if (_closing || IsDisposed || Disposing) { return false; }
                    _postQueue.Enqueue(a);
                    return true;
                }
            }
        }

        private void LogLine(string s) { Post(delegate { AppendLog(s); }); }

        private void AppendLog(string s)
        {
            if (_closing || IsDisposed || Disposing || _txtLog.IsDisposed) { return; }
            if (InvokeRequired)
            {
                Post(delegate { AppendLog(s); });
                return;
            }
            _txtLog.AppendText(s + "\r\n");
            string[] lines = _txtLog.Lines;
            if (lines.Length > 400)
            {
                string[] keep = new string[200];
                Array.Copy(lines, lines.Length - 200, keep, 0, 200);
                _txtLog.Lines = keep;
            }
            _txtLog.SelectionStart = _txtLog.TextLength;
            _txtLog.ScrollToCaret();
        }

        // ---------------- 自检接口（--dumpui / --uiauto 使用） ----------------
        internal bool Silent;
        internal bool ProbeBusy { get { return _busy; } }
        internal string ProbeLog { get { return _txtLog.Text; } }
        internal string ProbeDownStatus { get { return _lblDownStatus.Text; } }
        internal string ProbeExportStatus { get { return _lblExportStatus.Text; } }
        internal string ProbeOutFile { get { return _lastFile; } }
        internal double ProbeDuration { get { return _session == null ? 0 : _session.Duration; } }
        internal float[] ProbePeaks { get { return _wave.Peaks; } }
        internal double ProbeSelStart { get { return _wave.SelStart; } }
        internal double ProbeSelEnd { get { return _wave.SelEnd; } }
        internal double ProbePosition { get { return _wave.Position; } }
        internal Button ProbeDownloadButton { get { return _btnDownload; } }
        internal Button ProbeVideoButton { get { return _btnVideo; } }
        internal Button ProbeExportButton { get { return _btnExport; } }
        internal Button ProbePlayButton { get { return _btnPlay; } }
        internal Button ProbeStopButton { get { return _btnStop; } }
        internal Button ProbeAuditionButton { get { return _btnAudition; } }
        internal NumericUpDown ProbeStartNum { get { return _numStart; } }
        internal NumericUpDown ProbeEndNum { get { return _numEnd; } }
        internal string ProbePlayerError { get { return _playerError; } }
        internal string ProbeWavPath { get { return _session == null ? null : _session.PreviewWav; } }
        internal double ProbeViewStart { get { return _wave.ViewStart; } }
        internal double ProbeViewEnd { get { return _wave.ViewEnd; } }
        internal double ProbePeakStart { get { return _wave.PeakStart; } }
        internal double ProbePeakEnd { get { return _wave.PeakEnd; } }

        internal void ProbeZoom(double factor, double center) { _wave.ZoomAt(factor, center); }
        internal void ProbeFitSelection() { _wave.FitSelection(); }
        internal void ProbeFitAll() { _wave.FitAll(); }

        internal int ProbePeakReloadCount { get { return _peakReloadCount; } }
        internal void ProbeResetPeakReloadCount() { _peakReloadCount = 0; }
        // 尚未开始载入时（Peaks 为空）返回 -1，避免把字段默认值误当成真实进度
        internal double ProbeDecodedFraction { get { return _wave.Peaks == null ? -1 : _wave.DecodedFraction; } }

        /// <summary>自检用：来回平移视图，模拟右键拖动的热路径。</summary>
        internal void ProbePan(int steps, double dt)
        {
            for (int i = 0; i < steps; i++)
            {
                _wave.SimulatePanStep((i % 2 == 0) ? dt : -dt);
            }
        }

        private string _playerError;

        internal void ProbeFill(string url, string outDir, int qualityIndex)
        {
            if (!string.IsNullOrEmpty(url)) { _txtUrl.Text = url; }
            if (!string.IsNullOrEmpty(outDir)) { _txtOut.Text = outDir; }
            if (qualityIndex >= 0 && qualityIndex < _cmbQuality.Items.Count)
            {
                _cmbQuality.SelectedIndex = qualityIndex;
            }
        }

        internal void ProbeSetSelection(double a, double b)
        {
            _wave.SelStart = a;
            _wave.SelEnd = b;
            _wave.Invalidate();
            OnWaveSelection(null, EventArgs.Empty);
        }

        // ---------------- 阶段 2 自检接口 ----------------
        internal bool ProbeIsPaused { get { return _player.IsPaused; } }
        internal bool ProbeIsPlaying { get { return _player.IsPlaying; } }
        internal double ProbePlayerPositionMs { get { return _player.PositionMs; } }
        internal string ProbePlayText { get { return _btnPlay.Text; } }
        internal string ProbeSelLenText { get { return _lblSelLen.Text; } }
        internal string ProbeTimeText { get { return _lblTime.Text; } }
        internal string ProbeExportStatusText { get { return _lblExportStatus.Text; } }
        internal int ProbeSeekCommitCount { get { return _seekCommitCount; } }
        internal int ProbeWaveSeekRequestCount { get { return _wave.SeekRequestedCount; } }
        internal int ProbeWavePreviewCount { get { return _wave.PositionPreviewCount; } }
        internal bool ProbeVideoButtonVisible { get { return _btnVideo.Visible; } }

        internal void ProbeResetSeekCounters()
        {
            _seekCommitCount = 0;
            _wave.ResetSeekCounter();
            _wave.ResetPreviewCounter();
        }

        /// <summary>模拟在刻度尺上拖动播放头（每步只预览，松开才 Seek）。</summary>
        internal void ProbeScrubDrag(int steps, double fromSec, double toSec)
        {
            _wave.SimulateScrubDrag(steps, fromSec, toSec);
        }

        /// <summary>模拟在波形空白处拖动框选新选区。</summary>
        internal void ProbeWaveLeftDrag(int steps, double fromSec, double toSec)
        {
            if (_wave.Duration <= 0) { return; }
            double span = _wave.ViewEnd - _wave.ViewStart;
            if (span <= 0) { return; }
            int w = Math.Max(10, _wave.ClientSize.Width - 20);
            int x0 = 10 + (int)Math.Round((fromSec - _wave.ViewStart) / span * w);
            int x1 = 10 + (int)Math.Round((toSec - _wave.ViewStart) / span * w);
            _wave.SimulateLeftDrag(steps, x0, x1, 60);
        }

        /// <summary>模拟在波形空白处单击定位播放头。</summary>
        internal void ProbeWaveClick(double sec)
        {
            if (_wave.Duration <= 0) { return; }
            double span = _wave.ViewEnd - _wave.ViewStart;
            if (span <= 0) { return; }
            int w = Math.Max(10, _wave.ClientSize.Width - 20);
            int x = 10 + (int)Math.Round((sec - _wave.ViewStart) / span * w);
            _wave.SimulateClick(x, 60);
        }

        internal void ProbeSeekTo(double sec) { SeekTo(sec); }

        /// <summary>模拟一次按键（走真实 ProcessCmdKey 路径，LParam 重复位为 0）。</summary>
        internal bool ProbeKey(Keys keyData)
        {
            Message msg = Message.Create(Handle, 0x0100, (IntPtr)(int)keyData, IntPtr.Zero);
            return ProcessCmdKey(ref msg, keyData);
        }

        internal bool ProbeFocusUrl()
        {
            _txtUrl.Focus();
            return _txtUrl.Focused;
        }

        internal bool ProbeFocusWave()
        {
            _wave.Focus();
            return _wave.Focused;
        }

        // ---------------- 阶段 3 自检接口 ----------------
        internal string ProbeFormatId { get { return SelectedFormat().Id; } }
        internal int ProbeBitrateKbps { get { return SelectedBitrateKbps(); } }
        internal bool ProbeBitrateEnabled { get { return _cmbBitrate.Enabled; } }
        internal int ProbeBitrateOptionCount { get { return _cmbBitrate.Items.Count; } }
        internal string ProbeFormatStatusText { get { return _lblExportStatus.Text; } }
        internal double ProbeFadeInSec { get { return (double)_numFadeIn.Value; } }
        internal double ProbeFadeOutSec { get { return (double)_numFadeOut.Value; } }
        internal double ProbeGainDb { get { return (double)_numGain.Value; } }
        internal bool ProbeLowCut { get { return _chkLowCut.Checked; } }
        internal bool ProbeLoudnorm { get { return _chkLoudnorm.Checked; } }
        internal bool ProbeFormatControlEnabled { get { return _cmbFormat.Enabled; } }
        internal bool ProbeFadeEnabled { get { return _numFadeIn.Enabled; } }
        internal bool ProbeLowCutControlEnabled { get { return _chkLowCut.Enabled; } }

        internal bool ProbeSelectFormat(string id)
        {
            AudioFormat f = AudioFormats.Find(id);
            if (f == null) { return false; }
            for (int i = 0; i < AudioFormats.All.Length; i++)
            {
                if (ReferenceEquals(AudioFormats.All[i], f))
                {
                    if (_cmbFormat.SelectedIndex != i) { _cmbFormat.SelectedIndex = i; }
                    return true;
                }
            }
            return false;
        }

        internal bool ProbeSelectBitrate(int kbps)
        {
            if (_bitrateChoices == null) { return false; }
            for (int i = 0; i < _bitrateChoices.Length; i++)
            {
                if (_bitrateChoices[i] == kbps)
                {
                    if (_cmbBitrate.SelectedIndex != i) { _cmbBitrate.SelectedIndex = i; }
                    return true;
                }
            }
            return false;
        }

        internal void ProbeSetFilters(double fadeIn, double fadeOut, double gainDb,
                                      bool lowCut, bool loudnorm)
        {
            _numFadeIn.Value = ClampNumeric(fadeIn, _numFadeIn.Minimum, _numFadeIn.Maximum);
            _numFadeOut.Value = ClampNumeric(fadeOut, _numFadeOut.Minimum, _numFadeOut.Maximum);
            _numGain.Value = ClampNumeric(gainDb, _numGain.Minimum, _numGain.Maximum);
            if (_chkLowCut.Checked != lowCut) { _chkLowCut.Checked = lowCut; }
            if (_chkLoudnorm.Checked != loudnorm) { _chkLoudnorm.Checked = loudnorm; }
        }

        private static decimal ClampNumeric(double v, decimal min, decimal max)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) { v = 0; }
            double lo = (double)min, hi = (double)max;
            if (v < lo) { v = lo; }
            if (v > hi) { v = hi; }
            v = Math.Round(v, 1, MidpointRounding.AwayFromZero);
            if (v < lo) { v = lo; }
            if (v > hi) { v = hi; }
            return (decimal)v;
        }
    }
}
