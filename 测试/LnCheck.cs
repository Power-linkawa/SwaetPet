using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// LN 窗口移植件（<c>SwaetPet/SunnyLnDiff.cs</c>）的对照测试 —— 顺带验
    /// <c>SwaetPet/OsuTextParser.cs</c>。
    ///
    /// 基准是**原版 JS**（ManiaMapAnalyser by Leo_Black）跑出来的，13 张谱面
    /// （12 张合成 + 1 张真图 badapple）：
    ///   • 读数来源：<c>测试\sunny_ref\ref_dump.json</c>（dump_ref.mjs 生成，**不许改也不许重跑**）
    ///   • ⚠️ 但 ref_dump.json 被那个脚本的 <c>clean()</c> 处理过：**所有数字都被
    ///     <c>Number(v.toFixed(6))</c> 截到 6 位小数** —— 拿它做 1e-9 判据在物理上不可能
    ///     （参考值自己就带 ~5e-7 的量化误差）。所以这边**同时**读一份全精度伴生基准
    ///     <c>测试\sunny_ref\_ln_ref_full.json</c>（由 <c>_ln_dump_full.mjs</c> 生成，
    ///     字段和 ref_dump 一模一样、只是不截断）；有它就优先用它做数值判定，
    ///     没有就退回 ref_dump.json（此时判定阈值自动放成 1e-6 量化下限）。
    ///     ref_dump.json **无论如何都会读**（它是规格里点名的那份，也是 parsed 的兜底）。
    ///
    /// 不需要 Node —— 只读 JSON，所以能进日常回归。
    /// </summary>
    internal static class LnCheck
    {
        private const double eps = 1e-9;

        /// <summary>从可执行文件所在目录往上找 <c>sunny_ref</c>（照抄 SunnyCheck.cs，不写死层数）。</summary>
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

        private static string dumpFile => Path.Combine(refDir, "ref_dump.json");

        private static string fullFile => Path.Combine(refDir, "_ln_ref_full.json");

        public static bool Available => File.Exists(dumpFile);

        // ==================== 参考值读取 ====================

        /// <summary>参考侧一条 calculateLN 的返回值（JS 可能是 -1/-2、NoLN、或者正常对象）。</summary>
        private sealed class LnRef
        {
            public bool Present;          // 参考侧给了对象（不是 -1/-2，也不是报错）
            public bool Invalid;          // 参考侧是 -1 / -2（我们这边应当 null）
            public bool NoLn;
            public double Star = double.NaN;
            public double LnRatio = double.NaN;
            public double LnPartsRatio = double.NaN;
            public double ColumnCount = double.NaN;
            public List<KeyValuePair<string, double>> Type;
            public string Error;
        }

        private static LnRef ReadLnRef(JsonElement chart, string key)
        {
            var result = new LnRef();

            if (!chart.TryGetProperty("calculateLN", out var calc) ||
                !calc.TryGetProperty(key, out var node))
            {
                result.Invalid = true;
                result.Error = "参考侧没有 calculateLN." + key;
                return result;
            }

            if (node.ValueKind != JsonValueKind.Object)
            {
                result.Invalid = true;
                result.Error = "参考侧不是对象：" + node.ValueKind;
                return result;
            }

            if (node.TryGetProperty("error", out var err))
            {
                result.Invalid = true;
                result.Error = "参考侧报错 " + err.GetString();
                return result;
            }

            if (node.TryGetProperty("invalid", out var inv))
            {
                result.Invalid = true;
                result.Error = "参考侧返回 " + inv.GetRawText();
                return result;
            }

            result.Present = true;
            result.NoLn = node.TryGetProperty("NoLN", out var noln) && noln.ValueKind == JsonValueKind.True;
            result.Star = Number(node, "star");
            result.LnRatio = Number(node, "lnRatio");
            result.LnPartsRatio = Number(node, "lnPartsRatio");
            result.ColumnCount = Number(node, "columnCount");

            if (node.TryGetProperty("typePercentageData", out var tpd) && tpd.ValueKind == JsonValueKind.Array)
            {
                result.Type = new List<KeyValuePair<string, double>>();

                foreach (var pair in tpd.EnumerateArray())
                {
                    if (pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() < 2)
                        continue;

                    var arr = pair.EnumerateArray().ToArray();
                    result.Type.Add(new KeyValuePair<string, double>(arr[0].GetString() ?? "", arr[1].GetDouble()));
                }
            }

            return result;
        }

        private static double Number(JsonElement obj, string name)
            => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;

        // ==================== 总对照 ====================

        /// <summary>
        /// 全部 13 张跑一遍，返回 (star 最大误差, lnPartsRatio 最大误差, parsed 最大误差, 对比张数, 明细)。
        /// </summary>
        public static (double MaxLnStar, double MaxLnParts, double MaxParsed, int Count, string Detail) Compare(bool verbose)
        {
            if (!Available)
                return (-1, -1, -1, 0, "找不到参考数据（测试\\sunny_ref\\ref_dump.json）");

            using var dumpDoc = JsonDocument.Parse(File.ReadAllText(dumpFile));

            JsonDocument fullDoc = null;

            if (File.Exists(fullFile))
                fullDoc = JsonDocument.Parse(File.ReadAllText(fullFile));

            // 全精度基准按 dir/file 建索引
            var fullIndex = new Dictionary<string, JsonElement>();

            if (fullDoc != null)
            {
                foreach (var e in fullDoc.RootElement.EnumerateArray())
                    fullIndex[Key(e)] = e;
            }

            double maxStar = 0;
            double maxParts = 0;
            double maxParsed = 0;
            double maxStarVsDump = 0;    // 只做参考：跟 6 位小数量化后的 ref_dump 比（必然 ~5e-7）
            int count = 0;
            var log = new StringBuilder();

            foreach (var dumpEntry in dumpDoc.RootElement.EnumerateArray())
            {
                string dir = dumpEntry.TryGetProperty("dir", out var d) ? d.GetString() : "";
                string file = dumpEntry.TryGetProperty("file", out var f) ? f.GetString() : "";
                string label = dir + "/" + file;

                bool useFull = fullIndex.TryGetValue(label, out var chart);
                string source = useFull ? "_ln_ref_full.json（全精度）" : "ref_dump.json（6 位小数）";

                if (!useFull)
                    chart = dumpEntry;

                string path = Path.Combine(refDir, dir ?? "", file ?? "");

                if (!File.Exists(path))
                {
                    log.Append($"\n  {label,-46} 找不到谱面文件 {path}");
                    continue;
                }

                string text = File.ReadAllText(path);

                // ---- 我方：enableAnalyzeLn = true（对 withAnalyzeLN）/ false（对 plain）
                var mineWith = SunnyLnDiff.Calculate(text, true);
                var minePlain = SunnyLnDiff.Calculate(text, false);

                var refWith = ReadLnRef(chart, "withAnalyzeLN");
                var refPlain = ReadLnRef(chart, "plain");

                // ---- parsed 对照（顺带验 OsuTextParser）
                var parsed = new OsuTextParser(text);
                parsed.Process();
                var mineParsed = parsed.GetParsedData();

                double parsedDelta = CompareParsed(chart, mineParsed, label, log);

                if (parsedDelta > maxParsed)
                    maxParsed = parsedDelta;

                // ---- LN 值对照
                double starDelta = CompareOne(mineWith, refWith, label + " [analyzeLN]", log);
                double starDeltaPlain = CompareOne(minePlain, refPlain, label + " [plain]", log);

                // 量化对照（ref_dump 那条，纯参考用）
                var refWithDump = ReadLnRef(dumpEntry, "withAnalyzeLN");

                if (refWithDump.Present && !refWithDump.NoLn && mineWith != null && !double.IsNaN(refWithDump.Star))
                    maxStarVsDump = Math.Max(maxStarVsDump, Math.Abs(mineWith.Value.LnStar - refWithDump.Star));

                // plain 和 withAnalyzeLN 只有 typePercentageData 该不一样；star/lnParts 必须一模一样
                if (mineWith.HasValue != minePlain.HasValue
                    || (mineWith.HasValue && (mineWith.Value.LnStar != minePlain.Value.LnStar
                                              || mineWith.Value.LnPartsRatio != minePlain.Value.LnPartsRatio
                                              || mineWith.Value.NoLn != minePlain.Value.NoLn)))
                {
                    log.Append($"\n  {label,-46} ✗ enableAnalyzeLn 开关影响了 star/lnPartsRatio（JS 里不该）");
                }

                if (minePlain.HasValue && minePlain.Value.TypePercentages.Count != 0)
                    log.Append($"\n  {label,-46} ✗ enableAnalyzeLn=false 时 typePercentageData 应当是空表（JS 是 null）");

                double partsDelta = PartsDelta(mineWith, refWith);

                maxStar = Math.Max(maxStar, Math.Max(starDelta, starDeltaPlain));
                maxParts = Math.Max(maxParts, partsDelta);
                count++;

                if (verbose)
                {
                    if (!refWith.Present)
                    {
                        log.Append($"\n  {label,-46} 参考 {refWith.Error}；我方 {(mineWith == null ? "null" : Describe(mineWith.Value))}  "
                                   + (mineWith == null ? "✓" : "✗"));
                    }
                    else if (refWith.NoLn)
                    {
                        log.Append($"\n  {label,-46} NoLN：参考 NoLN=true / 我方 "
                                   + (mineWith == null ? "null" : $"NoLN={mineWith.Value.NoLn}（LnStar={mineWith.Value.LnStar:R}）")
                                   + "  " + (mineWith != null && mineWith.Value.NoLn && mineWith.Value.LnStar == 0 ? "✓" : "✗")
                                   + $"  键型 {DescribeType(refWith.Type)}");
                    }
                    else
                    {
                        log.Append($"\n  {label,-46} 星 我 {mineWith?.LnStar:R} / 参考 {refWith.Star:R}  Δ={starDelta:E2}"
                                   + $"  lnParts 我 {mineWith?.LnPartsRatio:R} / 参考 {refWith.LnPartsRatio:R}  Δ={partsDelta:E2}"
                                   + $"  键型 {DescribeType(mineWith?.TypePercentages)}"
                                   + (starDelta <= eps && partsDelta <= eps ? "  ✓" : "  ✗"));
                    }
                }
            }

            string head = "\n  基准：" + (fullDoc != null
                              ? "_ln_ref_full.json（全精度）+ ref_dump.json"
                              : "**只有 ref_dump.json（6 位小数）**，1e-9 判据不成立")
                          + "\n  （ref_dump.json 的数字被生成脚本 clean() 截到 6 位小数，"
                          + "所以「vs ref_dump」天生有 ~5e-7 的量化底噪；判定用全精度那一列。"
                          + $"\n    vs ref_dump(6dp) 的最大 star 误差 = {maxStarVsDump:E3}）";

            fullDoc?.Dispose();

            return (maxStar, maxParts, maxParsed, count, head + "\n" + log);
        }

        private static string Key(JsonElement e)
            => (e.TryGetProperty("dir", out var d) ? d.GetString() : "") + "/"
               + (e.TryGetProperty("file", out var f) ? f.GetString() : "");

        private static string Describe(SunnyLnDiff.Result r)
            => r.NoLn ? "NoLN" : $"星 {r.LnStar:R} / lnParts {r.LnPartsRatio:R}";

        private static string DescribeType(IReadOnlyList<KeyValuePair<string, double>> type)
            => type == null ? "（null）" : "[" + string.Join(" ", type.Select(kv => $"{kv.Key}={kv.Value}")) + "]";

        /// <summary>比一条 calculateLN 结果（star / NoLN / 键型），返回 star 误差。</summary>
        private static double CompareOne(SunnyLnDiff.Result? mine, LnRef reference, string label,
                                         StringBuilder log)
        {
            if (!reference.Present)
            {
                if (mine != null)
                    log.Append($"\n  {label,-46} ✗ 参考 {reference.Error}，我方却不是 null");

                return 0;
            }

            if (reference.NoLn)
            {
                if (mine == null || !mine.Value.NoLn || mine.Value.LnStar != 0)
                    log.Append($"\n  {label,-46} ✗ 参考 NoLN=true，我方 {(mine == null ? "null" : Describe(mine.Value))}");

                return 0;
            }

            if (mine == null || mine.Value.NoLn)
            {
                log.Append($"\n  {label,-46} ✗ 参考有星数 {reference.Star:R}，我方 {(mine == null ? "null" : "NoLN")}");
                return double.PositiveInfinity;
            }

            double delta = Math.Abs(mine.Value.LnStar - reference.Star);

            if (delta > eps)
                log.Append($"\n  {label,-46} ✗ star 我 {mine.Value.LnStar:R} / 参考 {reference.Star:R}  Δ={delta:E3}");

            // lnRatio / columnCount 顺带比一比（不在判据里，但错了一看就知道）
            if (!double.IsNaN(reference.LnRatio) && Math.Abs(mine.Value.LnRatio - reference.LnRatio) > eps)
                log.Append($"\n  {label,-46} ✗ lnRatio 我 {mine.Value.LnRatio:R} / 参考 {reference.LnRatio:R}");

            // 键型占比：键名 + 顺序 + 数值都要一样
            if (reference.Type != null)
            {
                var myType = mine.Value.TypePercentages;

                if (myType.Count != reference.Type.Count)
                {
                    log.Append($"\n  {label,-46} ✗ 键型项数 我 {myType.Count} / 参考 {reference.Type.Count}");
                }
                else
                {
                    for (int i = 0; i < myType.Count; i++)
                    {
                        if (myType[i].Key != reference.Type[i].Key || Math.Abs(myType[i].Value - reference.Type[i].Value) > eps)
                        {
                            log.Append($"\n  {label,-46} ✗ 键型[{i}] 我 {myType[i].Key}={myType[i].Value} / "
                                       + $"参考 {reference.Type[i].Key}={reference.Type[i].Value}");
                        }
                    }
                }
            }

            return delta;
        }

        private static double PartsDelta(SunnyLnDiff.Result? mine, LnRef reference)
        {
            if (!reference.Present || reference.NoLn || !mine.HasValue || mine.Value.NoLn)
                return 0;

            if (double.IsNaN(reference.LnPartsRatio))
                return 0;

            return Math.Abs(mine.Value.LnPartsRatio - reference.LnPartsRatio);
        }

        // ==================== parsed 对照（顺带验 OsuTextParser）====================

        private static double CompareParsed(JsonElement chart, ParsedChart mine, string label, StringBuilder log)
        {
            if (!chart.TryGetProperty("parsed", out var reference))
            {
                log.Append($"\n  {label,-46} 参考侧没有 parsed");
                return double.PositiveInfinity;
            }

            if (reference.ValueKind == JsonValueKind.Object && reference.TryGetProperty("error", out var err))
            {
                log.Append($"\n  {label,-46} 参考侧 parsed 报错 {err.GetString()}");
                return double.PositiveInfinity;
            }

            double worst = 0;

            worst = Math.Max(worst, CheckScalar(reference, "columnCount", mine.ColumnCount, label, log));
            worst = Math.Max(worst, CheckScalar(reference, "od", mine.Od, label, log));
            worst = Math.Max(worst, CheckScalar(reference, "lnRatio", mine.LnRatio, label, log));

            CheckString(reference, "status", mine.Status, label, log);
            CheckString(reference, "gameMode", mine.GameMode, label, log);

            worst = Math.Max(worst, CheckArray(reference, "columns", mine.Columns.Select(v => (double)v).ToArray(), label, log));
            worst = Math.Max(worst, CheckArray(reference, "noteStarts", mine.NoteStarts.ToArray(), label, log));
            worst = Math.Max(worst, CheckArray(reference, "noteEnds", mine.NoteEnds.ToArray(), label, log));
            worst = Math.Max(worst, CheckArray(reference, "noteTypes", mine.NoteTypes.Select(v => (double)v).ToArray(), label, log));
            worst = Math.Max(worst, CheckPairs(reference, "breaks", mine.Breaks, label, log));
            worst = Math.Max(worst, CheckPairs(reference, "objectIntervals", mine.ObjectIntervals, label, log));
            worst = Math.Max(worst, CheckPairs(reference, "timingPoints", mine.TimingPoints, label, log));
            CheckMetaData(reference, mine.MetaData, label, log);

            return worst;
        }

        private static double CheckScalar(JsonElement reference, string name, double mine, string label, StringBuilder log)
        {
            if (!reference.TryGetProperty(name, out var node))
                return 0;

            if (node.ValueKind != JsonValueKind.Number)
            {
                log.Append($"\n  {label,-46} ✗ parsed.{name} 参考不是数字");
                return double.PositiveInfinity;
            }

            double delta = Math.Abs(node.GetDouble() - mine);

            if (delta > eps)
                log.Append($"\n  {label,-46} ✗ parsed.{name} 我 {mine:R} / 参考 {node.GetDouble():R}  Δ={delta:E3}");

            return delta;
        }

        private static void CheckString(JsonElement reference, string name, string mine, string label, StringBuilder log)
        {
            if (!reference.TryGetProperty(name, out var node))
                return;

            string expected = node.ValueKind == JsonValueKind.Null ? null : node.GetString();

            if (expected != mine)
                log.Append($"\n  {label,-46} ✗ parsed.{name} 我 {mine ?? "null"} / 参考 {expected ?? "null"}");
        }

        private static double CheckArray(JsonElement reference, string name, double[] mine, string label, StringBuilder log)
        {
            if (!reference.TryGetProperty(name, out var node))
                return 0;

            if (node.ValueKind != JsonValueKind.Array)
            {
                log.Append($"\n  {label,-46} ✗ parsed.{name} 参考不是数组");
                return double.PositiveInfinity;
            }

            int expected = node.GetArrayLength();

            if (expected != mine.Length)
            {
                log.Append($"\n  {label,-46} ✗ parsed.{name} 长度 我 {mine.Length} / 参考 {expected}");
                return double.PositiveInfinity;
            }

            double worst = 0;
            int i = 0;
            int shown = 0;

            foreach (var e in node.EnumerateArray())
            {
                double delta = Math.Abs(e.GetDouble() - mine[i]);

                if (delta > worst)
                    worst = delta;

                if (delta > eps && shown < 5)
                {
                    log.Append($"\n  {label,-46} ✗ parsed.{name}[{i}] 我 {mine[i]:R} / 参考 {e.GetDouble():R}  Δ={delta:E3}");
                    shown++;
                }

                i++;
            }

            return worst;
        }

        private static double CheckPairs(JsonElement reference, string name, List<double[]> mine, string label, StringBuilder log)
        {
            if (!reference.TryGetProperty(name, out var node))
                return 0;

            if (node.ValueKind != JsonValueKind.Array)
            {
                log.Append($"\n  {label,-46} ✗ parsed.{name} 参考不是数组");
                return double.PositiveInfinity;
            }

            int expected = node.GetArrayLength();

            if (expected != mine.Count)
            {
                log.Append($"\n  {label,-46} ✗ parsed.{name} 长度 我 {mine.Count} / 参考 {expected}");
                return double.PositiveInfinity;
            }

            double worst = 0;
            int i = 0;
            int shown = 0;

            foreach (var e in node.EnumerateArray())
            {
                double[] row = mine[i];

                if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() != row.Length)
                {
                    log.Append($"\n  {label,-46} ✗ parsed.{name}[{i}] 形状对不上");
                    return double.PositiveInfinity;
                }

                int j = 0;

                foreach (var cell in e.EnumerateArray())
                {
                    double delta = Math.Abs(cell.GetDouble() - row[j]);

                    if (delta > worst)
                        worst = delta;

                    if (delta > eps && shown < 5)
                    {
                        log.Append($"\n  {label,-46} ✗ parsed.{name}[{i}][{j}] 我 {row[j]:R} / 参考 {cell.GetDouble():R}  Δ={delta:E3}");
                        shown++;
                    }

                    j++;
                }

                i++;
            }

            return worst;
        }

        private static void CheckMetaData(JsonElement reference, Dictionary<string, string> mine, string label, StringBuilder log)
        {
            if (!reference.TryGetProperty("metaData", out var node) || node.ValueKind != JsonValueKind.Object)
                return;

            var expected = new Dictionary<string, string>();
            int order = 0;

            foreach (var p in node.EnumerateObject())
            {
                expected[p.Name] = p.Value.GetString();
                order++;
            }

            if (expected.Count != mine.Count)
                log.Append($"\n  {label,-46} ✗ parsed.metaData 条数 我 {mine.Count} / 参考 {expected.Count}（参考 {order}）");

            foreach (var kv in expected)
            {
                if (!mine.TryGetValue(kv.Key, out var v) || v != kv.Value)
                    log.Append($"\n  {label,-46} ✗ parsed.metaData[{kv.Key}] 我 {(mine.TryGetValue(kv.Key, out var got) ? got : "（缺）")} / 参考 {kv.Value}");
            }

            foreach (var kv in mine)
            {
                if (!expected.ContainsKey(kv.Key))
                    log.Append($"\n  {label,-46} ✗ parsed.metaData 多出键 {kv.Key}");
            }
        }

        // ==================== 入口 ====================

        public static int Run(string[] args)
        {
            Console.WriteLine("=== LN 窗口算法（SunnyLnDiff）vs 原版 JS（13 张谱面）+ OsuTextParser 字段对照 ===");

            if (!Available)
            {
                Console.WriteLine("  找不到 测试\\sunny_ref\\ref_dump.json");
                return 1;
            }

            var (maxStar, maxParts, maxParsed, count, detail) = Compare(true);

            Console.WriteLine(detail);
            Console.WriteLine();
            Console.WriteLine($"  对比 {count} 张：star 最大误差 {maxStar:E3}，lnPartsRatio 最大误差 {maxParts:E3}，parsed 最大误差 {maxParsed:E3}");

            bool ok = count > 0 && maxStar < eps && maxParts < eps && maxParsed < eps
                      && File.Exists(fullFile);   // 没有全精度基准时 1e-9 判据本身没有意义

            if (!File.Exists(fullFile))
                Console.WriteLine("  ⚠️ 缺 " + fullFile + " —— 先跑 node 测试\\sunny_ref\\_ln_dump_full.mjs（ref_dump.json 是 6 位小数，做不了 1e-9 判定）");

            Console.WriteLine(ok ? "  ✓ 完全一致" : "  ✗ 有偏差");
            return ok ? 0 : 1;
        }
    }
}
