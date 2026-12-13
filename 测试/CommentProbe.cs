using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Platform;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// 打图评价 / 被摸的**真模型**探针（2026-11-21）。
    ///
    /// 用途：验证用户四点里的第 2、3、4 条 ——
    ///   • 结算评价有没有把 acc / 连 / miss 挨个念一遍；
    ///   • 会不会说「你该收 / 能收」；
    ///   • 被摸时是不是还只会念固定台词、有没有接住刚才聊的事。
    ///
    /// 用真机 config + memory 的**只读副本**，走和 <see cref="SwaetBrain.Comment"/> 一样的拼装
    /// （BuildSystem + BuildMemoryBlock + Continuity + SnapshotForRequest），只调一次接口。
    ///
    /// 用法：<c>SwaetTest.exe comment finish|pet [次数]</c>
    /// </summary>
    internal static class CommentProbe
    {
        private const string live_dir = @"F:\osu-lazer\swaet";

        public static async Task<int> Run(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            string kind = args.Length > 1 && !string.IsNullOrWhiteSpace(args[1]) ? args[1] : "finish";
            int times = args.Length > 2 && int.TryParse(args[2], out int n) ? Math.Clamp(n, 1, 6) : 3;

            string root = Path.Combine(Path.GetTempPath(), "swaet_comment_" + Guid.NewGuid().ToString("N")[..6]);
            string copyDir = Path.Combine(root, "swaet");
            Directory.CreateDirectory(copyDir);

            foreach (string f in new[] { "config.json", "memory.json" })
            {
                string src = Path.Combine(live_dir, f);

                if (File.Exists(src))
                    File.Copy(src, Path.Combine(copyDir, f), true);
            }

            var config = SwaetConfig.Load(new NativeStorage(root));
            SwaetMemory.MaxMessages = Math.Max(0, config?.MemoryRounds ?? 12) * 2;
            var memory = SwaetMemory.Load(root);

            if (config == null || memory == null || string.IsNullOrWhiteSpace(config.ApiKey))
            {
                Console.WriteLine("读不到配置 / 没有 API Key");
                return 1;
            }

            var client = new DeepSeekClient(config);

            for (int i = 0; i < times; i++)
            {
                var scene = kind switch
                {
                    "pet" => new SwaetScene { Type = "pet", Part = "肩膀", Count = 3 + i },
                    // ★ 2026-12-13：干净局（抓准）—— 验证她会不会只说「双押多」，
                    //   以及有没有真的用「接下来这段」的区域键型。
                    "aim" => new SwaetScene
                    {
                        Type = "aim",
                        Song = "mustie=DC - Merry Snowy Fantasy feat. Hanon",
                        Difficulty = "HowToPlayLN's Shiawase",
                        Stars = 4.25,
                        Combo = 620,
                        Acc = 99.12,
                        Miss = 0,
                        HasJudged = true,
                        SegmentLine = "现在这段：强切 Handstream，手型容易卡",
                        UpcomingLine = "接下来这段：纵连 Longjacks，手指耐力吃紧",
                    },
                    // ★ 2026-12-13：休息段 —— 验证她是不是聊日常，而不是评成绩 / 报键型。
                    "rest" => new SwaetScene
                    {
                        Type = "rest",
                        Song = "mustie=DC - Merry Snowy Fantasy feat. Hanon",
                        Difficulty = "HowToPlayLN's Shiawase",
                        Stars = 4.25,
                        Combo = 210,
                        Acc = 98.4,
                        Miss = 0,
                        HasJudged = true,
                    },
                    _ => new SwaetScene
                    {
                        Type = "finish",
                        Song = "mustie=DC - Merry Snowy Fantasy feat. Hanon",
                        Difficulty = "HowToPlayLN's Shiawase",
                        Stars = 4.25,
                        MaxCombo = 3466,
                        Combo = 3466,
                        Acc = 98.09,
                        Miss = 0,
                        FullCombo = true,
                        Rank = "S",
                        Score = 1_234_567,
                        OnResults = true,
                    },
                };

                string user = Persona.BuildScene(scene);
                string system = Persona.BuildSystem(config.Favor, config.ExtraPersona,
                                                    SwaetBrain.BuildMemoryBlock(memory, user, proactive: true),
                                                    commentMode: true);

                string continuity = SwaetContinuity.BuildBlock(memory);

                if (continuity.Length > 0)
                    system += "\n\n" + continuity;

                var history = memory.SnapshotForRequest(16);

                int maxTokens = scene.Type == "finish" ? 600 : 400;
                bool thinking = scene.Type is "finish" or "start" or "section" or "accrise";

                var reply = await client.AskAsync(system, history, user, CancellationToken.None, 0.9,
                                                  null, "评论探针", maxTokens, thinking).ConfigureAwait(false);

                string text = reply?.Text ?? "";
                int retries = 0;

                // 模拟线上闸门：禁句 / 比喻解说 / 念两类数据 → 各重说一次（和 SwaetBrain.Comment 一致）。
                if (SwaetToneGate.FindForbidden(text) is { } bannedFirst)
                {
                    retries++;
                    var again = await client.AskAsync(system + "\n\n" + SwaetToneGate.ForbiddenWarning(bannedFirst),
                                                      history, user, CancellationToken.None, 0.9,
                                                      null, "评论探针·禁句重说", maxTokens, thinking).ConfigureAwait(false);

                    if (again != null && !string.IsNullOrWhiteSpace(again.Text))
                        text = again.Text;
                }

                if (SwaetToneGate.FindCliche(text) is { } clicheFirst)
                {
                    retries++;
                    var again = await client.AskAsync(system + "\n\n" + SwaetToneGate.ClicheWarning(clicheFirst),
                                                      history, user, CancellationToken.None, 0.9,
                                                      null, "评论探针·说事实", maxTokens, thinking).ConfigureAwait(false);

                    if (again != null && !string.IsNullOrWhiteSpace(again.Text))
                        text = again.Text;
                }

                if (SwaetToneGate.CountMetrics(text) >= 2)
                {
                    retries++;
                    var again = await client.AskAsync(system + "\n\n" + SwaetToneGate.ReciteWarning(),
                                                      history, user, CancellationToken.None, 0.9,
                                                      null, "评论探针·别念成绩", maxTokens, thinking).ConfigureAwait(false);

                    if (again != null && !string.IsNullOrWhiteSpace(again.Text))
                        text = again.Text;
                }

                var metrics = SwaetToneGate.Metrics(text);
                string? banned = SwaetToneGate.FindForbidden(text);
                string? cliche = SwaetToneGate.FindCliche(text);

                Console.WriteLine($"---- #{i + 1} [{kind}] ----");
                Console.WriteLine(text);
                Console.WriteLine($"[检查] 字数={text.Length} · 数据类别={metrics.Count}（{string.Join("/", metrics)}）"
                                  + $" · 禁句={(banned ?? "无")} · 比喻/解说={(cliche ?? "无")} · 重说={retries} 次");
                Console.WriteLine();
            }

            return 0;
        }
    }
}
