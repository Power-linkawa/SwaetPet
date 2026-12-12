using System;
using System.Collections.Generic;
using System.Text;

namespace SwaetPet
{
    /// <summary>
    /// **心情变量** —— 用户 2026-10-04 第 3 条：
    /// 「设置"心情"变量实时变化，设置多个情绪状态，根据对话内容实时变化（**可同时有多个心情**），
    ///  心情会影响她说的话和表情」。
    ///
    /// 设计：
    ///   • 8 种心情各自一个 0~1 的分（**可以同时高** —— 比如"又担心又累"）；
    ///   • 主人说的话、她刚经历的事（打图结算 / miss / 摸头…）都会**实时改分**；
    ///   • 分数按**半衰期 10 分钟**自然回落（心情是"有时效性"的，不是标签）；
    ///   • 给模型的是一段**话风指引**（担心→多问一句、累→话短、害羞→嘴硬但软…），
    ///     ⚠️ **不报数字**（"心情 0.6"这种她一说出来就出戏，而且会被数字闸门收拾）；
    ///   • 表情兜底：前面两道（她打的标记 / 关键词）都没结论时，用心情挑一个表情。
    ///
    /// ⚠️ 状态是静态的（整个插件一份），持久化走 <see cref="SwaetMemory"/> 的 Save/Load。
    /// </summary>
    public static class SwaetMood
    {
        /// <summary>心情种类（名字同时也是给模型的中文名）。</summary>
        public static readonly string[] Kinds = { "happy", "shy", "worried", "annoyed", "down", "tired", "eager", "calm" };

        private static readonly Dictionary<string, string> cn = new()
        {
            ["happy"] = "开心",
            ["shy"] = "害羞",
            ["worried"] = "担心",
            ["annoyed"] = "不悦",
            ["down"] = "低落",
            ["tired"] = "疲惫",
            ["eager"] = "亲近",
            ["calm"] = "平静",
        };

        /// <summary>
        /// 每种心情的三个程度（全部**两个字**，用户 2026-12-12 明确要求）：
        /// 轻 / 中 / 重。侧边栏和 prompt 都用这一套，不再出现「有点不高兴」这种五个字的。
        /// </summary>
        private static readonly Dictionary<string, string[]> degreeNames = new()
        {
            ["happy"] = new[] { "愉快", "开心", "雀跃" },
            ["shy"] = new[] { "害羞", "脸红", "羞怯" },
            ["worried"] = new[] { "挂心", "担心", "焦虑" },
            ["annoyed"] = new[] { "不悦", "恼火", "盛怒" },
            ["down"] = new[] { "失落", "低落", "消沉" },
            ["tired"] = new[] { "乏力", "疲惫", "困倦" },
            ["eager"] = new[] { "亲近", "黏人", "依恋" },
            ["calm"] = new[] { "平静", "从容", "安宁" },
        };

        /// <summary>程度词（给 prompt 用；不是心情名）。</summary>
        private static string Degree(double v) => v >= 0.72 ? "很" : v >= 0.48 ? "挺" : "有点";

        /// <summary>按分值取这个心情的**两字名**。</summary>
        public static string NameOf(string kind, double value)
        {
            if (!degreeNames.TryGetValue(kind, out string[]? names))
                return cn.TryGetValue(kind, out string? fallback) ? fallback : "平静";

            // 平静的底噪是 0.5：别一上来就显示「从容」，先叫「平静」
            if (kind == "calm")
                return value >= 0.85 ? names[2] : value >= 0.62 ? names[1] : names[0];

            return value >= 0.72 ? names[2] : value >= 0.42 ? names[1] : names[0];
        }

        private static readonly Dictionary<string, double> scores = new();
        private static long lastAt;

        /// <summary>半衰期（毫秒）：心情 10 分钟回落到一半。</summary>
        public const double HalfLifeMs = 600_000;

        /// <summary>高于这个分才会被写进 prompt（低于它的都是背景噪声）。</summary>
        public const double SpeakThreshold = 0.25;

        public static void Reset()
        {
            scores.Clear();
            scores["calm"] = 0.5;
            lastAt = Environment.TickCount64;
            lastRefusalMs = 0;
        }

