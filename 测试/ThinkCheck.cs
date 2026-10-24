using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// 思考强度自检（真接口）：四档各打一次，验证
    ///   ① 档位 → thinking.type 的映射真的发出去了（日志里能看到）；
    ///   ② 「深入」确实多留了 max_tokens；
    ///   ③ 四档都能拿到正文（不会因为思维链吃掉额度而空正文）。
    ///
    /// 用法：<c>SwaetTest.exe think [模型]</c>
    /// </summary>
    internal static class ThinkCheck
    {
        private const string config_path = @"F:\osu-lazer\swaet\config.json";

        public static async Task<int> Run(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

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

            string model = args.Length > 1 ? args[1] : "deepseek-flash";

            string system = "你是一只嘴硬的桌宠，回复不超过 30 字。";
            string user = "主人问：这张 6.3 星的纯 LN 图，他面段位 7、刚断三次连击，还该继续打吗？";

            int ok = 0;

            foreach (string level in new[] { "关闭", "自适应", "标准", "深入" })
            {
                var cfg = new SwaetConfig
                {
                    ApiBaseUrl = url,
                    ApiKey = key,
                    Model = model,
                    MaxTokens = 300,
                    Temperature = 1.0,
                    ThinkingLevel = level,
                };

                var client = new DeepSeekClient(cfg);
                var sw = Stopwatch.StartNew();
                SwaetReply? reply;

                try
                {
                    reply = await client.AskAsync(system, user, CancellationToken.None);
                }
                catch (Exception e)
                {
                    Console.WriteLine($"[{level}] 请求失败：{e.GetType().Name} {e.Message}");
                    continue;
                }

                sw.Stop();

                bool hasText = reply != null && !string.IsNullOrWhiteSpace(reply.Text);
                Console.WriteLine($"\n[{level}] thinking={cfg.ThinkingApiMode} " +
                                  $"max_tokens={cfg.EffectiveMaxTokens} 用时={sw.ElapsedMilliseconds}ms " +
                                  $"{(hasText ? "正文" + reply!.Text.Length + "字" : "✗ 空正文")}");
                Console.WriteLine($"        她说：{reply?.Text}");

                if (hasText)
                    ok++;
            }

            Console.WriteLine($"\n四档里成功 {ok} / 4");

            return ok == 4 ? 0 : 1;
        }
    }
}
