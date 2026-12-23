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
    //  播放器统一接口：MCI（WAV）与 waveOut + ffmpeg（m4a / mp3 等）都实现它
    // ------------------------------------------------------------------
    internal interface IAudioPlayer
    {
        bool IsOpen { get; }
        bool IsPlaying { get; }
        bool IsPaused { get; }
        double LengthMs { get; }
        double PositionMs { get; }
        /// <summary>实时输出电平 0..1（左/右声道峰值）；-1 表示该后端拿不到电平。</summary>
        double MeterLeft { get; }
        double MeterRight { get; }
        /// <summary>最近一次播放失败的原因（无错误时为空串）。</summary>
        string LastError { get; }
        string Open(string path);
        void PlayFrom(double ms);
        void PlayRange(double fromMs, double toMs);
        void Pause();
        /// <summary>从暂停状态继续播放（不重建解码/设备）。</summary>
        void Resume();
        void Stop();
        void Seek(double ms);
        /// <summary>试听音量 0..1（1 = 满音量）。</summary>
        void SetVolume(double volume);
        void Close();
    }
}