        /// <summary>按时间自然回落（每次用之前先调它）。</summary>
        public static void Decay()
        {
            long now = Environment.TickCount64;

            if (lastAt == 0)
            {
                Reset();
                return;
            }

            double dt = now - lastAt;

            if (dt <= 0)
                return;

            double factor = Math.Pow(0.5, dt / HalfLifeMs);

            foreach (string k in new List<string>(scores.Keys))
            {
                double v = scores[k] * factor;

                if (v < 0.02)
                    scores.Remove(k);
                else
                    scores[k] = v;
            }

            lastAt = now;

            if (scores.Count == 0)
                scores["calm"] = 0.4;
        }

        /// <summary>改分（正数加重、负数减轻），夹在 0~1。</summary>
        public static void Bump(string kind, double amount)
        {
            Decay();

            if (!cn.ContainsKey(kind))
                return;

            scores.TryGetValue(kind, out double cur);
            double v = Math.Clamp(cur + amount, 0, 1);

            if (v < 0.02)
                scores.Remove(kind);
            else
                scores[kind] = v;
        }

        public static double ScoreOf(string kind) => scores.TryGetValue(kind, out double v) ? v : 0;

        /// <summary>
        /// 主人说了一句话 → 心情实时变化（关键词是"他的话里有什么信号"）。
        /// ⚠️ 规则要**一眼能解释**，别搞成黑盒。
        /// </summary>
        public static void ApplyUserText(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            string t = text!;

            // 他不好受 → 她担心/低落，而且**收住**玩闹
            if (Hits(t, "心情不好", "难过", "难受", "想哭", "委屈", "崩了", "压力", "焦虑", "烦", "郁闷", "不开心", "emo"))
            {
                Bump("worried", 0.45);
                Bump("down", 0.30);
                Bump("happy", -0.30);
                Bump("eager", 0.10);
            }

            // 他累了 / 熬夜 → 她也跟着累、担心
            if (Hits(t, "累", "疲惫", "困", "想睡", "睡不着", "失眠", "熬夜"))
            {
                Bump("tired", 0.45);
                Bump("worried", 0.15);
            }

            // 他开心 → 她也开心
            if (Hits(t, "开心", "高兴", "好爽", "赢了", "过了", "通过了", "太好了", "哈哈"))
            {
                Bump("happy", 0.45);
                Bump("worried", -0.20);
                Bump("down", -0.20);
            }

            // 他夸她 / 对她好 → 开心 + 害羞（傲娇）
            if (Hits(t, "厉害", "可爱", "喜欢你", "谢谢", "乖", "好看", "好听", "抱抱", "陪我"))
            {
                Bump("shy", 0.40);
                Bump("happy", 0.30);
                Bump("annoyed", -0.20);
            }

            // 他凶她 / 说讨厌 → 不高兴 + 低落
            if (Hits(t, "讨厌你", "滚", "闭嘴", "烦人", "别烦我", "没用的", "笨蛋"))
            {
                Bump("annoyed", 0.40);
                Bump("down", 0.20);
                Bump("happy", -0.25);
            }

            // 他来找她做事 / 问她 → 想凑近
            if (Hits(t, "帮我", "能不能", "推荐", "教我", "陪我", "一起", "怎么办"))
                Bump("eager", 0.25);

            // 平常的交流 → 慢慢回到平静
            Bump("calm", 0.10);
        }

        /// <summary>她刚经历的事（打图事件 / 互动）→ 心情变化。</summary>
        public static void ApplyEvent(string kind, double acc = 0, int miss = 0, bool fullCombo = false)
        {
            switch (kind)
            {
                case "headpat":
                    Bump("shy", 0.45);
                    Bump("happy", 0.30);
                    break;

                case "headpat_refuse":
                    Bump("annoyed", 0.15);
                    break;

                case "finish":
                    if (fullCombo || acc >= 99.5)
                    {
                        Bump("happy", 0.40);
                        Bump("shy", 0.20);
                    }
                    else if (acc >= 97)
                    {
                        Bump("happy", 0.20);
                    }
                    else if (acc < 90)
                    {
                        Bump("worried", 0.25);
                        Bump("down", 0.15);
                    }

                    break;

                case "miss":
                    Bump("worried", 0.20);
                    break;

                case "break":
                    Bump("worried", 0.15);
                    break;

                case "lowhp":
                    Bump("worried", 0.25);
                    break;
            }
        }

