using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// 「这张图的难度」—— 把本地那几套估算器拼成人话，**口径和真机上那个计数器卡片对齐**。
    ///
    /// 卡片上每一项的真实来源（2026-10-02 用 node 跑原版 JS 在真机上复现过，
    /// 见 <c>测试\sunny_ref\run_pipeline.mjs</c> / <c>dump_ref.mjs</c>）：
    ///
    /// | 卡片上 | 谁算的 | 我们这边 |
    /// |---|---|---|
    /// | 大数字 `3.86`（SR） | Sunny `sunnyAlgorithm.calculate` | <see cref="SunnyDiff"/> |
    /// | `LN%: 7.9%` / `Keys: 4` | 同上（lnRatio / columnCount） | 同上 |
    /// | 右上 `Reform 4 low` | **Azusa**（`mixedEstimator` 的 RC 分支路由） | <see cref="AzusaDiff"/> |
    /// | 右上小字 `{AZUSA} ESTIMATE DIFFICULTY(3.52)` | Azusa 的 `numericDifficulty` | 同上 |
    /// | 右上第二行 `< LN 5 mid` | **LN 窗口** `sunnyWindowAlgorithm.calculateLN` 的 star 查 LN 区间表 | <see cref="SunnyLnDiff"/> + <see cref="ManiaDan"/> |
    /// | 左下 `RC` 标签 | `modeTagFromLnRatio(lnRatio)` | 这里 |
    ///
    /// ⚠️ 什么时候**对不上**（要说清、别装）：
    ///   • 4K 且 lnRatio ≥ 0.15 且 Sunny 星数 &lt; 9：卡片的 RC 档位走的是 **Companella**（要 MSD +
    ///     ONNX 模型，我们的依赖里没有），我们只能退回家底区间表，会差半档到一档；
    ///   • 4K 的 RC 分支里如果 Roxy 可用（大概 Alpha 以上），卡片会改用 Roxy（也要 MSD），
    ///     我们只有 Azusa —— Azusa 数值偏高时给个提醒。
    ///   两种情况都会在 <see cref="MapDifficultyReport.RcNote"/> 里写出来，让她**如实**带上。
    /// </summary>
    public sealed class MapDifficultyReport
    {
        /// <summary>图名（Artist - Title [难度名]），写进难度行防她拿别的图的数答。</summary>
        public string MapName = "";

        /// <summary>
        /// 这份报告**属于哪张图**的指纹（见 <see cref="MapDifficulty.KeyOf"/>）。
        ///
        /// ⚠️ 没有这个字段时踩过实锤（2026-10-02 真机 15:20）：`report` 是**带粘性的缓存** ——
        ///    两张图之间只赋值、从不清空，于是主人换到《Fractured Angel》问难度，
        ///    她手里那份报告还是**上一张**的，行里那句「（就是现在这张，别拿别的图的数）」
        ///    反而把她钉死在旧图上。现在取用前必须核对指纹。
        /// </summary>
        public string Key = "";

        /// <summary>键数（4K / 7K…）。</summary>
        public int Columns;

        /// <summary>本地 rework 难度（= 卡片上那个大数字，Sunny 刻度）。</summary>
        public double SunnyStar;

        /// <summary>长条占比（= 卡片上的 `LN%`，Sunny 口径）。</summary>
        public double SunnyLnRatio;

        /// <summary>米档位（卡片右上第一行）。</summary>
        public string RcLabel = "";

        /// <summary>米档位是谁算的：`Azusa` / `Daniel` / `区间表`。</summary>
        public string RcSource = "";

        /// <summary>口径提醒（对不上的情况才非空；她会如实带一句）。</summary>
        public string RcNote = "";

        /// <summary>Azusa / Daniel 的数值（卡片右上小字那个）。</summary>
        public double? Numeric;

        /// <summary>面档位（卡片右上第二行，可能没有）。</summary>
        public string? LnLabel;

        /// <summary>LN 窗口算出来的 LN 星数。</summary>
        public double? LnStar;

        /// <summary>LN 段落占比（0~1，LN 窗口口径）。</summary>
        public double? LnPartsRatio;

        /// <summary>
        /// 段落构成：RC / Mix / HB / LN 各占**百分之多少**（界面上那排小胶囊就是这个）。
        /// 由 LN 窗口的 `typePercentageData`（是**计数**）换算来，见 <see cref="typePercentages"/>。
        /// </summary>
        public List<KeyValuePair<string, double>> TypePercentages = new();

        /// <summary>谱面分类标签（`RC` / `LN` / `Mix`，照抄 `modeTagFromLnRatio`）。</summary>
        public string ModeTag = "";

        /// <summary>键型（PatternAnalyzer 那套标签，已经是人话）。</summary>
        public string PatternTags = "";

        /// <summary>
        /// **键型明细**（面板卡片那一大块）：主类别 + 前几个类别各自的具体类型百分比，
        /// 例如 `主类别「Jacky WC Tech」；Wildcard「Jacky WC 55.8%、Speedy WC 28.3%」；…`。
        ///
        /// 由 <see cref="PatternDiff"/>（计数器 `js/patterns/*` 的移植）算；算不出来就是空串。
        /// ⚠️ 用户要求「问她某些确切数据（比如具体某种键型）要答得出来」——
        ///    这一行就是给她逐项回答用的，术语也因此进了"可以说"的白名单（见 <see cref="SwaetPatternGate"/>）。
        /// </summary>
        public string PatternDetail = "";

        /// <summary>
        /// **按键型变化切开的段落**（2026-11-07 新读谱系统）。
        ///
        /// 每段有自己单独跑的 rework 星数、键型、密度和「开场 / 中段 / 收尾 + 缓 / 常规 / 偏难 / 高压」标签。
        /// ⚠️ 这是他**问起分段/哪段难**时才准引用的背景资料；平时聊天只能用
        ///    <see cref="ChartSegments.Result.DescribeBackground"/> 里那种不带数字的手感。
        /// </summary>
        public ChartSegments.Result? Segments;

        /// <summary>
        /// 这张图是不是**真的读到了 .osu 原文**。
        /// false = 退回老路子（只有 Sunny 那几个数，米档位来自区间表、和面板卡片对不上）——
        /// 日志里必须显眼，别再出现"静默退化还查不出原因"（见 <see cref="BeatmapText"/> 的注释）。
        /// </summary>
        public bool TextAvailable;

        /// <summary>
        /// 这一局带的 mod（缩写串，例如 `DT` / `HRDT`；没带就是空 = NM）。
        /// 用户 2026-10-03 第 3 条：**加了 mod 就要按加完 mod 的地图数据算**。
        /// </summary>
        public string Mods = "";

        /// <summary>算这份报告时用的速度倍率（DT/NC = 1.5，HT/DC = 0.75；没带就是 1）。</summary>
        public double SpeedRate = 1.0;

        /// <summary>
        /// lazer 的**官方星数**（`BeatmapInfo.StarRating`）。只用于回答「这张图多少星」——
        /// ⚠️ 它和 rework 难度是**两套刻度**，绝不许混着当难度说（踩坑 91）。
        /// </summary>
        public double OfficialStar;

        /// <summary>
        /// 米/面档位是不是**按谱面原文**估的。
        ///
        /// ⚠️ v0.4.38 起**不再**因为"带了 mod"就置 true：Azusa / Daniel / LN 窗口三条路现在都吃
        ///    mod（`speedRate` + 换算后的 OD），和原版 JS 逐位一致（630 项对照，误差 0）。
        ///    留着这个字段只为兼容老调用点（真机上已经没有地方会把它置 true 了）。
        /// </summary>
        public bool TierFromRawText;

        /// <summary>人话一行（给日志）。</summary>
        public string LogLine = "";
    }

    public static class MapDifficulty
    {
        /// <summary>计数器 `patterns/config.js` 的阈值（照抄）。</summary>
        private const double ln_mode_low = 0.15;
        private const double ln_mode_high = 0.9;

        /// <summary>Azusa 数值到这个量级时，卡片很可能改用 Roxy（RC 分支的偏好判断）。</summary>
        private const double roxy_scope_hint = 10.8;

        /// <summary>
        /// 算一份完整的难度报告。
        /// </summary>
        /// <param name="osuText">.osu 原文（<see cref="BeatmapText.TryRead"/> 拿的）。拿不到就退回 <paramref name="fallbackNotes"/> 那条老路。</param>
        /// <param name="mapName">Artist - Title [难度名]。</param>
        /// <param name="keysFallback">lazer 给的键数（没文本时用）。</param>
        /// <param name="odFallback">lazer 给的原始 OD（没文本时用）。</param>
        /// <param name="fallbackNotes">lazer 给的音符表（没文本时用）。</param>
        /// <param name="patternTags">键型标签（PatternAnalyzer 算好的，可能为空）。</param>
        /// <param name="mapKey">这份报告属于哪张图（<see cref="KeyOf"/>；不传就是空串 = 认不出是哪张图）。</param>
        public static MapDifficultyReport? Compute(
            string? osuText,
            string mapName,
            int keysFallback,
            double odFallback,
            IReadOnlyList<SunnyDiff.Note>? fallbackNotes,
            string patternTags = "",
            string mapKey = "",
            double speedRate = 1.0,
            string? odFlag = null,
            string modsText = "",
            double officialStar = 0)
        {
            try
            {
                var report = new MapDifficultyReport
                {
                    MapName = mapName,
                    Key = mapKey ?? "",
                    PatternTags = patternTags ?? "",
                };

                // ---- 1) Sunny：卡片大数字 + LN% ----
                int keys;
                double od;
                IReadOnlyList<SunnyDiff.Note> notes;

                ParsedChart? parsed = null;

                if (!string.IsNullOrWhiteSpace(osuText))
                {
                    var parser = new OsuTextParser(osuText!);
                    parser.Process();
                    parsed = parser.GetParsedData();

                    if (parsed.ColumnCount <= 0 || parsed.Columns.Count == 0)
                        return null;

                    keys = parsed.ColumnCount;
                    od = parsed.Od >= 0 ? parsed.Od : odFallback;
                    notes = notesFrom(parsed);
                    report.TextAvailable = true;
                }
                else
                {
                    if (fallbackNotes == null || fallbackNotes.Count == 0 || keysFallback <= 0)
                        return null;

                    keys = keysFallback;
                    od = odFallback;
                    notes = fallbackNotes;
                }

                // ★ mod 口径：rate（DT/HT/NC/DC 或 lazer 的 speed_change）+ OD 换算（HR/EZ/DA）
                //   ——**照抄计数器**（`modData.js` + `sunnyAlgorithm.js` 那三行），见 SwaetMods。
                // ★ 用户 2026-10-03：「rework 也要算上 DT 或其他 mod 情况下 LN 的数据」——
                //   所以 **Sunny / LN 窗口 / Azusa / Daniel 四条路都要吃同一份 mod**（原版 JS 都是这样：
                //   `calculate(osuText, speedRate, odFlag, …)`、`runAzusaEstimatorFromText(osuText, options)`）。
                report.Mods = modsText ?? "";
                report.SpeedRate = speedRate;
                report.OfficialStar = officialStar;
                double odForCalc = SwaetMods.OdWithFlag(od, odFlag);

                var sunny = SunnyDiff.Calculate(notes, keys, odForCalc, speedRate);

                if (sunny == null)
                    return null;

                // ★ 带 mod 时仍然提醒一句口径（数据已经全按 mod 算了，但"和面板卡片可能差半档"这件事不变）。
                if (modsText.Length > 0 && (odFlag != null || Math.Abs(speedRate - 1.0) > 1e-6))
                {
                    string extra = $"这次带了 mod（{modsText}"
                                   + (Math.Abs(speedRate - 1.0) > 1e-6 ? $" ×{speedRate:F2}" : "")
                                   + "）：rework / 米档 / 面档（LN）都已按 mod 算过";

                    report.RcNote = report.RcNote.Length > 0 ? report.RcNote + "；" + extra : extra;
                }

                report.Columns = sunny.Value.Columns;
                report.SunnyStar = sunny.Value.Star;
                report.SunnyLnRatio = sunny.Value.LnRatio;
                report.ModeTag = modeTag(report.SunnyLnRatio);

                // ---- 2) LN 窗口：面档位 + LN 段落占比 + RC/LN/HB/Mix 占比 ----                if (!string.IsNullOrWhiteSpace(osuText))
                {
                    // ★ mod 一路传给 LN 窗口（JS：calculateLN(osuText, speedRate, odFlag, …)）
                    var ln = SunnyLnDiff.Calculate(osuText!, enableAnalyzeLn: true, speedRate, odFlag);

                    if (ln != null)
                    {
                        report.LnStar = ln.Value.LnStar;
                        report.LnPartsRatio = ln.Value.LnPartsRatio;
                        report.TypePercentages = typePercentages(ln.Value.TypePercentages);

                        // 照抄 sunnyWindowEstimator.js:25 的 shouldShowLN
                        bool shouldShowLn = report.SunnyLnRatio > ln_mode_low
                                            || (ln.Value.LnStar > 1.5 && ln.Value.LnStar > report.SunnyStar * 0.7)
                                            || ln.Value.LnPartsRatio > 0.3;

                        if (shouldShowLn && ln.Value.LnStar > 0)
                            report.LnLabel = ManiaDan.Classify(true, ln.Value.LnStar);
                    }

                    // ---- 2.5) 键型明细（面板卡片那一大块：Wildcard/Density/Coordination/Stream/Chordstream/Jacks）----
                    try
                    {
                        var patternDetail = PatternDiff.Calculate(osuText!);

                        if (patternDetail != null)
                            report.PatternDetail = describePattern(patternDetail);
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "算键型明细失败（已忽略）");
                    }
                }

                // ---- 3) 米档位：优先和卡片同源（Azusa / Daniel），拿不到就退回家底区间表 ----
                bool isLnBranch = report.SunnyLnRatio >= ln_mode_low;

                AzusaDiff.Result? azusa = null;

                if (!string.IsNullOrWhiteSpace(osuText) && report.Columns == 4)
                    azusa = AzusaDiff.Calculate(osuText!, speedRate, odFlag);

                if (azusa != null && azusa.Value.Numeric != null && !isLnBranch)
                {
                    // mixedEstimator.js:240-264：lnRatio < 0.15 → RC 分支 → Roxy 不可用就 Azusa
                    report.RcLabel = azusa.Value.Label;
                    report.RcSource = "Azusa";
                    report.Numeric = azusa.Value.Numeric;

                    if (azusa.Value.Numeric.Value >= roxy_scope_hint)
                        report.RcNote = "这个段位偏高，面板可能改用另一套模型，档位会差半档到一档";
                }
                else if (!string.IsNullOrWhiteSpace(osuText) && report.Columns == 4 && isLnBranch && report.SunnyStar >= 9)
                {
                    // mixedEstimator.js:308-319：LN 分支且星数 ≥ 9 → Daniel
                    var daniel = AzusaDiff.CalculateDaniel(osuText!, speedRate, odFlag);

                    if (daniel != null && daniel.Value.Numeric != null)
                    {
                        report.RcLabel = daniel.Value.Label;
                        report.RcSource = "Daniel";
                        report.Numeric = daniel.Value.Numeric;
                    }
                    else
                    {
                        report.RcLabel = ManiaDan.Classify(false, report.SunnyStar);
                        report.RcSource = "区间表";
                    }
                }
                else
                {
                    report.RcLabel = ManiaDan.Classify(false, report.SunnyStar);
                    report.RcSource = "区间表";

                    if (report.Columns == 4 && isLnBranch)
                        report.RcNote = "面板这一支用的是另一套模型（Companella），档位会差半档到一档";
                }

                // ---- 3.5) 按键型变化分段，再逐段跑 rework（2026-11-07 / 12-12 改）----
                //   必须放在 RcLabel 之后：段位要用「整图档位 + 段星差」平移，整图档位这时才定下来。
                //   ⚠️ 段星数每段单独跑 Sunny，但用整图长度因子，和整图同刻度；
                //      整图难度仍然以 report.SunnyStar 为准（见 ChartSegments 的注释）。
                try
                {
                    report.Segments = ChartSegments.Analyze(notes, keys, odForCalc, speedRate, report.SunnyStar,
                                                            sunny.Value.LengthFactor, report.RcLabel);

                    if (report.Segments != null)
                    {
                        SwaetLog.Log($"[分段] {mapName} → {report.Segments.Segments.Count} 段；"
                                     + $"整体走向：{report.Segments.Shape}");
                    }
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, "分段失败（整图难度照常给，只是没有分段）");
                }

                report.LogLine = buildLogLine(report);
                return report;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "算这张图的难度报告失败（已忽略）");
                return null;
            }
        }

        /// <summary>
        /// 一张谱面的**指纹** —— 用来判断手里那份报告到底是不是"现在这张图"的。
        ///
        /// 写法必须和 <c>SwaetIdle.currentSelectionKey()</c> 一致（换图检测、缓存键都用它）：
        /// <c>OnlineID|ID|难度名|曲名</c>。读不到就返回空串（空串 = 认不出，谁也别拿它当"同一张图"）。
        /// </summary>
        public static string KeyOf(osu.Game.Beatmaps.IBeatmapInfo? info)
        {
            if (info == null)
                return "";

            try
            {
                // 接口上没有 ID（只有 OnlineID），concrete 的 BeatmapInfo 才有 —— 它是本地图的主键，
                // 有就带上（同一张图的两个难度靠 DifficultyName 已经分开了，带 ID 只是更保险）。
                string localId = info is osu.Game.Beatmaps.BeatmapInfo concrete ? concrete.ID.ToString() : "";

                return $"{info.OnlineID}|{localId}|{info.DifficultyName}|{info.Metadata?.Title}";
            }
            catch
            {
                return "";
            }
        }

        /// <summary>一张谱面的显示名（<c>Artist - Title [难度名]</c>）。</summary>
        public static string NameOf(osu.Game.Beatmaps.IBeatmapInfo? info)
        {
            if (info == null)
                return "";

            try
            {
                return $"{info.Metadata?.Artist} - {info.Metadata?.Title} [{info.DifficultyName}]";
            }
            catch
            {
                return "";
            }
        }

        /// <summary>
        /// 便利入口：把 lazer 那边的谱面对象直接喂进来（选歌 / 打图两条路都用它）。
        /// .osu 原文拿得到就走新算法（Azusa + LN 窗口），拿不到就退回原来那条 Sunny 老路。
        /// </summary>
        public static MapDifficultyReport? ComputeForBeatmap(
            osu.Game.Beatmaps.WorkingBeatmap? map,
            osu.Game.Beatmaps.IBeatmap? playable,
            string mode,
            int keys,
            double od,
            string patternTags = "",
            ModContext mods = default,
            double officialStar = 0)
        {
            string? osuText = BeatmapText.TryRead(map);
            var notes = playable != null ? PatternAnalyzer.ExtractSunnyNotes(playable, mode, keys) : null;

            double speedRate = mods.SpeedRate > 0 ? mods.SpeedRate : 1.0;
            string? odFlag = mods.OdFlag;
            string modsText = mods.Acronyms ?? "";

            string mapName = "";
            string mapKey = "";

            try
            {
                var info = map?.BeatmapInfo;

                if (info != null)
                {
                    mapName = NameOf(info);
                    mapKey = KeyOf(info);
                }
            }
            catch
            {
                // 图名/指纹拼不出来就算了（行里会退回「这张图」，取用时也会因为指纹对不上而不给她）
            }

            return Compute(osuText, mapName, keys, od, notes, patternTags, mapKey, speedRate, odFlag, modsText, officialStar);
        }

        /// <summary>把 <see cref="ParsedChart"/> 变成 <see cref="SunnyDiff.Note"/> 表（长条尾时间进 End，普通键 -1）。</summary>
        private static List<SunnyDiff.Note> notesFrom(ParsedChart p)
        {
            var list = new List<SunnyDiff.Note>(p.Columns.Count);

            for (int i = 0; i < p.Columns.Count; i++)
            {
                bool isLn = (p.NoteTypes[i] & 128) != 0;
                list.Add(new SunnyDiff.Note(p.Columns[i], p.NoteStarts[i], isLn ? p.NoteEnds[i] : -1));
            }

            return list;
        }

        /// <summary>
        /// 把 LN 窗口的 `typePercentageData` 变成界面上那排百分比 ——
        /// 照抄 `js/app/hud.js:171 setModeTagAdvanced`：
        ///   1. 第一项固定是 <c>["All", 总数]</c>，先摘出来当分母；
        ///   2. 其余各 <c>× 100 / All</c>；
        ///   3. 只留 &gt; 0 的；
        ///   4. 按计数从多到少排，**并列**时按 <c>MODE_TAG_OPTIONS = ["RC","LN","HB","Mix","SV"]</c>
        ///      的**下标从大到小**（JS 里就是 `indexOf(b) - indexOf(a)`）。
        /// </summary>
        private static List<KeyValuePair<string, double>> typePercentages(IReadOnlyList<KeyValuePair<string, double>> raw)
        {
            var result = new List<KeyValuePair<string, double>>();

            if (raw == null || raw.Count == 0)
                return result;

            double all = 0;
            var rest = new List<KeyValuePair<string, double>>();

            foreach (var kv in raw)
            {
                if (kv.Key == "All")
                    all = kv.Value;
                else
                    rest.Add(kv);
            }

            if (all <= 0)
                return result;

            string[] order = { "RC", "LN", "HB", "Mix", "SV" };

            result = rest
                .Where(kv => kv.Value * 100 / all > 0)
                .OrderByDescending(kv => kv.Value)
                .ThenByDescending(kv => Array.IndexOf(order, kv.Key))
                .Select(kv => new KeyValuePair<string, double>(kv.Key, kv.Value * 100 / all))
                .ToList();

            return result;
        }

        /// <summary>
        /// 把键型分析结果拼成人话一行（**和面板卡片同源**）：
        /// 主类别 + 前 5 个类别（卡片就是画前五条）各自的具体类型百分比。
        ///
        /// ⚠️ 百分比用的是 <see cref="PatternDiff.Result.MergedClusters"/>（卡片视图：同名合并 + 归一化 + 降序），
        ///    所以这里的数字和卡片上印的**一模一样**。
        /// </summary>
        private static string describePattern(PatternDiff.Result p)
        {
            var sb = new StringBuilder();

            if (p.Category.Length > 0)
                sb.Append($"主类别「{p.Category}」");

            foreach (var c in p.MergedClusters.Take(5))
            {
                var types = c.SpecificTypes
                             .Where(kv => kv.Value > 0)
                             .Take(4)
                             .Select(kv => $"{kv.Key} {kv.Value * 100:F1}%");

                string detail = string.Join("、", types);

                sb.Append($"；{c.Pattern}「{(detail.Length > 0 ? detail : "—")}」");
            }

            return sb.ToString();
        }

        /// <summary>照抄 `patterns/config.js` 的 <c>modeTagFromLnRatio</c>。</summary>
        private static string modeTag(double lnRatio)        {
            if (double.IsNaN(lnRatio))
                return "Mix";

            if (lnRatio <= ln_mode_low)
                return "RC";

            if (lnRatio >= ln_mode_high)
                return "LN";

            return "Mix";
        }

        private static string buildLogLine(MapDifficultyReport r)
        {
            var sb = new StringBuilder();
            sb.Append($"rework {r.SunnyStar:F3}（米 {r.RcLabel}，来源 {r.RcSource}");
            sb.Append(r.Numeric != null ? $" 估 {r.Numeric.Value:F2}" : "");
            sb.Append($"，lnRatio {r.SunnyLnRatio:F3}，标签 {r.ModeTag}");

            if (r.LnStar != null)
                sb.Append($"，LN 星 {r.LnStar.Value:F3}" + (r.LnLabel != null ? $"（面 {r.LnLabel}）" : "（太简单/不显示）"));

            if (r.LnPartsRatio != null)
                sb.Append($"，LN 段 {r.LnPartsRatio.Value * 100:F1}%");

            if (r.TypePercentages.Count > 0)
                sb.Append("，占比 " + string.Join(" / ", r.TypePercentages.Select(kv => $"{kv.Key} {kv.Value:F1}%")));

            if (r.PatternDetail.Length > 0)
                sb.Append("，键型 " + r.PatternDetail);

            if (r.Segments != null)
                sb.Append($"，分段 {r.Segments.Segments.Count} 段");

            if (!r.TextAvailable)
                sb.Append("，⚠️ 没读到 .osu 原文（米档位只能退回区间表，和面板卡片会不一致）");

            // 口径提醒也要进日志：不然只看日志会以为"又是退化了"（这张 LN 图就是这种情况）。
            if (r.RcNote.Length > 0)
                sb.Append("，⚠️ " + r.RcNote);

            sb.Append("）");
            return sb.ToString();
        }

        /// <summary>
        /// 给聊天用的一行「这张图的难度」。
        ///
        /// 用户要求：主人问难度/段位时要**如实报数据、不能修饰**，而且
        /// **rework 难度 / 米档位 / 面档位(LN) / 键型一个都不许漏**（2026-10-02 反馈：
        /// 只报了前两项，LN 和键型没提）。所以这里把要报的项写全，并在行尾写死"照抄"。
        ///
        /// ⚠️ <paramref name="r"/>.MapName 一定要在行里：她会**拿前几轮别的图**的数据来答
        ///    （实测：上下文里是 A 图，她报 B 图）。
        /// </summary>
        public static string DescribeForChat(MapDifficultyReport r)
        {
            string who = string.IsNullOrWhiteSpace(r.MapName)
                ? "这张图"
                : $"**「{r.MapName}」**（就是现在这张，别拿别的图的数）";

            var sb = new StringBuilder();

            sb.Append($"（{who}的**难度**（本地按 rework 算法算的，和真机面板上那个计数器卡片同一套口径；"
                      + "官方星数是另一个刻度，别混）：");
            sb.Append($"rework 难度 {r.SunnyStar:F3}");

            sb.Append($"，米档位「{r.RcLabel}」");
            if (r.Numeric != null)
                sb.Append($"（Azusa 估 {r.Numeric.Value:F2}）");

            if (r.RcNote.Length > 0)
                sb.Append($"，⚠️{r.RcNote}");

            sb.Append($"，长条占比 {r.SunnyLnRatio * 100:F1}%");

            if (r.LnLabel != null)
                sb.Append($"，面档位（LN）「{r.LnLabel}」");

            if (r.TypePercentages.Count > 0)
                sb.Append("，段落占比 " + string.Join("、", r.TypePercentages.Select(kv => $"{kv.Key} {kv.Value:F1}%")));

            if (r.PatternTags.Length > 0)
                sb.Append($"，键型：{r.PatternTags}");

            // ★ 键型明细（面板卡片那一块）：用户要求「问她某些确切数据（具体某种键型）要答得出来」。
            //   和卡片同源，所以可以逐项照抄；术语白名单由 SwaetPatternGate 兜底（数据里没有的不许说）。
            if (r.PatternDetail.Length > 0)
                sb.Append($"。**键型明细**（和面板卡片同一套，问起具体的就照这里报）：{r.PatternDetail}");

            // ★ 分段手感（不带数字）。用户 2026-11-07 要求：这段理解要存在信息里，
            //   但**不可直接引用除非被问起**；平时只能把它和主人的话揉在一起。
            if (r.Segments != null && r.Segments.Segments.Count > 0)
                sb.Append('\n').Append(r.Segments.DescribeBackground());

            sb.Append("。他问**难度/段位**时，上面这几项**全都要报**（**原样报**：数字照抄、档位名照抄、键型照抄），"
                      + "不许修饰、不许凑整、不许只报一项；"
                      + "他**只问键型**时，就只报键型那一项（`PatternTags`），别顺带念难度 / 占比；"
                      + "他追问某种键型（「有没有 trill / jumpstream 多少」）就**照着键型明细里的数字答**，"
                      + "明细里没有的项目就说没有/没算出来，**不许自己加**；"
                      // ⚠️ 实测（2026-10-02 离线聊天）：问「jumpstream 占多少」，她拿近似的 **Jumptrill 13.6%** 顶了
                      //    正主 **Jumpstream 53.5%** —— 名字像的东西不许互相替代。
                      + "**问哪个类型就答哪个类型**，不许拿名字相近的顶替（jumpstream ≠ jumptrill、"
                      + "handstream、minitrill 各是各的）。");

            // ⚠️ 这条是给"她之前答过『上面没给』"准备的：数据刚算好时，历史里还躺着她上一句
            //    「上面没给，我不编」，模型会顺着历史继续那么说（实测踩到）。所以明确纠偏。
            sb.Append("⚠️ 你要是之前说过「上面没给 / 还没算出来」，那说的是**当时**；"
                      + "**这一次数据已经给了**，照上面直接报，不要再说不给或不知道。）");

            return sb.ToString();
        }

        /// <summary>
        /// 他**明确问分段 / 哪段难 / 第几段**时，才把这行分段材料塞进上下文。
        ///
        /// ★ 2026-12-13 拆成两种口径：
        ///   • 只问「这段什么键型 / 什么配置」→ 只给**当前段的键型 + 手感**，
        ///     并且写死回答形状；**不给**段星数 / rework / NPS / 百分比
        ///     （用户实锤：问她这段什么键型，她把整份 rework 数据念了出来）；
        ///   • 问难度 / 星数 / 占比 / 分段 rework → 才走 <see cref="ChartSegments.Result.DescribeDetailed"/>。
        /// </summary>
        /// <param name="includeNumbers">他这次是不是真的要数字。</param>
        /// <param name="nowMs">打图时的当前毫秒；用来答「这段 / 刚刚那段」。</param>
        /// <param name="userText">他的原话（判断问的是眼前这段还是整张分段）。</param>
        public static string DescribeSegmentsForData(MapDifficultyReport r, bool includeNumbers = true,
                                                     double? nowMs = null, string? userText = null)
        {
            if (r.Segments == null || r.Segments.Segments.Count == 0)
                return "";

            if (includeNumbers)
            {
                return r.Segments.DescribeDetailed()
                       + "\n（⚠️ 他问「各个部分 / 什么配置 / 分段」时：**按段号逐段报键型 + 段难度**，"
                       + "至少把前 4 段说清楚，别只概括成一句「长条加多押」；"
                       + "社区术语（散点 / 轻切 / 中切 / 强切 / 算叠 / 碎切 / 小纵连 / 纵连 / 切叠 / 叠 / 交互 / 面 / 面纵…）照抄，不要改写成大白话。"
                       + "他点名第几段就只答那一段；他问「这段」时只答当前正在打的那一段。）";
            }

            // ---- 只问键型：给区域（眼前这段 / 整张分段），不给数字 ----
            var sb = new StringBuilder();
            sb.Append("【他问的是**键型 / 这段怎么打**，不是难度数据】\n");

            bool current = nowMs.HasValue && ChartSegments.AsksCurrentSegment(userText);

            if (current)
            {
                string line = r.Segments.DescribeNow(nowMs!.Value);

                if (line.Length == 0)
                    line = r.Segments.DescribeAt(nowMs.Value);

                sb.Append(line).Append('\n');
                sb.Append("（回答形状：先说「这段是……（键型）」，再补一句**你的判断**（手型 / 耐力 / 换手 / 读谱）。")
                  .Append("**不要解释这个键型是什么，也不要拆成「三押 / 双押」**；")
                  .Append("**不要**报段号、时间、难度数字，也别把整张分段表念一遍；")
                  .Append("他问的是眼前这段，就只说这一段。1~2 句。）");
            }
            else
            {
                sb.Append(r.Segments.DescribeForPrompt()).Append('\n');
                sb.Append("（他问「各个部分 / 每段」时，才按段号逐段说键型；每段一句「第几段是……（键型），……（难在哪）」；")
                  .Append("**不要**报难度数字 —— 他没问难度。他点名第几段就只答那一段。）");
            }

            return sb.ToString();
        }

        /// <summary>
        /// **随时可查的分段备查表**（2026-11-07 用户反馈）：
        /// 她不是「接收到特定问题才产生特定回答」，而是手上一直有这份数据；
        /// 只是平时不主动背，问到就查。
        ///
        /// 与 <see cref="DescribeSegmentsForData"/> 的区别：
        ///   • 这个**不等** `AsksAboutSegments`，只要当前谱面有报告就进聊天上下文；
        ///   • 用更短的「段号 + 键型 + 段星 + NPS + LN」格式，避免占太多 token；
        ///   • 明确写死「来自本地谱面分析，不是屏幕」，暂停 / 遮挡也算得出来。
        /// </summary>
        public static string DescribeSegmentsForPrompt(MapDifficultyReport r)
        {
            if (r.Segments == null || r.Segments.Segments.Count == 0)
                return "";

            return r.Segments.DescribeForPrompt();
        }

        // ==================== 「她没算出来 / 她答砸了」时代码替她如实说 ====================

        /// <summary>
        /// 现在这张图**没算出难度**时，给聊天上下文的一句说明 —— 让她**如实说不知道**。
        ///
        /// 为什么必须有：主人换到一张没算好的图问难度时，上下文里要是**什么都不写**，
        /// 她手上就只有历史里那张旧图的数据，于是张口就是旧图（真机实锤：她拿
        /// 不存在的「Hitsugi to Futago ~ Epsilon ~」答了三次）。
        /// 写清「没有」比留空安全。
        /// </summary>
        public static string UnknownForChat(string mapName, bool playing)
        {
            string who = string.IsNullOrWhiteSpace(mapName)
                ? (playing ? "主人现在打的这张图" : "主人现在选的这张图")
                : (playing ? $"主人现在打的这张图「{mapName}」" : $"主人现在选的这张图「{mapName}」");

            return $"【⚠️ {who}，我这边**没算出难度数据**】"
                   + "他要是问这张图的难度 / 段位 / 键型，就**如实说不知道**"
                   + "（可以说「这张图我这边还没算出来，等算出来我告诉你」）；"
                   + "**绝对不许**拿别的图（尤其是上一张图、或者你以前说过的某张图）的 rework 数字、档位名、"
                   + "占比、键型来顶替，也**不许自己估一个**。";
        }

        /// <summary>
        /// 他问难度/段位时，她**漏报了哪几项**（空列表 = 五项都报了）。
        ///
        /// 五项 = `rework 难度` / `米档位` / `面档位（LN）` / `长条占比` / `键型`
        /// —— 用户为「漏项」投诉过两次（「没有说出 ln 的难度和具体的键型」），
        /// 所以这条在闸门里也要管（见 <see cref="SwaetRemarkGate.AsksForFullReport"/>）。
        ///
        /// 返回的是**人话的项名 + 真值**，可以直接放进"你漏了这几项"的重说提醒。
        /// </summary>
        public static List<string> MissingItems(string? reply, MapDifficultyReport? r)
        {
            var missing = new List<string>();

            if (r == null)
                return missing;

            if (string.IsNullOrWhiteSpace(reply))
            {
                missing.Add("全部（rework 难度 / 米档位 / 面档位 / 长条占比 / 键型）");
                return missing;
            }

            string text = reply!;

            if (!SwaetNumberGate.ContainsNear(text, r.SunnyStar))
                missing.Add($"rework 难度 {r.SunnyStar:F3}");

            if (r.RcLabel.Length > 0 && !SwaetTierGate.MentionsLabel(text, r.RcLabel))
                missing.Add($"米档位「{r.RcLabel}」");

            if (!SwaetNumberGate.ContainsNear(text, r.SunnyLnRatio * 100))
                missing.Add($"长条占比 {r.SunnyLnRatio * 100:F1}%");

            if (!string.IsNullOrEmpty(r.LnLabel) && !SwaetTierGate.MentionsLabel(text, r.LnLabel))
                missing.Add($"面档位（LN）「{r.LnLabel}」");

            if (r.PatternTags.Length > 0 && !mentionsAnyTag(text, r.PatternTags))
                missing.Add($"键型 {r.PatternTags}");

            return missing;
        }

        /// <summary>
        /// 键型那一项：标签串里**任意一个**标签词出现在回复里就算报了（标签串是 `A（说明） + B（说明）` 这种）。
        ///
        /// ⚠️ `LN` / `RC` / `HB` / `Mix` 这几个**既是键型又是口径词**（「面档位（LN）」、段落占比），
        ///    靠字符串根本判不准 → 只在**没有别的标签可判**时才认它们，而且判不到也不算漏
        ///    （宁可少拦，也别让她因为「你漏了键型 LN」反复重说）。
        /// </summary>
        private static readonly string[] ambiguous_tags = { "ln", "rc", "hb", "mix", "sv" };

        private static bool mentionsAnyTag(string reply, string tags)
        {
            bool judgeable = false;

            foreach (string raw in tags.Split('+'))
            {
                string tag = raw.Trim();

                int bracket = tag.IndexOfAny(new[] { '（', '(' });

                if (bracket > 0)
                    tag = tag.Substring(0, bracket).Trim();

                if (tag.Length == 0)
                    continue;

                if (Array.IndexOf(ambiguous_tags, tag.ToLowerInvariant()) >= 0)
                    continue;

                judgeable = true;

                if (reply.Contains(tag, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            // 标签全是「判不准」的那种（比如纯 LN 图）→ 当它报了，别误报漏项
            return !judgeable;
        }

        /// <summary>
        /// 「这张图多少星」的**确定性回答**：只报官方星数，并写清「这是官方刻度、不是 rework 难度」。
        /// </summary>
        public static string SpeakStar(MapDifficultyReport r) =>
            $"（凑近屏幕）官方星数 {r.OfficialStar:F2} 星" +
            (r.MapName.Length > 0 ? $"（「{r.MapName}」）" : "") +
            "。⚠️ 这是官方刻度，和 rework 难度不是一回事。";

        /// <summary>
        /// **代码**直接报数用的一行（和 <see cref="DescribeForChat"/> 同一份数据，但不是给她看的**指令**，
        /// 而是可以直接说出口的**句子**）。
        ///
        /// 用途：主人真的在问数据，而模型重说之后**还在编 / 还在念旧图** →
        /// 由这里如实报（用户要求「如实报、不许修饰」，机械一句也比编一句强）。
        /// </summary>
        public static string SpeakForChat(MapDifficultyReport r)
        {
            var sb = new StringBuilder();
            sb.Append("（凑近屏幕看面板）");

            if (!string.IsNullOrWhiteSpace(r.MapName))
                sb.Append($"「{r.MapName}」");

            sb.Append($"rework 难度 {r.SunnyStar:F3}，米档位「{r.RcLabel}」");

            if (r.Numeric != null)
                sb.Append($"（估 {r.Numeric.Value:F2}）");

            sb.Append($"，长条占比 {r.SunnyLnRatio * 100:F1}%");

            if (r.LnLabel != null)
                sb.Append($"，面档位「{r.LnLabel}」");

            if (r.TypePercentages.Count > 0)
                sb.Append("，段落占比 " + string.Join("、", r.TypePercentages.Select(kv => $"{kv.Key} {kv.Value:F1}%")));

            if (r.PatternTags.Length > 0)
                sb.Append($"，键型 {r.PatternTags}");

            sb.Append("。");
            return sb.ToString();
        }

        /// <summary>
        /// 他问的是**某个具体键型**吗（「这图有 trill 吗」「jumpstream 占多少」）。
        ///
        /// 用户早就要求过「问她某些确切数据（具体某种键型）要答得出来」；
        /// 实测（2026-10-03 离线）她会用「百分之十出头」这种**不给数**的说法糊过去 ——
        /// 那就和"如实报数据"的要求不符了。
        /// </summary>
        public static bool AsksAboutPattern(string? userText, MapDifficultyReport? r)
        {
            if (string.IsNullOrWhiteSpace(userText) || r == null)
                return false;

            foreach (string name in patternNames(r))
            {
                if (asksName(userText!, name))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 他问**整图键型**（「这张图什么键型」）时的代码兜底：只报键型标签，不报难度。
        /// 用户 2026-12-13：「说键型怎么还要解释」——这里连解释都不给，只给分类名。
        /// </summary>
        public static string SpeakPatternSummary(MapDifficultyReport r)
        {
            string tags = r.PatternTags?.Trim() ?? "";

            if (tags.Length == 0)
                return "（凑近屏幕）这张图的键型我这边还没算出来，等它算完再说。";

            return $"（凑近屏幕）这张图的键型是 {tags}。";
        }

        /// <summary>
        /// 他问某个键型时，代码给出的确定性回答（从**和卡片同源**的键型明细里把那一项抄出来）。
        /// 明细里没有他问的那个 → 返回 null。
        /// </summary>
        public static string? SpeakPattern(MapDifficultyReport r, string? userText)
        {
            if (string.IsNullOrWhiteSpace(r.PatternDetail) || string.IsNullOrWhiteSpace(userText))
                return null;

            var hits = new List<string>();

            foreach (Match m in pattern_entry_re.Matches(r.PatternDetail))
            {
                string name = m.Groups[1].Value.Trim();
                string pct = m.Groups[2].Value;

                if (name.Length < 4)
                    continue;

                if (!asksName(userText!, name))
                    continue;

                string one = $"{name} {pct}%";

                if (!hits.Contains(one))
                    hits.Add(one);
            }

            if (hits.Count == 0)
                return null;

            return $"（凑近屏幕）这张图的 {string.Join("、", hits.Take(4))}（和面板卡片上那个键型块同源）。";
        }

        /// <summary>
        /// 「他这句里提到了这个键型名吗」——**单复数要能对上**：
        /// 他说「trill」（口语常写单数），明细里是「Trills」，不能因为差个 s 就当他没问
        /// （实测就是这么误判的）。
        /// </summary>
        private static bool asksName(string userText, string name)
        {
            if (userText.Contains(name, StringComparison.OrdinalIgnoreCase))
                return true;

            foreach (Match m in ascii_word_re.Matches(userText))
            {
                string word = m.Value;

                if (name.StartsWith(word, StringComparison.OrdinalIgnoreCase)
                    || word.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>他话里的英文词（≥4 个字母，够长才拿来当键型名比）。</summary>
        private static readonly Regex ascii_word_re = new(@"[A-Za-z]{4,}", RegexOptions.Compiled);

        /// <summary>明细里的类型名 → 占比，例如 `Minitrills 16.0%` / `Jumpstream 53.5%`。</summary>
        private static readonly Regex pattern_entry_re = new(@"([A-Za-z][A-Za-z ]{3,}?)\s*(\d+(?:\.\d+)?)%", RegexOptions.Compiled);

        /// <summary>这份报告里出现过的键型名（给"他问的是哪个键型"用）。</summary>
        private static List<string> patternNames(MapDifficultyReport r)
        {
            var names = new List<string>();

            foreach (Match m in pattern_entry_re.Matches(r.PatternDetail))
            {
                string name = m.Groups[1].Value.Trim();

                if (name.Length >= 4 && !names.Contains(name))
                    names.Add(name);
            }

            foreach (string raw in (r.PatternTags ?? "").Split('+'))
            {
                string tag = raw.Trim();
                int bracket = tag.IndexOfAny(new[] { '（', '(' });

                if (bracket > 0)
                    tag = tag.Substring(0, bracket).Trim();

                if (tag.Length >= 4 && !names.Contains(tag))
                    names.Add(tag);
            }

            return names;
        }

        /// <summary>
        /// 主人**真的在问数据 / 在问能不能打**时，代码给出的确定性回答
        /// （既不是这两种就返回 null，让原来的兜底台词接管）。
        ///
        ///   • **判断题**（「能不能打 / 打得了吗」）→ 给判断（<see cref="PlayerLevel.AnswerJudgement"/>，
        ///     用户 2026-10-03 反馈：问能不能打却无脑念一遍 rework 数据 = 答非所问）；
        ///   • 问某个**具体键型**（「这图有 trill 吗」「jumpstream 占多少」）→ 从键型明细里抄那一项
        ///     （<see cref="SpeakPattern"/>；用户要求过「某些确切数据要答得出来」）；
        ///   • 问数据 + 有报告 → 原样报数（<see cref="SpeakForChat"/>）；
        ///   • 问数据但没报告 → 如实说没算出来；
        ///   • 他只是在感慨 / 连图名都不知道 → null。
        /// </summary>
        public static string? AnswerDataQuestion(MapDifficultyReport? report, string mapName, string? userText,
                                                 PlayerLevel.Self self, double? gameplayTimeMs = null)
        {
            bool fullReport = SwaetRemarkGate.AsksForFullReport(userText);

            // ★ 他明确问「分段 / 哪段难 / 第几段」→ 优先按段落回答（2026-11-07 新读谱系统）。
            //   他同时问「整图难度」时不抢答，仍走下面的五项报告。
            //   gameplayTimeMs：打图时的当前毫秒，用来答「刚刚那段 / 现在这段」。
            if (!fullReport && report?.Segments != null
                && SwaetRemarkGate.AsksAboutSegments(userText))
            {
                string? segmented = report.Segments.Answer(userText, gameplayTimeMs);

                if (segmented != null)
                    return segmented;
            }

            // ★ 「这张图多少星」→ 只报**官方星数**（用户 2026-10-03 离线实测：她拿 rework 报告顶了星数，
            //   那还是答非所问）。他同时问难度/段位时才走整份报告。
            if (!fullReport && report != null && report.OfficialStar > 0 && SwaetRemarkGate.AsksForStar(userText))
                return SpeakStar(report);

            // ★ 判断题优先：他问的是"能不能打 / 能不能行"，不是"报数据"
            //   （除非他同时明说要难度/段位 —— 那种情况按数据问句处理）
            if (SwaetRemarkGate.AsksJudgement(userText) && !fullReport)
                return PlayerLevel.AnswerJudgement(report, self);

            // ★ 他问的是整图键型（不是难度）→ 只报键型标签，别把五项报告倒出来。
            //   （分段问句在上面已经被 `Segments.Answer` 接走了。）
            if (!fullReport && report != null && SwaetRemarkGate.AsksPatternOnly(userText))
                return SpeakPatternSummary(report);

            // ★ 他问的是某个具体键型 → 照卡片同源的明细报那一项（别用"挺多的"糊过去）
            if (!fullReport && report != null && AsksAboutPattern(userText, report))
            {
                string? pattern = SpeakPattern(report, userText);

                if (pattern != null)
                    return pattern;
            }

            // ★ 他**没问难度数据**时，不许拿五项报告当回答（用户 2026-10-03：
            //   「太容易直接贴脸 rework 数据了导致答非所问」）—— 只有他明确问难度/段位/多少…才报。
            if (!fullReport && !SwaetRemarkGate.AsksForDifficulty(userText))
                return null;

            if (report != null)
                return SpeakForChat(report);

            if (string.IsNullOrWhiteSpace(mapName))
                return null;

            return "（凑近屏幕）这张图我这边还没算出来……等它算完我再说给你听，不瞎猜。";
        }

        /// <summary>旧签名（不给他的水平）——判断题那边判断不了，只能走数据那条。</summary>
        public static string? AnswerDataQuestion(MapDifficultyReport? report, string mapName, string? userText) =>
            AnswerDataQuestion(report, mapName, userText, default(PlayerLevel.Self), null);
    }
}
