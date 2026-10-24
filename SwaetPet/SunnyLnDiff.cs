using System;
using System.Collections.Generic;
using System.Linq;

namespace SwaetPet
{
    /// <summary>
    /// **LN 窗口难度** —— 逐行移植 ManiaMapAnalyser by Leo_Black 的
    /// <c>js/rework/sunnyWindowAlgorithm.js</c>（1461 行）里导出的 <c>calculateLN</c>。
    ///
    /// 它是什么：卡片上那个**单独的 LN 档位**就是用它算出来的星数去查区间表的
    /// （<c>sunnyWindowEstimator.js</c> 里的 <c>lnStar</c>）。它和 <see cref="SunnyDiff"/>
    /// 是**两份不同的算法**：
    ///   • <see cref="SunnyDiff"/> = <c>sunnyAlgorithm.js</c>（原版），会 <b>shift() 掉最早那个音符</b>；
    ///   • 这一份 = 原版的修改版拷贝，**不丢音符**，而是先把谱面**裁成只剩有 LN 覆盖的段**
    ///     （<c>getLNParts</c> + <c>getCuttedNoteSeq</c>）再算 star，另外多出
    ///     "键型占比"（typePercentageData）和 <c>lnPartsRatio</c>；
    ///     还有一处关键差异：这一版的 <c>effectiveWeights</c> 用 <c>CArr</c>，原版用 <c>CArrV2</c>。
    /// 所以**不能**复用 <see cref="SunnyDiff.Calculate"/>，只能复用它的数学件
    /// （bisect / interpValues / stepInterpSunny / getCorners / computeJbar… 那一批，
    /// 已按需从 private 放宽成 internal，**算式一个字没动**）。
    ///
    /// ⚠️ 移植规矩：一切按 JS 的**逐字语义**来 —— 常数、括号顺序、指数、<c>&lt;</c> 还是 <c>&lt;=</c>、
    ///    <c>Set</c> 去重后排序、<c>Math.round</c>（**不是** C# 的银行家舍入）、
    ///    <c>Array.sort</c> 的**稳定性**（所以一律 <c>OrderBy/ThenBy</c>，绝不用 <c>List.Sort</c>）都照抄。
    ///    注释里的行号都指 <c>sunnyWindowAlgorithm.js</c>，方便以后核对。
    ///
    /// 验证：<c>测试\LnCheck.cs</c> 拿 13 张谱面（12 张合成 + 1 张真图）和原版 JS 的
    ///      <c>calculateLN</c> 输出逐位对照（基准 <c>测试\sunny_ref\_ln_ref_full.json</c>）。
    /// </summary>
    public static class SunnyLnDiff
    {
        /// <summary>LN 档位用到的那些量。</summary>
        public readonly record struct Result(
            double LnStar,          // calculateLN 返回的 star（= 卡片上 LN 档位查表用的那个值）
            double LnRatio,         // 返回值里的 lnRatio
            double LnPartsRatio,    // 返回值里的 lnPartsRatio（0~1；卡片上的 "LN%: 7.9%" 用的是原版 Sunny 的 lnRatio，不是这个）
            bool NoLn,              // 返回对象里的 NoLN
            IReadOnlyList<KeyValuePair<string, double>> TypePercentages); // typePercentageData，键名/顺序照抄 JS

        // ==================== 参数（照抄 JS）====================

        // sunnyWindowAlgorithm.js:4-6（只有 withGraph 那条曲线用得到，留着对齐）
        private const double BREAK_ZERO_THRESHOLD_MS = 400;
        private const double GRAPH_RESAMPLE_INTERVAL_MS = 100;
        private const double SMOOTH_SIGMA_MS = 800;

        // sunnyWindowAlgorithm.js:1014-1016
        private const double MIN_LN_PERCENTAGE = 20;                 // 20%
        private const double MIN_LN_DENSITY = MIN_LN_PERCENTAGE * 0.01;
        private const double TYPELN_MIN_LN_DENSITY = 100 * 0.01;     // 注释写着 90%，其实常量是 100*0.01 = 1.0（照抄，别"修"）

        // sunnyWindowAlgorithm.js:1154
        private const double SV_FIXED_BLOCK = 5000;

        /// <summary>JS 里 <c>typePercentageData === null</c> 时给调用方的空表。</summary>
        private static readonly IReadOnlyList<KeyValuePair<string, double>> emptyPercentages
            = Array.Empty<KeyValuePair<string, double>>();

        // ==================== 对外入口（对应 calculateLN :1325）====================