        /// <summary>
        /// 给模型的一段话风指引（**不带数字、不带机制词**）。
        /// 没有任何心情超过阈值时返回空串。
        /// </summary>
        public static string Describe()
        {
            Decay();

            var parts = new List<string>();

            foreach (string k in Kinds)
            {
                double v = ScoreOf(k);

                if (v >= SpeakThreshold)
                    parts.Add("（" + Degree(v) + "）" + NameOf(k, v));
            }

            if (parts.Count == 0)
                return "";

            var sb = new StringBuilder();
            sb.Append("【你现在的心情】（这是**你此刻真实的感受**，可以有不止一样：")
              .Append(string.Join("、", parts))
              .Append("）\n");
            sb.Append("⚠️ 按这个决定语气：挂心 → 多问一句、别闹；乏力 → 话短一点、软一点；")
              .Append("愉快 → 可以闹、可以损他一句；害羞 → 嘴硬但语气软；不悦 → 嘴上不饶人但别真伤人；")
              .Append("失落 → 安静陪着；亲近 → 主动搭话。\n");
            sb.Append("⚠️ **心情也会影响你评价他的尺度**：心情差（不悦/恼火/低落/疲惫）时更挑、更没耐心、")
              .Append("更容易嫌他打得难看；心情好（开心/害羞/亲近）时更宽容、更愿意给台阶。")
              .Append("但**数据只能照实**，心情不可以改数字，也不可以编不存在的成绩。\n");
            sb.Append("⚠️ **不许**说出「心情值 / 变量 / 几分」这种话，也不许报任何数字 —— 这只是你现在的感觉。");

            return sb.ToString();
        }

        /// <summary>
        /// 当前最主导的心情（给侧边栏用）。返回的两字名**一定是两个字**。
        /// </summary>
        public static (string Kind, string Name, double Score) Dominant()
        {
            Decay();

            string bestKind = "calm";
            double best = -1;

            foreach (string k in Kinds)
            {
                double v = ScoreOf(k);

                // 平静是底噪：只有它明显高于其它、或者其它都很低时才让它当主导
                if (k == "calm")
                    v *= 0.85;

                if (v > best)
                {
                    best = v;
                    bestKind = k;
                }
            }

            double raw = ScoreOf(bestKind);
            return (bestKind, NameOf(bestKind, raw), raw);
        }

        /// <summary>侧边栏胶囊上的两字心情名。</summary>
        public static string Label() => Dominant().Name;

        /// <summary>主导心情的强度 0~1（给心情条用）。</summary>
        public static double DominantScore() => Math.Clamp(Dominant().Score, 0, 1);

        /// <summary>
        /// 心情对她的评价尺度：负 = 更严 / 更没耐心，正 = 更宽容。
        /// 只用于 prompt 的分寸，不参与任何数据计算。
        /// </summary>
        public static double Strictness()
        {
            Decay();

            double strict = 0.55 * ScoreOf("annoyed")
                            + 0.30 * ScoreOf("down")
                            + 0.22 * ScoreOf("tired")
                            - 0.35 * ScoreOf("happy")
                            - 0.20 * ScoreOf("shy")
                            - 0.10 * ScoreOf("eager");

            return Math.Clamp(strict, -1, 1);
        }

        /// <summary>给 prompt 的一句「你现在评价人的尺度」。</summary>
        public static string EvaluationScaleBlock()
        {
            double s = Strictness();

            string tone = s >= 0.35 ? "你现在心情不好，评价会更挑、更没耐心：他掉 acc / 断连时更容易嫌他，"
                       : s <= -0.30 ? "你现在心情不错，评价会宽容一点：他掉一点也愿意给台阶，别硬挑刺。"
                       : "你现在心情还算平，评价就按平时的尺度来。";

            return "【你此刻评价他的尺度】" + tone
                   + "（只影响语气和挑不挑刺；**数据必须照实**，心情不能改数字，也不能编成绩。）";
        }

