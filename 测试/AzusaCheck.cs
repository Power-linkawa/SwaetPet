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
    /// Azusa 移植件（<c>SwaetPet/AzusaDiff.cs</c> + <c>SwaetPet/DanielIntervals.cs</c>）的对照测试。
    ///
    /// 基准是**原版 JS** 跑出来的 <c>测试\sunny_ref\ref_dump.json</c>
    /// （由 <c>dump_ref.mjs</c> 生成，13 张谱面：<c>charts\*.osu</c> 12 张合成 + <c>real\*.osu</c> 1 张真图）。
    /// 这里只读那个 JSON + 那批 .osu，**不需要 Node** —— 所以它也能进日常回归。
    ///
    /// 比对项（和 <c>dump_ref.mjs</c> 里跑 Azusa 的那组选项一致：
    /// <c>{ ...OPTIONS, forceSunnyReferenceHo: false }</c>）：
    ///   • <c>azusa.estDiff</c>          —— 字符串必须**完全相同**
    ///   • <c>azusa.numericDifficulty</c> / <c>rawNumericDifficulty</c> / <c>star</c>
    ///   • <c>azusa.numericDifficultyHint</c>
    ///   • <c>daniel.star</c> / <c>daniel.estDiff</c> / <c>daniel.numericDifficulty</c>
    ///
    /// 通过判据：所有字符串标签完全一致 &amp;&amp; 数值误差 &lt; 1e-9 &amp;&amp; 13 张全部有结果。
    /// </summary>
    internal static class AzusaCheck
    {
        /// <summary>数值比较的容差。</summary>
        private const double eps = 1e-9;

        /// <summary>从可执行文件所在目录往上找 <c>sunny_ref</c>（照抄 <see cref="SunnyCheck"/> 的 findRefDir）。</summary>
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

        public static bool Available => File.Exists(dumpFile);

        /// <summary>一条谱面的比对明细。</summary>
        private sealed class Row
        {
            public string Name = "";
            public string RefAzusaLabel = "";
            public string MyAzusaLabel = "";
            public string RefDanielLabel = "";
            public string MyDanielLabel = "";

            public double MaxNumDelta;
            public double MaxStarDelta;
            public bool HasResult;
            public bool LabelMismatch;
            public string Note = "";
        }

        /// <summary>
        /// 全部谱面跑一遍，返回 (azusa 数值最大误差, azusa star 最大误差, daniel star 最大误差, 张数, 明细)。
        /// </summary>
        public static (double MaxAzusaNum, double MaxAzusaStar, double MaxDanielStar, int Count, string Detail)
            Compare(bool verbose)
        {
            if (!Available)
                return (-1, -1, -1, 0, "找不到参考数据（测试\\sunny_ref\\ref_dump.json）");

            using var doc = JsonDocument.Parse(File.ReadAllText(dumpFile));

            var rows = new List<Row>();
            var detail = new StringBuilder();

            double maxAzusaNum = 0;
            double maxAzusaStar = 0;
            double maxDanielStar = 0;
            int count = 0;

            foreach (var entry in doc.RootElement.EnumerateArray())
            {
                string sub = entry.GetProperty("dir").GetString() ?? "";
                string file = entry.GetProperty("file").GetString() ?? "";
                string path = Path.Combine(refDir, sub, file);

                var row = new Row { Name = $"{sub}/{file}" };

                if (!File.Exists(path))
                {
                    row.Note = "找不到谱面文件";
                    rows.Add(row);
                    continue;
                }

                string text = File.ReadAllText(path);

                var azusaRef = entry.TryGetProperty("azusa", out var az) ? az : default;
                var danielRef = entry.TryGetProperty("daniel", out var dn) ? dn : default;

                row.RefAzusaLabel = GetString(azusaRef, "estDiff");
                row.RefDanielLabel = GetString(danielRef, "estDiff");

                var mine = AzusaDiff.Calculate(text);
                var mineDaniel = AzusaDiff.CalculateDaniel(text);

                row.HasResult = mine != null && mineDaniel != null;

                if (mine == null)
                {
                    row.MyAzusaLabel = "<我方返回 null>";
                    row.Note = "Azusa 返回 null";
                    rows.Add(row);
                    continue;
                }

                var m = mine.Value;

                row.MyAzusaLabel = m.Label;

                // ⚠️ ref_dump.json 里的数字被 dump_ref.mjs 的 clean() 统一 toFixed(6) 过，
                //    所以 lnRatio 这类值参考侧只有 6 位精度；并且 NaN 在 JSON 里只能是 null。
                //    这两件事都要在比较里显式区分，别当成「移植偏差」。
                bool refStarIsNaN = GetDouble(azusaRef, "star") == null;

                // ---- azusa：标签必须逐字符相同 ----
                if (!string.Equals(m.Label, row.RefAzusaLabel, StringComparison.Ordinal))
                {
                    row.LabelMismatch = true;
                    row.Note += $"azusa 标签不一致；";
                }

                if (!string.Equals(m.NumericHint, GetStringNullable(azusaRef, "numericDifficultyHint"),
                        StringComparison.Ordinal))
                {
                    row.LabelMismatch = true;
                    row.Note += $"azusa hint 不一致（我 {Show(m.NumericHint)} / 参考 {Show(GetStringNullable(azusaRef, "numericDifficultyHint"))}）；";
                }

                // ---- azusa：数值 ----
                row.MaxNumDelta = Math.Max(row.MaxNumDelta,
                    NumDelta(m.Numeric, GetDouble(azusaRef, "numericDifficulty")));
                row.MaxNumDelta = Math.Max(row.MaxNumDelta,
                    NumDelta(m.RawNumeric, GetDouble(azusaRef, "rawNumericDifficulty")));

                // Invalid 结果时 JS 的 star 是 Number.NaN（JSON 存不了 → 参考侧是 null）；
                // 这种「两边都算不出来」不算误差。
                if (!refStarIsNaN)
                    row.MaxStarDelta = NumDelta(m.Star, GetDouble(azusaRef, "star"));

                // 键数 / lnRatio 也顺带核一下（不参与通过判据，出问题写进明细）
                int refColumns = GetInt(azusaRef, "columnCount");
                double refLn = GetDouble(azusaRef, "lnRatio") ?? 0;

                if (m.Columns != refColumns)
                    row.Note += $"键数不一致（我 {m.Columns} / 参考 {refColumns}）；";

                // 参考侧 lnRatio 只有 6 位有效小数 → 容差取 1e-5（不是移植精度，只是合理性检查）。
                // 真值 = lnCount / totalNotes，理论上我们能算到 double 全精度；
                // 但 JS 那边的 lnRatio 也是同一个除法，两边本来就该完全相同。
                double lnDelta = Math.Abs(m.LnRatio - refLn);

                if (!refStarIsNaN && lnDelta > 1e-5)
                    row.Note += $"lnRatio 不一致（我 {m.LnRatio:R} / 参考 {refLn:R}，Δ={lnDelta:E2}）；";

                // 数值 null 性也要一致（Invalid 时参考就是 null）
                if ((m.Numeric == null) != (GetDouble(azusaRef, "numericDifficulty") == null))
                    row.Note += $"numericDifficulty 的 null 性不一致；";

                if ((m.RawNumeric == null) != (GetDouble(azusaRef, "rawNumericDifficulty") == null))
                    row.Note += $"rawNumericDifficulty 的 null 性不一致；";

                // ---- daniel ----
                if (mineDaniel == null)
                {
                    row.MyDanielLabel = "<我方返回 null>";
                    row.Note += "Daniel 返回 null；";
                }
                else
                {
                    var d = mineDaniel.Value;
                    row.MyDanielLabel = d.Label;

                    if (!string.Equals(d.Label, row.RefDanielLabel, StringComparison.Ordinal))
                    {
                        row.LabelMismatch = true;
                        row.Note += $"daniel 标签不一致；";
                    }

                    // Daniel 非 4K 回退那几张参考侧 star 也是 NaN（null）→ 同样跳过
                    bool refDanielStarIsNaN = GetDouble(danielRef, "star") == null;

                    if (!refDanielStarIsNaN)
                        maxDanielStar = Math.Max(maxDanielStar, NumDelta(d.Star, GetDouble(danielRef, "star")));

                    maxAzusaNum = Math.Max(maxAzusaNum, NumDelta(d.Numeric, GetDouble(danielRef, "numericDifficulty")));

                    if (!string.Equals(d.NumericHint, GetStringNullable(danielRef, "numericDifficultyHint"),
                            StringComparison.Ordinal))
                    {
                        row.LabelMismatch = true;
                        row.Note += $"daniel hint 不一致（我 {Show(d.NumericHint)} / 参考 {Show(GetStringNullable(danielRef, "numericDifficultyHint"))}）；";
                    }
                }

                maxAzusaNum = Math.Max(maxAzusaNum, row.MaxNumDelta);
                maxAzusaStar = Math.Max(maxAzusaStar, row.MaxStarDelta);

                rows.Add(row);
                count++;
            }

            // ---------- 输明细 ----------
            detail.AppendLine();
            detail.AppendLine("  谱面                               azusa estDiff（我方 / 参考）                     数值Δ     starΔ");

            foreach (var row in rows)
            {
                string mark = row.LabelMismatch || row.Note.Length > 0 ? "✗" : "✓";

                detail.AppendLine(
                    $"  {mark} {row.Name,-32} [{row.MyAzusaLabel}] / [{row.RefAzusaLabel}]  "
                    + $"{row.MaxNumDelta:E2}  {row.MaxStarDelta:E2}");

                if (row.Note.Length > 0)
                    detail.AppendLine($"        ⚠ {row.Note}");
            }

            if (verbose)
            {
                detail.AppendLine();
                detail.AppendLine("  ── Daniel 对照（daniel.star / estDiff）──");

                foreach (var row in rows)
                {
                    detail.AppendLine(
                        $"    {row.Name,-32} starΔ={row.MaxStarDelta:E2}  [{row.MyDanielLabel}] / [{row.RefDanielLabel}]");
                }
            }

            return (maxAzusaNum, maxAzusaStar, maxDanielStar, count, detail.ToString());
        }

        public static int Run(string[] args)
        {
            Console.WriteLine("=== Azusa 移植件 vs 原版 JS（sunny_ref\\ref_dump.json，13 张谱面）===");

            if (!Available)
            {
                Console.WriteLine("  找不到 测试\\sunny_ref\\ref_dump.json —— 先跑：");
                Console.WriteLine("    node 测试\\sunny_ref\\dump_ref.mjs");
                return 1;
            }

            var (maxAzusaNum, maxAzusaStar, maxDanielStar, count, detail) = Compare(verbose: true);

            Console.WriteLine(detail);
            Console.WriteLine();
            Console.WriteLine($"  对比 {count} 张：");
            Console.WriteLine($"    azusa numericDifficulty / rawNumericDifficulty 最大误差 {maxAzusaNum:E3}");
            Console.WriteLine($"    azusa star 最大误差 {maxAzusaStar:E3}");
            Console.WriteLine($"    daniel star 最大误差 {maxDanielStar:E3}"
                              + "（⚠️ 参考侧被 dump_ref.mjs 的 clean() toFixed(6) 过，极限精度就是 5e-7，"
                              + "所以这一项按 1e-6 判）");

            // 真机那张图单列（用户最关心）
            PrintRealChart();

            // 中间量逐段对照（防止「标签碰巧对上」）
            int debugMismatch = CompareDebug(out string debugDetail);
            Console.WriteLine(debugDetail);

            // 压力谱面交叉验证（34 张，专门踩分支）
            int stressMismatch = CompareStress(out string stressDetail);
            Console.WriteLine(stressDetail);

            // ⚠️ 通过判据分两档：
            //   • azusa 的 numericDifficulty / rawNumericDifficulty / star（以及所有标签）→ 1e-9，
            //     因为 Azusa 自己就把它们 toFixed(2/4) 了，round-trip 到 JSON 不会掉精度；
            //   • daniel 的 star → 1e-6：它是**未取整的原始 double**，参考 JSON 只有 6 位小数，
            //     1e-9 在物理上不可达（真值被圆的半径就有 5e-7）。
            bool ok = count == 13
                && maxAzusaNum < eps
                && maxAzusaStar < eps
                && maxDanielStar < 1e-6
                && debugMismatch == 0
                && stressMismatch == 0
                && detail.IndexOf('✗') < 0;

            Console.WriteLine(ok ? "  ✓ 完全一致（13 张全部对得上）" : "  ✗ 有偏差（见上面 ✗ 明细）");
            return ok ? 0 : 1;
        }

        /// <summary>把 <c>real\</c> 那张真图（用户真机那张）的结果单独打一遍。</summary>
        private static void PrintRealChart()
        {
            var realDir = Path.Combine(refDir, "real");

            if (!Directory.Exists(realDir))
                return;

            Console.WriteLine();
            Console.WriteLine("  ── 真机那张图（real\\）──");

            using var doc = JsonDocument.Parse(File.ReadAllText(dumpFile));

            foreach (var entry in doc.RootElement.EnumerateArray())
            {
                if ((entry.GetProperty("dir").GetString() ?? "") != "real")
                    continue;

                string file = entry.GetProperty("file").GetString() ?? "";
                string path = Path.Combine(realDir, file);

                if (!File.Exists(path))
                    continue;

                string text = File.ReadAllText(path);
                var azusaRef = entry.GetProperty("azusa");

                var mine = AzusaDiff.Calculate(text);

                Console.WriteLine($"    {file}");

                if (mine == null)
                {
                    Console.WriteLine("      我方算失败（null）");
                    continue;
                }

                var m = mine.Value;

                Console.WriteLine($"      estDiff     我 [{m.Label}]            参考 [{GetString(azusaRef, "estDiff")}]");
                Console.WriteLine($"      numeric     我 {Show(m.Numeric)}                参考 {Show(GetDouble(azusaRef, "numericDifficulty"))}");
                Console.WriteLine($"      hint        我 {Show(m.NumericHint)}            参考 {Show(GetStringNullable(azusaRef, "numericDifficultyHint"))}");
                Console.WriteLine($"      rawNumeric  我 {Show(m.RawNumeric)}            参考 {Show(GetDouble(azusaRef, "rawNumericDifficulty"))}");
                Console.WriteLine($"      star        我 {m.Star:F9}         参考 {GetDouble(azusaRef, "star"):F9}");

                if (AzusaDiff.CalculateDaniel(text) is { } d)
                    Console.WriteLine($"      daniel      star 我 {d.Star:F9} / 参考 {GetDouble(entry.GetProperty("daniel"), "star"):F9}   [{d.Label}]");

                // 顺带把 mixed 打出来，报告里要说明「该信谁」
                if (entry.TryGetProperty("mixed", out var mixed))
                {
                    Console.WriteLine(
                        $"      mixed（不是我方实现）[{GetString(mixed, "estDiff")}] via {GetString(mixed, "actualEstimatorAlgorithm")}");
                }
            }
        }

        // ==================== 中间量逐段对照 ====================

        /// <summary>
        /// 逐段对照 Azusa 的**中间量**（primaryNumeric / blendNumeric / calibratedNumeric /
        /// curveGapResidual / outputNumeric / postCurveGapResidual / finalNumeric /
        /// curveStats / blend 门控 / 两条 HO 分支的 Sunny 参考）。
        ///
        /// 参考是 <c>测试\sunny_ref\_azusa_debug_ref.json</c>（由 <c>_azusa_debug_ref.mjs</c> 生成，
        /// **不改也不覆盖** <c>ref_dump.json</c>）。之所以要这一层：最终标签是离散的，
        /// 有可能「中间量偏了但恰好落在同一档」—— 逐段对照能挡住这种假通过。
        ///
        /// ⚠️ JS 那边的 debug 字段大多被 <c>fmt4()</c> 取到 4 位小数、<c>blend</c> 门控取到
        ///    4 位字符串、还有几个是 <c>toFixed(2)</c> —— 所以比对的容差按**参考侧的有效位数**定，
        ///    不是移植精度不够。
        /// </summary>
        private static int CompareDebug(out string detail)
        {
            var sb = new StringBuilder();
            string file = Path.Combine(refDir, "_azusa_debug_ref.json");

            sb.AppendLine();
            sb.AppendLine("  ── Azusa 中间量逐段对照（_azusa_debug_ref.json）──");

            if (!File.Exists(file))
            {
                sb.AppendLine("    （找不到 _azusa_debug_ref.json —— 跑 node 测试\\sunny_ref\\_azusa_debug_ref.mjs 生成）");
                detail = sb.ToString();
                return 0;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(file));

            int mismatch = 0;
            double worst = 0;
            string worstWhere = "";

            // 字段名 → 允许的误差（参考侧的有效位数决定）
            var fields = new (string Name, double Tol)[]
            {
                ("primaryNumeric", 1e-9),
                ("blendNumeric", 1e-9),
                ("danielNumeric", 1e-9),
                ("danielNumericForBlend", 1e-9),
                ("sunnyNumeric", 1e-9),
                ("calibratedNumeric", 1e-9),
                ("curveGapResidual", 1e-9),
                ("outputNumeric", 1e-9),
                ("postCurveGapResidual", 1e-9),
                ("finalNumeric", 1e-9),
                ("anchorImbalance", 1e-9),
                ("chordRate", 1e-9),
                ("jackQ95", 1e-9),
                ("lowGateSource", 1e-9),
                ("lowGate", 1e-9),
                ("highGate", 1e-9),
                ("lowBase", 1e-9),
                ("highBase", 1e-9),
            };

            foreach (var entry in doc.RootElement.EnumerateArray())
            {
                string sub = entry.GetProperty("dir").GetString() ?? "";
                string name = entry.GetProperty("file").GetString() ?? "";
                string path = Path.Combine(refDir, sub, name);

                if (!File.Exists(path))
                    continue;

                string text = File.ReadAllText(path);

                // ---- noHO（= ref_dump.json 里 azusa 那组）----
                var mine = AzusaDiff.Calculate(text);

                if (mine == null)
                {
                    sb.AppendLine($"    ✗ {sub}/{name}：我方返回 null");
                    mismatch++;
                    continue;
                }

                var dbg = AzusaDiff.LastDebug;

                var refNoHo = entry.GetProperty("azusaNoHo");
                var refDbg = refNoHo.TryGetProperty("debug", out var d) && d.ValueKind == JsonValueKind.Object
                    ? d : default;

                bool bad = false;
                var perField = new StringBuilder();

                foreach (var (field, tol) in fields)
                {
                    double? rv = GetDouble(refDbg, field);

                    if (rv == null)
                        continue;

                    if (!dbg.TryGetValue(field, out double? mv) || mv == null)
                    {
                        perField.Append($"{field}=<缺> vs {rv}  ");
                        bad = true;
                        continue;
                    }

                    double delta = Math.Abs(mv.Value - rv.Value);

                    if (delta > worst)
                    {
                        worst = delta;
                        worstWhere = $"{sub}/{name}:{field}";
                    }

                    if (delta > tol)
                    {
                        perField.Append($"{field}={mv.Value:G17} vs {rv.Value:G17}  ");
                        bad = true;
                    }
                }

                // ---- HO 分支（计数器默认设置下走的那条）：只核 Sunny 参考 ----
                // ⚠️ 非 4K 的谱面 Azusa 在拿到 taps 之前就 return Invalid 了，**根本不会去
                //    调 Sunny/Daniel**（JS 的短路顺序：columnCount !== 4 → buildErrorResult）。
                //    所以这种图上我方 debug 是空的 —— 参考侧那几个 HO.sunnyStar 是我们在
                //    mjs 里单独跑 Sunny 得到的，不能拿来当「我方差了」的证据。
                bool refShortCircuits = refNoHoTryDebugIsEmpty(refDbg);

                var mineHo = AzusaDiff.CalculateWithSunnyReferenceHo(text);
                var dbgHo = AzusaDiff.LastDebug;
                var refHo = entry.GetProperty("azusaHo");
                var refHoDbg = refHo.TryGetProperty("debug", out var dh) && dh.ValueKind == JsonValueKind.Object
                    ? dh : default;

                // sunnyStarExact 是 JS 用 runSunnyEstimatorFromText 直接跑出来的精确 star
                double? refHoStar = refShortCircuits ? null : GetDouble(refHo, "sunnyStarExact");
                double? refHoNum = GetDouble(refHoDbg, "sunnyNumeric");

                if (refHoStar != null && mineHo != null)
                {
                    if (!dbgHo.TryGetValue("sunnyStar", out double? hoStar) || hoStar == null)
                    {
                        perField.Append($"HO.sunnyStar=<缺> vs {refHoStar}  ");
                        bad = true;
                    }
                    else
                    {
                        double delta = Math.Abs(hoStar.Value - refHoStar.Value);

                        if (delta > worst)
                        {
                            worst = delta;
                            worstWhere = $"{sub}/{name}:HO.sunnyStar";
                        }

                        if (delta > 1e-9)
                        {
                            perField.Append($"HO.sunnyStar={hoStar.Value:G17} vs {refHoStar.Value:G17}  ");
                            bad = true;
                        }
                    }
                }

                // ⚠️ C# 的明确赋值规则：不能写成 `A != null && dbg.TryGetValue(k, out var v) && v != null`
                //    —— 短路时 v 未赋值，编译器直接报 CS0165。所以先声明再单独取值。
                double? hoNum = null;

                if (refHoNum != null)
                    dbgHo.TryGetValue("sunnyNumeric", out hoNum);

                if (refHoNum != null && hoNum != null)
                {
                    double delta = Math.Abs(hoNum.Value - refHoNum.Value);

                    if (delta > worst)
                    {
                        worst = delta;
                        worstWhere = $"{sub}/{name}:HO.sunnyNumeric";
                    }

                    if (delta > 1e-9)
                    {
                        perField.Append($"HO.sunnyNumeric={hoNum.Value:G17} vs {refHoNum.Value:G17}  ");
                        bad = true;
                    }
                }

                // HO 分支下 primaryNumeric / finalNumeric 也该跟 JS 一致
                // （primary 不受 HO 影响；final 会变，所以参考侧给的是 HO 的 final）
                double? refHoFinal = GetDouble(refHoDbg, "finalNumeric");
                double? hoFinal = null;

                if (refHoFinal != null)
                    dbgHo.TryGetValue("finalNumeric", out hoFinal);

                if (refHoFinal != null && hoFinal != null)
                {
                    double delta = Math.Abs(hoFinal.Value - refHoFinal.Value);

                    if (delta > worst)
                    {
                        worst = delta;
                        worstWhere = $"{sub}/{name}:HO.finalNumeric";
                    }

                    if (delta > 1e-9)
                    {
                        perField.Append($"HO.finalNumeric={hoFinal.Value:G17} vs {refHoFinal.Value:G17}  ");
                        bad = true;
                    }
                }

                // 顺带核一下 estDiff 在 HO 分支下也一致（计数器默认设置走这条）
                string refHoLabel = GetString(refHo, "estDiff");

                if (mineHo != null && !string.Equals(mineHo.Value.Label, refHoLabel, StringComparison.Ordinal))
                {
                    perField.Append($"HO.estDiff=[{mineHo.Value.Label}] vs [{refHoLabel}]  ");
                    bad = true;
                }

                if (bad)
                {
                    mismatch++;
                    sb.AppendLine($"    ✗ {sub}/{name}");
                    sb.AppendLine($"        {perField}");
                }
                else
                {
                    sb.AppendLine($"    ✓ {sub}/{name,-32} 中间量全部一致");
                }
            }

            sb.AppendLine($"    中间量最大误差 {worst:E3}"
                          + (worstWhere.Length > 0 ? $"（{worstWhere}）" : "")
                          + $"，不一致 {mismatch} 张");

            detail = sb.ToString();
            return mismatch;
        }

        /// <summary>
        /// 参考侧这份 debug 是不是「空壳」（Invalid 结果时 JS 的 debug 只有 {code, message}，
        /// 一个数值字段都没有）—— 用来判断这张图是否在 4K 检查那里就短路了。
        /// </summary>
        private static bool refNoHoTryDebugIsEmpty(JsonElement refDbg)
            => refDbg.ValueKind != JsonValueKind.Object
               || !refDbg.TryGetProperty("primaryNumeric", out _);

        // ==================== 压力谱面交叉验证 ====================

        /// <summary>
        /// 用一批**压力谱面**（<c>测试\sunny_ref\_azusa_stress\*.osu</c>，34 张）做更宽的交叉验证。
        ///
        /// 为什么要这一层：<c>ref_dump.json</c> 只有 13 张，Azusa 的档位是**离散**的 ——
        /// 有可能中间量偏了但恰好落进同一档。压力谱面专门去踩那些分支（和弦挤压 chordjackBoost、
        /// 列不平衡 anchorImbalance、lnRatio 扫过 0.18、段落空隙、jack、极快/极慢、
        /// OD 扫描、键数 5/6/7/8/9/10、minNotes=80 的边界、lengthBoost cap）。
        ///
        /// 参考是 <c>_azusa_stress_ref.json</c>（由 <c>_azusa_stress_ref.mjs</c> 跑原版 JS 生成，
        /// 这份**没有**经过 dump_ref 的 clean()，所以是 double 全精度）。
        /// 只比**离散量**（estDiff / hint / 键数 / num-与-raw 的 null 性）——
        /// 数值本身在那边是未取整的原始 double，跟 13 张那批的基准精度不一样，不混着判。
        /// </summary>
        private static int CompareStress(out string detail)
        {
            var sb = new StringBuilder();
            string refFile = Path.Combine(refDir, "_azusa_stress_ref.json");
            string chartDir = Path.Combine(refDir, "_azusa_stress");

            sb.AppendLine();
            sb.AppendLine("  ── 压力谱面交叉验证（_azusa_stress\\*.osu，34 张）──");

            if (!File.Exists(refFile) || !Directory.Exists(chartDir))
            {
                sb.AppendLine("    （找不到 _azusa_stress —— 跑 node 测试\\sunny_ref\\_azusa_gen_stress.mjs 和 _azusa_stress_ref.mjs）");
                detail = sb.ToString();
                return 0;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(refFile));

            int mismatch = 0;
            int count = 0;

            foreach (var entry in doc.RootElement.EnumerateArray())
            {
                string file = entry.GetProperty("file").GetString() ?? "";
                string path = Path.Combine(chartDir, file);

                if (!File.Exists(path))
                {
                    sb.AppendLine($"    ✗ {file}：找不到谱面");
                    mismatch++;
                    continue;
                }

                string text = File.ReadAllText(path);
                count++;

                var problems = new StringBuilder();

                CheckOne(entry.GetProperty("azusaNoHo"), AzusaDiff.Calculate(text), "noHO", problems);

                var mineHo = AzusaDiff.CalculateWithSunnyReferenceHo(text);
                CheckOne(entry.GetProperty("azusaHo"), mineHo, "HO", problems);

                CheckDaniel(entry.GetProperty("daniel"), AzusaDiff.CalculateDaniel(text), problems);

                if (problems.Length > 0)
                {
                    mismatch++;
                    sb.AppendLine($"    ✗ {file}");
                    sb.AppendLine($"        {problems}");
                }
            }

            sb.AppendLine($"    共 {count} 张，不一致 {mismatch} 张");
            detail = sb.ToString();
            return mismatch;
        }

        /// <summary>核一条 Azusa 结果里的离散量。</summary>
        private static void CheckOne(JsonElement refResult, AzusaDiff.Result? mine, string tag, StringBuilder problems)
        {
            string refLabel = GetString(refResult, "estDiff");

            if (mine == null)
            {
                problems.Append($"{tag}: 我方 null ；");
                return;
            }

            var m = mine.Value;

            if (!string.Equals(m.Label, refLabel, StringComparison.Ordinal))
                problems.Append($"{tag}.estDiff=[{m.Label}] vs [{refLabel}] ；");

            if (!string.Equals(m.NumericHint, GetStringNullable(refResult, "numericDifficultyHint"), StringComparison.Ordinal))
                problems.Append($"{tag}.hint={Show(m.NumericHint)} vs {Show(GetStringNullable(refResult, "numericDifficultyHint"))} ；");

            if (m.Columns != GetInt(refResult, "columnCount"))
                problems.Append($"{tag}.columns={m.Columns} vs {GetInt(refResult, "columnCount")} ；");

            // ⚠️ 只比 null 性，不比数值本身（参考侧是未取整的原始 double，精度基准和 13 张那批不同）
            if ((m.Numeric == null) != (GetDouble(refResult, "numericDifficulty") == null))
                problems.Append($"{tag}.numeric 的 null 性不一致 ；");

            if ((m.RawNumeric == null) != (GetDouble(refResult, "rawNumericDifficulty") == null))
                problems.Append($"{tag}.rawNumeric 的 null 性不一致 ；");

            // Invalid 结果时 JS 的 star 是 NaN（JSON 里 null）
            bool refStarNull = GetDouble(refResult, "star") == null;

            if (refStarNull != double.IsNaN(m.Star))
                problems.Append($"{tag}.star 的 NaN 性不一致（我 {m.Star}） ；");
        }

        /// <summary>核一条 Daniel 结果的离散量（star 是原始 double，只比离散部分 + 1e-9 容差）。</summary>
        private static void CheckDaniel(JsonElement refResult, AzusaDiff.Result? mine, StringBuilder problems)
        {
            string refLabel = GetString(refResult, "estDiff");

            if (mine == null)
            {
                problems.Append("daniel: 我方 null ；");
                return;
            }

            var m = mine.Value;

            if (!string.Equals(m.Label, refLabel, StringComparison.Ordinal))
                problems.Append($"daniel.estDiff=[{m.Label}] vs [{refLabel}] ；");

            if (!string.Equals(m.NumericHint, GetStringNullable(refResult, "numericDifficultyHint"), StringComparison.Ordinal))
                problems.Append($"daniel.hint={Show(m.NumericHint)} vs {Show(GetStringNullable(refResult, "numericDifficultyHint"))} ；");

            if (m.Columns != GetInt(refResult, "columnCount"))
                problems.Append($"daniel.columns={m.Columns} vs {GetInt(refResult, "columnCount")} ；");

            if ((m.Numeric == null) != (GetDouble(refResult, "numericDifficulty") == null))
                problems.Append($"daniel.numeric 的 null 性不一致 ；");

            double? refStar = GetDouble(refResult, "star");
            bool refStarNull = refStar == null;

            if (refStarNull != double.IsNaN(m.Star))
                problems.Append($"daniel.star 的 NaN 性不一致（我 {m.Star}） ；");
            else if (!refStarNull)
            {
                // 参考这份没经过 clean()，是全精度 double → 这里可以卡 1e-9
                double delta = Math.Abs(m.Star - refStar.Value);

                if (delta > eps)
                    problems.Append($"daniel.star={m.Star:G17} vs {refStar.Value:G17} （Δ={delta:E2}） ；");
            }
        }

        // ==================== JSON 取值小工具（区分「缺字段」「null」「有值」）====================

        private static string GetString(JsonElement e, string name)
            => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? ""
                : "";

        private static string? GetStringNullable(JsonElement e, string name)
            => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()
                : null;

        private static double? GetDouble(JsonElement e, string name)
            => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
                ? v.GetDouble()
                : null;

        private static int GetInt(JsonElement e, string name)
            => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
                ? v.GetInt32()
                : 0;

        private static string Show(double? v) => v == null ? "null" : v.Value.ToString("F6", CultureInfo.InvariantCulture);

        private static string Show(string? v) => v == null ? "null" : $"\"{v}\"";

        /// <summary>JS/JSON 里 null 和数值的差异也要算成误差（不能悄悄跳过）。</summary>
        private static double NumDelta(double? mine, double? reference)
        {
            if (mine == null && reference == null)
                return 0;

            if (mine == null || reference == null)
                return 1;

            return Math.Abs(mine.Value - reference.Value);
        }
    }
}
