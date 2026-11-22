using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SwaetPet
{
    /// <summary>主人对她提的要求（不是"聊天内容"，是**要他照做的事**）。</summary>
    public enum RequestKind
    {
        None,
        BeQuiet,      // 别说话 / 安静 / 闭嘴
        StopQuiet,    // 可以说话了
        NoScold,      // 别骂我 / 别凶 / 温柔点 / 别毒舌
        NoAsk,        // 别问了 / 别查户口
        NoComfort,    // 别安慰我 / 别讲大道理
        NoPlayful,    // 正经点 / 别撒娇 / 别卖萌
        NoGameTalk,   // 别提游戏 / 别聊图
        SpeakLess,    // 说短点 / 话少点 / 简短点
        SpeakMore,    // 多说点 / 详细点
        CallMe,       // 叫我 xx / 别叫我主人
        Praise,       // 夸我
        Scold,        // 骂我（他主动要的）
        Comfort,      // 安慰我
        Look,         // 看看屏幕
        Custom,       // 其它要求（LLM 提炼成一句人话）
    }

    /// <summary>她答不答应。**由心情 + 关系 + 这件事的紧急程度决定**，不是有求必应。</summary>
    public enum Compliance
    {
        Obey,     // 答应，照做
        Grumble,  // 嘴上不情愿 / 嘟囔，但还是照做
        Refuse,   // 不答应（这次不做）
    }

    /// <summary>
    /// 「推荐」到底在推荐什么。用户 2026-11-06：
    /// 「推荐一个 nanahira 的歌」被她当成「推荐一张图打」，拿谱库候选硬答。
    /// 所以先分领域，只有 <see cref="Map"/> 才允许进谱库推荐模板。
    /// </summary>
    public enum RecommendTarget
    {
        None,
        Map,
        Music,
        Other,
    }

    /// <summary>
    /// 「推荐一张图打」里带的**条件**（用户 2026-10-24：他让推荐 rf10 的切图，她给了 3.7 星）。
    /// </summary>
    public readonly record struct MapRequest(
        bool Want,
        double LevelStar,   // 档位换算出来的**星数粗筛中心**（不是真报告里的 rework 值）
        string LevelLabel,  // "Reform 10" / "LN 10" / ""
        string Pattern,     // "chordstream" / "LN" / "jack" / "jump" / "tech" / ""
        int Keys,           // 0 = 不限
        string Raw)
    {
        /// <summary>他说的是「适合我水平 / 我能打」——要结合他自报的水平，不是只看现在这张图的星数。</summary>
        public bool SuitSelf { get; init; }
    }

    /// <summary>
    /// 先判断他是在要「谱面推荐」「歌 / 音乐推荐」还是别的推荐。
    /// 这一步只做**领域分流**，不生成任何回答模板。
    /// </summary>
    public static class RecommendIntent
    {
        private static readonly string[] request_marks =
        {
            "推荐", "来一", "来点", "找一", "找点", "挑", "选", "换一", "有什么", "哪张", "哪首",
            "给点", "想听", "听什么", "练什么", "玩什么", "打什么", "打哪",
        };

        private static readonly string[] music_marks =
        {
            "歌", "歌曲", "曲子", "音乐", "歌手", "专辑", "唱", "song", "artist", "vocal", "band",
            "乐团", "作曲", "翻唱", "remix", "歌单", "听什么", "哪首",
        };

        private static readonly string[] map_marks =
        {
            "图", "谱", "打图", "打歌", "星", "难度", "键型", "mania", "rf", "reform", "ln",
            "段", "bpm", "jack", "tech", "长条", "纵连", "双押", "切图", "4k", "5k", "6k", "7k",
            "8k", "9k", "打什么", "打哪张", "打哪首", "哪张", "换一张", "来一张", "找一张",
            "选一张", "挑一张", "有什么图", "练什么",
        };

        public static RecommendTarget Classify(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return RecommendTarget.None;

            string t = text!.Trim();

            // ★ 2026-11-08：「我的谱面推荐难度是多少」里的「推荐」不是让他推荐一张图，
            //   「难度」也不是当前图的数据 —— 它问的是谱面列表里的 Recommended 星数。
            //   以前这里会进 Map 分支，捞六个候选硬答；现在先排除。
            if (SwaetRemarkGate.AsksAboutRecommendedDifficulty(t))
                return RecommendTarget.None;

            if (!containsAny(t, request_marks))
                return RecommendTarget.None;

            // 「一首 / 哪首 / 歌单」是明确的音乐形状；即使句子里带了「打图」，
            // 也是在问「适合打图的歌」，不能反过来塞谱库候选。
            bool music = containsAny(t, music_marks)
                         || Regex.IsMatch(t, @"一?首|哪首|歌单|听什么", RegexOptions.IgnoreCase);

            bool map = containsAny(t, map_marks)
                       || Regex.IsMatch(t, @"(?:推荐|来|找|选|挑|给).{0,5}一张");

            if (music)
                return RecommendTarget.Music;

            if (map)
                return RecommendTarget.Map;

            return RecommendTarget.Other;
        }

        private static bool containsAny(string text, string[] marks)
        {
            foreach (string mark in marks)
            {
                if (text.Contains(mark, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }

    /// <summary>搜索词：把「推荐一个 X 的歌」压成「X 歌曲」，别把「推荐」带进查询。</summary>
    public static class MusicRequest
    {
        public static string SearchQuery(string? text)
        {
            if (RecommendIntent.Classify(text) != RecommendTarget.Music)
                return "";

            string q = text!.Trim();

            q = Regex.Replace(q,
                @"(推荐|给我|帮我|请|你|我想|想听|来|找|挑|选|换|有什么|哪首|一首|几首|一个|一些|点|的|歌|歌曲|曲子|音乐|歌手|专辑|呗|吧|吗|呀|啊|呢|一下|好听)",
                " ");

            q = Regex.Replace(q, @"\s+", " ").Trim().Trim('，', ',', '。', '！', '!', '？', '?', '～', '~');

            return q.Length >= 2 ? q + " 歌曲" : "";
        }
    }


    /// <summary>一条被识别出来的要求（纯数据，方便单测）。</summary>
    public sealed class PlayerRequest
    {
        public RequestKind Kind = RequestKind.None;

        /// <summary>他的原话（截断到 40 字，进 prompt 用）。</summary>
        public string Raw = "";

        /// <summary>自由要求的一句话（LLM 提炼），比如「别用那种哄小孩的语气」。</summary>
        public string Note = "";

        /// <summary>生效时长（秒）。0 = 一次性（夸我 / 骂我 / 看看）。</summary>
        public double Seconds;

        /// <summary>紧急程度 0~2（马上 / 赶紧 / 他正在打图时 +1）。</summary>
        public int Urgency;

        /// <summary>「叫我 xx」里的称呼。</summary>
        public string Target = "";

        /// <summary>命中的规则词（日志/测试用）。</summary>
        public string Evidence = "";
    }

    /// <summary>
    /// 任务识别 + 执行决策（用户 2026-10-24 第 1 条）：
    /// 「让她能识别玩家让她做的各种任务……要让她能识别玩家对她提出的**所有要求**，
    ///  并根据**心情**和**当前任务的紧急程度**选择执行」。
    ///
    /// 做法分三层，避免"每句话都多花一次接口"：
    ///   ① **规则**：能一眼看出来的（别说话 / 别骂我 / 正经点 / 说短点 / 叫我 xx …）立刻认，零延迟；
    ///   ② **LLM 兜底**：像"要求"但规则没认出来（含 别 / 不要 / 给我 / 以后 / 你要…）→ 一次小请求抽 JSON；
    ///   ③ **决策**：关系 + 当前心情 + 紧急程度 → 答应 / 嘟囔着答应 / 不答应。
    ///      **不是有求必应** —— 她正不高兴时可以顶一句；答应了的会记进"待办"（带过期时间），
    ///      聊天和打图评论都要遵守。
    ///
    /// ⚠️ 写进 prompt 的话必须像**角色自己的记忆**，不许出现"要求 / 规则 / 识别 / 权重"这些词
    ///   （她一张嘴说"我识别到你的要求"就不是人了）。
    /// </summary>
    public static class SwaetRequest
    {
        /// <summary>一条生效中的要求。</summary>
        private sealed class Active
        {
            public RequestKind Kind;
            public string Note = "";
            public string Target = "";
            public long UntilMs;
            public Compliance How;
            public string Raw = "";
        }

        private static readonly List<Active> active = new();

        /// <summary>上一句话的处理结果（给这一轮 prompt 用；下一句会覆盖）。</summary>
        private static string turnNote = "";

        /// <summary>
        /// **上一句在聊什么**（吃饭 / 睡觉 / 谱面 …），由聊天那条路在 <see cref="Parse"/> 之前填。
        /// 为什么需要：他说「别催了」的时候，光看这四个字根本不知道**在催什么** ——
        /// 得回头看他俩刚才聊的话题，才知道是「别再催吃饭」还是「别再催睡觉」。
        /// </summary>
        public static string ContextTopic = "";

        /// <summary>「别说话」到什么时候（毫秒时间戳，0 = 没在安静）。</summary>
        private static long quietUntilMs;

        // ==================== 规则识别 ====================

        /// <summary>
        /// 这句话**像不像**在提要求（决定要不要走 LLM 兜底）。
        /// 宁可多判一点（一次小请求），也别漏掉"你以后别用那种语气"这种。
        /// </summary>
        public static bool LooksLikeRequest(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            string t = text!.Trim();

            if (t.Length > 60)
                return false;

            foreach (string w in new[]
                     {
                         "别", "不要", "不准", "不许", "不能", "不准再", "给我", "你要", "你得", "你以后", "以后",
                         "等下", "待会", "现在开始", "从现在", "正经", "温柔", "夸我", "骂我", "安慰", "叫我",
                         "闭嘴", "安静", "说短", "说长", "多说", "少说", "详细", "换个话题", "别提", "别聊",
                         "能不能", "可不可以", "语气", "态度", "小声", "大声", "慢一点", "快一点", "一点", "一些",
                         "每次", "暂时", "先别", "停一下", "换个说法", "别太", "少一点", "多一点",
                     })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 「打图的时候别说话 / 打歌别出声 / 玩的时候别评价」—— 只停**打图评论**。
        ///
        /// ⚠️ 和「别说话」分开：后者是整个人安静（连选歌、日常都不开口），
        ///   而他在打图时真正想要的多半是「别在我打的时候碎嘴」，聊天仍然可以聊。
        /// </summary>
        public static bool HitsGameTalkMute(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            string t = text!.Trim();

            bool game = t.Contains("打图", StringComparison.Ordinal)
                        || t.Contains("打歌", StringComparison.Ordinal)
                        || t.Contains("玩图", StringComparison.Ordinal)
                        || t.Contains("玩歌", StringComparison.Ordinal)
                        || t.Contains("打的时候", StringComparison.Ordinal)
                        || t.Contains("玩的时候", StringComparison.Ordinal);

            if (!game)
                return false;

            foreach (string w in new[]
                     {
                         "别说话", "不要说话", "别出声", "闭嘴", "少说", "安静",
                         "别评价", "别吐槽", "别点评", "别念", "别bb", "别BB",
                     })
            {
                if (t.Contains(w, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            // 「别在打图的时候说话 / 打的时候不要评价」——动词被条件隔开了，得看句式：
            // 「别 / 不要 / 少 / 不许」+ 8 字以内 + 「说话 / 出声 / 评价 …」。
            return Regex.IsMatch(t, @"(别|不要|少|不许|不准|不用)[^，。！？]{0,8}(说话|出声|评价|吐槽|点评|念|bb)");
        }

        /// <summary>
        /// 「先别说这个了 / 换个话题 / 聊点别的」——这是**换话题**，不是叫他闭嘴。
        ///
        /// ⚠️ 用户 2026-10-24 上下文实锤：`先别说` 以前被 <see cref="SwaetBrain.ParseCommand"/>
        ///    当成"安静"指令（≤16 字，当场闭嘴 10 分钟，连打图评论都停），
        ///    而 Chat 里 <see cref="Parse"/> 的 `hitQuiet` 也认「先别说」——
        ///    于是「先别说这个了，陪我说点别的」直接把她整安静了，后面的"换个话题"根本没机会执行。
        /// </summary>
        public static bool IsTopicDismissal(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            string t = text!.Trim();

            foreach (string w in new[]
                     {
                         "别说这个", "别说那个", "别说这些", "别说那些", "别说这事", "别说那事",
                         "别提这个", "别提那个", "不提这个", "不说这个", "不说这件事",
                         "别说这个话题", "换个话题", "换一个话题", "聊点别的", "说点别的", "聊别的",
                         "不想聊这个", "不想说这个",
                     })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 「推荐一张图打」的**条件解析**（纯函数，测试直接调）：
        /// 推荐 / 来一张 / 找一张 / 一张…打；rf10 / reform 10 / 米10 / 面10 / ln10 / 10段；
        /// 切段 / 切分 / 切图 / 长条 / LN / jack / 纵连 / 跳 / 双押 / tech；4K~9K。
        ///
        /// ⚠️ 用户 2026-10-24 实锤：他说「帮我推荐一张 **rf10 的切图**来打」，她给了 **3.70 星**的图，
        ///    还硬说「就是你自报的 rf10 那档」—— 因为她压根没解析"rf10"，只按**当前选中的星数**筛。
        /// </summary>
        public static MapRequest ParseMapRequest(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return default;

            string t = text!.Trim();

            // 只处理**谱面**推荐；「推荐一个 nanahira 的歌」是音乐，不能进谱库候选。
            if (RecommendIntent.Classify(t) != RecommendTarget.Map)
                return default;

            bool want = t.Contains("推荐", StringComparison.Ordinal)
                        || t.Contains("来一张", StringComparison.Ordinal)
                        || t.Contains("找一张", StringComparison.Ordinal)
                        || t.Contains("给我张", StringComparison.Ordinal)
                        || t.Contains("选一张", StringComparison.Ordinal)
                        || t.Contains("有什么图", StringComparison.Ordinal)
                        || (t.Contains("图", StringComparison.Ordinal) && t.Contains("打", StringComparison.Ordinal)
                            && t.Contains("一张", StringComparison.Ordinal));

            if (!want)
                return default;

            double star = 0;
            string label = "";
            bool ln = false;

            var m = Regex.Match(t, @"(?:rf|reform|米)\s*([0-9]+(?:\.[0-9]+)?)", RegexOptions.IgnoreCase);

            if (m.Success)
            {
                label = "Reform " + m.Groups[1].Value;
                star = ManiaDan.RcNumericOf(label);
            }
            else
            {
                m = Regex.Match(t, @"(?:ln|面)\s*([0-9]+(?:\.[0-9]+)?)", RegexOptions.IgnoreCase);

                if (m.Success)
                {
                    ln = true;
                    label = "LN " + m.Groups[1].Value;
                    star = ManiaDan.LnNumericOf(label);
                }
                else
                {
                    m = Regex.Match(t, @"([0-9]+(?:\.[0-9]+)?)\s*(?:段|dan)", RegexOptions.IgnoreCase);

                    if (m.Success)
                    {
                        label = "Reform " + m.Groups[1].Value;
                        star = ManiaDan.RcNumericOf(label);
                    }
                }
            }

            if (!double.IsFinite(star) || star <= 0)
                star = 0;

            var km = Regex.Match(t, @"([4-9])\s*(?:k|K|键)");
            int keys = km.Success ? int.Parse(km.Groups[1].Value) : 0;

            bool suitSelf = Regex.IsMatch(t, "适合我|我的水平|我水平|我能打|我这水平|符合我|我打得过");

            return new MapRequest(true, star, label, patternOf(t, ln), keys, t.Length > 40 ? t[..40] : t)
            {
                SuitSelf = suitSelf,
            };
        }

        private static string patternOf(string t, bool lnChart)
        {
            string s = t.ToLowerInvariant();

            if (lnChart)
                return "LN";

            if (Regex.IsMatch(s, @"切段|切分|切图|chordstream"))
                return "chordstream";

            if (Regex.IsMatch(s, @"长条|long ?note|面图|面\s*\d"))
                return "LN";

            if (Regex.IsMatch(s, @"jack|纵连|叠"))
                return "jack";

            if (Regex.IsMatch(s, @"跳|双押|jump"))
                return "jump";

            if (Regex.IsMatch(s, @"tech|技巧|碎"))
                return "tech";

            return "";
        }

        /// <summary>
        /// 规则解析（纯函数，测试直接调）。认不出返回 null —— 交给 <see cref="InterpretAsync"/>。
        ///
        /// ⚠️ 防误判：
        ///   • 疑问句（怎么 / 为什么 / 是不是）不算要求 —— 「你怎么这么凶」是在吐槽；
        ///   • 「别」后面跟的是**她自己**（别管我 / 别理我）也算要求（比"别骂我"更重的赌气）；
        ///   • 「安静」必须带祈使后缀（沿用 <see cref="SwaetBrain.ParseCommand"/> 的老规矩）。
        /// </summary>
        public static PlayerRequest? Parse(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            string t = text!.Trim();

            if (t.Length == 0 || t.Length > 80)
                return null;

            // 疑问句先排除（「你怎么不说话了」不是要求）
            foreach (string w in new[] { "怎么", "为什么", "是不是", "要不要", "好不好", "行不行" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                    return null;
            }

            var r = new PlayerRequest { Raw = t.Length > 40 ? t[..40] : t };

            // ★ 「先别说这个了 / 换个话题」= 换话题，不是要求闭嘴 —— 先放过，别落到 hitQuiet 里。
            if (IsTopicDismissal(t))
                return null;

            // ★ 2026-11-22（用户：「在游戏中可以用言语来规范她的行为吗」）：
            //   「打图的时候别说话 / 打歌别出声 / 打的时候别评价」—— 他要的是**打图时别开口**，
            //   不是整个人闭嘴（那连聊天都不回了）。对应 NoGameTalk：只停主动评论，他来搭话照常答。
            if (HitsGameTalkMute(t))
            {
                r.Seconds = duration(t, 3600);
                return finish(r, RequestKind.NoGameTalk, "打图的时候别说话");
            }

            // ---- 解除安静 ----
            foreach (string w in new[] { "可以说话", "可以说了", "说话吧", "别安静", "不用安静", "继续说", "解除安静", "可以出声", "理理我" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                    return finish(r, RequestKind.StopQuiet, w);
            }

            // ---- 安静 ----
            if (hitQuiet(t))
            {
                r.Seconds = quietSeconds(t);
                return finish(r, RequestKind.BeQuiet, "安静");
            }

            // ---- 别给我压力（不是"别凶我"：他要的是别点评、别催、别念）----
            //   ⚠️ 不能用 `含“别” + 含“压力”` 这种粗判：「我**特别**有压力」里的“别”是“特别”，
            //   会被误认成要求（实测同一类误判以前在“别催”上踩过）。
            foreach (string w in new[]
                     {
                         "别给我压力", "别老是压力", "别老压力", "别总压力", "不要给我压力",
                         "别施加压力", "别施压", "别念我", "别打击我", "别逼我",
                     })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                {
                    r.Note = "别老是给他压力，别催别施压";
                    r.Seconds = duration(t, 1800);
                    return finish(r, RequestKind.Custom, w);
                }
            }

            // ---- 别再骂 / 凶 ----
            foreach (string w in new[] { "别骂", "不要骂", "别凶", "不要凶", "别怼", "别损", "别毒舌", "别嘲讽", "温柔点", "温柔一点", "别吼" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                {
                    r.Seconds = duration(t, 3600);
                    return finish(r, RequestKind.NoScold, w);
                }
            }

            // ---- 别催（带上下文：到底在催哪件事）----
            //   「别催了」四个字本身看不出催什么 —— 得回看刚才聊的话题（吃饭 / 睡觉 / 图）。
            //   以前它被当成「别追问」，于是**所有问句**都被禁了半小时（她说一句「这图难吗」都要被打回）。
            foreach (string w in new[] { "别催", "不要催", "别老催", "别总催", "催什么" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                {
                    string topic = topicIn(t);

                    if (topic.Length == 0)
                        topic = ContextTopic;

                    r.Note = topic.Length > 0 ? $"别再催{topic}" : "别再催他";
                    r.Seconds = duration(t, 1800);
                    return finish(r, RequestKind.NoAsk, w);
                }
            }

            // ---- 别问 ----
            foreach (string w in new[] { "别问", "不要问", "别老问", "别总问", "别查户口", "别追问" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                {
                    r.Seconds = duration(t, 3600);
                    return finish(r, RequestKind.NoAsk, w);
                }
            }

            // ---- 别安慰 / 说教 ----
            foreach (string w in new[] { "别安慰", "不要安慰", "别哄", "别讲大道理", "别说教", "别劝我", "别开导" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                {
                    r.Seconds = duration(t, 3600);
                    return finish(r, RequestKind.NoComfort, w);
                }
            }

            // ---- 正经点 / 别撒娇 ----
            foreach (string w in new[] { "正经点", "正经一点", "别撒娇", "不要撒娇", "别卖萌", "别装可爱", "别用那种语气", "好好说话", "别闹" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                {
                    r.Seconds = duration(t, 3600);
                    return finish(r, RequestKind.NoPlayful, w);
                }
            }

            // ---- 别聊游戏 ----
            foreach (string w in new[] { "别提游戏", "别聊游戏", "别说游戏", "别提打图", "别聊打图", "别提这张图", "别提谱面" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                {
                    r.Seconds = duration(t, 3600);
                    return finish(r, RequestKind.NoGameTalk, w);
                }
            }

            // ---- 长度 ----
            foreach (string w in new[] { "说短", "短点", "简短", "话少", "少说点", "别啰嗦", "别废话", "一句就够" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                {
                    r.Seconds = duration(t, 3600);
                    return finish(r, RequestKind.SpeakLess, w);
                }
            }

            foreach (string w in new[] { "多说点", "多说一点", "详细点", "详细一点", "多讲点", "说长点" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                {
                    r.Seconds = duration(t, 3600);
                    return finish(r, RequestKind.SpeakMore, w);
                }
            }

            // ---- 叫我 xx ----
            var call = Regex.Match(t, @"(?:以后|从现在起|就)?(?:叫我|喊我)(.{1,8})");
            if (call.Success)
            {
                string target = call.Groups[1].Value.Trim(' ', '。', '，', '！', '!', '呀', '吧', '啊');

                if (target.Length > 0 && target.Length <= 6)
                {
                    r.Target = target;
                    r.Seconds = duration(t, 24 * 3600);
                    return finish(r, RequestKind.CallMe, "叫我" + target);
                }
            }

            // ---- 一次性的事 ----
            if (t.Contains("夸我", StringComparison.Ordinal) || t.Contains("夸夸我", StringComparison.Ordinal))
                return finish(r, RequestKind.Praise, "夸我");

            if (t.Contains("骂我", StringComparison.Ordinal) && !t.Contains("别骂", StringComparison.Ordinal))
                return finish(r, RequestKind.Scold, "骂我");

            if (t.Contains("安慰我", StringComparison.Ordinal) || t.Contains("哄哄我", StringComparison.Ordinal))
                return finish(r, RequestKind.Comfort, "安慰我");

            // 「帮我看看 Moriko_ 的玩家数据」不是让她看屏幕截图，是让她去查资料。
            // 句子里带数据 / 玩家 / 好友 / 排名 / 谱面等对象时，不能落到 Look。
            bool dataLookup = t.Contains("数据", StringComparison.Ordinal)
                              || t.Contains("资料", StringComparison.Ordinal)
                              || t.Contains("玩家", StringComparison.Ordinal)
                              || t.Contains("好友", StringComparison.Ordinal)
                              || t.Contains("排名", StringComparison.Ordinal)
                              || t.Contains("pp", StringComparison.OrdinalIgnoreCase)
                              || t.Contains("谱面", StringComparison.Ordinal)
                              || t.Contains("聊天", StringComparison.Ordinal);

            if (!dataLookup
                && (t.Contains("看看", StringComparison.Ordinal) || t.Contains("看一眼", StringComparison.Ordinal)))
                return finish(r, RequestKind.Look, "看看");

            // ---- 换个话题（要求，不是普通聊天） ----
            foreach (string w in new[] { "换个话题", "别说这个", "聊点别的", "说点别的" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                {
                    r.Note = "别再聊现在这个话题了，换个话题";
                    r.Seconds = duration(t, 600);
                    return finish(r, RequestKind.Custom, w);
                }
            }

            return null;
        }

        private static PlayerRequest finish(PlayerRequest r, RequestKind kind, string evidence)
        {
            r.Kind = kind;
            r.Evidence = evidence;
            r.Urgency = urgencyOf(r.Raw);
            return r;
        }

        /// <summary>
        /// 从一句话里看出在说哪一类事（吃饭 / 睡觉 / 打图）。看不出就返回空串。
        /// 只用于「别催了」这种**必须靠上下文补全**的要求。
        /// </summary>
        private static string topicIn(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "";

            if (Regex.IsMatch(text!, "吃|饭|饿|外卖|宵夜|食堂"))
                return "吃饭";

            if (Regex.IsMatch(text!, "睡|困|熬夜|起床"))
                return "睡觉";

            if (Regex.IsMatch(text!, "打图|开图|谱|星数|难度|键型|成绩|数据"))
                return "打图";

            return "";
        }

        private static bool hitQuiet(string t)
        {
            foreach (string w in new[]
                     {
                         "别说话", "不要说话", "别说啦", "闭嘴", "别吵", "少说两句", "先别说了", "先别说话",
                         "别出声", "安静点", "安静一点", "安静一下", "安静会儿", "安静一会", "别开口", "不要出声",
                         "别吭声",
                     })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                    return true;
            }

            return Regex.IsMatch(t, @"安静(点|一点|一下|会儿|一会|几|[\d一二三四五六七八九十])");
        }

        /// <summary>「安静 10 分钟 / 半小时 / 一小时」；没写就默认 10 分钟。</summary>
        public static double quietSeconds(string t)
        {
            // 支持「五分钟 / 十分钟 / 半小时 / 一小时」——旧正则只认阿拉伯数字，
            // 「安静五分钟」会被当成没写时长、默认 10 分钟（真机 2026-11-14 实测）。
            var m = Regex.Match(t, @"([0-9]+|[零一二两三四五六七八九十百]+|半)\s*(分钟|分|小时|时|秒)");

            if (m.Success)
            {
                double n = amount(m.Groups[1].Value);

                return m.Groups[2].Value.Contains("小时") || m.Groups[2].Value == "时" ? n * 3600
                    : m.Groups[2].Value == "秒" ? n : n * 60;
            }

            if (t.Contains("半小时", StringComparison.Ordinal))
                return 1800;

            if (t.Contains("一小时", StringComparison.Ordinal) || t.Contains("一个钟", StringComparison.Ordinal))
                return 3600;

            if (t.Contains("一会儿", StringComparison.Ordinal) || t.Contains("一会", StringComparison.Ordinal))
                return 600;

            // ★ 2026-11-22：「以后别说话了」不是 10 分钟 —— 和别的「以后…」要求一样按 12 小时算。
            foreach (string w in new[] { "以后", "今后", "每次", "一直", "永远", "从现在开始" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                    return 43200;
            }

            return 600;
        }

        /// <summary>「五 / 二十五 / 一百二 / 半」→ 数字；解析不了就 0。</summary>
        private static double amount(string s)
        {
            if (double.TryParse(s, out double n))
                return n;

            if (s == "半")
                return 0.5;

            int total = 0;
            int current = 0;

            foreach (char c in s)
            {
                if (c == '十')
                {
                    if (current == 0)
                        current = 1;

                    total += current * 10;
                    current = 0;
                }
                else if (c == '百')
                {
                    if (current == 0)
                        current = 1;

                    total += current * 100;
                    current = 0;
                }
                else
                {
                    int digit = c switch
                    {
                        '零' => 0,
                        '一' => 1,
                        '二' or '两' => 2,
                        '三' => 3,
                        '四' => 4,
                        '五' => 5,
                        '六' => 6,
                        '七' => 7,
                        '八' => 8,
                        '九' => 9,
                        _ => -1,
                    };

                    if (digit >= 0)
                        current = digit;
                }
            }

            return total + current;
        }

        private static double duration(string t, double fallback)
        {
            var m = Regex.Match(t, @"([0-9]+|[零一二两三四五六七八九十百]+|半)\s*(分钟|分|小时|时)");

            if (m.Success)
            {
                double n = amount(m.Groups[1].Value);

                if (n > 0)
                    return m.Groups[2].Value.Contains("小时") || m.Groups[2].Value == "时" ? n * 3600 : n * 60;
            }

            if (t.Contains("半小时", StringComparison.Ordinal))
                return 1800;

            if (t.Contains("一小时", StringComparison.Ordinal))
                return 3600;

            // ★ 2026-11-22：「以后 / 每次 / 一直」不是「这一会儿」——按 12 小时算，
            //   一整段游戏时间都算数；重启后非安静类的要求本来就会清空（见 SwaetConfig.QuietUntilUnix）。
            foreach (string w in new[] { "以后", "今后", "每次", "一直", "永远", "从现在开始" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                    return 43200;
            }

            return fallback;
        }

        /// <summary>紧急程度：马上 / 立刻 / 赶紧 + 他正在打图时，她会少顶嘴。</summary>
        public static int urgencyOf(string t)
        {
            int u = 0;

            foreach (string w in new[] { "马上", "立刻", "现在就", "赶紧", "急", "别磨蹭" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                    u += 2;
            }

            foreach (string w in new[] { "拜托", "求你了", "真的", "很重要" })
            {
                if (t.Contains(w, StringComparison.Ordinal))
                    u += 1;
            }

            return Math.Clamp(u, 0, 2);
        }

        // ==================== 执行决策 ====================

        /// <summary>
        /// 答不答应：关系越近越愿意听，但**正在生气**时「别骂我」这种要求她会顶回去；
        /// 事情越急（马上 / 赶紧 / 他正在打图）她越少闹别扭。
        /// 纯函数，测试可直接喂参数。
        /// </summary>
        public static Compliance Decide(PlayerRequest r, int favor,
                                        double annoyed, double happy, double eager, double tired, double worried, double down,
                                        bool inGameplay = false)
        {
            double score = 0.52 + Math.Clamp(favor, 0, 1000) / 1000.0 * 0.33;

            score -= annoyed * 0.38;
            score += happy * 0.12 + eager * 0.08;
            score -= tired * 0.04;
            score += worried * (r.Kind is RequestKind.NoAsk or RequestKind.NoComfort or RequestKind.BeQuiet ? 0.12 : 0);
            score -= down * 0.08;

            score += r.Urgency * 0.05;
            score += inGameplay ? 0.04 : 0;

            score += r.Kind switch
            {
                RequestKind.BeQuiet => 0.12,
                RequestKind.StopQuiet => 0.20,
                RequestKind.Praise => 0.12,
                RequestKind.Comfort => 0.10,
                RequestKind.Look => 0.15,
                RequestKind.SpeakLess => 0.05,
                RequestKind.NoGameTalk => 0.02,
                RequestKind.NoScold => -0.06,
                RequestKind.NoPlayful => -0.10,
                RequestKind.NoAsk => -0.04,
                RequestKind.NoComfort => -0.02,
                RequestKind.CallMe => 0.04,
                RequestKind.Scold => -0.22,
                RequestKind.Custom => -0.08,
                _ => 0,
            };

            score = Math.Clamp(score, 0, 1);

            if (score >= 0.72)
                return Compliance.Obey;

            return score >= 0.42 ? Compliance.Grumble : Compliance.Refuse;
        }

        /// <summary>按当前心情/关系/是否在打图，给这句话做决定（线上用的入口）。</summary>
        public static Compliance DecideNow(PlayerRequest r, int favor, bool inGameplay)
        {
            SwaetMood.Decay();

            return Decide(r, favor,
                          SwaetMood.ScoreOf("annoyed"), SwaetMood.ScoreOf("happy"), SwaetMood.ScoreOf("eager"),
                          SwaetMood.ScoreOf("tired"), SwaetMood.ScoreOf("worried"), SwaetMood.ScoreOf("down"),
                          inGameplay);
        }

        /// <summary>
        /// 记下这次的处理结果，并生成本轮要给她看的一句话。
        /// 只有 Obey / Grumble 会真的生效（Refuse 不记，下一句也不受约束）。
        /// </summary>
        public static string Handle(PlayerRequest r, Compliance how, bool inGameplay)
        {
            Tick();

            if (r.Kind == RequestKind.StopQuiet)
            {
                quietUntilMs = 0;
                active.RemoveAll(a => a.Kind == RequestKind.BeQuiet);
                turnNote = "他让你可以说话了 —— 你可以恢复主动开口。";
                return turnNote;
            }

            string cn = nameOf(r.Kind);

            if (how == Compliance.Refuse)
            {
                turnNote = $"他刚才要你「{(r.Note.Length > 0 ? r.Note : r.Raw)}」，你**没答应** —— 可以顶一句（用你的话说），但别把天聊死。";
                SwaetLog.Log($"[任务] 识别「{r.Raw}」→ {cn} · **拒绝执行**（心情不允许）");
                return turnNote;
            }

            long until = r.Seconds > 0 ? Environment.TickCount64 + (long)(r.Seconds * 1000) : 0;

            // 「夸我 / 骂我 / 安慰我 / 看看」是**这一下要做的事**，不是长期规矩 —— 只给这一句的提醒，不记账。
            if (r.Kind is RequestKind.Praise or RequestKind.Scold or RequestKind.Comfort or RequestKind.Look)
            {
                turnNote = $"他刚才要你「{r.Raw}」—— {meaningOf(r.Kind, r.Note)}。";
                SwaetLog.Log($"[任务] 识别「{r.Raw}」→ {cn} · 这一句就做");
                return turnNote;
            }

            if (r.Kind == RequestKind.BeQuiet)
                quietUntilMs = until;

            // 同一个要求重复提 → 用新时长覆盖，不堆一长串
            active.RemoveAll(a => a.Kind == r.Kind);
            active.Add(new Active
            {
                Kind = r.Kind,
                Note = r.Note,
                Target = r.Target,
                UntilMs = until,
                How = how,
                Raw = r.Raw,
            });

            SwaetContinuity.Note(how == Compliance.Grumble
                ? $"不情愿地答应了他「{cn}」"
                : $"答应了他「{cn}」");

            turnNote = how == Compliance.Grumble
                ? $"他刚才要你「{r.Raw}」—— {meaningOf(r.Kind, r.Note)}。你**嘴上不太情愿**，但还是答应了；可以小声嘟囔一句，事情要做到。"
                : $"他刚才要你「{r.Raw}」—— {meaningOf(r.Kind, r.Note)}。你答应了，接下来要照做。";

            SwaetLog.Log($"[任务] 识别「{r.Raw}」→ {cn} · {(how == Compliance.Obey ? "答应" : "嘟囔着答应")}"
                         + (r.Seconds > 0 ? $" · 持续 {(r.Seconds >= 3600 ? $"{r.Seconds / 3600:F1} 小时" : $"{r.Seconds / 60:F0} 分钟")}" : ""));

            return turnNote;
        }

        private static string nameOf(RequestKind k) => k switch
        {
            RequestKind.BeQuiet => "别说话",
            RequestKind.NoScold => "别凶我",
            RequestKind.NoAsk => "别追问",
            RequestKind.NoComfort => "别安慰/说教",
            RequestKind.NoPlayful => "正经点",
            RequestKind.NoGameTalk => "别提游戏",
            RequestKind.SpeakLess => "说短点",
            RequestKind.SpeakMore => "多说点",
            RequestKind.CallMe => "换称呼",
            RequestKind.Praise => "夸他",
            RequestKind.Scold => "骂他",
            RequestKind.Comfort => "安慰他",
            RequestKind.Look => "看一眼",
            RequestKind.Custom => "他的要求",
            _ => "没事",
        };

        /// <summary>这条要求翻成一句"具体要怎么做"（给她看，也用来判断违没违反）。</summary>
        private static string meaningOf(RequestKind k, string note) => k switch
        {
            RequestKind.BeQuiet => "别主动开口（他找你说话，你还是可以答）",
            RequestKind.NoScold => "别凶他、别损他 —— 哪怕他打得烂",
            RequestKind.NoAsk => note.Length > 0 ? note : "别追问、别问东问西",
            RequestKind.NoComfort => "别安慰、别讲大道理",
            RequestKind.NoPlayful => "别撒娇、别用括号小动作，正经说话",
            RequestKind.NoGameTalk => "别主动提游戏 / 谱面 / 数据",
            RequestKind.SpeakLess => "话短一点，别铺开说",
            RequestKind.SpeakMore => "可以说细一点，别一句话打发他",
            RequestKind.CallMe => "换个称呼叫他",
            RequestKind.Custom => note.Length > 0 ? note : "按他说的做",
            RequestKind.Praise => "直接夸他一句，具体到一件事；**别反问、别让他先说夸什么**",
            RequestKind.Scold => "骂他一句（他自己要的），点到为止、别真伤人",
            RequestKind.Comfort => "安慰他一句，别说教",
            RequestKind.Look => "看一眼屏幕，说你真看见的东西",
            _ => "按他说的做",
        };

        // ==================== 生效中 ====================

        private static void Tick()
        {
            long now = Environment.TickCount64;

            active.RemoveAll(a => a.UntilMs > 0 && now >= a.UntilMs);

            if (quietUntilMs > 0 && now >= quietUntilMs)
                quietUntilMs = 0;
        }

        public static bool QuietActive
        {
            get
            {
                Tick();
                return quietUntilMs > now();
            }
        }

        private static long now() => Environment.TickCount64;

        /// <summary>她会主动闭嘴吗（打图评论 / 闲聊都不说）。他来找她说话不算。</summary>
        public static bool BlocksComments => QuietActive || Has(RequestKind.NoGameTalk);

        public static bool Has(RequestKind kind)
        {
            Tick();
            return active.Exists(a => a.Kind == kind);
        }

        /// <summary>
        /// 「别再催」到底在催哪一类事（吃饭 / 睡觉 / 打图）；「别追问」这种没具体对象 → 空串。
        /// 空串表示**任何问句都不行**（老行为）；非空表示只禁这一类事。
        /// </summary>
        public static string NoAskTopic()
        {
            Tick();

            var a = active.FirstOrDefault(x => x.Kind == RequestKind.NoAsk);

            return a == null ? "" : topicIn(a.Note);
        }

        /// <summary>「别说话了」剩多久（分钟，向上取整）。</summary>
        public static int QuietMinutesLeft
        {
            get
            {
                Tick();
                long left = quietUntilMs - now();
                return left <= 0 ? 0 : (int)Math.Ceiling(left / 60000.0);
            }
        }

        /// <summary>
        /// 拼进 system 的一段：**只用角色的话**，不出现"要求 / 规则 / 识别"这些词。
        /// 没有生效中的要求就返回空串。
        /// </summary>
        public static string BuildPromptBlock()
        {
            Tick();

            var sb = new StringBuilder();

            if (active.Count > 0)
            {
                sb.AppendLine("【他最近要你做到的事（你已经答应了，要照做）】");

                foreach (var a in active)
                {
                    string what = a.Kind == RequestKind.CallMe
                        ? $"叫他「{a.Target}」"
                        : meaningOf(a.Kind, a.Note);

                    int minutes = (int)Math.Max(1, Math.Round((a.UntilMs - now()) / 60000.0));

                    string left = a.UntilMs > 0 ? $"（还有{SwaetLength.Cn(minutes)}分钟）" : "（就这一会儿）";

                    // 「别催吃饭 / 别老给我压力」这种是他**自己说的一句话**，
                    // 套进「他让你「…」」会变成"他让你别再催他吃饭"，读着别扭。
                    if (a.Kind == RequestKind.NoAsk && a.Note.Length > 0)
                        sb.AppendLine($"- 他刚说过「{a.Note}」{left}");
                    else
                        sb.AppendLine($"- 他让你「{what}」{left}");
                }

                sb.AppendLine("⚠️ 答应了他就做到；做不到也别装没这回事，用你的话说。");
            }

            if (turnNote.Length > 0)
            {
                if (sb.Length > 0)
                    sb.AppendLine();

                sb.AppendLine("【这一句之前】" + turnNote);
                turnNote = "";
            }

            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// 她这句有没有**违反**已经答应的事（代码层兜底，光靠提示词拦不住）。
        /// 返回 null = 没违反；否则返回一句"哪里不对"给重说用。
        /// </summary>
        public static string? Violation(string? reply, string? userText = null)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return null;

            string t = reply!;

            if (Has(RequestKind.NoScold))
            {
                foreach (string w in scold_words)
                {
                    if (t.Contains(w, StringComparison.Ordinal))
                        return $"他刚说过别凶他 / 别损他，你这句话里「{w}」又来了";
                }
            }

            if (Has(RequestKind.NoAsk))
            {
                bool asks = t.Contains('？') || t.Contains('?') || t.Contains("吗", StringComparison.Ordinal)
                            || t.Contains("为什么", StringComparison.Ordinal);

                if (asks)
                {
                    // 「别追问」= 任何问句都不行；「别催吃饭」= 只禁**这一类事**，别把正常提问也一起禁了。
                    string topic = NoAskTopic();

                    if (topic.Length == 0)
                        return "他刚说过别追问，你这句话又在问他";

                    bool userAsks = !string.IsNullOrWhiteSpace(userText)
                                    && SwaetContext.MentionsTopic(userText, topic)
                                    && (userText!.Contains('？') || userText.Contains('?') || userText.Contains("吗")
                                        || userText.Contains("呢") || userText.Contains("什么") || userText.Contains("哪"));

                    if (SwaetContext.MentionsTopic(t, topic) && !userAsks)
                        return $"他刚说过别再催{topic}的事，你这句话又在提";
                }
            }

            if (Has(RequestKind.NoPlayful))
            {
                if (t.Contains('（') || t.Contains('('))
                    return "他刚让你正经点，你又在用括号小动作";

                foreach (string w in new[] { "哼", "人家", "嘛～", "才不要", "才不是" })
                {
                    if (t.Contains(w, StringComparison.Ordinal))
                        return $"他刚让你正经点，你这句话里「{w}」又撒娇了";
                }
            }

            if (Has(RequestKind.NoGameTalk))
            {
                foreach (string w in game_words)
                {
                    if (t.Contains(w, StringComparison.Ordinal))
                        return $"他刚说过别提游戏，你这句话里「{w}」又来了";
                }
            }

            // ★ 用户 2026-10-24：「你别老是压力我」被她答应下来（Custom 一句话），
            //   可打图评论照样在评「这图对你真不算难 / 以你的水平打成这样」——
            //   因为 Custom 以前**没有任何代码兜底**，只写在 prompt 里，模型转头就忘。
            if (!AsksForEvaluation(userText) && PressureViolation(t) is { } pressure)
                return pressure;

            if (Has(RequestKind.SpeakLess) && t.Length > 40)
                return $"他让你说短点，你这句 {t.Length} 字太长了";

            return null;
        }

        private static readonly string[] scold_words =
        {
            "笨蛋", "蠢", "傻", "菜鸡", "菜狗", "废物", "白痴", "有病", "丢人", "垃圾", "没用",
            "活该", "真菜", "太菜",
        };

        /// <summary>「别老是压力我」被她答应之后，评论里这些"点评他打得怎么样"的话就不许再说。</summary>
        private static readonly string[] pressure_words =
        {
            "这图对你", "以你的水平", "脸红", "说不过去", "打成这样", "才这准度", "偏简单", "低于你",
            "别自己吓", "不算难", "你这水平",
        };

        private static bool isPressureNote(string note)
            => note.Contains("压力", StringComparison.Ordinal)
               || note.Contains("施压", StringComparison.Ordinal)
               || note.Contains("打击", StringComparison.Ordinal)
               || note.Contains("别念", StringComparison.Ordinal)
               || (note.Contains("别催", StringComparison.Ordinal) && !note.Contains("吃饭", StringComparison.Ordinal));

        /// <summary>他是不是刚说过「别老给我压力 / 别念我」这类话（Custom 里有这句才算）。</summary>
        public static bool PressureRequested
        {
            get
            {
                Tick();
                return active.Exists(a => a.Kind == RequestKind.Custom && isPressureNote(a.Note));
            }
        }

        /// <summary>
        /// 她这句话是不是又在点评他打得怎么样。评论那条路重说一次还犯 → 这条评论干脆不说。
        /// </summary>
        public static string? PressureViolation(string? reply)
        {
            if (string.IsNullOrWhiteSpace(reply) || !PressureRequested)
                return null;

            foreach (string w in pressure_words)
            {
                if (reply!.Contains(w, StringComparison.Ordinal))
                    return $"他刚说过别老是给他压力，你这句话里「{w}」又在评他打得怎么样";
            }

            return null;
        }

        /// <summary>他这一句是不是在**主动问自己打得怎么样**（那就可以评价，不算给他压力）。</summary>
        private static bool AsksForEvaluation(string? userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
                return false;

            foreach (string w in new[]
                     {
                         "怎么样", "打得好", "评价", "指点", "说说我", "这局", "成绩如何", "有没有进步", "如何",
                         "难度", "段位", "能不能打", "打得了", "什么水平", "多少星", "几星",
                     })
            {
                if (userText!.Contains(w, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static readonly string[] game_words =
        {
            "连击", "准度", "miss", "谱面", "键型", "打图", "这张图", "星数", "pp", "档位", "段位", "难度",
        };

        /// <summary>给"重说"用的提醒（和违反原因一起进 system）。</summary>
        public static string ReminderBlock(string reason)
            => "【⚠️ 你刚才那句话没做到他刚说的事】" + reason
               + "\n按他说的重说**一句**：别解释、别道歉、别把刚才那句再说一遍。";

        /// <summary>
        /// 答应了的要求，用**代码**先做掉一部分（比再求模型一次便宜、也可靠）：
        ///   • 「正经点」→ 去掉括号动作；
        ///   • 「别骂我」→ 把最常用的几个骂人词换成中性说法（重说还犯时的兜底）。
        /// 不改含义，只改"他说了不想要的表达"。
        /// </summary>
        public static string Soften(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text ?? "";

            string t = text!;

            if (Has(RequestKind.NoPlayful))
                t = SwaetLength.StripActions(t);

            if (Has(RequestKind.NoScold))
            {
                foreach (var (from, to) in scold_replacements)
                    t = t.Replace(from, to, StringComparison.Ordinal);
            }

            return t.Trim();
        }

        private static readonly (string From, string To)[] scold_replacements =
        {
            ("笨蛋", "你呀"), ("傻瓜", "你呀"), ("白痴", "你"), ("蠢货", "你"),
            ("废物", "你"), ("菜鸡", "你"), ("菜狗", "你"), ("垃圾", "你"),
        };

        /// <summary>测试用：清空所有状态。</summary>
        public static void Reset()
        {
            active.Clear();
            quietUntilMs = 0;
            turnNote = "";
            ContextTopic = "";
        }

        /// <summary>本地台词已经回过了 → 把这一句的提醒丢掉，别留到下一轮。</summary>
        public static void ConsumeTurnNote() => turnNote = "";

        /// <summary>测试用：直接塞一条生效中的要求。</summary>
        internal static void ForceActive(RequestKind kind, double seconds = 600)
            => active.Add(new Active
            {
                Kind = kind,
                UntilMs = Environment.TickCount64 + (long)(seconds * 1000),
                How = Compliance.Obey,
                Raw = "test",
            });

        // ==================== LLM 兜底 ====================

        private const string interpret_system =
            "你是意图抽取器。判断玩家这句话是不是**对桌宠提出的要求**（要他改行为），是就抽成 JSON：" +
            "{\"is_request\":true,\"kind\":\"quiet|no_scold|no_ask|no_comfort|no_playful|no_game_talk|speak_less|speak_more|call_me|praise|scold|comfort|look|custom|stop_quiet\"," +
            "\"note\":\"一句话说清要她做什么\",\"target\":\"叫我的称呼（没有就空）\",\"minutes\":数字或0,\"urgency\":0到2}。" +
            "不是要求就回 {\"is_request\":false}。只输出 JSON，不要解释。";

        /// <summary>
        /// 规则没认出来、但看起来像要求的句子 → 一次小请求抽 JSON。
        /// 失败/超时返回 null（不影响正常聊天）。
        /// </summary>
        public static async Task<PlayerRequest?> InterpretAsync(DeepSeekClient client, string text, CancellationToken token)
        {
            try
            {
                var reply = await client.AskAsync(interpret_system,
                                                  new List<ChatMessage>(),
                                                  "玩家说：「" + text + "」",
                                                  token, 0.1, origin: "任务识别").ConfigureAwait(false);

                if (reply == null || string.IsNullOrWhiteSpace(reply.Text))
                    return null;

                string json = reply.Text.Trim();

                int a = json.IndexOf('{');
                int b = json.LastIndexOf('}');

                if (a < 0 || b <= a)
                    return null;

                using var doc = JsonDocument.Parse(json.Substring(a, b - a + 1));
                var root = doc.RootElement;

                if (!root.TryGetProperty("is_request", out var isReq) || !isReq.GetBoolean())
                    return null;

                string kind = root.TryGetProperty("kind", out var k) ? (k.GetString() ?? "") : "";
                string note = root.TryGetProperty("note", out var n) ? (n.GetString() ?? "") : "";
                string target = root.TryGetProperty("target", out var tg) ? (tg.GetString() ?? "") : "";
                double minutes = root.TryGetProperty("minutes", out var m) && m.ValueKind == JsonValueKind.Number
                    ? m.GetDouble()
                    : 0;
                int urgency = root.TryGetProperty("urgency", out var u) && u.ValueKind == JsonValueKind.Number
                    ? Math.Clamp(u.GetInt32(), 0, 2)
                    : 1;

                var r = new PlayerRequest
                {
                    Kind = kindOf(kind),
                    Raw = text.Length > 40 ? text[..40] : text,
                    Note = note.Length > 80 ? note[..80] : note,
                    Target = target.Length > 6 ? target[..6] : target,
                    Seconds = minutes > 0 ? minutes * 60 : 1800,
                    Urgency = urgency,
                    Evidence = "llm",
                };

                if (r.Kind == RequestKind.None || r.Kind == RequestKind.Custom && note.Length == 0)
                    return null;

                SwaetLog.Log($"[任务] LLM 兜底识别：「{text}」→ {r.Kind}（{r.Note}）");
                return r;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[任务] LLM 识别失败（这次当普通聊天）");
                return null;
            }
        }

        private static RequestKind kindOf(string k) => k switch
        {
            "quiet" => RequestKind.BeQuiet,
            "stop_quiet" => RequestKind.StopQuiet,
            "no_scold" => RequestKind.NoScold,
            "no_ask" => RequestKind.NoAsk,
            "no_comfort" => RequestKind.NoComfort,
            "no_playful" => RequestKind.NoPlayful,
            "no_game_talk" => RequestKind.NoGameTalk,
            "speak_less" => RequestKind.SpeakLess,
            "speak_more" => RequestKind.SpeakMore,
            "call_me" => RequestKind.CallMe,
            "praise" => RequestKind.Praise,
            "scold" => RequestKind.Scold,
            "comfort" => RequestKind.Comfort,
            "look" => RequestKind.Look,
            "custom" => RequestKind.Custom,
            _ => RequestKind.None,
        };
    }
}
