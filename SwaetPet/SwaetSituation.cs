using System;
using System.Linq;

namespace SwaetPet
{
    /// <summary>玩家此刻在哪一类界面。</summary>
    public enum PlayerActivity
    {
        Unknown,
        Menu,
        SongSelect,
        Playing,
        Results,
        Editor,
        Other,
    }

    /// <summary>
    /// **此刻场景变量**（2026-11-07，不在界面上显示）。
    ///
    /// 用户反馈（截图）：她正和主人聊「pp 图」的概念，屏幕里却突然冒出一句
    /// 「中间这段挺密的，你手还跟得上，acc 没掉……」—— 单看这句没错，
    /// 但它**不是这个话头该接的**。以前的判断只有「话题锁」（主人自己的事才锁），
    /// 游戏话题里她照样会被打图事件打断。
    ///
    /// 这里补一个**统一的、只在代码里用的场景变量**：
    ///   • 玩家在干什么：主菜单 / 选歌 / 打图 / 结算 / 编辑器；
    ///   • 你们是不是正在聊：他最后一句是多久前、最近几轮、话题、这句是不是问句；
    ///   • 现在该不该主动开口：聊天没结束时，自动评论和主动搭话都先停。
    ///
    /// ⚠️ 它只负责**判断和提示**，不直接生成台词；也不显示在侧边栏。
    /// ⚠️ 纯函数入口 <see cref="Capture"/> 方便单测，不依赖游戏实例。
    /// </summary>
    public static class SwaetSituation
    {
        /// <summary>他最后一句在这段时间内 → 视为「还在聊」。</summary>
        public const long ConversationWindowMs = 45_000;

        /// <summary>最近几轮按这个窗口算（只用于描述，不参与硬判断）。</summary>
        private const long RecentTurnsWindowMs = 120_000;

        public sealed class Snapshot
        {
            public PlayerActivity Activity = PlayerActivity.Unknown;
            public string ScreenLabel = "";
            public bool InGameplay;
            public double PlaySeconds;

            public bool ConversationActive;
            public double SecondsSinceUser = -1;
            public double SecondsSinceSwaet = -1;
            public int RecentUserTurns;
            public string Topic = "";
            public string Intent = "";
            public bool LastUserWasQuestion;

            /// <summary>给日志看的一行。</summary>
            public string LogLine()
                => $"{ActivityText()}/{(ConversationActive ? "聊天中" : "安静")}"
                   + (SecondsSinceUser >= 0 ? $"/他{SecondsSinceUser:F0}s前说过话" : "");

            public string ActivityText()
            {
                string where = Activity switch
                {
                    PlayerActivity.Menu => "在主菜单",
                    PlayerActivity.SongSelect => "在选歌",
                    PlayerActivity.Playing => "正在打图",
                    PlayerActivity.Results => "在看结算",
                    PlayerActivity.Editor => "在编辑器",
                    PlayerActivity.Other => "在别的界面",
                    _ => "不知道在哪个界面",
                };

                if (Activity == PlayerActivity.Playing && PlaySeconds > 0)
                    where += $"（打到第 {PlaySeconds:F0} 秒）";

                return where;
            }

            /// <summary>拼进 system 的「此刻场景」；不显示在界面上。</summary>
            public string DescribeForPrompt(bool proactive)
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("【此刻场景（只用来决定怎么接，不要念出来）】");
                sb.AppendLine("- 他：" + ActivityText() + "。");

                if (ConversationActive)
                {
                    sb.AppendLine($"- 对话：{AgoText(SecondsSinceUser)}他还在跟你说话"
                                  + (RecentUserTurns > 1 ? $"（最近两分钟聊了 {RecentUserTurns} 轮）" : "")
                                  + (Topic.Length > 0 ? $"，话题是「{Topic}」" : "") + "。");
                }
                else if (SecondsSinceUser >= 0)
                {
                    sb.AppendLine($"- 对话：{AgoText(SecondsSinceUser)}他跟你说了最后一句，之后没再开口。");
                }
                else
                {
                    sb.AppendLine("- 对话：你们还没开始聊。");
                }

                if (proactive)
                {
                    sb.AppendLine(ConversationActive
                        ? "- 现在：**不适合主动插嘴**。他还在跟你说话，先等他把这一轮说完。"
                        : "- 现在：可以开口，但只说一件你**真的注意到**的事；没有值得说的就不说，别为了开口硬找一句。");
                }
                else
                {
                    sb.AppendLine(ConversationActive
                        ? "- 现在：**先接他这句话**。不要主动评价这一局、不要报数据，除非他问。"
                        : "- 现在：他没在跟你说话；不用硬找话题，也别把这一局的数据主动念出来。");
                }

                return sb.ToString().TrimEnd();
            }

            /// <summary>这条自动评论现在该不该压住。</summary>
            public bool ShouldHoldAutoComment(string? sceneType, bool interactive, out string reason)
            {
                reason = "";

                if (interactive || !ConversationActive)
                    return false;

                reason = $"{AgoText(SecondsSinceUser)}他还在跟你说话（这一轮没聊完）";
                return true;
            }
        }

