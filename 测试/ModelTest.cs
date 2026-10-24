using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// 用真实 Key 直接试某个模型名能否调通 —— **不需要开游戏**。
    ///
    /// 用法：
    ///   SwaetTest.exe model                      → 把候选模型全试一遍
    ///   SwaetTest.exe model deepseek-flash       → 只试这一个
    ///   SwaetTest.exe model deepseek-flash off   → 试这个，并且关掉思考模式
    ///
    /// Key / 接口地址从游戏的真实配置（F:\osu-lazer\swaet\config.json）里读，
    /// 不会写入任何文件。
    /// </summary>
    internal static class ModelTest
    {
        private const string config_path = @"F:\osu-lazer\swaet\config.json";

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
                Console.WriteLine("配置里没有 API Key，先在游戏设置里填一个");
                return 1;
            }

            Console.WriteLine($"接口地址: {url}");
            Console.WriteLine($"API Key : {key[..Math.Min(8, key.Length)]}…（长度 {key.Length}）");
            Console.WriteLine();

            // 要试的模型：命令行给了就只试它，否则试一遍候选
            var targets = new (string Model, bool DisableThinking)[]
            {
                args.Length > 1
                    ? (args[1], args.Length > 2 && args[2].Equals("off", StringComparison.OrdinalIgnoreCase))
                    : ("deepseek-flash", false),
            };

            if (args.Length <= 1)
            {
                targets = new (string, bool)[]
                {
                    ("deepseek-flash", false),
                    ("deepseek-flash", true),   // 关掉思考
                    ("deepseek-v4-pro", false),
                    ("deepseek-chat", false),
                    ("deepseek-reasoner", false),
                };
            }

            int ok = 0, bad = 0;

            foreach (var (model, disableThinking) in targets)
            {
                var cfg = new SwaetConfig
                {
                    ApiBaseUrl = url,
                    ApiKey = key,
                    Model = model,
                    MaxTokens = 200,
                    Temperature = 1.3,
                    DisableThinking = disableThinking,
                };

                string label = $"{model}{(disableThinking ? "  · 思考已关" : "")}";
                Console.Write($"── {label,-40} ");

                var client = new DeepSeekClient(cfg);
                var sw = System.Diagnostics.Stopwatch.StartNew();

                try
                {
                    var reply = await client.AskAsync(
                        "你叫 swaet，是 osu!lazer 里的桌宠。回答必须很短。",
                        "（主人正在打一张 4K 5.2 星的图）随便说一句，不超过 20 字。",
                        CancellationToken.None);

                    sw.Stop();

                    if (reply == null || string.IsNullOrWhiteSpace(reply.Text))
                    {
                        Console.WriteLine($"✗ 失败（{sw.ElapsedMilliseconds} ms，返回空 —— 看上一行的错误日志）");
                        bad++;
                    }
                    else
                    {
                        Console.WriteLine($"✓ {sw.ElapsedMilliseconds,6} ms  「{reply.Text}」");
                        ok++;
                    }
                }
                catch (Exception e)
                {
                    sw.Stop();
                    Console.WriteLine($"✗ 异常：{e.GetType().Name} {e.Message}");
                    bad++;
                }
            }

            Console.WriteLine();
            Console.WriteLine($"================ 可用 {ok} 个，失败 {bad} 个 ================");
            return bad == 0 ? 0 : 1;
        }
    }
}