        /// <summary>
        /// 算 LN 档位。算不出来返回 null。
        ///
        /// ⚠️ 和 JS 返回值的对应关系：
        ///   • JS <c>return -1</c>（Fail / 没音符 / K&lt;=0）→ <c>null</c>
        ///   • JS <c>return -2</c>（NotMania）→ <c>null</c>
        ///   • JS <c>return {NoLN: true, typePercentageData}</c> → **如实返回** <c>NoLn = true</c>、
        ///     <c>LnStar = 0</c> 的 <see cref="Result"/>（照抄 <c>sunnyWindowEstimator.js</c> 的
        ///     <c>normalizeSunnyWindowResult</c>：NoLN → star 0）。
        ///     调用方不想要这种的话，判 <c>r.Value.NoLn</c> 或 <c>r.Value.LnStar &lt;= 0</c> 即可。
        ///   • JS <c>return {star, lnRatio, columnCount, typePercentageData, lnPartsRatio}</c> → 正常 <see cref="Result"/>。
        ///
        /// <paramref name="enableAnalyzeLn"/> = JS 的 <c>options.enableAnalyzeLN</c>（真机上用户是开的）。
        /// 关掉时 <c>typePercentageData</c> 在 JS 里是 null → 这边给空表。
        /// </summary>
        public static Result? Calculate(string osuText, bool enableAnalyzeLn = true,
                                        double speedRate = 1.0, string? odFlag = null)
        {
            try
            {
                if (string.IsNullOrEmpty(osuText))
                    return null;

                // ── JS 签名：calculateLN(osuText, speedRate, odFlag, cvtFlag, options, parsed) ──
                // ★ 用户 2026-10-03：「rework 也要算上 DT 或其他 mod 情况下 LN 的数据」——
                //   原版 JS 一直是有这两个参数的（`timeScale = 1/speedRate`，音符时间与
                //   `getUnitLength()*speedRate` 都按它缩放），以前我们把它钉成了 1.0 / null，
                //   所以面档位和 LN 星数**不随 mod 变**。现在由调用方把真 mod 传进来。
                if (speedRate <= 0)
                    speedRate = 1.0;

                string cvtFlag = null!;    // null → 不做 IN/HO 转换
                bool withGraph = false;    // 曲线那支不搬（我们只要 star，跟 SunnyDiff 一样）

                // JS 那边 parsed 传的是 null（dump_ref.mjs 就是这一支）→ 内部各自 new OsuFileParser 再 process。
                // ⚠️ JS 会在 preprocessFile / 每次 getLNParts 里各 parse 一次；解析是纯函数、
                //    且 cvtFlag=null 时不写回，所以这边**只 parse 一次复用**（数值完全等价，
                //    连 cvtFlag != null 也等价：每个调用点都是"同一份文本 + 就地转换一次"）。
                var parser = new OsuTextParser(osuText);
                parser.Process();

                var pre = PreprocessFile(osuText, parser, speedRate, odFlag, cvtFlag, enableAnalyzeLn);

                // :1451-1458 的 withGraph 分支（给曲线图的 times/values）不搬 —— 我们只要 star。
                _ = withGraph;

                if (pre.Status == "Fail")                    // :1344  return -1
                    return null;

                if (pre.Status == "NotMania")                 // :1345  return -2
                    return null;

                if (pre.Status == "NoLN")                     // :1346  return {NoLN: true, typePercentageData}
                    return new Result(0, pre.LnRatio, 0, true, pre.TypePercentageData ?? emptyPercentages);

                if (pre.NoteSeq.Count == 0 || pre.K <= 0)     // :1347  return -1
                    return null;

                double star = ComputeStar(pre);

                // :1444-1450
                return new Result(star, pre.LnRatio, pre.LnPartsRatio, false,
                                  pre.TypePercentageData ?? emptyPercentages);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "LN 窗口难度计算失败（已忽略）");
                return null;
            }
        }

        // ==================== 预处理（对应 preprocessFile :218）====================

        /// <summary>preprocessFile 的返回对象（:292-464）。</summary>
        private sealed class Pre
        {
            public string Status = "init";
            public double X;
            public int K;
            public double T;
            public double LnRatio;
            public int ColumnCount;
            public List<SunnyDiff.Note> NoteSeq = new();
            public List<SunnyDiff.Note>[] NoteSeqByColumn = Array.Empty<List<SunnyDiff.Note>>();
            public List<SunnyDiff.Note> LnSeq = new();
            public List<SunnyDiff.Note> TailSeq = new();
            public List<SunnyDiff.Note>[] LnSeqByColumn = Array.Empty<List<SunnyDiff.Note>>();
            public List<KeyValuePair<string, double>>? TypePercentageData;
            public double LnPartsRatio;
        }

