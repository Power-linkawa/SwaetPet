using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// 「她刚才说过什么 / 做过什么」的连续性（用户 2026-10-24 第 3 条）：
    /// 「要实现她的上下文连贯不重复，需要在她回复前识别之前她说的话、做的事，玩家说的话、做的事」。
    ///
    /// 三件事：
    ///   ① **给她的"刚才"块**：上一两句原话 + 她刚做的事（看了屏幕 / 答应了什么 / 查了资料 / 被摸头），
    ///      让她接得上话，也不会假装没听见；
    ///   ② **重复检测**：新回复如果和她最近 3 句**同一个开头**、或**共享一长段原话**、或者只是复述他的原话
    ///      → 返回理由，让她重说一次（代码层兜底，光靠提示词拦不住）；
    ///   ③ **动作日志**：她做过的事也进 prompt —— 否则「你说过要看屏幕」这种追问她就答不上来。
    /// </summary>
    public static class SwaetContinuity
    {
        private sealed class ActionEntry
        {
            public string Text = "";
            public long AtMs;
        }

        private static readonly List<ActionEntry> actions = new();

        /// <summary>最多记几条动作（再多也没人看）。</summary>
        private const int max_actions = 8;

        /// <summary>记一件她刚做的事（看了屏幕 / 答应了要求 / 查了资料 / 换了表情 / 被摸头…）。</summary>
        public static void Note(string action)
        {
            if (string.IsNullOrWhiteSpace(action))
                return;

            actions.Add(new ActionEntry { Text = action.Trim(), AtMs = Environment.TickCount64 });

            if (actions.Count > max_actions)
                actions.RemoveRange(0, actions.Count - max_actions);
        }

        /// <summary>
        /// 拼进 system 的"刚才"块。没有历史就返回空串。
        /// ⚠️ 只放**最近一两句**，别把整段历史搬进来（那会和她记忆里的对话重复）。
        /// </summary>
        public static string BuildBlock(SwaetMemory? memory)
        {
            if (memory == null)
                return "";

            var userLines = new List<string>();
            var herLines = new List<string>();
            string lastUserRaw = "";

            for (int i = memory.History.Count - 1; i >= 0 && (userLines.Count < 2 || herLines.Count < 2); i--)
            {
                var m = memory.History[i];

                if (m.IsScene || string.IsNullOrWhiteSpace(m.Content))
                    continue;

                if (m.IsUser && userLines.Count < 2)
                {
                    if (lastUserRaw.Length == 0)
                        lastUserRaw = m.Content.Trim();

                    userLines.Insert(0, shortLine(m.Content));
                }

                if (!m.IsUser && herLines.Count < 2)
                    herLines.Insert(0, shortLine(SwaetToneGate.Sanitize(m.Content)));
            }

            bool continueFromLast = IsShortAck(lastUserRaw);
            string lastHer = LastHerLine(memory);

            var sb = new StringBuilder();

            if (continueFromLast && lastHer.Length > 0)
            {
                sb.AppendLine("【他在接你上一条】");
                sb.AppendLine($"他刚回的是「{lastUserRaw}」——这是在应你上一句，不是新话题。你上一条说的是：");
                sb.AppendLine($"「{lastHer}」");
                sb.AppendLine("→ 接着这条往下说：你刚才提的方案 / 答应要查要做的 / 让他选的那个选项，"
                              + "现在直接说下一步或进展；不要只回「嗯 / 好」，不要重新开场，也不要反问他「怎么了」。");
                sb.AppendLine();
            }

            if (userLines.Count > 0 || herLines.Count > 0 || actions.Count > 0)
            {
                sb.AppendLine("【接着上面（先接话，别重复）】");

                if (userLines.Count > 0)
                    sb.AppendLine("- 主人刚才说：" + string.Join(" / ", userLines.ConvertAll(l => $"「{l}」")));

                if (herLines.Count > 0)
                    sb.AppendLine("- 你刚才说：" + string.Join(" / ", herLines.ConvertAll(l => $"「{l}」")));

                if (actions.Count > 0)
                {
                    var recent = new List<string>();
                    long now = Environment.TickCount64;

                    for (int i = actions.Count - 1; i >= 0 && recent.Count < 3; i--)
                    {
                        long ago = now - actions[i].AtMs;
                        recent.Insert(0, $"{actions[i].Text}（{agoLabel(ago)}）");
                    }

                    sb.AppendLine("- 你刚才做的事：" + string.Join("、", recent));
                }

                sb.AppendLine("⚠️ 先用一句接住他这句（别答非所问）；上面的原话**别复述**，也别用和刚才一样的开头。");
            }

            // 她最近用过的开头：给模型一个"别再用"的清单（比只写"别重复"有用）
            var openers = recentOpeners(memory, 3);

            if (openers.Count > 0)
            {
                if (sb.Length == 0)
                    sb.AppendLine("【接着上面（先接话，别重复）】");

                sb.AppendLine("- 你最近几句的开头（**别再这样开头**）：" + string.Join("、", openers.ConvertAll(o => $"「{o}…」")));
            }

            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// 她这句话是不是在**重复自己 / 复述他**。返回 null = 没问题；否则返回一句理由。
        /// </summary>
        public static string? Check(string? reply, SwaetMemory? memory)
        {
            if (string.IsNullOrWhiteSpace(reply) || memory == null)
                return null;

            string newText = normalise(reply!);

            // ★ 2026-11-20：只回一个「嗯 / 好」= 没接上她上一条（用户明确抱怨过）。
            if (newText.Length <= 4 && IsShortAck(reply))
                return "只回了一个「嗯 / 好」，没接上你上一条";

            if (newText.Length < 4)
                return null;

            var recent = new List<string>();

            for (int i = memory.History.Count - 1; i >= 0 && recent.Count < 4; i--)
            {
                var m = memory.History[i];

                if (m.IsScene || m.IsUser || string.IsNullOrWhiteSpace(m.Content))
                    continue;

                recent.Insert(0, normalise(m.Content));
            }

            foreach (string old in recent)
            {
                if (old.Length < 4)
                    continue;

                if (old == newText)
                    return "这句话你刚刚已经说过了";

                // 同样的开头（前六个字）—— 最像"复读"的一种
                int head = Math.Min(6, Math.Min(old.Length, newText.Length));

                if (head >= 4 && old.Substring(0, head) == newText.Substring(0, head))
                    return $"开头和刚才那句一样（都是「{newText.Substring(0, head)}…」）";

                // 共享一段连续 10 个字 —— 换汤不换药
                string? shared = longestShared(newText, old, 10);

                if (shared != null)
                    return $"和刚才那句有 {shared.Length} 个字一模一样（「{shared}」）";
            }

            // 复述他的原话（"把他说的话又说回去"）
            string? lastUser = null;

            for (int i = memory.History.Count - 1; i >= 0; i--)
            {
                var m = memory.History[i];

                if (m.IsUser && !m.IsScene && !string.IsNullOrWhiteSpace(m.Content))
                {
                    lastUser = normalise(m.Content);
                    break;
                }
            }

            if (lastUser != null && lastUser.Length >= 8 && newText.Length >= 10)
            {
                string? shared = longestShared(newText, lastUser, 8);

                if (shared != null && shared.Length >= Math.Max(8, lastUser.Length * 0.6))
                    return "你把他的话原样复述了一遍，没接住";
            }

            return null;
        }

        public static string ReminderBlock(string reason)
        {
            // ★ 2026-11-20：只回一个「嗯 / 好」不是"重复"，是**没接上**——提醒的说法要不一样。
            if (reason.StartsWith("只回了一个", StringComparison.Ordinal))
            {
                return "【⚠️ 你刚才只回了一个「嗯 / 好」，没接上你上一条】"
                       + "\n重说：接着你上一条提的方案 / 答应要查要做的事往下说，直接说下一步或进展；"
                       + "别再只回一个应声词，也别重新开场。";
            }

            return "【⚠️ 你上一句在重复】" + reason
                   + "\n换一种说法重说**一句**：换个开头、换个角度；别解释、别道歉、别把刚才那句再说一遍。";
        }

        // ==================== 「嗯 / 好 / 继续」这种短应声 ====================

        private static readonly string[] ack_words =
        {
            "嗯", "恩", "哦", "噢", "喔", "好", "好的", "好呀", "好吧", "好嘞", "行", "行吧", "行呀",
            "可以", "对", "是", "是的", "没错", "继续", "接着", "然后", "然后呢", "接着呢",
            "懂", "懂了", "明白", "明白了", "知道了", "收到", "ok", "okay", "嗯嗯", "好好", "行行", "对对",
            "好继续", "嗯继续", "行继续", "你继续", "那你继续", "继续吧", "接着说", "你接着说",
        };

        /// <summary>
        /// 「嗯 / 好 / 行 / 继续 / 然后呢」——这种短答复不是在开新话题，是在**应上一条**。
        /// 用户 2026-11-20 抱怨：她上一条刚提了方案，他只回「嗯」，她就接不下去（只回一个「嗯」）。
        /// </summary>
        public static bool IsShortAck(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            string t = text.Trim();

            foreach (char c in new[] { '。', '，', '！', '!', '？', '?', '…', '~', '、', ' ', '\t', '\n', '\r' })
                t = t.Replace(c.ToString(), "");

            if (t.Length == 0 || t.Length > 6)
                return false;

            foreach (string w in ack_words)
            {
                if (string.Equals(t, w, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>她上一条的完整原话（去掉开头括号动作），用于「接着上一条说」。</summary>
        public static string LastHerLine(SwaetMemory? memory, int max = 160)
        {
            if (memory == null)
                return "";

            for (int i = memory.History.Count - 1; i >= 0; i--)
            {
                var m = memory.History[i];

                if (m.IsScene || m.IsUser || string.IsNullOrWhiteSpace(m.Content))
                    continue;

                string t = Regex.Replace(SwaetToneGate.Sanitize(m.Content).Replace("\n", " "),
                                         @"^[（(][^）)]*[）)]\s*", "").Trim();

                if (t.Length == 0)
                    continue;

                return t.Length <= max ? t : t[..max] + "…";
            }

            return "";
        }

        /// <summary>测试用：清空动作日志。</summary>
        public static void Reset() => actions.Clear();

        // ==================== 工具 ====================

        private static string shortLine(string content)
        {
            string t = content.Replace("\n", " ").Trim();
            return t.Length <= 26 ? t : t[..26] + "…";
        }

        private static List<string> recentOpeners(SwaetMemory memory, int count)
        {
            var list = new List<string>();

            for (int i = memory.History.Count - 1; i >= 0 && list.Count < count; i--)
            {
                var m = memory.History[i];

                if (m.IsScene || m.IsUser || string.IsNullOrWhiteSpace(m.Content)
                    || SwaetToneGate.NeedsSanitize(m.Content))
                    continue;

                string t = m.Content.Replace("\n", " ").Trim();
                t = System.Text.RegularExpressions.Regex.Replace(t, @"^[（(][^）)]*[）)]", "").Trim();

                if (t.Length >= 6)
                    list.Insert(0, t.Length > 10 ? t[..10] : t);
            }

            return list;
        }

        /// <summary>去掉标点 / 空白 / 标记，只留字，方便比对。</summary>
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

        private static string? longestShared(string a, string b, int minLen)
        {
            for (int len = Math.Min(a.Length, b.Length); len >= minLen; len--)
            {
                for (int i = 0; i + len <= a.Length; i++)
                {
                    string sub = a.Substring(i, len);

                    if (b.Contains(sub, StringComparison.Ordinal))
                        return sub;
                }
            }

            return null;
        }

        internal static string agoLabel(long ms)
        {
            if (ms < 60_000)
                return "刚刚";

            if (ms < 3_600_000)
                return $"{ms / 60_000} 分钟前";

            return $"{ms / 3_600_000} 小时前";
        }
    }
}