        /// <summary>
        /// 表情兜底：前面两道（她的标记 / 关键词）都没结论时用它挑一个。
        /// 映射到 <see cref="SwaetEmotion"/> 支持的那几种（sad/angry/laugh/shock/shy）。
        /// </summary>
        public static string? EmotionHint()
        {
            Decay();

            if (ScoreOf("shy") >= 0.35)
                return "shy";

            if (ScoreOf("annoyed") >= 0.35)
                return "angry";

            if (ScoreOf("down") >= 0.35 || ScoreOf("worried") >= 0.40)
                return "sad";

            if (ScoreOf("happy") >= 0.5)
                return "laugh";

            return null;
        }

        /// <summary>日志用的一行（这里可以带数字，只进日志）。</summary>
        public static string LogLine()
        {
            Decay();

            var parts = new List<string>();

            foreach (string k in Kinds)
            {
                double v = ScoreOf(k);

                if (v >= 0.02)
                    parts.Add($"{k}={v:F2}");
            }

            return parts.Count == 0 ? "（平静）" : string.Join(" ", parts);
        }

        // ==================== 持久化（交给 SwaetMemory 存）====================

        public static Dictionary<string, double> Snapshot() => new(scores);

        public static long SnapshotAt => lastAt;

        public static void Restore(Dictionary<string, double>? saved, long atMs)
        {
            scores.Clear();

            if (saved != null)
            {
                foreach (var kv in saved)
                {
                    if (cn.ContainsKey(kv.Key) && kv.Value > 0)
                        scores[kv.Key] = Math.Clamp(kv.Value, 0, 1);
                }
            }

            if (scores.Count == 0)
                scores["calm"] = 0.5;

            // 时间戳是"进程内计时"（TickCount64），跨进程没有意义 → 用"刚更新过"处理
            lastAt = atMs > 0 ? atMs : Environment.TickCount64;
            Decay();
        }

        /// <summary>测试用：把"上次更新时间"往前推（模拟过了这么久），好验证半衰期回落。</summary>
        public static void DebugAdvance(double ms) => lastAt -= (long)ms;

        /// <summary>
        /// 心情差到「破罐破摔」时，结算可以不评 —— 但必须**很难触发**：
        /// 恼火很高 + 低落/困倦也高，掷到 12% 才中，而且 30 分钟最多一次。
        ///
        /// 用户 2026-12-12 第 4 条：「心情过糟糕时可以破罐破摔式地拒绝评价图，但这个要难点触发」。
        /// 这里只做**门槛判断**（纯函数，测试可传固定 roll）；真正说哪句在 <see cref="RefusalLine"/>。
        /// </summary>
        public static bool WouldRefuse(double roll, out string why)
        {
            Decay();

            double annoyed = ScoreOf("annoyed");
            double down = ScoreOf("down");
            double tired = ScoreOf("tired");

            bool moodBad = annoyed >= 0.72 && (down >= 0.35 || tired >= 0.62);

            if (!moodBad)
            {
                why = $"心情没差到那份上（恼火 {annoyed:F2} / 低落 {down:F2} / 疲惫 {tired:F2}）";
                return false;
            }

            bool hit = roll < 0.12;
            why = $"心情很差（恼火 {annoyed:F2} / 低落 {down:F2} / 疲惫 {tired:F2}），掷到 {roll:F2} → "
                  + (hit ? "这次不想评" : "还是评一句");
            return hit;
        }

        private static long lastRefusalMs;

        /// <summary>真正出口前的闸门：心情 + 随机 + 30 分钟冷却。</summary>
        public static bool TryRefuse(out string why)
        {
            long now = Environment.TickCount64;

            if (lastRefusalMs > 0 && now - lastRefusalMs < 30 * 60 * 1000)
            {
                why = "刚破罐破摔过一次（30 分钟内不再来）";
                return false;
            }

            if (!WouldRefuse(Random.Shared.NextDouble(), out why))
                return false;

            lastRefusalMs = now;
            return true;
        }

        /// <summary>「不想评」的那一句（按关系略有差别；不报任何数字）。</summary>
        public static string RefusalLine(int favor)
        {
            if (favor >= 600)
                return "……今天不想评。你别问了，我就想安静一会儿。";

            if (favor >= 200)
                return "不评。这局打成这样，我现在没心情看成绩。";

            return "……不想说。别问了。";
        }

        private static bool Hits(string text, params string[] words)
        {
            foreach (string w in words)
            {
                if (text.Contains(w, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }
    }
}
