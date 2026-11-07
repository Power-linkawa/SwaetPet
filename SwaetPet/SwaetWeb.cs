using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SwaetPet
{
    /// <summary>
    /// **联网搜索** —— 用户 2026-10-04：「把真正的联网搜索接上」。
    ///
    /// 设计（两条触发路径 + 一条硬规矩）：
    ///   ① **他明说**「搜一下 X / 帮我查 X」→ 插件先搜，再把结果当成"这次上下文"给她；
    ///   ② **她自己要求**：不知道怎么答时，让她只输出 `[[search: 查询词]]`（一行），
    ///      插件去搜，然后把结果喂回去让她重说（和 `[[emotion:]]`/`[[remember:]]` 同一套标记机制）；
    ///   ③ 结果一律进「你只知道这些」的约束里：**只能用检索结果里的内容**，不许补细节、不许编来源。
    ///
    /// 提供两个 provider：
    ///   • <c>duckduckgo</c>（**默认、免 key**）：抓 DuckDuckGo 的 HTML 结果页，容错解析标题/摘要/链接；
    ///   • <c>custom</c>：自建 SearXNG 或任何返回 JSON 的服务，配置 URL 模板（含 <c>{q}</c>）与可选 Key。
    ///
    /// ⚠️ 免 key 那条本质是"抓网页"，对方改版就会失效 —— 所以：
    ///   • 解析失败**不抛异常**，如实告诉用户"没查到"，让她别编；
    ///   • 日志里打原始状态码与解析到的条数，方便排查。
    /// </summary>
    public static class SwaetWeb
    {
        private static readonly HttpClient http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(20)
        };

        /// <summary>一条检索结果。</summary>
        public readonly record struct Hit(string Title, string Snippet, string Url);

        /// <summary>一次检索的产物：结果列表 + （AI 搜索才有）**已经归纳好的答案**。</summary>
        public readonly record struct Found(List<Hit> Hits, string Answer, string Provider, string? Error);

        /// <summary>
        /// **自动判断这句话要不要联网**（用户 2026-10-04：「她不能根据我的话**来检索网上适合的信息**来回答吗」）。
        ///
        /// 以前只有两条路：他明说「搜一下 X」，或者**她自己**要求（[[search: …]]）。
        /// 这条是第三条、也是更自然的一条：**从他的话里自己判断 + 自己拼查询词**。
        ///
        /// 判定要**保守**（宁可不搜，也别每次说话都发一次请求）：
        ///   • 命中外向信息的标记（天气/新闻/最新/谁/哪年/多少钱/在哪/发布/版本/攻略/比赛/排名…）；
        ///   • 而且这**不是**在问这张图/游戏里的事（那些数据本来就在她手里，搜是浪费）；
        ///   • 而且不是纯粹的"关于他/关于她自己"的话。
        /// 命中后：剥掉口语（帮我/看看/请问/…/吗呢吧），再把 天气 这类补成「XX 天气预报」。
        /// </summary>
        public static (bool Need, string Query, string Why) AutoQuery(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return (false, "", "");

            string t = text!.Trim();

            // ★ 用户在 2026-11-06 让推荐「nanahira 的歌」时，旧路径当成谱面推荐，
            //   把「推荐」送进搜索也查不出歌单。音乐推荐单独拼查询词，且优先于
            //   「打图」上下文判断（「适合打图的歌」仍然是在问歌）。
            if (RecommendIntent.Classify(t) == RecommendTarget.Music)
            {
                string musicQuery = MusicRequest.SearchQuery(t);

                if (musicQuery.Length >= 2)
                    return (true, musicQuery, "音乐推荐");
            }

            // 问游戏里的事（难度/键型/星数/这张图/分段配置）→ 她手里有数据，不搜。
            // 例外：问的是**玩家/论坛/贴吧/Reddit 的评价或讨论** —— 那是外面的事，该搜。
            if ((SwaetRemarkGate.AsksAboutGame(t) || SwaetRemarkGate.AsksAboutSegments(t))
                && !LooksLikeCommunity(t))
                return (false, "", "");

            // 关于他自己/她自己的话（心情、日常）→ 不搜
            if (LooksPersonal(t))
                return (false, "", "");

            // 他在吐槽「这句话 AI 味 / 什么说法 / 别念稿」——这是对她说话方式的反馈，
            // 不是外面的事。2026-11-07 真机：这句被拿去搜了「别急着抢是 说法，ai味」。
            if (LooksLikeStyleFeedback(t))
                return (false, "", "");

            string? hit = FirstHit(t, external_marks);

            if (hit == null)
            {
                // ★ 2026-11-06：识别器没认出来的**问题**，不要硬套本地模板；
                //   只要不是关于他自己 / 她自己的私事，就按他的话实时搜一次再答。
                //   这就是「实现有问题时，也要能实时搜索和回答」的兜底。
                // ⚠️ 2026-11-07 真机：她把他说的「没有呢」「还没过第二段？」都当成
                //    「需要联网的问题」，去搜了「没有」「还没过第二段」——纯属浪费 token，
                //    搜索结果还会污染她的回答。只有**真的有实质内容**的问句才走兜底。
                if (LooksLikeQuestion(t) && LooksSubstantive(t))
                {
                    string fallback = Keywordize(CleanQuery(t), t);

                    if (fallback.Length >= 2)
                        return (true, fallback.Length > 120 ? fallback[..120] : fallback, "通用问题兜底");
                }

                return (false, "", "");
            }

            string q = CleanQuery(t);

            if (q.Length < 2)
                return (false, "", "");

            q = Keywordize(q, t);

            if (q.Length < 2)
                return (false, "", "");

            // 新闻/时事：必须带日期 + 新闻热点，否则「今天发生了 大事」只会搜到教材
            if (LooksLikeNews(t))
                q = BuildNewsQuery(t);
            // 玩家问答/讨论：补上 osu 语境，搜出来才像玩家社区而不是泛泛的网页
            else if (LooksLikeCommunity(t) && !q.Contains("osu", StringComparison.OrdinalIgnoreCase))
                q = "osu! " + q;

            return (true, q.Length > 120 ? q[..120] : q, hit);
        }

        /// <summary>
        /// 把口语问句压成**关键词式**查询。
        ///
        /// ⚠️ 为什么必须做（都是 2026-10-04 的实测）：
        ///   • 「明天南宁什么天气 天气预报」→ Bing 前三条是**鲁迅的《明天》**（被"明天"带跑了）；
        ///   • 「南宁 天气预报」/「南宁 明天 天气预报」→ 前三条全是真天气站，还带「12 小时之前」；
        ///   • 「osu! 世界第一现在是谁」→ 泛泛的 osu! 首页；压成「osu! 世界第一」才像个查询。
        /// 所以：**疑问词/口语词一律换成空格**，剩下的当查询词用。
        /// </summary>
        public static string Keywordize(string q, string original)
        {
            string k = Regex.Replace(q,
                @"(什么|怎么样|怎样|如何|为什么|怎么回事|多少|哪一个|哪个|哪里|哪儿|哪边|是谁|谁是|"
                + @"是不是|有没有|能不能|可不可以|现在|麻烦|请问|帮我|看看|一下|想问问|问问)",
                " ");

            k = Regex.Replace(k, @"\s+", " ").Trim();

            if (k.Length < 2)
                k = q;

            // 天气：用「地名 [明天] 天气预报」这个**实测有效**的形状
            if (k.Contains("天气", StringComparison.Ordinal) || k.Contains("气温", StringComparison.Ordinal))
            {
                string place = Regex.Replace(k, @"(天气|预报|气温|温度|几度|下雨|降雨|多少度|明天|今天|后天|的)", " ");
                place = Regex.Replace(place, @"\s+", " ").Trim();

                if (place.Length >= 2)
                    return place + (original.Contains("明天", StringComparison.Ordinal) ? " 明天 天气预报" : " 天气预报");
            }

            return k;
        }

        /// <summary>外向信息标记 —— 只有这些才值得联网（问句形式另算）。</summary>
        private static readonly string[] external_marks =
        {
            // 天气 / 时间
            "天气", "气温", "下雨", "降雨", "台风", "温度", "几度", "空气质量",
            // 新闻 / 时效
            "新闻", "最近", "最新", "今天发生", "昨天发生", "发生了什么", "热点", "热搜", "头条", "近期",
            // 事实性询问
            "是谁", "谁是", "哪位", "哪个", "明星", "叫什么", "名字",
            "什么牌子", "哪个国家", "哪一年", "哪年", "什么时候", "多少钱",
            "价格", "在哪", "哪里买", "怎么样才能", "几号", "几点", "多远", "多重", "多高",
            // 作品 / 资料
            "攻略", "怎么打", "怎么玩", "教程", "资料", "百科", "官网", "下载地址", "版本号",
            "更新了", "发布会", "bpm 是多少",
            // 赛事 / 榜单
            "比赛", "赛事", "世界第一", "排名", "冠军", "选手",
            // 玩家社区 / 问答 / 讨论（用户 2026-10-25：「玩家问答和对话」）
            "玩家", "论坛", "贴吧", "reddit", "discord", "问答", "评测", "评价", "风评",
            "讨论", "心得", "经验", "网友", "大家", "别人", "怎么练", "练习", "手法", "打法",
            "外设", "键盘", "轴体", "键帽", "推荐",
            // 通用"查一下"的口头表达
            "帮我看看", "帮我查", "搜一下", "查一下", "查查", "上网", "网上",
        };

        /// <summary>「玩家问答/社区讨论」类标记 —— 这类即使带「图」字也该联网，因为答案在别人嘴里。</summary>
        private static readonly string[] community_marks =
        {
            "玩家", "论坛", "贴吧", "reddit", "discord", "问答", "评测", "评价", "风评",
            "讨论", "心得", "经验", "网友", "大家", "别人", "怎么练", "练习", "手法", "打法",
            "外设", "键盘", "轴体", "键帽",
        };

        public static bool LooksLikeCommunity(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            return FirstHit(text!, community_marks) != null;
        }

        /// <summary>顺手把口语剥掉，尽量留下"查询词"。</summary>
        public static string CleanQuery(string text)
        {
            string q = text.Trim();

            // 开头那些客套 / 请求（可**叠加**：帮我 + 看看 + 一下 …，所以用重复组）
            q = Regex.Replace(q,
                @"^((喂|哎|那个|话说|我说|请问|麻烦|帮我|给我|你能不能|你能|你可以|看看|看一下|看下|瞧瞧|"
                + @"我想知道|我想问|想问问|问一下|说一下|说说看|说说|一下|查一查|查查|搜一搜|搜搜)[，,。！!？?\s]*)+",
                "");

            // 「推荐个游戏 / 推荐点吃的」→ 去掉请求词，别拿「推荐」本身去搜。
            q = Regex.Replace(q, @"^推荐(一下|点|个|一个|一首|一张)?\s*", "");

            // 结尾的语气词
            q = Regex.Replace(q, @"[，,。！!？?～~\s]*(吗|呢|吧|啊|呀|哇|哦|嘛|来着|了|的)\s*$", "");
            q = q.Trim().Trim('，', ',', '。', '！', '!', '？', '?', '～', '~').Trim();

            return q;
        }

        /// <summary>他是不是在吐槽她「说话像 AI / 这句什么说法 / 别念稿」。</summary>
        private static bool LooksLikeStyleFeedback(string text)
        {
            foreach (string mark in new[]
                     {
                         "ai味", "ai 味", "AI味", "ai感", "ai 感", "像ai", "像 ai", "机器味", "公式化",
                         "人味", "不像人", "像人", "说法", "念稿", "语气", "用词", "措辞",
                         "说话方式", "别这么说话", "换个说法", "什么毛病",
                     })
            {
                if (text.Contains(mark, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static bool LooksPersonal(string text)
        {
            foreach (string w in new[]
                     {
                         "心情", "难过", "开心", "好累", "困", "睡不着", "晚饭", "午饭", "早饭", "吃了什么",
                         "喜欢你", "喜欢我", "想抱", "陪我", "摸摸", "你怎么样", "你在干嘛",
                     })
            {
                if (text.Contains(w, StringComparison.Ordinal))
                    return true;
            }

            // 只在说"我"自己、而且没提到外面的事 → 当私事
            return false;
        }

        /// <summary>像在问事实 / 东西，而不是闲聊或命令。</summary>
        private static bool LooksLikeQuestion(string text)
            => text.Contains('?') || text.Contains('？')
               || Regex.IsMatch(text, @"什么|怎么|为什么|哪|谁|多少|如何|是否|有没有|吗|呢|请问");

        /// <summary>
        /// 这句话除了「没有 / 然后 / 你觉得 / 呢」之外，还有没有**实质内容**。
        /// 用来拦住「没有呢」「真的吗」「那你觉得呢」这种纯对话应答，别拿它们去联网。
        /// </summary>
        private static bool LooksSubstantive(string text)
        {
            string s = Regex.Replace(text, @"[^\p{L}\p{N}]", "");

            foreach (string filler in new[]
                     {
                         "没有", "还没", "还没过", "然后", "觉得", "你说", "真的", "这个", "那个",
                         "这样", "那样", "怎么", "为什么", "什么", "哪", "谁", "多少", "如何",
                         "今天", "现在", "我", "你", "他", "她", "的", "了", "呢", "吗", "啊", "吧", "呀", "哦", "嗯",
                         "是", "对", "好",
                     })
                s = s.Replace(filler, "", StringComparison.Ordinal);

            return s.Length >= 2;
        }

        private static string? FirstHit(string text, string[] marks)
        {
            foreach (string m in marks)
            {
                if (text.Contains(m, StringComparison.OrdinalIgnoreCase))
                    return m;
            }

            return null;
        }

        // ---- 同一个查询短时间内不重复搜（省调用；他连着问同一件事时不至于请求两遍）----
        private static string lastQuery = "";
        private static string lastBlock = "";
        private static long lastAt;

        /// <summary>最近一次同样的查询（3 分钟内）直接复用结果。</summary>
        public static string? Cached(string query)
            => query == lastQuery && Environment.TickCount64 - lastAt < 180_000 && lastBlock.Length > 0
                ? lastBlock
                : null;

        public static void Remember(string query, string block)
        {
            lastQuery = query;
            lastBlock = block;
            lastAt = Environment.TickCount64;
        }

        /// <summary>测试用：清掉缓存。</summary>
        public static void ResetCache()
        {
            lastQuery = "";
            lastBlock = "";
            lastAt = 0;
        }

        /// <summary>从她的话里抠出「我要查什么」（`[[search: …]]` 由 DeepSeekClient 解析，这里只处理他明说的情况）。</summary>
        public static string? QueryFromUserText(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            string t = text!.Trim();

            // 「搜一下 / 查一下 / 帮我查 / 搜索 / 查查 / 上网看看 / 找一下」后面那截就是查询词。
            // ⚠️ 这里必须**优先匹配长短语**，而且允许查询词为空（"那你帮我搜一下"）——
            //    以前正则会退回裸「搜」，把「一下」当成查询词发出去（真机 2026-10-25 实锤）。
            var m = Regex.Match(t,
                @"(?:帮我|给我|你帮我|那你帮我|请你)?\s*"
                + @"(?:搜一下|搜搜|搜一搜|搜索|查一下|查查|查找|联网查|上网查|上网看看|找一下|找找)"
                + @"\s*[:：,，]?\s*(?<q>.*)$");

            if (m.Success)
            {
                string q0 = m.Groups["q"].Value.Trim().Trim('。', '！', '？', '!', '?', '"', '「', '」');

                // 没带查询词：交给 IsFollowUpSearch + 上下文补全，不要拿"一下"去搜
                if (q0.Length < 2)
                    return null;

                // 「找一下信息喂」这种泛词不是查询词，交给上下文补全
                string generic = q0.TrimEnd('喂', '啊', '呀', '吧', '嘛', '哦').Trim();

                if (generic is "信息" or "资料" or "一下" or "一下信息" or "信息一下")
                    return null;

                return q0.Length > 120 ? q0[..120] : q0;
            }

            // 裸「查/搜」只在有明确内容时用（「帮我查天气」）
            var bare = Regex.Match(t, @"(?:搜|查)\s*(?<q>.{2,})$");

            if (!bare.Success)
                return null;

            string q = bare.Groups["q"].Value.Trim().Trim('。', '！', '？', '!', '?', '"', '「', '」');
            return q.Length >= 2 ? (q.Length > 120 ? q[..120] : q) : null;
        }

        /// <summary>「那你帮我搜一下 / 再查查 / 找一下信息」这种**没带关键词的追问**。</summary>
        public static bool IsFollowUpSearch(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            if (QueryFromUserText(text) != null)
                return false;

            return Regex.IsMatch(text!,
                @"(?:帮我|给我|你帮我|那你|再|重新)?.{0,6}"
                + @"(?:搜一下|搜搜|搜一搜|查一下|查查|找一下|找找)"
                + @"(?:信息|资料|一下)?\s*[。！!？?啊呀吧喂]*$");
        }

        /// <summary>「哪个明星 / 谁 / 叫什么 / 具体是」这种短追问，需要接上一轮上下文。</summary>
        public static bool IsShortFollowUp(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            return Regex.IsMatch(text!.Trim(),
                @"^(哪个|哪一个|哪位|谁|叫什么|名字|具体|然后|后来|真的|是哪个)[^，。！？,.!?]{0,20}$");
        }

        private static readonly string[] news_marks =
        {
            "今天发生", "今天", "今日", "最近", "刚刚", "新闻", "大事", "热点", "热搜", "头条",
            "要闻", "明星", "男星", "女星", "去世", "讣闻", "暴雨", "降温", "事故", "发布会",
        };

        public static bool LooksLikeNews(string? text)
            => !string.IsNullOrWhiteSpace(text) && FirstHit(text!, news_marks) != null;

        /// <summary>
        /// 新闻/时事查询：**必须带日期和「新闻/热点」**。
        /// 真机 2026-10-25：只发「今天发生了 大事」，DeepSeek 返回的是语文教材 / 泛泛网页，
        /// 她只能说出「有地方暴雨」却拿不到名字。
        /// </summary>
        public static string BuildNewsQuery(string seed)
        {
            string date = DateTime.Now.ToString("yyyy年M月d日");
            const string sites = "site:news.sina.com.cn OR site:thepaper.cn OR site:cctv.com OR site:cn.yna.co.kr";

            string topic = Regex.Replace(seed ?? "",
                @"(今天|今日|最近|刚刚|发生了什么|发生了|发生|什么|大事|新闻|热点|热搜|头条|要闻|"
                + @"哪一个|哪个|哪位|谁|叫什么|名字|具体|然后|后来|真的|的|了|吗|呢|吧|啊|？|。|！)",
                " ");

            topic = Regex.Replace(topic, @"\s+", " ").Trim();
            topic = Regex.Replace(topic, @"[，,、；;：:（）()【】\[\]…\-—""“”]", " ");
            topic = Regex.Replace(topic, @"(那边|一位|就|还|也)", " ");
            topic = Regex.Replace(topic, @"\s+", " ").Trim();

            if (topic.Length < 2)
                return $"{date} 今日重大新闻 热点 {sites}";

            return $"{date} {topic} 新闻 {sites}";
        }

        /// <summary>
        /// 把「帮我搜一下 / 哪个明星」这种追问，接到上一轮的用户话和她的回答上。
        /// 没有上下文就返回 null（宁可让她说不知道，也别拿"一下"去搜）。
        /// </summary>
        public static string? BuildFollowUpQuery(string current, string? lastUser, string? lastAssistant)
        {
            string seed = "";

            if (IsShortFollowUp(current) && !string.IsNullOrWhiteSpace(lastAssistant))
                seed = lastAssistant!;
            else
            {
                if (!string.IsNullOrWhiteSpace(lastUser) && lastUser != current)
                    seed = lastUser!.Trim();

                if (!string.IsNullOrWhiteSpace(lastAssistant))
                    seed = (seed + " " + lastAssistant!).Trim();
            }

            if (!string.IsNullOrWhiteSpace(current) && !IsFollowUpSearch(current))
                seed = (seed + " " + current.Trim()).Trim();

            // 去掉她上一轮回答里的口语/自指，留下话题词
            seed = Regex.Replace(seed,
                @"(我这边|没有名字|没查到|记不清|真没|不沾边|语文教材|搜出来|结果|要不|你说说|"
                + @"在哪儿看到|你是在|只看到|那一条|再具体|是谁|哪个|讣闻的说法|说法|之类)",
                " ");

            seed = Regex.Replace(seed, @"\s+", " ").Trim();

            if (seed.Length < 2)
                return null;

            if (LooksLikeNews(seed) || LooksLikeNews(current))
                return BuildNewsQuery(seed);

            return seed.Length > 120 ? seed[..120] : seed;
        }

        /// <summary>AutoQuery 拿到基础查询词后，再结合上一轮追问补全。</summary>
        public static string ContextualizeQuery(string current, string baseQuery, string? lastUser, string? lastAssistant)
        {
            if (IsShortFollowUp(current))
            {
                string? follow = BuildFollowUpQuery(current, lastUser, lastAssistant);

                if (!string.IsNullOrWhiteSpace(follow))
                    return follow!;
            }

            return baseQuery;
        }

        /// <summary>把结果拼成给模型的一段（带硬规矩）。</summary>
        public static string Format(string query, IReadOnlyList<Hit> hits, string provider, string? error = null,
                                    string? aiAnswer = null)
        {
            var sb = new StringBuilder();
            string label = string.Equals(provider, "deepseek", StringComparison.OrdinalIgnoreCase) ? "DeepSeek" : provider;
            sb.Append($"【联网检索结果：{query}】（来源：{label}）\n");

            bool hasAnswer = !string.IsNullOrWhiteSpace(aiAnswer);

            if (hasAnswer)
            {
                sb.Append("★ **搜索引擎已经归纳好的答案**（可以直接用，但**不许**加它没有的细节）：\n");
                sb.Append(aiAnswer!.Trim()).Append('\n');

                if (hits.Count > 0)
                    sb.Append("（下面这些是它的来源，供你对一下出处）\n");
            }

            if (hits.Count == 0 && !hasAnswer)
            {
                sb.Append(error != null ? $"（这次没查成：{error}）\n" : "（什么都没查到）\n");
                sb.Append("⚠️ 所以这件事你**不知道**：如实说「我查不到 / 网上没有」，**绝对不许**凭印象编一个答案。");
                return sb.ToString();
            }

            int i = 1;

            foreach (var h in hits)
            {
                sb.Append($"{i++}. {h.Title}\n");

                if (h.Snippet.Length > 0)
                    sb.Append($"   {h.Snippet}\n");

                if (h.Url.Length > 0)
                    sb.Append($"   {h.Url}\n");
            }

            sb.Append("⚠️ **只能用上面这些**：许引用、归纳、比较；**不许**补上面没有的细节、")
              .Append("不许编时间/数字/人名，也不许说「我查到很多资料」这种没内容的话；")
              .Append("上面没提到的部分就如实说没查到。回答用你自己的语气，**别把这段原样念出来**。");

            if (string.Equals(provider, "deepseek", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append("\n⚠️ 如果上面是**玩家问答/论坛/贴吧/Reddit 的讨论**：可以说「网上有人提到…」")
                  .Append("或「看到有人说…」，但**不许**把它当成官方数据，也不许假装是你认识的人/你自己的经历；")
                  .Append("几个人的说法互相矛盾时，就说「说法不一样」，别替他们统一。");
            }

            return sb.ToString();
        }

        /// <summary>按配置搜一次（失败时**自动退回免 Key 的 Bing**）。失败返回空表 + error 文案（不抛）。</summary>
        /// <param name="oriQuestion">触发搜索的原始问题；DeepSeek Search 用它理解意图（可空）。</param>
        public static async Task<Found> SearchAsync(SwaetConfig config, string query, CancellationToken token,
                                                    string? oriQuestion = null)
        {
            var first = await SearchOnceAsync(config, config.WebSearchProvider ?? "deepseek", query, token, oriQuestion)
                .ConfigureAwait(false);

            // ★ 带 Key 的"AI 搜索"后端可能没配 Key / 欠费 / 被墙 —— 那样也得让她有东西可用，
            //   所以自动退回免 Key 的 Bing（并如实记日志，别假装它成功了）。
            if (first.Hits.Count == 0 && first.Answer.Length == 0 && first.Error != null
                && !string.Equals(first.Provider, "bing", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(first.Provider, "duckduckgo", StringComparison.OrdinalIgnoreCase))
            {
                SwaetLog.Log($"[搜索] {first.Provider} 没成（{first.Error}）→ 自动退回 Bing（免 Key）");

                var fallback = await SearchOnceAsync(config, "bing", query, token, oriQuestion).ConfigureAwait(false);
                return fallback with { Error = fallback.Error ?? $"（{first.Provider}：{first.Error}）" };
            }

            return first;
        }

        private static async Task<Found> SearchOnceAsync(SwaetConfig config, string providerName, string query,
                                                         CancellationToken token, string? oriQuestion = null)
        {
            var hits = new List<Hit>();
            string answer = "";
            providerName = (providerName ?? "deepseek").Trim().ToLowerInvariant();

            query = (query ?? "").Trim();

            if (query.Length > 128)
                query = query[..128];

            if (oriQuestion != null && oriQuestion.Length > 128)
                oriQuestion = oriQuestion[..128];

            if (!config.WebSearchEnabled)
                return new Found(hits, answer, providerName, "联网搜索没打开");

            try
            {
                string url = providerName switch
                {
                    "custom" => BuildCustomUrl(config, query),
                    "deepseek" => DeepSeekSearchUrl(config),
                    "tavily" => "https://api.tavily.com/search",
                    "bocha" => "https://api.bochaai.com/v1/web-search",
                    "serper" => "https://google.serper.dev/search",
                    "exa" => "https://api.exa.ai/search",
                    "duckduckgo" => "https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(query),
                    // ⚠️ 默认走 Bing：**实测这台机器上 DuckDuckGo 三个域名全部超时**（国内网络），
                    //    Bing 的 HTML 结果页 200 / 约 1 秒 / 一次 10 条 ✓（2026-10-04 实测）。
                    _ => "https://www.bing.com/search?setlang=zh-CN&q=" + Uri.EscapeDataString(query),
                };

                bool isApi = providerName is "deepseek" or "tavily" or "bocha" or "serper" or "exa" or "custom";
                var request = new HttpRequestMessage(isApi ? HttpMethod.Post : HttpMethod.Get, url);

                request.Headers.TryAddWithoutValidation("User-Agent",
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");

                string key = config.WebSearchApiKey?.Trim() ?? "";

                // DeepSeek 官方搜索默认复用主 API Key（设置里不用再填一遍）
                if (providerName == "deepseek" && key.Length == 0)
                    key = config.ApiKey?.Trim() ?? "";

                int resultCount = Math.Clamp(config.WebSearchMaxResults + (LooksLikeNews(query) ? 2 : 0), 1, 8);

                if (isApi)
                {
                    string body = providerName switch
                    {
                        "deepseek" => JsonSerializer.Serialize(new Dictionary<string, object?>
                        {
                            ["query"] = query,
                            ["count"] = resultCount,
                            // 新闻/时事需要正文里的名字；摘要不够时用 content 补（解析时截断，不会爆 token）
                            ["need_content"] = true,
                            ["ori_question"] = string.IsNullOrWhiteSpace(oriQuestion) ? null : oriQuestion!.Trim(),
                        }),
                        "tavily" => JsonSerializer.Serialize(new Dictionary<string, object?>
                        {
                            ["api_key"] = key,
                            ["query"] = query,
                            ["search_depth"] = "basic",
                            ["include_answer"] = true,
                            ["max_results"] = Math.Clamp(config.WebSearchMaxResults, 1, 10),
                        }),
                        "bocha" => JsonSerializer.Serialize(new Dictionary<string, object?>
                        {
                            ["query"] = query,
                            ["summary"] = true,
                            ["count"] = Math.Clamp(config.WebSearchMaxResults, 1, 10),
                            ["freshness"] = "noLimit",
                        }),
                        "serper" => JsonSerializer.Serialize(new Dictionary<string, object?>
                        {
                            ["q"] = query,
                            ["num"] = Math.Clamp(config.WebSearchMaxResults, 1, 10),
                        }),
                        "exa" => JsonSerializer.Serialize(new Dictionary<string, object?>
                        {
                            ["query"] = query,
                            ["numResults"] = Math.Clamp(config.WebSearchMaxResults, 1, 10),
                            ["contents"] = new Dictionary<string, object?>
                            {
                                ["text"] = new Dictionary<string, object?> { ["maxCharacters"] = 400 },
                            },
                        }),
                        _ => query,
                    };

                    request.Content = new StringContent(body, Encoding.UTF8, "application/json");

                    switch (providerName)
                    {
                        case "deepseek":
                            if (key.Length > 0)
                                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
                            break;

                        case "bocha":
                            if (key.Length > 0)
                                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
                            break;

                        case "serper":
                            if (key.Length > 0)
                                request.Headers.TryAddWithoutValidation("X-API-KEY", key);
                            break;

                        case "exa":
                            if (key.Length > 0)
                                request.Headers.TryAddWithoutValidation("x-api-key", key);
                            break;

                        case "custom":
                            if (key.Length > 0)
                                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
                            break;
                    }
                }

                using var response = await http.SendAsync(request, token).ConfigureAwait(false);
                string text = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    string hint = (int)response.StatusCode switch
                    {
                        401 or 403 => "Key 不对或没配",
                        402 => "这个后端要付费/额度用完了",
                        429 => "调用太频繁 / 额度用完了",
                        _ => "接口报错",
                    };

                    SwaetLog.Warn($"[搜索] {providerName} 返回 {(int)response.StatusCode}（{hint}）：{url}");
                    return new Found(hits, answer, providerName, $"{(int)response.StatusCode}（{hint}）");
                }

                switch (providerName)
                {
                    case "deepseek":
                    {
                        var (h, a) = ParseDeepSeek(text);
                        hits = h;
                        answer = a;
                        break;
                    }

                    case "tavily":
                    {
                        var (h, a) = ParseTavily(text);
                        hits = h;
                        answer = a;
                        break;
                    }

                    case "bocha":
                    {
                        var (h, a) = ParseBocha(text);
                        hits = h;
                        answer = a;
                        break;
                    }

                    case "serper":
                    {
                        var (h, a) = ParseSerper(text);
                        hits = h;
                        answer = a;
                        break;
                    }

                    case "exa":
                    {
                        var (h, a) = ParseExa(text);
                        hits = h;
                        answer = a;
                        break;
                    }

                    case "duckduckgo":
                        hits = ParseDuckDuckGo(text);
                        break;

                    case "custom":
                        hits = ParseCustomJson(text);
                        break;

                    default:
                        hits = ParseBing(text);
                        break;
                }

                if (hits.Count > config.WebSearchMaxResults)
                    hits.RemoveRange(config.WebSearchMaxResults, hits.Count - config.WebSearchMaxResults);

                SwaetLog.Log($"[搜索] {providerName} 查到 {hits.Count} 条"
                             + (answer.Length > 0 ? "（带 AI 归纳答案）" : "")
                             + $"（{query}）");

                string? err = hits.Count == 0 && answer.Length == 0
                    ? (providerName == "deepseek" && string.IsNullOrWhiteSpace(config.ApiKey)
                        ? "DeepSeek 搜索要用主 API Key（设置 → AI 接口 里填）"
                        : config.WebSearchApiKey?.Trim().Length == 0 && providerName is "tavily" or "bocha" or "serper" or "exa"
                            ? "这个后端需要 API Key（设置 → 联网搜索 里填）"
                            : "没解析出结果（对方可能改版了）")
                    : null;

                return new Found(hits, answer, providerName, err);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, $"[搜索] {providerName} 查询失败（已忽略，让她如实说查不到）");
                return new Found(hits, answer, providerName, e.Message.Length > 60 ? e.Message[..60] : e.Message);
            }
        }

        // ==================== 各家「AI 搜索」的解析 ====================
        // ⚠️ 诚实说明：Tavily / 博查 / Serper / Exa 这四家**没有 Key 就没法在真机上跑通**
        //    （我只能确认这台机器连得上：Tavily 401、博查 400、Exa 402、Serper 403，
        //      Perplexity 与 Brave 直接超时）。所以解析按**官方文档的字段**写、
        //      **每种形状都容错**（多个字段名都试），并用样例 JSON 做了单测。

        /// <summary>Tavily：<c>{"answer":"…","results":[{"title","url","content"}]}</c></summary>
        public static (List<Hit>, string) ParseTavily(string json)
        {
            var hits = new List<Hit>();
            string answer = "";

            try
            {
                using var doc = JsonDocument.Parse(json);
                answer = Str(doc.RootElement, "answer") ?? "";

                if (doc.RootElement.TryGetProperty("results", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in arr.EnumerateArray())
                    {
                        hits.Add(new Hit(
                            Str(item, "title") ?? "",
                            Str(item, "content") ?? Str(item, "snippet") ?? "",
                            Str(item, "url") ?? ""));

                        if (hits.Count >= 8)
                            break;
                    }
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[搜索] Tavily 返回解析失败");
            }

            return (hits, answer);
        }

        /// <summary>
        /// 博查（中文、自带 summary）：
        /// <c>{"data":{"summary":"…","webPages":{"value":[{"name","url","snippet"}]}}}</c>
        /// </summary>
        public static (List<Hit>, string) ParseBocha(string json)
        {
            var hits = new List<Hit>();
            string answer = "";

            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.TryGetProperty("data", out var data))
                    root = data;

                answer = Str(root, "summary") ?? Str(root, "answer") ?? "";

                if (root.TryGetProperty("webPages", out var pages) && pages.TryGetProperty("value", out var arr)
                    && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in arr.EnumerateArray())
                    {
                        hits.Add(new Hit(
                            Str(item, "name") ?? Str(item, "title") ?? "",
                            Str(item, "snippet") ?? Str(item, "summary") ?? "",
                            Str(item, "url") ?? ""));

                        if (hits.Count >= 8)
                            break;
                    }
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[搜索] 博查返回解析失败");
            }

            return (hits, answer);
        }

        /// <summary>Serper（Google 结果）：<c>{"organic":[{...}],"answerBox":{"answer"|"snippet"}}</c></summary>
        public static (List<Hit>, string) ParseSerper(string json)
        {
            var hits = new List<Hit>();
            string answer = "";

            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.TryGetProperty("answerBox", out var box))
                    answer = Str(box, "answer") ?? Str(box, "snippet") ?? Str(box, "title") ?? "";

                if (answer.Length == 0 && root.TryGetProperty("knowledgeGraph", out var kg))
                    answer = Str(kg, "description") ?? "";

                if (root.TryGetProperty("organic", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in arr.EnumerateArray())
                    {
                        hits.Add(new Hit(
                            Str(item, "title") ?? "",
                            Str(item, "snippet") ?? "",
                            Str(item, "link") ?? Str(item, "url") ?? ""));

                        if (hits.Count >= 8)
                            break;
                    }
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[搜索] Serper 返回解析失败");
            }

            return (hits, answer);
        }

        /// <summary>Exa：<c>{"results":[{"title","url","text"}]}</c>（可选 summary）</summary>
        public static (List<Hit>, string) ParseExa(string json)
        {
            var hits = new List<Hit>();
            string answer = "";

            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.TryGetProperty("results", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in arr.EnumerateArray())
                    {
                        string text = Str(item, "text") ?? Str(item, "summary") ?? "";

                        if (answer.Length == 0 && Str(item, "summary") is { Length: > 0 } s)
                            answer = s;

                        hits.Add(new Hit(
                            Str(item, "title") ?? "",
                            text.Length > 300 ? text[..300] : text,
                            Str(item, "url") ?? ""));

                        if (hits.Count >= 8)
                            break;
                    }
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[搜索] Exa 返回解析失败");
            }

            return (hits, answer);
        }

        /// <summary>DeepSeek 官方 Search API（2026-10-17 上线；V4.1 Flash 的搜索能力）。</summary>
        private static string DeepSeekSearchUrl(SwaetConfig config)
        {
            string endpoint = config.WebSearchEndpoint?.Trim() ?? "";

            // 只有明确的完整 URL 才当覆盖；custom 的 {q} 模板不适用于 JSON API
            if (endpoint.Length > 0 && !endpoint.Contains("{q}", StringComparison.Ordinal))
                return endpoint;

            return "https://api.deepseek.com/v1/tools/search";
        }

        /// <summary>
        /// 解析 DeepSeek Search 的响应：
        /// <c>{"results":[{"title","url","snippet","summary","content","site_name","date","authority"}]}</c>。
        /// 优先用 <c>summary</c>（600~800 字，官方说适合给模型阅读）；没有就退 <c>snippet</c>/<c>content</c>。
        /// </summary>
        public static (List<Hit>, string) ParseDeepSeek(string json)
        {
            var hits = new List<Hit>();

            try
            {
                using var doc = JsonDocument.Parse(json);

                if (!doc.RootElement.TryGetProperty("results", out var arr) || arr.ValueKind != JsonValueKind.Array)
                    return (hits, "");

                foreach (var item in arr.EnumerateArray())
                {
                    string title = Str(item, "title") ?? "";
                    string url = Str(item, "url") ?? "";
                    string summary = Str(item, "summary") ?? Str(item, "snippet") ?? "";
                    string content = Str(item, "content") ?? "";

                    string snippet = summary;

                    // 新闻里的「名字」经常只在正文里；summary 不够时补一段 content
                    if (content.Length > 0)
                    {
                        string extra = content.Length > 900 ? content[..900] + "…" : content;
                        snippet = snippet.Length > 0 ? snippet + " … " + extra : extra;
                    }

                    if (snippet.Length > 1800)
                        snippet = snippet[..1800] + "…";

                    if (IsJunkResult(title, url))
                        continue;

                    if (title.Length > 0 || url.Length > 0)
                        hits.Add(new Hit(title, snippet, url));

                    if (hits.Count >= 10)
                        break;
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[搜索] DeepSeek Search 返回解析失败");
            }

            return (hits, "");
        }

        /// <summary>明显是日历/黄历/教材/词典的噪声结果：宁可少几条，也不让模型拿它编新闻。</summary>
        private static bool IsJunkResult(string title, string url)
        {
            string t = (title + " " + url).ToLowerInvariant();

            return t.Contains("万年历", StringComparison.Ordinal)
                   || t.Contains("黄历", StringComparison.Ordinal)
                   || t.Contains("干支", StringComparison.Ordinal)
                   || t.Contains("农历", StringComparison.Ordinal)
                   || t.Contains("语文教材", StringComparison.Ordinal)
                   || t.Contains("教材", StringComparison.Ordinal)
                   || t.Contains("词典", StringComparison.Ordinal)
                   || t.Contains("字典", StringComparison.Ordinal)
                   || t.Contains("八字", StringComparison.Ordinal)
                   || t.Contains("星座", StringComparison.Ordinal)
                   || t.Contains("calendar", StringComparison.Ordinal)
                   || t.Contains("almanac", StringComparison.Ordinal);
        }

        private static string BuildCustomUrl(SwaetConfig config, string query)
        {
            string template = string.IsNullOrWhiteSpace(config.WebSearchEndpoint)
                ? "https://searx.be/search?format=json&q={q}"
                : config.WebSearchEndpoint.Trim();

            string q = Uri.EscapeDataString(query);

            return template.Contains("{q}", StringComparison.Ordinal)
                ? template.Replace("{q}", q)
                : template + q;
        }

        /// <summary>
        /// 解析 **Bing** 的 HTML 结果页（默认后端，免 Key）。
        ///
        /// 结构：每条结果是 <c>&lt;li class="b_algo"&gt;</c>，里面
        /// <c>&lt;h2&gt;&lt;a href="URL"&gt;标题&lt;/a&gt;&lt;/h2&gt;</c> + <c>&lt;p&gt;摘要&lt;/p&gt;</c>。
        /// ⚠️ 不靠正则配 <c>&lt;/li&gt;</c>（Bing 里会嵌套），而是**按块切开**再各取第一个 h2 / p —— 容错。
        /// </summary>
        public static List<Hit> ParseBing(string html)
        {
            var hits = new List<Hit>();

            if (string.IsNullOrWhiteSpace(html))
                return hits;

            var chunks = html.Split(new[] { "<li class=\"b_algo\"" }, StringSplitOptions.RemoveEmptyEntries);

            foreach (string chunk in chunks)
            {
                var a = Regex.Match(chunk, @"<h2[^>]*>\s*<a[^>]*href=""(?<url>[^""]+)""[^>]*>(?<title>.*?)</a>",
                                    RegexOptions.Singleline | RegexOptions.IgnoreCase);

                if (!a.Success)
                    continue;

                string title = Clean(a.Groups["title"].Value);
                string url = System.Net.WebUtility.HtmlDecode(a.Groups["url"].Value);

                if (title.Length == 0)
                    continue;

                var p = Regex.Match(chunk, @"<p[^>]*>(?<snip>.*?)</p>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                string snip = p.Success ? Clean(p.Groups["snip"].Value) : "";

                hits.Add(new Hit(title, snip, url));

                if (hits.Count >= 8)
                    break;
            }

            return hits;
        }

        /// <summary>
        /// 解析 DuckDuckGo 的 HTML 结果页（备用后端）。
        /// 只需要标题/摘要/链接三样，所以用**容错正则**而不是完整 DOM 解析：
        /// 结构和类名变了最多是"查不到"，不会崩。
        /// </summary>
        public static List<Hit> ParseDuckDuckGo(string html)
        {
            var hits = new List<Hit>();

            if (string.IsNullOrWhiteSpace(html))
                return hits;

            // result__a = 标题链接，result__snippet = 摘要
            var matches = Regex.Matches(html,
                @"<a[^>]+class=""[^""]*result__a[^""]*""[^>]*href=""(?<url>[^""]+)""[^>]*>(?<title>.*?)</a>(?<rest>.*?)(?:<a[^>]+class=""[^""]*result__snippet[^""]*""[^>]*>|<div[^>]+class=""[^""]*result__snippet[^""]*""[^>]*>)(?<snip>.*?)</(?:a|div)>",
                RegexOptions.Singleline | RegexOptions.IgnoreCase);

            foreach (Match m in matches)
            {
                string title = Clean(m.Groups["title"].Value);
                string snip = Clean(m.Groups["snip"].Value);
                string url = DecodeDdgUrl(m.Groups["url"].Value);

                if (title.Length == 0)
                    continue;

                hits.Add(new Hit(title, snip, url));

                if (hits.Count >= 8)
                    break;
            }

            return hits;
        }

        private static string Clean(string html)
        {
            string t = Regex.Replace(html, @"<[^>]+>", " ");
            t = System.Net.WebUtility.HtmlDecode(t);

            // Bing 的摘要里会夹方向控制符（‭ ‬）和 &ensp; 之类 → 统一清掉
            t = t.Replace("\u202a", "").Replace("\u202b", "").Replace("\u202c", "")
                 .Replace("\u200e", "").Replace("\u200f", "").Replace("\u200b", "");
            t = Regex.Replace(t, @"\s+", " ").Trim();
            return t;
        }

        /// <summary>DuckDuckGo 的链接是跳转形式（//duckduckgo.com/l/?uddg=...），还原成真链接。</summary>
        private static string DecodeDdgUrl(string url)
        {
            try
            {
                var m = Regex.Match(url, @"uddg=([^&]+)");

                if (m.Success)
                    return Uri.UnescapeDataString(m.Groups[1].Value);

                if (url.StartsWith("//", StringComparison.Ordinal))
                    return "https:" + url;

                return url;
            }
            catch
            {
                return url;
            }
        }

        /// <summary>
        /// 解析自定义 JSON（SearXNG 那套：<c>{"results":[{"title","content","url"}]}</c>；
        /// 也兼容 <c>{"items":[{...}]}</c> 这类）。
        /// </summary>
        public static List<Hit> ParseCustomJson(string json)
        {
            var hits = new List<Hit>();

            try
            {
                using var doc = JsonDocument.Parse(json);

                if (!doc.RootElement.TryGetProperty("results", out var arr)
                    && !doc.RootElement.TryGetProperty("items", out arr)
                    && !doc.RootElement.TryGetProperty("data", out arr))
                    return hits;

                foreach (var item in arr.EnumerateArray())
                {
                    string title = Str(item, "title") ?? Str(item, "name") ?? "";
                    string snip = Str(item, "content") ?? Str(item, "snippet") ?? Str(item, "description") ?? "";
                    string url = Str(item, "url") ?? Str(item, "link") ?? "";

                    if (title.Length == 0 && snip.Length == 0)
                        continue;

                    hits.Add(new Hit(title, snip, url));

                    if (hits.Count >= 8)
                        break;
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[搜索] 自定义接口的 JSON 解析失败");
            }

            return hits;
        }

        private static string? Str(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        /// <summary>
        /// 她说"我查过 / 网上说"的时候，这次**到底查没查**。
        /// 没查却说查了 → 闸门让她重说（和数字/机制那几道闸门同一族）。
        /// </summary>
        public static bool ClaimsSearch(string? reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return false;

            foreach (string w in new[] { "我查了一下", "我查了", "我搜了", "我搜了一下", "网上说", "查到的", "搜索结果", "我上网查" })
            {
                if (reply!.Contains(w, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        public static string BuildClaimWarning() =>
            "\n\n（⚠️ 你说了「我查了一下 / 网上说」这类话，可**这一次你并没有真的联网查**（没有检索结果给你）。"
            + "**重说**：要么如实说「我这边没法上网查」，要么就只讲你知道的；不许假装查过、不许编网上内容。）";
    }
}