        private static Pre PreprocessFile(string osuText, OsuTextParser parser, double speedRate,
                                          string odFlag, string cvtFlag, bool enableAnalyzeLN)
        {
            // :222-244 —— cvtFlag 的 IN/HO 转换（JS 用 String(cvtFlag).includes(...)）。
            // ⚠️ 公开 API 把 cvtFlag 钉成 null，所以这一支**走不到**；照抄在这里是为了不漏分支。
            //    （JS 在 parsed=null 时也是就地 modIN/modHO —— 那个 cloneOsuParser 只在调用方
            //      传了共享 parsed 实例时才需要，我们这边没有共享实例。）
            if (cvtFlag != null)
            {
                if (cvtFlag.Contains("IN", StringComparison.Ordinal))
                {
                    try { parser.ModIN(); }
                    catch { /* keep original on convert error */ }
                }

                if (cvtFlag.Contains("HO", StringComparison.Ordinal))
                {
                    try { parser.ModHO(); }
                    catch { /* keep original on convert error */ }
                }
            }

            // :248-255 —— parsed=null 时 JS 会重算 noteTimes/objectIntervals 并重取 lnRatio。
            // ⚠️ 那两句的产物（noteTimes）这套算法里根本没人读；lnRatio 这边取的是同一个值。
            var p = parser.GetParsedData();
            double lnRatio = parser.GetLNRatio();
            int columnCount = parser.GetColumnCount();

            if (p.Status == "Fail" || p.Status == "NotMania")
                return new Pre { Status = p.Status, LnRatio = lnRatio, ColumnCount = columnCount };

            if (lnRatio <= 0)                                     // :292
                return new Pre { Status = "NoLN", LnRatio = lnRatio, ColumnCount = columnCount, TypePercentageData = null };

            double od;

            if (odFlag == null)                                   // :310-319
                od = p.Od;
            else if (odFlag == "HR")
                od = 6.462 + 0.715 * p.Od;
            else if (odFlag == "EZ")
                od = -20.761 + 2.566 * p.Od;
            else
                od = OsuTextParser.ParseFloatPrefix(odFlag);      // Number.parseFloat(odFlag)

            double timeScale = speedRate != 0 ? 1 / speedRate : 1; // :321

            var lnParts = GetLNParts(false, osuText, parser, speedRate, odFlag, cvtFlag);   // :362

            bool shouldCalcData = enableAnalyzeLN;                // :366

            if (lnParts.Count <= 0)                               // :367-383
            {
                return new Pre
                {
                    Status = "NoLN",
                    LnRatio = lnRatio,
                    ColumnCount = columnCount,
                    TypePercentageData = shouldCalcData
                        ? GetTypePercentageData(p, new List<SunnyDiff.Note>(), osuText, parser, speedRate, odFlag, cvtFlag, timeScale)
                        : null,
                    LnPartsRatio = 0,
                };
            }

            // :386-398 —— 把各窗口里的音符收集起来（[列, 头, 尾]，尾 -1 = 普通键）
            var noteSeqTemp = new List<SunnyDiff.Note>();

            for (int lnPartsIndex = 0; lnPartsIndex < lnParts.Count; lnPartsIndex++)
            {
                for (int i = lnParts[lnPartsIndex][0]; i <= lnParts[lnPartsIndex][1]; i++)
                {
                    int k = p.Columns[i];
                    double h = p.NoteStarts[i];
                    double t = (p.NoteTypes[i] & 128) != 0 ? p.NoteEnds[i] : -1;

                    h = Math.Floor(h * timeScale);
                    t = t >= 0 ? Math.Floor(t * timeScale) : t;

                    noteSeqTemp.Add(new SunnyDiff.Note(k, h, t));
                }
            }

            var noteSeq = GetCuttedNoteSeq(noteSeqTemp);          // :400

            var typePercentageData = shouldCalcData               // :402
                ? GetTypePercentageData(p, noteSeq, osuText, parser, speedRate, odFlag, cvtFlag, timeScale)
                : null;

            if (noteSeq.Count <= 0)                                // :403-419
            {
                return new Pre
                {
                    Status = "NoLN",
                    LnRatio = lnRatio,
                    ColumnCount = columnCount,
                    TypePercentageData = typePercentageData,
                    LnPartsRatio = 0,
                };
            }

            // :421-422
            double x = 0.3 * Math.Sqrt((64.5 - Math.Ceiling(od * 3)) / 500);
            x = Math.Min(x, 0.6 * (x - 0.09) + 0.09);

            // :424-427 —— ⚠️ Array.sort 是**稳定**的，所以只能用 OrderBy/ThenBy
            noteSeq = noteSeq.OrderBy(n => n.Start).ThenBy(n => n.Column).ToList();

            int K = p.ColumnCount;                                 // :429
            var noteSeqByColumn = new List<SunnyDiff.Note>[Math.Max(K, 0)];

            for (int k = 0; k < noteSeqByColumn.Length; k++)
                noteSeqByColumn[k] = new List<SunnyDiff.Note>();

            foreach (var n in noteSeq)                             // :431-434
            {
                int col = n.Column;

                if (col >= 0 && col < K)
                    noteSeqByColumn[col].Add(n);
            }

            var lnSeq = noteSeq.Where(n => n.End >= 0).ToList();   // :436
            var tailSeq = lnSeq.OrderBy(n => n.End).ToList();      // :437（稳定排序）
            var lnSeqByColumn = new List<SunnyDiff.Note>[Math.Max(K, 0)];

            for (int k = 0; k < lnSeqByColumn.Length; k++)
                lnSeqByColumn[k] = new List<SunnyDiff.Note>();

            foreach (var n in lnSeq)                               // :439-443
            {
                int col = n.Column;

                if (col >= 0 && col < K)
                    lnSeqByColumn[col].Add(n);
            }

            // :445-447 —— ⚠️ maxTail 是拿**所有**音符的尾时间求的（普通键的 -1 也参与）
            double maxHead = noteSeq.Count > 0 ? noteSeq.Max(n => n.Start) : 0;
            double maxTail = noteSeq.Count > 0 ? noteSeq.Max(n => n.End) : 0;
            double T = Math.Max(maxHead, maxTail) + 1;

            return new Pre
            {
                Status = "OK",
                X = x,
                K = K,
                T = T,
                NoteSeq = noteSeq,
                NoteSeqByColumn = noteSeqByColumn,
                LnSeq = lnSeq,
                TailSeq = tailSeq,
                LnSeqByColumn = lnSeqByColumn,
                LnRatio = lnRatio,
                ColumnCount = columnCount,
                TypePercentageData = typePercentageData,
                // :462 —— 分母是**没裁过的**音符总数 p.columns.length
                LnPartsRatio = noteSeq.Count / (double)p.Columns.Count,
            };
        }

        // ==================== 键型占比（对应 getTypePercentageData :336）====================

