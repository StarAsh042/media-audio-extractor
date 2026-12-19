using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace MediaAudioExtractor
{
    /// <summary>统一启动外部进程、读取 stdout/stderr、取消时终止进程树。</summary>
    internal static class ProcessRunner
    {
        public static int Run(string exe, string args, CancellationToken token,
                              Action<string> onOutput, Action<string> onError)
        {
            return Run(exe, args, token, onOutput, onError, 0);
        }

        /// <summary>
        /// 运行外部进程；timeoutMs &gt; 0 时超过该毫秒数终止并返回 -1。
        /// 取消统一抛 OperationCanceledException。
        /// </summary>
        public static int Run(string exe, string args, CancellationToken token,
                              Action<string> onOutput, Action<string> onError, int timeoutMs)
        {
            if (token.IsCancellationRequested) { throw new OperationCanceledException(token); }

            string name = Path.GetFileName(exe);
            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            using (Process p = new Process())
            {
                p.StartInfo = psi;
                DataReceivedEventHandler outHandler = delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null || onOutput == null) { return; }
                    try { onOutput(e.Data); } catch (Exception) { }
                };
                DataReceivedEventHandler errHandler = delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null || onError == null) { return; }
                    try { onError(e.Data); } catch (Exception) { }
                };
                p.OutputDataReceived += outHandler;
                p.ErrorDataReceived += errHandler;

                try
                {
                    p.Start();
                }
                catch (Exception ex)
                {
                    if (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
                    if (onError != null) { try { onError("调用 " + name + " 失败：" + ex.Message); } catch (Exception) { } }
                    return -1;
                }

                using (token.Register(delegate { QueueKill(p); }))
                {
                    try
                    {
                        p.BeginOutputReadLine();
                        p.BeginErrorReadLine();
                        if (timeoutMs > 0)
                        {
                            if (!p.WaitForExit(timeoutMs))
                            {
                                if (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
                                KillTree(p);
                                try { p.WaitForExit(3000); } catch (Exception) { }
                                if (onError != null)
                                {
                                    try { onError("调用 " + name + " 超时（" + (timeoutMs / 1000.0).ToString("0.#") + " 秒）"); }
                                    catch (Exception) { }
                                }
                                return -1;
                            }
                            // 参数版 WaitForExit 不保证异步输出回调已结束，再调用无参版等它们收尾
                            p.WaitForExit();
                        }
                        else
                        {
                            p.WaitForExit();
                        }
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        if (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
                        if (onError != null)
                        {
                            try { onError("读取 " + name + " 输出失败：" + ex.Message); } catch (Exception) { }
                        }
                        return -1;
                    }
                    if (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
                    return p.ExitCode;
                }
            }
        }

        private static void QueueKill(Process p)
        {
            KillTreeAsync(p);
        }

        /// <summary>在后台线程终止进程树，避免在 UI 线程的 Cancel() 调用里阻塞。</summary>
        public static void KillTreeAsync(Process p)
        {
            if (p == null) { return; }
            ThreadPool.QueueUserWorkItem(delegate { KillTree(p); });
        }

        /// <summary>终止整个进程树；只在 Start 成功后调用，避免杀错 PID。</summary>
        public static void KillTree(Process p)
        {
            if (p == null) { return; }
            try
            {
                if (p.HasExited) { return; }
                ProcessStartInfo psi = new ProcessStartInfo("taskkill", "/PID " + p.Id + " /T /F");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process k = Process.Start(psi))
                {
                    if (k != null)
                    {
                        try { k.WaitForExit(3000); } catch (Exception) { }
                    }
                }
            }
            catch (Exception)
            {
                try { if (!p.HasExited) { p.Kill(); } } catch (Exception) { }
            }
        }
    }
}
