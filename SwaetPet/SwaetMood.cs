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
    /// ★ 用户 2026-12-12 第 3 条（本次补的两点）：
    ///   ① **她要知道自己为什么是这个心情** —— 每次加分都记一条「原因」（一句短话，不带数字），
    ///      原因跟着心情一起过期；给模型的指引里只对最主要的 1~2 个心情说「因为…」。
    ///      这样他问「你怎么了」时她是**照真实原因**说，而不是拿一个泛泛的情绪词糊过去。
    ///   ② **心情要比较容易改变** —— 半衰期从 10 分钟压到 **4 分钟**；对话 / 打图 / 抚摸的幅度都调大；
    ///      再加一层**反向抑制**（一种心情涨上去，相反的那几种掉 30%）。
    ///      ⚠️ 所有变化都由「他做了什么」这条因果关系驱动，**没有一处掷骰子** ——
    ///      容易翻面，但不是随机跳。
    ///
    /// 设计：
    ///   • 8 种心情各自一个 0~1 的分（**可以同时高** —— 比如"又担心又累"）；
    ///   • 主人说的话、她刚经历的事（打图结算 / miss / 摸头 / 被摸哪个部位…）都会**实时改分**，并留下原因；
    ///   • 分数按**半衰期 4 分钟**自然回落；原因 **20 分钟**过期，或这个心情掉到 0.12 以下就一起清掉；
    ///   • 给模型的是一段**话风指引**（担心→多问一句、累→话短、害羞→嘴硬但软…），
    ///     ⚠️ **不报数字**（"心情 0.6"这种她一说出来就出戏，而且会被数字闸门收拾）；
    ///   • 表情兜底：前面两道（她打的标记 / 关键词）都没结论时，用心情挑一个表情。
    ///
    /// ⚠️ 状态是静态的（整个插件一份），持久化走 <see cref="SwaetMemory"/> 的 Save/Load。
    ///   原因**不落盘**（TickCount64 跨进程没有意义）：读档后如果分数还高，补一条诚实的模糊原因，
    ///   让她知道"这股情绪是之前留下来的"，而不是当场编一个事。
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

        /// <summary>
        /// **反向抑制表**：某个心情涨上去时，它会把哪些心情压下去（按 <see cref="SuppressRatio"/> 反向掉）。
        ///
        /// 用户要求「心情要比较容易改变」—— 光往上加分不够：他刚夸完她，那点恼火得真的退下去，
        /// 否则负面分攒着不动，她永远是同一个脸色。所以加这一层：**加正分的同时削掉相反的分**。
        /// 表写成显式的一对，是为了让「为什么她会突然缓下来」一眼能解释（注释里写得出来）。
        /// </summary>
        private static readonly Dictionary<string, string[]> rivals = new()
        {
            ["happy"] = new[] { "annoyed", "down", "tired" },
            ["shy"] = new[] { "annoyed", "down" },
            ["eager"] = new[] { "annoyed", "down", "tired" },
            ["calm"] = new[] { "annoyed", "worried", "eager" },
            ["annoyed"] = new[] { "happy", "shy", "eager" },
            ["down"] = new[] { "happy", "eager", "calm" },
            ["tired"] = new[] { "eager", "happy" },
            ["worried"] = new[] { "calm", "happy" },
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

        // ------------------------------------------------------------------
        // 状态
        // ------------------------------------------------------------------

        private static readonly Dictionary<string, double> scores = new();

        /// <summary>每种心情的原因（新的在前，最多 <see cref="MaxReasons"/> 条）。</summary>
        private static readonly Dictionary<string, List<Reason>> reasons = new();

        private static long lastAt;

        /// <summary>
        /// 半衰期（毫秒）：心情 **4 分钟**回落到一半。
        ///
        /// ★ 2026-12-12 用户第 3 条：从 10 分钟压到 4 分钟 —— 「心情要比较容易改变」。
        ///   10 分钟太长：他夸完她，十分钟后还在害羞；反过来他凶完她，那股火也散不掉。
        ///   压到 4 分钟以后，一次对话 / 一局图就能把心情推过去，放着不管也会自己回平静。
        /// </summary>
        public const double HalfLifeMs = 240_000;

        /// <summary>高于这个分才会被写进 prompt（低于它的都是背景噪声）。</summary>
        public const double SpeakThreshold = 0.25;

        /// <summary>
        /// 平静的上限：底噪 0.5，聊天最多把它推到 0.58 —— 到不了「从容 / 安宁」，
        /// 这样有明确情绪时不会被一句「聊了几句」抢走主导。
        /// </summary>
        public const double CalmCap = 0.58;

        /// <summary>一种心情涨上去时，相反的心情按这个比例反向掉（见 <see cref="rivals"/>）。</summary>
        public const double SuppressRatio = 0.30;

        /// <summary>每种心情最多留几条原因（新的在前；多了 prompt 会变成一本流水账）。</summary>
        public const int MaxReasons = 3;

        /// <summary>原因最多挂多久（毫秒）：**20 分钟**。跟半衰期一样，心情是"有时效性"的，不是标签。</summary>
        public const double ReasonTtlMs = 20 * 60 * 1000;

        /// <summary>心情分数掉到这个值以下，它的原因也就没意义了 → 一起清掉。</summary>
        public const double ReasonScoreFloor = 0.12;

        /// <summary>引用他的话最多留几个字（长了会把她自己的 prompt 撑成半句复读）。</summary>
        public const int QuoteMaxChars = 12;

        /// <summary>一条原因的总长度上限（「他刚说「…」」这一层壳也要算进去）。</summary>
        private const int CauseMaxChars = 26;

        /// <summary>给 prompt 时，只有最主要的这么多个心情配「因为…」（再多就说不清了）。</summary>
        private const int MaxExplained = 2;

        /// <summary>对话类信号的幅度系数：原规则都是按用户 2026-12-12 第 3 条「明显推动」调过的。</summary>
        private const double TextScale = 1.3;

        /// <summary>
        /// 敏感部位（腰 / 大腿 / 小腿 / 脚）分岔的好感门槛：低于它算"还没到能随便碰"。
        ///
        /// 取 700 = <see cref="SwaetPetting"/> 里腰的门槛：她既然**允许**他碰了，就不该再判成「被冒犯」；
        /// 真正不让碰的情况走 pet_refuse（那条单独给不悦 + 低落）。
        /// 低好感分支只用于直接调用 / 旧数据兜底，不参与正常游戏路径。
        /// </summary>
        private const int SensitiveFavor = 700;

        /// <summary>读档后分数还挂在 threshold 以上、但原因早没了时，补的那句诚实话。</summary>
        private const string RestoredCause = "这股情绪是之前留下来的，你自己也说不太清";

        /// <summary>一条原因：她说得出口的那句短话 + 有多重 + 什么时候记的。</summary>
        private sealed class Reason
        {
            public string Text = "";

            /// <summary>强度（多次同一件事会叠加，0~1）。</summary>
            public double Weight;

            /// <summary>记下来的时刻（进程内计时，跟心情分同一套）。</summary>
            public long AtMs;
        }

        public static void Reset()
        {
            scores.Clear();
            scores["calm"] = 0.5;
            reasons.Clear();
            lastAt = Environment.TickCount64;
            lastRefusalMs = 0;
        }

        /// <summary>按时间自然回落（每次用之前先调它），顺带把过期的原因清掉。</summary>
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
            {
                PruneReasons(now);
                return;
            }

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

            PruneReasons(now);
        }

        /// <summary>
        /// 过期的原因清掉：**20 分钟**以上，或者这个心情已经掉到 <see cref="ReasonScoreFloor"/> 以下。
        /// 后者是必要的 —— 分数没了原因还留着，她就会拿一件早就过去的事解释现在的心情。
        /// </summary>
        private static void PruneReasons(long now)
        {
            if (reasons.Count == 0)
                return;

            foreach (string kind in new List<string>(reasons.Keys))
            {
                List<Reason> list = reasons[kind];

                list.RemoveAll(r => now - r.AtMs >= ReasonTtlMs);

                if (list.Count == 0 || ScoreOf(kind) < ReasonScoreFloor)
                    reasons.Remove(kind);
            }
        }

        // ------------------------------------------------------------------
        // 改分 + 记原因
        // ------------------------------------------------------------------

        /// <summary>
        /// 改分（正数加重、负数减轻），夹在 0~1。
        ///
        /// <paramref name="cause"/> = **给她自己看的一句短话**（「他刚说「别烦我」」「他这把全连了」
        /// 「他摸你的脸」「他这局断了好几次」）。只在**往上加分**时记下来：分掉下去的原因就是
        /// 「压它的那件事」，不用单独解释一遍。
        ///
        /// ★ 加正面分时还会按 <see cref="SuppressRatio"/> 反过来压低 <see cref="rivals"/> 里那几种心情。
        /// </summary>
        public static void Bump(string kind, double amount, string? cause = null)
        {
            Decay();

            if (!cn.ContainsKey(kind) || Math.Abs(amount) < 1e-9)
                return;

            Apply(kind, amount);

            if (amount <= 0)
                return;

            if (!string.IsNullOrWhiteSpace(cause))
                Remember(kind, cause!, amount);

            if (!rivals.TryGetValue(kind, out string[]? others))
                return;

            foreach (string other in others)
                Apply(other, -amount * SuppressRatio);
        }

        /// <summary>只改分：不记原因、不触发反向抑制（内部用，避免递归）。</summary>
        private static void Apply(string kind, double amount)
        {
            scores.TryGetValue(kind, out double cur);

            // ★ 2026-12-12：平静是**底噪**，不能被一句接一句的「聊了几句」堆到「从容 / 安宁」，
            //   否则他刚夸完她，胶囊还显示平静，看起来像心情没变。
            double cap = kind == "calm" ? CalmCap : 1.0;
            double v = Math.Clamp(cur + amount, 0, cap);

            if (v < 0.02)
                scores.Remove(kind);
            else
                scores[kind] = v;
        }

        /// <summary>
        /// 记一条原因：同一句话只留一条（重复出现就把强度叠上去，并挪到最前面），每种心情最多 3 条。
        /// 「他说了两遍别烦我」比「他只说了一次」更重 —— 所以叠强度，而不是堆三条一样的。
        /// </summary>
        private static void Remember(string kind, string text, double weight)
        {
            string clean = Squash(text, CauseMaxChars);

            if (clean.Length == 0)
                return;

            if (!reasons.TryGetValue(kind, out List<Reason>? list))
                reasons[kind] = list = new List<Reason>();

            double carried = 0;

            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Text != clean)
                    continue;

                carried = list[i].Weight;
                list.RemoveAt(i);
                break;
            }

            list.Insert(0, new Reason
            {
                Text = clean,
                Weight = Math.Clamp(carried + weight, 0, 1),
                AtMs = Environment.TickCount64,
            });

            while (list.Count > MaxReasons)
                list.RemoveAt(list.Count - 1);
        }

        public static double ScoreOf(string kind) => scores.TryGetValue(kind, out double v) ? v : 0;

        /// <summary>某个心情最强的那个原因（她自己的话）；没有就 null。</summary>
        public static string? ReasonOf(string kind)
        {
            Decay();
            return Strongest(kind)?.Text;
        }

        /// <summary>某个心情现在的全部原因（新的在前，最多 3 条；测试 / 侧边栏排查用）。</summary>
        public static IReadOnlyList<string> ReasonsOf(string kind)
        {
            Decay();

            if (!reasons.TryGetValue(kind, out List<Reason>? list) || list.Count == 0)
                return Array.Empty<string>();

            var texts = new List<string>(list.Count);

            foreach (Reason r in list)
                texts.Add(r.Text);

            return texts;
        }

        /// <summary>现在最主导的那个心情是**因为什么**（侧边栏 / 日志用；没有就 null）。</summary>
        public static string? DominantReason()
        {
            Decay();

            var (kind, _, _) = Dominant();
            string? own = ReasonOf(kind);

            if (own != null)
                return own;

            // 主导的那个（可能是平静底噪）没留原因时，退一步给「正在说出口的心情」里最强的一条：
            // 他问「你怎么了」的时候，能拿出来解释的只有那些真的被什么事推动过的心情。
            string? best = null;
            double bestScore = 0;

            foreach (string k in Kinds)
            {
                double v = ScoreOf(k);

                if (v < SpeakThreshold || v <= bestScore)
                    continue;

                if (ReasonOf(k) is not { } text)
                    continue;

                bestScore = v;
                best = text;
            }

            return best;
        }

        private static Reason? Strongest(string kind)
        {
            if (!reasons.TryGetValue(kind, out List<Reason>? list) || list.Count == 0)
                return null;

            Reason best = list[0];

            foreach (Reason r in list)
            {
                // 强度优先；一样强就用新的那条（列表本来就是新的在前）
                if (r.Weight > best.Weight + 1e-9)
                    best = r;
            }

            return best;
        }

        // ------------------------------------------------------------------
        // 输入：他说的话 / 她经历的事
        // ------------------------------------------------------------------

        /// <summary>
        /// 主人说了一句话 → 心情实时变化（关键词是"他的话里有什么信号"）。
        /// ⚠️ 规则要**一眼能解释**，别搞成黑盒：每一条都带一句「为什么」，她才知道自己在气什么 / 高兴什么。
        /// </summary>
        public static void ApplyUserText(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            string t = text!;

            // 引用他的话时先压到 12 字：原因要短，不然 prompt 里就变成半句复读。
            string said = Squash(t, QuoteMaxChars);

            // ★ 2026-12-12 第 3 条：对话的幅度整体 ×1.3 —— 聊几句就能明显推动心情。
            void Say(string kind, double amount, string? cause = null) => Bump(kind, amount * TextScale, cause);

            // 他不好受 → 她担心/低落，而且**收住**玩闹
            if (Hits(t, "心情不好", "难过", "难受", "想哭", "委屈", "崩了", "压力", "焦虑", "烦", "郁闷", "不开心", "emo"))
            {
                Say("worried", 0.45, "他刚说「" + said + "」");
                Say("down", 0.30, "他刚说「" + said + "」");
                Say("happy", -0.30);
                Say("eager", 0.10, "他想找个人说说");
            }

            // 他累了 / 熬夜 → 她也跟着累、担心
            if (Hits(t, "累", "疲惫", "困", "想睡", "睡不着", "失眠", "熬夜"))
            {
                Say("tired", 0.45, "他说他很累");
                Say("worried", 0.15, "他说他很累");
            }

            // 他开心 → 她也开心
            if (Hits(t, "开心", "高兴", "好爽", "赢了", "过了", "通过了", "太好了", "哈哈"))
            {
                Say("happy", 0.45, "他刚说「" + said + "」");
                Say("worried", -0.20);
                Say("down", -0.20);
            }

            // 他夸她 / 对她好 → 开心 + 害羞（傲娇）
            if (Hits(t, "厉害", "可爱", "喜欢你", "谢谢", "乖", "好看", "好听", "抱抱", "陪我"))
            {
                Say("shy", 0.40, "他夸你了");
                Say("happy", 0.30, "他夸你了");
                Say("annoyed", -0.20);
            }

            // 他凶她 / 说讨厌 → 不高兴 + 低落
            if (Hits(t, "讨厌你", "滚", "闭嘴", "烦人", "别烦我", "没用的", "笨蛋"))
            {
                Say("annoyed", 0.40, "他刚说「" + said + "」");
                Say("down", 0.20, "他刚说「" + said + "」");
                Say("happy", -0.25);
            }

            // 他来找她做事 / 问她 → 想凑近
            if (Hits(t, "帮我", "能不能", "推荐", "教我", "陪我", "一起", "怎么办"))
                Say("eager", 0.25, "他来找你帮忙了");

            // ★ 2026-12-12 第 3 条补的几类明确信号（之前只认上面那几条，情绪的"为什么"太粗）
            // 他道歉 / 求和 → 火气直接下去（这是心情最容易翻面的一个入口）
            if (Hits(t, "对不起", "抱歉", "是我不好", "我错了", "别生气", "原谅我", "别气"))
            {
                Say("annoyed", -0.50);
                Say("down", -0.15);
                Say("happy", 0.15, "他跟你道歉了");
                Say("calm", 0.20, "他跟你道歉了");
            }

            // 他说想她 → 亲近 + 高兴 + 一点害羞
            if (Hits(t, "想你", "想见你", "想抱你", "在等你"))
            {
                Say("eager", 0.45, "他说想你");
                Say("happy", 0.28, "他说想你");
                Say("shy", 0.18, "他说想你");
            }

            // 他问她自己的事（今天怎么样 / 你怎么了 / 你喜欢什么）→ 她愿意说、想凑近
            if (Hits(t, "你怎么了", "你今天", "你在干嘛", "你在做什么", "你还好吗", "你开心吗", "你喜欢", "睡得好吗", "吃了吗"))
            {
                Say("eager", 0.30, "他问你的事");
                Say("shy", 0.18, "他问你的事");
                Say("happy", 0.12, "他问你的事");
            }

            // 他敷衍（就一个「嗯 / 哦」）→ 有点不悦 + 失落，也不太想凑上去了
            if (IsPerfunctory(t))
            {
                Say("annoyed", 0.22, "他敷衍地回了你一句");
                Say("down", 0.12, "他敷衍地回了你一句");
                Say("eager", -0.12);
            }

            // 他说要走了 / 下线 / 晚安 → 舍不得（低落 + 亲近）
            if (Hits(t, "再见", "拜拜", "晚安", "先走了", "下线了", "我去睡了", "睡觉了", "不聊了"))
            {
                // 低落给得比亲近多：亲近会反过来压低落（见 rivals），不加大一点就显不出来"舍不得"
                Say("down", 0.30, "他说要走了");
                Say("eager", 0.25, "他说要走了");
                Say("worried", 0.15, "他说要走了");
            }

            // 平常的交流 → 慢慢回到平静
            Say("calm", 0.10, "聊了几句，慢慢缓下来了");
        }

        /// <summary>
        /// 她刚经历的事（打图事件 / 互动）→ 心情变化。
        ///
        /// <paramref name="part"/> = 被摸的部位（中文名，来自 <see cref="SwaetPetting"/> 的 zone.Name）：
        /// 头和腰被摸是**两件完全不同的事**，不能再一律「害羞 +0.45」。
        /// </summary>
        public static void ApplyEvent(string kind, double acc = 0, int miss = 0, bool fullCombo = false, string? part = null)
        {
            switch (kind)
            {
                // 摸头本身就是摸头，不需要部位名
                case "headpat":
                    PetPart(null);
                    break;

                case "pet":
                    PetPart(part);
                    break;

                case "headpat_refuse":
                case "pet_refuse":
                    RefusePet();
                    break;

                case "finish":
                    // ★ 2026-12-12：结算的起伏比之前大得多（打得漂亮她真的会高兴起来）
                    if (fullCombo || acc >= 99.5)
                    {
                        Bump("happy", 0.55, "他这把全连了");
                        Bump("shy", 0.25, "他这把打得太干净了");
                    }
                    else if (acc >= 97)
                    {
                        Bump("happy", 0.30, "他这把打稳了");
                    }
                    else if (acc >= 90)
                    {
                        Bump("calm", 0.15, "他这把打完了");
                    }
                    else if (acc > 0)
                    {
                        // acc 为 0 是"一个键都没判定"的假数据，不能据此让她难过（见 AGENTS.md）
                        Bump("worried", 0.30, "他这局打得不顺");
                        Bump("down", 0.22, "他这局断了好几次");
                    }

                    break;

                case "miss":
                    Bump("worried", 0.22, "他又漏了");
                    break;

                case "break":
                    Bump("worried", 0.18, "他这把断连了");
                    break;

                case "lowhp":
                    Bump("worried", 0.28, "他这局血一直不多");
                    Bump("tired", 0.10, "看他打得这么吃力，你也跟着累");
                    break;
            }
        }

        /// <summary>他碰了她一下（按部位给不同的心情）。</summary>
        private static void PetPart(string? part)
        {
            string name = PartName(part);

            switch (name)
            {
                // 头 / 脸 / 手：最没防备的地方 → 害羞 + 开心
                case "头":
                    Bump("shy", 0.55, "他摸你的头");
                    Bump("happy", 0.30, "他摸你的头");
                    break;

                case "脸":
                    Bump("shy", 0.55, "他摸你的脸");
                    Bump("happy", 0.32, "他摸你的脸");
                    break;

                case "手":
                    Bump("shy", 0.50, "他牵着你的手");
                    Bump("happy", 0.30, "他牵着你的手");
                    break;

                // 肩膀 / 手臂：安抚 → 平静 + 亲近，只有一点害羞
                case "肩膀":
                    Bump("calm", 0.35, "他捏了捏你的肩膀");
                    Bump("eager", 0.30, "他手搭在你肩上");
                    Bump("shy", 0.15, "他靠得有点近");
                    break;

                case "手臂":
                    Bump("calm", 0.35, "他碰了碰你的手臂");
                    Bump("eager", 0.30, "他挨着你站得挺近");
                    Bump("shy", 0.15, "他靠得有点近");
                    break;

                // 腰 / 大腿 / 小腿 / 脚：敏感 —— 关系还浅是被冒犯，关系深是心动。
                // 同一下抚摸，在她心里到底是什么，取决于「她跟他到哪一步了」，不是部位本身。
                case "腰":
                case "大腿":
                case "小腿":
                case "脚":
                    Bump("shy", 0.35, "他碰了你的" + name);

                    if (FavorSnapshot() >= SensitiveFavor)
                        Bump("happy", 0.45, "他摸你的" + name + "，你没躲");
                    else
                    {
                        Bump("annoyed", 0.52, "他碰了你不让碰的" + name);
                        Bump("down", 0.15, "他越界了");
                    }

                    break;

                default:
                    Bump("shy", 0.40, "他碰了你一下");
                    Bump("happy", 0.22, "他碰了你一下");
                    break;
            }
        }

        /// <summary>她没让他碰 → 不高兴 + 低落（被冒犯不是"有点害羞"）。</summary>
        private static void RefusePet()
        {
            Bump("annoyed", 0.42, "他碰了你不想被碰的地方");
            Bump("down", 0.30, "他手伸过来的时候你没让");
            Bump("shy", 0.12, "他的手离得太近了");
        }

        /// <summary>部位名归一化（<see cref="SwaetPetting"/> 的 zone.Name 之外，也容得下别的叫法）。</summary>
        private static string PartName(string? part) => part switch
        {
            null or "" => "头",
            "头部" => "头",
            "脸颊" or "脸" => "脸",
            "手指" or "手" => "手",
            "双肩" or "肩" or "肩膀" => "肩膀",
            "胳膊" or "手臂" => "手臂",
            "腿" or "大腿" => "大腿",
            "小腿" => "小腿",
            "腰" or "腰侧" => "腰",
            "脚" or "脚踝" or "足" => "脚",
            _ => "头",
        };

        /// <summary>
        /// 好感度快照（她自己的状态里记着一份；-1 = 还不知道 → 按"关系还浅"处理）。
        /// 只用于决定敏感部位是"被冒犯"还是"心动"，不参与任何数据计算。
        /// </summary>
        private static int FavorSnapshot()
        {
            int favor = SwaetMind.State.Favor;
            return favor < 0 ? 0 : favor;
        }

        /// <summary>
        /// 给模型的一段话风指引（**不带数字、不带机制词**）。
        /// 没有任何心情超过阈值时返回空串。
        /// </summary>
        public static string Describe()
        {
            Decay();

            // 按分数从高到低排：最主导的心情排在最前面
            var ranked = new List<(string Kind, double Score)>();

            foreach (string k in Kinds)
            {
                double v = ScoreOf(k);

                if (v >= SpeakThreshold)
                    ranked.Add((k, v));
            }

            if (ranked.Count == 0)
                return "";

            ranked.Sort((a, b) => b.Score.CompareTo(a.Score));

            // ★ 2026-12-12：只要还有别的情绪在，就别把「平静」列进去 ——
            //   「又害羞又平静」读起来像两个人；平静只在真的没别的情绪时才说。
            bool hasActive = false;

            foreach (var item in ranked)
            {
                if (item.Kind != "calm")
                {
                    hasActive = true;
                    break;
                }
            }

            if (hasActive)
                ranked.RemoveAll(x => x.Kind == "calm");

            if (ranked.Count == 0)
                return "";

            // ★ 2026-12-12 第 3 条：她自己得知道「为什么」，而且要说得出口。
            //   名额只给 1~2 个心情（全都挂上，prompt 会变成一本解释账），而且：
            //   • 先给**不是平静**的心情 —— 平静的原因多半只是"聊了几句"，说明不了什么；
            //   • 同一件事推起来的两个心情，那句原因只说一次（不然同一句引语会念两遍）。
            var explain = new Dictionary<string, string>();
            var usedWhy = new HashSet<string>(StringComparer.Ordinal);

            // 第一轮只看"不是平静"的心情，第二轮才轮到平静（平静当底噪时常常也在榜上）
            foreach (bool calmPass in new[] { false, true })
            {
                foreach (var (kind, _) in ranked)
                {
                    if (explain.Count >= MaxExplained)
                        break;

                    if ((kind == "calm") != calmPass || explain.ContainsKey(kind))
                        continue;

                    string? why = ReasonOf(kind);

                    if (string.IsNullOrEmpty(why) || !usedWhy.Add(why!))
                        continue;

                    explain[kind] = why!;
                }
            }

            var parts = new List<string>();

            foreach (var (kind, value) in ranked)
            {
                string line = Degree(value) + NameOf(kind, value);

                if (explain.TryGetValue(kind, out string? why))
                    line += "——因为" + why;

                parts.Add(line);
            }

            var sb = new StringBuilder();
            sb.Append("【你现在的心情】（这是**你此刻真实的感受**，可以有不止一样：")
              .Append(string.Join("；", parts))
              .Append("）\n");
            sb.Append("⚠️ 上面每个「因为」就是**这件事到底怎么落在你身上**的：他要问「你怎么了」「为什么不高兴」，")
              .Append("就照那一条说 —— 别编别的事、别换成泛泛的情绪词，也不许报任何数字。\n");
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

                // 平静是底噪：只有它明显高于其它、或者其它都很低时才让它当主导。
                // ★ 2026-12-12：从 ×0.85 改成 ×0.55 —— 用户要求心情容易改变；
                //   之前 0.85 会让「他说谢谢 → 她害羞 0.52」仍然输给平静 0.63×0.85，
                //   胶囊一直显示「从容」，看起来像没反应。
                if (k == "calm")
                    v *= 0.55;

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
        /// 映射到 <see cref="SwaetEmotion"/> 支持的那几种（sad/angry/laugh/shy）。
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

        /// <summary>日志用的一行（这里可以带数字和原因，只进日志）。</summary>
        public static string LogLine()
        {
            Decay();

            var parts = new List<string>();

            foreach (string k in Kinds)
            {
                double v = ScoreOf(k);

                if (v < 0.02)
                    continue;

                string? why = ReasonOf(k);
                parts.Add(why == null ? $"{k}={v:F2}" : $"{k}={v:F2}（{why}）");
            }

            return parts.Count == 0 ? "（平静）" : string.Join(" ", parts);
        }

        // ==================== 持久化（交给 SwaetMemory 存）====================

        public static Dictionary<string, double> Snapshot() => new(scores);

        public static long SnapshotAt => lastAt;

        public static void Restore(Dictionary<string, double>? saved, long atMs)
        {
            scores.Clear();
            reasons.Clear();

            if (saved != null)
            {
                foreach (var kv in saved)
                {
                    if (cn.ContainsKey(kv.Key) && kv.Value > 0)
                        scores[kv.Key] = Math.Clamp(kv.Value, 0, kv.Key == "calm" ? CalmCap : 1);
                }
            }

            if (scores.Count == 0)
                scores["calm"] = 0.5;

            // 时间戳是"进程内计时"（TickCount64），跨进程没有意义 → 用"刚更新过"处理
            lastAt = atMs > 0 ? atMs : Environment.TickCount64;
            Decay();
            SeedRestoredReasons();
        }

        /// <summary>
        /// 读档后：分数还挂着、可原因（上一次的开机时间戳）已经没了。
        /// 这时候**给她一句诚实的模糊原因**，别让她拿一件编出来的事解释这股情绪。
        /// </summary>
        private static void SeedRestoredReasons()
        {
            foreach (string k in Kinds)
            {
                if (ScoreOf(k) < SpeakThreshold)
                    continue;

                Remember(k, RestoredCause, 0.5);
            }
        }

        /// <summary>
        /// 测试用：把"上次更新时间"往前推（模拟过了这么久），好验证半衰期回落。
        /// 原因的时间戳一起往前推 —— 它们是同一时刻记下来的，不然测不出 20 分钟过期。
        /// </summary>
        public static void DebugAdvance(double ms)
        {
            lastAt -= (long)ms;

            foreach (List<Reason> list in reasons.Values)
            {
                foreach (Reason r in list)
                    r.AtMs -= (long)ms;
            }
        }

        /// <summary>
        /// 心情差到「破罐破摔」时，结算可以不评 —— 但必须**很难触发**：
        /// 恼火很高 + 低落/困倦也高，掷到 12% 才中，而且 30 分钟最多一次。
        ///
        /// 用户 2026-12-12 第 4 条：「心情过糟糕时可以破罐破摔式地拒绝评价图，但这个要难点触发」。
        /// 这里只做**门槛判断**（纯函数，测试可传固定 roll）；真正说哪句在 <see cref="RefusalLine"/>。
        ///
        /// ⚠️ 2026-12-12 第 3 条把心情调得更灵敏之后，这里的门槛**没有放松**：
        ///   低落的要求从 0.35 提到 0.42，好抵消对话幅度 ×1.3 带来的整体抬高。
        /// </summary>
        public static bool WouldRefuse(double roll, out string why)
        {
            Decay();

            double annoyed = ScoreOf("annoyed");
            double down = ScoreOf("down");
            double tired = ScoreOf("tired");

            bool moodBad = annoyed >= 0.72 && (down >= 0.42 || tired >= 0.62);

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

        /// <summary>测试里可替换成固定值，好断言「拒绝评价」的概率行为（默认真随机）。</summary>
        public static Func<double> Roll { get; set; } = () => Random.Shared.NextDouble();

        /// <summary>测试用完恢复成真随机。</summary>
        public static void UseDefaultRoll() => Roll = () => Random.Shared.NextDouble();

        /// <summary>真正出口前的闸门：心情 + 随机 + 30 分钟冷却。</summary>
        public static bool TryRefuse(out string why)
        {
            long now = Environment.TickCount64;

            if (lastRefusalMs > 0 && now - lastRefusalMs < 30 * 60 * 1000)
            {
                why = "刚破罐破摔过一次（30 分钟内不再来）";
                return false;
            }

            if (!WouldRefuse(Roll(), out why))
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

        /// <summary>
        /// 敷衍的应答：就一个「嗯 / 哦 / 噢 / 呃…」（不超过三个字，而且全是语气词）。
        /// 这不是"他说了什么"，是"他根本没接话"——对她来说这件事本身就有分量。
        /// </summary>
        private static bool IsPerfunctory(string text)
        {
            string clean = text.Trim().Trim('。', '，', ',', '.', '…', '~', '！', '!', '?', '？', ' ', '\n', '\r', '\t');

            if (clean.Length == 0 || clean.Length > 3)
                return false;

            foreach (char c in clean)
            {
                if ("嗯哦喔噢额唔呃啊哈呵嘿".IndexOf(c) < 0)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// 把换行 / 连续空格压掉，超长按 <paramref name="max"/> 截断（最后一个字换成省略号）。
        /// 原因和"引用他的话"都要过这一道：prompt 里塞不下长句，换行还会把整块结构撑坏。
        /// </summary>
        private static string Squash(string text, int max)
        {
            var sb = new StringBuilder(text.Length);

            foreach (char c in text)
            {
                if (c is '\n' or '\r' or '\t')
                {
                    if (sb.Length > 0 && sb[^1] != ' ')
                        sb.Append(' ');

                    continue;
                }

                sb.Append(c);
            }

            string s = sb.ToString().Trim();

            while (s.Contains("  ", StringComparison.Ordinal))
                s = s.Replace("  ", " ", StringComparison.Ordinal);

            return s.Length <= max ? s : s[..(max - 1)] + "…";
        }
    }
}