        // sunnyWindowAlgorithm.js:323 calcTypeMixLength
        // 「MiX」= 拿**全谱**音符做一次 getCuttedNoteSeq 的长度（= 落在 LN 覆盖时间段里的音符数）。
        private static int CalcTypeMixLength(ParsedChart p, double timeScale)
        {
            var noteSeq = new List<SunnyDiff.Note>();

            for (int i = 0; i < p.Columns.Count; i++)
            {
                int k = p.Columns[i];
                double h = p.NoteStarts[i];
                double t = (p.NoteTypes[i] & 128) != 0 ? p.NoteEnds[i] : -1;

                h = Math.Floor(h * timeScale);
                t = t >= 0 ? Math.Floor(t * timeScale) : t;

                noteSeq.Add(new SunnyDiff.Note(k, h, t));
            }

            return GetCuttedNoteSeq(noteSeq).Count;
        }

        // sunnyWindowAlgorithm.js:336 getTypePercentageData
        //
        // ⚠️ 键名和顺序照抄 JS 的那个**数组**（不是对象）：
        //    [["All", 总音符数], ["RC", 纯单点], ["Mix", 混合], ["HB", 长条区里的单点], ["LN", 纯长条]]
        //    后四项是**相减**出来的（所以加起来正好 = All，但也可能出现负数 —— 别自作主张 clamp）。
        private static List<KeyValuePair<string, double>> GetTypePercentageData(
            ParsedChart p, List<SunnyDiff.Note> hbNoteSeq, string osuText, OsuTextParser parser,
            double speedRate, string? odFlag, string? cvtFlag, double timeScale)
        {
            int mixLength = CalcTypeMixLength(p, timeScale);                         // :337
            int hbLength = hbNoteSeq.Count;                                          // :338
            var lnParts = GetLNParts(true, osuText, parser, speedRate, odFlag, cvtFlag); // :339（pureLN=true）
            var lnNoteSeq = new List<SunnyDiff.Note>();

            for (int lnPartsIndex = 0; lnPartsIndex < lnParts.Count; lnPartsIndex++)  // :341-350
            {
                for (int i = lnParts[lnPartsIndex][0]; i <= lnParts[lnPartsIndex][1]; i++)
                {
                    int k = p.Columns[i];
                    double h = p.NoteStarts[i];
                    double t = (p.NoteTypes[i] & 128) != 0 ? p.NoteEnds[i] : -1;

                    h = Math.Floor(h * timeScale);
                    t = t >= 0 ? Math.Floor(t * timeScale) : t;

                    lnNoteSeq.Add(new SunnyDiff.Note(k, h, t));
                }
            }

            int lnLength = GetCuttedNoteSeq(lnNoteSeq).Count;                        // :351

            return new List<KeyValuePair<string, double>>                            // :353-359
            {
                new("All", p.Columns.Count),
                new("RC", p.Columns.Count - mixLength),
                new("Mix", mixLength - hbLength),
                new("HB", hbLength - lnLength),
                new("LN", lnLength),
            };
        }

        // ==================== LN 窗口（对应 getLNParts :1108）====================

