using System;

namespace MediaAudioExtractor
{
    /// <summary>
    /// 「连按三次 ↓ 显示下载视频」的纯逻辑状态机（阶段 2.1）。
    /// 规则：
    ///   · 只有窗口内连续三次有效 ↓（每次与上一次间隔 ≤ WindowMs）才解锁；
    ///   · 按住方向键产生的自动重复（isRepeat=true）不计入，也不推进计时；
    ///   · 任何其他键（OtherKey）或超时重置计数；
    ///   · 解锁后 Press 返回 true 仅一次（用于界面显示按钮与写日志）。
    /// 该类型不依赖 WinForms，可在 --selftest 中直接测试。
    /// </summary>
    internal sealed class DownGesture
    {
        public const int WindowMs = 1500;

        private long _lastMs = -1;
        private int _count;
        private bool _revealed;

        public bool Revealed { get { return _revealed; } }
        public int Count { get { return _count; } }

        public void Reset()
        {
            _lastMs = -1;
            _count = 0;
            _revealed = false;
        }

        /// <summary>记录一次 ↓ 按键；返回 true 表示「本次按键刚好达成三次连按」。</summary>
        public bool Press(long nowMs, bool isRepeat)
        {
            if (_revealed) { return false; }
            if (isRepeat) { return false; }   // 自动重复不计入

            if (_count > 0 && (nowMs < _lastMs || nowMs - _lastMs > WindowMs))
            {
                _count = 0;
            }
            _count++;
            _lastMs = nowMs;
            if (_count >= 3)
            {
                _revealed = true;
                return true;
            }
            return false;
        }

        /// <summary>记录一次非 ↓ 按键：重置连击计数与计时。</summary>
        public void OtherKey()
        {
            if (_revealed) { return; }
            _count = 0;
            _lastMs = -1;
        }
    }
}
