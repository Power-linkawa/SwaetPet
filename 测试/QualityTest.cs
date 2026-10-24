using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// 用**插件真实的提示词和场景**跑一遍对比：延迟 / 正文长度 / 有没有输出
    /// [[favor:+N]] 和 [[emotion:x]] 标记（这两个标记决定了「好感度」和「情绪立绘」两个功能还能不能用）。
    ///
    /// 用法：SwaetTest.exe quality [模型名]
    /// </summary>
    internal static class QualityTest
    {
        private const string config_path = @"F:\osu-lazer\swaet\config.json";

        /// <summary>每个模型跑几遍（同一场景重复，看稳定性）。</summary>
        private const int rounds = 2;

        public static async Task<int> Run(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            string url = "https://api.deepseek.com/chat/completions";
            string key = "";

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(config_path));
                var root = doc.RootElement;

                if (root.TryGetProperty("ApiBaseUrl", out var u) && u.GetString() is { Length: > 0 } us)
                    url = us;

                if (root.TryGetProperty("ApiKey", out var k))
                    key = k.GetString() ?? "";
            }
            catch (Exception e)
            {
                Console.WriteLine("读不到游戏配置：" + e.Message);
                return 1;
            }

            if (string.IsNullOrWhiteSpace(key))
            {
                Console.WriteLine("配置里没有 API Key");
                return 1;
            }

            var models = args.Length > 1
                ? new[] { args[1] }
                : new[] { "deepseek-flash", "deepseek-v4-pro", "deepseek-chat", "deepseek-reasoner" };

            // 可选：先塞 N 轮假历史进去，复现「打图到一半、上下文已经有几十条」的真实情况
            bool withPattern = args.Length > 3;
            bool withMemory = args.Length > 4;

            // 第 6 个参数可以覆盖温度（A/B 用）：quality <model> <historyRounds> <withPattern> <withMemory> <temp>
            double temperature = args.Length > 5 && double.TryParse(args[5], out double parsedTemp) ? parsedTemp : 1.3;
            int historyRounds = 0;
            int parsedRounds = 0;

            if (args.Length > 2 && int.TryParse(args[2], out parsedRounds))
                historyRounds = parsedRounds;

            // 真实场景（和插件里一模一样）
            var scenes = new List<SwaetScene>
            {
                new()
                {
                    Type = "combo", Song = "Redside - Sidequest (Cut Ver.)", Difficulty = "Chordquest",
                    Stars = 3.91, Bpm = 180, Mode = "mania", Mods = "4K", Milestone = 200,
                    Combo = 203, Acc = 97.42, Miss = 0,
                },
                new()
                {
                    Type = "finish", Song = "Redside - Sidequest (Cut Ver.)", Difficulty = "Chordquest",
                    Stars = 3.91, Bpm = 180, Mode = "mania", Mods = "4K",
                    Combo = 704, Acc = 98.11, Miss = 0, Score = 986420, Rank = "S", MaxCombo = 704,
                    OnResults = true,
                },
                // ⚠️ 这两条是「用户抓到胡话」的那两条路径（选歌评论 / 读图），必须一直测：
                //    选歌界面以前喂的是「共 N 条记录 + 5 行 × 4 个数字」的表，她就照着念，
                //    念成「88分段」「750上加四分成绩」；读图以前还叫她念屏幕上的数字。
                new()
                {
                    Type = "select", Song = "BlackY - Mirrorwall", Difficulty = "LNpai's MAXIMUM",
                    Stars = 4.40, Bpm = 158, Mode = "mania", Mods = "4K", Length = "2:14",
                    Note = "（这是选歌面板上那份榜单，范围可能选的是「本地」＝主人自己的成绩，不代表别人。）\n"
                         + "榜上最好的一条：#1 Power-link  96.77%  878,628 分  709x  [CL]\n"
                         + "（主人自己在这张图上的最好成绩：96.77%  878,628 分  709x  [CL]）",
                },
                new()
                {
                    Type = "look", Song = "BrayanKitsn - Crystallized Snow", Difficulty = "Hytex's Insane",
                    Stars = 4.44, Bpm = 175, Mode = "mania", Mods = "4K", Length = "2:17",
                },
                // ⚠️ 这两条是用户点名「措辞别扭」的路径，也一直测：
                //    断连以前写成「从 258 断到了 0」，摸头被拒以前把好感度门槛（500）也告诉她了。
                new()
                {
                    Type = "break", Song = "yax03 - stresstest", Difficulty = "and u dont seem to understand.",
                    Stars = 6.45, Bpm = 180, Mode = "mania", Mods = "4K",
                    ValueBefore = 258, Combo = 0, Acc = 97.67,
                },
                new() { Type = "headpat_refuse" },
                // ★ 日常闲聊：这一条最能看出「按好感度档位说话」有没有生效
                //   （system prompt 里会根据档位给 2 句本档台词当语气样例）
                new()
                {
                    Type = "idle",
                    Note = "（没在打图，你闲着。现在是 22:30（晚上）。主人现在在 osu! 的「主菜单」界面。）（他是自己一个人，没在跟你说话。）",
                },
            };

            // 第 7 个参数可以指定好感度（用来看「按好感档位说话」到底有没有区别）
            int favor = args.Length > 6 && int.TryParse(args[6], out int parsedFavor) ? parsedFavor : 291;
            Console.WriteLine($"好感度 = {favor}（{Persona.TierName(favor)} / {Persona.TierOf(favor)}）");

            Console.WriteLine("──── 选歌界面的 user prompt（她实际收到的原文）────");
            Console.WriteLine(Persona.BuildScene(scenes[2]));
            Console.WriteLine("──── 读图的 user prompt ────");
            Console.WriteLine(Persona.BuildScene(scenes[3]));
            Console.WriteLine();

            var memoryBlock = new System.Text.StringBuilder();
            memoryBlock.AppendLine("【主人账号（随时会变，以这份为准）】");
            memoryBlock.AppendLine("昵称 Power-link（osu!mania），pp 10,513，全球排名 #5,606，准度 96.67%，时长 409.4 小时，最大连击 6,466");
            memoryBlock.AppendLine();
            memoryBlock.AppendLine("【你记得的事】");
            memoryBlock.AppendLine("- 他喜欢 4K 的 stream 图，最近在练 6 星半的 Twin Requiem");
            memoryBlock.AppendLine("- 他经常打到深夜，嘴上说最后一局其实还会再开");
            memoryBlock.AppendLine();
            memoryBlock.AppendLine("【你最近说过的话（重要：不要重复这些，也别再用同样的句式和比喻）】");

            string[] recentLines =
            {
                "200连了还97撑着呢？（凑近屏幕）别在结尾给咱来个choke啊。",
                "98%准度配满连零miss……这种图你都能稳成这样了？（盯）",
                "四键 HR？200 连还挺稳，别得意太早～（歪头）",
                "五百连还满准…4K的AT你能打到这样？（尾巴晃了晃）",
                "704连零miss满准，你拿成绩单塞我脸呢（别过头）",
                "纯 RC 米图加和弦连打，还有手速跟持久段——你不是刚连摔两把？先把手热回来再说。",
                "260开双押就先手速当开场贺礼？140秒的后半切别再掉单键就行。",
                "（趴在角落打哈欠）块块版面的表颜色真腻，手都没怎么动，你还是去吃饭吧。",
                "这首比你昨晚那把野更杂，刚飞那段就换了轴——别开头就开花。",
                "501还在满准？（往屏幕上靠）2分20的谱你怎么一秒都不晃。",
            };

            foreach (string line in recentLines)
                memoryBlock.AppendLine("- " + line);

            Console.WriteLine($"接口地址: {url}");
            Console.WriteLine($"每个模型跑 {rounds} 轮 × {scenes.Count} 个场景，关闭思考，max_tokens=300；假历史 {historyRounds} 轮（{historyRounds * 2} 条）");
            Console.WriteLine();

            foreach (string model in models)
            {
                Console.WriteLine($"══════ {model} ══════");

                var cfg = new SwaetConfig
                {
                    ApiBaseUrl = url,
                    ApiKey = key,
                    Model = model,
                    MaxTokens = 300,
                    Temperature = temperature,
                    DisableThinking = true,
                };

                var client = new DeepSeekClient(cfg);

                // 造一段假历史（和真实打图时一样：一条事件记录 + 她的一句回复）
                var history = new List<ChatMessage>();

                for (int h = 0; h < historyRounds; h++)
                {
                    int combo = 50 + h * 37;

                    history.Add(new ChatMessage("user",
                        $"[连击 {combo}] Redside - Sidequest (Cut Ver.) [Chordquest] 3.91★ {combo}x 97.{h % 10}%",
                        "", "scene"));

                    history.Add(new ChatMessage("assistant",
                        $"第 {h + 1} 句：{combo} 连了，acc 还挂着，别在结尾给我掉链子。",
                        "", "scene"));
                }

                int okCount = 0, failCount = 0, markerCount = 0, overLen = 0;
                double totalMs = 0;
                var lengths = new List<int>();

                for (int r = 0; r < rounds; r++)
                {
                    foreach (var scene in scenes)
                    {
                        // 复现真实场景：带上键型块（实测时她念数据念糊了，怀疑就是这块）
                        if (withPattern)
                        {
                            var profile = new PatternProfile
                            {
                                KeyCount = 4, Notes = 2506, DurationSeconds = 138,
                                AvgNps = 18.1, PeakNps = 26.0,
                                ChordRatio = 0.55, DoubleRatio = 0.46, TripleRatio = 0.08,
                                StaminaSeconds = 14, StaminaStartSeconds = 15, StaminaNps = 24,
                                Syncopation = 0.45, RhythmVariance = 0.5,
                            };

                            profile.Tags.Add("Rice（米）");
                            profile.Tags.Add("jumpstream（中切）");
                            profile.Tags.Add("speed（速）");
                            profile.Tags.Add("stamina（切）");
                            profile.Tags.Add("tech（技）");

                            scene.Pattern = profile.Describe();
                            scene.PatternNow = "（现在这段：现在很密，多押多——这句只是给你参考，可以直接不说。）";
                        }

                        string system = Persona.BuildSystem(favor, "", "");
                        string user = Persona.BuildScene(scene);

                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        SwaetReply? reply;
                        try
                        {
                            reply = await client.AskAsync(system, history, user, CancellationToken.None);
                        }
                        catch (Exception e)
                        {
                            reply = null;
                            Console.WriteLine($"  ✗ 异常 {e.GetType().Name}");
                        }

                        sw.Stop();
                        totalMs += sw.ElapsedMilliseconds;

                        string tag = $"[{scene.Type,-6}]";

                        if (reply == null || string.IsNullOrWhiteSpace(reply.Text))
                        {
                            failCount++;
                            Console.WriteLine($"  ✗ {tag} {sw.ElapsedMilliseconds,5} ms   返回空（看上面的错误日志）");
                            continue;
                        }

                        okCount++;
                        lengths.Add(reply.Text.Length);
                        totalMs += 0;

                        bool hasFavor = reply.FavorDelta != 0;
                        bool hasEmotion = !string.IsNullOrEmpty(reply.Emotion);
                        if (hasFavor || hasEmotion) markerCount++;
                        if (reply.Text.Length > 40) overLen++;

                        Console.WriteLine($"  ✓ {tag} {sw.ElapsedMilliseconds,5} ms   {reply.Text.Length,2} 字  " +
                                          $"好感={reply.FavorDelta:+#;-#;0}  情绪={reply.Emotion ?? "无"}   「{reply.Text}」");
                    }
                }

                int total = rounds * scenes.Count;
                Console.WriteLine($"  ── 成功 {okCount}/{total} · 平均 {totalMs / Math.Max(1, total):F0} ms · " +
                                  $"带标记 {markerCount}/{Math.Max(1, okCount)} · 超 40 字 {overLen}/{Math.Max(1, okCount)}");
                Console.WriteLine();
            }

            return 0;
        }
    }
}
