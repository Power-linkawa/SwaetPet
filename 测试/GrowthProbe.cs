using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using osu.Framework.Platform;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// **成长系统探针**：用真机 config / memory 的只读副本，走一遍
    /// 「整理素材 → 真接口回顾 → 解析 → 写进成长档 → 看 system 里长成什么样」。
    ///
    /// 只写临时目录，绝不碰 `F:\osu-lazer\swaet\growth.json`。
    /// 用法：<c>SwaetTest.exe growth</c>（加 <c>--dry</c> 只打印素材，不调接口）
    /// </summary>
    internal static class GrowthProbe
    {
        private const string live_dir = @"F:\osu-lazer\swaet";

        public static async System.Threading.Tasks.Task<int> Run(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            bool dry = Array.IndexOf(args, "--dry") >= 0;

            string root = Path.Combine(Path.GetTempPath(), "swaet_growth_" + Guid.NewGuid().ToString("N")[..6]);
            string copyDir = Path.Combine(root, "swaet");
            Directory.CreateDirectory(copyDir);

            foreach (string f in new[] { "config.json", "memory.json" })
            {
                string src = Path.Combine(live_dir, f);

                if (File.Exists(src))
                    File.Copy(src, Path.Combine(copyDir, f), true);
            }

            var config = SwaetConfig.Load(new NativeStorage(root));
            var memory = SwaetMemory.Load(root);

            if (config == null || memory == null)
            {
                Console.WriteLine("读不到配置/记忆");
                return 1;
            }

            SwaetGrowth.Initialize(copyDir);

            string material = SwaetGrowth.BuildMaterial(memory, config);

            Console.WriteLine($"素材：{material.Length} 字");
            Console.WriteLine("—— 素材开头 ——");
            Console.WriteLine(material[..Math.Min(700, material.Length)]);
            Console.WriteLine("—— 素材结束 ——");

            if (dry)
            {
                Console.WriteLine("（--dry：不调接口）");
                return 0;
            }

            Console.WriteLine($"配置：key {config.ApiKey.Length} 字 / model={config.Model} / 支持思考={config.ThinkingSupported}");

            string? raw = await SwaetGrowth.AskAsync(config, material);

            if (string.IsNullOrWhiteSpace(raw))
            {
                Console.WriteLine("接口没有返回");
                return 1;
            }

            Console.WriteLine();
            Console.WriteLine("—— 她回来的是 ——");
            Console.WriteLine(raw.Trim());
            Console.WriteLine();

            var review = SwaetGrowth.Parse(raw);

            Console.WriteLine($"解析：self={review.Self.Length} 字 / like={review.Likes.Count} / dislike={review.Dislikes.Count} "
                              + $"/ trait={review.Traits.Count} / diary={review.Diary.Length} 字 / tell={review.Tell.Length} 字");

            if (review.IsEmpty)
            {
                Console.WriteLine("⚠️ 一条都没解析出来 —— 提示词要调");
                return 1;
            }

            SwaetGrowth.Apply(review, DateTime.Now);

            Console.WriteLine();
            Console.WriteLine("—— 写进 system 的那一段 ——");
            Console.WriteLine(SwaetGrowth.BuildPromptBlock());
            Console.WriteLine($"状态：{SwaetGrowth.StatusLine()}");

            return 0;
        }
    }
}
