using System;
using System.IO;
using System.Linq;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// <see cref="MapDifficulty"/> 的对照测试 —— 用**用户真机上那张图**
    /// （Alstroemeria Records - Bad Apple!! feat. nomico (REBIRTHED Original Vocal) [Lunatic Reflection]）
    /// 走一遍完整链路，看每一项是不是和真机卡片一样。
    ///
    /// 期望值来自两头，互相印证：
    ///   1. 原版 JS（`测试\sunny_ref\dump_ref.mjs` 跑同一份 .osu 原文的输出，
    ///      见 `run_pipeline.mjs` 复现的整条 Mixed 管线）；
    ///   2. 用户 2026-10-02 的截图：大数字 `3.86`、`LN%: 7.9%`、`Keys: 4`、
    ///      右上 `Reform 4 low` + `{AZUSA} ESTIMATE DIFFICULTY(3.52)`、第二行 `< LN 5 mid`、左下 `RC`。
    /// </summary>
    internal static class MapCheck
    {
        public const string RealChartName = "badapple_REBIRTHED_LunaticReflection.osu";

        /// <summary>从可执行文件所在目录往上找 <c>sunny_ref\real</c>。</summary>
        private static string findRealDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);

            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, "sunny_ref", "real");

                if (Directory.Exists(candidate))
                    return candidate;

                dir = dir.Parent;
            }

            return Path.Combine(AppContext.BaseDirectory, "sunny_ref", "real");
        }

        public static bool Available => File.Exists(Path.Combine(findRealDir(), RealChartName));

        /// <summary>真机那张图的难度报告（读不到就返回 null + 原因）。</summary>
        public static (MapDifficultyReport? Report, string Error) RunReal()
        {
            try
            {
                string path = Path.Combine(findRealDir(), RealChartName);

                if (!File.Exists(path))
                    return (null, "找不到 " + path);

                string text = File.ReadAllText(path);
                var report = MapDifficulty.Compute(text, "Alstroemeria Records - Bad Apple!! feat. nomico (REBIRTHED Original Vocal) [Lunatic Reflection]",
                                                   4, 8.5, null, "Rice（米） + chordstream（胶囊） + speed（速） + stamina（切） + tech（技）",
                                                   "real-chart-key");

                return (report, report == null ? "计算返回 null" : "");
            }
            catch (Exception e)
            {
                return (null, e.GetType().Name + " - " + e.Message);
            }
        }

        /// <summary>
        /// 把 <c>sunny_ref</c> 下所有谱面都过一遍难度报告，打成一张表（人工核对用，不断言）。
        /// 用法：<c>SwaetTest.exe map</c>
        /// </summary>
        public static void DumpAll()
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            var dirs = new[] { Path.Combine(findRefDir(), "charts"), findRealDir() };

            foreach (string dir in dirs)
            {
                if (!Directory.Exists(dir))
                    continue;

                foreach (string path in Directory.GetFiles(dir, "*.osu").OrderBy(p => p))
                {
                    string name = Path.GetFileName(path);
                    string text = File.ReadAllText(path);
                    var rep = MapDifficulty.Compute(text, name, 4, 8, null, "");

                    if (rep == null)
                    {
                        Console.WriteLine($"{name,-44} （算不出来）");
                        continue;
                    }

                    Console.WriteLine($"{name,-44} rework {rep.SunnyStar,7:F3}  LN% {rep.SunnyLnRatio * 100,5:F1}  "
                                      + $"米 {rep.RcLabel,-22}（{rep.RcSource,-4} 估 {rep.Numeric?.ToString("F2") ?? "-",-6}）  "
                                      + $"面 {rep.LnLabel ?? "-",-12}  {string.Join("/", rep.TypePercentages.Select(k => $"{k.Key} {k.Value:F0}%"))}");

                    if (rep.PatternDetail.Length > 0)
                        Console.WriteLine($"{"",-44} 键型 {rep.PatternDetail}");

                    if (rep.RcNote.Length > 0)
                        Console.WriteLine($"{"",-44} ⚠️ {rep.RcNote}");
                }
            }
        }

        /// <summary>从可执行文件所在目录往上找 <c>sunny_ref</c>。</summary>
        private static string findRefDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);

            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, "sunny_ref");

                if (Directory.Exists(candidate))
                    return candidate;

                dir = dir.Parent;
            }

            return Path.Combine(AppContext.BaseDirectory, "sunny_ref");
        }
    }
}
