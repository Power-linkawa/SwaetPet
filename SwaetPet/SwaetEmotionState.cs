using System;
using System.Collections.Generic;
using System.Text;

namespace SwaetPet
{
    /// <summary>
    /// **情绪状态**（用户 2026-10-24 第 3 条）：
    /// 「加入或调整情绪模块，让她能根据玩家说的话的内容和强度产生不同的持续不同时间的情绪，
    ///   并根据情绪调整不同表情出现的权重」。
    ///
    /// 和 <see cref="SwaetMood"/> 的分工：
    ///   • Mood 是**多标签、慢衰减**的背景心情（开心 / 担心 / 累…），写进 prompt 影响话风；
    ///   • 这里是**当前主导情绪**（一种，带强度、带到期时间），主要决定**表情权重**：
    ///     生气时更容易出 angry、害羞时更容易出 shy、难过时更容易出 sad；
    ///     强度越高、持续越久；不同情绪的基础时长不同（害羞短、难过长、惊讶很短）。
    ///
    /// ⚠️ 只输出"她此刻真实的感觉"，不报强度数字，也不写盘（重启后回到平静）。
    /// </summary>
    public static class SwaetEmotionState
    {
        public static readonly string[] Expressions = { "laugh", "angry", "sad", "shock", "shy" };

        private static string kind = "";
        private static double intensity;
        private static long untilMs;

        /// <summary>当前主导情绪（空 = 平静）。</summary>
        public static string Kind
        {
            get
            {
                Decay();
                return kind;
            }
        }

        public static double Intensity
        {
            get
            {
                Decay();
                return intensity;
            }
        }

        /// <summary>还剩多少秒（给 <see cref="PetOverlay.ShowEmotion"/> 用）。</summary>
        public static double RemainingSeconds
        {
            get
            {
                Decay();
                return kind.Length == 0 ? 0 : Math.Max(0, (untilMs - Environment.TickCount64) / 1000.0);
            }
        }

        /// <summary>表情停留时长：跟情绪剩余时间走（3~8 秒），别让一个表情挂太久。</summary>
        public static double ExpressionSeconds => Math.Clamp(RemainingSeconds, 3, 8);

        public static void Reset()
        {
            kind = "";
            intensity = 0;
            untilMs = 0;
        }

        /// <summary>到点自动回到平静。</summary>
        public static void Decay()
        {
            if (kind.Length > 0 && Environment.TickCount64 >= untilMs)
                Reset();
        }

        /// <summary>
        /// 他说了一句话 → 产生 / 加强 / 替换情绪。
        /// 情绪强度看**内容 + 强度词 + 标点 + 句子长度**，持续时间按情绪种类和强度算。
        /// </summary>
        public static void ApplyUserText(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            Decay();

            if (TryAnalyse(text!, out string next, out double nextIntensity))
                Start(next, nextIntensity);
        }

        /// <summary>她经历的事（打图 / 摸头）也会带情绪。</summary>
        public static void ApplyEvent(string? type, double acc = 0, int miss = 0, bool fullCombo = false)
        {
            Decay();

            switch (type)
            {
                case "headpat":
                    Start("shy", 0.82);
                    break;

                case "finish":
                    if (fullCombo || acc >= 99.5)
                        Start("laugh", 0.78);
                    else if (acc > 0 && acc < 90)
                        Start("sad", 0.7);
                    break;

                case "lowhp":
                    Start("shock", 0.72);
                    break;

                case "break":
                    if (intensity < 0.5)
                        Start("sad", 0.48);
                    break;
            }
        }

        /// <summary>
        /// 按当前情绪给表情**权重**（null = 站立，不切表情）。
        /// 权重会随强度微调；外部只读。
        /// </summary>
        public static Dictionary<string, double> Weights()
        {
            Decay();

            var w = new Dictionary<string, double>
            {
                ["laugh"] = 0.04,
                ["angry"] = 0.04,
                ["sad"] = 0.04,
                ["shock"] = 0.03,
                ["shy"] = 0.04,
                ["stand"] = 0.81,
            };

            if (kind.Length == 0)
                return w;

            foreach (string e in Expressions)
                w[e] = 0.02;

            w["stand"] = 0.28 - intensity * 0.08;

            switch (kind)
            {
                case "laugh":
                    w["laugh"] = 0.52 + intensity * 0.18;
                    w["shy"] = 0.12 + intensity * 0.08;
                    break;

                case "angry":
                    w["angry"] = 0.56 + intensity * 0.20;
                    w["sad"] = 0.06 + intensity * 0.05;
                    break;

                case "sad":
                    w["sad"] = 0.56 + intensity * 0.20;
                    w["shock"] = 0.05;
                    break;

                case "shy":
                    w["shy"] = 0.62 + intensity * 0.20;
                    w["laugh"] = 0.07;
                    break;

                case "shock":
                    w["shock"] = 0.64 + intensity * 0.16;
                    break;
            }

            return w;
        }

