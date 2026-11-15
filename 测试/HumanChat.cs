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
    /// **全拟真人对话**测试台（只在测试目录里跑，绝不碰游戏记忆）。
    ///
    /// 为什么另起一个，而不是继续用 `sim`：
    ///   · `sim` 每跑一次都从零开始，只能测一轮剧本；
    ///   · 真人聊天是**一句接一句**的，我要看着她上一句再决定下一句怎么回；
    ///   · 但每句都重新建模会丢上下文，所以会话记录单独存一份 transcript，
    ///     每次只把**新的一句**发出去，历史回复原样重放（不再花接口）。
    ///
    /// 落盘位置（都在测试目录里）：
    ///   `测试\_human_chat\transcript.txt`        对话原文（U| / A|）
    ///   `测试\_human_chat\swaet\memory.json`     她这场的短期记忆（**不是** F:\osu-lazer\swaet\memory.json）
    ///
    /// 用法：
    ///   SwaetTest.exe human "在吗"
    ///   SwaetTest.exe human --reset
    ///   SwaetTest.exe human --system        （只打印这一轮会发的 system，不调接口）
    /// </summary>
    internal static class HumanChat
    {
        private const string config_path = @"F:\osu-lazer\swaet\config.json";

        private static readonly string session_root =
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "_human_chat");

        private static readonly string transcript_path = Path.Combine(session_root, "transcript.txt");

        public static async Task<int> Run(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            Directory.CreateDirectory(session_root);

            if (args.Length > 1 && args[1] == "--reset")
            {
                // ⚠️ 只删测试目录里这一份；游戏记忆在 F:\osu-lazer\swaet，绝不碰。
                string memoryPath = Path.Combine(session_root, "swaet", "memory.json");

                if (File.Exists(memoryPath))
                    File.Delete(memoryPath);

                if (File.Exists(transcript_path))
                    File.Delete(transcript_path);

                Console.WriteLine("已清空这场测试会话（只清测试目录，游戏记忆没动）。");
                return 0;
            }

            bool systemOnly = args.Length > 1 && args[1] == "--system";
            string? text = systemOnly ? null : (args.Length > 1 ? string.Join(" ", args.Skip(1)).Trim() : null);

            if (!systemOnly && string.IsNullOrWhiteSpace(text))
            {
                Console.WriteLine("用法：SwaetTest.exe human \"你要说的话\"");
                Console.WriteLine("      SwaetTest.exe human --reset");
                return 1;
            }

            var cfg = LoadConfig();

            if (string.IsNullOrWhiteSpace(cfg.ApiKey))
            {
                Console.WriteLine("配置里没有 API Key");
                return 1;
            }

            // 和线上一致：记住多少轮由设置决定；这场测试固定 24 条。
            SwaetMemory.MaxMessages = 24;

            // 她的记忆只落在测试目录（Load 会拼成 `<session_root>\swaet\memory.json`）。
            var memory = SwaetMemory.Load(session_root);

            // 从零开始：心情 / 要求 / 连贯 / 上下文都不读游戏里的。
            SwaetMood.Reset();
            SwaetRequest.Reset();
            SwaetContinuity.Reset();
            SwaetContext.Reset();
            SwaetEmotionState.Reset();
            SwaetCommentDirector.Reset();
            SwaetTopic.Reset();

            var turns = ReadTranscript();
            int pastUsers = 0;

            // 把这场已经说过的话重放一遍（只重建代码状态，不再花接口）。
            foreach (var (who, line) in turns)
            {
                if (who == "U")
                {
                    pastUsers++;
                    SwaetMood.Decay();
                    SwaetMood.ApplyUserText(line);
                    SwaetTopic.OnUserText(line);

                    SwaetRequest.ContextTopic = SwaetContext.TopicOf(memory);

                    var old = SwaetRequest.Parse(line);

                    if (old != null)
                    {
                        var how = SwaetRequest.DecideNow(old, cfg.Favor, false);
                        SwaetRequest.Handle(old, how, false);
                    }

                    memory.AddPlayer(line);
                }
                else
                {
                    memory.AddSwaet(line);
                }
            }

            // 这一轮要发的话
            string current = text ?? "";

            SwaetMood.Decay();
            SwaetMood.ApplyUserText(current);
            SwaetTopic.OnUserText(current);

            SwaetRequest.ContextTopic = SwaetContext.TopicOf(memory);

            var request = SwaetRequest.Parse(current);

            if (request == null && SwaetRequest.LooksLikeRequest(current))
                request = await SwaetRequest.InterpretAsync(new DeepSeekClient(cfg), current, CancellationToken.None)
                    .ConfigureAwait(false);

            if (request != null)
            {
                var how = SwaetRequest.DecideNow(request, cfg.Favor, false);
                SwaetRequest.Handle(request, how, false);
            }

            memory.AddPlayer(current);

            bool gameQuestion = SwaetRemarkGate.AsksAboutGame(current);
            int score = SwaetLength.Score(current, memory);
            var (min, max) = SwaetLength.Target(score, gameQuestion);

            string memoryBlock = SwaetBrain.BuildMemoryBlock(memory, current);
            string topicBlock = SwaetTopic.BuildPromptBlock();

            if (topicBlock.Length > 0)
                memoryBlock = memoryBlock.Length > 0 ? memoryBlock + "\n\n" + topicBlock : topicBlock;

            // 和线上一样：先判这一句是什么场合，再给情境示例。
            var dialogueState = SwaetDialogueState.From(current);
            string system = Persona.BuildSystem(cfg.Favor, cfg.ExtraPersona, memoryBlock,
                                                answerMode: gameQuestion, state: dialogueState);

            foreach (string part in new[]
                     {
                         SwaetContinuity.BuildBlock(memory),
                         SwaetRequest.BuildPromptBlock(),
                         SwaetLength.BuildPromptBlock(score, min, max),
                     })
            {
                if (!string.IsNullOrWhiteSpace(part))
                    system += "\n\n" + part;
            }

            Console.WriteLine($"会话：{pastUsers} 轮旧话 · 这轮信息量 {score} · 目标 {min}~{max} 字" +
                              $" · system {system.Length} 字 · 模型 {cfg.EffectiveModel}");
            Console.WriteLine("⚠️ 这场只在测试目录里记，游戏记忆（F:\\osu-lazer\\swaet\\memory.json）没动。");

            if (systemOnly)
            {
                string dump = Path.Combine(session_root, "system_now.txt");
                File.WriteAllText(dump, system, new UTF8Encoding(false));
                Console.WriteLine("system 已写到：" + dump);
                return 0;
            }

            Console.WriteLine();
            Console.WriteLine("玩家：" + current);

            var client = new DeepSeekClient(cfg);
            var history = memory.SnapshotForRequest();
            string user = Persona.BuildChatUser(current);

            var reply = await client.AskAsync(system, history, user, CancellationToken.None,
                                              cfg.ChatTemperature, origin: "真人测试")
                .ConfigureAwait(false);

            string? note = null;

            if (reply != null && !string.IsNullOrWhiteSpace(reply.Text))
            {
                reply.Text = SwaetRequest.Soften(reply.Text);

                if (score <= 1)
                    reply.Text = SwaetLength.FitShort(reply.Text, max, score <= 0 ? 1.2 : 1.6);
            }

            // 和线上同序的人味闸门：接不上 / 乱认领 / 违反要求 / 重复 / 太长。
            if (reply != null && !string.IsNullOrWhiteSpace(reply.Text))
            {
                string? issue = SwaetContinuity.Check(reply.Text, memory);
                string? reminder = issue != null ? SwaetContinuity.ReminderBlock(issue) : null;

                if (reminder == null)
                {
                    string? claim = SwaetContext.ClaimIssue(reply.Text, memory, current);

                    if (claim != null)
                    {
                        issue = claim;
                        reminder = SwaetContext.ClaimReminderBlock(claim);
                    }
                }

                if (reminder == null)
                {
                    string? vio = SwaetRequest.Violation(reply.Text, current);

                    if (vio != null)
                    {
                        issue = vio;
                        reminder = SwaetRequest.ReminderBlock(vio);
                    }
                }

                if (reminder == null)
                {
                    string? repeat = SwaetContext.RepeatIssue(reply.Text, memory, current);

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
                                                      CancellationToken.None, cfg.ChatTemperature,
                                                      origin: "真人测试·重说")
                        .ConfigureAwait(false);

                    if (again != null && !string.IsNullOrWhiteSpace(again.Text))
                        reply = again;
                }
            }

            if (reply != null && !string.IsNullOrWhiteSpace(reply.Text))
            {
                reply.Text = SwaetRequest.Soften(reply.Text);

                if (score <= 1)
                    reply.Text = SwaetLength.FitShort(reply.Text, max, score <= 0 ? 1.2 : 1.6);
            }

            string her = SwaetSpeech.Naturalize(reply?.Text ?? "").Trim();

            if (her.Length == 0)
            {
                Console.WriteLine("她：（空 —— 接口没给正文）");
                return 1;
            }

            memory.AddSwaet(her);
            memory.Save();

            File.AppendAllText(transcript_path, "U|" + current.Replace("\n", " ") + "\n" +
                                                "A|" + her.Replace("\n", " ") + "\n",
                               new UTF8Encoding(false));

            Console.WriteLine($"她（{her.Length} 字）：{her}");

            if (note != null)
                Console.WriteLine($"↳ ⚠️ 被闸门打回重说过：{note}");

            return 0;
        }

        private static SwaetConfig LoadConfig()
        {
            var cfg = new SwaetConfig();

            using var doc = JsonDocument.Parse(File.ReadAllText(config_path, Encoding.UTF8));
            var root = doc.RootElement;

            if (root.TryGetProperty("ApiBaseUrl", out var u) && u.GetString() is { Length: > 0 } us)
                cfg.ApiBaseUrl = us;

            if (root.TryGetProperty("ApiKey", out var k) && k.GetString() is { } ks)
                cfg.ApiKey = ks;

            if (root.TryGetProperty("Model", out var m) && m.GetString() is { Length: > 0 } ms)
                cfg.Model = ms;

            if (root.TryGetProperty("CustomModel", out var cm) && cm.GetString() is { } cms)
                cfg.CustomModel = cms;

            if (root.TryGetProperty("ThinkingLevel", out var tl) && tl.GetString() is { Length: > 0 } tls)
                cfg.ThinkingLevel = tls;

            if (root.TryGetProperty("MaxTokens", out var mt) && mt.ValueKind == JsonValueKind.Number)
                cfg.MaxTokens = mt.GetInt32();

            if (root.TryGetProperty("ChatTemperature", out var ct) && ct.ValueKind == JsonValueKind.Number)
                cfg.ChatTemperature = ct.GetDouble();

            if (root.TryGetProperty("Temperature", out var t) && t.ValueKind == JsonValueKind.Number)
                cfg.Temperature = t.GetDouble();

            if (root.TryGetProperty("TimeoutSeconds", out var to) && to.ValueKind == JsonValueKind.Number)
                cfg.TimeoutSeconds = to.GetInt32();

            if (root.TryGetProperty("Favor", out var f) && f.ValueKind == JsonValueKind.Number)
                cfg.Favor = f.GetInt32();

            if (root.TryGetProperty("ExtraPersona", out var ep) && ep.GetString() is { } eps)
                cfg.ExtraPersona = eps;

            cfg.NormalizeModel();
            return cfg;
        }

        private static List<(string Who, string Text)> ReadTranscript()
        {
            var list = new List<(string, string)>();

            if (!File.Exists(transcript_path))
                return list;

            foreach (string raw in File.ReadAllLines(transcript_path, Encoding.UTF8))
            {
                string line = raw.TrimEnd();

                if (line.Length < 3 || line[1] != '|')
                    continue;

                string who = line[..1];
                string body = line[2..].Trim();

                if (body.Length > 0 && (who == "U" || who == "A"))
                    list.Add((who, body));
            }

            return list;
        }
    }
}
