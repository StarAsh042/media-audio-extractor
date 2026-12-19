using System;
using System.IO;

namespace MediaAudioExtractor
{
    /// <summary>
    /// 每次任务独立的工作目录：session-* / video-* / export-* / cli-*。
    /// 用独占打开的 .lock 标记正在使用；进程退出或任务结束释放，陈旧目录由 CleanupStale 回收。
    /// </summary>
    internal sealed class Workspace : IDisposable
    {
        private static readonly object Sync = new object();
        private static bool _cleaned;

        public static string RootDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MediaAudioExtractor", "work");
            }
        }

        public string Dir { get; private set; }

        /// <summary>true 时不删除目录（例如 CLI --full 打印了其中的试听 WAV 路径）。</summary>
        public bool Keep { get; set; }

        private FileStream _lock;

        private Workspace(string dir, FileStream lockStream)
        {
            Dir = dir;
            _lock = lockStream;
        }

        public static Workspace CreateSession() { return Create("session"); }
        public static Workspace CreateVideo() { return Create("video"); }
        public static Workspace CreateExport() { return Create("export"); }
        public static Workspace CreateCli() { return Create("cli"); }
        public static Workspace Create(string prefix) { return Create(prefix, false); }

        /// <summary>创建唯一工作目录并持有独占锁；dispose 时按 keep 决定是否立即清理。</summary>
        public static Workspace Create(string prefix, bool keep)
        {
            EnsureCleanup();
            string root = RootDir;
            Directory.CreateDirectory(root);
            for (int attempt = 0; attempt < 20; attempt++)
            {
                string name = prefix + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" +
                              Guid.NewGuid().ToString("N").Substring(0, 8);
                string dir = Path.Combine(root, name);
                try
                {
                    Directory.CreateDirectory(dir);
                    FileStream fs = new FileStream(Path.Combine(dir, ".lock"), FileMode.CreateNew,
                                                   FileAccess.ReadWrite, FileShare.None);
                    Workspace ws = new Workspace(dir, fs);
                    ws.Keep = keep;
                    return ws;
                }
                catch (IOException)
                {
                    try { Directory.Delete(dir, true); } catch (Exception) { }
                }
            }
            throw new InvalidOperationException("无法创建临时工作目录：" + root);
        }

        /// <summary>只清理「能取得独占锁且超过 24 小时」或「没有锁文件且已过期」的旧目录。</summary>
        public static void EnsureCleanup()
        {
            lock (Sync)
            {
                if (_cleaned) { return; }
                _cleaned = true;
                try
                {
                    string root = RootDir;
                    if (!Directory.Exists(root)) { return; }
                    string[] dirs = Directory.GetDirectories(root);
                    for (int i = 0; i < dirs.Length; i++)
                    {
                        string d = dirs[i];
                        string lockPath = Path.Combine(d, ".lock");
                        bool stale = Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddHours(-24);
                        if (!stale) { continue; }
                        if (File.Exists(lockPath))
                        {
                            bool free = false;
                            try
                            {
                                using (FileStream fs = new FileStream(lockPath, FileMode.Open,
                                                                      FileAccess.ReadWrite, FileShare.None))
                                {
                                    free = true;
                                }
                            }
                            catch (Exception) { free = false; }
                            if (free)
                            {
                                try { Directory.Delete(d, true); } catch (Exception) { }
                            }
                        }
                        else
                        {
                            try { Directory.Delete(d, true); } catch (Exception) { }
                        }
                    }
                }
                catch (Exception) { }
            }
        }

        public void Dispose()
        {
            if (_lock != null)
            {
                try { _lock.Dispose(); } catch (Exception) { }
                _lock = null;
            }
            if (!Keep && !string.IsNullOrEmpty(Dir))
            {
                try { Directory.Delete(Dir, true); } catch (Exception) { }
            }
        }
    }
}