        /// <summary>
        /// 找出一堆 LN 窗口 —— 每个窗口是 <c>[起始音符下标, 结束音符下标]</c>（闭区间）。
        ///
        /// <paramref name="pureLN"/> = JS 的 <c>pureLN</c>：true 时阈值换成 <c>TYPELN_MIN_LN_DENSITY</c>（= 1.0，
        /// 也就是"整块都是长条"才算），而且**关掉**"弱区块向后偷看一个单位"那条规则（:1248 的 <c>!pureLN</c>）。
        /// </summary>
        private static List<int[]> GetLNParts(bool pureLN, string osuText, OsuTextParser parser,
                                              double speedRateIn, string? odFlag, string? cvtFlag)
        {
            double minLNDensity = pureLN ? TYPELN_MIN_LN_DENSITY : MIN_LN_DENSITY;   // :1109

            // :1113-1146 —— 跟 preprocessFile 一样的一串前置检查
            // （JS 在这里又 new OsuFileParser(osuText) 了一次；解析是纯函数 + 转换最多一次，等价）
            var p = parser.GetParsedData();
            double lnRatio = parser.GetLNRatio();

            if (p.Status == "Fail" || p.Status == "NotMania" || lnRatio <= 0)
                return new List<int[]>();

            // :1148 —— ⚠️ 注意用的是 _speedRate（没被"0 换 1"之前的那个）
            double speedRate = speedRateIn != 0 ? speedRateIn : 1;

            var sv = ParseTimingsAndDetectSV(osuText);                                // :1151
            var tpTimings = sv.Timings;
            bool isSV = sv.IsSV;

            // :1155 getBlockLength
            double GetBlockLength(double timeMs)
                => isSV ? SV_FIXED_BLOCK * speedRate
                        : GetUnitLength(tpTimings, timeMs) * speedRate;

            // :1161 isLNPercentageValid
            bool IsLNPercentageValid(int riceCount, int lnCount, double minLnDensity)
            {
                if (riceCount + lnCount == 0)
                    return false;

                return lnCount / (double)(riceCount + lnCount) >= minLnDensity;
            }

            // :1170 isLNDurationValid
            bool IsLNDurationValid(int noteStartIdx, int noteEndIdx, double blockStart, double blockEnd, double threshold)
            {
                if (noteStartIdx == -1)
                    return false;

                double duration = ComputeLNDuration(p, blockStart, blockEnd, noteStartIdx, noteEndIdx);
                return duration / (blockEnd - blockStart) > threshold;
            }

            // :1196-1197
            double firstNoteTime = p.NoteStarts[0];
            double lastNoteTime = p.NoteStarts[p.Columns.Count - 1];
            double blockStart = firstNoteTime;
            var windowList1 = new List<int[]>();
            int scanIndex = 0;

            while (blockStart <= lastNoteTime)                                        // :1203
            {
                double blockLen = GetBlockLength(blockStart);
                double blockEnd = blockStart + blockLen;

                // ⚠️ JS 这里没有防护：blockLen <= 0 时 blockEnd == blockStart，这个 while 会**永远转下去**
                //    （timing point 的 signature 是负数、或 beatLength 小到浮点上加不动都能踩到）。
                //    这是它自己的死循环 bug，搁在游戏插件里等于卡死 UI，所以补一个
                //    **只在 JS 会死循环时**才命中的出口。
                if (!(blockLen > 0))
                    break;

                var block = CountNotesInRange(p, blockStart, blockEnd, scanIndex);     // :1207
                scanIndex = block.NextIndex;

                if (block.NoteStartIdx == -1)                                          // :1210-1213
                {
                    blockStart = blockEnd;
                    continue;
                }

                if (IsLNPercentageValid(block.RiceCount, block.LnCount, minLNDensity)) // :1215
                {
                    // 强区块：向后扩展
                    double extendEnd = blockEnd;
                    int extendNoteEnd = block.NoteEndIdx;
                    int accumRC = block.RiceCount;
                    int accumLN = block.LnCount;

                    while (true)                                                       // :1222
                    {
                        double nextStart = extendEnd;
                        double nextEnd = nextStart + GetBlockLength(nextStart);
                        var peek = CountNotesInRange(p, nextStart, nextEnd, scanIndex);

                        // 同上的死循环防护（只在 JS 会卡死时命中）
                        if (!(nextEnd > nextStart))
                            break;

                        if (peek.NoteStartIdx == -1)                                   // :1227
                            break;

                        if (!IsLNDurationValid(peek.NoteStartIdx, peek.NoteEndIdx, nextStart, nextEnd, 0.25))  // :1229
                            break;

                        if (!IsLNPercentageValid(accumRC + peek.RiceCount, accumLN + peek.LnCount, minLNDensity)) // :1231
                            break;

                        extendEnd = nextEnd;
                        extendNoteEnd = peek.NoteEndIdx;
                        accumRC += peek.RiceCount;
                        accumLN += peek.LnCount;
                        scanIndex = peek.NextIndex;
                    }

                    windowList1.Add(new[] { block.NoteStartIdx, extendNoteEnd });       // :1240
                    blockStart = extendEnd;
                }
                else
                {
                    // 弱区块：偷看下一个单位（纯 LN 检测时这条规则被禁用）
                    double nextStart = blockEnd;                                       // :1244
                    double nextEnd = nextStart + GetBlockLength(nextStart);
                    var peek = CountNotesInRange(p, nextStart, nextEnd, scanIndex);

                    if (peek.NoteStartIdx != -1 && !pureLN
                        && IsLNDurationValid(peek.NoteStartIdx, peek.NoteEndIdx, nextStart, nextEnd, 0.25))  // :1248
                    {
                        windowList1.Add(new[] { block.NoteStartIdx, peek.NoteEndIdx });
                        scanIndex = peek.NextIndex;
                        blockStart = nextEnd;
                    }
                    else
                    {
                        scanIndex = peek.NextIndex;
                        blockStart = nextEnd;
                    }
                }
            }

            if (windowList1.Count == 0)                                                // :1259
                return windowList1;

            // :1261-1284 第二步：合并区间
            var windowList2 = new List<int[]>();
            int windowStartIndex = -1;
            int windowEndIndex = -1;

            for (int i = 0; i < windowList1.Count; i++)
            {
                if (windowStartIndex != -1)
                {
                    if (windowList1[i][0] <= windowEndIndex + 1)
                    {
                        windowEndIndex = windowList1[i][1];
                    }
                    else
                    {
                        windowList2.Add(new[] { windowStartIndex, windowEndIndex });
                        windowStartIndex = -1;
                    }
                }

                if (windowStartIndex == -1)
                {
                    windowStartIndex = windowList1[i][0];
                    windowEndIndex = windowList1[i][1];
                }

                if (i + 1 >= windowList1.Count && windowStartIndex != -1)
                {
                    windowList2.Add(new[] { windowStartIndex, windowEndIndex });
                }
            }

            return windowList2;
        }

        // sunnyWindowAlgorithm.js:1084 computeLNDuration
        // ⚠️ JS 的签名是 (p, timeStart, timeEnd, noteStartIdx, noteEndIdx)，但 <c>timeStart</c> **压根没用到**；
        //    形参照留，免得以后对不上行。
        private static double ComputeLNDuration(ParsedChart p, double timeStart, double timeEnd,
                                               int noteStartIdx, int noteEndIdx)
        {
            double merged = 0;
            double curStart = -1e300;
            double curEnd = -1e300;

            for (int k = noteStartIdx; k <= noteEndIdx; k++)            // :1087
            {
                if (p.NoteStarts[k] >= timeEnd)                         // :1088
                    break;

                if ((p.NoteTypes[k] & 128) != 0)                        // :1089
                {
                    if (curStart != -1e300 && p.NoteStarts[k] > curEnd) // :1090
                    {
                        merged += curEnd - curStart;
                        curStart = -1e300;
                        curEnd = -1e300;
                    }

                    if (curStart == -1e300)                             // :1095
                    {
                        curStart = p.NoteStarts[k];
                        curEnd = p.NoteEnds[k];
                    }
                    else
                    {
                        curEnd = Math.Max(curEnd, p.NoteEnds[k]);       // :1100
                    }
                }
            }

            if (curStart != -1e300)                                     // :1104
                merged += curEnd - curStart;

            return merged;
        }

