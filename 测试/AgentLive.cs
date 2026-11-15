using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// 真机联调：不启动 osu!，直接跑**她自己的工具循环**（真实模型 + 真实搜索），
    /// 看她是自己决定查、查到什么、最后怎么组织答案。
    ///
    /// 用法：<c>SwaetTest.exe agent "最近 osu! lazer 有什么更新"</c>
    /// 只读游戏配置，不写任何文件。
    /// </summary>
    internal static class AgentLive
    {
        private const string config_path = @"F:\osu-lazer\swaet\config.json";

        public static async Task<int> Run(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            string question = args.Length > 1 && !string.IsNullOrWhiteSpace(args[1])
                ? args[1]
                : "最近 osu!lazer 有什么更新？";

            var cfg = new SwaetConfig();
            string key = "";

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(config_path));
                var root = doc.RootElement;

                string Get(string name, string fallback = "")
                    => root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String
                        ? e.GetString() ?? fallback
                        : fallback;

                key = Get("ApiKey");
                cfg.ApiBaseUrl = Get("ApiBaseUrl", "https://api.deepseek.com/chat/completions");
                cfg.ApiKey = key;
                cfg.Model = Get("Model", "deepseek-flash");
                cfg.CustomModel = Get("CustomModel");
                cfg.MaxTokens = 600;
                cfg.ChatTemperature = 0.8;
                cfg.ThinkingLevel = "关闭";
                cfg.WebSearchEnabled = true;
                cfg.WebSearchProvider = Get("WebSearchProvider", "deepseek");
                cfg.WebSearchApiKey = Get("WebSearchApiKey");
                cfg.WebSearchEndpoint = Get("WebSearchEndpoint");
                cfg.WebSearchMaxResults = 5;
                cfg.AgentMaxToolRounds = 4;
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

            var client = new DeepSeekClient(cfg);

            var toolbox = new SwaetToolbox(cfg, null, question, (memory, query, token) =>
            {
                // 离线联调没有 osu! 实例，本地资料只给一个最小占位；主要验证联网 + 网页。
                if (query.Contains("账号", StringComparison.Ordinal))
                    return Task.FromResult("【本地资料·账号】pp 12345 / 全球排名 #9999 / 4K 模式。");

                return Task.FromResult("");
            });

            Console.WriteLine($"问题：{question}");
            Console.WriteLine($"模型：{cfg.EffectiveModel} · 搜索后端：{cfg.WebSearchProvider}");
            Console.WriteLine("---- 她自己的工具循环 ----");

            var turn = await SwaetAgent.RunAsync(
                Persona.BuildSystem(500, ""),
                new List<ChatMessage>(),
                Persona.BuildChatUser(question, recommend: false, gameData: false),
                (sys, msgs, ct, mt, think) => client.AskAsync(sys, msgs, "", ct, 0.8, null,
                                                              "live-agent", mt, think, appendUser: false),
                toolbox.RunAsync,
                CancellationToken.None,
                maxRounds: 4,
                fallbackQuery: null,
                finalMaxTokens: 600);

            Console.WriteLine(turn.Trace.ToString());

            if (turn.Reply == null)
            {
                Console.WriteLine("接口失败：没有回答。");
                return 1;
            }

            Console.WriteLine($"---- 结果：{turn.Rounds} 次模型调用 · 搜索 {turn.Searches.Count} 次 · "
                              + $"网页 {turn.Fetches.Count} 次 · 本地 {turn.LocalQueries.Count} 次 ----");
            Console.WriteLine(turn.Reply.Text);
            return 0;
        }
    }
}
