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
            ["annoyed"] = "有点不高兴",
            ["down"] = "低落",
            ["tired"] = "累",
            ["eager"] = "想凑近",
            ["calm"] = "平静",
        };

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
                    parts.Add(cn[k] + Strength(v));
            }

            if (parts.Count == 0)
                return "";

            var sb = new StringBuilder();
            sb.Append("【你现在的心情】（这是**你此刻真实的感受**，可以有不止一样：")
              .Append(string.Join("、", parts))
              .Append("）\n");
            sb.Append("⚠️ 按这个决定语气：担心 → 多问一句、别闹；累 → 话短一点、软一点；")
              .Append("开心 → 可以闹、可以损他一句；害羞 → 嘴硬但语气软；有点不高兴 → 嘴上不饶人但别真伤人；")
              .Append("低落 → 安静陪着；想凑近 → 主动搭话。\n");
            sb.Append("⚠️ **不许**说出「心情值 / 变量 / 几分」这种话，也不许报任何数字 —— 这只是你现在的感觉。");

            return sb.ToString();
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

        private static string Strength(double v) =>
            v >= 0.75 ? "（很）" : v >= 0.5 ? "（挺）" : "（有点）";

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
