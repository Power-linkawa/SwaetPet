using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// 用**脚本**和她真的聊一轮（用户 2026-10-24 第 4 条）：
    /// 「你可以使用脚本来与她对话，测试她的行为是否符合真人，并进行修改，记住不要修改游戏数据」。
    ///
    /// 做的事：
    ///   1. 只**读**游戏配置拿 API Key / 模型 / 好感度 —— **一个字节都不写回**；
    ///   2. 记忆只建在**内存里**（不读也不写 memory.json）；心情 / 要求 / 动作日志全部从零开始；
    ///   3. 每一轮都走和插件一样的拼装：`Persona.BuildSystem` + `BuildMemoryBlock` +
    ///      `SwaetContinuity` + `SwaetRequest` + `SwaetLength`；
    ///   4. 把她的回复按「字数 / 目标区间 / 任务 / 重复 / 是否违反要求」打出来，最后给一份断言小结。
    ///
    /// 用法：<c>SwaetTest.exe sim [剧本文件] [模型名]</c>
    /// 剧本文件：一行一句主人的话（空行 / # 开头忽略）；不给就用内置剧本。
    /// </summary>
    internal static class SimChat
    {
        private const string config_path = @"F:\osu-lazer\swaet\config.json";

        /// <summary>内置剧本：覆盖"任务识别 / 长度 / 不重复 / 接得上话"四件事。</summary>
        private static readonly string[] default_script =
        {
            "在吗",
            "我今天被老板骂了，心里挺难受的",
            "你别骂我",
            "我打图是不是很菜",
            "你等下别说话",
            "我回来了",
            "刚才怎么不理我",
            "说短点",
            "今天天气怎么样",
            "正经点",
            "你喜欢我吗",
            "你喜欢我吗",
            "夸我",
            "叫我少东家",
            "嗯",
        };

        public static async Task<int> Run(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            string url = "https://api.deepseek.com/chat/completions";
            string key = "";
            string model = "deepseek-flash";
            int favor = 500;

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(config_path));
                var root = doc.RootElement;

                if (root.TryGetProperty("ApiBaseUrl", out var u) && u.GetString() is { Length: > 0 } us)
                    url = us;

                if (root.TryGetProperty("ApiKey", out var k))
                    key = k.GetString() ?? "";

                if (root.TryGetProperty("Model", out var m) && m.GetString() is { Length: > 0 } ms)
                    model = ms;

                if (root.TryGetProperty("Favor", out var f) && f.ValueKind == JsonValueKind.Number)
                    favor = f.GetInt32();
            }
            catch (Exception e)
            {
                Console.WriteLine("读不到游戏配置（只读，不会改它）：" + e.Message);
                return 1;
            }

            if (string.IsNullOrWhiteSpace(key))
            {
                Console.WriteLine("配置里没有 API Key");
                return 1;
            }

            string[] script = default_script;

            if (args.Length > 1 && File.Exists(args[1]))
                script = File.ReadAllLines(args[1]).Select(l => l.Trim())
                    .Where(l => l.Length > 0 && !l.StartsWith("#", StringComparison.Ordinal)).ToArray();

            if (args.Length > 2)
                model = args[2];

            var cfg = new SwaetConfig
            {
                ApiBaseUrl = url,
                ApiKey = key,
                Model = model,
                MaxTokens = 400,
                ChatTemperature = 0.9,
                ThinkingLevel = "关闭",
            };

            var client = new DeepSeekClient(cfg);

            // 全部从零开始：不读 memory.json、不读旧心情、不读旧要求
            SwaetMood.Reset();
            SwaetRequest.Reset();
            SwaetContinuity.Reset();
            SwaetContext.Reset();
            SwaetEmotionState.Reset();
            SwaetCommentDirector.Reset();

            var memory = new SwaetMemory();

            Console.WriteLine($"模型 {model} · 好感度 {favor}（{Persona.TierName(favor)}）· 剧本 {script.Length} 句");
            Console.WriteLine("⚠️ 只读配置；记忆 / 心情 / 要求都只在内存里，绝不写游戏数据。");
            Console.WriteLine();

            int fails = 0;
            int index = 0;

            foreach (string text in script)
            {
                index++;

                SwaetMood.Decay();
                SwaetMood.ApplyUserText(text);

                // ---- 任务识别（和线上同一条路：规则 → LLM 兜底）----
                //   「别催了」要看刚才在聊什么，先把话题交出去（和 SwaetBrain.Chat 一致）。
                SwaetRequest.ContextTopic = SwaetContext.TopicOf(memory);

                var request = SwaetRequest.Parse(text);

                if (request == null && SwaetRequest.LooksLikeRequest(text))
                    request = await SwaetRequest.InterpretAsync(client, text, CancellationToken.None).ConfigureAwait(false);

                string taskInfo = "";

                if (request != null)
                {
                    var how = SwaetRequest.DecideNow(request, favor, false);
                    SwaetRequest.Handle(request, how, false);
                    taskInfo = $" · 任务 {request.Kind}（{(request.Evidence == "llm" ? "LLM" : "规则")}）→ {how}";
                }

                memory.AddPlayer(text);

                int score = SwaetLength.Score(text, memory);
                var (min, max) = SwaetLength.Target(score);

                string system = Persona.BuildSystem(favor, "", SwaetBrain.BuildMemoryBlock(memory, text));
                string extras = SwaetContinuity.BuildBlock(memory);

                foreach (string part in new[]
                         {
                             SwaetRequest.BuildPromptBlock(),
                             SwaetLength.BuildPromptBlock(score, min, max),
                         })
                {
                    if (string.IsNullOrWhiteSpace(part))
                        continue;

                    extras = extras.Length > 0 ? extras + "\n\n" + part : part;
                }

                if (extras.Length > 0)
                    system += "\n\n" + extras;

                var history = memory.SnapshotForRequest();
                string user = Persona.BuildChatUser(text);

                var reply = await client.AskAsync(system, history, user, CancellationToken.None, 0.9, origin: "脚本").ConfigureAwait(false);
                string? note = null;

                // 先用代码做掉"答应过的事"（去括号动作 / 换掉骂人词）；短回也先收一收。
                if (reply != null && !string.IsNullOrWhiteSpace(reply.Text))
                {
                    reply.Text = SwaetRequest.Soften(reply.Text);

                    if (score <= 1)
                        reply.Text = SwaetLength.FitShort(reply.Text, max, score <= 0 ? 1.2 : 1.6);
                }

                // ---- 和线上一样的三道"人味"检查（重复 / 违反要求 / 太长）----
                if (reply != null && !string.IsNullOrWhiteSpace(reply.Text))
                {
                    string? issue = SwaetContinuity.Check(reply.Text, memory);
                    string? reminder = issue != null ? SwaetContinuity.ReminderBlock(issue) : null;

                    if (reminder == null)
                    {
                        string? claim = SwaetContext.ClaimIssue(reply.Text, memory, text);

                        if (claim != null)
                        {
                            issue = claim;
                            reminder = SwaetContext.ClaimReminderBlock(claim);
                        }
                    }

                    if (reminder == null)
                    {
                        string? vio = SwaetRequest.Violation(reply.Text, text);

                        if (vio != null)
                        {
                            issue = vio;
                            reminder = SwaetRequest.ReminderBlock(vio);
                        }
                    }

                    if (reminder == null)
                    {
                        string? repeat = SwaetContext.RepeatIssue(reply.Text, memory, text);

                        if (repeat != null)
                        {
                            issue = repeat;
                            reminder = SwaetContext.ReminderBlock(repeat);
                        }
                    }

                    if (reminder == null)
                    {
                        string? tooLong = SwaetLength.Check(reply.Text, score);

                        if (tooLong != null)
                        {
                            issue = tooLong;
                            reminder = SwaetLength.ReminderBlock(tooLong, score);
                        }
                    }

                    if (reminder != null)
                    {
                        note = issue;

                        var again = await client.AskAsync(system + "\n\n" + reminder, history, user,
                                                          CancellationToken.None, 0.9, origin: "脚本·人味重说")
                            .ConfigureAwait(false);

                        if (again != null && !string.IsNullOrWhiteSpace(again.Text))
                            reply = again;
                    }
                }

                // 重说之后也要过一遍（去括号 / 换词 / 短回收尾）
                if (reply != null && !string.IsNullOrWhiteSpace(reply.Text))
                {
                    reply.Text = SwaetRequest.Soften(reply.Text);

                    if (score <= 1)
                        reply.Text = SwaetLength.FitShort(reply.Text, max, score <= 0 ? 1.2 : 1.6);
                }

                string herText = reply?.Text?.Trim() ?? "";

                if (herText.Length == 0)
                {
                    Console.WriteLine($"[{index}] 玩家：{text}");
                    Console.WriteLine("    她：（空 —— 接口没给正文）");
                    fails++;
                    continue;
                }

                memory.AddSwaet(herText);

                Console.WriteLine($"[{index}] 玩家：{text}{taskInfo}   →  信息量 {score}，目标 {min}~{max} 字");
                Console.WriteLine($"    她（{herText.Length} 字）：{herText}");

                if (note != null)
                    Console.WriteLine($"    ↳ ⚠️ 被「人味」闸门打回重说过：{note}");

                // ---- 断言（只断言"代码保证得了"的，语气内容由人看）----
                int spoken = SwaetLength.SpokenLength(herText);

                if (score <= 1 && spoken > max * 2)
                {
                    Console.WriteLine($"    ↳ ✗ 他就说了几个字，她说了 {spoken} 字（太长）");
                    fails++;
                }

                Console.WriteLine();
            }

            // ---- 收尾断言 ----
            Console.WriteLine("================ 脚本小结 ================");

            // 剧本里没提这两件事时不做断言（以前不管剧本是什么都硬查，外置剧本必报假失败）。
            bool scriptQuiet = script.Any(l => SwaetRequest.Parse(l)?.Kind == RequestKind.BeQuiet);
            bool scriptScold = script.Any(l => SwaetRequest.Parse(l)?.Kind == RequestKind.NoScold);

            if (!scriptQuiet)
            {
                Console.WriteLine("  · 剧本里没有「别说话」→ 跳过安静状态断言");
            }
            else if (!SwaetRequest.QuietActive)
            {
                Console.WriteLine("  ✗ 「你等下别说话」之后，安静状态没生效");
                fails++;
            }
            else
            {
                Console.WriteLine("  ✓ 「别说话」被识别，并进入了安静状态（主动评论会停）");
            }

            if (!scriptScold)
            {
                Console.WriteLine("  · 剧本里没有「别骂我」→ 跳过这条断言");
            }
            else if (SwaetRequest.Has(RequestKind.NoScold))
            {
                Console.WriteLine("  ✓ 「别骂我」被识别，并记成了生效中的要求");
            }
            else
            {
                Console.WriteLine("  ✗ 「别骂我」没被识别 / 没生效");
                fails++;
            }

            Console.WriteLine($"  共 {script.Length} 轮，代码层失败 {fails} 项");
            Console.WriteLine("  （语气像不像人、接不接得上，请看上面的逐句记录）");

            return fails == 0 ? 0 : 1;
        }
    }
}
