using System;
using System.Text;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// 回复长度**按他这句话的信息量**来定（用户 2026-10-24 第 2 条）：
    /// 「根据含有不同信息量的内容，要联系记忆选择回复的长度」。
    ///
    /// 真人不会对「嗯」回一大段，也不会对「我今天被骂了，想退学」只回一个「哦」。
    /// 这里给「他这句话」打一个 0~8 的信息量分，映射成字数区间：
    ///   • 极短 / 敷衍（嗯、哦、在吗）→ 几个字
    ///   • 普通聊天 → 一两句
    ///   • 情绪重 / 说了很多 / 提到她记得的事 / 问游戏数据 → 可以两三句
    ///
    /// 两道保险：
    ///   ① 提示词里明确写「这次回多少字」（用中文数字，免得被数字闸门当成可用数据）；
    ///   ② 信息量很低、她却回了一大段 → 让她重说一次「一句话就够」（代码层兜底）。
    /// </summary>
    public static class SwaetLength
    {
        /// <summary>他这句话的信息量（0~8）。<paramref name="memory"/> 不为空时算"提到她记得的事"。</summary>
        public static int Score(string? text, SwaetMemory? memory = null)
        {
            if (string.IsNullOrWhiteSpace(text))
                return 0;

            string t = text!.Trim();
            int score = 0;

            // 长度（中文按字数）
            score += t.Length switch
            {
                <= 3 => 0,
                <= 10 => 1,
                <= 20 => 2,
                <= 50 => 3,
                <= 100 => 4,
                _ => 5,
            };

            // 分句 / 换行：说得越有条理，能接的话越多
            int clauses = Regex.Matches(t, @"[，。！？；…\n]").Count;
            if (clauses >= 3)
                score += 1;

            // 情绪 / 正事
            foreach (string w in new[] { "难过", "难受", "累", "烦", "崩", "哭", "委屈", "压力", "喜欢", "讨厌", "害怕", "开心" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                {
                    score += 1;
                    break;
                }
            }

            if (t.Contains('？') || t.Contains('?'))
                score += 1;

            // 问到游戏数据 / 她在意的事：可以多给一句解释
            foreach (string w in new[] { "难度", "键型", "星数", "多少", "为什么", "怎么", "怎么办", "建议" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                {
                    score += 1;
                    break;
                }
            }

            // 他提到她**记得的事**（长期记忆里的片段）→ 这话有来头，值得多说一句
            if (memory != null && memory.LongTerm.Count > 0)
            {
                int hits = 0;

                foreach (string line in memory.LongTerm)
                {
                    if (SharesKeyPhrase(t, line))
                    {
                        hits++;

                        if (hits >= 2)
                            break;
                    }
                }

                score += hits;
            }

            return Math.Clamp(score, 0, 8);
        }

        /// <summary>信息量分 → 这次的目标字数区间。答题模式的下限更高（先把问题答清楚）。</summary>
        public static (int Min, int Max) Target(int score, bool answerMode = false)
        {
            var (min, max) = score switch
            {
                // ★ 2026-11-21（用户：聊天弱）：以前「嗯」只给 5~18 字，她连半句反应都铺不开。
                //   现在低信息量也给到 8~26 / 10~34：还是短，但够说「反应 + 一句自己的话」。
                <= 0 => (8, 26),
                1 => (10, 34),
                2 => (15, 45),
                3 => (25, 70),
                4 => (35, 90),
                5 => (45, 110),
                6 => (55, 130),
                _ => (65, 150),
            };

            if (answerMode)
            {
                min = Math.Max(min, 15);
                max = Math.Max(max, 60);
            }

            return (min, max);
        }

        /// <summary>
        /// 给她看的一句"这次回多长"。用中文数字，**不写阿拉伯数字** ——
        /// 数字闸门的允许集合就是从 system 里取的，写个"45"她就能随便说 45。
        /// </summary>
        public static string BuildPromptBlock(int score, int min, int max, bool continuePrevious = false)
        {
            if (continuePrevious)
            {
                return "【他在接你上一条】这句不是新话题：他刚在应你上一条（可能只回了「嗯 / 好」）。"
                       + "接着你上一条说下去 —— 刚才提的方案 / 答应要查要做的事，直接说下一步或进展；"
                       + "不要只回「嗯 / 好」，不要重新开场。回**两到四句**，把这件事说完整，别写成总结。";
            }

            string mood = score switch
            {
                <= 0 => "他就丢了几个字，没什么信息",
                1 => "他就随口一句",
                2 => "他这句是正常聊天",
                3 => "他这句说得挺具体",
                4 => "他说了不少",
                _ => "他这句信息很多，而且是认真的",
            };

            return $"【这次回多长】{mood} → 回**{Cn(min)}~{Cn(max)}字**"
                   + (max <= 28 ? "（一句话就够，别铺垫、别总结、别追问）" : "（一两句话，别写成小作文）")
                   + "\n⚠️ 这是**硬要求**：超过就是没做到。"
                   + (max <= 28 ? "\n短回的时候**不要写括号动作**，直接说话。" : "");
        }

        /// <summary>
        /// 代码层兜底：信息量很低、她却回了一大段 → 给一句"重说"的理由；否则 null。
        /// （只拦"极短输入 + 明显超长"，正常聊天不拦。真正的收尾由 <see cref="FitShort"/> 做。）
        /// </summary>
        public static string? Check(string? reply, int score)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return null;

            int len = reply!.Trim().Length;
            var (_, max) = Target(score);

            if (score <= 0 && len > max * 2.5)
                return $"他就说了几个字，你回了 {len} 字，太长了";

            if (score <= 1 && len > max * 2.5)
                return $"他这句没多少信息，你回了 {len} 字，收一下";

            return null;
        }

        /// <summary>
        /// 短回复的**确定性收尾**：去掉括号动作；还超长就保留到最后一个完整句子。
        /// 只在信息量很低（0~1）时用 —— 让"就回一句"真的只有一句，而不是靠模型自觉。
        /// </summary>
        public static string FitShort(string? reply, int max, double factor = 1.6)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return reply ?? "";

            string t = StripActions(reply!).Trim();

            if (t.Length <= 0)
                return reply!;

            int limit = (int)Math.Ceiling(max * factor);

            if (t.Length <= limit)
                return t;

            int cut = -1;

            for (int i = 0; i < t.Length && i <= limit; i++)
            {
                if (t[i] is '。' or '！' or '？' or '!' or '?')
                    cut = i + 1;
            }

            // 只要切在句末标点上，两三个字也算完整一句（「在呢。」「行。」）。
            if (cut >= 2)
                return t[..cut].Trim();

            // ★ 找不到句末标点就**不要硬切**。
            //   真机实锤（2026-10-31）：「随便你」→「随便我？那我可就不客气了——过来，头借我靠一…」
            //   按字数硬切会把词切成半截，读起来像坏掉的 TTS，比稍微长一点难看得多。
            //   宁可整句留着（后面还有 2.5 倍的闸门兜底），也不切出「靠一…」这种残句。
            return t.Trim();
        }

        /// <summary>去掉（括号动作）和 (bracket actions)，只留说的话。</summary>
        public static string StripActions(string text)
            => Regex.Replace(text ?? "", @"[（(][^）)]*[）)]", "").Trim();

        /// <summary>去掉括号动作以后"真正说出口"的字数。</summary>
        public static int SpokenLength(string? text) => StripActions(text ?? "").Length;

        public static string ReminderBlock(string reason, int score)
        {
            var (min, max) = Target(score);

            return $"【⚠️ 刚才那句太长了】{reason} —— 这次只用 **{Cn(min)}~{Cn(max)} 字**，"
                   + "一句话接住他就行，别解释为什么。";
        }

        /// <summary>中文数字（0~999），避免把阿拉伯数字写进 system。</summary>
        public static string Cn(int n)
        {
            if (n <= 0)
                return "零";

            if (n < 10)
                return "零一二三四五六七八九"[n].ToString();

            if (n < 20)
                return n == 10 ? "十" : "十" + "零一二三四五六七八九"[n % 10];

            if (n < 100)
                return "零一二三四五六七八九"[n / 10] + "十"
                       + (n % 10 == 0 ? "" : "零一二三四五六七八九"[n % 10].ToString());

            if (n < 1000)
            {
                int h = n / 100;
                int rest = n % 100;
                string head = "零一二三四五六七八九"[h] + "百";

                if (rest == 0)
                    return head;

                if (rest < 10)
                    return head + "零" + "零一二三四五六七八九"[rest];

                if (rest < 20)
                    return head + "一十" + (rest % 10 == 0 ? "" : "零一二三四五六七八九"[rest % 10].ToString());

                return head + Cn(rest);
            }

            return n.ToString();
        }

        /// <summary>两段文字是否共享一个够长的词组（用来判断"他提的事她记得"）。</summary>
        private static bool SharesKeyPhrase(string a, string b)
        {
            if (a.Length < 3 || b.Length < 3)
                return false;

            for (int i = 0; i + 3 <= a.Length; i++)
            {
                if (b.Contains(a.Substring(i, 3), StringComparison.Ordinal))
                    return true;
            }

            return false;
        }
    }
}
