using System;
using System.Collections.Generic;
using System.Linq;

namespace SwaetPet
{
    /// <summary>
    /// **本地 rework 难度估计器** —— 逐行移植 ManiaMapAnalyser by Leo_Black 的
    /// <c>js/rework/sunnyAlgorithm.js</c>（1022 行）+ 它共用的 <c>js/rework/reworkMathCore.js</c>。
    ///
    /// 为什么要移植：
    ///   • 那个计数器插件的结论**读不到**（它是浏览器插件，自己连 tosu 的 /websocket/v2 拿原始数据、
    ///     在浏览器里算、**算完不回传** —— 详见踩坑记录 88）；
    ///   • 而 <see cref="ManiaDan"/> 那张「难度 → 段位」区间表要的输入是 **rework 难度**，
    ///     **不是 osu! 星级**（用户截图那张图：官方 2.84★ vs 插件 3.71，差 0.87 —— 踩坑 91）。
    ///   所以把它的算法搬进来，自己算这个难度值。
    ///
    /// 移植范围：**只走算出 star 的主路径**（算法里 withPpMetrics / withGraph 那两支没搬 ——
    /// 那是给它的曲线图和 pp 指标用的，我们只要 star + lnRatio + 键数）。
    /// 另外：它原本从 .osu 文本解析，这里改成直接吃 lazer 给的音符（列/头/尾），
    /// 所以 <c>osuFileParser</c> 那一层没搬。
    ///
    /// ⚠️ 移植的规矩：**数值和顺序都要一模一样** —— 所有常数、括号顺序、指数、
    ///    `bisectLeft`/`bisectRight` 的边界、`Set` 去重后的排序、`<=` 还是 `<` 都照抄。
    ///    验证方式：用 Node 跑它**原版** JS（测试\sunny_ref\）处理同一批合成谱面，
    ///    和这里的输出逐个比对（见 `SwaetTest.exe sunny`）。
    /// </summary>
    public static class SunnyDiff
    {
        /// <summary>一个音符：列号、头时间（毫秒）、尾时间（&lt;0 表示普通键）。</summary>
        public readonly record struct Note(int Column, double Start, double End);

        /// <summary>
        /// 算法结果：rework 难度、长条占比、键数、长度因子。
        ///
        /// <see cref="LengthFactor"/> 是 Sunny 最后那一步 <c>totalNotes/(totalNotes+60)</c> 的值
        /// （2026-12-12：分段定级要按**整图长度因子**算，段星数才和整图同刻度 ——
        /// ManiaLiveDan 的 <c>segment.js:estimateRange(lengthFactorOverride)</c> 就是这么做的）。
        /// 旧调用方按三个参数构造仍然能编译。
        /// </summary>
        public readonly record struct Result(double Star, double LnRatio, int Columns, double LengthFactor = 0);

        // ==================== 参数（照抄 JS）====================

        /// <summary>累计权重取的 8 个百分位（reworkMathCore.js 的 targetPercentiles）。</summary>
        internal static readonly double[] target_percentiles = { 0.945, 0.935, 0.925, 0.915, 0.845, 0.835, 0.825, 0.815 };

        /// <summary>sunnyAlgorithm.js: jackNerfer —— 专门压「连点」的那一项。</summary>
        private static double jackNerfer(double delta) => 1 - 7e-5 * Math.Pow(0.15 + Math.Abs(delta - 0.08), -4);

        /// <summary>reworkMathCore.js: rescaleHigh —— 高难段压缩。</summary>
        internal static double rescaleHigh(double sr) => sr <= 9 ? sr : 9 + (sr - 9) * (1 / 1.2);

        /// <summary>十键以下的「横穿」权重矩阵（computeXbar 里那张表，照抄）。</summary>
        private static readonly double[][] cross_matrix =
        {
            new[] { -1.0 },
            new[] { 0.075, 0.075 },
            new[] { 0.125, 0.05, 0.125 },
            new[] { 0.125, 0.125, 0.125, 0.125 },
            new[] { 0.175, 0.25, 0.05, 0.25, 0.175 },
            new[] { 0.175, 0.25, 0.175, 0.175, 0.25, 0.175 },
            new[] { 0.225, 0.35, 0.25, 0.05, 0.25, 0.35, 0.225 },
            new[] { 0.225, 0.35, 0.25, 0.225, 0.225, 0.25, 0.35, 0.225 },
            new[] { 0.275, 0.45, 0.35, 0.25, 0.05, 0.25, 0.35, 0.45, 0.275 },
            new[] { 0.275, 0.45, 0.35, 0.25, 0.275, 0.275, 0.25, 0.35, 0.45, 0.275 },
            new[] { 0.325, 0.55, 0.45, 0.35, 0.25, 0.05, 0.25, 0.35, 0.45, 0.55, 0.325 },
        };

        // ==================== 数学小工具（照搬 reworkMathCore.js）====================

        internal static int bisectLeft(double[] arr, double target)
        {
            int lo = 0;
            int hi = arr.Length;

            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;

                if (arr[mid] < target)
                    lo = mid + 1;
                else
                    hi = mid;
            }

            return lo;
        }

        internal static int bisectRight(double[] arr, double target)
        {
            int lo = 0;
            int hi = arr.Length;

            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;

                if (arr[mid] <= target)
                    lo = mid + 1;
                else
                    hi = mid;
            }