        // sunnyWindowAlgorithm.js:1180 countNotesInRange
        private static (int RiceCount, int LnCount, int NoteStartIdx, int NoteEndIdx, int NextIndex)
            CountNotesInRange(ParsedChart p, double timeStart, double timeEnd, int startIndex)
        {
            int rc = 0;
            int ln = 0;
            int noteStartIdx = -1;
            int noteEndIdx = -1;
            int idx = startIndex;

            while (idx < p.Columns.Count && p.NoteStarts[idx] < timeEnd)     // :1184
            {
                if (p.NoteStarts[idx] >= timeStart)                          // :1185
                {
                    if ((p.NoteTypes[idx] & 128) == 0)                       // :1186
                        rc++;
                    else
                        ln++;

                    if (noteStartIdx == -1)
                        noteStartIdx = idx;

                    noteEndIdx = idx;
                }

                idx++;
            }

            return (rc, ln, noteStartIdx, noteEndIdx, idx);
        }

        // ==================== timing / SV（对应 parseTimingsAndDetectSV :1024）====================

        private sealed class TimingPoint
        {
            public double Offset;
            public double BeatLength;
            public int Signature;
        }

        private sealed class SvInfo
        {
            public List<TimingPoint> Timings = new();
            public bool IsSV;
        }

        // sunnyWindowAlgorithm.js:1024 parseTimingsAndDetectSV
        // ⚠️ 它**不复用 parser 的 timingPoints**：自己再从文本里扫一遍 [TimingPoints]，
        //    这里要的是**非继承**点（beatLength > 0）的 signature（= 拍号）。
        private static SvInfo ParseTimingsAndDetectSV(string osuText)
        {
            var lines = osuText.Split('\n');
            bool inTiming = false;
            var uninherited = new List<TimingPoint>();
            double svTotalMs = 0;
            int svIntervals = 0;
            bool inSV = false;
            double svStartTime = 0;
            const double SV_EPS = 0.05;

            foreach (string raw in lines)
            {
                string t = raw.Trim();                                       // :1035

                if (t == "[TimingPoints]")                                   // :1036
                {
                    inTiming = true;
                    continue;
                }

                if (inTiming && t.StartsWith("[", StringComparison.Ordinal))  // :1037
                    break;

                if (!inTiming || t.StartsWith("//", StringComparison.Ordinal) || t == "")  // :1038
                    continue;

                string[] parts = t.Split(',');                               // :1039
                double offset = OsuTextParser.ParseFloatPrefix(parts[0]);    // :1040
                double beatLength = parts.Length > 1 ? OsuTextParser.ParseFloatPrefix(parts[1]) : double.NaN; // :1041

                // :1042 —— parseInt(parts[2]) || 4：读不到 或 读到 0 都用 4。
                // ⚠️ JS 的 parseInt 认 0x 前缀，这里只认十进制前缀（meter 字段不可能写十六进制）。
                int signature = 4;

                if (parts.Length > 2)
                {
                    double sig = OsuTextParser.ParseIntPrefix(parts[2]);

                    if (!double.IsNaN(sig) && (int)sig != 0)
                        signature = (int)sig;
                }

                if (beatLength > 0)                                          // :1044（非继承点）
                {
                    uninherited.Add(new TimingPoint { Offset = offset, BeatLength = beatLength, Signature = signature });
                }
                else
                {
                    // :1046-1058 继承点：速度 = -100 / beatLength
                    double vel = -100 / beatLength;
                    bool isNonOne = Math.Abs(vel - 1) > SV_EPS;

                    if (isNonOne && !inSV)
                    {
                        svIntervals++;
                        inSV = true;
                        svStartTime = offset;
                    }
                    else if (!isNonOne && inSV)
                    {
                        svTotalMs += offset - svStartTime;
                        inSV = false;
                    }
                }
            }

            if (inSV)                                                        // :1061 末尾还在 SV 里
            {
                svTotalMs += (uninherited.Count > 0 ? uninherited[uninherited.Count - 1].Offset : 0) - svStartTime;
            }

            var timings = uninherited.Count > 0                              // :1063
                ? uninherited
                : new List<TimingPoint> { new() { Offset = 0, BeatLength = 500, Signature = 4 } };

            bool isSV = svIntervals > 1 && svTotalMs > 2000;                 // :1064
            return new SvInfo { Timings = timings, IsSV = isSV };
        }

        // sunnyWindowAlgorithm.js:1071 getUnitLength —— 一个"单位"（4 小节）的毫秒数
        private static double GetUnitLength(List<TimingPoint> timings, double timeMs)
        {
            TimingPoint active = timings[0];                                 // :1072

            foreach (var tp in timings)                                      // :1073-1076
            {
                if (tp.Offset <= timeMs)
                    active = tp;
                else
                    break;
            }

            return active.Signature * active.BeatLength * 4;                  // :1077
        }

        // ==================== 裁音符（对应 getCuttedNoteSeq :1287）====================