        /// <summary>纯函数：给测试和日志用，不依赖游戏实例。</summary>
        public static Snapshot Capture(SwaetMemory? memory, bool inGameplay, string? screenLabel,
                                       long nowMs, double playSeconds = 0)
        {
            var s = new Snapshot
            {
                InGameplay = inGameplay,
                ScreenLabel = screenLabel ?? "",
                PlaySeconds = Math.Max(0, playSeconds),
                Activity = ActivityOf(inGameplay, screenLabel),
            };

            var chat = memory?.History
                              .Where(m => !m.IsScene && !string.IsNullOrWhiteSpace(m.Content))
                              .ToList()
                       ?? new System.Collections.Generic.List<ChatMessage>();

            ChatMessage? lastUser = chat.LastOrDefault(m => m.IsUser);
            ChatMessage? lastSwaet = chat.LastOrDefault(m => !m.IsUser);

            if (lastUser != null && lastUser.AtMs > 0)
            {
                s.SecondsSinceUser = Math.Max(0, (nowMs - lastUser.AtMs) / 1000.0);
                s.LastUserWasQuestion = LooksLikeQuestion(lastUser.Content);
                s.Intent = SwaetDialogueState.From(lastUser.Content, inGameplay).IntentTag;
            }

            if (lastSwaet != null && lastSwaet.AtMs > 0)
                s.SecondsSinceSwaet = Math.Max(0, (nowMs - lastSwaet.AtMs) / 1000.0);

            s.RecentUserTurns = chat.Count(m => m.IsUser && m.AtMs > 0
                                                && nowMs - m.AtMs <= RecentTurnsWindowMs);

            s.ConversationActive = s.SecondsSinceUser >= 0
                                   && s.SecondsSinceUser * 1000 <= ConversationWindowMs;

            s.Topic = SwaetTopic.Locked ? "主人的事" : SwaetContext.TopicOf(memory);

            return s;
        }

        private static Snapshot? cached;
        private static long cachedAt;

        /// <summary>运行时读取：活动状态 / 现实时间 / 记忆里的对话时间。</summary>
        public static Snapshot Current()
        {
            long now = DateTimeOffset.Now.ToUnixTimeMilliseconds();

            // 每帧都会问一次「他还在聊吗」；500ms 的缓存足够，也避免每帧扫历史。
            if (cached != null && now - cachedAt < 500)
                return cached;

            cached = CaptureCurrent(now, SwaetPlugin.Instance?.Memory);
            cachedAt = now;
            return cached;
        }

        /// <summary>
        /// 用**指定的记忆**判断（而不是全局 <see cref="SwaetPlugin.Instance"/>）——
        /// PromptDump / 单测会传入自己加载的 memory；活动状态仍取当前游戏。
        /// </summary>
        private static Snapshot CaptureCurrent(long now, SwaetMemory? memory)
        {
            var watcher = SwaetPlugin.Instance?.Watcher;

            bool inGameplay = watcher?.InGameplay == true;

            double playSeconds = 0;

            try
            {
                playSeconds = watcher?.LivePlaySeconds ?? 0;
            }
            catch
            {
                // 读不到就算了
            }

            return Capture(memory, inGameplay, SwaetSenses.CurrentScreenLabel, now, playSeconds);
        }

        /// <summary>测试 / 刚发完一句话时清掉缓存，下一次立刻重新判断。</summary>
        public static void Invalidate()
        {
            cached = null;
            cachedAt = 0;
        }

        public static bool ConversationActive() => Current().ConversationActive;

        public static string DescribeForPrompt(bool proactive, SwaetMemory? memory = null)
            => (memory == null ? Current() : CaptureCurrent(DateTimeOffset.Now.ToUnixTimeMilliseconds(), memory))
               .DescribeForPrompt(proactive);

        public static bool ShouldHoldAutoComment(string? sceneType, out string reason)
            => Current().ShouldHoldAutoComment(sceneType, interactive: false, out reason);

        private static PlayerActivity ActivityOf(bool inGameplay, string? screenLabel)
        {
            if (inGameplay)
                return PlayerActivity.Playing;

            string label = screenLabel ?? "";

            return label switch
            {
                "打图中" => PlayerActivity.Playing,
                "选歌界面" => PlayerActivity.SongSelect,
                "主菜单" => PlayerActivity.Menu,
                "结算界面" => PlayerActivity.Results,
                "编辑器" => PlayerActivity.Editor,
                "" => PlayerActivity.Unknown,
                _ => PlayerActivity.Other,
            };
        }

        private static bool LooksLikeQuestion(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            string t = text!.Trim();

            if (t.Contains('?') || t.Contains('？'))
                return true;

            foreach (string tail in new[] { "吗", "呢", "吧", "么", "咋", "什么", "为什么", "怎么", "哪", "多少", "几" })
            {
                if (t.Contains(tail, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static string AgoText(double seconds)
        {
            if (seconds < 0)
                return "";

            if (seconds < 10)
                return "刚刚";

            if (seconds < 60)
                return $"{(int)seconds} 秒前";

            return $"{(int)(seconds / 60)} 分钟前";
        }
    }
}
