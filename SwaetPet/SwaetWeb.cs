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
            Timeout = TimeSpan.FromSeconds(12)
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

            // 问游戏里的事（难度/键型/星数/这张图）→ 她手里有数据，不搜
            if (SwaetRemarkGate.AsksAboutGame(t))
                return (false, "", "");

            // 关于他自己/她自己的话（心情、日常）→ 不搜
            if (LooksPersonal(t))
                return (false, "", "");

            string? hit = FirstHit(t, external_marks);

            if (hit == null)
                return (false, "", "");

            string q = CleanQuery(t);

            if (q.Length < 2)
                return (false, "", "");

            q = Keywordize(q, t);

            if (q.Length < 2)
                return (false, "", "");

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
            "是谁", "谁是", "哪位", "什么牌子", "哪个国家", "哪一年", "哪年", "什么时候", "多少钱",
            "价格", "在哪", "哪里买", "怎么样才能", "几号", "几点", "多远", "多重", "多高",
            // 作品 / 资料
            "攻略", "怎么打", "怎么玩", "教程", "资料", "百科", "官网", "下载地址", "版本号",
            "更新了", "发布会", "bpm 是多少",
            // 赛事 / 榜单
            "比赛", "赛事", "世界第一", "排名", "冠军", "选手",
            // 通用"查一下"的口头表达
            "帮我看看", "帮我查", "搜一下", "查一下", "查查", "上网", "网上",
        };

        /// <summary>顺手把口语剥掉，尽量留下"查询词"。</summary>
        public static string CleanQuery(string text)
        {
            string q = text.Trim();

            // 开头那些客套 / 请求（可**叠加**：帮我 + 看看 + 一下 …，所以用重复组）
            q = Regex.Replace(q,
                @"^((喂|哎|那个|话说|我说|请问|麻烦|帮我|给我|你能不能|你能|你可以|看看|看一下|看下|瞧瞧|"
                + @"我想知道|我想问|想问问|问一下|说一下|说说看|说说|一下|查一查|查查|搜一搜|搜搜)[，,。！!？?\s]*)+",
                "");

            // 结尾的语气词
            q = Regex.Replace(q, @"[，,。！!？?～~\s]*(吗|呢|吧|啊|呀|哇|哦|嘛|来着|了|的)\s*$", "");
            q = q.Trim().Trim('，', ',', '。', '！', '!', '？', '?', '～', '~').Trim();

            return q;
        }

        private static bool LooksPersonal(string text)
        {
            foreach (string w in new[]
                     {
                         "心情", "难过", "开心", "好累", "困", "睡不着", "晚饭", "午饭", "早饭", "吃了什么",
                         "喜欢你", "想抱", "陪我", "摸摸", "你怎么样", "你在干嘛",
                     })
            {
                if (text.Contains(w, StringComparison.Ordinal))
                    return true;
            }

            // 只在说"我"自己、而且没提到外面的事 → 当私事
            return false;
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

            // 「搜一下 / 查一下 / 帮我查 / 搜索 / 查查 / 上网看看」后面那截就是查询词
            var m = Regex.Match(t,
                @"(?:帮我)?(?:搜一下|搜搜|搜一搜|搜索|查一下|查查|查找|联网查|上网查|上网看看|搜|查)\s*[:：,，]?\s*(.+)");

            if (!m.Success)
                return null;

            string q = m.Groups[1].Value.Trim().Trim('。', '！', '？', '!', '?', '"', '「', '」');

            // 太短的（"查"、"搜"）不算查询，免得把普通聊天当搜索
            return q.Length >= 2 ? (q.Length > 120 ? q[..120] : q) : null;
        }

        /// <summary>把结果拼成给模型的一段（带硬规矩）。</summary>
        public static string Format(string query, IReadOnlyList<Hit> hits, string provider, string? error = null,
                                    string? aiAnswer = null)
        {
            var sb = new StringBuilder();
            sb.Append($"【联网检索结果：{query}】（来源：{provider}）\n");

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

            return sb.ToString();
        }

        /// <summary>按配置搜一次（失败时**自动退回免 Key 的 Bing**）。失败返回空表 + error 文案（不抛）。</summary>
        public static async Task<Found> SearchAsync(SwaetConfig config, string query, CancellationToken token)
        {
            var first = await SearchOnceAsync(config, config.WebSearchProvider ?? "bing", query, token).ConfigureAwait(false);

            // ★ 带 Key 的"AI 搜索"后端可能没配 Key / 欠费 / 被墙 —— 那样也得让她有东西可用，
            //   所以自动退回免 Key 的 Bing（并如实记日志，别假装它成功了）。
            if (first.Hits.Count == 0 && first.Answer.Length == 0 && first.Error != null
                && !string.Equals(first.Provider, "bing", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(first.Provider, "duckduckgo", StringComparison.OrdinalIgnoreCase))
            {
                SwaetLog.Log($"[搜索] {first.Provider} 没成（{first.Error}）→ 自动退回 Bing（免 Key）");

                var fallback = await SearchOnceAsync(config, "bing", query, token).ConfigureAwait(false);
                return fallback with { Error = fallback.Error ?? $"（{first.Provider}：{first.Error}）" };
            }

            return first;
        }

        private static async Task<Found> SearchOnceAsync(SwaetConfig config, string providerName, string query, CancellationToken token)
        {
            var hits = new List<Hit>();
            string answer = "";
            providerName = (providerName ?? "bing").Trim().ToLowerInvariant();

            if (!config.WebSearchEnabled)
                return new Found(hits, answer, providerName, "联网搜索没打开");

            try
            {
                string url = providerName switch
                {
                    "custom" => BuildCustomUrl(config, query),
                    "tavily" => "https://api.tavily.com/search",
                    "bocha" => "https://api.bochaai.com/v1/web-search",
                    "serper" => "https://google.serper.dev/search",
                    "exa" => "https://api.exa.ai/search",
                    "duckduckgo" => "https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(query),
                    // ⚠️ 默认走 Bing：**实测这台机器上 DuckDuckGo 三个域名全部超时**（国内网络），
                    //    Bing 的 HTML 结果页 200 / 约 1 秒 / 一次 10 条 ✓（2026-10-04 实测）。
                    _ => "https://www.bing.com/search?setlang=zh-CN&q=" + Uri.EscapeDataString(query),
                };

                bool isApi = providerName is "tavily" or "bocha" or "serper" or "exa" or "custom";
                var request = new HttpRequestMessage(isApi ? HttpMethod.Post : HttpMethod.Get, url);

                request.Headers.TryAddWithoutValidation("User-Agent",
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");

                string key = config.WebSearchApiKey?.Trim() ?? "";

                if (isApi)
                {
                    string body = providerName switch
                    {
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
                    ? (config.WebSearchApiKey?.Trim().Length == 0 && providerName is "tavily" or "bocha" or "serper" or "exa"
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