        // sunnyWindowAlgorithm.js:1287 getCuttedNoteSeq
        // 只留「落在某个 LN 覆盖区间里」的音符；LN 区间是**按时序**推出来的
        // （同一时刻的键先合并，然后 end 往前顶）。
        private static List<SunnyDiff.Note> GetCuttedNoteSeq(List<SunnyDiff.Note> noteSeqTemp)
        {
            // 第一步：框出所有区间
            double? currentTime = null;                 // JS: let currentTime = undefined
            double lnStartTime = -1e300;
            double lnEndTime = -1e300;
            var lnRangeList = new List<double[]>();

            foreach (var n in noteSeqTemp)              // :1297-1310
            {
                double start = n.Start;

                if (currentTime == null || start != currentTime.Value)   // :1298  start !== currentTime
                {
                    if (lnStartTime != -1e300 && lnEndTime < start)      // :1299（**严格**小于）
                    {
                        lnRangeList.Add(new[] { lnStartTime, lnEndTime });
                        lnStartTime = -1e300;
                        lnEndTime = -1e300;
                    }

                    currentTime = start;
                }

                if (n.End != -1)                        // :1306 是 LN
                {
                    if (lnStartTime == -1e300)
                        lnStartTime = start;

                    lnEndTime = Math.Max(lnEndTime, n.End);              // :1308
                }
            }

            if (lnStartTime != -1e300)                  // :1311 防止 LN 结尾被漏掉
                lnRangeList.Add(new[] { lnStartTime, lnEndTime });

            if (lnRangeList.Count <= 0)                 // :1312
                return new List<SunnyDiff.Note>();

            // 第二步：返回（:1314-1322）
            int i = 0;
            var noteSeq = new List<SunnyDiff.Note>();

            foreach (var n in noteSeqTemp)
            {
                if (n.Start > lnRangeList[i][1])        // :1318 一个 note 不会连续跳过两个窗口
                    i++;

                if (i >= lnRangeList.Count)             // :1319
                    break;

                if (n.Start >= lnRangeList[i][0])       // :1320
                    noteSeq.Add(n);
            }

            return noteSeq;
        }

        // ==================== 数学小工具（只缺这一个）====================

        /// <summary>
        /// ⚠️⚠️ **最容易搞错的一处**：<c>sunnyWindowAlgorithm.js</c> 是 <c>sunnyAlgorithm.js</c> 的
        /// **旧版拷贝**（942ccee 那次「对齐 C# osu-author-port」的改动没并进来），所以它里面的
        /// <c>stepInterp</c>（:112-124）用的是 **reworkMathCore 的老语义 —— <c>&lt;=</c>**
        /// （正好落在采样点上时取**后**一个），而**不是** <see cref="SunnyDiff"/> 里那个
        /// <c>stepInterpSunny</c>（`&lt;`，取前一个）。用错会让 star 差个 1e-3 量级
        /// （实测 12 张合成谱最大 1.4e-2），而且 lnPartsRatio / 键型占比都还是对的 —— 特别难查。
        /// 所以这里**不能用** <c>SunnyDiff.stepInterpSunny</c>，照抄 reworkMathCore 那一版。
        /// </summary>
        private static double[] StepInterpCore(double[] newX, double[] oldX, double[] oldVals)
        {
            var output = new double[newX.Length];
            int idx = 0;

            for (int i = 0; i < newX.Length; i++)
            {
                double x = newX[i];

                while (idx + 1 < oldX.Length && oldX[idx + 1] <= x)
                    idx += 1;

                int clamped = Math.Max(0, Math.Min(idx, oldVals.Length - 1));
                output[i] = oldVals[clamped];
            }

            return output;
        }

        // ==================== 主计算（calculateLN 的后半段 :1349-1460）====================

