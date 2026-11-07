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
    /// <summary>AI 回复的解析结果。</summary>
    public class SwaetReply
    {
        public string Text = "";
        public int FavorDelta;
        public string? Emotion;

        /// <summary>她要求长期记住的事（[[remember:...]]）。</summary>
        public string? Remember;

        /// <summary>
        /// 她**要求联网查一下**（`[[search: 查询词]]`）—— 用户 2026-10-04：
        /// 「把真正的联网搜索接上」。插件看到这个标记就去搜，再把结果喂回来让她重说。
        /// </summary>
        public string? Search;

        /// <summary>
        /// 她**想亲眼看一眼屏幕**（`[[look]]`）—— 用户 2026-10-24 实时感官。
        /// 插件看到这个标记就截一张现在的画面，再让她重说一遍。
        /// </summary>
        public bool WantLook;
    }

    /// <summary>调用 OpenAI 兼容的对话接口（默认 DeepSeek）。</summary>
    public class DeepSeekClient
    {
        private static readonly HttpClient http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(60)
        };

        // ⚠️ 方括号要**容错**：实测模型经常只打一层（`[emotion:laugh]` 而不是 `[[emotion:laugh]]`），
        //    老的正则只认两层 —— 结果标记既没被解析（表情永远不切），
        //    又原样留在正文里显示出来（「…别太早激动呀。[emotion:laugh]」）。
        //    所以这里统一写成「一个或两个左括号 + 一个或两个右括号」。
        private const string bracket_open = @"\[\[?";
        private const string bracket_close = @"\]\]?";

        private static readonly Regex favorPattern =
            new(bracket_open + @"\s*favor\s*:\s*([+-]?\d+)\s*" + bracket_close, RegexOptions.IgnoreCase);

        private static readonly Regex emotionPattern =
            new(bracket_open + @"\s*emotion\s*:\s*(\w+)\s*" + bracket_close, RegexOptions.IgnoreCase);

        private static readonly Regex anyMarker =
            new(bracket_open + @"\s*\w+\s*:[^\]]*?" + bracket_close, RegexOptions.IgnoreCase);

        /// <summary>她要求长期记住的事：[[remember:...]]</summary>
        private static readonly Regex rememberPattern =
            new(bracket_open + @"\s*remember\s*:\s*([^\]]+?)" + bracket_close, RegexOptions.IgnoreCase);

        /// <summary>她要求联网查：[[search:...]]（用户 2026-10-04 的联网搜索）</summary>
        private static readonly Regex searchPattern =
            new(bracket_open + @"\s*search\s*:\s*([^\]]+?)" + bracket_close, RegexOptions.IgnoreCase);

        /// <summary>她想看一眼屏幕：[[look]]（用户 2026-10-24 的实时感官；没有冒号，单独一条规则）</summary>
        private static readonly Regex lookPattern =
            new(bracket_open + @"\s*look\s*" + bracket_close, RegexOptions.IgnoreCase);

        private static readonly Regex bracketNote = new(@"[\[【][^\]】]*[\]】]");

        private readonly SwaetConfig config;

        /// <summary>「这接口不认 thinking 字段」只提醒一次，别刷屏。</summary>
        private bool thinkingUnsupportedWarned;

        public DeepSeekClient(SwaetConfig config)
        {
            this.config = config;
        }

        public bool IsConfigured => !string.IsNullOrWhiteSpace(config.ApiKey);

        /// <summary>只问一句（没有历史），留作兼容与测试用。</summary>
        public Task<SwaetReply?> AskAsync(string systemPrompt, string userPrompt, CancellationToken token)
            => AskAsync(systemPrompt, Array.Empty<ChatMessage>(), userPrompt, token);

        /// <summary>
        /// 问一句，返回解析后的回复；失败返回 null。
        ///
        /// <paramref name="history"/> 会**原样**作为 messages 数组的中间部分发出去
        /// （真正的多轮对话），不再拼成一段文字塞进 system prompt。
        ///
        /// <paramref name="temperature"/> 为 null 时用配置里的默认温度；
        /// 聊天和打图吐槽可以分别给不同的温度。
        /// </summary>
        public async Task<SwaetReply?> AskAsync(string systemPrompt, IReadOnlyList<ChatMessage> history, string userPrompt,
                                                CancellationToken token, double? temperature = null, string? imageDataUrl = null,
                                                string origin = "", int? maxTokens = null, bool? thinking = null)
        {
            if (!IsConfigured)
            {
                SwaetLog.Log("还没填 API Key，跳过这次评论");
                return null;
            }

            try
            {
                var messages = new List<object>
                {
                    new Dictionary<string, object?> { ["role"] = "system", ["content"] = systemPrompt },
                };

                foreach (var msg in history)
                {
                    if (string.IsNullOrWhiteSpace(msg.Content))
                        continue;

                    messages.Add(new Dictionary<string, object?>
                    {
                        ["role"] = msg.Role == "assistant" ? "assistant" : "user",
                        ["content"] = msg.Content,
                    });
                }

                if (string.IsNullOrEmpty(imageDataUrl))
                {
                    messages.Add(new Dictionary<string, object?> { ["role"] = "user", ["content"] = userPrompt });
                }
                else
                {
                    // 多模态：一段文字 + 一张图（OpenAI 兼容格式）
                    messages.Add(new Dictionary<string, object?>
                    {
                        ["role"] = "user",
                        ["content"] = new object[]
                        {
                            new Dictionary<string, object?> { ["type"] = "text", ["text"] = userPrompt },
                            new Dictionary<string, object?>
                            {
                                ["type"] = "image_url",
                                ["image_url"] = new Dictionary<string, object?> { ["url"] = imageDataUrl },
                            },
                        },
                    });
                }

                // 每轮可以按信息量覆盖输出额度 / 是否思考（闲聊短句不需要 500 token + 思维链）。
                int effectiveMaxTokens = Math.Max(1, maxTokens ?? config.EffectiveMaxTokens);
                bool effectiveThinking = thinking ?? config.ThinkingOn;
                string thinkingMode = effectiveThinking ? config.ThinkingApiMode : "disabled";

                var payload = new Dictionary<string, object?>
                {
                    ["model"] = config.EffectiveModel,
                    ["messages"] = messages,
                    ["temperature"] = temperature ?? config.Temperature,
                    // 档位越高，思维链越长 → 多留额度，免得正文被吃光（见 SwaetConfig.EffectiveMaxTokens）
                    ["max_tokens"] = effectiveMaxTokens,
                    ["stream"] = false
                };

                // 思考强度（用户 2026-10-23：「给我提供她的思考强度选项并在游戏中可以调整」）：
                // 档位 → thinking.type，只有三个合法值（disabled / adaptive / enabled）。
                // ⚠️ 实测：budget_tokens / effort / level / reasoning_effort 这些**全被静默忽略**，
                //    所以"强度"只体现在三档 + 上面那个 max_tokens 上。
                // ⚠️ 只有 DeepSeek 官方认这个字段；第三方 OpenAI 兼容端点发了可能 400 → 那边不发。
                if (config.ThinkingSupported)
                {
                    payload["thinking"] = new Dictionary<string, string> { ["type"] = thinkingMode };
                }
                else if (effectiveThinking && !thinkingUnsupportedWarned)
                {
                    thinkingUnsupportedWarned = true;
                    SwaetLog.Warn("[AI] 这个接口地址不是 DeepSeek 官方 → 不发 thinking 字段（思考强度不生效）");
                }

                // ★ 2026-10-24（用户：「把聊天和评价的思考强度统一一下」）：
                //   思考档位**本来就是一份配置**（聊天 / 打图评价 / 重说 / 压缩记忆 全读同一个
                //   <see cref="SwaetConfig.ThinkingLevel"/>），这里把**是哪条路**打进日志 ——
                //   以后一看日志就能核对"两边真的是一档"，不用再靠猜。
                SwaetLog.Log($"请求接口{(origin.Length > 0 ? "（" + origin + "）" : "")}：" +
                             $"{messages.Count} 条消息（system + {history.Count} 条历史 + 当前）" +
                             $" · model={config.EffectiveModel}" +
                             $" · 思考={(effectiveThinking ? config.ThinkingLevel : "关闭(本轮)")}"
                             + $"（{thinkingMode}，max_tokens={effectiveMaxTokens}）" +
                             (temperature == null ? "" : $" · 温度={temperature:F2}"));

                using var request = new HttpRequestMessage(HttpMethod.Post, config.ApiBaseUrl);
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + config.ApiKey.Trim());
                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

                using var response = await http.SendAsync(request, token).ConfigureAwait(false);
                string body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    SwaetLog.Warn($"接口返回 {(int)response.StatusCode}：{Trim(body, 300)}");

                    // ★ 用户 2026-10-24 实时感官：带图的请求失败多半是**这个模型不识图**
                    //   （deepseek-flash 支持，deepseek-v4-pro 不支持）——日志里直接点出来，
                    //   不然只会看到一句「接口返回 400」，完全猜不到是图的问题。
                    if (!string.IsNullOrEmpty(imageDataUrl))
                        SwaetLog.Warn($"[感官] 带图的请求失败了 —— 当前模型 {config.EffectiveModel} 可能不识图"
                                      + "（可以把「聊天时允许她看一眼屏幕」关掉，或换回 deepseek-flash）");

                    return null;
                }

                using var doc = JsonDocument.Parse(body);
                var choice = doc.RootElement.GetProperty("choices")[0];
                var message = choice.GetProperty("message");
                string? content = message.TryGetProperty("content", out var c) ? c.GetString() : null;
                string finishReason = choice.TryGetProperty("finish_reason", out var reason) ? reason.GetString() ?? "" : "";

                // ⚠️ 被 max_tokens 掐断的回复是**半句话**（实测出现过「98.11 还有 S，mi」这种），
                //    直接发出去很出戏。这里退回到最后一个完整句子；一句都没有就整条丢弃、走本地兜底。
                if (finishReason == "length" && !string.IsNullOrWhiteSpace(content))
                {
                    string cut = lastCompleteSentence(content!);

                    if (cut.Length < 8)
                    {
                        SwaetLog.Warn($"接口把回复截断了（max_tokens 用尽）且没有完整句子：{Trim(content!, 60)}");
                        return null;
                    }

                    SwaetLog.Log($"[回复截断] 接口截断，保留到最后一个完整句子：{content!.Length} → {cut.Length} 字");
                    content = cut;
                }

                if (string.IsNullOrWhiteSpace(content))
                {                    // ⚠️ 这个分支以前是静默 return null，害我们查了半天。
                    //    最常见的两种原因：
                    //      1) 思考模式下思维链把 max_tokens 吃光了 → finish_reason=length 且正文为空；
                    //      2) 服务端只回了 reasoning_content。
                    //    所以这里把 finish_reason 和有没有 reasoning_content 一起打出来。
                    string finish = choice.TryGetProperty("finish_reason", out var fr) ? fr.GetString() ?? "?" : "?";
                    bool hasReasoning = message.TryGetProperty("reasoning_content", out var rc)
                                        && !string.IsNullOrWhiteSpace(rc.GetString());

                    SwaetLog.Warn($"接口返回了空正文（finish_reason={finish}" +
                                  $"{(hasReasoning ? "，且有 reasoning_content —— 思维链把 max_tokens 吃光了" : "")}）" +
                                  $"：把「回复长度上限」调大，或把「思考强度」调成「关闭」");

                    return null;
                }

                return Parse(content!);
            }
            catch (TaskCanceledException)
            {
                SwaetLog.Warn("接口超时");
                return null;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "调用接口失败");
                return null;
            }
        }

        /// <summary>把回复里的 [[favor:N]] / [[emotion:x]] 标记剥掉并解析出来。</summary>
        public static SwaetReply Parse(string raw)
        {
            var reply = new SwaetReply();

            var fm = favorPattern.Match(raw);
            if (fm.Success && int.TryParse(fm.Groups[1].Value, out int delta))
                reply.FavorDelta = Math.Clamp(delta, -20, 20);

            var em = emotionPattern.Match(raw);
            if (em.Success)
            {
                string emotion = em.Groups[1].Value.ToLowerInvariant();

                // ⚠️ 以前这里漏了 shy —— 模型打 [[emotion:shy]] 会被丢掉、退回关键词兜底，
                //    而"嘴硬 + 脸红"正是她最该有的表情（用户 2026-10-03 截图那次就是 shy）。
                if (emotion is "sad" or "angry" or "laugh" or "shock" or "shy")
                    reply.Emotion = emotion;
            }

            var sm2 = searchPattern.Match(raw);
            if (sm2.Success)
            {
                string q = sm2.Groups[1].Value.Trim();
                if (q.Length >= 2)
                    reply.Search = q.Length > 120 ? q[..120] : q;
            }

            var rm = rememberPattern.Match(raw);
            if (rm.Success)
            {
                string note = rm.Groups[1].Value.Trim();
                if (note.Length > 1)
                    reply.Remember = note.Length > 80 ? note[..80] : note;
            }

            // ★ 她想看一眼屏幕（用户 2026-10-24）：单独成行、没有冒号，
            //   anyMarker 匹配不到，所以必须先单独认出来再剥掉（不然「[[look]]」会原样念出来）。
            if (lookPattern.IsMatch(raw))
                reply.WantLook = true;

            string text = anyMarker.Replace(raw, "");
            text = lookPattern.Replace(text, "");
            text = Regex.Replace(text, @"\n{3,}", "\n\n").Trim();

            // 去掉开头的括号动作？不，动作描写要保留；只把纯空行清掉
            reply.Text = trimRambling(text.Trim());
            return reply;
        }

        /// <summary>取到最后一个**完整句子**为止（含句末标点）；一个完整句子都没有就返回空串。</summary>
        private static string lastCompleteSentence(string text)
        {
            int last = -1;

            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] is '。' or '！' or '？' or '!' or '?' or '…')
                    last = i;
            }

            return last < 0 ? "" : text[..(last + 1)].Trim();
        }

        /// <summary>说好「不超过 80 字」，模型偶尔会啰嗦成两三句还自我修正 —— 这里兜一下。</summary>
        private const int max_reply_chars = 100;

        /// <summary>
        /// 太长了就在**句末**截断（保留尽量多但不超上限的整句）。
        ///
        /// 实测样本：「刚说歇会儿你又开图，…你手别抽筋配你的运气啊。别说了，快删前面我没说啥，
        /// 正经点，这堆需要一起按两个的你顶得住吗…」—— 这种就该在第一句收住。
        /// </summary>
        private static string trimRambling(string text)
        {
            if (text.Length <= max_reply_chars)
                return text;

            int firstSentence = -1;
            int lastFitting = -1;

            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] is not ('。' or '！' or '？' or '!' or '?' or '…'))
                    continue;

                // 句末连同后面的收尾符号一起算进来
                int end = i + 1;

                while (end < text.Length && text[end] is '」' or '』' or '”' or '…' or '！' or '？')
                    end++;

                if (end <= max_reply_chars)
                    lastFitting = end;

                // ⚠️ 要取**第一句完整的话**，不是「不超上限里最长的那段」——
                //    后者在「两句半」的情况下几乎等于没截（实测踩到）。
                if (firstSentence < 0 && end >= 30)
                    firstSentence = end;

                if (end > max_reply_chars && firstSentence > 0)
                    break;
            }

            string result = firstSentence > 0 ? text[..firstSentence]
                            : lastFitting > 0 ? text[..lastFitting]
                            : text[..max_reply_chars];

            SwaetLog.Log($"[回复截断] {text.Length} 字 → {result.Length} 字");
            return result.Trim();
        }

        /// <summary>把消息末尾的括号动作留着，其它多余符号清掉，用于气泡显示。</summary>
        public static string CleanForBubble(string text) => bracketNote.Replace(text ?? "", "").Trim();

        private static string Trim(string s, int max) => string.IsNullOrEmpty(s) || s.Length <= max ? s : s[..max] + "…";
    }
}
