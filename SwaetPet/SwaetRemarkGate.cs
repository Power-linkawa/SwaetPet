using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// 「他没问数据，她却念了一串数据」闸门。
    ///
    /// 用户反馈（2026-10-02）：「她对于问难度的判定太宽松了，导致我随便评价几句
    /// 『这图挺难的』之类的话她也会跳出 rework 的数据」。
    ///
    /// 提示词里已经写清「只有他真的在问数据时才报」，但模型照样会念 —— 所以加一道**代码层**判断：
    ///   1. 主人那句**是不是问句**（问号 / 疑问词）→ 判断「不是问你数据，只是感慨」；
    ///   2. 她的回复**有没有念难度数据**（rework / 档位 / 段位 / 占比 / 主类别…）；
    ///   两条同时成立 → 让她重说一次（重说还念，就走兜底台词）。
    ///
    /// ⚠️ 判定要**保守**：只要有一点"像是在问"的迹象就放行（宁可少拦，也别把正常回答拦掉）。
    ///    另外**只用于聊天**（评论那条路的"user"是场景说明，不是主人原话，判了没意义）。
    /// </summary>
    public static class SwaetRemarkGate
    {
        /// <summary>
        /// 「像在问话」的标记 —— 命中任意一个就**不算**"随口评价"。
        ///
        /// 注意这里**故意不收「难度」「段位」**这两个词本身：
        /// 「这图难度挺高的」是一句评价，不是提问（用户举的例子就是这种）。
        /// </summary>
        private static readonly string[] question_marks =
        {
            "?", "？",
            "多少", "几段", "几级", "几K", "几k", "几个", "几星",
            "什么", "多难", "多长", "多久", "多大",
            "吗", "呢", "怎么", "如何", "是不是", "有没有", "算不算",
            "请问", "告诉我", "报一下", "说一下", "给我看",
        };

        /// <summary>「念数据」的标记 —— 这些词基本只会出现在她照抄数据的时候。</summary>
        private static readonly string[] data_marks =
        {
            "rework", "档位", "段位", "占比", "主类别", "明细", "键型", "分段",
            "LN 星", "lnRatio", "%",
        };

        /// <summary>
        /// 「他**点名要数据**」的标记（比 <see cref="question_marks"/> 窄，见 <see cref="AsksForDifficulty"/>）。
        /// </summary>
        private static readonly string[] difficulty_marks =
        {
            "难度", "段位", "档位", "多少", "几段", "几级", "几星", "几k",
            "数据", "占比", "键型", "明细", "rework", "bpm", "多长", "多久",
            // ⚠️ 这里**故意不收「名字 / 歌名 / 曲名」**：他问歌名时要求她报难度数据是答非所问
            //    （真机出现过「这首歌名叫什么」，那条不该被"必须给数据"的闸门逼着念报告）。
        };

        private static readonly Regex number_re = new(@"\d+(?:[.,]\d+)?", RegexOptions.Compiled);

        /// <summary>「他要的是整份难度报告」的标记（见 <see cref="AsksForFullReport"/>）。</summary>
        private static readonly string[] full_report_marks = { "难度", "段位", "档位" };

        /// <summary>「判断题」的固定说法（见 <see cref="AsksJudgement"/>）。</summary>
        private static readonly string[] judgement_marks =
        {
            "能不能打", "能打吗", "打得过", "打的过", "打得了", "打的了吗", "能过吗",
            "能fc", "能 FC", "适合我", "该打", "要不要打", "敢打", "打得动", "打的动",
            "有戏吗", "过得了", "能玩吗", "能打不", "能不能过", "拿得下", "拿得下来", "能上吗",
            // 用户第二次反馈补的（「这图能不能行」这类以前漏了）：
            "能不能行", "能行吗", "行不行", "行吗", "值不值得", "会不会太难", "太难了吗",
            "推不推荐", "能不能上", "能不能玩", "能不能过", "顶得住", "吃得下",
        };

        /// <summary>可行性问法的形状：`能不能 / 可不可以 / 行不行 / 会不会 / 要不要 / 该不该 / 值不值得`。</summary>
        private static readonly Regex feasibility_re = new(
            @"(能不能|可不可以|行不行|会不会|要不要|该不该|值不值得)", RegexOptions.Compiled);

        /// <summary>结果问法的形状：`打得过 / 打得了 / 能过 / 能打 / 能FC / 能上 / 能玩 / 顶得住 …`。</summary>
        private static readonly Regex outcome_re = new(
            @"(打得过|打的过|打得了|打的了吗|能过|能打|能fc|能上|能玩|能吃|能冲|能练|顶得住|敢打|拿得下)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>「如实说没有这份数据」的说法（见 <see cref="SaysNoData"/>）。</summary>
        private static readonly string[] no_data_marks =
        {
            "不知道", "没算出来", "没算好", "还没算", "算不出来", "算不出", "没给", "没有数据",
            "没这份", "查不到", "不清楚", "没拿到", "等它算完", "等我算",
        };

        /// <summary>「分段 / 哪段难 / 第几段」这类问法（2026-11-07 新读谱系统）。</summary>
        private static readonly string[] segment_marks =
        {
            "哪段", "哪一段", "第几段", "第几小段", "第1段", "第2段", "第3段",
            "第4段", "第5段", "第6段", "第7段", "第8段", "第一段", "第二段", "第三段", "第四段",
            "第五段", "第六段", "第七段", "第八段", "最难的段", "最难的段落",
            "段落", "各段", "每段", "每个段", "每一段", "这几段", "各个部分", "每个部分",
            "开头段", "前段", "后段", "尾段", "前面那一段", "后面那一段", "这一小段",
            // 2026-11-07 真机：他用「drop / 高潮段」指最炸的那段；旧词表认不出，地图上下文根本没进。
            "drop", "高潮", "副歌", "最炸", "高潮段", "副歌段",
        };

        /// <summary>
        /// 他是不是在**问**「分段 / 哪段难 / 第几段」。
        ///
        /// ⚠️ 「前半段打得我手酸」只是**陈述**，不是在问分段；不能因为命中了「前半」就把
        ///    分段数据当成他要的答案塞过去（用户要求：分段信息只在他问起时才准引用）。
        /// </summary>
        public static bool AsksAboutSegments(string? userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
                return false;

            string text = userText!;

            foreach (string mark in segment_marks)
            {
                if (text.Contains(mark, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            // 「这段什么键型 / 这段什么难度 / 这段怎么排」——打图时最常问的就是这一句。
            // 必须先认出来，否则 DescribeAt 只会给大白话，不会给社区术语和段星数。
            bool thisSegment = text.Contains("这段", StringComparison.Ordinal)
                               || text.Contains("这一段", StringComparison.Ordinal)
                               || text.Contains("当前段", StringComparison.Ordinal)
                               || text.Contains("现在这段", StringComparison.Ordinal);

            if (thisSegment && (text.Contains("键型", StringComparison.Ordinal)
                                || text.Contains("配置", StringComparison.Ordinal)
                                || text.Contains("难度", StringComparison.Ordinal)
                                || text.Contains("难", StringComparison.Ordinal)
                                || text.Contains("什么", StringComparison.Ordinal)
                                || text.Contains("怎么", StringComparison.Ordinal)
                                || text.Contains("多少", StringComparison.Ordinal)
                                || text.Contains("排", StringComparison.Ordinal)))
                return true;

            // 「这段什么配置 / 各个部分什么配置 / 排法 / 结构」——用户 2026-11-07 截图里的原话。
            // 这类不是「难度/段位」问句，但确实是在问谱面分段，必须把详细分段表给她。
            bool structure = text.Contains("配置", StringComparison.Ordinal)
                             || text.Contains("排法", StringComparison.Ordinal)
                             || text.Contains("排版", StringComparison.Ordinal)
                             || text.Contains("结构", StringComparison.Ordinal);

            bool mapWord = text.Contains("图", StringComparison.Ordinal)
                           || text.Contains("谱", StringComparison.Ordinal)
                           || text.Contains("段", StringComparison.Ordinal)
                           || text.Contains("键型", StringComparison.Ordinal)
                           || text.Contains("难度", StringComparison.Ordinal)
                           || text.Contains("打", StringComparison.Ordinal)
                           || text.Contains("开头", StringComparison.Ordinal)
                           || text.Contains("收尾", StringComparison.Ordinal)
                           || text.Contains("部分", StringComparison.Ordinal)
                           // 「刚刚那坨 / 那块什么配置」——他不一定会说「图 / 段」。
                           || text.Contains("那坨", StringComparison.Ordinal)
                           || text.Contains("那块", StringComparison.Ordinal)
                           || text.Contains("这部分", StringComparison.Ordinal)
                           || text.Contains("刚刚那", StringComparison.Ordinal);

            if (structure && mapWord)
                return true;

            bool part = text.Contains("部分", StringComparison.Ordinal);

            if (part && (text.Contains("分析", StringComparison.Ordinal)
                         || text.Contains("配置", StringComparison.Ordinal)
                         || text.Contains("键型", StringComparison.Ordinal)
                         || text.Contains("难度", StringComparison.Ordinal)
                         || text.Contains("怎么", StringComparison.Ordinal)
                         || text.Contains("什么", StringComparison.Ordinal)))
                return true;

            // 「分段 / 段落 / 前半 / 后半 / 中段」本身只是话题词，必须带问法才算在问；
            // 否则「前半段打得我手酸」这种陈述会被误当成要分段数据。
            bool topic = text.Contains("分段", StringComparison.Ordinal)
                         || text.Contains("段落", StringComparison.Ordinal)
                         || text.Contains("前半", StringComparison.Ordinal)
                         || text.Contains("后半", StringComparison.Ordinal)
                         || text.Contains("中段", StringComparison.Ordinal)
                         || ((text.Contains("前面", StringComparison.Ordinal)
                              || text.Contains("后面", StringComparison.Ordinal))
                             && text.Contains("段", StringComparison.Ordinal));

            if (!topic)
                return false;

            // 带问号，或者带“难 / 怎么样 / 多少 / 说说 / 分析”这类问法，才算在问。
            return text.Contains('?') || text.Contains('？')
                   || text.Contains("难", StringComparison.Ordinal)
                   || text.Contains("怎么样", StringComparison.Ordinal)
                   || text.Contains("怎样", StringComparison.Ordinal)
                   || text.Contains("如何", StringComparison.Ordinal)
                   || text.Contains("多少", StringComparison.Ordinal)
                   || text.Contains("说说", StringComparison.Ordinal)
                   || text.Contains("讲讲", StringComparison.Ordinal)
                   || text.Contains("分析", StringComparison.Ordinal)
                   // 「分段 rework 呢 / 分段数据」——没有问号，但明显是在要分段数据。
                   || text.Contains("rework", StringComparison.OrdinalIgnoreCase)
                   || text.Contains("数据", StringComparison.Ordinal);
        }

        /// <summary>
        /// 他问的是不是**「这段什么键型 / 这段怎么打」**（没要数字）。
        ///
        /// 2026-12-13 用户实锤：问她「这段什么键型」，她把整份 rework 数据贴了出来。
        /// 原因是当时只要命中 <see cref="AsksAboutSegments"/> 就把详细分段表（带段星/NPS/LN%）
        /// 塞进上下文，还写死「逐段报键型 + 段难度」—— 她当然照表念。
        ///
        /// 这里把「问键型」和「问难度数据」分开：前者只给键型 + 手感，出口也不许带数字。
        /// </summary>
        public static bool AsksPatternOnly(string? userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
                return false;

            string t = userText!;

            bool patternWord = t.Contains("键型", StringComparison.Ordinal)
                               || t.Contains("配置", StringComparison.Ordinal)
                               || t.Contains("排法", StringComparison.Ordinal)
                               || t.Contains("结构", StringComparison.Ordinal)
                               || t.Contains("这段", StringComparison.Ordinal)
                               || t.Contains("这一段", StringComparison.Ordinal)
                               || t.Contains("那坨", StringComparison.Ordinal)
                               || t.Contains("那块", StringComparison.Ordinal);

            if (!patternWord)
                return false;

            // 只要沾了这些词，就是真的在要数字（难度 / 星数 / rework / 占比 / 档位）。
            bool wantsNumbers = t.Contains("难度", StringComparison.Ordinal)
                                || t.Contains("多难", StringComparison.Ordinal)
                                || t.Contains("星", StringComparison.Ordinal)
                                || t.Contains("rework", StringComparison.OrdinalIgnoreCase)
                                || t.Contains("占比", StringComparison.Ordinal)
                                || t.Contains("数据", StringComparison.Ordinal)
                                || t.Contains("档位", StringComparison.Ordinal)
                                || t.Contains("段位", StringComparison.Ordinal)
                                || t.Contains("多少", StringComparison.Ordinal)
                                || t.Contains("几段", StringComparison.Ordinal)
                                || t.Contains("几星", StringComparison.Ordinal)
                                || t.Contains("几级", StringComparison.Ordinal)
                                || t.Contains("几k", StringComparison.OrdinalIgnoreCase);

            return !wantsNumbers;
        }

        /// <summary>「念数字」的标记 —— 只用来拦「问键型却报难度数据」。</summary>
        private static readonly string[] number_dump_marks =
        {
            "rework", "段星", "NPS", "nps", "占比", "档位", "段位", "星数", "多少星", "整图",
        };

        /// <summary>她这句是不是在念难度数字（不是键型手感）。</summary>
        public static bool DumpsNumbers(string? reply)
        {
            if (string.IsNullOrEmpty(reply))
                return false;

            foreach (string mark in number_dump_marks)
            {
                if (reply!.Contains(mark, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>「他问键型，你却报了难度数据」时让她重说的提醒。</summary>
        public static string BuildPatternOnlyWarning()
        {
            return "\n\n（⚠️ 主人问的是**这段是什么键型、打起来怎么样**，不是难度数据。\n"
                   + "照上面「现在这段」那一行，用「这段是……（键型），……（一句判断：手型/耐力/换手）」回答；\n"
                   + "**不要解释这个键型是什么**，也**不许**报 rework / 段星 / NPS / 百分比 / 段号，"
                   + "别把整张分段表念一遍。1~2 句，说清这一段就行。）";
        }

        /// <summary>主人这句是不是"只是在评价/感慨"（不是问数据）。</summary>
        public static bool IsBareRemark(string? userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
                return false;

            string text = userText!;

            // 2026-11-07：他问分段 / 哪段难时，回复里出现段号、段星数、百分比都是**他点名要的**，
            // 不能套「随口评价却念数据」那条闸门。
            if (AsksAboutSegments(text))
                return false;

            // 「帮我看看 chocomint 的玩家数据」：他是在查账号/好友/聊天/谱面列表，
            // 不是在随口评价这张图；不能套「没问数据却念数据」那条闸门。
            if (AsksAboutProfile(text) || AsksAboutOsuChat(text) || AsksAboutBeatmapList(text))
                return false;

            foreach (string mark in question_marks)
            {
                if (text.Contains(mark, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// 主人这句是不是在**问数据**（和 <see cref="IsBareRemark"/> 正好互补，判定同样保守）。
        ///
        /// 用途：他**真的在问**、而她答得一团糟（编了数 / 念了旧图的数据）时，
        /// 由**代码**把数据如实报给他（见 <see cref="MapDifficulty.AnswerDataQuestion"/>）——
        /// 宁可机械一句，也不许把别的图的数据说成这张图的。
        ///
        /// ⚠️ 判据和 <see cref="IsBareRemark"/> 共用同一份标记表，所以「这图难度挺高的」这种
        ///    **评价**不会被当成提问（用户 2026-10-02 特意强调过这一点）。
        /// </summary>
        public static bool AsksForData(string? userText) =>
            !string.IsNullOrWhiteSpace(userText) && !IsBareRemark(userText);

        /// <summary>她这句是不是在念难度/键型那串数据。</summary>
        public static bool DumpsData(string? reply)
        {
            if (string.IsNullOrEmpty(reply))
                return false;

            foreach (string mark in data_marks)
            {
                if (reply!.Contains(mark, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 「他这一句是不是在**点名要数据**」（比 <see cref="AsksForData"/> 更窄）。
        ///
        /// 用途：他没要数据、她却一个字都不给 → 那是答非所问，得让她照上下文如实报
        /// （真机实锤 2026-10-03：问「这张什么难度」，她答「等下，你要我说哪张？」——**反问了**，
        ///   一个数都没报，而数据就在她上下文里）。
        ///
        /// ⚠️ 故意比 <see cref="AsksForData"/> 窄：像「这图我打得了吗」这种**判断题**不算，
        ///    否则会逼着她对一句"能不能打"念一串数字。
        /// </summary>
        public static bool AsksForDifficulty(string? userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
                return false;

            // 「推荐难度」是一个独立的账号派生值，不是这张图的 rework 报告；
            // 不能因为句子里有「难度」就逼她报五项。
            if (AsksAboutRecommendedDifficulty(userText))
                return false;

            // 账号 / 好友 / 聊天 / 谱面列表问题也不是「这张图的难度」。
            if (AsksAboutProfile(userText) || AsksAboutOsuChat(userText) || AsksAboutBeatmapList(userText))
                return false;

            foreach (string mark in difficulty_marks)
            {
                if (userText!.Contains(mark, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 「他这一句要的是**整份难度报告**吗」（难度 / 段位 / 档位）—— 是的话，
        /// **五项一个都不许漏**（rework 难度 / 米档位 / 面档位 / 长条占比 / 键型；
        /// 用户 2026-10-02 为「漏项」投诉过两次）。见 <see cref="MapDifficulty.MissingItems"/>。
        ///
        /// ⚠️ 故意**不**收「多少星」：他只问星数时，逼她念五项是答非所问。
        /// </summary>
        public static bool AsksForFullReport(string? userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
                return false;

            // ★ 2026-11-08：「我的谱面推荐难度是多少」里有「难度 / 多少」，
            //   旧逻辑把它当成「要这张图的整份五项报告」，闸门于是逼她念当前图的
            //   rework / 档位 / 占比 / 键型 —— 完全答非所问。推荐难度不是这张图的报告。
            if (AsksAboutRecommendedDifficulty(userText))
                return false;

            // 账号 / 好友 / 聊天 / 谱面列表问题不要求当前图的五项报告。
            if (AsksAboutProfile(userText) || AsksAboutOsuChat(userText) || AsksAboutBeatmapList(userText))
                return false;

            // 2026-11-07 真机：问「各个部分是什么键型和难度」时，以前被这句里的「难度」
            // 误判成「要整图五项报告」，把分段回答拦掉逼她补米档位 / LN 档位。
            // 分段问句要的是分段表，不是整图五项报告。
            if (AsksAboutSegments(userText))
                return false;

            // ★ 2026-11-07 真机：他问「那是不是比 rework 难度高？」——句子里有「难度」，
            //   旧逻辑就逼她报五项，于是答成「对。官方…档位是…面档…」的报告腔。
            //   这里先认**问数据的形状**：只有「多少 / 什么 / 几 / 报一下 / 怎么样…」
            //   才需要整份报告；单纯比较高低、问是不是，按一句判断回答。
            bool asksDataShape = userText!.Contains("多少", StringComparison.Ordinal)
                                 || userText.Contains("什么", StringComparison.Ordinal)
                                 || userText.Contains("啥", StringComparison.Ordinal)
                                 || userText.Contains("几", StringComparison.Ordinal)
                                 || userText.Contains("报一下", StringComparison.Ordinal)
                                 || userText.Contains("说一下", StringComparison.Ordinal)
                                 || userText.Contains("数据", StringComparison.Ordinal)
                                 || userText.Contains("面板", StringComparison.Ordinal)
                                 || userText.Contains("明细", StringComparison.Ordinal)
                                 || userText.Contains("怎么样", StringComparison.Ordinal)
                                 || userText.Contains("如何", StringComparison.Ordinal)
                                 || userText.Contains("难吗", StringComparison.Ordinal)
                                 || userText.Contains("难不难", StringComparison.Ordinal)
                                 || userText.Contains("多难", StringComparison.Ordinal)
                                 || userText.EndsWith("难度？", StringComparison.Ordinal)
                                 || userText.EndsWith("难度?", StringComparison.Ordinal)
                                 || userText.EndsWith("档位？", StringComparison.Ordinal)
                                 || userText.EndsWith("档位?", StringComparison.Ordinal)
                                 || userText.EndsWith("段位？", StringComparison.Ordinal)
                                 || userText.EndsWith("段位?", StringComparison.Ordinal);

            if (!asksDataShape)
                return false;

            foreach (string mark in full_report_marks)
            {
                if (userText.Contains(mark, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 「他这一句是**判断题**吗」——「我能不能打 / 打得过吗 / 能不能行 / 行不行 / 会不会太难」这类。
        ///
        /// 用户 2026-10-03 反馈（截图）：「我问她我能不能打之类的问题她**无脑回复 rework 数据**」；
        /// 同日第二次反馈：「问她『这图能不能打』『这图能不能行』时**太容易直接贴脸 rework 数据**了
        /// 导致答非所问」。
        ///
        /// 所以判据要按**问法形状**认，而不是只认几个固定短语：
        ///   • 可行性词：能不能 / 可不可以 / 行不行 / 会不会 / 要不要 / 该不该 / 值不值得 …
        ///   • 结果词：打得过 / 打得了 / 能过 / 能打 / 能FC / 能上 / 能玩 / 顶得住 …
        ///
        /// ⚠️ 故意**不命中**真正的数据问句（「这图打起来多少难度」「多少星」「jumpstream 占多少」）。
        /// </summary>
        public static bool AsksJudgement(string? userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
                return false;

            foreach (string mark in judgement_marks)
            {
                if (userText!.Contains(mark, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            // 形状一：可行性问法（后面跟什么动词都算 —— 「能不能行」「能不能打」「能不能上榜」都是判断题）
            if (feasibility_re.IsMatch(userText!))
                return true;

            // 形状二：打不打得过的说法
            return outcome_re.IsMatch(userText!);
        }

        /// <summary>
        /// 「他这一句是在让你**推荐 / 挑一张图**吗」——「推荐一张」「打什么好」「有什么图能打」
        /// 「给我挑一张」「换一张」…
        ///
        /// 用户 2026-10-03 反馈：「我让她给我推荐一张图打时，她**直接按照当前选的谱难度**来推荐了，
        /// 不像真人的回复」→ 我们要给她**真实候选列表**（见 <see cref="MapLibrary"/>）。
        /// </summary>
        public static bool AsksRecommendation(string? userText)
            => RecommendIntent.Classify(userText) == RecommendTarget.Map;

        /// <summary>「他问的是能不能打，你却念了一串数据」时的重说提醒。</summary>
        public static string BuildJudgementWarning(string? currentMapName)
        {
            string who = string.IsNullOrWhiteSpace(currentMapName) ? "现在这张图" : $"现在这张图（「{currentMapName}」）";

            return "\n\n（⚠️ 主人这一句**是在问「能不能打」**（判断题），**不是**让你报数据 —— "
                   + "你上一句把 rework 难度、档位、占比、键型念了一遍，那**不是回答**。\n"
                   + $"**重说一句**：针对{who}给他**判断 + 建议**（能打 / 偏难别硬撑 / 先换一张 / 注意哪一段），"
                   + "依据是「**他自报的水平 + 这张图的 rework 难度**」（上面都给了）；"
                   + "**最多提一个数**当依据，**不许**把五项报告念一遍。1~2 句、不超过 80 字。）";
        }

        /// <summary>
        /// 她这句里**有没有如实说「我没有这份数据」**（不知道 / 还没算出来…）。
        ///
        /// 用途：主人问难度、而这张图**本地真的没算出数据**时，她必须如实说没有
        /// （用户 2026-10-03：「她会评价上一张识别到的图，而不是**回答不知道**」）。
        /// </summary>
        public static bool SaysNoData(string? reply)
        {
            if (string.IsNullOrEmpty(reply))
                return false;

            foreach (string mark in no_data_marks)
            {
                if (reply!.Contains(mark, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>「他问数据、可这张图我这边没算出来，她却没说」时的重说提醒。</summary>
        public static string BuildNoDataWarning(string? currentMapName)
        {
            string who = string.IsNullOrWhiteSpace(currentMapName) ? "现在这张图" : $"现在这张图（「{currentMapName}」）";

            return $"\n\n（⚠️ 主人问的是{who}的难度/段位，**可这张图我这边真的没算出数据**（上面写明了）。"
                   + "你上一句**没把这件事说出来**，也没给他一个明确回答。\n"
                   + "**重说一句**：如实告诉他「这张图我这边还没算出来 / 我不知道」，"
                   + "**不许**拿别的图（上一张、或者你以前说过的某张）的数字、档位、占比、键型来顶，"
                   + "也**不许自己估一个**。1~2 句、不超过 80 字。）";
        }

        /// <summary>
        /// 「他问的是谱面列表那个 Recommended 星数吗」。
        ///
        /// 2026-11-08 真机：他说「我的谱面推荐难度是多少」，被拆成
        /// 「推荐（一张图）」+「难度（当前图）」两件事，最后答成候选推荐 / 「我这里没有」。
        /// 这个数其实是账号 pp 的派生值（官网 Beatmap Listing 的 Recommended 过滤项），
        /// 必须单独认出来，不能再套当前谱面的五项报告。
        /// </summary>
        public static bool AsksAboutRecommendedDifficulty(string? userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
                return false;

            string text = userText!;

            if (text.Contains("推荐难度", StringComparison.Ordinal)
                || text.Contains("推荐 难度", StringComparison.Ordinal)
                || text.Contains("recommended", StringComparison.OrdinalIgnoreCase))
                return true;

            // 「谱面列表的推荐是多少 / 列表推荐几星」这种省略说法。
            return text.Contains("谱面列表", StringComparison.Ordinal)
                   && text.Contains("推荐", StringComparison.Ordinal);
        }

        /// <summary>
        /// 「他问的是**个人资料 / 好友名单**这类大块账号信息吗」。
        /// 这类问题只靠 pp 那行不够，要把主页字段、入坑时间、好友列表一起带上。
        /// </summary>
        public static bool AsksAboutPersonalInfo(string? userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
                return false;

            string text = userText!;

            return text.Contains("个人信息", StringComparison.Ordinal)
                   || text.Contains("个人资料", StringComparison.Ordinal)
                   || text.Contains("我的信息", StringComparison.Ordinal)
                   || text.Contains("我的资料", StringComparison.Ordinal)
                   || text.Contains("主页", StringComparison.Ordinal)
                   || text.Contains("入坑", StringComparison.Ordinal)
                   || text.Contains("注册", StringComparison.Ordinal)
                   || text.Contains("好友", StringComparison.Ordinal)
                   || text.Contains("粉丝", StringComparison.Ordinal)
                   || text.Contains("徽章", StringComparison.Ordinal)
                   || text.Contains("支持者", StringComparison.Ordinal)
                   || text.Contains("kudosu", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>「他问的是 osu 聊天 / 私聊 / 频道消息吗」。</summary>
        public static bool AsksAboutOsuChat(string? userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
                return false;

            string text = userText!;

            return text.Contains("osu聊天", StringComparison.OrdinalIgnoreCase)
                   || text.Contains("私聊", StringComparison.Ordinal)
                   || text.Contains("聊天频道", StringComparison.Ordinal)
                   || text.Contains("谁给我发", StringComparison.Ordinal)
                   || text.Contains("最近消息", StringComparison.Ordinal)
                   || text.Contains("消息记录", StringComparison.Ordinal)
                   || text.Contains("频道里", StringComparison.Ordinal)
                   || text.Contains("谁在频道", StringComparison.Ordinal);
        }

        /// <summary>「他问的是本地谱面列表的统计 / 检索吗」。</summary>
        public static bool AsksAboutBeatmapList(string? userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
                return false;

            string text = userText!;

            return text.Contains("谱面列表", StringComparison.Ordinal)
                   || text.Contains("本地谱面", StringComparison.Ordinal)
                   || text.Contains("谱库", StringComparison.Ordinal)
                   || text.Contains("多少张图", StringComparison.Ordinal)
                   || text.Contains("几张图", StringComparison.Ordinal)
                   || text.Contains("谱面数量", StringComparison.Ordinal)
                   || text.Contains("图的数量", StringComparison.Ordinal);
        }

        /// <summary>
        /// 「他这一句问的是**账号数据**吗」（我的 pp / 总 pp / 账号画像 / 全球排名 / 游玩时长…）。
        ///
        /// 2026-11-07 真机：他问「我的玩家数据，我的 osumania 的 pp 多少」，
        /// 因为句子里有「数据 / 多少」，被 <see cref="AsksAboutGame"/> 当成了问这张图，
        /// 于是塞进谱面上下文、却没把账号块带进去 —— 她只能拿 rework 数据顶，或者干脆说看不到。
        ///
        /// ⚠️ 「pp 图 / pp 谱」是谱面概念（rework 星数低于实际星数），不算账号；
        ///    这里必须排除，否则他会把「这张 pp 图怎么样」也当成问账号。
        /// </summary>
        public static bool AsksAboutProfile(string? userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
                return false;

            string text = userText!;

            // ★ 2026-11-08：「我的谱面列表推荐难度是多少」被当成问这张图的难度 +
            //   「推荐」被当成让他推荐一张图，最后答成「列表上那个推荐难度我这里没有」。
            //   推荐难度是**账号 pp 的派生值**，不是当前谱面报告；先归到账号这一路。
            if (AsksAboutRecommendedDifficulty(text))
                return true;

            // ★ 2026-11-08：mania 的 4K / 7K 是单独的 variant。他常在问完总排名后
            //   补一句「4k 模式呢 / 纯 4k 排名」—— 那仍是账号数据，不能因为句子里没有「我」就丢掉画像。
            if ((text.Contains("4k", StringComparison.OrdinalIgnoreCase)
                 || text.Contains("7k", StringComparison.OrdinalIgnoreCase))
                && (text.Contains("排名", StringComparison.Ordinal)
                    || text.Contains("模式", StringComparison.Ordinal)
                    || text.Contains("pp", StringComparison.OrdinalIgnoreCase)))
                return true;

            // ★ 2026-11-08：个人信息 / 主页 / 入坑时间 / 好友名单也走账号这一路。
            if (text.Contains("个人信息", StringComparison.Ordinal)
                || text.Contains("个人资料", StringComparison.Ordinal)
                || text.Contains("我的信息", StringComparison.Ordinal)
                || text.Contains("我的资料", StringComparison.Ordinal)
                || text.Contains("我的主页", StringComparison.Ordinal)
                || text.Contains("主页", StringComparison.Ordinal)
                || text.Contains("入坑", StringComparison.Ordinal)
                || text.Contains("注册", StringComparison.Ordinal)
                || text.Contains("粉丝", StringComparison.Ordinal))
                return true;

            // 好友 / 粉丝数同样在本地登录状态里，别让她说「我这里没有」。
            if ((text.Contains("好友", StringComparison.Ordinal) || text.Contains("粉丝", StringComparison.Ordinal))
                && (text.Contains("多少", StringComparison.Ordinal)
                    || text.Contains("几个", StringComparison.Ordinal)
                    || text.Contains("列表", StringComparison.Ordinal)
                    || text.Contains("数", StringComparison.Ordinal)
                    || text.Contains("谁", StringComparison.Ordinal)
                    || text.Contains("都有", StringComparison.Ordinal)
                    || text.Contains("哪些", StringComparison.Ordinal)))
                return true;

            if (text.Contains("账号", StringComparison.Ordinal)
                || text.Contains("画像", StringComparison.Ordinal)
                || text.Contains("我的数据", StringComparison.Ordinal)
                || text.Contains("玩家数据", StringComparison.Ordinal)
                || text.Contains("我的统计", StringComparison.Ordinal)
                || text.Contains("游玩时长", StringComparison.Ordinal)
                || text.Contains("总时长", StringComparison.Ordinal)
                || text.Contains("打了多少次", StringComparison.Ordinal)
                || (text.Contains("全球排名", StringComparison.Ordinal)
                    && (text.Contains("我", StringComparison.Ordinal)
                        || text.Contains("账号", StringComparison.Ordinal))))
                return true;

            // 「我的 pp / 总 pp / 我的 osumania 的 pp / 账号 pp」
            if (Regex.IsMatch(text, @"(我的|总|账号|玩家|osu|osumania|mania)[^，。！？\s]{0,8}pp",
                              RegexOptions.IgnoreCase))
                return true;

            // ★ 2026-11-14 真机：「我多少pp，排名多少」被当成问这张图的难度，
            //   最后答成「这张图我还没算出来」。只要句子里有「我 + pp + 多少/排名/分」
            //   就是账号，不要求写成「我的 pp」。
            if (text.Contains("我", StringComparison.Ordinal)
                && text.Contains("pp", StringComparison.OrdinalIgnoreCase)
                && (text.Contains("多少", StringComparison.Ordinal)
                    || text.Contains("排名", StringComparison.Ordinal)
                    || text.Contains("几", StringComparison.Ordinal)
                    || text.Contains("分", StringComparison.Ordinal))
                && !text.Contains("pp图", StringComparison.Ordinal)
                && !text.Contains("pp谱", StringComparison.Ordinal)
                && !text.Contains("pp面", StringComparison.Ordinal))
                return true;

            // 「我排名多少 / 我排多少名 / 我第几」——问自己的排名，不是这张图的榜。
            if (Regex.IsMatch(text, @"我[^，。！？\s]{0,12}(排名|排多少|多少名|第几)"))
                return true;

            // 「pp 多少 / pp 排名 / pp 数据」；但「pp 图 / pp 谱」不是账号。
            foreach (Match m in Regex.Matches(text, "pp", RegexOptions.IgnoreCase))
            {
                int after = m.Index + m.Length;
                string rest = after < text.Length ? text[after..] : "";

                if (rest.StartsWith("图", StringComparison.Ordinal)
                    || rest.StartsWith("谱", StringComparison.Ordinal)
                    || rest.StartsWith("面", StringComparison.Ordinal))
                    continue;

                // 允许「，排名多少」这种中间带标点的写法。
                if (Regex.IsMatch(rest, @"^[\s，,。；;]*(多少|几|有|是|值|排名|数据|分|了)"))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 「他这一句问的是**游戏里的事**吗」（难度/数据/键型/多少星/时长/歌名/能不能打/水平…）。
        ///
        /// 用途：他问正事的时候，**不许**掺感情/撒娇那种与问题无关的台词
        /// （用户反馈：「和她讨论图的难度时她时不时蹦出一句『才没有更喜欢你』」）。
        /// 见 <see cref="SwaetOffTopicGate"/>。
        ///
        /// ⚠️ 只覆盖**游戏/数据话题**：日常闲聊（「你在干嘛」「今天好累」）不算，
        ///    那时候她说点撒娇的话本来就在人设里。
        /// </summary>
        public static bool AsksAboutGame(string? userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
                return false;

            foreach (string mark in game_topic_marks)
            {
                if (userText!.Contains(mark, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 「这句是在问这张图的**硬数据**吗」——键型名 / 档位名（alpha / beta / reform / dan）/
        /// 「有没有 alpha」「technic 占多少」这类。
        ///
        /// 2026-11-20 真机：他在选歌界面问「这图应该有alpha了吧」「technic」，
        /// 旧逻辑当成「随口评价」，不给她谱面数据；闸门又逼她报数 → 她只能回「刚才走神了，你再说一次？」。
        /// 现在这类追问一律按「图内数据问题」处理，把当前谱面数据带进上下文。
        /// </summary>
        public static bool AsksAboutMapFacts(string? userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
                return false;

            foreach (string mark in map_fact_marks)
            {
                if (userText!.Contains(mark, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>「图内硬数据」的标记（见 <see cref="AsksAboutMapFacts"/>）。</summary>
        private static readonly string[] map_fact_marks =
        {
            "alpha", "beta", "gamma", "reform", "dan", "段位", "档位", "米档", "面档",
            "键型", "占比", "technic", "minijack", "jumpstream", "chordjack", "handstream",
            "trill", "jack", "stream", "rework", "多少星", "星数",
        };

        /// <summary>「他问的是游戏里的事」的标记（见 <see cref="AsksAboutGame"/>）。</summary>
        private static readonly string[] game_topic_marks =
        {
            "难度", "段位", "档位", "数据", "键型", "占比", "明细", "rework", "星", "bpm",
            "多少", "几段", "几星", "几个", "成绩", "连击", "准度", "acc", "miss", "分数",
            "名字", "歌名", "曲名", "图", "水平", "多长", "多久", "键位", "速度", "mod",
            "能不能打", "打得了", "打得过", "能fc", "能 FC",
        };

        /// <summary>
        /// 「他**没问你难度数据**，你却贴了整份报告」时的重说提醒。
        ///
        /// 用户 2026-10-03 第二次反馈：「让说 rework 的判定再严格一些，问她『这图能不能打』
        /// 『这图能不能行』时**太容易直接贴脸 rework 数据**了导致答非所问」。
        /// </summary>
        public static string BuildFocusWarning(string? message)
        {
            string said = string.IsNullOrWhiteSpace(message) ? "他这一句" : $"他这一句（「{message}」）";

            return $"\n\n（⚠️ {said}**不是**在问你难度数据 —— 可你把 rework 难度 / 档位 / 长条占比 / 键型"
                   + "一口气贴了上去，那是**答非所问**。\n"
                   + "**重说一句**：**先直接回答他问的那件事**（能不能打 / 行不行 / 要不要 / 好不好…），"
                   + "数据**最多提一项**当依据（比如那一条星数或 rework 难度）；"
                   + "他**明确问**「多少难度 / 什么段位 / 键型」时才把五项报全。1~2 句、不超过 80 字。）";
        }

        /// <summary>
        /// 「他这一句是在问**多少星**吗」（`多少星 / 几星 / 星数`）。
        ///
        /// 用途：离线实测（2026-10-03）「这张图多少星」她拿 **rework 报告**顶上去了 ——
        /// 官方星数和 rework 难度是两套刻度（踩坑 91），问星数就该报星数。
        /// </summary>
        public static bool AsksForStar(string? userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
                return false;

            foreach (string mark in star_marks)
            {
                if (userText!.Contains(mark, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>「问星数」的标记。</summary>
        private static readonly string[] star_marks = { "多少星", "几星", "星数", "多少★", "几★" };

        /// <summary>她这句里**有没有报数据**（难度数字 / 档位名 / 占比 / 键型）。</summary>
        public static bool RecitesData(string? reply)
        {
            if (string.IsNullOrEmpty(reply))
                return false;

            if (DumpsData(reply) || SwaetTierGate.HasLabel(reply))
                return true;

            foreach (Match m in number_re.Matches(reply!))
            {
                if (!double.TryParse(m.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                    continue;

                bool integer = Math.Abs(v - Math.Round(v)) < 1e-9;

                if (!integer || Math.Abs(v) >= 21)
                    return true;
            }

            return false;
        }

        /// <summary>「他在问数据，你却一个数都没给」时的重说提醒。</summary>
        public static string BuildAnswerWarning(string? currentMapName)
        {
            string who = string.IsNullOrWhiteSpace(currentMapName)
                ? "上下文里**最新给出的那张图**"
                : $"上下文里**最新给出的那张图**（「{currentMapName}」）";

            return "\n\n（⚠️ 主人这一句**是在问数据**（难度 / 段位 / 多少 / 键型…），"
                   + "可你上一句**一个数据都没给**（反问、打岔、只说了句「挺难的」都算）。\n"
                   + $"**重说一句**：直接照{who}的数据报 —— **rework 难度、米档位、面档位（LN）、"
                   + "长条占比、键型**，上面给了几项就报几项（**数字照抄、档位名照抄**）；"
                   + "**不许反问、不许说「我不知道」、不许说「你要我说哪张」** —— 数据就在上面；"
                   + "历史里别的图的数据一律作废。1~2 句、不超过 80 字。）";
        }

        /// <summary>「他问的是难度/段位，你却漏项了」时的重说提醒。</summary>
        public static string BuildMissingWarning(List<string> missing) =>
            $"\n\n（⚠️ 主人这一句问的是**难度/段位**，这几项你上一句**没报**：{string.Join("、", missing)}。"
            + "他要求的是**一项都不许漏**（rework 难度 / 米档位 / 面档位（LN）/ 长条占比 / 键型）。\n"
            + "**重说一句**：把上面这几项**照抄**补上（数字照抄、档位名照抄，一个都不许漏、不许只报一项）；"
            + "上面没给的项就别提。1~2 句、不超过 80 字。）";

        /// <summary>重生成时追加在她那句话后面的提醒。</summary>
        public static string BuildWarning() =>
            "\n\n（⚠️ 主人刚才那句**只是在评价、不是在问数据**（比如「这图挺难的」这种感慨）——"
            + "回答里**不许**出现 rework 难度、档位名、段位、占比、百分比、键型明细这类数据。"
            + "**重说一句**：就当他在跟你聊感受，接他的话就行（附和 / 吐槽 / 关心都可以）；"
            + "如果你想提图，最多顺口带一句**不带数字**的段落手感（比如「后半那串长条挺磨人」），"
            + "**不许**背分段表、段星数。1~2 句、不超过 80 字。）";
    }
}