            return lo;
        }

        private static double[] cumulativeSum(double[] x, double[] f)
        {
            var F = new double[x.Length];

            for (int i = 1; i < x.Length; i++)
                F[i] = F[i - 1] + f[i - 1] * (x[i] - x[i - 1]);

            return F;
        }

        private static double queryCumsum(double q, double[] x, double[] F, double[] f)
        {
            if (q <= x[0])
                return 0;

            if (q >= x[x.Length - 1])
                return F[F.Length - 1];

            int i = bisectRight(x, q) - 1;
            return F[i] + f[i] * (q - x[i]);
        }

        private static double[] smoothOnCorners(double[] x, double[] f, double window, double scale = 1.0, string mode = "sum")
        {
            var F = cumulativeSum(x, f);
            var g = new double[f.Length];

            for (int i = 0; i < x.Length; i++)
            {
                double s = x[i];
                double a = Math.Max(s - window, x[0]);
                double b = Math.Min(s + window, x[x.Length - 1]);
                double val = queryCumsum(b, x, F, f) - queryCumsum(a, x, F, f);

                g[i] = mode == "avg"
                    ? (b - a > 0 ? val / (b - a) : 0)
                    : scale * val;
            }

            return g;
        }

        internal static double[] interpValues(double[] newX, double[] oldX, double[] oldVals)
        {
            var output = new double[newX.Length];
            int idx = 0;

            for (int i = 0; i < newX.Length; i++)
            {
                double x = newX[i];

                if (x <= oldX[0])
                {
                    output[i] = oldVals[0];
                    continue;
                }

                if (x >= oldX[oldX.Length - 1])
                {
                    output[i] = oldVals[oldVals.Length - 1];
                    continue;
                }

                while (idx + 1 < oldX.Length && oldX[idx + 1] < x)
                    idx += 1;

                double x0 = oldX[idx];
                double x1 = oldX[idx + 1];
                double y0 = oldVals[idx];
                double y1 = oldVals[idx + 1];

                if (x1 == x0)
                {
                    output[i] = y0;
                    continue;
                }

                double t = (x - x0) / (x1 - x0);
                output[i] = y0 + t * (y1 - y0);
            }

            return output;
        }

        /// <summary>
        /// ⚠️ 这是 **sunny 自己的** stepInterp（精确相等时取前一个采样点）——
        ///    reworkMathCore 里那个（<c>&lt;=</c>）是给 daniel 用的，两者**故意不一样**，
        ///    JS 那边的注释专门写了别把它们合并。
        /// </summary>
        private static double[] stepInterpSunny(double[] newX, double[] oldX, double[] oldVals)
        {
            var output = new double[newX.Length];
            int idx = 0;

            for (int i = 0; i < newX.Length; i++)
            {
                double x = newX[i];

                while (idx + 1 < oldX.Length && oldX[idx + 1] < x)
                    idx += 1;

                int clamped = Math.Max(0, Math.Min(idx, oldVals.Length - 1));
                output[i] = oldVals[clamped];
            }

            return output;
        }

        // ==================== 预处理（对应 preprocessFile）====================

        internal sealed class Chart
        {
            public int K;
            public double T;
            public double X;
            public double LnRatio;
            public List<Note> NoteSeq = new();
            public List<Note>[] NoteSeqByColumn = Array.Empty<List<Note>>();
            public List<Note> LnSeq = new();
            public List<Note> TailSeq = new();
        }

        /// <summary>
        /// 从音符算出 star / lnRatio / 键数。算不出来（键数非法、没音符）返回 null。
        ///
        /// <paramref name="lengthFactorOverride"/> 非空时用它替代本段自然长度因子
        /// （分段评价时传整图因子，段星数就和整图同一刻度；见 <see cref="ChartSegments"/>）。
        /// </summary>
        public static Result? Calculate(IReadOnlyList<Note> notes, int columns, double od, double speedRate = 1.0,
                                       double? lengthFactorOverride = null)
        {
            try
            {
                var chart = preprocess(notes, columns, od, speedRate);

                if (chart == null)
                    return null;

                double star = computeStar(chart, lengthFactorOverride, out double lengthFactor);
                return new Result(star, chart.LnRatio, chart.K, lengthFactor);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "Sunny 难度计算失败（已忽略）");
                return null;
            }
        }

        /// <summary>
        /// 只算「长度因子」<c>totalNotes/(totalNotes+60)</c>，不跑整条难度算法（毫秒级）。
        ///
        /// 公式照抄 <see cref="computeStar"/> 尾部：丢掉最早一个音符后的音符数 +
        /// 0.5 × Σmin(LN 长, 1000)/200。分段器用它把每段星数换算到整图刻度。
        /// </summary>
        public static double LengthFactorOf(IReadOnlyList<Note> notes)
        {
            if (notes == null || notes.Count == 0)
                return 0;

            // preprocess 会按 (Start, Column) 排序后 shift 掉最早那个音符
            var sorted = notes.OrderBy(n => n.Start).ThenBy(n => n.Column).ToList();
            sorted.RemoveAt(0);

            int count = sorted.Count;
            double lnLengthTerm = 0;

            foreach (var n in sorted)
            {
                if (n.End >= 0)
                    lnLengthTerm += Math.Min(n.End - n.Start, 1000) / 200.0;
            }

            double totalNotes = count + 0.5 * lnLengthTerm;
            return totalNotes / (totalNotes + 60);
        }

        /// <summary>
        /// 从一张已经解包好的谱面直接算难度（打图 / 选歌两条路都用它）。
        /// <paramref name="od"/> 要传**谱面原始 OD**（它那边 HR/EZ 是用 odFlag 单独换算的，别重复应用）。
        /// </summary>
        public static Result? FromBeatmap(osu.Game.Beatmaps.IBeatmap beatmap, string mode, int keys, double od)
            => Calculate(PatternAnalyzer.ExtractSunnyNotes(beatmap, mode, keys), keys, od);

        /// <summary>
        /// 给聊天用的一行「这张图的难度」。
        ///
        /// 用户要求：主人问难度/段位时要**如实报 rework 数据、不能修饰** ——
        /// 所以这里把要报的数字和档位名写全，并在行尾写死「原样报、不许修饰」。
        /// ⚠️ 这一行必须同时出现在**打图**和**选歌**两条上下文里：
        ///    实测踩到过（2026-10-02 用户截图）——暂停时问难度，她只会念官方星数，
        ///    然后自己编出「20984 经验 / 31609」，因为这条难度上下文当时只有选歌那条路才会算。
        /// ⚠️ <paramref name="mapName"/> 一定要带：她会**拿前几轮别的图**的数据来答
        ///    （实测：上下文里是 A 图，她报 B 图），把图名写在行里她就没法混。
        /// </summary>
        public static string DescribeForChat(Result r, string mapName = "")
        {
            string rc = ManiaDan.Classify(false, r.Star);
            string ln = r.LnRatio >= 0.15 ? ManiaDan.Classify(true, r.Star) : "";

            string who = string.IsNullOrWhiteSpace(mapName) ? "这张图" : $"**「{mapName}」**（就是现在这张，别拿别的图的数）";

            return $"（{who}的**难度**（本地按 rework 算法算的；档位名按它官方的区间表查，"
                   + "和官方星数不是一个刻度）："
                   + $"rework 难度 {r.Star:F3}；米档位「{rc}」；长条占比 {r.LnRatio * 100:F1}%"
                   + (ln.Length > 0 ? $"；面档位「{ln}」" : "")
                   + "。他问难度/段位时，这些数字和档位名**原样报**，不许修饰、不许换成别的说法。"
                   // ⚠️ 这条是给"她之前答过『上面没给』"准备的：数据刚算好时，历史里还躺着她上一句
                   //    「上面没给，我不编」，模型会顺着历史继续那么说（实测踩到）。所以明确纠偏。
                   + "⚠️ 你要是之前说过「上面没给 / 还没算出来」，那说的是**当时**；"
                   + "**这一次数据已经给了**，照上面直接报，不要再说不给或不知道。）";
        }

        /// <summary>同一件事的日志版（给人看的一行）。</summary>
        public static string DescribeForLog(Result r)
        {
            string rc = ManiaDan.Classify(false, r.Star);
            string ln = r.LnRatio >= 0.15 ? ManiaDan.Classify(true, r.Star) : "";

            return $"{r.Star:F3}（米 {rc}，lnRatio {r.LnRatio:F3}" + (ln.Length > 0 ? $"，面 {ln}" : "") + "）";
        }

        private static Chart? preprocess(IReadOnlyList<Note> notes, int columns, double od, double speedRate)
        {
            if (columns <= 0 || notes.Count == 0)
                return null;

            double timeScale = speedRate != 0 ? 1 / speedRate : 1;

            var seq = new List<Note>(notes.Count);

            foreach (var n in notes)
            {
                double h = Math.Floor(n.Start * timeScale);
                double t = n.End >= 0 ? Math.Floor(n.End * timeScale) : n.End;   // 负数原样保留
                seq.Add(new Note(n.Column, h, t));
            }

            // x：OD 相关的那个基准量（照抄两行）
            double x = 0.3 * Math.Sqrt((64.5 - Math.Ceiling(od * 3)) / 500);
            x = Math.Min(x, 0.6 * (x - 0.09) + 0.09);

            // ⚠️ lnRatio 要按**丢掉最早那个音符之前**的数量算 ——
            //    照抄它 parser 的 getLNRatio（lnCount / noteTypes.length）：
            //    parser 层一个音符都不丢，「丢第一个」是算法后面的事。
            //    （实测：用丢之后的数量算，12 张合成谱会有 ~0.1% 的偏差。）
            int totalNotesBeforeShift = seq.Count;
            int lnNotesBeforeShift = seq.Count(n => n.End >= 0);

            // 先按 (头时间, 列) 排，然后**丢掉最早的那个音符**（照抄 JS 的 shift()）
            seq = seq.OrderBy(n => n.Start).ThenBy(n => n.Column).ToList();
            seq.RemoveAt(0);

            if (seq.Count == 0)
                return null;

            var byColumn = new List<Note>[columns];

            for (int k = 0; k < columns; k++)
                byColumn[k] = new List<Note>();

            foreach (var n in seq)
            {
                if (n.Column >= 0 && n.Column < columns)
                    byColumn[n.Column].Add(n);
            }

            var lnSeq = seq.Where(n => n.End >= 0).ToList();
            var tailSeq = lnSeq.OrderBy(n => n.End).ToList();

            double maxHead = seq.Max(n => n.Start);
            double maxTail = seq.Max(n => n.End);
            double T = Math.Max(maxHead, maxTail) + 1;

            return new Chart
            {
                K = columns,
                T = T,
                X = x,
                LnRatio = totalNotesBeforeShift > 0 ? (double)lnNotesBeforeShift / totalNotesBeforeShift : 0,
                NoteSeq = seq,
                NoteSeqByColumn = byColumn,
                LnSeq = lnSeq,
                TailSeq = tailSeq,
            };
        }

        // ==================== 各个分项（照抄 sunnyAlgorithm.js）====================

        internal static (double[] AllCorners, double[] BaseCorners, double[] ACorners) getCorners(Chart c)
        {
            var cornersBase = new SortedSet<double>();

            foreach (var n in c.NoteSeq)
            {
                cornersBase.Add(n.Start);

                if (n.End >= 0)
                    cornersBase.Add(n.End);
            }

            foreach (double s in cornersBase.ToList())
            {
                cornersBase.Add(s + 501);
                cornersBase.Add(s - 499);
                cornersBase.Add(s + 1);
            }

            cornersBase.Add(0);
            cornersBase.Add(c.T);

            var baseCorners = cornersBase.Where(s => s >= 0 && s <= c.T).ToArray();

            var cornersA = new SortedSet<double>();

            foreach (var n in c.NoteSeq)
            {
                cornersA.Add(n.Start);

                if (n.End >= 0)
                    cornersA.Add(n.End);
            }

            foreach (double s in cornersA.ToList())
            {
                cornersA.Add(s + 1000);
                cornersA.Add(s - 1000);
            }

            cornersA.Add(0);
            cornersA.Add(c.T);

            var aCorners = cornersA.Where(s => s >= 0 && s <= c.T).ToArray();

            var all = new SortedSet<double>(baseCorners);
            all.UnionWith(aCorners);

            return (all.ToArray(), baseCorners, aCorners);
        }

        internal static bool[][] getKeyUsage(Chart c, double[] baseCorners)
        {
            var usage = new bool[c.K][];

            for (int k = 0; k < c.K; k++)
                usage[k] = new bool[baseCorners.Length];

            foreach (var n in c.NoteSeq)
            {
                double startTime = Math.Max(n.Start - 150, 0);
                double endTime = n.End < 0 ? n.Start + 150 : Math.Min(n.End + 150, c.T - 1);
                int leftIdx = bisectLeft(baseCorners, startTime);
                int rightIdx = bisectLeft(baseCorners, endTime);

                for (int idx = leftIdx; idx < rightIdx; idx++)
                {
                    if (n.Column >= 0 && n.Column < c.K)
                        usage[n.Column][idx] = true;
                }
            }

            return usage;
        }

        internal static double[][] getKeyUsage400(Chart c, double[] baseCorners)
        {
            var usage = new double[c.K][];

            for (int k = 0; k < c.K; k++)
                usage[k] = new double[baseCorners.Length];

            const double cornerCoeff = 3.75 / (400.0 * 400.0);

            foreach (var n in c.NoteSeq)
            {
                if (n.Column < 0 || n.Column >= c.K)
                    continue;

                double startTime = Math.Max(n.Start, 0);
                double endTime = n.End < 0 ? n.Start : Math.Min(n.End, c.T - 1);

                int left400Idx = bisectLeft(baseCorners, startTime - 400);
                int leftIdx = bisectLeft(baseCorners, startTime);
                int rightIdx = bisectLeft(baseCorners, endTime);
                int right400Idx = bisectLeft(baseCorners, endTime + 400);

                double rampValue = 3.75 + Math.Min(endTime - startTime, 1500) / 150;

                for (int idx = leftIdx; idx < rightIdx; idx++)
                    usage[n.Column][idx] += rampValue;

                for (int idx = left400Idx; idx < leftIdx; idx++)
                    usage[n.Column][idx] += 3.75 - cornerCoeff * Math.Pow(baseCorners[idx] - startTime, 2);

                for (int idx = rightIdx; idx < right400Idx; idx++)
                    usage[n.Column][idx] += 3.75 - cornerCoeff * Math.Pow(Math.Abs(baseCorners[idx] - endTime), 2);
            }

            return usage;
        }

        internal static double[] computeAnchor(Chart c, double[][] keyUsage400, double[] baseCorners)
        {
            var anchor = new double[baseCorners.Length];

            for (int idx = 0; idx < baseCorners.Length; idx++)
            {
                var counts = new double[c.K];

                for (int k = 0; k < c.K; k++)
                    counts[k] = keyUsage400[k][idx];

                Array.Sort(counts);
                Array.Reverse(counts);

                var nonZero = counts.Where(v => v != 0).ToArray();

                if (nonZero.Length > 1)
                {
                    double walk = 0;
                    double maxWalk = 0;

                    for (int i = 0; i < nonZero.Length - 1; i++)
                    {
                        walk += nonZero[i] * (1 - 4 * Math.Pow(0.5 - nonZero[i + 1] / nonZero[i], 2));
                        maxWalk += nonZero[i];
                    }

                    anchor[idx] = walk / maxWalk;
                }
                else
                {
                    anchor[idx] = 0;
                }
            }

            for (int i = 0; i < anchor.Length; i++)
                anchor[i] = 1 + Math.Min(anchor[i] - 0.18, 5 * Math.Pow(anchor[i] - 0.22, 3));

            return anchor;
        }

        internal sealed class LnRep
        {
            public double[] Points = Array.Empty<double>();
            public double[] Cumsum = Array.Empty<double>();
            public double[] Values = Array.Empty<double>();
        }

        internal static LnRep lnBodiesCountSparseRepresentation(Chart c)
        {
            var diff = new SortedDictionary<double, double>();

            void add(double key, double value)
            {
                diff.TryGetValue(key, out double current);
                diff[key] = current + value;
            }

            foreach (var n in c.LnSeq)
            {
                double t0 = Math.Min(n.Start + 60, n.End);
                double t1 = Math.Min(n.Start + 120, n.End);

                add(t0, 1.3);
                add(t1, -1.3 + 1);
                add(n.End, -1);
            }

            var pointSet = new SortedSet<double> { 0, c.T };
            pointSet.UnionWith(diff.Keys);

            var points = pointSet.ToArray();
            var values = new List<double>();
            var cumsum = new List<double> { 0 };
            double curr = 0;

            for (int i = 0; i < points.Length - 1; i++)
            {
                double t = points[i];

                if (diff.TryGetValue(t, out double d))
                    curr += d;

                double v = Math.Min(curr, 2.5 + 0.5 * curr);
                values.Add(v);

                double segLength = points[i + 1] - points[i];
                cumsum.Add(cumsum[cumsum.Count - 1] + segLength * v);
            }

            return new LnRep { Points = points, Cumsum = cumsum.ToArray(), Values = values.ToArray() };
        }

        private static double lnSum(double a, double b, LnRep rep)
        {
            var points = rep.Points;
            var cumsum = rep.Cumsum;
            var values = rep.Values;

            int i = bisectRight(points, a) - 1;
            int j = bisectRight(points, b) - 1;

            if (i == j)
                return (b - a) * values[i];

            double total = 0;
            total += (points[i + 1] - a) * values[i];
            total += cumsum[j] - cumsum[i + 1];
            total += (b - points[j]) * values[j];
            return total;
        }

        internal static (double[][] DeltaKs, double[] Jbar) computeJbar(Chart c, double[] baseCorners)
        {
            var jks = new double[c.K][];
            var deltaKs = new double[c.K][];

            for (int k = 0; k < c.K; k++)
            {
                jks[k] = new double[baseCorners.Length];
                deltaKs[k] = new double[baseCorners.Length];

                for (int i = 0; i < baseCorners.Length; i++)
                    deltaKs[k][i] = 1e9;
            }

            for (int k = 0; k < c.K; k++)
            {
                var notes = c.NoteSeqByColumn[k];

                for (int i = 0; i < notes.Count - 1; i++)
                {
                    double start = notes[i].Start;
                    double end = notes[i + 1].Start;

                    int leftIdx = bisectLeft(baseCorners, start);
                    int rightIdx = bisectLeft(baseCorners, end);

                    if (leftIdx >= rightIdx)
                        continue;

                    double delta = 0.001 * (end - start);
                    double val = Math.Pow(delta, -1) * Math.Pow(delta + 0.11 * Math.Pow(c.X, 0.25), -1);
                    double jVal = val * jackNerfer(delta);

                    for (int idx = leftIdx; idx < rightIdx; idx++)
                    {
                        jks[k][idx] = jVal;
                        deltaKs[k][idx] = delta;
                    }
                }
            }

            var jbarKs = new double[c.K][];

            for (int k = 0; k < c.K; k++)
                jbarKs[k] = smoothOnCorners(baseCorners, jks[k], 500, 0.001, "sum");

            var jbar = new double[baseCorners.Length];

            for (int i = 0; i < baseCorners.Length; i++)
            {
                double num = 0;
                double den = 0;

                for (int k = 0; k < c.K; k++)
                {
                    double v = jbarKs[k][i];
                    double w = 1 / deltaKs[k][i];
                    num += Math.Pow(Math.Max(v, 0), 5) * w;
                    den += w;
                }

                double raw = num / Math.Max(1e-9, den);
                jbar[i] = Math.Pow(raw, 1.0 / 5);
            }

            return (deltaKs, jbar);
        }

        internal static double[] computeXbar(Chart c, List<int>[] activeColumns, double[] baseCorners)
        {
            if (c.K < 1 || c.K > 10)
                return new double[baseCorners.Length];

            var xks = new double[c.K + 1][];
            var fastCross = new double[c.K + 1][];

            for (int k = 0; k <= c.K; k++)
            {
                xks[k] = new double[baseCorners.Length];
                fastCross[k] = new double[baseCorners.Length];
            }

            var crossCoeff = cross_matrix[c.K];

            for (int k = 0; k <= c.K; k++)
            {
                List<Note> notesInPair;

                if (k == 0)
                    notesInPair = c.NoteSeqByColumn[0];
                else if (k == c.K)
                    notesInPair = c.NoteSeqByColumn[c.K - 1];
                else
                    notesInPair = mergeByHead(c.NoteSeqByColumn[k - 1], c.NoteSeqByColumn[k]);

                for (int i = 1; i < notesInPair.Count; i++)
                {
                    double start = notesInPair[i - 1].Start;
                    double end = notesInPair[i].Start;
                    int idxStart = bisectLeft(baseCorners, start);
                    int idxEnd = bisectLeft(baseCorners, end);

                    if (idxStart >= idxEnd)
                        continue;

                    double delta = 0.001 * (end - start);
                    double val = 0.16 * Math.Pow(Math.Max(c.X, delta), -2);

                    var leftActive = activeColumns[Math.Min(idxStart, activeColumns.Length - 1)];
                    var rightActive = activeColumns[Math.Min(idxEnd, activeColumns.Length - 1)];

                    if ((!leftActive.Contains(k - 1) && !rightActive.Contains(k - 1))
                        || (!leftActive.Contains(k) && !rightActive.Contains(k)))
                        val *= 1 - crossCoeff[k];

                    double fast = Math.Max(0, 0.4 * Math.Pow(Math.Max(Math.Max(delta, 0.06), 0.75 * c.X), -2) - 80);

                    for (int idx = idxStart; idx < idxEnd; idx++)
                    {
                        xks[k][idx] = val;
                        fastCross[k][idx] = fast;
                    }
                }
            }

            var xBase = new double[baseCorners.Length];

            for (int i = 0; i < baseCorners.Length; i++)
            {
                double sum1 = 0;

                for (int k = 0; k <= c.K; k++)
                    sum1 += xks[k][i] * crossCoeff[k];

                double sum2 = 0;

                for (int k = 0; k < c.K; k++)
                {
                    sum2 += Math.Sqrt(fastCross[k][i] * crossCoeff[k]
                                      * fastCross[k + 1][i] * crossCoeff[k + 1]);
                }

                xBase[i] = sum1 + sum2;
            }

            return smoothOnCorners(baseCorners, xBase, 500, 0.001, "sum");
        }

        private static List<Note> mergeByHead(List<Note> a, List<Note> b)
        {
            var result = new List<Note>(a.Count + b.Count);
            int i = 0;
            int j = 0;

            while (i < a.Count && j < b.Count)
            {
                if (a[i].Start <= b[j].Start)
                    result.Add(a[i++]);
                else
                    result.Add(b[j++]);
            }

            while (i < a.Count)
                result.Add(a[i++]);

            while (j < b.Count)
                result.Add(b[j++]);

            return result;
        }

        internal static double[] computePbar(Chart c, LnRep lnRep, double[] anchor, double[] baseCorners)
        {
            double streamBooster(double delta)
            {
                double expr = 7.5 / delta;

                if (160 < expr && expr < 360)
                    return 1 + 1.7e-7 * (expr - 160) * Math.Pow(expr - 360, 2);

                return 1;
            }

            var pStep = new double[baseCorners.Length];

            for (int i = 0; i < c.NoteSeq.Count - 1; i++)
            {
                double hL = c.NoteSeq[i].Start;
                double hR = c.NoteSeq[i + 1].Start;
                double deltaTime = hR - hL;

                if (deltaTime < 1e-9)
                {
                    double spike = 1000 * Math.Pow(0.02 * (4 / c.X - 24), 0.25);
                    int leftIdx = bisectLeft(baseCorners, hL);
                    int rightIdx = bisectRight(baseCorners, hL);

                    for (int idx = leftIdx; idx < rightIdx; idx++)
                        pStep[idx] += spike;

                    continue;
                }

                int left = bisectLeft(baseCorners, hL);
                int right = bisectLeft(baseCorners, hR);

                if (left >= right)
                    continue;

                double delta = 0.001 * deltaTime;
                double v = 1 + 6 * 0.001 * lnSum(hL, hR, lnRep);
                double bVal = streamBooster(delta);

                double inc;

                if (delta < 2 * c.X / 3)
                {
                    inc = Math.Pow(delta, -1)
                          * Math.Pow(0.08 * Math.Pow(c.X, -1) * (1 - 24 * Math.Pow(c.X, -1) * Math.Pow(delta - c.X / 2, 2)), 0.25)
                          * Math.Max(bVal, v);
                }
                else
                {
                    inc = Math.Pow(delta, -1)
                          * Math.Pow(0.08 * Math.Pow(c.X, -1) * (1 - 24 * Math.Pow(c.X, -1) * Math.Pow(c.X / 6, 2)), 0.25)
                          * Math.Max(bVal, v);
                }

                double incMax = Math.Max(inc, inc * 2 - 10);

                for (int idx = left; idx < right; idx++)
                    pStep[idx] += Math.Min(inc * anchor[idx], incMax);
            }

            return smoothOnCorners(baseCorners, pStep, 500, 0.001, "sum");
        }

        internal static double[] computeAbar(Chart c, List<int>[] activeColumns, double[][] deltaKs,
                                           double[] aCorners, double[] baseCorners)
        {
            var dks = new double[Math.Max(c.K - 1, 0)][];

            for (int k = 0; k < c.K - 1; k++)
                dks[k] = new double[baseCorners.Length];

            for (int i = 0; i < baseCorners.Length; i++)
            {
                var cols = activeColumns[i];

                for (int j = 0; j < cols.Count - 1; j++)
                {
                    int k0 = cols[j];
                    int k1 = cols[j + 1];

                    dks[k0][i] = Math.Abs(deltaKs[k0][i] - deltaKs[k1][i])
                                 + 0.4 * Math.Max(0, Math.Max(deltaKs[k0][i], deltaKs[k1][i]) - 0.11);
                }
            }

            var aStep = new double[aCorners.Length];

            for (int i = 0; i < aStep.Length; i++)
                aStep[i] = 1;

            for (int i = 0; i < aCorners.Length; i++)
            {
                double s = aCorners[i];
                int idx = bisectLeft(baseCorners, s);

                if (idx >= baseCorners.Length)
                    idx = baseCorners.Length - 1;

                var cols = activeColumns[idx];

                for (int j = 0; j < cols.Count - 1; j++)
                {
                    int k0 = cols[j];
                    int k1 = cols[j + 1];
                    double dVal = dks[k0][idx];

                    if (dVal < 0.02)
                    {
                        aStep[i] *= Math.Min(0.75 + 0.5 * Math.Max(deltaKs[k0][idx], deltaKs[k1][idx]), 1);
                    }
                    else if (dVal < 0.07)
                    {
                        aStep[i] *= Math.Min(0.65 + 5 * dVal + 0.5 * Math.Max(deltaKs[k0][idx], deltaKs[k1][idx]), 1);
                    }
                }
            }

            return smoothOnCorners(aCorners, aStep, 250, 1, "avg");
        }

        internal static double[] computeRbar(Chart c, double[] baseCorners)
        {
            var rStep = new double[baseCorners.Length];

            var timesByColumn = new double[c.K][];

            for (int i = 0; i < c.K; i++)
                timesByColumn[i] = c.NoteSeqByColumn[i].Select(n => n.Start).ToArray();

            var iList = new double[c.TailSeq.Count];

            for (int i = 0; i < c.TailSeq.Count; i++)
            {
                var note = c.TailSeq[i];
                double hJ = findNextNoteInColumnStart(note, timesByColumn[note.Column], c.NoteSeqByColumn);
                double iH = 0.001 * Math.Abs(note.End - note.Start - 80) / c.X;
                double iT = 0.001 * Math.Abs(hJ - note.End - 80) / c.X;

                iList[i] = 2 / (2 + Math.Exp(-5 * (iH - 0.75)) + Math.Exp(-5 * (iT - 0.75)));
            }

            for (int i = 0; i < c.TailSeq.Count - 1; i++)
            {
                double tStart = c.TailSeq[i].End;
                double tEnd = c.TailSeq[i + 1].End;

                int leftIdx = bisectLeft(baseCorners, tStart);
                int rightIdx = bisectLeft(baseCorners, tEnd);

                if (leftIdx >= rightIdx)
                    continue;

                double deltaR = 0.001 * (tEnd - tStart);
                double rValue = 0.08 * Math.Pow(deltaR, -0.5) * Math.Pow(c.X, -1) * (1 + 0.8 * (iList[i] + iList[i + 1]));

                for (int idx = leftIdx; idx < rightIdx; idx++)
                    rStep[idx] = rValue;
            }

            return smoothOnCorners(baseCorners, rStep, 500, 0.001, "sum");
        }

        /// <summary>findNextNoteInColumn：同一列里排在它后面的那个音符的头时间（没有就是 1e9）。</summary>
        private static double findNextNoteInColumnStart(Note note, double[] times, List<Note>[] byColumn)
        {
            int idx = bisectLeft(times, note.Start);
            var column = byColumn[note.Column];
            return idx + 1 < column.Count ? column[idx + 1].Start : 1e9;
        }

        /// <summary>
        /// ⚠️ 这是 **sunny 自己的** computeCAndKs（D2：多算了 CStepV2 = 头和尾都算命中时间），
        ///    reworkMathCore 里那份没有 V2，是给 daniel 用的。
        /// </summary>
        internal static (double[] CStep, double[] CStepV2, double[] KsStep) computeCAndKsSunny(
            Chart c, bool[][] keyUsage, double[] baseCorners)
        {
            var noteHitTimes = c.NoteSeq.Select(n => n.Start).OrderBy(v => v).ToArray();

            var v2 = new List<double>();

            foreach (var n in c.NoteSeq)
            {
                v2.Add(n.Start);

                if (n.End >= 0)
                    v2.Add(n.End);
            }

            var noteHitTimesV2 = v2.OrderBy(v => v).ToArray();

            var cStep = new double[baseCorners.Length];
            var cStepV2 = new double[baseCorners.Length];
            int lo = 0, hi = 0, lo2 = 0, hi2 = 0;

            for (int i = 0; i < baseCorners.Length; i++)
            {
                double s = baseCorners[i];
                double low = s - 500;
                double high = s + 500;

                while (lo < noteHitTimes.Length && noteHitTimes[lo] < low)
                    lo += 1;

                while (hi < noteHitTimes.Length && noteHitTimes[hi] < high)
                    hi += 1;

                cStep[i] = hi - lo;

                while (lo2 < noteHitTimesV2.Length && noteHitTimesV2[lo2] < low)
                    lo2 += 1;

                while (hi2 < noteHitTimesV2.Length && noteHitTimesV2[hi2] < high)
                    hi2 += 1;

                cStepV2[i] = hi2 - lo2;
            }

            var ksStep = new double[baseCorners.Length];

            for (int i = 0; i < baseCorners.Length; i++)
            {
                int count = 0;

                for (int k = 0; k < c.K; k++)
                {
                    if (keyUsage[k][i])
                        count += 1;
                }

                ksStep[i] = Math.Max(count, 1);
            }

            return (cStep, cStepV2, ksStep);
        }

        // ==================== 主计算（对应 calculate）====================

        private static double computeStar(Chart c, double? lengthFactorOverride, out double lengthFactor)
        {
            var (allCorners, baseCorners, aCorners) = getCorners(c);
            var keyUsage = getKeyUsage(c, baseCorners);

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

            var keyUsage400 = getKeyUsage400(c, baseCorners);
            var anchor = computeAnchor(c, keyUsage400, baseCorners);

            var (deltaKs, jbarBase) = computeJbar(c, baseCorners);
            var jbar = interpValues(allCorners, baseCorners, jbarBase);

            var xbarBase = computeXbar(c, activeColumns, baseCorners);
            var xbar = interpValues(allCorners, baseCorners, xbarBase);

            var lnRep = lnBodiesCountSparseRepresentation(c);
            var pbarBase = computePbar(c, lnRep, anchor, baseCorners);
            var pbar = interpValues(allCorners, baseCorners, pbarBase);

            var abarBase = computeAbar(c, activeColumns, deltaKs, aCorners, baseCorners);
            var abar = interpValues(allCorners, aCorners, abarBase);

            var rbarBase = computeRbar(c, baseCorners);
            var rbar = interpValues(allCorners, baseCorners, rbarBase);

            var (cStep, cStepV2, ksStep) = computeCAndKsSunny(c, keyUsage, baseCorners);
            var cArr = stepInterpSunny(allCorners, baseCorners, cStep);
            var cArrV2 = stepInterpSunny(allCorners, baseCorners, cStepV2);
            var ksArr = stepInterpSunny(allCorners, baseCorners, ksStep);

            var dAll = new double[allCorners.Length];

            for (int i = 0; i < allCorners.Length; i++)
            {
                double leftPart = 0.4 * Math.Pow(Math.Pow(abar[i], 3.0 / ksArr[i]) * Math.Min(jbar[i], 8 + 0.85 * jbar[i]), 1.5);
                double rightPart = 0.6 * Math.Pow(Math.Pow(abar[i], 2.0 / 3) * (0.8 * pbar[i] + rbar[i] * 35 / (cArr[i] + 8)), 1.5);
                double sAll = Math.Pow(leftPart + rightPart, 2.0 / 3);
                double tAll = Math.Pow(abar[i], 3.0 / ksArr[i]) * xbar[i] / (xbar[i] + sAll + 1);
                dAll[i] = 2.7 * Math.Pow(sAll, 0.5) * Math.Pow(tAll, 1.5) + sAll * 0.27;
            }

            var gaps = new double[allCorners.Length];

            if (allCorners.Length > 1)
            {
                gaps[0] = (allCorners[1] - allCorners[0]) / 2;
                gaps[gaps.Length - 1] = (allCorners[allCorners.Length - 1] - allCorners[allCorners.Length - 2]) / 2;

                for (int i = 1; i < allCorners.Length - 1; i++)
                    gaps[i] = (allCorners[i + 1] - allCorners[i - 1]) / 2;
            }

            // 默认（非 Classic）用 C_arrV2 —— 和 JS 里 `options.classicMod === true ? CArr : CArrV2` 一致
            var effectiveWeights = new double[cArrV2.Length];

            for (int i = 0; i < cArrV2.Length; i++)
                effectiveWeights[i] = cArrV2[i] * gaps[i];

            var sortedIndices = Enumerable.Range(0, dAll.Length).OrderBy(i => dAll[i]).ToArray();
            var dSorted = sortedIndices.Select(i => dAll[i]).ToArray();
            var wSorted = sortedIndices.Select(i => effectiveWeights[i]).ToArray();

            var cumWeights = new double[wSorted.Length];
            double running = 0;

            for (int i = 0; i < wSorted.Length; i++)
            {
                running += wSorted[i];
                cumWeights[i] = running;
            }

            double totalWeight = cumWeights[cumWeights.Length - 1];
            var normCumWeights = cumWeights.Select(w => w / totalWeight).ToArray();

            var percentileIndices = target_percentiles.Select(p => bisectLeft(normCumWeights, p)).ToArray();

            double firstGroup = 0;

            for (int i = 0; i < 4; i++)
                firstGroup += dSorted[Math.Min(percentileIndices[i], dSorted.Length - 1)];

            firstGroup /= 4;

            double secondGroup = 0;

            for (int i = 4; i < 8; i++)
                secondGroup += dSorted[Math.Min(percentileIndices[i], dSorted.Length - 1)];

            secondGroup /= 4;

            double num = 0;
            double den = 0;

            for (int i = 0; i < dSorted.Length; i++)
            {
                num += Math.Pow(dSorted[i], 5) * wSorted[i];
                den += wSorted[i];
            }

            double weightedMean = Math.Pow(num / den, 1.0 / 5);

            double sr = (0.88 * firstGroup) * 0.25 + (0.94 * secondGroup) * 0.2 + weightedMean * 0.55;

            double lnLengthTerm = 0;

            foreach (var n in c.LnSeq)
                lnLengthTerm += Math.Min(n.End - n.Start, 1000) / 200;

            double totalNotes = c.NoteSeq.Count + 0.5 * lnLengthTerm;

            lengthFactor = totalNotes / (totalNotes + 60);
            sr *= lengthFactorOverride ?? lengthFactor;
            sr = rescaleHigh(sr);
            sr *= 0.975;

            return sr;
        }
    }
}