        private static double ComputeStar(Pre pre)
        {
            // 复用 SunnyDiff 已经逐位验证过的那些分项（算式一个字没动）
            var c = new SunnyDiff.Chart
            {
                K = pre.K,
                T = pre.T,
                X = pre.X,
                LnRatio = pre.LnRatio,
                NoteSeq = pre.NoteSeq,
                NoteSeqByColumn = pre.NoteSeqByColumn,
                LnSeq = pre.LnSeq,
                TailSeq = pre.TailSeq,
            };

            // :1349-1358
            var (allCorners, baseCorners, aCorners) = SunnyDiff.getCorners(c);
            var keyUsage = SunnyDiff.getKeyUsage(c, baseCorners);

            var activeColumns = new List<int>[baseCorners.Length];

            for (int i = 0; i < baseCorners.Length; i++)
            {
                var active = new List<int>();

                for (int k = 0; k < c.K; k++)
                {
                    if (keyUsage[k][i])
                        active.Add(k);
                }

                activeColumns[i] = active;
            }

            // :1360-1377
            var keyUsage400 = SunnyDiff.getKeyUsage400(c, baseCorners);
            var anchor = SunnyDiff.computeAnchor(c, keyUsage400, baseCorners);

            var (deltaKs, jbarBase) = SunnyDiff.computeJbar(c, baseCorners);
            var jbar = SunnyDiff.interpValues(allCorners, baseCorners, jbarBase);

            var xbarBase = SunnyDiff.computeXbar(c, activeColumns, baseCorners);
            var xbar = SunnyDiff.interpValues(allCorners, baseCorners, xbarBase);

            var lnRep = SunnyDiff.lnBodiesCountSparseRepresentation(c);
            var pbarBase = SunnyDiff.computePbar(c, lnRep, anchor, baseCorners);
            var pbar = SunnyDiff.interpValues(allCorners, baseCorners, pbarBase);

            var abarBase = SunnyDiff.computeAbar(c, activeColumns, deltaKs, aCorners, baseCorners);
            var abar = SunnyDiff.interpValues(allCorners, aCorners, abarBase);

            var rbarBase = SunnyDiff.computeRbar(c, baseCorners);
            var rbar = SunnyDiff.interpValues(allCorners, baseCorners, rbarBase);

            // :1379-1381 —— ⚠️ 这一版**没有** D2 的 CStepV2（那是原版 sunnyAlgorithm.js 才有的），
            //    而且下面 effectiveWeights 用的是 CArr **自己**（原版是 CArrV2）。
            //    另外 ⚠️ 这两句的插值器是 **reworkMathCore 的老 stepInterp（`<=`）**，
            //    不是 SunnyDiff 里的 stepInterpSunny（`<`）—— 见 StepInterpCore 的注释。
            var (cStep, _, ksStep) = SunnyDiff.computeCAndKsSunny(c, keyUsage, baseCorners);
            var cArr = StepInterpCore(allCorners, baseCorners, cStep);
            var ksArr = StepInterpCore(allCorners, baseCorners, ksStep);

            // :1383-1390
            var dAll = new double[allCorners.Length];

            for (int i = 0; i < allCorners.Length; i++)
            {
                double leftPart = 0.4 * Math.Pow(Math.Pow(abar[i], 3.0 / ksArr[i]) * Math.Min(jbar[i], 8 + 0.85 * jbar[i]), 1.5);
                double rightPart = 0.6 * Math.Pow(Math.Pow(abar[i], 2.0 / 3) * (0.8 * pbar[i] + rbar[i] * 35 / (cArr[i] + 8)), 1.5);
                double sAll = Math.Pow(leftPart + rightPart, 2.0 / 3);
                double tAll = Math.Pow(abar[i], 3.0 / ksArr[i]) * xbar[i] / (xbar[i] + sAll + 1);
                dAll[i] = 2.7 * Math.Pow(sAll, 0.5) * Math.Pow(tAll, 1.5) + sAll * 0.27;
            }

            // :1392-1397
            var gaps = new double[allCorners.Length];

            // ⚠️ JS 在 allCorners.length == 1 时会取到 undefined（NaN）；C# 会直接越界抛异常，
            //    所以这一步跟 SunnyDiff 一样加了长度判断（正常谱面 allCorners 至少有 0 和 T 两个点）。
            if (allCorners.Length > 1)
            {
                gaps[0] = (allCorners[1] - allCorners[0]) / 2;
                gaps[gaps.Length - 1] = (allCorners[allCorners.Length - 1] - allCorners[allCorners.Length - 2]) / 2;

                for (int i = 1; i < allCorners.Length - 1; i++)
                    gaps[i] = (allCorners[i + 1] - allCorners[i - 1]) / 2;
            }

            // :1399-1402 —— ⚠️ 这里必须是 CArr（不是 CArrV2）
            var effectiveWeights = new double[cArr.Length];

            for (int i = 0; i < cArr.Length; i++)
                effectiveWeights[i] = cArr[i] * gaps[i];

            // :1400 —— ⚠️ Array.sort 稳定 → OrderBy
            var sortedIndices = Enumerable.Range(0, dAll.Length).OrderBy(i => dAll[i]).ToArray();
            var dSorted = sortedIndices.Select(i => dAll[i]).ToArray();
            var wSorted = sortedIndices.Select(i => effectiveWeights[i]).ToArray();

            var cumWeights = new double[wSorted.Length];                   // :1404-1409
            double running = 0;

            for (int i = 0; i < wSorted.Length; i++)
            {
                running += wSorted[i];
                cumWeights[i] = running;
            }

            double totalWeight = cumWeights[cumWeights.Length - 1];        // :1411
            var normCumWeights = cumWeights.Select(w => w / totalWeight).ToArray();

            // :1414-1421
            var percentileIndices = SunnyDiff.target_percentiles
                .Select(p => SunnyDiff.bisectLeft(normCumWeights, p)).ToArray();

            double firstGroup = 0;

            for (int i = 0; i < 4; i++)
                firstGroup += dSorted[Math.Min(percentileIndices[i], dSorted.Length - 1)];

            firstGroup /= 4;

            double secondGroup = 0;

            for (int i = 4; i < 8; i++)
                secondGroup += dSorted[Math.Min(percentileIndices[i], dSorted.Length - 1)];

            secondGroup /= 4;

            // :1423-1429
            double num = 0;
            double den = 0;

            for (int i = 0; i < dSorted.Length; i++)
            {
                num += Math.Pow(dSorted[i], 5) * wSorted[i];
                den += wSorted[i];
            }

            double weightedMean = Math.Pow(num / den, 1.0 / 5);

            // :1431-1432 —— `sr = (sr ** 1) / (8 ** 1) * 8;` 是空操作（8 是 2 的幂，除完乘回来精确还原），照抄
            double sr = (0.88 * firstGroup) * 0.25 + (0.94 * secondGroup) * 0.2 + weightedMean * 0.55;
            sr = Math.Pow(sr, 1) / Math.Pow(8, 1) * 8;

            // :1434-1440
            double lnLengthTerm = 0;

            foreach (var n in pre.LnSeq)
                lnLengthTerm += Math.Min(n.End - n.Start, 1000) / 200;

            double totalNotes = pre.NoteSeq.Count + 0.5 * lnLengthTerm;

            sr *= totalNotes / (totalNotes + 60);
            sr = SunnyDiff.rescaleHigh(sr);
            sr *= 0.975;

            return sr;
        }
    }
}
