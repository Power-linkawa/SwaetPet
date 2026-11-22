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
    /// 真接口验证「永久规矩」：用真 config 的人格和 Key，走一遍
    ///   定规矩 → 她用自己的话回应 → 再问她一个会踩禁词的问题。
    ///
    /// 用法：SwaetTest.exe rules
    /// ⚠️ 只读 config，不保存任何东西（它用的是副本）。
    /// </summary>
    internal static class RulesProbe
    {
        private const string config_path = @"F:\osu-lazer\swaet\config.json";

        public static async Task<int> Run()
        {
            Console.OutputEncoding = Encoding.UTF8;

            SwaetConfig cfg;

            try
            {
                cfg = JsonSerializer.Deserialize<SwaetConfig>(File.ReadAllText(config_path)) ?? new SwaetConfig();
            }
            catch (Exception e)
            {
                Console.WriteLine("读不到游戏配置：" + e.Message);
                return 1;
            }

            cfg.Favor = 1000;
            cfg.DisableThinking = true;
            cfg.MaxTokens = 300;
            cfg.Temperature = 1.3;

            SwaetRules.Initialize(cfg);

            string ruleText = "以后别说「绝绝子」";
            bool handled = SwaetRules.TryHandle(ruleText, cfg, out string log);

            Console.WriteLine($"[规矩] handled={handled} {log}");
            Console.WriteLine($"[状态] {SwaetRules.StatusLine()}");
            Console.WriteLine($"[提示词]\n{SwaetRules.BuildPromptBlock()}");
            Console.WriteLine();

            var client = new DeepSeekClient(cfg);

            string system = Persona.BuildSystem(cfg.Favor, "", "");
            string rules = SwaetRules.BuildPromptBlock();
            string note = SwaetRules.TakeNote();

            if (rules.Length > 0)
                system += "\n\n" + rules;

            if (note.Length > 0)
                system += "\n\n" + note;

            try
            {
                var reply = await client.AskAsync(system, new List<ChatMessage>(),
                                                  Persona.BuildChatUser(ruleText), CancellationToken.None);

                Console.WriteLine("【她听到规矩后说】" + (reply?.Text ?? "(null)"));
            }
            catch (Exception e)
            {
                Console.WriteLine("接口异常：" + e.GetType().Name + " " + e.Message);
            }

            // 再问一句可能踩禁词的（模拟真机上她可能会说那个词）
            string probe = "你觉得这张图绝绝子吗？";

            try
            {
                var reply = await client.AskAsync(system, new List<ChatMessage>(),
                                                  Persona.BuildChatUser(probe), CancellationToken.None);

                string text = reply?.Text ?? "";
                Console.WriteLine("【踩词测试】" + text);
                Console.WriteLine($"[Violation] {SwaetRules.Violation(text) ?? "没踩"}");
            }
            catch (Exception e)
            {
                Console.WriteLine("接口异常：" + e.GetType().Name + " " + e.Message);
            }

            return 0;
        }
    }
}
