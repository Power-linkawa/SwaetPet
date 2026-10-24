using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// Sunny 移植件（<c>SwaetPet/SunnyDiff.cs</c>）的对照测试。
    ///
    /// 基准是**原版 JS** 跑出来的（`测试\sunny_ref\sunny_reference.json`，
    /// 由 `run_sunny.mjs` + Node 生成；两边吃的是 `测试\sunny_ref\charts\*.osu` 同一批合成谱面）。
    /// 这里只读那个 JSON，**不需要 Node** —— 所以它也能进日常回归。
    /// </summary>
    internal static class SunnyCheck
    {
        /// <summary>从可执行文件所在目录往上找 <c>sunny_ref</c>（不写死层数，换输出路径也不会失效）。</summary>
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

        private static string refDir => findRefDir();

        private static string chartsDir => Path.Combine(refDir, "charts");

        private static string referenceFile => Path.Combine(refDir, "sunny_reference.json");

        public static bool Available => File.Exists(referenceFile) && Directory.Exists(chartsDir);

        /// <summary>全部图谱跑一遍，返回 (最大绝对误差, 最大 lnRatio 误差, 对比张数, 明细)。</summary>
        public static (double MaxStarDelta, double MaxLnDelta, int Count, string Detail) Compare(bool verbose)
        {
            if (!Available)
                return (-1, -1, 0, "找不到参考数据（测试\\sunny_ref）");

            using var doc = JsonDocument.Parse(File.ReadAllText(referenceFile));

            double maxStar = 0;
            double maxLn = 0;
            int count = 0;
            var detail = new System.Text.StringBuilder();

            foreach (var entry in doc.RootElement.EnumerateArray())
            {
                string file = entry.GetProperty("file").GetString() ?? "";

                if (entry.TryGetProperty("error", out var err))
                {
                    detail.Append($"\n  {file}: 参考侧报错 {err.GetString()}");
                    continue;
                }

                double expectedStar = entry.GetProperty("star").GetDouble();
                double expectedLn = entry.GetProperty("lnRatio").GetDouble();
                int expectedColumns = entry.GetProperty("columns").GetInt32();

                string path = Path.Combine(chartsDir, file);

                if (!File.Exists(path))
                    continue;

                var parsed = ParseChart(path);

                if (parsed == null)
                {
                    detail.Append($"\n  {file}: 解析失败");
                    continue;
                }

                var (keys, od, notes) = parsed.Value;
                var mine = SunnyDiff.Calculate(notes, keys, od);

                if (mine == null)
                {
                    detail.Append($"\n  {file}: 我方算失败");
                    continue;
                }

                double starDelta = Math.Abs(mine.Value.Star - expectedStar);
                double lnDelta = Math.Abs(mine.Value.LnRatio - expectedLn);

                maxStar = Math.Max(maxStar, starDelta);
                maxLn = Math.Max(maxLn, lnDelta);
                count++;

                if (verbose)
                {
                    detail.Append($"\n  {file,-22} 键数 {keys,2}（参考 {expectedColumns,2}）  "
                                  + $"我 {mine.Value.Star:F9} / 参考 {expectedStar:F9}  Δ={starDelta:E2}  "
                                  + $"ln 我 {mine.Value.LnRatio:F6} / 参考 {expectedLn:F6}");
                }
            }

            return (maxStar, maxLn, count, detail.ToString());
        }

        public static int Run(string[] args)
        {
            Console.WriteLine("=== Sunny 移植件 vs 原版 JS（12 张合成谱面）===");

            if (!Available)
            {
                Console.WriteLine("  找不到 测试\\sunny_ref\\sunny_reference.json —— 先跑：");
                Console.WriteLine("    node 测试\\sunny_ref\\gen_charts.mjs && node 测试\\sunny_ref\\run_sunny.mjs");
                return 1;
            }

            var (maxStar, maxLn, count, detail) = Compare(verbose: true);
            Console.WriteLine(detail);
            Console.WriteLine();
            Console.WriteLine($"  对比 {count} 张：star 最大误差 {maxStar:E3}，lnRatio 最大误差 {maxLn:E3}");

            bool ok = count > 0 && maxStar < 1e-9 && maxLn < 1e-9;
            Console.WriteLine(ok ? "  ✓ 完全一致" : "  ✗ 有偏差");
            return ok ? 0 : 1;
        }

        /// <summary>把一张 mania .osu 读成（键数, OD, 音符）。只认我们生成的那种简单格式。</summary>
        private static (int Keys, double Od, List<SunnyDiff.Note> Notes)? ParseChart(string path)
        {
            int keys = 4;
            double od = 8;
            bool inHitObjects = false;
            var notes = new List<SunnyDiff.Note>();

            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();

                if (line.StartsWith("["))
                {
                    inHitObjects = line.Equals("[HitObjects]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (!inHitObjects)
                {
                    if (line.StartsWith("CircleSize", StringComparison.OrdinalIgnoreCase))
                        keys = (int)Math.Round(double.Parse(line.Split(':')[1], CultureInfo.InvariantCulture));

                    if (line.StartsWith("OverallDifficulty", StringComparison.OrdinalIgnoreCase))
                        od = double.Parse(line.Split(':')[1], CultureInfo.InvariantCulture);

                    continue;
                }

                if (line.Length == 0)
                    continue;

                string[] parts = line.Split(',');

                if (parts.Length < 4)
                    continue;

                int x = int.Parse(parts[0], CultureInfo.InvariantCulture);
                int type = int.Parse(parts[3], CultureInfo.InvariantCulture);
                double time = double.Parse(parts[2], CultureInfo.InvariantCulture);

                int col = (int)Math.Truncate(x / 512.0 * keys);
                col = Math.Clamp(col, 0, keys - 1);

                double end = -1;

                if ((type & 128) != 0 && parts.Length >= 6 && parts[5].Contains(':'))
                    end = double.Parse(parts[5].Split(':')[0], CultureInfo.InvariantCulture);

                notes.Add(new SunnyDiff.Note(col, time, end));
            }

            return notes.Count == 0 ? null : (keys, od, notes);
        }
    }
}
