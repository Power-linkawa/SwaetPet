using System;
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
    /// 排错用：把真机 memory.json 里的**按天话题日记**和她这一轮会收到的日记块打出来。
    ///
    /// 用法：<c>SwaetTest.exe diary ["他还记不记得上周那个哲学问题"]</c>
    /// 只读：先把 memory.json 复制到临时目录再加载，**不碰游戏正在用的文件**。
    /// </summary>
    internal static class DiaryDump
    {
        private const string live_dir = @"F:\osu-lazer\swaet";

        public static async Task<int> Run(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            string query = args.Length > 1 && !string.IsNullOrWhiteSpace(args[1]) && !args[1].StartsWith("--", StringComparison.Ordinal)
                ? args[1]
                : "你还记得之前和你聊的那个哲学问题吗";

            string root = Path.Combine(Path.GetTempPath(), "swaet_diary_" + Guid.NewGuid().ToString("N")[..6]);
            string copyDir = Path.Combine(root, "swaet");
            Directory.CreateDirectory(copyDir);

            foreach (string f in new[] { "config.json", "memory.json" })
            {
                string src = Path.Combine(live_dir, f);

                if (File.Exists(src))
                    File.Copy(src, Path.Combine(copyDir, f), true);
            }

            var config = SwaetConfig.Load(new NativeStorage(root));

            // 和线上一致：记忆上限由设置决定；不设的话会用默认 24，误把旧聊天裁掉。
            SwaetMemory.MaxMessages = Math.Max(0, config?.MemoryRounds ?? 12) * 2;

            var memory = SwaetMemory.Load(root);

            if (memory == null)
            {
                Console.WriteLine("读不到记忆");
                return 1;
            }

            Console.WriteLine($"问题：{query}");
            Console.WriteLine($"日记天数：{memory.DayLog.Count} · 短期历史：{memory.History.Count} 条");
            Console.WriteLine();

            foreach (var kv in memory.DayLog.OrderBy(k => k.Key))
            {
                Console.WriteLine($"[{kv.Key}] {kv.Value.Count} 条");

                foreach (string line in kv.Value)
                    Console.WriteLine("  - " + line);
            }

            Console.WriteLine();
            Console.WriteLine("---- 这一轮会带上的日记块 ----");
            bool full = SwaetTopicDiary.LooksLikeRecallQuestion(query);
            string block = SwaetTopicDiary.BuildBlock(memory, query, full);
            Console.WriteLine(string.IsNullOrWhiteSpace(block) ? "（空）" : block);

            Console.WriteLine();
            Console.WriteLine("---- BuildMemoryBlock 里有没有它 ----");
            string sys = SwaetBrain.BuildMemoryBlock(memory, query);
            Console.WriteLine(sys.Contains("以前聊过的事") || sys.Contains("这两天聊过的事")
                ? "有（已进 system）"
                : "没有（被预算丢掉了，或日记为空）");

            // --ask：真的问一次模型，看她会不会用日记回答（花一次接口）。
            if (args.Any(a => a == "--ask"))
            {
                if (string.IsNullOrWhiteSpace(config?.ApiKey))
                {
                    Console.WriteLine("配置里没有 API Key，跳过 --ask");
                    return 1;
                }

                Console.WriteLine();
                Console.WriteLine("---- 真模型回答（--ask）----");

                var client = new DeepSeekClient(config);
                string system = Persona.BuildSystem(config.Favor, config.ExtraPersona, sys);

                var reply = await client.AskAsync(system, Array.Empty<ChatMessage>(), query,
                                                  CancellationToken.None, config.ChatTemperature,
                                                  null, "日记联调", 300, false, appendUser: true)
                                        .ConfigureAwait(false);

                Console.WriteLine(reply?.Text ?? "（接口失败 / 没回答）");
            }

            return 0;
        }
    }
}
