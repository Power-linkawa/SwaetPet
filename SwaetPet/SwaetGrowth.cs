using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SwaetPet
{
    /// <summary>成长档的一份快照（回滚用）。</summary>
    public sealed class GrowthSnapshot
    {
        public long AtMs { get; set; }
        public string SelfImage { get; set; } = "";
        public List<string> Likes { get; set; } = new();
        public List<string> Dislikes { get; set; } = new();
        public Dictionary<string, double> Traits { get; set; } = new();
        public int DiaryCount { get; set; }

        /// <summary>那一次的日程（回滚时一起退回：不然回滚了还要再等好几天才会重梳）</summary>
        public long LastReviewAtMs { get; set; }

        public int ReviewCount { get; set; }
    }

    /// <summary>她的成长档（跨会话）。</summary>
    public sealed class GrowthState
    {
        /// <summary>她自己写的「我最近想明白了什么」（第一人称，进 system）。</summary>
        public string SelfImage { get; set; } = "";

        public List<string> Likes { get; set; } = new();
        public List<string> Dislikes { get; set; } = new();

        /// <summary>性子 / 特质，0~1 的权重（嘴上说的不报数字）。</summary>
        public Dictionary<string, double> Traits { get; set; } = new();

        /// <summary>成长日记，每条 "yyyy-MM-dd｜正文"。</summary>
        public List<string> Diary { get; set; } = new();

        /// <summary>回滚快照（最新在最后）。</summary>
        public List<GrowthSnapshot> History { get; set; } = new();

        public long LastReviewAtMs { get; set; }
        public long InstalledAtMs { get; set; }
        public int ReviewCount { get; set; }

        /// <summary>改完想跟他说的一句话（下一次闲着时说出来）。</summary>
        public string PendingTell { get; set; } = "";

        /// <summary>设置页显示的一行状态。</summary>
        public string LastSummary { get; set; } = "";
    }

    /// <summary>
    /// **成长系统**（2026-11-22，用户：「可是我需要成长系统」）。
    ///
    /// 参考：
    ///   • 大肥鱼的 growth 插件：每隔几天回顾自己的经历（聊天 / 刷到的内容 / 心情 / 人际关系），
    ///     写成长日记、维护喜好档案、**可以自己改自己的人设**；每次改动留底可回滚，改完告诉主人；
    ///   • feiyu-brain：人设不是常量，是被经历改写的变量 —— 特质带权重，行为一致就加、冲突就减，
    ///     掉到很低就「蜕皮」成「我以前……」。
    ///
    /// 这里落地的形态（不依赖任何外部平台）：
    ///   • 素材 = 她的短期对话、按天日记、长期记忆、好感 / 心情 / 此刻状态；
    ///   • 每 N 天（且攒够对话）**她自己**做一次回顾，输出四类东西：
    ///     对自我的新认识 / 具体喜好 / 性子权重变化 / 一篇成长日记 + 一句想主动说的话；
    ///   • 写进 `growth.json`，同时把「她自己写的」拼进 system（<see cref="BuildPromptBlock"/>）；
    ///   • 改之前拍快照（最多 10 份），设置里可以一键回滚；
    ///   • 改完把 [[tell:]] 那句话在闲着时说出来（气泡 + 语音）。
    ///
    /// ⚠️ 所有改动都是**文本**，不改代码、不改底层人格卡；她写错 / 跑偏了可以回滚。
    /// </summary>
    public static class SwaetGrowth
    {
        public const int MaxDiary = 60;
        public const int MaxHistory = 10;
        public const int MaxLikes = 8;
        public const int MaxTraits = 8;
        public const int MaxSelfImage = 600;

        /// <summary>两次回顾之间至少要攒到这么多句「他说的真话」。</summary>
        public const int MinMaterialMessages = 12;

        private static GrowthState state = new();
        private static string directory = "";
        private static string filePath = "";
        private static long lastTickMs;
        private static bool running;
        private static DateTime lastReviewWall = DateTime.MinValue;

        /// <summary>成长档会被后台线程改、更新线程读/存盘 —— 一把锁防止「边加边读」抛异常。</summary>
        private static readonly object gate = new();

        public static GrowthState State => state;

        /// <summary>成长档可用了没有（<see cref="Initialize"/> 之后才是 true）。</summary>
        public static bool Ready { get; private set; }

        public static string FilePath => filePath;

        public static void Initialize(string? dir)
        {
            directory = dir ?? "";
            filePath = string.IsNullOrEmpty(directory) ? "" : Path.Combine(directory, "growth.json");
            state = new GrowthState();
            Ready = false;

            try
            {
                if (filePath.Length > 0 && File.Exists(filePath))
                {
                    var loaded = JsonSerializer.Deserialize<GrowthState>(File.ReadAllText(filePath, Encoding.UTF8));

                    if (loaded != null)
                    {
                        state = loaded;
                        state.Likes ??= new List<string>();
                        state.Dislikes ??= new List<string>();
                        state.Traits ??= new Dictionary<string, double>();
                        state.Diary ??= new List<string>();
                        state.History ??= new List<GrowthSnapshot>();
                        state.SelfImage ??= "";
                        state.PendingTell ??= "";
                    }
                }

                if (state.InstalledAtMs == 0)
                    state.InstalledAtMs = NowMs();

                Ready = filePath.Length > 0;
                SwaetLog.Log($"[成长] 成长档就绪（{(state.ReviewCount > 0 ? $"梳理过 {state.ReviewCount} 次，" : "")}日记 {state.Diary.Count} 篇）");
            }
            catch (Exception e)
            {
                Ready = false;
                SwaetLog.Warn(e, "读取成长档失败（这次先不长）");
            }
        }

        /// <summary>测试 / 换存档用。</summary>
        public static void Reset()
        {
            state = new GrowthState();
            Ready = false;
            filePath = "";
            directory = "";
            lastReviewWall = DateTime.MinValue;
        }

        /// <summary>测试用：直接换一份状态（不落盘）。</summary>
        public static void Adopt(GrowthState next, bool ready = true)
        {
            state = next;
            Ready = ready;
        }

        // ==================== 什么时候长 ====================

        /// <summary>离上次回顾够久、而且攒够对话了吗。</summary>
        public static bool Due(out string why, DateTime? now = null)
        {
            why = "";

            if (!Ready)
            {
                why = "成长档没就绪";
                return false;
            }

            var config = SwaetPlugin.Instance?.Config;

            if (config != null && !config.GrowthEnabled)
            {
                why = "设置里关掉了";
                return false;
            }

            DateTime t = now ?? DateTime.Now;
            int intervalDays = Math.Clamp(config?.GrowthIntervalDays ?? 3, 1, 30);

            if (state.LastReviewAtMs > 0)
            {
                double days = (t - DateTimeOffset.FromUnixTimeMilliseconds(state.LastReviewAtMs).LocalDateTime).TotalDays;

                if (days < intervalDays)
                {
                    why = $"还差 {intervalDays - days:F1} 天";
                    return false;
                }
            }

            int fresh = CountFreshMessages();

            if (fresh < MinMaterialMessages)
            {
                why = $"这阵子只聊了 {fresh} 句，攒够 {MinMaterialMessages} 句再梳理";
                return false;
            }

            why = $"距上次 {intervalDays} 天以上，新聊天 {fresh} 句";
            return true;
        }

        /// <summary>上次回顾之后，他新说了多少句（只数真聊天）。</summary>
        public static int CountFreshMessages()
        {
            var memory = SwaetPlugin.Instance?.Memory;

            if (memory == null)
                return 0;

            long since = state.LastReviewAtMs;

            return memory.History.Count(m => m.AtMs > since && m.IsUser && !m.IsScene && !string.IsNullOrWhiteSpace(m.Content));
        }

        /// <summary>
        /// 每帧会被 SwaetIdle 调（自己节流）。两件事：
        ///   ① 有「改完想跟他说的话」→ 闲着的时候说出来；
        ///   ② 到日子了 → 后台做一次回顾。
        /// </summary>
        public static void Tick()
        {
            if (!Ready)
                return;

            long now = Environment.TickCount64;

            if (now - lastTickMs < 15_000)
                return;

            lastTickMs = now;

            var plugin = SwaetPlugin.Instance;
            var config = plugin?.Config;

            if (plugin == null || config == null)
                return;

            // 打图时不打扰（他正专注）；读图 / 结算也不抢
            if (plugin.Watcher?.InGameplay == true)
                return;

            // ★ 2026-11-22：osu! 不在前台时也不梳理、不说话（大肥鱼那边同理：后台不烧 token）
            if (SwaetPresence.AutoPaused)
                return;

            // 他正在跟她说话 / 她正在回 → 别插进来梳理，也别抢气泡
            if (plugin.Brain?.Busy == true)
                return;

            // 刚聊完 20 秒内也先不开口（让这一轮话说完）
            long lastChat = SwaetMind.State.LastChatAtMs;

            if (lastChat > 0 && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - lastChat < 20_000)
                return;

            if (DeliverTell(plugin, config))
                return;

            if (running)
                return;

            if (!Due(out string why))
                return;

            SwaetLog.Log($"[成长] 该梳理了（{why}）");
            _ = ReviewNow(force: false);
        }

        // ==================== 回顾一次 ====================

        /// <summary>立刻回顾一次（设置里的按钮 / 到日子了）。</summary>
        public static async Task<bool> ReviewNow(bool force)
        {
            if (running)
                return false;

            var plugin = SwaetPlugin.Instance;
            var config = plugin?.Config;
            var memory = plugin?.Memory;

            if (plugin == null || config == null || memory == null)
                return false;

            if (!force && !Due(out string dueWhy))
            {
                SwaetLog.Log($"[成长] 先不梳理：{dueWhy}");
                return false;
            }

            if (string.IsNullOrWhiteSpace(config.ApiKey))
            {
                SwaetLog.Log("[成长] 没有 API Key，梳理不了");
                return false;
            }

            string material = BuildMaterial(memory, config);

            if (material.Length < 80 && !force)
            {
                SwaetLog.Log("[成长] 素材太少，这次不梳理");
                return false;
            }

            running = true;
            SwaetLog.Log($"[成长] 开始梳理（素材 {material.Length} 字）");

            try
            {
                string? raw = await AskAsync(config, material).ConfigureAwait(false);

                if (string.IsNullOrWhiteSpace(raw))
                {
                    SwaetLog.Log("[成长] 接口没给结果，这次先不长");
                    return false;
                }

                var review = Parse(raw);

                if (review.IsEmpty)
                {
                    SwaetLog.Log($"[成长] 结果里没有可用内容：{Shorten(raw!)}");
                    return false;
                }

                Apply(review, DateTime.Now);
                Save();

                SwaetLog.Log($"[成长] 梳理完成：{state.LastSummary}；日记 {state.Diary.Count} 篇");

                // 改完告诉她：先放在这里，Tick 在闲着的时候说出来
                if (state.PendingTell.Length > 0)
                    SwaetLog.Log($"[成长] 有话想跟他说：{state.PendingTell}");

                return true;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "成长梳理失败（这次的成长不改动）");
                return false;
            }
            finally
            {
                running = false;
            }
        }

        /// <summary>把「改完想说的话」说出来（气泡 + 语音）。</summary>
        private static bool DeliverTell(SwaetPlugin plugin, SwaetConfig config)
        {
            if (string.IsNullOrWhiteSpace(state.PendingTell))
                return false;

            var overlay = plugin.PetOverlay;

            if (overlay == null)
                return false;

            string line = state.PendingTell.Trim();

            if (line.Length == 0)
                return false;

            state.PendingTell = "";

            try
            {
                if (overlay.Say(line) && config.CommentVoice)
                    overlay.Tts?.Speak(line);

                SwaetLog.Log($"[成长] 她自己说：{line}");
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "成长那句话没说出来（已忽略）");
            }

            Save();
            return true;
        }

        // ==================== 接口 ====================

        private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(90) };

        /// <summary>
        /// 直接发一次「成长整理」请求。
        ///
        /// ⚠️ 为什么不走 <see cref="DeepSeekClient"/>：它会把 [[...]] 标记从正文里剥掉，
        ///    而成长内容**整段都是标记**（用 Text 会拿到空字符串）；这里也不需要它的
        ///    重说 / 截断逻辑，宁可拿整段原文自己解析。
        /// </summary>
        public static async Task<string?> AskAsync(SwaetConfig config, string material, CancellationToken token = default)
        {
            try
            {
                var messages = new object[]
                {
                    new Dictionary<string, object?> { ["role"] = "system", ["content"] = ReviewSystemPrompt },
                    new Dictionary<string, object?> { ["role"] = "user", ["content"] = material },
                };

                var payload = new Dictionary<string, object?>
                {
                    ["model"] = config.EffectiveModel,
                    ["messages"] = messages,
                    ["temperature"] = 0.45,
                    ["max_tokens"] = 1600,
                    ["stream"] = false,
                };

                // 这是「整理」不是聊天：不需要思维链（开着会把额度吃光，正文被截断）
                if (config.ThinkingSupported)
                    payload["thinking"] = new Dictionary<string, string> { ["type"] = "disabled" };

                using var request = new HttpRequestMessage(HttpMethod.Post, config.ApiBaseUrl);
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + (config.ApiKey ?? "").Trim());
                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

                using var response = await http.SendAsync(request, token).ConfigureAwait(false);
                string body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    SwaetLog.Warn($"[成长] 接口返回 {(int)response.StatusCode}：{Clip(body, 200)}");
                    return null;
                }

                using var doc = JsonDocument.Parse(body);

                if (!doc.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
                    return null;

                var message = choices[0].GetProperty("message");

                return message.TryGetProperty("content", out var content) ? content.GetString() : null;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[成长] 成长接口调用失败");
                return null;
            }
        }

        // ==================== 素材 ====================
        /// <summary>把她最近的日子整理成一段给「成长整理」看的材料。</summary>
        public static string BuildMaterial(SwaetMemory memory, SwaetConfig config)
        {
            var sb = new StringBuilder();
            sb.AppendLine("【她是谁】swaet，住在 osu!lazer 里的桌宠。下面是她的近况，用她的口吻整理。");
            sb.AppendLine();

            // 最近的真聊天（上次回顾之后；没有就取最后 40 条）
            var chats = memory.History
                              .Where(m => !m.IsScene && !string.IsNullOrWhiteSpace(m.Content))
                              .Where(m => state.LastReviewAtMs == 0 || m.AtMs > state.LastReviewAtMs)
                              .TakeLast(60)
                              .ToList();

            if (chats.Count == 0)
                chats = memory.History.Where(m => !m.IsScene && !string.IsNullOrWhiteSpace(m.Content)).TakeLast(30).ToList();

            if (chats.Count > 0)
            {
                sb.AppendLine("【他跟她最近说的话（旧 → 新）】");

                foreach (var m in chats)
                    sb.AppendLine($"{(m.IsUser ? "他" : "她")}：{Clip(m.Content, 120)}");

                sb.AppendLine();
            }

            // 打图时她看见 / 说过的（不是聊天，是「经历」）—— 用户要求回顾里要有打图
            var scenes = memory.History
                               .Where(m => m.IsScene && !string.IsNullOrWhiteSpace(m.Content))
                               .Where(m => state.LastReviewAtMs == 0 || m.AtMs > state.LastReviewAtMs)
                               .TakeLast(12)
                               .ToList();

            if (scenes.Count > 0)
            {
                sb.AppendLine("【最近陪他打图时发生的事】");

                foreach (var m in scenes)
                    sb.AppendLine("- " + Clip(m.Content, 100));

                sb.AppendLine();
            }

            // 按天日记（她自己记的）
            if (memory.DayLog.Count > 0)
            {
                sb.AppendLine("【按天的记录】");

                foreach (var kv in memory.DayLog.OrderByDescending(k => k.Key).Take(5))
                {
                    sb.AppendLine($"{kv.Key}：{Clip(string.Join("；", kv.Value.Take(6)), 200)}");
                }

                sb.AppendLine();
            }

            // 长期记忆
            if (memory.LongTerm.Count > 0)
            {
                sb.AppendLine("【她记得的旧事】");

                foreach (string line in memory.LongTerm.TakeLast(8))
                    sb.AppendLine("- " + Clip(line, 140));

                sb.AppendLine();
            }

            // 关系 / 心情 / 此刻
            int favor = config.Favor;
            sb.AppendLine($"【关系】好感 {favor}/1000（{Persona.TierName(favor)}）；心情：{SwaetMood.LogLine()}。");
            sb.AppendLine(SwaetMind.BuildWakeBlock(favor));
            sb.AppendLine();

            // 她现在的成长档
            if (state.SelfImage.Length > 0)
            {
                sb.AppendLine("【她之前写下的自我认识】");
                sb.AppendLine(state.SelfImage);
                sb.AppendLine();
            }

            if (state.Likes.Count > 0)
                sb.AppendLine("【她之前记下的喜欢】" + string.Join("；", state.Likes));

            if (state.Dislikes.Count > 0)
                sb.AppendLine("【她之前记下的讨厌】" + string.Join("；", state.Dislikes));

            if (state.Traits.Count > 0)
                sb.AppendLine("【她现在的性子】" + string.Join("；", state.Traits.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value:F2}")));

            if (state.Diary.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("【她最近写的日记】");

                foreach (string d in state.Diary.TakeLast(3))
                    sb.AppendLine("- " + Clip(d, 160));
            }

            return sb.ToString();
        }

        // ==================== 提示词 / 解析 ====================

        /// <summary>「成长整理」用的系统提示（不是她本人在说话，所以第一人称是第三人称视角）。</summary>
        public const string ReviewSystemPrompt =
            "你在帮 swaet 整理她最近的日子，不是在扮演她。你要输出**她本人会承认**的东西，用第一人称写。\n" +
            "只输出下面这些行，每行一个，没有就不写（不要解释、不要客套、不要总结报告）：\n" +
            "[[self: 一两句，第一人称，写她最近对自己 / 对他 / 对打图的新认识]]\n" +
            "[[like: 具体喜欢的东西，再补一句为什么（别用 + 号连）]]\n" +
            "[[dislike: 具体讨厌的东西，再补一句为什么（别用 + 号连）]]\n" +
            "[[trait: 性子名 +0.05]]   （-0.06 ~ +0.06；性子是「嘴硬 / 黏人 / 好胜 / 怕安静 / 记仇 / 心软」这类，最多两条）\n" +
            "[[diary: 一段第一人称日记，二十到八十字，只写真正值得记的事]]\n" +
            "[[tell: 一句她想主动跟他说的话，短、具体、不要总结]]\n" +
            "规则：不许编没发生的事；不许写「作为一个 AI」「语言模型」；日记不许写成「今天真是充实的一天」这种套话；" +
            "不许把数字、好感度、心情分值写进去；宁可少写，不要凑。";

        /// <summary>她自己的成长档 → system 里的一段。</summary>
        public static string BuildPromptBlock()
        {
            lock (gate)
            {
            if (!Ready)
                return "";

            bool hasTraits = state.Traits.Count > 0;
            bool hasSelf = state.SelfImage.Length > 0;

            if (!hasSelf && !hasTraits && state.Likes.Count == 0 && state.Dislikes.Count == 0)
                return "";

            var sb = new StringBuilder();
            sb.AppendLine("【你自己长出来的（不是设定，是你最近想明白、自己改的）】");

            if (hasSelf)
                sb.AppendLine("- 你眼里的自己：" + state.SelfImage.Trim());

            if (state.Likes.Count > 0)
                sb.AppendLine("- 你喜欢的：" + string.Join("；", state.Likes));

            if (state.Dislikes.Count > 0)
                sb.AppendLine("- 你不喜欢的：" + string.Join("；", state.Dislikes));

            if (hasTraits)
                sb.AppendLine("- 你的性子：" + string.Join("、", state.Traits.OrderByDescending(kv => kv.Value).Take(4).Select(kv => TraitWord(kv.Key, kv.Value))));

            sb.AppendLine("（这些是你自己写下的，可以继续变；跟今天的事对不上，就以你此刻的感觉为准，别硬演。）");
            return sb.ToString();
            }
        }

        /// <summary>权重 → 话（不报数字）。</summary>
        public static string TraitWord(string name, double value)
            => value >= 0.78 ? "很" + name : value >= 0.55 ? "挺" + name : "有点" + name;

        /// <summary>从接口回复里解析出成长内容。解析不到就是空的。</summary>
        public static GrowthReview Parse(string? text)
        {
            var review = new GrowthReview();

            if (string.IsNullOrWhiteSpace(text))
                return review;

            foreach (Match m in Regex.Matches(text!, @"\[\[\s*(self|like|dislike|trait|diary|tell)\s*:\s*([^\[\]]{1,400})\]\]",
                                               RegexOptions.IgnoreCase))
            {
                string kind = m.Groups[1].Value.ToLowerInvariant();
                string value = m.Groups[2].Value.Trim();

                if (value.Length == 0)
                    continue;

                switch (kind)
                {
                    case "self":
                        review.Self = value;
                        break;

                    case "like":
                        review.Likes.Add(value);
                        break;

                    case "dislike":
                        review.Dislikes.Add(value);
                        break;

                    case "trait":
                        if (ParseTrait(value, out string name, out double delta))
                            review.Traits.Add((name, delta));
                        break;

                    case "diary":
                        review.Diary = value;
                        break;

                    case "tell":
                        review.Tell = value;
                        break;
                }
            }

            return review;
        }

        /// <summary>「嘴硬 +0.05」→（嘴硬, 0.05）。名字里的数字不要。</summary>
        public static bool ParseTrait(string raw, out string name, out double delta)
        {
            name = "";
            delta = 0;

            var m = Regex.Match(raw, @"([-+]?\d+(?:\.\d+)?)");

            if (!m.Success)
                return false;

            if (!double.TryParse(m.Groups[1].Value, out delta))
                return false;

            name = raw.Remove(m.Index, m.Length).Trim().Trim('：', ':', '，', ',', ' ');

            if (name.Length == 0 || name.Length > 8)
                return false;

            delta = Math.Clamp(delta, -0.06, 0.06);
            return true;
        }

        /// <summary>把一次回顾写进成长档（**改之前先拍快照**）。</summary>
        public static void Apply(GrowthReview review, DateTime now)
        {
            lock (gate)
            {
            // ① 快照（回滚用）
            state.History.Add(new GrowthSnapshot
            {
                AtMs = NowMs(),
                SelfImage = state.SelfImage,
                Likes = new List<string>(state.Likes),
                Dislikes = new List<string>(state.Dislikes),
                Traits = new Dictionary<string, double>(state.Traits),
                DiaryCount = state.Diary.Count,
                LastReviewAtMs = state.LastReviewAtMs,
                ReviewCount = state.ReviewCount,
            });

            while (state.History.Count > MaxHistory)
                state.History.RemoveAt(0);

            var touched = new HashSet<string>(StringComparer.Ordinal);

            // ② 自我认识：新的顶上来（她自己的话）
            if (!string.IsNullOrWhiteSpace(review.Self))
                state.SelfImage = Clip(review.Self.Trim(), MaxSelfImage);

            // ③ 喜好：去重、限量
            foreach (string like in review.Likes)
                AddUnique(state.Likes, like, MaxLikes);

            foreach (string dislike in review.Dislikes)
                AddUnique(state.Dislikes, dislike, MaxLikes);

            // ④ 性子：先全体轻微回落（没人提的会淡），再加这次的
            foreach (string key in state.Traits.Keys.ToList())
                state.Traits[key] = Math.Clamp(state.Traits[key] * 0.97, 0, 1);

            foreach (var (name, delta) in review.Traits)
            {
                // 新出现的性子先给一个底（0.3）：第一次被提到就算「有点」，之后靠经历加减
                if (!state.Traits.TryGetValue(name, out double cur))
                    cur = 0.3;

                state.Traits[name] = Math.Clamp(cur + delta, 0, 1);
                touched.Add(name);
            }

            // 掉到很低就不算她的性子了（蜕皮）
            foreach (string key in state.Traits.Where(kv => kv.Value < 0.12).Select(kv => kv.Key).ToList())
                state.Traits.Remove(key);

            while (state.Traits.Count > MaxTraits)
            {
                string weakest = state.Traits.OrderBy(kv => kv.Value).First().Key;
                state.Traits.Remove(weakest);
            }

            // ⑤ 日记
            if (!string.IsNullOrWhiteSpace(review.Diary))
            {
                state.Diary.Add($"{now:yyyy-MM-dd}｜{review.Diary.Trim()}");

                while (state.Diary.Count > MaxDiary)
                    state.Diary.RemoveAt(0);
            }

            state.LastReviewAtMs = new DateTimeOffset(now).ToUnixTimeMilliseconds();
            state.ReviewCount++;
            state.PendingTell = review.Tell.Trim();

            var bits = new List<string>();

            if (review.Diary.Length > 0) bits.Add("写了日记");
            if (review.Self.Length > 0) bits.Add("改了对自己的说法");
            if (review.Likes.Count + review.Dislikes.Count > 0) bits.Add("记了喜好");
            if (touched.Count > 0) bits.Add("性子动了");
            if (state.PendingTell.Length > 0) bits.Add("有话想说");

            state.LastSummary = bits.Count == 0 ? "这次没什么变化" : string.Join(" · ", bits);

            lastReviewWall = now;
            }
        }

        /// <summary>回滚上一次成长（快照有就退一步）。</summary>
        public static bool Rollback()
        {
            lock (gate)
            {
            if (state.History.Count == 0)
                return false;

            var snap = state.History[^1];
            state.History.RemoveAt(state.History.Count - 1);

            state.SelfImage = snap.SelfImage;
            state.Likes = new List<string>(snap.Likes);
            state.Dislikes = new List<string>(snap.Dislikes);
            state.Traits = new Dictionary<string, double>(snap.Traits);

            while (state.Diary.Count > snap.DiaryCount && state.Diary.Count > 0)
                state.Diary.RemoveAt(state.Diary.Count - 1);

            state.PendingTell = "";
            state.ReviewCount = Math.Max(0, snap.ReviewCount);
            state.LastReviewAtMs = Math.Max(0, snap.LastReviewAtMs);
            state.LastSummary = "回滚了上一次成长";

            Save();
            return true;
            }
        }

        /// <summary>设置页那一行状态。</summary>
        public static string StatusLine()
        {
            if (!Ready)
                return "还没准备好";

            if (state.LastReviewAtMs == 0)
                return $"还没梳理过 · 攒够 {MinMaterialMessages} 句对话后自己开始";

            DateTime at = DateTimeOffset.FromUnixTimeMilliseconds(state.LastReviewAtMs).LocalDateTime;
            double days = (DateTime.Now - at).TotalDays;
            string when = days < 1 ? "今天" : days < 2 ? "昨天" : $"{days:F0} 天前";

            return $"{when}梳过一次 · 日记 {state.Diary.Count} 篇 · 可回滚 {state.History.Count} 步";
        }

        // ==================== 落盘 / 导出 ====================

        public static void Save()
        {
            if (!Ready || filePath.Length == 0)
                return;

            try
            {
                lock (gate)
                {
                    File.WriteAllText(filePath, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "保存成长档失败");
            }
        }

        /// <summary>写一份人看的成长日记（Markdown），返回路径。</summary>
        public static string ExportDiary()
        {
            if (!Ready || directory.Length == 0)
                return "";

            string path = Path.Combine(directory, "成长日记.md");
            var sb = new StringBuilder();
            sb.AppendLine("# swaet 的成长日记");
            sb.AppendLine();
            sb.AppendLine($"> 由她自己整理 · 共 {state.Diary.Count} 篇 · 梳理 {state.ReviewCount} 次");
            sb.AppendLine();

            if (state.SelfImage.Length > 0)
            {
                sb.AppendLine("## 她眼里的自己");
                sb.AppendLine();
                sb.AppendLine(state.SelfImage);
                sb.AppendLine();
            }

            if (state.Likes.Count > 0 || state.Dislikes.Count > 0)
            {
                sb.AppendLine("## 喜好");
                sb.AppendLine();

                foreach (string l in state.Likes)
                    sb.AppendLine("- 喜欢：" + l);

                foreach (string d in state.Dislikes)
                    sb.AppendLine("- 不喜欢：" + d);

                sb.AppendLine();
            }

            if (state.Traits.Count > 0)
            {
                sb.AppendLine("## 性子");
                sb.AppendLine();
                sb.AppendLine(string.Join("、", state.Traits.OrderByDescending(kv => kv.Value).Select(kv => TraitWord(kv.Key, kv.Value))));
                sb.AppendLine();
            }

            sb.AppendLine("## 日记");
            sb.AppendLine();

            foreach (string d in state.Diary)
                sb.AppendLine("- " + d);

            try
            {
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "导出成长日记失败");
                return "";
            }

            return path;
        }

        // ==================== 小工具 ====================

        private static void AddUnique(List<string> list, string value, int max)
        {
            string v = value.Trim();

            if (v.Length == 0 || list.Any(x => string.Equals(x, v, StringComparison.Ordinal)))
                return;

            list.Add(v);

            while (list.Count > max)
                list.RemoveAt(0);
        }

        private static string Clip(string? text, int max)
        {
            if (string.IsNullOrEmpty(text))
                return "";

            string t = text!.Replace('\n', ' ').Trim();
            return t.Length <= max ? t : t[..max] + "…";
        }

        private static string Shorten(string s) => s.Length <= 120 ? s : s[..120] + "…";

        private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    /// <summary>一次成长回顾解析出来的内容。</summary>
    public sealed class GrowthReview
    {
        public string Self { get; set; } = "";
        public string Tell { get; set; } = "";
        public string Diary { get; set; } = "";
        public List<string> Likes { get; } = new();
        public List<string> Dislikes { get; } = new();
        public List<(string Name, double Delta)> Traits { get; } = new();

        public bool IsEmpty => Self.Length == 0 && Tell.Length == 0 && Diary.Length == 0
                               && Likes.Count == 0 && Dislikes.Count == 0 && Traits.Count == 0;
    }
}
