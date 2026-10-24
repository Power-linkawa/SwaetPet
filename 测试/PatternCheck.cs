using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// 键型移植件（<c>SwaetPet/PatternDiff.cs</c>）的对照测试。
    ///
    /// 基准是**原版 JS**（ManiaMapAnalyser by Leo_Black）跑出来的：
    ///   • <c>测试\sunny_ref\_pattern_ref.json</c>        —— 15 张（12 张合成 + 3 张真图），由 <c>_pattern_dump.mjs</c> 生成
    ///   • <c>测试\sunny_ref\_pattern_ref_extra.json</c>  —— 额外合成谱面，由 <c>_pattern_dump_extra.mjs</c> 生成（可选）
    /// 这里只读 JSON，**不需要 Node** —— 所以它也能进日常回归。
    ///
    /// 判据（两边逐位一致才算过）：
    ///   • 参考侧 <c>error</c> 的条目：我方也必须 <c>Calculate</c> 出 null；
    ///   • 其余条目：Category / ModeTag 字符串完全相同；
    ///     LNPercent / HBRowRatio / SVAmount / Duration 误差 &lt;= 1e-9；
    ///     Clusters 与 MergedClusters 的**个数、顺序、每个字段**全部一致。
    /// </summary>
    internal static class PatternCheck
    {
        /// <summary>数值容差。要求 1e-9 以内（逐位一致时实际会是 0）。</summary>
        private const double Tolerance = 1e-9;

        /// <summary>本轮对比里出现过的**最大绝对数值误差**（含字段名，便于如实汇报）。</summary>
        private static double maxDelta;

        private static string maxDeltaField = "";

        /// <summary>从可执行文件所在目录往上找 <c>sunny_ref</c>（照抄 SunnyCheck.findRefDir，不写死层数）。</summary>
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

        private static string mainRefFile => Path.Combine(refDir, "_pattern_ref.json");

        private static string extraRefFile => Path.Combine(refDir, "_pattern_ref_extra.json");

        public static bool Available => File.Exists(mainRefFile);

        // ==================================================================================
        //  对比
        // ==================================================================================

        public static (int Mismatch, int Count, string Detail) Compare(bool verbose)
        {
            if (!Available)
                return (-1, 0, "找不到参考数据（测试\\sunny_ref\\_pattern_ref.json）");

            maxDelta = 0;
            maxDeltaField = "";

            var detail = new StringBuilder();
            int mismatch = 0;
            int count = 0;

            if (File.Exists(mainRefFile))
                mismatch += CompareFile(mainRefFile, verbose, detail, ref count);

            if (File.Exists(extraRefFile))
            {
                mismatch += CompareFile(extraRefFile, verbose, detail, ref count);
            }
            else
            {
                detail.Append($"\n  （{Path.GetFileName(extraRefFile)} 不存在，跳过额外那份 —— 先跑："
                              + " node 测试\\sunny_ref\\_pattern_dump_extra.mjs）");
            }

            detail.Append($"\n\n  最大数值绝对误差：{maxDelta:E3}"
                          + (maxDeltaField.Length > 0 ? $"（{maxDeltaField}）" : ""));

            return (mismatch, count, detail.ToString());
        }

        private static int CompareFile(string refFile, bool verbose, StringBuilder detail, ref int count)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(refFile));

            int mismatch = 0;
            detail.Append($"\n── {Path.GetFileName(refFile)} ──");

            foreach (JsonElement entry in doc.RootElement.EnumerateArray())
            {
                string sub = entry.GetProperty("dir").GetString() ?? "";
                string file = entry.GetProperty("file").GetString() ?? "";
                string label = sub + "/" + file;
                string path = Path.Combine(refDir, sub, file);

                if (!File.Exists(path))
                {
                    detail.Append($"\n  {label,-46} 谱面文件不存在：{path}");
                    mismatch += 1;
                    continue;
                }

                string osuText = File.ReadAllText(path);
                PatternDiff.Result? mine = PatternDiff.Calculate(osuText);

                count += 1;

                if (entry.TryGetProperty("error", out JsonElement errEl))
                {
                    string refErr = (errEl.GetString() ?? "").Split('\n')[0];

                    if (mine != null)
                    {
                        detail.Append($"\n  {label,-46} ✗ 参考侧报错但我方算出了结果：");
                        detail.Append($"\n      参考 error: {refErr}");
                        mismatch += 1;
                    }
                    else if (verbose)
                    {
                        detail.Append($"\n  {label,-46} ✓ null（参考侧 error：{Trunc(refErr, 70)}）");
                        detail.Append($"\n      我方 LastError: {Trunc(PatternDiff.LastError, 70)}");
                    }

                    continue;
                }

                if (mine == null)
                {
                    detail.Append($"\n  {label,-46} ✗ 我方返回 null：{PatternDiff.LastError}");
                    mismatch += 1;
                    continue;
                }

                JsonElement report = entry.GetProperty("report");

                var issues = new List<string>();

                string refCategory = report.GetProperty("Category").GetString() ?? "";
                string refModeTag = report.GetProperty("ModeTag").GetString() ?? "";

                CheckString(issues, "Category", mine.Category, refCategory);
                CheckString(issues, "ModeTag", mine.ModeTag, refModeTag);

                CheckNumber(issues, "LNPercent", mine.LnPercent, report.GetProperty("LNPercent").GetDouble());
                CheckNumber(issues, "HBRowRatio", mine.HbRowRatio, report.GetProperty("HBRowRatio").GetDouble());
                CheckNumber(issues, "SVAmount", mine.SvAmount, report.GetProperty("SVAmount").GetDouble());
                CheckNumber(issues, "Duration", mine.Duration, report.GetProperty("Duration").GetDouble());

                CheckClusterList(issues, "Clusters", mine.Clusters, report.GetProperty("Clusters"));
                CheckClusterList(issues, "MergedClusters", mine.MergedClusters, entry.GetProperty("merged"));

                // topFive 只是 Clusters 的前五个 Pattern，顺带核一下
                if (entry.TryGetProperty("topFive", out JsonElement topFive))
                {
                    string[] refTop = topFive.EnumerateArray().Select(x => x.GetString() ?? "").ToArray();
                    string[] mineTop = mine.Clusters.Take(5).Select(c => c.Pattern).ToArray();

                    if (!refTop.SequenceEqual(mineTop))
                    {
                        issues.Add($"topFive 我 [{(mineTop.Length > 0 ? string.Join(", ", mineTop) : "-")}]"
                                   + $" vs 参考 [{(refTop.Length > 0 ? string.Join(", ", refTop) : "-")}]");
                    }
                }

                if (issues.Count > 0)
                {
                    mismatch += 1;
                    detail.Append($"\n  {label,-46} ✗ {issues.Count} 处不一致");
                    detail.Append($"\n      我 Category={mine.Category} ModeTag={mine.ModeTag}"
                                  + $" vs 参考 {refCategory} / {refModeTag}");

                    foreach (string issue in issues)
                        detail.Append("\n      · " + issue);
                }
                else if (verbose)
                {
                    detail.Append($"\n  {label,-46} ✓ Category={mine.Category,-22} ModeTag={mine.ModeTag,-4}"
                                  + $" LN%={mine.LnPercent:F9} HB={mine.HbRowRatio:F9} SV={mine.SvAmount:F9}"
                                  + $" Dur={mine.Duration:F3} clusters={mine.Clusters.Count}"
                                  + $" merged={mine.MergedClusters.Count}");
                }
            }

            return mismatch;
        }

        private static void CheckString(List<string> issues, string field, string mine, string reference)
        {
            if (mine != reference)
                issues.Add($"{field}: 我 \"{mine}\" vs 参考 \"{reference}\"");
        }

        private static void CheckNumber(List<string> issues, string field, double mine, double reference)
        {
            double delta = Math.Abs(mine - reference);

            if (delta > maxDelta)
            {
                maxDelta = delta;
                maxDeltaField = field;
            }

            if (!(delta <= Tolerance))
                issues.Add($"{field}: 我 {Fmt(mine)} vs 参考 {Fmt(reference)} Δ={delta:E3}");
        }

        private static void CheckClusterList(List<string> issues, string field, List<PatternDiff.Cluster> mine, JsonElement reference)
        {
            int refCount = reference.GetArrayLength();

            if (mine.Count != refCount)
            {
                issues.Add($"{field}.Count: 我 {mine.Count} vs 参考 {refCount}");
                return;
            }

            for (int i = 0; i < refCount; i += 1)
            {
                JsonElement r = reference[i];
                PatternDiff.Cluster m = mine[i];
                string where = $"{field}[{i}]";

                string rp = r.GetProperty("Pattern").GetString() ?? "";

                if (m.Pattern != rp)
                    issues.Add($"{where}.Pattern: 我 \"{m.Pattern}\" vs 参考 \"{rp}\"");

                if (r.TryGetProperty("Amount", out JsonElement amt))
                    CheckNumber(issues, where + ".Amount", m.Amount, amt.GetDouble());

                if (r.TryGetProperty("BPM", out JsonElement bpm))
                    CheckNumber(issues, where + ".BPM", m.Bpm, bpm.GetDouble());

                if (r.TryGetProperty("Mixed", out JsonElement mixed))
                {
                    bool rm = mixed.ValueKind == JsonValueKind.True;

                    if (m.Mixed != rm)
                        issues.Add($"{where}.Mixed: 我 {m.Mixed} vs 参考 {rm}");
                }

                if (r.TryGetProperty("RatingMultiplier", out JsonElement rm2))
                    CheckNumber(issues, where + ".RatingMultiplier", m.RatingMultiplier, rm2.GetDouble());

                JsonElement rSpecific = r.GetProperty("SpecificTypes");

                if (m.SpecificTypes.Count != rSpecific.GetArrayLength())
                {
                    issues.Add($"{where}.SpecificTypes.Count: 我 {m.SpecificTypes.Count} vs 参考 {rSpecific.GetArrayLength()}"
                               + $"（我 [{string.Join(", ", m.SpecificTypes.Select(x => x.Key))}]"
                               + $" vs 参考 [{string.Join(", ", rSpecific.EnumerateArray().Select(x => x[0].GetString()))}]）");
                    continue;
                }

                for (int j = 0; j < rSpecific.GetArrayLength(); j += 1)
                {
                    string rn = rSpecific[j][0].GetString() ?? "";
                    double rv = rSpecific[j][1].GetDouble();

                    if (m.SpecificTypes[j].Key != rn)
                        issues.Add($"{where}.SpecificTypes[{j}].Name: 我 \"{m.SpecificTypes[j].Key}\" vs 参考 \"{rn}\"");

                    CheckNumber(issues, $"{where}.SpecificTypes[{j}].Value", m.SpecificTypes[j].Value, rv);
                }
            }
        }

        private static string Fmt(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        private static string Trunc(string s, int n) => s.Length <= n ? s : s.Substring(0, n) + "…";

        // ==================================================================================
        //  入口
        // ==================================================================================

        public static int Run(string[] args)
        {
            bool verbose = !args.Contains("--quiet");

            Console.WriteLine("=== 键型移植件（PatternDiff） vs 原版 JS（ManiaMapAnalyser） ===");

            if (!Available)
            {
                Console.WriteLine("  找不到 测试\\sunny_ref\\_pattern_ref.json —— 先跑：");
                Console.WriteLine("    node 测试\\sunny_ref\\_pattern_dump.mjs");
                Console.WriteLine("    node 测试\\sunny_ref\\_pattern_dump_extra.mjs");
                return 1;
            }

            var (mismatch, count, detail) = Compare(verbose);
            Console.WriteLine(detail);
            Console.WriteLine();
            Console.WriteLine($"  对比 {count} 张谱面：不一致 {mismatch} 张");

            bool ok = count > 0 && mismatch == 0;
            Console.WriteLine(ok ? "  ✓ 完全一致" : "  ✗ 有偏差");
            return ok ? 0 : 1;
        }
    }
}