        /// <summary>按权重挑一个表情；roll 给测试用（0~1），不传就随机。</summary>
        public static string? Pick(double? roll = null)
        {
            var w = Weights();
            double total = 0;

            foreach (var kv in w)
                total += Math.Max(0, kv.Value);

            if (total <= 0)
                return null;

            double target = Math.Clamp(roll ?? Random.Shared.NextDouble(), 0, 0.9999) * total;

            foreach (var kv in w)
            {
                target -= Math.Max(0, kv.Value);

                if (target <= 0)
                    return kv.Key == "stand" ? null : kv.Key;
            }

            return null;
        }

        /// <summary>给 prompt 的一句话；平静时不出现。</summary>
        public static string Describe()
        {
            Decay();

            if (kind.Length == 0 || intensity < 0.35)
                return "";

            string cn = kind switch
            {
                "laugh" => "开心",
                "angry" => "生气",
                "sad" => "难过",
                "shock" => "惊讶",
                "shy" => "害羞",
                _ => "",
            };

            string strong = intensity >= 0.75 ? "很" : intensity >= 0.55 ? "挺" : "有点";

            return $"【你现在最主要的情绪】{strong}{cn}（还会持续一会儿）\n"
                   + "⚠️ 这一句的语气和表情都跟着它走；但别每句都换情绪，也别把情绪说成标签。";
        }

        // ==================== 内部 ====================

        private static void Start(string next, double nextIntensity)
        {
            nextIntensity = Math.Clamp(nextIntensity, 0.35, 1);

            // 同一种情绪：加强并把时间往后推；不同情绪：新情绪足够强才盖过旧的。
            if (kind == next)
            {
                intensity = Math.Max(intensity, nextIntensity);
                untilMs = Math.Max(untilMs, Environment.TickCount64 + durationMs(next, intensity));
                return;
            }

            if (kind.Length > 0 && nextIntensity < intensity * 0.8 && Environment.TickCount64 < untilMs)
                return;

            kind = next;
            intensity = nextIntensity;
            untilMs = Environment.TickCount64 + durationMs(kind, intensity);
        }

        /// <summary>基础时长不同：害羞短、生气中、难过长、惊讶一闪而过。</summary>
        private static long durationMs(string k, double i)
        {
            double baseSeconds = k switch
            {
                "shy" => 120,
                "laugh" => 90,
                "angry" => 150,
                "sad" => 240,
                "shock" => 20,
                _ => 60,
            };

            double seconds = baseSeconds * (0.6 + i * 1.2);
            return (long)(Math.Clamp(seconds, 10, 900) * 1000);
        }

        /// <summary>从内容 + 强度词 + 标点里抽情绪。返回 false = 这句话没有明显情绪。</summary>
        private static bool TryAnalyse(string t, out string emotion, out double strength)
        {
            emotion = "";
            strength = 0;

            // 优先级：害羞 > 生气 > 难过 > 开心 > 惊讶。
            // （被夸时"嘴硬 + 脸红"要压过"开心"，和 SwaetEmotion 的顺序一致。）
            if (Hits(t, "喜欢你", "可爱", "厉害", "谢谢", "抱抱", "陪我", "夸我", "好看", "好听",
                        "想你", "好乖", "亲亲", "抱抱你"))
                emotion = "shy";
            else if (Hits(t, "讨厌", "滚", "闭嘴", "好烦", "烦死", "烦人", "气死", "过分", "凶", "笨蛋", "傻",
                             "别烦我", "滚开"))
                emotion = "angry";
            else if (Hits(t, "难过", "难受", "想哭", "委屈", "失落", "不开心", "孤独", "崩了", "压力",
                             "焦虑", "郁闷", "心疼", "寂寞", "好累", "疲惫", "累死"))
                emotion = "sad";
            else if (Hits(t, "开心", "高兴", "好爽", "赢了", "过了", "通过了", "太好了", "哈哈", "笑死",
                             "舒服", "顺利"))
                emotion = "laugh";
            else if (Hits(t, "卧槽", "真的假的", "不会吧", "居然", "竟然", "什么鬼", "天哪", "啊？", "诶？",
                             "吓死", "不是吧"))
                emotion = "shock";

            if (emotion.Length == 0)
                return false;

            strength = 0.46;

            // 强度词
            if (Hits(t, "很", "特别", "超级", "超", "最", "太", "真的", "非常", "巨", "贼"))
                strength += 0.16;

            // 标点 / 重复
            if (t.Contains("！！") || t.Contains("!!") || t.Contains("！！！"))
                strength += 0.12;
            else if (t.Contains('！') || t.Contains('!'))
                strength += 0.06;

            if (t.Length >= 24)
                strength += 0.08;

            // 连续重复的字（"好烦好烦"）也算强度
            if (t.Contains("好烦好烦") || t.Contains("好难过好难过") || t.Contains("好开心好开心"))
                strength += 0.10;

            strength = Math.Clamp(strength, 0.35, 1);
            return true;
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
