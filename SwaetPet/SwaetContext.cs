using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// **上下文账本**（用户 2026-10-24：「她的上下文能力还是不够强，加强上下文结合能力」）。
    ///
    /// 前面已经有 <see cref="SwaetContinuity"/>（上一两句原话 + 她做过的事）和
    /// <see cref="SwaetMemory.CurrentTopicBlock"/>（最近四句逐字）。那些解决的是"接不接得上"，
    /// 这里解决的是**更需要推理的那一层**：
    ///
    ///   ① **谁说过什么、先后顺序**：她问了他一句、他有没有回答 —— 没答就别当他已经答了；
    ///   ② **他这几轮亲口说过的状态**：饭吃了没、睡没睡、在不在打图 —— 只认他原话，绝不替他补；
    ///   ③ **他纠正过她什么**：「我让你推荐 rf10，你给我推荐 rf3？」这种要记住，下一句别再犯；
    ///   ④ **她自己反复念叨的事**：同一个话题问过两遍，第三句就别再提（评论里尤其明显）；
    ///   ⑤ **指代**：「这个 / 那个 / 刚才 / 第一个」先指上面刚出现的东西；
    ///   ⑥ **她刚推荐过的图**：他说「第二个 / 就它」时按那份顺序对上，不许重新乱推荐。
    ///
    /// ⚠️ 这些全是**从记忆里推导出来的**，不额外花接口、也不写盘；推导不出来就整段不出现
    /// （宁可少说，也不替主人补他没说过的事）。
    /// ⚠️ 写进 prompt 的话不出现阿拉伯数字：时间用「三分钟前」，次数用「两遍」——
    /// 否则数字闸门会把它们当成"她可以说的数"。
    /// </summary>
    public static class SwaetContext
    {
        private const long minute = 60_000L;

        /// <summary>她刚推荐过的图（按顺序，最多三张）——给「第二个 / 就它」用。</summary>
        private static string recommendNames = "";
        private static long recommendAt;

        /// <summary>话题词表。顺序就是判定优先级（吃饭 > 睡觉 > 心情 > 工作 > 谱面 > 插件）。</summary>
        private static readonly (string Topic, string[] Words)[] topicRules =
        {
            ("吃饭", new[] { "吃", "饭", "饿", "外卖", "食堂", "泡面", "宵夜", "零食",
                            "煎饼", "面条", "米饭", "早餐", "午餐", "晚餐", "奶茶", "咖啡", "火锅", "烧烤" }),
            ("睡觉", new[] { "睡", "困", "熬夜", "起床", "失眠" }),
            ("心情", new[] { "烦", "难受", "不开心", "紧张", "怕", "慌", "压力", "郁闷", "累" }),
            ("关系", new[] { "喜欢", "不喜欢", "爱我", "想我", "讨厌", "关系", "朋友", "陪我", "粘" }),
            ("工作学习", new[] { "上班", "工作", "加班", "学校", "上课", "作业", "考试", "复习", "论文", "面试" }),
            ("音乐", new[] { "歌", "歌曲", "曲子", "音乐", "歌手", "专辑", "唱", "一首", "哪首", "artist", "song", "vocal" }),
            ("谱面", new[] { "谱", "打图", "开图", "选歌", "星数", "难度", "键型", "连击", "准度", "成绩", "推荐", "miss", "pp", "farm", "choke" }),
            ("插件", new[] { "插件", "更新", "代码", "修好", "ai", "dsh", "功能" }),
        };

        /// <summary>会"念叨"的三类事（做饭式的关心 / 催睡 / 念数据）。</summary>
        private static readonly string[] careTopics = { "吃饭", "睡觉", "谱面数据" };

        private static readonly string[] correctionMarks =
        {
            "我让你", "我是说", "我说的是", "你搞错", "你听错", "你理解错", "不是让你", "谁让你",
            "我说过了", "我明明说", "你怎么又", "不是这个意思", "你记错",
        };

        // ==================== 对外：推荐过哪几张 ====================

        /// <summary>记下她这一轮推荐给主人的图（按候选顺序）。</summary>
        public static void SetLastRecommendation(IEnumerable<string> names)
        {
            var list = names.Where(n => !string.IsNullOrWhiteSpace(n))
                            .Select(n => n.Trim())
                            .Take(3)
                            .ToList();

            if (list.Count == 0)
                return;

            recommendNames = string.Join("｜", list);
            recommendAt = Environment.TickCount64;
        }

        /// <summary>测试用：清掉"刚推荐过"。</summary>
        public static void Reset()
        {
            recommendNames = "";
            recommendAt = 0;
        }

        // ==================== 对外：话题 ====================

        /// <summary>他此刻在聊哪一类事（吃饭 / 睡觉 / 心情 / 工作学习 / 谱面 / 插件 / 空）。</summary>
        public static string TopicOf(SwaetMemory? memory, int maxAgeMinutes = 45)
        {
            if (memory == null)
                return "";

            long now = NowMs();

            for (int i = memory.History.Count - 1; i >= 0; i--)
            {
                var m = memory.History[i];

                if (m.IsScene || !m.IsUser || string.IsNullOrWhiteSpace(m.Content))
                    continue;

                if (m.AtMs > 0 && now - m.AtMs > Math.Max(1, maxAgeMinutes) * minute)
                    continue;

                string t = TopicOfText(m.Content);

                if (t.Length > 0)
                    return t;
            }

            return "";
        }

        /// <summary>给一句话归类（纯函数，测试可直接调）。</summary>
        public static string TopicOfText(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "";

            string t = text!;

            foreach (var (topic, words) in topicRules)
            {
                foreach (string w in words)
                {
                    if (t.Contains(w, StringComparison.OrdinalIgnoreCase))
                        return topic;
                }
            }

            return "";
        }

        /// <summary>
        /// 「现在是下午，他还没吃饭」这类**日常材料**（用户 2026-10-24 第 2 条：
        /// 打图时也能聊日常）。只用他真说过的状态，不猜；没有状态就只说时间。
        /// </summary>
        public static string DailyNote(SwaetMemory? memory)
        {
            int hour = DateTime.Now.Hour;

            string time = hour switch
            {
                < 5 => "凌晨",
                < 9 => "早上",
                < 12 => "上午",
                < 14 => "中午",
                < 18 => "下午",
                < 22 => "晚上",
                _ => "夜里",
            };

            string state = "";

            if (memory != null)
            {
                long now = NowMs();

                for (int i = memory.History.Count - 1; i >= 0 && state.Length == 0; i--)
                {
                    var m = memory.History[i];

                    if (!m.IsUser || m.IsScene || string.IsNullOrWhiteSpace(m.Content))
                        continue;

                    if (m.AtMs > 0 && now - m.AtMs > 240 * minute)
                        break;

                    if (m.Content.Contains("还没吃", StringComparison.Ordinal)
                        || m.Content.Contains("没吃饭", StringComparison.Ordinal)
                        || m.Content.Contains("不饿", StringComparison.Ordinal))
                        state = "他还没吃饭";
                    else if (m.Content.Contains("吃了", StringComparison.Ordinal)
                             || m.Content.Contains("吃饱", StringComparison.Ordinal))
                        state = "他已经吃过了";

                    if (state.Length == 0
                        && (m.Content.Contains("困", StringComparison.Ordinal)
                            || m.Content.Contains("熬夜", StringComparison.Ordinal)
                            || m.Content.Contains("没睡", StringComparison.Ordinal)))
                        state = "他有点困";
                }
            }

            return state.Length > 0 ? $"（现在是{time}，{state}）" : $"（现在是{time}）";
        }

        /// <summary>这句话里有没有提到这一类事。</summary>
        public static bool MentionsTopic(string? text, string? topic)
        {
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(topic))
                return false;

            // 「打图」是要求那边用的说法，话题表里叫「谱面」——两个名字指同一类事。
            if (topic == "打图")
                topic = "谱面";

            if (topic == "谱面数据")
                return careWords("谱面数据").Any(w => text!.Contains(w, StringComparison.OrdinalIgnoreCase));

            foreach (var (name, words) in topicRules)
            {
                if (name != topic)
                    continue;

                return words.Any(w => text!.Contains(w, StringComparison.OrdinalIgnoreCase));
            }

            return false;
        }

        // ==================== 对外：上下文账本 ====================

        /// <summary>
        /// 拼进 system 的【上下文账本】。没有可推导的内容就返回空串。
        /// </summary>
        /// <param name="currentText">他这一句（用来判断"是不是他又自己提起了这件事"）。</param>
        public static string Build(SwaetMemory? memory, string? currentText = null)
        {
            if (memory == null || memory.History.Count == 0)
                return "";

            var chat = memory.History.Where(m => !m.IsScene && !string.IsNullOrWhiteSpace(m.Content)).ToList();

            if (chat.Count == 0)
                return "";

            long now = NowMs();
            var sb = new StringBuilder();

            // ① 此刻聊的是哪一类事
            string topic = TopicOfText(LastUserText(chat, now, 45 * minute));

            if (topic.Length > 0)
                sb.AppendLine($"- 你们现在聊的是**{topic}**；接着这个说，别突然跳到别的事上。");

            // ② 他刚把话题掐掉（"先别说这个了"）——这句不是叫她闭嘴，是**换话题**
            if (SwaetRequest.IsTopicDismissal(LastUserText(chat, now, 5 * minute)))
                sb.AppendLine("- 他刚说**不想聊刚才那件事了** —— 别再提它、别再追问，顺着他新说的话往下接。");

            // ③ 她问了他、他还没答（别当他已经答了）
            var open = LastOpenQuestion(chat, now);

            if (open != null)
            {
                sb.AppendLine($"- 你问过他「{Quote(open.Content, 26)}」（{Ago(open.AtMs, now)}）——"
                              + "他**还没回答**。别当他已经答了，也别追着再问一遍。");
            }

            // ④ 他亲口说过的状态（只认原话）
            foreach (string line in States(chat, now))
                sb.AppendLine(line);

            // ⑤ 他纠正过她的事
            foreach (string line in Corrections(chat, now))
                sb.AppendLine(line);

            // ⑥ 她已经反复提过的事
            foreach (string line in AlreadySaid(chat, now, currentText))
                sb.AppendLine(line);

            // ⑦ 指代 / 她刚推荐过的图
            AppendReference(sb, now, currentText);

            if (sb.Length == 0)
                return "";

            return "【上下文账本（先对清楚谁说过什么，再开口）】\n"
                   + sb.ToString().TrimEnd() + "\n"
                   + "⚠️ 只有标「主人」的才是他说的；**你自己主动开口 / 打图评论不算他的话** —— "
                   + "别拿它当「他刚才在说 X」。\n"
                   + "⚠️ 上面都是**你俩真说过的话**；他没说过的事，一个字都不许替他补。\n"
                   + "⚠️ 先接住他**这一句**；旧事只在他问起时才算数。";
        }

        // ==================== 对外：别把没发生过的事说成"他说过 / 我说过" ====================

        private static readonly string[] hisClaimMarks =
        {
            "你说过", "你说的是", "你刚才说", "你刚刚说", "你之前说", "你不是说", "你明明说",
        };

        private static readonly string[] herClaimMarks =
        {
            "我说过", "我说的是", "我刚才说", "我刚刚说", "我明明说", "我说你别", "我说你",
        };

        /// <summary>
        /// 她这句话是不是在**替主人回忆**（"你说过…"）或**替自己回忆**（"我说过…"），
        /// 而那句原话在最近几轮里**根本找不到**。
        ///
        /// 真机 2026-10-24 17:18：她主动说了句「打了个哈欠 / 别一直坐着」，主人回「不能浪费时间」，
        /// 她接「睡觉怎么算浪费时间」；主人问「我什么时候说到睡觉了」，
        /// 她又说「就刚才啊，**我说你别硬撑**，你没接话」——把自己的主动评论升级成"他说过的话"。
        /// 这不是记性差，是**角色归属错了**；光靠提示词拦不住，得有代码兜底。
        /// </summary>
        public static string? ClaimIssue(string? reply, SwaetMemory? memory, string? currentText = null)
        {
            if (string.IsNullOrWhiteSpace(reply) || memory == null)
                return null;

            string hisBlob = claimSource(memory, userSide: true, currentText);
            string herBlob = claimSource(memory, userSide: false, null);

            foreach (string mark in hisClaimMarks)
            {
                string? claim = clauseAfter(reply!, mark);

                if (claim != null && !AppearsIn(claim, hisBlob))
                    return $"你说他「{Short(claim, 16)}」过，但他这几轮**没说过**这句话";
            }

            foreach (string mark in herClaimMarks)
            {
                string? claim = clauseAfter(reply!, mark);

                if (claim != null && !AppearsIn(claim, herBlob))
                    return $"你说自己「{Short(claim, 16)}」过，但你刚才**没说过**这句话";
            }

            return null;
        }

        public static string ClaimReminderBlock(string reason)
            => "【⚠️ 你把没发生的事说成「他说过 / 我说过」】" + reason
               + "\n别硬撑：要么**问一句**（「你刚才有说过…吗」），要么照实说「是我自己瞎想的 / 我听岔了」；"
               + "**不许**再把那句「你说过 / 我说过」复述一遍。";

        /// <summary>取最近几轮的原话（只收真聊天；他那一侧要排除"正在问的这句"）。</summary>
        private static string claimSource(SwaetMemory memory, bool userSide, string? currentText)
        {
            var sb = new StringBuilder();
            long now = NowMs();
            int taken = 0;

            for (int i = memory.History.Count - 1; i >= 0 && taken < 8; i--)
            {
                var m = memory.History[i];

                if (string.IsNullOrWhiteSpace(m.Content))
                    continue;

                if (userSide)
                {
                    if (!m.IsUser || m.IsScene)
                        continue;

                    // 当前这句是他**在否认/追问**，不能拿来给她"他说过"背书
                    if (!string.IsNullOrWhiteSpace(currentText)
                        && string.Equals(m.Content.Trim(), currentText!.Trim(), StringComparison.Ordinal))
                        continue;
                }
                else
                {
                    if (m.IsUser)
                        continue;
                }

                if (m.AtMs > 0 && now - m.AtMs > 120 * minute)
                    continue;

                sb.Append(normalise(m.Content));
                taken++;
            }

            return sb.ToString();
        }

        private static string? clauseAfter(string reply, string mark)
        {
            int at = reply.IndexOf(mark, StringComparison.Ordinal);

            if (at < 0)
                return null;

            string rest = reply[(at + mark.Length)..];
            rest = rest.TrimStart(' ', '的', '了', '过', '要', '你', '我', '他', '就', '是', '说', '：', '，', '、');

            int end = rest.IndexOfAny(new[] { '，', '。', '！', '？', '!', '?', '、', '；', '\n', '…' });

            if (end >= 0)
                rest = rest[..end];

            rest = Regex.Replace(rest, @"[^\p{L}\p{N}]", "");

            return rest.Length >= 3 ? rest : null;
        }

        private static bool AppearsIn(string claim, string blob)
        {
            if (blob.Length == 0)
                return false;

            if (blob.Contains(claim, StringComparison.Ordinal))
                return true;

            // 允许"他说过要早点睡"和原话"早点睡吧"这种轻微差异：取四字片段核对。
            for (int i = 0; i + 4 <= claim.Length; i++)
            {
                if (blob.Contains(claim.Substring(i, 4), StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static string normalise(string s)
        {
            var sb = new StringBuilder(s.Length);

            foreach (char c in s)
            {
                if (char.IsLetterOrDigit(c))
                    sb.Append(c);
            }

            return sb.ToString();
        }


        // ==================== 对外：别反复念叨 ====================

        /// <summary>
        /// 她这句话是不是**又在说同一件已经说过两遍的事**。
        /// 返回 null = 没问题；否则返回一句理由（让聊天重说 / 让评论这次干脆别说）。
        /// </summary>
        public static string? RepeatIssue(string? reply, SwaetMemory? memory, string? userText = null)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return null;

            string topic = CareTopicOf(reply);

            if (topic.Length == 0)
                return null;

            // 他刚说过"别再催吃饭" —— 不管他这句提没提"吃"，都不许再催
            // （除非他这句**自己就在问**吃饭的事：那是他起的头，她接一嘴不算催）
            string noAskTopic = SwaetRequest.NoAskTopic();

            if (noAskTopic.Length > 0 && MentionsTopic(reply, noAskTopic) && !IsAskingAbout(userText, noAskTopic))
                return $"他刚说过别再催「{noAskTopic}」的事，你这句话又在提";

            // 是他自己提起这件事的 → 她接一嘴不算念叨。
            // ⚠️ 这里要用 careWords 的宽口径，不能只用话题词表：真机实测
            //    「路上买了个煎饼」→ 她问「煎饼当晚饭啊」→ 他答「还行，就是有点凉」，
            //    话题词表认不出「有点凉」，于是把她的正常接话误判成第三次催饭。
            if (MentionsTopic(userText, topic) || CareMatch(userText, topic))
                return null;

            if (memory == null)
                return null;

            long now = NowMs();
            int count = 0;
            string last = "";

            for (int i = memory.History.Count - 1; i >= 0 && count < 2; i--)
            {
                var m = memory.History[i];

                if (m.IsUser || string.IsNullOrWhiteSpace(m.Content))
                    continue;

                // 打图评论里的"难度/星数"不算念叨数据；但吃饭/睡觉的关心**评论也要算** ——
                // 真机 17:46 / 17:48 / 18:00 三次催饭，前两次都是评论，只数聊天会漏。
                if (m.IsScene && topic == "谱面数据")
                    continue;

                if (m.AtMs > 0 && now - m.AtMs > 20 * minute)
                    continue;

                if (CareMatch(m.Content, topic))
                {
                    count++;
                    last = m.Content;
                }
            }

            if (count < 2)
                return null;

            // 只是"又提一句"还能忍；又在追问 / 催，就是真念叨了
            if (!IsQuestion(reply) && !IsUrging(reply))
                return null;

            string quote = Short(last, 18);

            return $"「{topic}」你已经提过{SwaetLength.Cn(count)}遍了（上一句是「{quote}」），"
                   + "他既没接、也没让你再问";
        }

        /// <summary>给"重说"用的提醒（聊天走这条路；评论直接闭嘴，见 SwaetBrain.Comment）。</summary>
        public static string ReminderBlock(string reason)
            => "【⚠️ 你这句又在说同一件事】" + reason
               + "\n换一句：接他**这一句**，或者说点别的；**别再提这件事**，也别解释自己为什么又提。";

        // ==================== 内部：聊天消息 ====================

        private static string LastUserText(List<ChatMessage> chat, long now, long maxAgeMs)
        {
            for (int i = chat.Count - 1; i >= 0; i--)
            {
                var m = chat[i];

                if (!m.IsUser || string.IsNullOrWhiteSpace(m.Content))
                    continue;

                if (m.AtMs > 0 && now - m.AtMs > maxAgeMs)
                    return "";

                return m.Content.Trim();
            }

            return "";
        }

        private static ChatMessage? LastOpenQuestion(List<ChatMessage> chat, long now)
        {
            int lastHer = -1;

            for (int i = chat.Count - 1; i >= 0; i--)
            {
                if (!chat[i].IsUser && !string.IsNullOrWhiteSpace(chat[i].Content))
                {
                    lastHer = i;
                    break;
                }
            }

            if (lastHer < 0)
                return null;

            var her = chat[lastHer];

            if (her.AtMs > 0 && now - her.AtMs > 30 * minute)
                return null;

            // 她问完之后他说过话 → 已经答过了
            for (int i = lastHer + 1; i < chat.Count; i++)
            {
                if (chat[i].IsUser && !string.IsNullOrWhiteSpace(chat[i].Content))
                    return null;
            }

            return IsQuestion(her.Content) ? her : null;
        }

        // ==================== 内部：他这几轮的状态 ====================

        private static IEnumerable<string> States(List<ChatMessage> chat, long now)
        {
            var rules = new (string[] Neg, string[] Pos, string NegText, string PosText)[]
            {
                (new[] { "没吃", "还没吃", "不饿", "不急着吃", "不想吃", "吃不下", "待会吃", "等会吃", "晚点吃" },
                 new[] { "吃了", "吃过了", "吃饱", "吃完了", "刚吃" },
                 "饭还没吃", "已经吃过了"),
                (new[] { "没睡", "睡不着", "熬夜", "没睡好", "睡不够", "好困" },
                 new[] { "睡了", "睡够了", "睡醒", "睡了一觉", "睡饱" },
                 "还没睡好", "睡过了"),
                (new[] { "先不打", "不打了", "不玩", "歇会", "休息", "暂时不" },
                 new[] { "在打", "开图", "来一把", "打一把" },
                 "暂时不打图", "在打图"),
            };

            var lines = new List<string>();
            long maxAge = 180 * minute;

            // 他刚说过「别再催吃饭」→ 账本里就别再摆「饭还没吃」，否则前后两段互相打架：
            // 一段说"他还没吃"，另一段说"别再提吃饭"，模型只能二选一（真机容易选错）。
            string banned = SwaetRequest.NoAskTopic();

            foreach (var (neg, pos, negText, posText) in rules)
            {
                if (banned.Length > 0 && MentionsTopic(negText + posText, banned))
                    continue;

                ChatMessage? hit = null;
                bool isPos = false;

                for (int i = chat.Count - 1; i >= 0; i--)
                {
                    var m = chat[i];

                    if (!m.IsUser || string.IsNullOrWhiteSpace(m.Content))
                        continue;

                    if (m.AtMs > 0 && now - m.AtMs > maxAge)
                        break;

                    // 「不急着吃，你别催了」是**他对她的要求**，不是"他现在什么状态" ——
                    // 拿它当状态引语会很怪（"饭还没吃（他说：你别催了）"）。往前找那句真正的状态。
                    if (m.Content.Contains("别催", StringComparison.Ordinal)
                        || m.Content.Contains("别问", StringComparison.Ordinal))
                        continue;

                    if (neg.Any(w => m.Content.Contains(w, StringComparison.Ordinal)))
                    {
                        hit = m;
                        isPos = false;
                        break;
                    }

                    if (pos.Any(w => m.Content.Contains(w, StringComparison.Ordinal)))
                    {
                        hit = m;
                        isPos = true;
                        break;
                    }
                }

                if (hit != null)
                    lines.Add($"- 他现在的状态：**{(isPos ? posText : negText)}**"
                              + $"（{Ago(hit.AtMs, now)}他说「{Quote(hit.Content, 22)}」）。");
            }

            return lines.Take(3).ToList();
        }

        // ==================== 内部：他纠正过什么 ====================

        private static IEnumerable<string> Corrections(List<ChatMessage> chat, long now)
        {
            var lines = new List<string>();
            long maxAge = 180 * minute;

            for (int i = chat.Count - 1; i >= 0 && lines.Count < 2; i--)
            {
                var m = chat[i];

                if (!m.IsUser || string.IsNullOrWhiteSpace(m.Content))
                    continue;

                if (m.AtMs > 0 && now - m.AtMs > maxAge)
                    break;

                if (m.Content.Length < 4)
                    continue;

                if (!correctionMarks.Any(w => m.Content.Contains(w, StringComparison.Ordinal)))
                    continue;

                lines.Add($"- 他纠正过你：「{Quote(m.Content, 30)}」—— 这一轮**别再犯同一个错**。");
            }

            return lines;
        }

        // ==================== 内部：她已经反复提过什么 ====================

        private static IEnumerable<string> AlreadySaid(List<ChatMessage> chat, long now, string? currentText)
        {
            var lines = new List<string>();
            long maxAge = 20 * minute;

            foreach (string topic in careTopics)
            {
                // 他自己这会儿就在问这件事 → 她接一嘴不算念叨
                if (IsAskingAbout(currentText, topic))
                    continue;

                int count = 0;
                string last = "";

                for (int i = chat.Count - 1; i >= 0; i--)
                {
                    var m = chat[i];

                    if (m.IsUser || m.IsScene || string.IsNullOrWhiteSpace(m.Content))
                        continue;

                    if (m.AtMs > 0 && now - m.AtMs > maxAge)
                        break;

                    if (CareMatch(m.Content, topic))
                    {
                        count++;
                        last = m.Content;
                    }
                }

                if (count < 2)
                    continue;

                string how = count >= 3 ? "已经提过好几遍了" : "已经提过两遍了";

                lines.Add($"- 「{topic}」你{how}（最近一句是「{Quote(last, 16)}」）——"
                          + "这一句**别再提**；他要说会自己说。");

                if (lines.Count >= 2)
                    break;
            }

            return lines;
        }

        private static bool IsAskingAbout(string? text, string topic)
        {
            if (string.IsNullOrWhiteSpace(text) || !MentionsTopic(text, topic))
                return false;

            return text!.Contains('？') || text.Contains('?') || text.Contains("吗") || text.Contains("呢")
                   || text.Contains("什么") || text.Contains("哪") || text.Contains("多少") || text.Contains("怎么");
        }

        // ==================== 内部：指代 / 刚推荐过的图 ====================

        private static void AppendReference(StringBuilder sb, long now, string? currentText)
        {
            if (!string.IsNullOrWhiteSpace(currentText)
                && Regex.IsMatch(currentText!, "刚才|那个|这个|它|第[一二三]|就它|就这个|还是|然后|所以"))
            {
                sb.AppendLine("- 他这句里的「这个 / 那个 / 刚才」是**接着上面**说的，别把它当成一件新事。");
            }

            if (recommendAt <= 0 || Environment.TickCount64 - recommendAt > 30 * minute)
                return;

            var names = recommendNames.Split('｜', StringSplitOptions.RemoveEmptyEntries);

            if (names.Length == 0)
                return;

            var numbered = new List<string>();

            for (int i = 0; i < names.Length; i++)
                numbered.Add($"{(i == 0 ? "一" : i == 1 ? "二" : "三")}是「{Short(names[i], 24)}」");

            sb.AppendLine("- 你刚才给他推荐过的图（按顺序）：" + string.Join("，", numbered)
                          + " —— 他说「第一个 / 第二个 / 刚才那张 / 就它」时，先对上这里，别重新乱推荐。");
        }

        // ==================== 工具 ====================

        private static string[] careWords(string topic) => topic switch
        {
            // ★ 2026-10-31：他明明在聊吃的（「路上买了个煎饼」「有点凉」），
            //   旧词表只认「吃 / 饭 / 饿」，认不出煎饼和凉热 → 误判成她在催饭，白重说一次。
            "吃饭" => new[] { "吃", "饭", "饿", "外卖", "食堂", "泡面", "宵夜", "扒两口", "垫垫肚子",
                              "煎饼", "凉了", "有点凉", "热的", "凉的", "零食", "水果" },
            "睡觉" => new[] { "睡", "困", "熬夜", "起床" },
            "谱面数据" => new[] { "星数", "难度", "档位", "键型", "占比" },
            _ => Array.Empty<string>(),
        };

        private static string CareTopicOf(string reply)
        {
            foreach (string topic in careTopics)
            {
                if (careWords(topic).Any(w => reply.Contains(w, StringComparison.Ordinal)))
                    return topic;
            }

            return "";
        }

        private static bool CareMatch(string? text, string topic)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            return careWords(topic).Any(w => text!.Contains(w, StringComparison.Ordinal));
        }

        private static bool IsQuestion(string? text)
            => !string.IsNullOrWhiteSpace(text)
               && (text!.Contains('？') || text.Contains('?') || text.Contains("吗")
                   || text.EndsWith("呢", StringComparison.Ordinal) || text.Contains("要不要")
                   || text.Contains("吃没吃") || text.Contains("有没有") || text.Contains("到底"));

        private static bool IsUrging(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            foreach (string w in new[] { "快去", "先去", "赶紧", "先吃", "该吃", "先睡", "该睡", "别打", "歇会", "早点" })
            {
                if (text!.Contains(w, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static string Short(string? text, int max)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "";

            string t = Regex.Replace(text!.Replace("\n", " ").Trim(), @"^[（(][^）)]*[）)]", "").Trim();

            return t.Length <= max ? t : t[..max] + "…";
        }

        /// <summary>
        /// 引用他/她以前的原话时，把阿拉伯数字换成中文数字 —— 账本在 system 里，
        /// 里面出现的数字会被数字闸门当成"她可以说的数"（例如旧话里的 rf10 / 3.70）。
        /// </summary>
        private static string Quote(string? text, int max) => noDigits(Short(text, max));

        private static string noDigits(string s)
            => Regex.Replace(s, @"\d+", m => int.TryParse(m.Value, out int n) ? SwaetLength.Cn(n) : "");

        private static long NowMs() => DateTimeOffset.Now.ToUnixTimeMilliseconds();

        private static string Ago(long at, long now)
        {
            if (at <= 0)
                return "更早以前";

            long ms = Math.Max(0, now - at);

            if (ms < minute)
                return "刚刚";

            if (ms < 60 * minute)
                return SwaetLength.Cn((int)(ms / minute)) + "分钟前";

            if (ms < 24 * 60 * minute)
                return SwaetLength.Cn((int)(ms / (60 * minute))) + "小时前";

            if (ms < 7 * 24 * 60 * minute)
                return SwaetLength.Cn((int)(ms / (24 * 60 * minute))) + "天前";

            return "更早以前";
        }
    }
}
