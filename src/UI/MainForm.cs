using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MediaAudioExtractor
{
    internal sealed partial class MainForm : Form
    {
        // 真实输入控件（画布的子控件；按键/旋钮/表/灯由画布自绘，见 MainForm.Kx9Ui.cs）
        private TextBox _txtUrl;
        private TextBox _txtOut;
        private TextBox _txtName;
        private TextBox _txtLog;
        private ComboBox _cmbQuality;
        private ComboBox _cmbFormat;
        private ComboBox _cmbBitrate;
        private NumericUpDown _numFadeIn;
        private NumericUpDown _numFadeOut;
        private NumericUpDown _numGain;
        private NumericUpDown _numStart;
        private NumericUpDown _numEnd;
        private CheckBox _chkLowCut;      // 状态载体：开关绘制在画布上
        private CheckBox _chkLoudnorm;    // 状态载体：开关绘制在画布上
        private WaveformView _wave;
        private int[] _bitrateChoices = new int[0];
        private readonly Extractor _engine = new Extractor();
        private readonly Player _player = new Player();
        private readonly System.Windows.Forms.Timer _ticker = new System.Windows.Forms.Timer();
        private System.Windows.Forms.Timer _prefetchTimer;
        private readonly Dictionary<string, CancellationTokenSource> _prefetchJobs =
            new Dictionary<string, CancellationTokenSource>();
        private readonly object _prefetchLock = new object();
        private Stopwatch _decodeClock;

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
            // 本地长音频路径稳定 600 ms 后，后台预热波形缓存（不改 _busy、不开放按钮）
            _prefetchTimer = new System.Windows.Forms.Timer();
            _prefetchTimer.Interval = 600;
            _prefetchTimer.Tick += delegate(object s, EventArgs e)
            {
                _prefetchTimer.Stop();
                SchedulePrefetch();
            };
            _txtUrl.TextChanged += delegate(object s, EventArgs e)
            {
                CancelPrefetch();
                _prefetchTimer.Stop();
                _prefetchTimer.Start();
            };

            string def = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            if (string.IsNullOrEmpty(def) || !Directory.Exists(def))
            {
                def = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            }
            _txtOut.Text = def;

            _ticker.Interval = 80;
            _ticker.Tick += OnTick;
            _vuTimer.Interval = 40;
            _vuTimer.Tick += OnVuTick;

            ApplyTheme(Theme.Current());
            SetBusy(false);
            ResetWaveUi();
            RefreshUiState();
            WarmUpFirstFrame();
        }

        /// <summary>
        /// 窗口露出前先把一帧完整画到离屏位图：静态图层、键帽 / 旋钮 / VU 表盘等材质缓存、
        /// 字体度量都在这里一次建好。否则第一帧要现场烘焙（慢机器上接近一秒），
        /// 界面会先露出部分控件、再一块块补上。
        /// </summary>
        private void WarmUpFirstFrame()
        {
            if (_canvas == null || _hit.Count == 0) { return; }
            try
            {
                using (Bitmap bmp = new Bitmap(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height)))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    PaintMachine(g, new Rectangle(Point.Empty, ClientSize));
                }
            }
            catch (Exception) { }
        }

        private bool _shownOnce;

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_shownOnce) { return; }
            _shownOnce = true;
            // 组件准备改在窗体显示后启动，避免构造函数阶段就占用线程池/触发早期回调
            SetDownStatus("正在准备内置组件（首次运行需解压约 100 MB）…");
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
                    SetDownStatus("组件就绪");
                    AppendLog("工具已就绪：" + Tools.Dir);
                    RefreshUiState();
                });
            }
            catch (Exception ex)
            {
                Post(delegate
                {
                    SetDownStatus("组件准备失败");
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
            _wave.FxPreview = false;
            _wave.FxPeaks = null;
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
            HideExportProgress();
            ResetVu();
            ResetSpectrum();
            SetSelLenText("选区时长：0.0 秒");
            SetExportStatus("尚未载入音频。");
            SetTimeText("00:00.0 / 00:00.0");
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
            if (_jobKind == "export") { SetExportStatus("正在取消 …"); }
            else { SetDownStatus("正在取消 …"); }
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
            _downloadLabel = want;

            _downloadEnabled = idle && tools;
            _videoEnabled = idle && tools && !local;
            _cancelEnabled = !idle;
            _playEnabled = play && idle;
            _stopEnabled = play;
            _auditionEnabled = play && idle;
            _markStartEnabled = has && idle;
            _markEndEnabled = has && idle;
            _selectAllEnabled = has && idle;
            _fmtKeysEnabled = has && idle;
            _exportEnabled = has && idle;

            _txtUrl.Enabled = idle;
            _txtOut.Enabled = idle;
            _cmbQuality.Enabled = idle && !local;

            _wave.Enabled = has;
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
            UpdateSourceDisplay();
            if (_canvas != null) { _canvas.Invalidate(); }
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
            CancelPrefetch();
            if (_prefetchTimer != null) { _prefetchTimer.Stop(); }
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

            // F1：帮助模式（高亮所有可交互区域）
            if (key == Keys.F1)
            {
                _helpMode = !_helpMode;
                if (_canvas != null) { _canvas.Invalidate(); }
                return true;
            }

            // 隐藏手势只观察普通 ↓，不吞键
            if (key == Keys.Down && mods == Keys.None)
            {
                bool repeat = ((long)msg.LParam & 0x40000000L) != 0;
                if (_downGesture.Press(_gestureClock.ElapsedMilliseconds, repeat))
                {
                    _videoVisible = true;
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
            // 主题会改 NumericUpDown 边框样式并移动其内部子控件，重新排一次让自绘摇杆对齐
            if (_canvas != null) { LayoutKx9(); }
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
                // 无标题栏、固定尺寸：不提供边框缩放，也不提供最大化
                cp.Style &= ~0x00010000;   // 去掉 WS_MAXIMIZEBOX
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
            // 固定尺寸窗口：屏蔽系统最大化命令（Win+↑ / 任务栏菜单 / 外部消息）
            if (m.Msg == 0x0112 && ((int)m.WParam & 0xFFF0) == 0xF030) { return; }
            if (m.Msg == 0x0231) { _inSizeMove = true; }          // WM_ENTERSIZEMOVE
            base.WndProc(ref m);
            if (m.Msg == 0x0232)                                  // WM_EXITSIZEMOVE
            {
                _inSizeMove = false;
                LayoutKx9();
                if (_canvas != null) { _canvas.Invalidate(); }
            }
            else if (m.Msg == 0x001A)      // WM_SETTINGCHANGE：系统主题变化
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
        internal string ProbeDownStatus { get { return _downStatus; } }
        internal string ProbeExportStatus { get { return _exportStatus; } }
        internal string ProbeOutFile { get { return _lastFile; } }
        internal double ProbeDuration { get { return _session == null ? 0 : _session.Duration; } }
        internal float[] ProbePeaks { get { return _wave.Peaks; } }
        internal double ProbeSelStart { get { return _wave.SelStart; } }
        internal double ProbeSelEnd { get { return _wave.SelEnd; } }
        internal double ProbePosition { get { return _wave.Position; } }
        internal bool ProbeDownloadEnabled { get { return _downloadEnabled; } }
        internal void ProbeClickDownload() { OnDownload(null, EventArgs.Empty); }
        internal bool ProbeVideoVisible { get { return _videoVisible; } }
        internal bool ProbeVideoEnabled { get { return _videoEnabled; } }
        internal bool ProbeExportEnabled { get { return _exportEnabled; } }
        internal void ProbeClickExport() { OnExport(null, EventArgs.Empty); }
        internal bool ProbePlayEnabled { get { return _playEnabled; } }
        internal void ProbeClickPlay() { OnPlayPause(null, EventArgs.Empty); }
        internal void ProbeClickStop() { OnStop(null, EventArgs.Empty); }
        internal bool ProbeAuditionEnabled { get { return _auditionEnabled; } }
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
        internal string ProbePlayText { get { return _playLabel; } }
        internal string ProbeSelLenText { get { return _selLenText; } }
        internal string ProbeTimeText { get { return _timeText; } }
        internal string ProbeExportStatusText { get { return _exportStatus; } }
        internal int ProbeSeekCommitCount { get { return _seekCommitCount; } }
        internal int ProbeWaveSeekRequestCount { get { return _wave.SeekRequestedCount; } }
        internal int ProbeWavePreviewCount { get { return _wave.PositionPreviewCount; } }
        internal bool ProbeVideoButtonVisible { get { return _videoVisible; } }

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
        internal string ProbeFormatStatusText { get { return _exportStatus; } }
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
