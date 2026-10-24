using System;
using System.Runtime.InteropServices;

namespace SwaetPet
{
    /// <summary>
    /// 「osu! 现在是不是在前台」——后台时停掉所有**自动** AI 请求，避免游戏挂在后台还烧 token。
    ///
    /// 判据：前台窗口属于不是本进程 → 后台。
    /// 不依赖 osu.Framework 的窗口对象（那个在插件里拿不到稳定引用），
    /// 也不因为「游戏窗口还看得见」就算前台 —— 主人在看浏览器 / 聊天窗口时，她没必要自言自语。
    ///
    /// ⚠️ 只停**自动**请求：主动评论、读图、滚动摘要、记忆压缩。
    ///    主人主动发起的聊天（`Brain.Chat`）不受影响 —— 那是他明确要她回答。
    /// </summary>
    public static class SwaetPresence
    {
        /// <summary>前台状态缓存：每 750ms 查一次窗口，别每帧都 P/Invoke。</summary>
        private const int cache_ms = 750;

        private static long lastCheck;
        private static bool lastForeground = true;
        private static bool? lastNoted;

        /// <summary>现在前台是不是 osu!。</summary>
        public static bool IsForeground
        {
            get
            {
                long now = Environment.TickCount64;

                if (now - lastCheck >= cache_ms)
                {
                    lastCheck = now;
                    lastForeground = detectForeground();
                }

                return lastForeground;
            }
        }

        public static bool InBackground => !IsForeground;

        /// <summary>
        /// 自动 AI 请求是否应该暂停。
        ///
        /// 只在插件真的挂到游戏上之后才判断（测试 / 纯逻辑环境没有 Game，不应被窗口状态影响）。
        /// </summary>
        public static bool AutoPaused => SwaetPlugin.Instance.Game != null && InBackground;

        /// <summary>
        /// 状态变化时打一次日志，返回现在是否前台。由 <see cref="SwaetIdle"/> 每帧调用。
        /// 初始化时不打「在前台」，只有真的切到后台 / 从后台回来才打。
        /// </summary>
        public static bool Note()
        {
            bool foreground = IsForeground;

            if (lastNoted == false && foreground)
            {
                SwaetLog.Log("[后台] 回到前台 → 恢复自动评论 / 读图 / 摘要 / 记忆压缩");
            }
            else if (lastNoted != false && !foreground)
            {
                SwaetLog.Log("[后台] osu! 不在前台 → 自动评论 / 读图 / 摘要 / 记忆压缩全部暂停"
                             + "（不花 token；主人主动说话照常）");
            }

            lastNoted = foreground;
            return foreground;
        }

        /// <summary>
        /// 前台窗口的进程号是不是自己（抽成纯函数，测试可直接喂）。
        /// 0 表示没取到进程号，交给调用方按「不知道，别乱停」处理。
        /// </summary>
        public static bool IsSameProcess(uint foregroundPid, int ownPid)
            => foregroundPid != 0 && foregroundPid == (uint)ownPid;

        /// <summary>测试用：清掉缓存和状态。</summary>
        public static void ResetForTests()
        {
            lastCheck = 0;
            lastForeground = true;
            lastNoted = null;
        }

        private static bool detectForeground()
        {
            try
            {
                IntPtr hwnd = GetForegroundWindow();

                // 锁屏 / 切换桌面的瞬间可能拿不到前台窗口：当作前台，宁可多说一句也别全停。
                if (hwnd == IntPtr.Zero)
                    return true;

                GetWindowThreadProcessId(hwnd, out uint pid);

                if (pid == 0)
                    return true;

                return IsSameProcess(pid, Environment.ProcessId);
            }
            catch
            {
                // 查不到就当作前台（fail-open）：不能让一个 P/Invoke 失败把她永久静音。
                return true;
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    }
}
