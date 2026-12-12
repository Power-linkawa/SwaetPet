using System;
using System.IO;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// 【你的面板】—— 用户 2026-12-12 第 3 条：她要知道面板上都有什么，
    /// 他问起时不能只会说「不知道」。
    /// </summary>
    internal static class PanelTests
    {
        private static int pass;
        private static int fail;

        private static void Check(string name, bool ok, string detail = "")
        {
            Console.WriteLine($"{(ok ? "  [OK]  " : "  [FAIL]")} {name}{(detail.Length > 0 ? "  -> " + detail : "")}");

            if (ok)
                pass++;
            else
                fail++;
        }

        private static string? FindSourceDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);

            for (int i = 0; i < 8 && dir != null; i++)
            {
                string probe = Path.Combine(dir.FullName, "SwaetPet", "SwaetBrain.cs");

                if (File.Exists(probe))
                    return Path.Combine(dir.FullName, "SwaetPet");

                dir = dir.Parent;
            }

            return null;
        }

        public static (int Pass, int Fail) Run()
        {
            pass = 0;
            fail = 0;

            Console.WriteLine();
            Console.WriteLine("[面板] 她得知道自己面板上有什么");

            Check("面板：版本和 csproj 一致", SwaetPanelFacts.Version == "0.7.2", SwaetPanelFacts.Version);

            var cfg = new SwaetConfig();
            string block = SwaetPanelFacts.BuildPromptBlock(null, cfg, isOpen: true, settingsOpen: false, musicTitle: null, playing: false);

            Check("面板：块里有分区 + 当前值",
                  block.Contains("【你的面板】") && block.Contains("版本 v0.7.2")
                  && block.Contains("在线状态 未连接") && block.Contains("心情「")
                  && block.Contains("吸附在右侧") && block.Contains("播放器没在放"),
                  block.Length + " 字");

            Check("面板：问到面板时才展开设置七类",
                  !block.Contains("设置分七类")
                  && SwaetPanelFacts.BuildPromptBlock("你面板上那个 CD 是干嘛的", cfg, true, false, null, false).Contains("设置分七类"));

            Check("面板：播放器在放歌时能报出歌名",
                  SwaetPanelFacts.BuildPromptBlock(null, cfg, true, false, "测试曲", true).Contains("播放器里放着《测试曲》（正在放）"));

            Check("面板：不写机制词 / 不报好感度数字",
                  !block.Contains("权重") && !block.Contains("阈值") && !block.Contains("门槛")
                  && !block.Contains("记忆块") && !block.Contains("系统提示")
                  && !block.Contains("好感度 200") && !block.Contains("摸头需要"),
                  block.Replace("\n", " / "));

            Check("面板：在线胶囊三种状态和侧边栏一致",
                  SwaetPanelFacts.OnlineText(new SwaetConfig { Enabled = false }) == "OFFLINE"
                  && SwaetPanelFacts.OnlineText(new SwaetConfig { ApiKey = "" }) == "未连接"
                  && SwaetPanelFacts.OnlineText(new SwaetConfig { ApiKey = "sk-test" }) == "ONLINE");

            Check("面板：关键词只在问面板时才命中",
                  SwaetPanelFacts.LooksLikePanelQuestion("你面板上这个是干嘛的")
                  && SwaetPanelFacts.LooksLikePanelQuestion("为什么显示未连接")
                  && !SwaetPanelFacts.LooksLikePanelQuestion("今天吃什么")
                  && !SwaetPanelFacts.LooksLikePanelQuestion(null));

            string? src = FindSourceDir();

            if (src == null)
            {
                Check("面板：源码级接线（找不到源码目录）", false);
            }
            else
            {
                string brain = File.ReadAllText(Path.Combine(src, "SwaetBrain.cs"));
                string sidebar = File.ReadAllText(Path.Combine(src, "SwaetSidebar.cs"));

                Check("面板：真的接进了 BuildMemoryBlock",
                      brain.Contains("add(\"你的面板\", SwaetPanelFacts.BuildPromptBlock(currentText)"),
                      "SwaetBrain.BuildMemoryBlock");

                Check("面板：版本胶囊和常量同源",
                      sidebar.Contains("\"v\" + SwaetPanelFacts.Version") && !sidebar.Contains("\"v0.7.2\""),
                      "SwaetSidebar 顶栏");
            }

            return (pass, fail);
        }
    }
}
