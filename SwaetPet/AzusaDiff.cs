using System;
using System.Collections.Generic;
using System.Linq;

namespace SwaetPet
{
    /// <summary>
    /// 计数器里 Azusa（+它内部用的 Daniel）估算器的移植。
    ///
    /// 逐行移植 ManiaMapAnalyser by Leo_Black 的：
    ///   • <c>js/estimator/azusaEstimator.js</c>（989 行 —— 主体：AZUSA_CONFIG / 三张标定表 /
    ///     特征提取 / 融合 / 残差修正 / 输出标定）
    ///   • <c>js/rework/danielAlgorithm.js</c>（610 行 —— Azusa 内部拿 Daniel 当参考，必须一起搬）
    ///   • <c>js/rework/reworkMathCore.js</c> 里 daniel 用到的那些共享函数
    ///   • <c>js/estimator/danielEstimator.js</c>（Daniel 的包装：只有 4K 用它自己的档位，
    ///     其它键数回退 Sunny）
    ///   • <c>js/estimator/reworkEstimatorUtils.js</c> 的 <c>estimateDanielDan(sr)</c>
    ///   • <c>js/estimator/rcDifficultyFormat.js</c> 的 numericToRcLabel / formatRcBaseLabel
    ///   • Sunny 参考：走 <see cref="SunnyDiff"/>（已经是逐位一致的移植件），
    ///     输入按 <c>sunnyAlgorithm.js</c> 的 preprocessFile 语义构造（
    ///     <c>t = (noteTypes[i] &amp; 128) !== 0 ? noteEnds[i] : -1</c>）。
    ///
    /// 为什么要搬它：真机上用户看到的卡片写的是 Azusa 的结论（<c>Reform 4 low</c> /
    /// <c>{AZUSA} ESTIMATE DIFFICULTY(3.52)</c>），而桌宠以前报的是 ManiaDan 区间表算的
    /// 另一套（<c>Reform 3 mid/high</c>）—— 对不上，用户反馈「段位评判不准」。
    ///
    /// ⚠️ 移植规矩（和 <see cref="SunnyDiff"/> 一样）：**数值和顺序都要一模一样** ——
    ///    常数、括号顺序、指数、<c>&lt;</c> 还是 <c>&lt;=</c>、循环边界、数组下标、
    ///    去重后排序、<c>Math.max/min</c> 的先后、以及 JS 的 <c>toFixed</c> 四舍五入，
    ///    全都照抄，不许「顺手优化」。
    ///
    /// 对照基准：<c>测试\sunny_ref\ref_dump.json</c> 的 <c>azusa</c> / <c>daniel</c> 字段，
    /// 验证入口 <c>测试\AzusaCheck.cs</c>。
    /// </summary>
    public static class AzusaDiff
    {
        /// <summary>
        /// 估算结果。
        ///
        /// <para><b>返回 null 还是 Invalid 结果？</b>—— 本实现<b>照 JS 语义返回 Invalid 结果</b>
        /// （不是 null）：JS 的 <c>runAzusaEstimatorFromText</c> 在「解析失败 / 不是 mania /
        /// 不是 4K / 音符太少」时会走 <c>buildErrorResult()</c>，返回
        /// <c>estDiff = "Invalid: ..."</c>、<c>star = NaN</c>、<c>numericDifficulty = null</c>、
        /// <c>numericDifficultyHint = 错误码</c>。计数器的卡片上也是显示这个字符串，
        /// 所以要让两边「卡片完全对上」，就得把这串原样带回来（<c>ref_dump.json</c> 里非 4K 的
        /// 谱面正是 <c>"Invalid: Azusa only supports 4K"</c>，<c>star</c> 为 null）。</para>
        ///
        /// <para>唯一会返回 null 的情况是<b>内部抛异常</b>（走到 <c>catch</c>）；正常路径不会 null。</para>
        /// </summary>
        /// <param name="Star">azusa 结果的 star（Invalid 时是 <see cref="double.NaN"/>）。</param>
        /// <param name="LnRatio">长条占比（来自 parser 的 getLNRatio）。</param>
        /// <param name="Columns">键数（columnCount）。</param>
        /// <param name="Label">estDiff，例如 "Reform 4 low"；无效时是 "Invalid: ..."。</param>
        /// <param name="Numeric">numericDifficulty（无效时 null）。</param>
        /// <param name="NumericHint">numericDifficultyHint（正常是 "azusa-rc-v1"）。</param>
        /// <param name="RawNumeric">rawNumericDifficulty（无效时 null）。</param>
        public readonly record struct Result(
            double Star,
            double LnRatio,
            int Columns,
            string Label,
            double? Numeric,
            string? NumericHint,
            double? RawNumeric)
        {
            /// <summary>JS 的 <c>debug.code</c>（"UnsupportedKeys" 等）；正常结果为空串。</summary>
            internal string Code { get; init; }

            /// <summary>JS 的 <c>debug.message</c>；正常结果为空串。</summary>
            internal string Message { get; init; }
        }

        // ==================== AZUSA_CONFIG（azusaEstimator.js:6-23）====================

        private const double rcLnRatioLimit = 0.18;
        private const int minNotes = 80;
        private const double rowToleranceMs = 2;

        private const double skillWeightSpeed = 0.36;
        private const double skillWeightStamina = 0.24;
        private const double skillWeightChord = 0.12;
        private const double skillWeightTech = 0.16;
        private const double skillWeightJack = 0.12;

        private const double localPower = 2.15;

        private static readonly double[] decayWindowsMs = { 140, 280, 560, 980 };
        private static readonly double[] decayWeights = { 0.34, 0.30, 0.22, 0.14 };

        private const double lengthRefNotes = 600;
        private const double lengthExponent = 0.22;
        private const double lengthCap = 3.5;

        // ==================== 三张标定表（azusaEstimator.js:25-176，原样搬，不重排）====================

        /// <summary>AZUSA_CALIBRATION_LOW_BLOCKS（每行 [x0, x1, y]）。</summary>
        private static readonly double[][] azusa_calibration_low_blocks =
        {
            new[] { 1.9220, 1.9220, 1.0000 },
            new[] { 2.3660, 2.7684, 1.6667 },
            new[] { 2.8394, 2.8394, 2.0000 },
            new[] { 2.8584, 3.7162, 2.3333 },
            new[] { 3.7798, 3.7798, 3.0000 },
            new[] { 3.8667, 3.8667, 3.0000 },
            new[] { 4.2067, 5.2039, 4.3333 },
            new[] { 5.2506, 5.7713, 5.0667 },
            new[] { 5.8603, 6.1512, 5.3333 },
            new[] { 6.3292, 6.8785, 6.0000 },
            new[] { 7.1715, 7.3617, 6.2000 },
            new[] { 7.4079, 7.8734, 7.2000 },
            new[] { 8.0160, 8.4003, 8.2500 },
            new[] { 8.4133, 8.4133, 9.0000 },
            new[] { 8.9031, 9.4775, 9.5667 },
            new[] { 9.6488, 9.6488, 10.0000 },
            new[] { 9.8301, 9.8301, 10.3000 },
        };

        /// <summary>AZUSA_CALIBRATION_HIGH_BLOCKS（每行 [x0, x1, y]）。</summary>
        private static readonly double[][] azusa_calibration_high_blocks =
        {
            new[] { 11.4336, 11.4336, 10.4000 },
            new[] { 11.4436, 11.4436, 10.5000 },
            new[] { 11.6012, 11.6665, 10.6500 },
            new[] { 11.6696, 12.2317, 11.5000 },
            new[] { 12.3295, 12.3919, 11.7500 },
            new[] { 12.5238, 12.5238, 12.0000 },
            new[] { 12.5318, 12.8329, 12.1400 },
            new[] { 12.8605, 12.9781, 12.2800 },
            new[] { 12.9868, 13.1170, 12.7800 },
            new[] { 13.2003, 13.4418, 12.7857 },
            new[] { 13.4660, 13.5829, 12.9250 },
            new[] { 13.6044, 13.9924, 13.3667 },
            new[] { 14.0583, 14.0583, 13.4000 },
            new[] { 14.0795, 14.2266, 13.4600 },
            new[] { 14.2346, 14.2346, 13.6000 },
            new[] { 14.2414, 14.2414, 13.7000 },
            new[] { 14.2903, 14.2903, 14.0000 },
            new[] { 14.3258, 14.4760, 14.1200 },
            new[] { 14.5365, 14.6006, 14.1333 },
            new[] { 14.7269, 14.8716, 14.1333 },
            new[] { 15.0048, 15.0048, 14.4000 },
            new[] { 15.0521, 15.0521, 14.4000 },
            new[] { 15.0521, 15.0521, 14.4000 },
            new[] { 15.0950, 15.0950, 14.4000 },
            new[] { 15.2335, 15.2335, 14.4000 },
            new[] { 15.2388, 15.5821, 14.7385 },
            new[] { 15.6977, 15.7002, 14.8500 },
            new[] { 15.7535, 16.1593, 15.0667 },
            new[] { 16.2009, 16.2958, 15.1000 },
            new[] { 16.3172, 16.4748, 15.7600 },
            new[] { 16.5620, 16.9083, 15.9833 },
            new[] { 16.9485, 16.9485, 16.0000 },
            new[] { 17.0216, 17.3799, 16.1000 },
            new[] { 17.4616, 17.4616, 16.4000 },
            new[] { 17.5167, 17.5167, 16.4000 },
            new[] { 17.5306, 17.9077, 16.6400 },
            new[] { 18.1973, 18.1973, 17.2000 },
            new[] { 18.2026, 18.2026, 17.2000 },
            new[] { 18.4562, 19.3477, 17.9500 },
            new[] { 19.3477, 20.5000, 18.2000 },
            new[] { 20.5000, 22.0000, 18.6000 },
            new[] { 22.0000, 24.0000, 19.2000 },
            new[] { 24.0000, 27.0000, 20.0000 },
        };

        /// <summary>AZUSA_ISOTONIC_POINTS（每行 [x, y]）。</summary>
        private static readonly double[][] azusa_isotonic_points =
        {
            new[] { 1.3868, 1.0000 },
            new[] { 1.4574, 1.0000 },
            new[] { 1.5361, 1.0000 },
            new[] { 1.6320, 1.5000 },
            new[] { 1.9833, 2.5800 },
            new[] { 2.2465, 2.6000 },
            new[] { 2.3344, 2.8000 },
            new[] { 2.5779, 3.4500 },
            new[] { 3.8277, 3.6000 },
            new[] { 4.2824, 4.3429 },
            new[] { 4.5665, 4.6250 },
            new[] { 4.8016, 4.6750 },
            new[] { 4.9529, 5.1500 },
            new[] { 5.1029, 5.4000 },
            new[] { 5.2475, 5.4750 },
            new[] { 5.5039, 5.9000 },
            new[] { 5.6951, 6.0143 },
            new[] { 5.9213, 6.4000 },
            new[] { 6.0093, 6.9000 },
            new[] { 6.1337, 7.2000 },
            new[] { 6.7092, 7.4400 },
            new[] { 7.2846, 7.5000 },
            new[] { 7.4233, 7.8000 },
            new[] { 7.9790, 8.6000 },
            new[] { 8.2927, 8.6143 },
            new[] { 9.0829, 9.5000 },
            new[] { 9.4639, 9.6154 },
            new[] { 9.8115, 10.0000 },
            new[] { 9.8344, 10.4000 },
            new[] { 10.0013, 10.4000 },
            new[] { 10.0778, 10.5000 },
            new[] { 10.1054, 10.5000 },
            new[] { 10.1435, 10.6000 },
            new[] { 10.4782, 10.6462 },
            new[] { 10.8866, 10.8000 },
            new[] { 11.0934, 11.1727 },
            new[] { 11.3266, 11.2867 },
            new[] { 11.4970, 11.4000 },
            new[] { 11.6024, 11.4750 },
            new[] { 11.6947, 11.6000 },
            new[] { 11.8932, 12.0636 },
            new[] { 12.0076, 12.3000 },
            new[] { 12.2947, 12.4150 },
            new[] { 12.7583, 12.4500 },
            new[] { 12.8756, 12.9000 },
            new[] { 12.9268, 12.9000 },
            new[] { 13.0042, 13.2000 },
            new[] { 13.2387, 13.2694 },
            new[] { 13.4620, 13.4400 },
            new[] { 13.5467, 13.5000 },
            new[] { 13.6016, 13.7375 },
            new[] { 13.9609, 13.9500 },
            new[] { 14.1414, 14.0250 },
            new[] { 14.2226, 14.0762 },
            new[] { 14.3178, 14.1273 },
            new[] { 14.3786, 14.1643 },
            new[] { 14.4421, 14.2182 },
            new[] { 14.4825, 14.3000 },
            new[] { 14.5063, 14.3750 },
            new[] { 14.5452, 14.4778 },
            new[] { 14.6359, 14.5850 },
            new[] { 14.7301, 14.6389 },
            new[] { 14.8846, 14.7906 },
            new[] { 15.0424, 14.9263 },
            new[] { 15.2159, 15.0944 },
            new[] { 15.3942, 15.1875 },
            new[] { 15.5380, 15.3300 },
            new[] { 15.8096, 15.5320 },
            new[] { 16.0262, 16.1000 },
            new[] { 16.0702, 16.1000 },
            new[] { 16.2738, 16.1267 },
            new[] { 16.4723, 16.3579 },
            new[] { 16.7156, 16.8000 },
            new[] { 17.1446, 17.0600 },
            new[] { 17.5478, 17.2000 },
            new[] { 17.6403, 17.2000 },
            new[] { 17.7603, 17.2000 },
            new[] { 17.8264, 17.6000 },
            new[] { 18.1258, 17.9750 },
            new[] { 18.5000, 18.2000 },
            new[] { 19.2000, 18.7000 },
            new[] { 20.0000, 19.2000 },
            new[] { 21.2000, 19.8000 },
            new[] { 22.5000, 20.0000 },
        };

        // ==================== 小工具（azusaEstimator.js:178-236）====================

        /// <summary>
        /// JS 的 <c>Number.prototype.toFixed(n)</c>（四舍五入，.5 远离零）。
        ///
        /// ⚠️ 必须**先乘再 floor(+0.5)**，不能直接对格式化后的字符串做 C# 的
        /// <c>Math.Round</c>（银行家舍入）—— 也不要用 <c>ToString("F4")</c>，
        /// 它是「最近偶数」且可能走另一种十进制转换路径，跟 V8 不一致。
        /// 这里刻意复刻 V8 的 <c>DoubleToFixed</c>：先算 <c>|x| * 10^n</c>（双精度），
        /// 再 <c>Math.floor(v + 0.5)</c>，最后取符号余数 —— 连浮点表示造成的偏差
        /// （例如 0.145 * 100 == 14.499999999999998）都跟 JS 一样。
        /// </summary>
        private static double jsToFixed(double x, int digits)
        {
            if (double.IsNaN(x) || double.IsInfinity(x))
                return x;

            double scale = Math.Pow(10, digits);
            double v = Math.Abs(x) * scale;

            if (v >= 1e21)
                return x;

            double f = Math.Floor(v + 0.5);
            double result = f / scale;

            return x < 0 ? -result : result;
        }

        /// <summary>azusaEstimator.js:195 <c>clamp</c>。</summary>
        private static double clamp(double value, double min, double max)
            => Math.Max(min, Math.Min(max, value));

        /// <summary>azusaEstimator.js:199 <c>safeDiv</c>。</summary>
        private static double safeDiv(double a, double b, double fallback = 0)
        {
            if (!double.IsFinite(a) || !double.IsFinite(b) || Math.Abs(b) < 1e-9)
                return fallback;

            return a / b;
        }

        /// <summary>azusaEstimator.js:204 <c>fmt4</c>（只用于 debug，返回 null 表示非有限）。</summary>
        private static double? fmt4(double value)
            => double.IsFinite(value) ? jsToFixed(value, 4) : null;

        /// <summary>azusaEstimator.js:208 <c>piecewiseLinear</c>。</summary>
        private static double piecewiseLinear(double x, double[][] knots, int valueCol = 1)
        {
            double v = x;

            if (!double.IsFinite(v) || knots == null || knots.Length == 0)
                return v;

            if (v <= knots[0][0])
                return knots[0][valueCol];

            int last = knots.Length - 1;

            if (v >= knots[last][0])
                return knots[last][valueCol];

            for (int i = 0; i < last; i += 1)
            {
                double x0 = knots[i][0];
                double y0 = knots[i][valueCol];
                double x1 = knots[i + 1][0];
                double y1 = knots[i + 1][valueCol];

                if (v >= x0 && v <= x1)
                    return y0 + safeDiv((v - x0) * (y1 - y0), x1 - x0, 0);
            }

            return v;
        }

        /// <summary>azusaEstimator.js:222 <c>piecewiseBlock</c>。</summary>
        private static double piecewiseBlock(double x, double[][] blocks)
        {
            double v = x;

            if (!double.IsFinite(v) || blocks == null || blocks.Length == 0)
                return v;

            if (v <= blocks[0][0])
                return blocks[0][2];

            int last = blocks.Length - 1;

            for (int i = 0; i < blocks.Length; i += 1)
            {
                double x0 = blocks[i][0];
                double x1 = blocks[i][1];
                double y = blocks[i][2];

                if (v >= x0 && v <= x1)
                    return y;

                if (i < last && v > x1 && v < blocks[i + 1][0])
                {
                    double t = safeDiv(v - x1, blocks[i + 1][0] - x1, 0);
                    return y * (1 - t) + blocks[i + 1][2] * t;
                }
            }

            return blocks[last][2];
        }

        // ==================== 参考估算器的数值换算（azusaEstimator.js:238-311）====================

        /// <summary>azusaEstimator.js:238 <c>estimateDanielNumeric</c>。</summary>
        private static double? estimateDanielNumeric(DanielRawResult? result)
        {
            if (result == null)
                return null;

            double? numericRaw = result.Value.Numeric;

            if (numericRaw != null && double.IsFinite(numericRaw.Value))
                return numericRaw.Value;

            // JS 里还有「numericDifficulty 是字符串且能 Number() 出来」那一支 ——
            // reworkEstimatorUtils 只会给 number / null，这条分支在我们的数据流里到不了，
            // 但为了逐字语义还是保留（构造 NumericResult 的地方已经把它归一成 double?）。

            double star = result.Value.Star;

            if (!double.IsFinite(star))
                return null;

            // Piecewise map keeps Daniel high-end semantics while extending low-end below Alpha.
            if (star >= 6.56)
            {
                double normalized = clamp((star - 6.56) / 0.58, 0, 9.99);
                return jsToFixed(11 + normalized, 2);
            }

            double lowPart = -2 + 13 * Math.Pow(clamp(star / 6.56, 0, 1), 1.72);
            return jsToFixed(lowPart, 2);
        }

        /// <summary>azusaEstimator.js:266 <c>hasDanielNativeNumeric</c>。</summary>
        private static bool hasDanielNativeNumeric(DanielRawResult? result)
        {
            double? raw = result?.Numeric;

            if (raw == null)
                return false;

            return double.IsFinite(raw.Value);
        }

        /// <summary>azusaEstimator.js:279 <c>estimateSunnyNumeric</c>。</summary>
        private static double? estimateSunnyNumeric(SunnyDiff.Result? result)
        {
            if (result == null)
                return null;

            double star = result.Value.Star;

            if (!double.IsFinite(star))
                return null;

            double numeric = 2.85 + 1.33 * star;
            return jsToFixed(clamp(numeric, -2, 20), 2);
        }

        /// <summary>azusaEstimator.js:289 <c>quantileFromSorted</c>。</summary>
        private static double quantileFromSorted(double[] sortedValues, double q)
        {
            if (sortedValues.Length == 0)
                return 0;

            double t = clamp(q, 0, 1) * (sortedValues.Length - 1);
            int left = (int)Math.Floor(t);
            int right = Math.Min(sortedValues.Length - 1, left + 1);
            double w = t - left;

            return (sortedValues[left] * (1 - w)) + (sortedValues[right] * w);
        }

        /// <summary>azusaEstimator.js:301 <c>powerMean</c>。</summary>
        private static double powerMean(double[] values, double p)
        {
            if (values.Length == 0)
                return 0;

            double acc = 0;

            foreach (double value in values)
                acc += Math.Pow(Math.Max(value, 0), p);

            return Math.Pow(acc / values.Length, 1 / p);
        }

        // ==================== 特征提取（azusaEstimator.js:313-509）====================

        /// <summary>azusaEstimator.js:313 <c>buildTapNotes</c> 产出的音符。</summary>
        private struct Tap
        {
            public double T;
            public double C;
            public int Hand;
            public int RowSize;
        }

        private static List<Tap> buildTapNotes(ParsedChart parsed)
        {
            var taps = new List<Tap>();
            var columns = parsed.Columns;
            var starts = parsed.NoteStarts;
            int n = Math.Min(columns.Count, starts.Count);

            for (int i = 0; i < n; i += 1)
            {
                double col = columns[i];
                double time = starts[i];

                if (!double.IsFinite(col) || !double.IsFinite(time))
                    continue;

                taps.Add(new Tap
                {
                    T = time,
                    C = col,
                    Hand = col < 2 ? 0 : 1,
                    RowSize = 1,
                });
            }

            // JS: taps.sort((a,b) => a.t !== b.t ? a.t - b.t : a.c - b.c)（Array.sort 稳定，
            //     但这里是全序比较，稳定性不影响结果）
            return taps
                .OrderBy(x => x.T)
                .ThenBy(x => x.C)
                .ToList();
        }

        /// <summary>azusaEstimator.js:341 <c>annotateRows</c>。</summary>
        private static void annotateRows(List<Tap> taps, double toleranceMs)
        {
            if (taps.Count == 0)
                return;

            int rowStart = 0;

            for (int i = 1; i <= taps.Count; i += 1)
            {
                bool shouldFlush = i == taps.Count
                    || Math.Abs(taps[i].T - taps[rowStart].T) > toleranceMs;

                if (!shouldFlush)
                    continue;

                int rowSize = i - rowStart;

                for (int j = rowStart; j < i; j += 1)
                {
                    var tap = taps[j];
                    tap.RowSize = rowSize;
                    taps[j] = tap;
                }

                rowStart = i;
            }
        }

        /// <summary>azusaEstimator.js:361 <c>expDecayFactor</c>。</summary>
        private static double expDecayFactor(double dtMs, double tauMs)
        {
            if (!double.IsFinite(dtMs) || dtMs <= 0)
                return 1;

            return Math.Exp(-dtMs / tauMs);
        }

        /// <summary>azusaEstimator.js:368 <c>skillFromStates</c>。</summary>
        private static double skillFromStates(double[] states)
        {
            double sum = 0;

            for (int i = 0; i < states.Length; i += 1)
                sum += states[i] * decayWeights[i];

            return sum;
        }

        /// <summary>azusaEstimator.js:376 <c>buildDifficultyCurve</c> 的返回结构。</summary>
        private sealed class DifficultyCurve
        {
            public double[] Local = Array.Empty<double>();
            public double[] SpeedSeries = Array.Empty<double>();
            public double[] StaminaSeries = Array.Empty<double>();
            public double[] ChordSeries = Array.Empty<double>();
            public double[] TechSeries = Array.Empty<double>();
            public double[] JackSeries = Array.Empty<double>();
            public double[] Times = Array.Empty<double>();
            public double[] Density250 = Array.Empty<double>();
            public double[] Density500 = Array.Empty<double>();
            public double[] JackRawSeries = Array.Empty<double>();
            public double[] ColumnCounts = new double[4];
            public double ChordNoteCount;
        }

        /// <summary>azusaEstimator.js:376 <c>buildDifficultyCurve</c>。</summary>
        private static DifficultyCurve buildDifficultyCurve(List<Tap> taps)
        {
            int windows = decayWindowsMs.Length;

            var speedStates = new double[windows];
            var staminaStates = new double[windows];
            var chordStates = new double[windows];
            var techStates = new double[windows];
            var jackStates = new double[windows];

            var lastByColumn = new[] { -1e9, -1e9, -1e9, -1e9 };
            var lastByHand = new[] { -1e9, -1e9 };

            var density250 = new List<double>();
            var density500 = new List<double>();
            var jackRawSeries = new List<double>();
            var columnCounts = new double[4];
            double chordNoteCount = 0;
            int cursor250 = 0;
            int cursor500 = 0;

            var local = new List<double>();
            var speedSeries = new List<double>();
            var staminaSeries = new List<double>();
            var chordSeries = new List<double>();
            var techSeries = new List<double>();
            var jackSeries = new List<double>();
            var times = new List<double>();

            double prevTime = taps.Count > 0 ? taps[0].T : 0;
            double prevAny1 = -1e9;
            double prevAny2 = -1e9;
            double prevCol = 0;

            for (int i = 0; i < taps.Count; i += 1)
            {
                Tap note = taps[i];
                double t = note.T;
                double c = note.C;
                columnCounts[(int)c] += 1;

                if (note.RowSize >= 2)
                    chordNoteCount += 1;

                double dtGlobal = i == 0 ? 0 : Math.Max(0, t - prevTime);
                double dtSame = Math.Max(0, t - lastByColumn[(int)c]);
                double dtHand = Math.Max(0, t - lastByHand[note.Hand]);
                double dtAny = Math.Max(0, t - prevAny1);

                while (cursor250 < i && t - taps[cursor250].T > 250)
                    cursor250 += 1;

                while (cursor500 < i && t - taps[cursor500].T > 500)
                    cursor500 += 1;

                double d250 = (i - cursor250 + 1) / 0.25;
                double d500 = (i - cursor500 + 1) / 0.5;
                density250.Add(d250);
                density500.Add(d500);

                double jack = Math.Pow(190 / (dtSame + 35), 1.16);
                jackRawSeries.Add(jack);
                double stream = Math.Pow(170 / (dtAny + 30), 1.07);
                double handStream = Math.Pow(185 / (dtHand + 42), 1.08);

                double movement = Math.Abs(c - prevCol) / 3;
                double rhythmRatio = safeDiv(Math.Max(dtAny, 1), Math.Max(t - prevAny2, 1), 1);
                double rhythmChaos = Math.Abs(Math.Log2(clamp(rhythmRatio, 0.2, 5)));

                double rowChord = Math.Max(0, note.RowSize - 1);
                double chord = Math.Pow(rowChord + 1, 1.22) - 1;

                double speedInput = 0.60 * stream + 0.30 * handStream + 0.10 * jack;
                double jackInput = jack * (1 + 0.15 * chord);
                double staminaInput = 0.48 * (d500 / 11) + 0.27 * (d250 / 15) + 0.25 * stream;
                double chordInput = chord * (1 + 0.10 * Math.Min(1.5, stream));
                double techInput = 0.45 * rhythmChaos + 0.30 * movement
                    + 0.25 * (rowChord > 0 ? 1 + 0.3 * rowChord : 0);

                for (int j = 0; j < windows; j += 1)
                {
                    double tau = decayWindowsMs[j];
                    double decay = expDecayFactor(dtGlobal, tau);
                    speedStates[j] = speedStates[j] * decay + speedInput;
                    staminaStates[j] = staminaStates[j] * decay + staminaInput;
                    chordStates[j] = chordStates[j] * decay + chordInput;
                    techStates[j] = techStates[j] * decay + techInput;
                    jackStates[j] = jackStates[j] * decay + jackInput;
                }

                double speedSkill = skillFromStates(speedStates);
                double staminaSkill = skillFromStates(staminaStates);
                double chordSkill = skillFromStates(chordStates);
                double techSkill = skillFromStates(techStates);
                double jackSkill = skillFromStates(jackStates);

                double p = localPower;
                double weightSum = skillWeightSpeed + skillWeightStamina + skillWeightChord
                    + skillWeightTech + skillWeightJack;
                double combined = Math.Pow(
                    (
                        skillWeightSpeed * Math.Pow(Math.Max(speedSkill, 0), p)
                        + skillWeightStamina * Math.Pow(Math.Max(staminaSkill, 0), p)
                        + skillWeightChord * Math.Pow(Math.Max(chordSkill, 0), p)
                        + skillWeightTech * Math.Pow(Math.Max(techSkill, 0), p)
                        + skillWeightJack * Math.Pow(Math.Max(jackSkill, 0), p)
                    )
                    / weightSum,
                    1 / p);

                local.Add(combined);
                speedSeries.Add(speedSkill);
                staminaSeries.Add(staminaSkill);
                chordSeries.Add(chordSkill);
                techSeries.Add(techSkill);
                jackSeries.Add(jackSkill);
                times.Add(t);

                prevAny2 = prevAny1;
                prevAny1 = t;
                prevTime = t;
                prevCol = c;
                lastByColumn[(int)c] = t;
                lastByHand[note.Hand] = t;
            }

            return new DifficultyCurve
            {
                Local = local.ToArray(),
                SpeedSeries = speedSeries.ToArray(),
                StaminaSeries = staminaSeries.ToArray(),
                ChordSeries = chordSeries.ToArray(),
                TechSeries = techSeries.ToArray(),
                JackSeries = jackSeries.ToArray(),
                Times = times.ToArray(),
                Density250 = density250.ToArray(),
                Density500 = density500.ToArray(),
                JackRawSeries = jackRawSeries.ToArray(),
                ColumnCounts = columnCounts,
                ChordNoteCount = chordNoteCount,
            };
        }

        /// <summary>azusaEstimator.js:517 里 <c>summarize</c> 的返回。</summary>
        private struct Summary
        {
            public double Q97;
            public double Q94;
            public double Q90;
            public double Q75;
            public double Q50;
            public double TailMean;
            public double Pm;
        }

        /// <summary>azusaEstimator.js:517 <c>summarize</c>（含 tailMean / powerMean）。</summary>
        private static Summary summarize(double[] values)
        {
            // JS: [...values].sort((a,b) => a - b) —— 数值升序
            var sorted = (double[])values.Clone();
            Array.Sort(sorted);

            double q97 = quantileFromSorted(sorted, 0.97);
            double q94 = quantileFromSorted(sorted, 0.94);
            double q90 = quantileFromSorted(sorted, 0.90);
            double q75 = quantileFromSorted(sorted, 0.75);
            double q50 = quantileFromSorted(sorted, 0.50);

            int tailCount = Math.Max(8, (int)Math.Floor(sorted.Length * 0.04));
            double tailSum = 0;

            for (int i = sorted.Length - tailCount; i < sorted.Length; i += 1)
                tailSum += sorted[i];

            double tailMean = tailSum / tailCount;
            double pm = powerMean(values, 2.6);

            return new Summary
            {
                Q97 = q97,
                Q94 = q94,
                Q90 = q90,
                Q75 = q75,
                Q50 = q50,
                TailMean = tailMean,
                Pm = pm,
            };
        }

        /// <summary>azusaEstimator.js:511 <c>computeAzusaNumericFromCurve</c>。</summary>
        private static double computeAzusaNumericFromCurve(DifficultyCurve curve, int noteCount)
        {
            var local = curve.Local;

            if (local.Length == 0)
                return 0;

            var speed = summarize(curve.SpeedSeries);
            var stamina = summarize(curve.StaminaSeries);
            var chord = summarize(curve.ChordSeries);
            var tech = summarize(curve.TechSeries);
            var jack = summarize(curve.JackSeries);

            double density250 = powerMean(curve.Density250, 1.18);
            double density500 = powerMean(curve.Density500, 1.12);

            double lengthBoost = Math.Min(lengthCap,
                Math.Pow(Math.Max(noteCount, 1) / lengthRefNotes, lengthExponent));

            double peakBlend =
                (0.26 * speed.Q97)
                + (0.22 * stamina.Q97)
                + (0.10 * chord.Q97)
                + (0.10 * tech.Q97)
                + (0.10 * jack.Q97)
                + (0.06 * speed.Q90)
                + (0.04 * stamina.Q90)
                + (0.02 * chord.Q90)
                + (0.02 * tech.Q90)
                + (0.02 * jack.Q90);

            double sustainBlend =
                (0.18 * speed.Q75)
                + (0.16 * stamina.Q75)
                + (0.08 * chord.Q75)
                + (0.06 * tech.Q75)
                + (0.08 * jack.Q75)
                + (0.10 * speed.TailMean)
                + (0.08 * stamina.TailMean)
                + (0.04 * chord.TailMean)
                + (0.04 * tech.TailMean)
                + (0.04 * jack.TailMean);

            double densityBlend = (0.14 * Math.Log(1 + density250)) + (0.22 * Math.Log(1 + density500));
            double midBlend =
                (0.16 * speed.Q50) + (0.13 * stamina.Q50)
                + (0.06 * chord.Q50) + (0.06 * tech.Q50) + (0.06 * jack.Q50);

            double raw =
                (0.52 * peakBlend) + (0.26 * sustainBlend)
                + (0.10 * densityBlend) + (0.08 * midBlend) + (0.04 * lengthBoost);
            double scaled = 0.82 + (0.43 * raw);

            double maxColumn = curve.ColumnCounts.Max();
            double anchorImbalance = safeDiv((maxColumn / Math.Max(noteCount, 1)) - 0.25, 0.75, 0);
            double chordRate = safeDiv(curve.ChordNoteCount, Math.Max(noteCount, 1), 0);

            var jackSorted = (double[])curve.JackRawSeries.Clone();
            Array.Sort(jackSorted);
            double jackQ95 = quantileFromSorted(jackSorted, 0.95);

            // Chordjack interaction: chord density × jack density co-occurrence
            double chordjackBoost = clamp(
                2.5
                * clamp((chordRate - 0.40) * 3.5, 0, 1)
                * clamp((jackQ95 - 1.25) * 2.8, 0, 1)
                * clamp(1 - (anchorImbalance * 8), 0, 1),
                0,
                2.2);

            double totalTimeSec = Math.Max(1,
                (curve.Times[curve.Times.Length - 1] - curve.Times[0]) / 1000);
            double avgNPS = noteCount / totalTimeSec;
            double midSpeedBonus = clamp((avgNPS - 9) * 0.04, 0, 0.35)
                * clamp((19 - avgNPS) * 0.25, 0, 1);

            double corrected = scaled + chordjackBoost + midSpeedBonus;
            return clamp(corrected, -2, 20);
        }

        // ==================== 融合 / 标定 / 残差（azusaEstimator.js:600-820）====================

        /// <summary>azusaEstimator.js:600 <c>resolveRcBlendComponents</c> 的返回。</summary>
        private struct BlendDetails
        {
            public double? Value;
            public double? LowGateSource;
            public double? LowGate;
            public double? HighGate;
            public double? LowBase;
            public double? HighBase;
        }

        /// <summary>曲线统计量（对应 JS 里到处传的那个 <c>curveHints</c> / <c>curveStats</c>）。</summary>
        private readonly struct CurveStats
        {
            public CurveStats(double anchorImbalance, double chordRate, double jackQ95)
            {
                AnchorImbalance = anchorImbalance;
                ChordRate = chordRate;
                JackQ95 = jackQ95;
            }

            public double AnchorImbalance { get; }
            public double ChordRate { get; }
            public double JackQ95 { get; }
        }

        /// <summary>azusaEstimator.js:600 <c>resolveRcBlendComponents</c>。</summary>
        private static BlendDetails resolveRcBlendComponents(
            double? primaryNumeric,
            double? danielNumeric,
            double? sunnyNumeric,
            CurveStats? curveHints = null)
        {
            double? primary = primaryNumeric != null && double.IsFinite(primaryNumeric.Value)
                ? primaryNumeric : null;
            double? daniel = danielNumeric != null && double.IsFinite(danielNumeric.Value)
                ? danielNumeric : null;
            double? sunny = sunnyNumeric != null && double.IsFinite(sunnyNumeric.Value)
                ? sunnyNumeric : null;

            if (daniel == null && primary == null && sunny == null)
            {
                return new BlendDetails
                {
                    Value = null,
                    LowGateSource = null,
                    LowGate = null,
                    HighGate = null,
                    LowBase = null,
                    HighBase = null,
                };
            }

            // JS: const lowGateSource = daniel != null ? daniel : (sunny ?? primary ?? 0);
            double lowGateSource = daniel ?? sunny ?? primary ?? 0;
            double lowGate = clamp((9.61 - lowGateSource) / 4.94, 0, 1);
            double highGate = 1 - lowGate;

            double? lowBase;
            {
                if (sunny == null)
                {
                    lowBase = null;
                }
                else
                {
                    double value = (-8.317) + (1.536 * sunny.Value);

                    if (primary != null)
                        value += 0.011 * primary.Value;

                    if (daniel != null)
                        value += 0.049 * daniel.Value;

                    if (lowGate > 0)
                    {
                        double primaryPart = primary != null ? Math.Max(0, primary.Value - 10.4) : 0;
                        double sunnyPart = Math.Max(0, sunny.Value - 9.84);
                        double lowSunnyConvex = Math.Pow(Math.Max(0, 7.935 - sunny.Value), 2);
                        value += lowGate * ((0.442 * sunnyPart) + (0.016 * primaryPart) + (0.235 * lowSunnyConvex));
                    }

                    lowBase = value;
                }
            }

            double? highBase;
            {
                double? dUse = daniel ?? sunny ?? primary;

                if (dUse == null)
                {
                    highBase = null;
                }
                else
                {
                    double primaryUse = primary ?? dUse.Value;
                    double sunnyUse = sunny ?? dUse.Value;

                    double value = (0.809 * dUse.Value) + (0.057 * primaryUse) + (0.165 * sunnyUse) + 0.183;

                    double highMask = clamp((lowGateSource - 14.83) / 2.667, 0, 1);

                    if (highMask > 0)
                    {
                        value += highMask
                            * ((-0.154 * Math.Max(0, primaryUse - dUse.Value))
                               + (0.081 * Math.Max(0, sunnyUse - dUse.Value)));
                    }

                    double? anchorImbalance = curveHints != null && double.IsFinite(curveHints.Value.AnchorImbalance)
                        ? curveHints.Value.AnchorImbalance : null;
                    double? chordRate = curveHints != null && double.IsFinite(curveHints.Value.ChordRate)
                        ? curveHints.Value.ChordRate : null;
                    double? jackQ95 = curveHints != null && double.IsFinite(curveHints.Value.JackQ95)
                        ? curveHints.Value.JackQ95 : null;

                    if (anchorImbalance != null && chordRate != null && jackQ95 != null)
                    {
                        double anchorLift = clamp(
                            0.20
                            * Math.Max(0, jackQ95.Value - 2.08)
                            * Math.Max(0, 0.24 - chordRate.Value)
                            * Math.Max(0, anchorImbalance.Value - 0.10),
                            0,
                            0.25);

                        value += anchorLift;
                    }

                    highBase = value;
                }
            }

            double lowLift = double.IsFinite(lowGateSource)
                ? Math.Max(0, 9.889 - lowGateSource) * 0.257
                : 0;

            if (lowBase == null && highBase == null)
            {
                return new BlendDetails
                {
                    Value = null,
                    LowGateSource = lowGateSource,
                    LowGate = lowGate,
                    HighGate = highGate,
                    LowBase = lowBase,
                    HighBase = highBase,
                };
            }

            if (lowBase == null)
            {
                return new BlendDetails
                {
                    Value = highBase,
                    LowGateSource = lowGateSource,
                    LowGate = lowGate,
                    HighGate = highGate,
                    LowBase = lowBase,
                    HighBase = highBase,
                };
            }

            if (highBase == null)
            {
                return new BlendDetails
                {
                    Value = lowBase.Value + lowLift,
                    LowGateSource = lowGateSource,
                    LowGate = lowGate,
                    HighGate = highGate,
                    LowBase = lowBase,
                    HighBase = highBase,
                };
            }

            return new BlendDetails
            {
                Value = (lowBase.Value * lowGate) + ((highBase.Value + lowLift) * highGate),
                LowGateSource = lowGateSource,
                LowGate = lowGate,
                HighGate = highGate,
                LowBase = lowBase,
                HighBase = highBase,
            };
        }

        /// <summary>azusaEstimator.js:725 <c>calibrateAzusaNumeric</c>。</summary>
        private static double calibrateAzusaNumeric(double value, double? lowGate = null, double? highGate = null)
        {
            double v = value;

            if (!double.IsFinite(v))
                return v;

            double low = piecewiseBlock(v, azusa_calibration_low_blocks);
            double high = piecewiseBlock(v, azusa_calibration_high_blocks);

            double? lg = lowGate != null && double.IsFinite(lowGate.Value)
                ? clamp(lowGate.Value, 0, 1) : null;
            double? hg = highGate != null && double.IsFinite(highGate.Value)
                ? clamp(highGate.Value, 0, 1) : null;

            if (lg == null && hg == null)
                return v < 11 ? low : high;

            double lw = lg ?? Math.Max(0, 1 - (hg ?? 0));
            double hw = hg ?? Math.Max(0, 1 - lw);
            double ws = lw + hw;

            if (ws <= 1e-6)
                return v < 11 ? low : high;

            return (lw * low + hw * high) / ws;
        }

        /// <summary>azusaEstimator.js:740 <c>calibrateAzusaOutputNumeric</c>。</summary>
        private static double calibrateAzusaOutputNumeric(double value)
            => piecewiseLinear(value, azusa_isotonic_points, 1);

        /// <summary>azusaEstimator.js:744 <c>computeCurveGapResidualCorrection</c>。</summary>
        private static double computeCurveGapResidualCorrection(
            double baseNumeric,
            BlendDetails blendDetails,
            CurveStats curveStats,
            double? primaryNumeric,
            double? sunnyNumeric,
            double? danielNumeric)
        {
            double x = baseNumeric;

            if (!double.IsFinite(x))
                return 0;

            double highGate = blendDetails.HighGate != null && double.IsFinite(blendDetails.HighGate.Value)
                ? clamp(blendDetails.HighGate.Value, 0, 1) : 0;
            double primary = primaryNumeric != null && double.IsFinite(primaryNumeric.Value)
                ? primaryNumeric.Value : x;
            double sunny = sunnyNumeric != null && double.IsFinite(sunnyNumeric.Value)
                ? sunnyNumeric.Value : x;
            double daniel = danielNumeric != null && double.IsFinite(danielNumeric.Value)
                ? danielNumeric.Value : x;

            double ds = daniel - sunny;
            double sp = sunny - primary;
            double anchorImbalance = double.IsFinite(curveStats.AnchorImbalance) ? curveStats.AnchorImbalance : 0;
            double chordRate = double.IsFinite(curveStats.ChordRate) ? curveStats.ChordRate : 0;
            double jackQ95 = double.IsFinite(curveStats.JackQ95) ? curveStats.JackQ95 : 0;

            double residual = (
                4.335282
                + (-0.170459 * x)
                + (-1.622303 * Math.Max(0, 11 - x))
                + (1.328125 * Math.Max(0, 12.5 - x))
                + (-0.042829 * Math.Max(0, 14 - x))
                + (-0.834997 * highGate)
                + (3.060352 * highGate * Math.Max(0, 11 - x))
                + (-1.744638 * highGate * Math.Max(0, 12.5 - x))
                + (0.409922 * ds)
                + (0.041072 * sp)
                + (-0.388231 * highGate * ds)
                + (-0.170185 * highGate * sp)
                + (3.466868 * anchorImbalance)
                + (-1.743778 * chordRate)
                + (-0.094758 * jackQ95)
                + (2.626366 * anchorImbalance * jackQ95)
                + (1.836357 * chordRate * jackQ95)
                + (-2.612648 * highGate * anchorImbalance)
                + (-2.493596 * highGate * chordRate)
            );

            return clamp(residual, -1.2, 1.2);
        }

        /// <summary>azusaEstimator.js:785 <c>computeReferenceCorrection</c>。</summary>
        private static double computeReferenceCorrection(double azusaEst, double? danielNumeric, double? sunnyNumeric)
        {
            double x = azusaEst;

            if (!double.IsFinite(x))
                return 0;

            if (x < 10.0 || x > 17.5)
                return 0;

            double? daniel = danielNumeric != null && double.IsFinite(danielNumeric.Value)
                ? danielNumeric : null;
            double? sunny = sunnyNumeric != null && double.IsFinite(sunnyNumeric.Value)
                ? sunnyNumeric : null;

            // Range-dependent gate and coefficients
            double gate, coeffD, coeffS;

            if (x < 11.5)
            {
                gate = clamp((x - 10.0) / 1.5, 0, 1);
                coeffD = 0.10;
                coeffS = 0.06;
            }
            else if (x < 12.5)
            {
                gate = 1.0;
                coeffD = 0.20;
                coeffS = 0.13;
            }
            else if (x < 16.0)
            {
                gate = 1.0;
                coeffD = 0.40;
                coeffS = 0.25;
            }
            else
            {
                gate = clamp((17.5 - x) / 1.5, 0, 1);
                coeffD = 0.28;
                coeffS = 0.17;
            }

            double correction = 0;

            if (daniel != null)
                correction += coeffD * (daniel.Value - x);

            if (sunny != null)
                correction += coeffS * (sunny.Value - x);

            return clamp(correction * gate, -1.2, 1.2);
        }

        // ==================== rcDifficultyFormat.js（数值 → 档位名）====================

        private static readonly string[] greek_by_index =
        {
            "Alpha", "Beta", "Gamma", "Delta", "Epsilon",
            "Emik Zeta", "Thaumiel Eta", "CloverWisp Theta", "Iota", "Kappa",
        };

        private static readonly (string Suffix, double Offset)[] rc_tier_candidates =
        {
            ("low", -0.4), ("mid/low", -0.2), ("mid", 0.0), ("mid/high", 0.2), ("high", 0.4),
        };

        /// <summary>rcDifficultyFormat.js:39 <c>formatRcBaseLabel</c>。</summary>
        private static string formatRcBaseLabel(int baseLevel)
        {
            if (baseLevel <= 0)
            {
                double introLevel = clamp(baseLevel + 3, 1, 3);
                return $"Intro {introLevel}";
            }

            if (baseLevel <= 10)
                return $"Reform {baseLevel}";

            int greekIndex = (int)clamp(baseLevel - 11, 0, greek_by_index.Length - 1);
            return greek_by_index[greekIndex];
        }

        /// <summary>
        /// rcDifficultyFormat.js:53 <c>numericToRcLabel</c>。
        ///
        /// ⚠️ 和 <see cref="ManiaDan.NumericToRcLabel"/> 的算法一样（同一份 JS 的移植），
        ///    但**这里是照抄 JS 原文的**，Azusa 的标签一律走这个，避免以后 ManiaDan 被改动时
        ///    两边悄悄分叉。<c>Intro {introLevel}</c> 那一支在 JS 里是模板串拼一个**数字**，
        ///    C# 这边要跟 JS 的 <c>String(number)</c> 一致（1/2/3 都是整数，格式相同）。
        /// </summary>
        internal static string NumericToRcLabel(double numeric)
        {
            double value = numeric;

            if (!double.IsFinite(value))
                return "Invalid";

            double clamped = clamp(value, -2.4, 20.4);

            bool hasBest = false;
            int bestBase = 0;
            string bestSuffix = "mid";
            double bestDistance = 0;

            for (int b = -2; b <= 20; b += 1)
            {
                foreach (var tier in rc_tier_candidates)
                {
                    double centerValue = b + tier.Offset;
                    double distance = Math.Abs(clamped - centerValue);

                    if (!hasBest || distance < bestDistance)
                    {
                        bestDistance = distance;
                        bestBase = b;
                        bestSuffix = tier.Suffix;
                        hasBest = true;
                    }
                }
            }

            if (!hasBest)
                return "Invalid";

            return $"{formatRcBaseLabel(bestBase)} {bestSuffix}";
        }

        // ==================== Daniel 的 star → 档位（reworkEstimatorUtils.js:36）====================

        private static readonly (double Mean, string Name)[] dan_means =
        {
            (6.562, "Alpha"),
            (6.957, "Beta"),
            (7.459, "Gamma"),
            (7.939, "Delta"),
            (9.095, "Epsilon"),
            (9.473, "Emik Zeta"),
            (10.162, "Thaumiel Eta"),
            (10.782, "CloverWisp Theta"),
        };

        private const int dan_order_start = 11;

        private static readonly double[][] dan_boundaries = precomputeDanBoundaries();

        /// <summary>reworkEstimatorUtils.js:16 <c>precomputeDanBoundaries</c>。</summary>
        private static double[][] precomputeDanBoundaries()
        {
            var means = dan_means.Select(m => m.Mean).ToArray();
            var boundaries = new List<double[]>();

            for (int i = 0; i < dan_means.Length; i += 1)
            {
                double mean = means[i];
                double lower = i > 0
                    ? (means[i - 1] + mean) / 2
                    : mean - (((means[1] + mean) / 2) - mean);
                double upper = i < means.Length - 1
                    ? (mean + means[i + 1]) / 2
                    : mean + ((mean - means[i - 1]) / 2);
                boundaries.Add(new[] { lower, upper });
            }

            return boundaries.ToArray();
        }

        /// <summary>reworkEstimatorUtils.js:36 <c>estimateDanielDan</c>。</summary>
        private static (string Label, double? Numeric) estimateDanielDan(double sr)
        {
            if (!double.IsFinite(sr))
                return ("Unknown", null);

            if (sr < dan_boundaries[0][0])
                return ($"< {dan_means[0].Name} Low", null);

            if (sr >= dan_boundaries[dan_boundaries.Length - 1][1])
                return ($"> {dan_means[dan_means.Length - 1].Name} High", null);

            for (int i = 0; i < dan_means.Length; i += 1)
            {
                double lower = dan_boundaries[i][0];
                double upper = dan_boundaries[i][1];

                if (sr >= lower && sr < upper)
                {
                    double tRaw = (sr - lower) / (upper - lower);
                    double t = Math.Max(0, Math.Min(tRaw, 1));
                    double numeric = jsToFixed(dan_order_start + i + t, 2);

                    string label;

                    if (t < 1.0 / 3)
                        label = $"{dan_means[i].Name} Low";
                    else if (t < 2.0 / 3)
                        label = $"{dan_means[i].Name} Mid";
                    else
                        label = $"{dan_means[i].Name} High";

                    return (label, numeric);
                }
            }

            return ("Unknown", null);
        }

        // ==================== 对外 API ====================

        /// <summary>
        /// Azusa 估算（对应 JS 的 <c>runAzusaEstimatorFromText(osuText, options, parsed)</c>）。
        ///
        /// 我们只走真机那一组选项：<c>speedRate = 1.0</c>、<c>odFlag = null</c>、
        /// <c>cvtFlag = null</c>、<c>withGraph = false</c>、<c>forceSunnyReferenceHo = false</c>
        /// —— 也就是 <c>ref_dump.json</c> 里 <c>azusa</c> 字段的那一组。
        ///
        /// ⚠️ JS 里 <c>forceSunnyReferenceHo</c> 的默认值是 <b>true</b>
        /// （<c>options.forceSunnyReferenceHo !== false</c>）：为 true 时 Sunny 参考要先把谱面
        /// 过一遍 <c>modHO()</c>（长条全变单键）。<c>ref_dump.json</c> 显式传了 false 才走原始谱面。
        /// 这里默认按 false（和基准一致），另开 <see cref="CalculateWithSunnyReferenceHo"/>
        /// 保留 true 那条分支 —— 计数器设置里它是 true、Mixed 路由时又会显式传 false。
        /// </summary>
        public static Result? Calculate(string osuText, double speedRate = 1.0, string? odFlag = null)
            => CalculateCore(osuText, forceSunnyReferenceHo: false, speedRate, odFlag);

        /// <summary>
        /// 同上，但 Sunny 参考走 <c>cvtFlag: "HO"</c>（JS 里 <c>forceSunnyReferenceHo = true</c> 那条，
        /// 也就是计数器默认设置下走的分支）。数值链路完全一样，只有 Sunny 参考的输入谱面不同。
        /// </summary>
        public static Result? CalculateWithSunnyReferenceHo(string osuText, double speedRate = 1.0, string? odFlag = null)
            => CalculateCore(osuText, forceSunnyReferenceHo: true, speedRate, odFlag);

        /// <summary>
        /// 只算 Daniel（对应 JS 的 <c>runDanielEstimatorFromText(osuText, options)</c>，
        /// <c>options</c> 是 <c>dump_ref.mjs</c> 里那组）。
        ///
        /// ⚠️ 语义（照 JS）：解析失败 → "Invalid: ..."；<b>非 4K</b> → 回退 Sunny
        /// （<c>danielEstimator.js:18</c> 的 <c>-3</c>）；4K → 用 <c>estimateDanielDan(star)</c>
        /// 的标签/数值，此时 <c>NumericHint</c> 在数值为空时是字符串 <c>"N/A"</c>（不是 null）。
        /// </summary>
        public static Result? CalculateDaniel(string osuText, double speedRate = 1.0, string? odFlag = null)
            => CalculateDanielCore(osuText, speedRate, odFlag);

        // ==================== Daniel 内部结果载体 ====================

        /// <summary>Daniel 那三种「算不出来」的形态（对应 JS 的返回码 -1 / -2 / -3 和正常值）。</summary>
        private enum DanielResultKind
        {
            Ok,
            ParseFailed,
            NotMania,
            UnsupportedKeys,
        }

        /// <summary>Daniel 估算的输出（对应 <c>runDanielEstimatorFromText</c> 的返回值）。</summary>
        private readonly struct DanielRawResult
        {
            public DanielRawResult(
                DanielResultKind kind, double star, double lnRatio, int columnCount, double? numeric)
            {
                Kind = kind;
                Star = star;
                LnRatio = lnRatio;
                ColumnCount = columnCount;
                Numeric = numeric;
            }

            public DanielResultKind Kind { get; }
            public double Star { get; }
            public double LnRatio { get; }
            public int ColumnCount { get; }

            /// <summary>JS 的 <c>numericDifficulty</c>（Azusa 用它判「有没有原生数值」）。</summary>
            public double? Numeric { get; }
        }

        /// <summary>
        /// 跑一遍 Daniel 估算（对应 <c>runDanielEstimatorFromText</c>）。
        ///
        /// ⚠️ 这里**只做档位/数值的换算**，不算区间表那条（那条只在非 4K 的回退路径上用，
        ///    归 <see cref="CalculateDanielCore"/> 管）—— Azusa 内部只需要
        ///    <c>estimateDanielNumeric()</c> / <c>hasDanielNativeNumeric()</c> 要的两个字段。
        /// </summary>
        private static DanielRawResult CallDanielEstimator(string osuText, ParsedChart parsedData,
                                                          double speedRate = 1.0, string? odFlag = null)
        {
            // ★ 用户 2026-10-03：mod 要一路传下去 —— Daniel 原版就有 (osuText, speedRate, odFlag) 三个参数
            //   （danielAlgorithm.js:85 起就是 `1/speedRate` 缩放音符时间），以前我们钉死成 1.0。
            var raw = DanielDiff.Calculate(osuText, speedRate, parsedData, out int code);

            if (code == -1)
                return new DanielRawResult(DanielResultKind.ParseFailed, double.NaN, parsedData.LnRatio, 0, null);

            if (code == -2)
                return new DanielRawResult(DanielResultKind.NotMania, double.NaN, parsedData.LnRatio, 0, null);

            if (code == -3)
                return new DanielRawResult(DanielResultKind.UnsupportedKeys, double.NaN, parsedData.LnRatio, 0, null);

            if (raw == null)
                return new DanielRawResult(DanielResultKind.ParseFailed, double.NaN, parsedData.LnRatio, 0, null);

            double star = raw.Value.Star;
            bool useDanielDifficulty = raw.Value.ColumnCount == 4;
            double? numeric = useDanielDifficulty ? estimateDanielDan(star).Numeric : null;

            return new DanielRawResult(
                DanielResultKind.Ok, star, raw.Value.LnRatio, raw.Value.ColumnCount, numeric);
        }

        /// <summary>
        /// JS 的 <c>buildErrorResult(code, message)</c>。
        /// ⚠️ 它把 <c>star</c> 设成 <c>Number.NaN</c> —— <c>ref_dump.json</c> 里被 <c>clean()</c>
        /// 洗成了 null（JSON 存不了 NaN），我们这边保留 NaN（C# 的 <c>double.NaN</c>）。
        /// </summary>
        private static Result BuildErrorResult(string code, string message, double lnRatio = 0, int columnCount = 0)
            => new Result(
                Star: double.NaN,
                LnRatio: double.IsFinite(lnRatio) ? lnRatio : 0,
                Columns: columnCount,
                Label: $"Invalid: {message}",
                Numeric: null,
                NumericHint: code,
                RawNumeric: null)
            {
                Code = code,
                Message = message,
            };

        /// <summary>把解析结果转成 <see cref="SunnyDiff"/> 要的音符表（语义对齐 sunnyAlgorithm.js:180-189）。</summary>
        private static List<SunnyDiff.Note> BuildSunnyNotes(ParsedChart parsed)
        {
            var notes = new List<SunnyDiff.Note>(parsed.Columns.Count);

            for (int i = 0; i < parsed.Columns.Count; i += 1)
            {
                // JS: let t = (p.noteTypes[i] & 128) !== 0 ? p.noteEnds[i] : -1;
                double t = (parsed.NoteTypes[i] & 128) != 0 ? parsed.NoteEnds[i] : -1;
                notes.Add(new SunnyDiff.Note(parsed.Columns[i], parsed.NoteStarts[i], t));
            }

            return notes;
        }

        /// <summary>Sunny 参考（对应 JS 的 <c>runSunnyEstimatorFromText</c>）。</summary>
        private static SunnyDiff.Result? runSunnyReference(string osuText, bool forceHo, ParsedChart pristineParsed,
                                                           double speedRate = 1.0, string? odFlag = null)
        {
            if (forceHo)
            {
                // JS 的 cvtFlag = "HO"：在 **clone** 上做 modHO，之后 Sunny 读的就是改过的图。
                // （计数器/`ref_dump` 里这条分支用的是 fresh parse + modHO，对共享 parsed
                //   则先 clone —— 行为一样：原始 parsed 不被改。）
                var parser = new OsuTextParser(osuText);
                parser.Process();
                parser.ModHO();
                var hoParsed = parser.GetParsedData();

                return SunnyDiff.Calculate(BuildSunnyNotes(hoParsed), hoParsed.ColumnCount,
                                           SwaetMods.OdWithFlag(hoParsed.Od, odFlag), speedRate);
            }

            return SunnyDiff.Calculate(BuildSunnyNotes(pristineParsed), pristineParsed.ColumnCount,
                                       SwaetMods.OdWithFlag(pristineParsed.Od, odFlag), speedRate);
        }

        /// <summary>Azusa 主流程（对应 azusaEstimator.js:822-989）。</summary>
        private static Result? CalculateCore(string osuText, bool forceSunnyReferenceHo,
                                             double speedRate = 1.0, string? odFlag = null)
            => CalculateCore(osuText, forceSunnyReferenceHo, null, speedRate, odFlag);

        /// <summary>
        /// 调试用的中间量（对应 JS 结果的 <c>debug</c> 字段）。
        /// ⚠️ 只在**同一个线程**上刚刚调用过 <see cref="Calculate"/> 之后有效
        /// （<c>[ThreadStatic]</c>，避免并发计算时互相串数据）；只给对照测试用，生产代码别读。
        ///
        /// public 是**给测试工程用的**：`测试\SwaetTest.csproj` 是 ProjectReference，
        /// 看不到 `internal`（这项目一路的做法就是把要给测试看的东西放开可见性，见 ManiaDan）。
        /// </summary>
        [ThreadStatic]
        private static Dictionary<string, double?>? lastDebug;

        public static Dictionary<string, double?> LastDebug
            => lastDebug ?? new Dictionary<string, double?>();

        private static Result? CalculateCore(
            string osuText, bool forceSunnyReferenceHo, Dictionary<string, double?>? debug,
            double speedRate = 1.0, string? odFlag = null)
        {
            lastDebug = debug ?? new Dictionary<string, double?>();

            try
            {
                var parser = new OsuTextParser(osuText ?? "");
                parser.Process();
                var parsedData = parser.GetParsedData();

                // JS: Number(parsedData?.lnRatio) || 0 —— NaN 或 0 都归 0
                double lnRatio = double.IsFinite(parsedData.LnRatio) && parsedData.LnRatio != 0
                    ? parsedData.LnRatio : 0;
                int columnCount = parsedData.ColumnCount != 0 ? parsedData.ColumnCount : 0;

                if (parsedData.Status == "Fail")
                    return BuildErrorResult("ParseFailed", "Beatmap parse failed", lnRatio, columnCount);

                if (parsedData.Status == "NotMania")
                    return BuildErrorResult("NotMania", "Beatmap mode is not mania", lnRatio, columnCount);

                if (columnCount != 4)
                    return BuildErrorResult("UnsupportedKeys", "Azusa only supports 4K", lnRatio, columnCount);

                // ⚠️ 到这里之前 JS 就短路了（非 4K 直接 buildErrorResult），根本不会去调
                //    Daniel / Sunny —— 所以 debug 里那些数值字段在 Invalid 结果是**不存在的**。
                //    对照测试就是靠这一点判断「这张图是不是在 4K 检查那里就返回了」。
                var taps = buildTapNotes(parsedData);

                if (taps.Count < minNotes)
                {
                    return BuildErrorResult(
                        "TooShort",
                        $"Insufficient notes for stable estimate ({taps.Count})",
                        lnRatio,
                        columnCount);
                }

                // ★ 用户 2026-10-03：「rework 也要算上 DT 或其他 mod 情况下 LN 的数据」——
                //   原版 JS 一直有这一支（azusaEstimator.js:857-865）：
                //     timeScale = 1/speedRate；scaledTaps.t = taps.t * timeScale；
                //     annotateRows(scaledTaps, rowToleranceMs * timeScale)
                //   以前我们把它钉成 1.0，所以米档位不随 mod 变。
                if (speedRate <= 0)
                    speedRate = 1.0;

                double timeScale = 1 / speedRate;
                List<Tap> scaledTaps = taps;

                if (Math.Abs(timeScale - 1.0) > 1e-12)
                {
                    scaledTaps = new List<Tap>(taps.Count);

                    foreach (var tap in taps)
                    {
                        var t = tap;
                        t.T *= timeScale;
                        scaledTaps.Add(t);
                    }
                }

                annotateRows(scaledTaps, rowToleranceMs * timeScale);

                var curve = buildDifficultyCurve(scaledTaps);
                double primaryNumeric = computeAzusaNumericFromCurve(curve, taps.Count);

                double maxColumn = curve.ColumnCounts.Max();
                double anchorImbalance = safeDiv((maxColumn / Math.Max(taps.Count, 1)) - 0.25, 0.75, 0);
                double chordRate = safeDiv(curve.ChordNoteCount, Math.Max(taps.Count, 1), 0);

                var jackSorted = (double[])curve.JackRawSeries.Clone();
                Array.Sort(jackSorted);
                double jackQ95 = quantileFromSorted(jackSorted, 0.95);

                var curveStats = new CurveStats(anchorImbalance, chordRate, jackQ95);

                double? danielNumeric = null;
                DanielRawResult? danielResult = null;
                bool danielHasNativeNumeric = false;

                try
                {
                    danielResult = CallDanielEstimator(osuText ?? "", parsedData, speedRate, odFlag);
                    danielNumeric = estimateDanielNumeric(danielResult);
                    danielHasNativeNumeric = hasDanielNativeNumeric(danielResult);
                }
                catch
                {
                    danielNumeric = null;
                    danielResult = null;
                    danielHasNativeNumeric = false;
                }

                double? sunnyNumeric = null;
                SunnyDiff.Result? sunnyResult = null;

                try
                {
                    sunnyResult = runSunnyReference(osuText ?? "", forceSunnyReferenceHo, parsedData, speedRate, odFlag);
                    sunnyNumeric = estimateSunnyNumeric(sunnyResult);
                }
                catch
                {
                    sunnyNumeric = null;
                    sunnyResult = null;
                }

                double? danielNumericForBlend = danielNumeric;

                if (!danielHasNativeNumeric && danielNumeric != null && double.IsFinite(danielNumeric.Value))
                {
                    double highSignal = Math.Max(
                        Math.Max(
                            double.IsFinite(primaryNumeric) ? primaryNumeric : double.NegativeInfinity,
                            sunnyNumeric != null && double.IsFinite(sunnyNumeric.Value)
                                ? sunnyNumeric.Value : double.NegativeInfinity),
                        danielNumeric.Value);

                    if (highSignal < 14)
                    {
                        // azusaEstimator.js:920-926 —— speedDelta 用的是**真 mod 的 rate**
                        double speedDelta = speedRate - 1.0;
                        double fallbackScale = speedDelta < 0
                            ? clamp((-speedDelta) * 0.43, 0, 1)
                            : clamp(speedDelta * 0.35, 0, 1);

                        danielNumericForBlend = danielNumeric.Value * fallbackScale;
                    }
                }

                var blendDetails = resolveRcBlendComponents(
                    primaryNumeric, danielNumericForBlend, sunnyNumeric, curveStats);

                double? numericDifficulty = blendDetails.Value;

                double calibratedNumeric = numericDifficulty != null
                    ? calibrateAzusaNumeric(numericDifficulty.Value, blendDetails.LowGate, blendDetails.HighGate)
                    : double.NaN;

                double curveGapResidual = computeCurveGapResidualCorrection(
                    calibratedNumeric,
                    blendDetails,
                    curveStats,
                    primaryNumeric,
                    sunnyNumeric,
                    danielNumericForBlend);

                double preOutputNumeric = clamp(calibratedNumeric + curveGapResidual, -2, 20);
                double outputNumeric = calibrateAzusaOutputNumeric(preOutputNumeric);
                double refCorrection = computeReferenceCorrection(outputNumeric, danielNumericForBlend, sunnyNumeric);
                double finalNumeric = clamp(outputNumeric + refCorrection, -2, 20);
                string estDiff = NumericToRcLabel(finalNumeric);

                double star = jsToFixed(3.4 + 0.38 * finalNumeric, 4);

                lastDebug = new Dictionary<string, double?>
                {
                    ["primaryNumeric"] = fmt4(primaryNumeric),
                    ["blendNumeric"] = fmt4(numericDifficulty ?? double.NaN),
                    ["danielNumeric"] = fmt4(danielNumeric ?? double.NaN),
                    ["danielNumericForBlend"] = fmt4(danielNumericForBlend ?? double.NaN),
                    ["sunnyStar"] = sunnyResult?.Star,
                    ["sunnyNumeric"] = fmt4(sunnyNumeric ?? double.NaN),
                    ["calibratedNumeric"] = fmt4(calibratedNumeric),
                    ["anchorImbalance"] = fmt4(anchorImbalance),
                    ["chordRate"] = fmt4(chordRate),
                    ["jackQ95"] = fmt4(jackQ95),
                    ["curveGapResidual"] = fmt4(curveGapResidual),
                    ["outputNumeric"] = fmt4(outputNumeric),
                    ["postCurveGapResidual"] = fmt4(refCorrection),
                    ["finalNumeric"] = fmt4(finalNumeric),
                    ["lowGateSource"] = blendDetails.LowGateSource,
                    ["lowGate"] = blendDetails.LowGate,
                    ["highGate"] = blendDetails.HighGate,
                    ["lowBase"] = blendDetails.LowBase,
                    ["highBase"] = blendDetails.HighBase,
                };

                return new Result(
                    Star: star,
                    LnRatio: lnRatio,
                    Columns: columnCount,
                    Label: estDiff,
                    Numeric: jsToFixed(finalNumeric, 2),
                    NumericHint: "azusa-rc-v1",
                    RawNumeric: jsToFixed(primaryNumeric, 4))
                {
                    Code = "",
                    Message = "",
                };
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "Azusa 难度计算失败（已忽略）");
                return null;
            }
        }

        /// <summary>Daniel 的包装（对应 danielEstimator.js:9-44）。</summary>
        private static Result? CalculateDanielCore(string osuText, double speedRate = 1.0, string? odFlag = null)
        {
            try
            {
                var parser = new OsuTextParser(osuText ?? "");
                parser.Process();
                var parsedData = parser.GetParsedData();

                int columnCount = parsedData.ColumnCount != 0 ? parsedData.ColumnCount : 0;

                // JS: Number(parsedData?.lnRatio) || 0
                double lnRatio = double.IsFinite(parsedData.LnRatio) && parsedData.LnRatio != 0
                    ? parsedData.LnRatio : 0;

                var danielRaw = CallDanielEstimator(osuText ?? "", parsedData, speedRate, odFlag);

                // JS: if (danielResult === -3) → 回退 Sunny（Daniel 只支持 4K）
                if (danielRaw.Kind == DanielResultKind.UnsupportedKeys)
                    return RunSunnyFallback(osuText ?? "", parsedData, speedRate, odFlag);

                if (danielRaw.Kind == DanielResultKind.ParseFailed)
                    return BuildErrorResult("ParseFailed", "Beatmap parse failed", lnRatio, columnCount);

                if (danielRaw.Kind == DanielResultKind.NotMania)
                    return BuildErrorResult("NotMania", "Beatmap mode is not mania", lnRatio, columnCount);

                double star = danielRaw.Star;
                double lnRatioOut = danielRaw.LnRatio;
                int columnCountOut = danielRaw.ColumnCount;

                // JS: const useDanielDifficulty = parsedResult.columnCount === 4;
                bool useDanielDifficulty = columnCountOut == 4;

                string label;
                double? numericDifficulty = null;

                if (useDanielDifficulty)
                {
                    var danielDifficulty = estimateDanielDan(star);
                    numericDifficulty = danielDifficulty.Numeric;
                    label = danielDifficulty.Label;
                }
                else
                {
                    label = danielEstDiff(star, lnRatioOut, columnCountOut);
                }

                // JS: numericDifficultyHint: useDanielDifficulty && !Number.isFinite(numericDifficulty) ? "N/A" : null
                string? numericHint = useDanielDifficulty
                    && !(numericDifficulty != null && double.IsFinite(numericDifficulty.Value))
                    ? "N/A"
                    : null;

                return new Result(
                    Star: star,
                    LnRatio: lnRatioOut,
                    Columns: columnCountOut,
                    Label: label,
                    Numeric: useDanielDifficulty ? numericDifficulty : null,
                    NumericHint: numericHint,
                    RawNumeric: null)
                {
                    Code = "",
                    Message = "",
                };
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "Daniel 难度计算失败（已忽略）");
                return null;
            }
        }

        /// <summary>Daniel 非 4K 时回退 Sunny（danielEstimator.js:18-27：整块换成 Sunny 的结果）。</summary>
        private static Result? RunSunnyFallback(string osuText, ParsedChart parsedData,
                                                double speedRate = 1.0, string? odFlag = null)
        {
            // ⚠️ 回退时传的 cvtFlag 是 options.cvtFlag（这里 = null），
            //    所以 Sunny 读的是原始谱面，不走 HO。
            var sunny = runSunnyReference(osuText, forceHo: false, parsedData, speedRate, odFlag);

            if (sunny == null)
                return null;

            var r = sunny.Value;

            return new Result(
                Star: r.Star,
                LnRatio: r.LnRatio,
                Columns: r.Columns,
                Label: danielEstDiff(r.Star, r.LnRatio, r.Columns),
                Numeric: null,
                NumericHint: null,
                RawNumeric: null)
            {
                Code = "",
                Message = "",
            };
        }

        /// <summary>Daniel 非 4K 时按区间表出档位（reworkEstimatorUtils.js:98 <c>estDiff</c>）。</summary>
        private static string danielEstDiff(double sr, double lnRatio, int columnCount)
        {
            var table = DanielIntervals.TableFor(columnCount);

            if (table == null)
                return "Unknown difficulty";

            string rcDiff = DanielIntervals.IntervalLookup(sr, table.Value.Rc, "Unknown RC difficulty");

            if (lnRatio < 0.15)
                return rcDiff;

            // ⚠️ 10 键只有 RC 表：JS 里会在这儿炸，但 <c>lnRatio &lt; 0.15</c> 之前就返回了，
            //    真实数据到不了（照抄成 null 检查，避免 C# 空引用）。
            if (table.Value.Ln == null)
                return rcDiff;

            string lnDiff = DanielIntervals.IntervalLookup(sr, table.Value.Ln, "Unknown LN difficulty");
            return $"{rcDiff} || {lnDiff}";
        }
    }

    /// <summary>
    /// Daniel 单独一份的移植（<c>js/rework/danielAlgorithm.js</c> 610 行 +
    /// <c>reworkMathCore.js</c> 里它用到的那几个共享函数）。
    ///
    /// 单独拆一个类只是为了不把 <see cref="AzusaDiff"/> 撑得太大；Azusa 内部
    /// 用的是**同一个实现**（<see cref="DanielDiff.Calculate"/>）。
    /// </summary>
    internal static class DanielDiff
    {
        // ==================== reworkMathCore.js（Daniel 用到的部分）====================

        /// <summary>reworkMathCore.js:22 <c>bisectLeft</c>。</summary>
        internal static int BisectLeft(double[] arr, double target)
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

        /// <summary>reworkMathCore.js:33 <c>bisectRight</c>。</summary>
        internal static int BisectRight(double[] arr, double target)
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

        /// <summary>reworkMathCore.js:44 <c>cumulativeSum</c>。</summary>
        private static double[] cumulativeSum(double[] x, double[] f)
        {
            var F = new double[x.Length];

            for (int i = 1; i < x.Length; i += 1)
                F[i] = F[i - 1] + f[i - 1] * (x[i] - x[i - 1]);

            return F;
        }

        /// <summary>reworkMathCore.js:52 <c>queryCumsum</c>。</summary>
        private static double queryCumsum(double q, double[] x, double[] F, double[] f)
        {
            if (q <= x[0])
                return 0;

            if (q >= x[x.Length - 1])
                return F[F.Length - 1];

            int i = BisectRight(x, q) - 1;
            return F[i] + f[i] * (q - x[i]);
        }

        /// <summary>reworkMathCore.js:59 <c>smoothOnCorners</c>。</summary>
        private static double[] smoothOnCorners(double[] x, double[] f, double window, double scale = 1.0, string mode = "sum")
        {
            var F = cumulativeSum(x, f);
            var g = new double[f.Length];

            for (int i = 0; i < x.Length; i += 1)
            {
                double s = x[i];
                double a = Math.Max(s - window, x[0]);
                double b = Math.Min(s + window, x[x.Length - 1]);
                double val = queryCumsum(b, x, F, f) - queryCumsum(a, x, F, f);

                if (mode == "avg")
                    g[i] = b - a > 0 ? val / (b - a) : 0;
                else
                    g[i] = scale * val;
            }

            return g;
        }

        /// <summary>reworkMathCore.js:76 <c>interpValues</c>。</summary>
        private static double[] interpValues(double[] newX, double[] oldX, double[] oldVals)
        {
            var output = new double[newX.Length];
            int idx = 0;

            for (int i = 0; i < newX.Length; i += 1)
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
        /// reworkMathCore.js:113 <c>stepInterp</c> —— ⚠️ 这是 **daniel 的**版本
        /// （精确相等时取**后**一个采样点，<c>&lt;=</c>）；sunny 自己那份是 <c>&lt;</c>，
        /// 两者故意不一样，别合并（reworkMathCore.js 开头的注释专门写了）。
        /// </summary>
        private static double[] stepInterp(double[] newX, double[] oldX, double[] oldVals)
        {
            var output = new double[newX.Length];
            int idx = 0;

            for (int i = 0; i < newX.Length; i += 1)
            {
                double x = newX[i];

                while (idx + 1 < oldX.Length && oldX[idx + 1] <= x)
                    idx += 1;

                int clamped = Math.Max(0, Math.Min(idx, oldVals.Length - 1));
                output[i] = oldVals[clamped];
            }

            return output;
        }

        /// <summary>reworkMathCore.js:162 <c>rescaleHigh</c>。</summary>
        private static double rescaleHigh(double sr)
            => sr <= 9 ? sr : 9 + (sr - 9) * (1 / 1.2);

        /// <summary>reworkMathCore.js:167 <c>mergeByHead</c>（保持 a 在前，和 concat+稳定排序等价）。</summary>
        private static List<double[]> mergeByHead(List<double[]> a, List<double[]> b)
        {
            var result = new List<double[]>(a.Count + b.Count);
            int i = 0;
            int j = 0;

            while (i < a.Count && j < b.Count)
            {
                if (a[i][1] <= b[j][1])
                {
                    result.Add(a[i]);
                    i += 1;
                }
                else
                {
                    result.Add(b[j]);
                    j += 1;
                }
            }

            while (i < a.Count)
            {
                result.Add(a[i]);
                i += 1;
            }

            while (j < b.Count)
            {
                result.Add(b[j]);
                j += 1;
            }

            return result;
        }

        /// <summary>reworkMathCore.js:191 <c>computeCAndKs</c>。</summary>
        private static (double[] CStep, double[] KsStep) computeCAndKs(
            int K, List<double[]> noteSeq, bool[][] keyUsage, double[] baseCorners)
        {
            var noteHitTimes = noteSeq.Select(n => n[1]).ToArray();
            Array.Sort(noteHitTimes);

            var CStep = new double[baseCorners.Length];
            int lo = 0;
            int hi = 0;

            for (int i = 0; i < baseCorners.Length; i += 1)
            {
                double s = baseCorners[i];
                double low = s - 500;
                double high = s + 500;

                while (lo < noteHitTimes.Length && noteHitTimes[lo] < low)
                    lo += 1;

                while (hi < noteHitTimes.Length && noteHitTimes[hi] < high)
                    hi += 1;

                CStep[i] = hi - lo;
            }

            var KsStep = new double[baseCorners.Length];

            for (int i = 0; i < baseCorners.Length; i += 1)
            {
                int count = 0;

                for (int k = 0; k < K; k += 1)
                {
                    if (keyUsage[k][i])
                        count += 1;
                }

                KsStep[i] = Math.Max(count, 1);
            }

            return (CStep, KsStep);
        }

        /// <summary>reworkMathCore.js:304 <c>jackNerfer</c>。</summary>
        private static double jackNerfer(double delta)
            => 1 - 7e-5 * Math.Pow(0.15 + Math.Abs(delta - 0.08), -4);

        /// <summary>reworkMathCore.js:306 <c>targetPercentiles</c>。</summary>
        private static readonly double[] targetPercentiles =
            { 0.945, 0.935, 0.925, 0.915, 0.845, 0.835, 0.825, 0.815 };

        // ==================== danielAlgorithm.js 主体 ====================

        /// <summary>danielAlgorithm.js:31 <c>preprocessDaniel</c>。</summary>
        private sealed class DanielChart
        {
            public string Status = "OK";
            public double X;
            public int K;
            public double T;
            public List<double[]> NoteSeq = new();
            public List<double[]>[] NoteSeqByColumn = Array.Empty<List<double[]>>();
            public double LnRatio;
            public int ColumnCount;
        }

        private static DanielChart preprocessDaniel(ParsedChart parsedData, double speedRate = 1.0)
        {
            double lnRatio = double.IsFinite(parsedData.LnRatio) && parsedData.LnRatio != 0
                ? parsedData.LnRatio : 0;
            int columnCount = parsedData.ColumnCount != 0 ? parsedData.ColumnCount : 0;

            if (parsedData.Status == "Fail")
                return new DanielChart { Status = "Fail", LnRatio = lnRatio, ColumnCount = columnCount };

            if (parsedData.Status == "NotMania")
                return new DanielChart { Status = "NotMania", LnRatio = lnRatio, ColumnCount = columnCount };

            if (columnCount != 4)
            {
                return new DanielChart
                {
                    Status = "UnsupportedKeys",
                    K = columnCount,
                    LnRatio = lnRatio,
                    ColumnCount = columnCount,
                };
            }

            // Keep Daniel port consistent with the original osu_file_parser.py used by Daniel-main.
            // That parser effectively keeps OD fixed to 9 for this algorithm branch.
            const double od = 9;

            // ★ 用户 2026-10-03：mod 要算进 Daniel（danielAlgorithm.js:85 `timeScale = 1/speedRate`）。
            double timeScale = 1.0 / (speedRate > 0 ? speedRate : 1.0);

            var noteSeq = new List<double[]>(parsedData.Columns.Count);

            for (int i = 0; i < parsedData.Columns.Count; i += 1)
            {
                double k = parsedData.Columns[i];
                double h = Math.Floor(parsedData.NoteStarts[i] * timeScale);
                noteSeq.Add(new[] { k, h });
            }

            // JS: noteSeq.sort((a,b) => a[1] !== b[1] ? a[1]-b[1] : a[0]-b[0])
            noteSeq = noteSeq
                .OrderBy(n => n[1])
                .ThenBy(n => n[0])
                .ToList();

            int K = columnCount;
            var noteSeqByColumn = new List<double[]>[K];

            for (int k = 0; k < K; k += 1)
                noteSeqByColumn[k] = new List<double[]>();

            foreach (var n in noteSeq)
            {
                int col = (int)n[0];

                if (col >= 0 && col < K)
                    noteSeqByColumn[col].Add(n);
            }

            double x = 0.3 * Math.Sqrt((64.5 - Math.Ceiling(od * 3)) / 500);
            x = Math.Min(x, 0.6 * (x - 0.09) + 0.09);

            double T = noteSeq.Count > 0 ? noteSeq[noteSeq.Count - 1][1] + 1 : 0;

            return new DanielChart
            {
                Status = "OK",
                X = x,
                K = K,
                T = T,
                NoteSeq = noteSeq,
                NoteSeqByColumn = noteSeqByColumn,
                LnRatio = lnRatio,
                ColumnCount = columnCount,
            };
        }

        /// <summary>danielAlgorithm.js:124 <c>getCorners</c>。</summary>
        private static (double[] AllCorners, double[] BaseCorners, double[] ACorners) getCorners(
            double T, List<double[]> noteSeq)
        {
            var cornersBase = new SortedSet<double>();

            foreach (var n in noteSeq)
            {
                double h = n[1];
                cornersBase.Add(h);
                cornersBase.Add(h + 501);
                cornersBase.Add(h - 499);
                cornersBase.Add(h + 1);
            }

            cornersBase.Add(0);
            cornersBase.Add(T);

            var baseCorners = cornersBase.Where(s => s >= 0 && s <= T).ToArray();

            var cornersA = new SortedSet<double>();

            foreach (var n in noteSeq)
            {
                double h = n[1];
                cornersA.Add(h);
                cornersA.Add(h + 1000);
                cornersA.Add(h - 1000);
            }

            cornersA.Add(0);
            cornersA.Add(T);

            var aCorners = cornersA.Where(s => s >= 0 && s <= T).ToArray();

            var all = new SortedSet<double>(baseCorners);
            all.UnionWith(aCorners);

            return (all.ToArray(), baseCorners, aCorners);
        }

        /// <summary>danielAlgorithm.js:157 <c>getKeyUsage</c>。</summary>
        private static bool[][] getKeyUsage(int K, double T, List<double[]> noteSeq, double[] baseCorners)
        {
            var keyUsage = new bool[K][];

            for (int k = 0; k < K; k += 1)
                keyUsage[k] = new bool[baseCorners.Length];

            foreach (var note in noteSeq)
            {
                int k = (int)note[0];
                double h = note[1];
                double startTime = Math.Max(h - 150, 0);
                double endTime = Math.Min(h + 150, T - 1);
                int leftIdx = BisectLeft(baseCorners, startTime);
                int rightIdx = BisectLeft(baseCorners, endTime);

                for (int idx = leftIdx; idx < rightIdx; idx += 1)
                    keyUsage[k][idx] = true;
            }

            return keyUsage;
        }

        /// <summary>danielAlgorithm.js:176 <c>getKeyUsage400</c>。</summary>
        private static double[][] getKeyUsage400(int K, List<double[]> noteSeq, double[] baseCorners)
        {
            var keyUsage400 = new double[K][];

            for (int k = 0; k < K; k += 1)
                keyUsage400[k] = new double[baseCorners.Length];

            // Loop-invariant coefficient — hoisted out of the per-note loops.
            double k400Scale = 3.75 / (400.0 * 400.0);

            foreach (var note in noteSeq)
            {
                int k = (int)note[0];
                double h = note[1];

                int left400Idx = BisectLeft(baseCorners, h - 400);
                int centerIdx = BisectLeft(baseCorners, h);
                int right400Idx = BisectLeft(baseCorners, h + 400);

                if (centerIdx >= 0 && centerIdx < baseCorners.Length)
                    keyUsage400[k][centerIdx] += 3.75;

                for (int idx = left400Idx; idx < centerIdx; idx += 1)
                    keyUsage400[k][idx] += 3.75 - k400Scale * Math.Pow(baseCorners[idx] - h, 2);

                for (int idx = centerIdx + 1; idx < right400Idx; idx += 1)
                    keyUsage400[k][idx] += 3.75 - k400Scale * Math.Pow(baseCorners[idx] - h, 2);
            }

            return keyUsage400;
        }

        /// <summary>danielAlgorithm.js:206 <c>computeAnchor</c>。</summary>
        private static double[] computeAnchor(int K, double[][] keyUsage400, double[] baseCorners)
        {
            var anchor = new double[baseCorners.Length];

            for (int idx = 0; idx < baseCorners.Length; idx += 1)
            {
                // JS: new Array(K).fill(0).map((_, k) => keyUsage400[k][idx]) 然后降序排
                var counts = new double[K];

                for (int k = 0; k < K; k += 1)
                    counts[k] = keyUsage400[k][idx];

                Array.Sort(counts);
                Array.Reverse(counts);

                var nonZero = counts.Where(v => v > 0).ToArray();
                double raw = 0;

                if (nonZero.Length > 1)
                {
                    double walk = 0;
                    double maxWalk = 0;

                    for (int i = 0; i < nonZero.Length - 1; i += 1)
                    {
                        double ratio = nonZero[i + 1] / nonZero[i];
                        double weight = 1 - 4 * Math.Pow(0.5 - ratio, 2);
                        walk += nonZero[i] * weight;
                        maxWalk += nonZero[i];
                    }

                    raw = maxWalk > 0 ? walk / maxWalk : 0;
                }

                anchor[idx] = 1 + Math.Min(raw - 0.18, 5 * Math.Pow(raw - 0.22, 3));
            }

            return anchor;
        }

        /// <summary>danielAlgorithm.js:233 <c>computeJbar</c>。</summary>
        private static (double[][] DeltaKs, double[] Jbar) computeJbar(
            int K, double x, List<double[]>[] noteSeqByColumn, double[] baseCorners)
        {
            // Loop-invariant term (depends only on x) — hoisted out of the per-note loop.
            double xPowQuarter = 0.11 * Math.Pow(x, 0.25);

            var Jks = new double[K][];
            var deltaKs = new double[K][];

            for (int k = 0; k < K; k += 1)
            {
                Jks[k] = new double[baseCorners.Length];
                deltaKs[k] = new double[baseCorners.Length];

                for (int i = 0; i < deltaKs[k].Length; i += 1)
                    deltaKs[k][i] = 1e9;
            }

            for (int k = 0; k < K; k += 1)
            {
                var notes = noteSeqByColumn[k];

                for (int i = 0; i < notes.Count - 1; i += 1)
                {
                    double start = notes[i][1];
                    double end = notes[i + 1][1];

                    if (end <= start)
                        continue;

                    int leftIdx = BisectLeft(baseCorners, start);
                    int rightIdx = BisectLeft(baseCorners, end);

                    if (leftIdx >= rightIdx)
                        continue;

                    double delta = 0.001 * (end - start);
                    double val = Math.Pow(delta, -1)
                        * Math.Pow(delta + xPowQuarter, -1)
                        * jackNerfer(delta);

                    for (int idx = leftIdx; idx < rightIdx; idx += 1)
                    {
                        Jks[k][idx] = val;
                        deltaKs[k][idx] = delta;
                    }
                }
            }

            var JbarKs = new double[K][];

            for (int k = 0; k < K; k += 1)
                JbarKs[k] = smoothOnCorners(baseCorners, Jks[k], 500, 0.001, "sum");

            var Jbar = new double[baseCorners.Length];

            for (int i = 0; i < baseCorners.Length; i += 1)
            {
                double num = 0;
                double den = 0;

                for (int k = 0; k < K; k += 1)
                {
                    double v = JbarKs[k][i];
                    double w = 1 / Math.Max(deltaKs[k][i], 1e-9);
                    num += Math.Pow(Math.Max(v, 0), 5) * w;
                    den += w;
                }

                Jbar[i] = Math.Pow(num / Math.Max(den, 1e-9), 0.2);
            }

            return (deltaKs, Jbar);
        }

        /// <summary>danielAlgorithm.js:287 <c>computeXbar</c>。</summary>
        private static double[] computeXbar(
            int K, double x, List<double[]>[] noteSeqByColumn, List<int>[] activeColumns, double[] baseCorners)
        {
            double[][] crossMatrix =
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

            double[] crossCoeff = K >= 0 && K < crossMatrix.Length
                ? crossMatrix[K]
                : Enumerable.Repeat(1.0 / (K + 1), K + 1).ToArray();

            var Xks = new double[K + 1][];
            var fastCross = new double[K + 1][];

            for (int k = 0; k < K + 1; k += 1)
            {
                Xks[k] = new double[baseCorners.Length];
                fastCross[k] = new double[baseCorners.Length];
            }

            for (int k = 0; k < K + 1; k += 1)
            {
                List<double[]> notesInPair;

                if (k == 0)
                    notesInPair = noteSeqByColumn[0];
                else if (k == K)
                    notesInPair = noteSeqByColumn[K - 1];
                else
                    notesInPair = mergeByHead(noteSeqByColumn[k - 1], noteSeqByColumn[k]);

                for (int i = 1; i < notesInPair.Count; i += 1)
                {
                    double start = notesInPair[i - 1][1];
                    double end = notesInPair[i][1];

                    if (end <= start)
                        continue;

                    int leftIdx = BisectLeft(baseCorners, start);
                    int rightIdx = BisectLeft(baseCorners, end);

                    if (rightIdx <= leftIdx)
                        continue;

                    double delta = 0.001 * (end - start);
                    double val = 0.16 * Math.Pow(Math.Max(x, delta), -2);

                    var leftCols = activeColumns[leftIdx];
                    var rightCols = activeColumns[rightIdx];

                    bool leftInactive = !leftCols.Contains(k - 1) && !rightCols.Contains(k - 1);
                    bool rightInactive = !leftCols.Contains(k) && !rightCols.Contains(k);

                    if (leftInactive || rightInactive)
                        val *= 1 - CrossCoeffAt(crossCoeff, k);

                    double fastVal = Math.Max(0,
                        0.4 * Math.Pow(Math.Max(Math.Max(delta, 0.06), 0.75 * x), -2) - 80);

                    for (int idx = leftIdx; idx < rightIdx; idx += 1)
                    {
                        Xks[k][idx] = val;
                        fastCross[k][idx] = fastVal;
                    }
                }
            }

            var XBase = new double[baseCorners.Length];

            for (int i = 0; i < baseCorners.Length; i += 1)
            {
                double sum1 = 0;
                double sum2 = 0;

                for (int k = 0; k < K + 1; k += 1)
                    sum1 += Xks[k][i] * CrossCoeffAt(crossCoeff, k);

                for (int k = 0; k < K; k += 1)
                {
                    double pair = fastCross[k][i] * CrossCoeffAt(crossCoeff, k)
                        * fastCross[k + 1][i] * CrossCoeffAt(crossCoeff, k + 1);

                    if (pair > 0)
                        sum2 += Math.Sqrt(pair);
                }

                XBase[i] = sum1 + sum2;
            }

            return smoothOnCorners(baseCorners, XBase, 500, 0.001, "sum");
        }

        /// <summary>JS 的 <c>crossCoeff[k] ?? 0</c>（越界给 0）。</summary>
        private static double CrossCoeffAt(double[] crossCoeff, int k)
            => k >= 0 && k < crossCoeff.Length ? crossCoeff[k] : 0;

        /// <summary>danielAlgorithm.js:378 <c>computePbar</c>。</summary>
        private static double[] computePbar(double x, List<double[]> noteSeq, double[] anchor, double[] baseCorners)
        {
            double streamBooster(double delta)
            {
                double bpm = Math.Max(0, Math.Min(7.5 / Math.Max(delta, 1e-9), 420));
                double primary = 0.10 / (1 + Math.Exp(-0.06 * (bpm - 175)));
                double secondary = (bpm >= 200 && bpm <= 350)
                    ? 0.30 * (1 - Math.Exp(-0.02 * (bpm - 200)))
                    : 0;
                return 1 + primary + secondary;
            }

            var PStep = new double[baseCorners.Length];

            // Loop-invariant terms (depend only on x) — hoisted out of the per-note loop.
            double xInv = Math.Pow(x, -1);
            double xSixth = x / 6;
            double xHalf = x / 2;
            double twoThirdsX = (2 * x) / 3;
            double baseInc = Math.Pow(0.08 * xInv * (1 - 24 * xInv * Math.Pow(xSixth, 2)), 0.25);
            double spike = 1000 * Math.Pow(0.02 * (4 / x - 24), 0.25);

            for (int i = 0; i < noteSeq.Count - 1; i += 1)
            {
                double hL = noteSeq[i][1];
                double hR = noteSeq[i + 1][1];
                double deltaTime = hR - hL;

                if (deltaTime < 1e-9)
                {
                    int leftIdx0 = BisectLeft(baseCorners, hL);
                    int rightIdx0 = BisectRight(baseCorners, hL);

                    for (int idx = leftIdx0; idx < rightIdx0; idx += 1)
                        PStep[idx] += spike;

                    continue;
                }

                int leftIdx = BisectLeft(baseCorners, hL);
                int rightIdx = BisectLeft(baseCorners, hR);

                if (rightIdx <= leftIdx)
                    continue;

                double delta = 0.001 * deltaTime;
                double bVal = streamBooster(delta);

                double inc;

                if (delta < twoThirdsX)
                {
                    inc = Math.Pow(delta, -1)
                        * Math.Pow(0.08 * xInv * (1 - 24 * xInv * Math.Pow(delta - xHalf, 2)), 0.25)
                        * Math.Max(bVal, 1);
                }
                else
                {
                    inc = Math.Pow(delta, -1) * baseInc * Math.Max(bVal, 1);
                }

                for (int idx = leftIdx; idx < rightIdx; idx += 1)
                {
                    double boosted = inc * anchor[idx];
                    PStep[idx] += Math.Min(boosted, Math.Max(inc, inc * 2 - 10));
                }
            }

            return smoothOnCorners(baseCorners, PStep, 500, 0.001, "sum");
        }

        /// <summary>danielAlgorithm.js:437 <c>computeAbar</c>。</summary>
        private static double[] computeAbar(
            int K, List<int>[] activeColumns, double[][] deltaKs, double[] aCorners, double[] baseCorners)
        {
            var dks = new double[K - 1][];

            for (int k = 0; k < K - 1; k += 1)
                dks[k] = new double[baseCorners.Length];

            for (int i = 0; i < baseCorners.Length; i += 1)
            {
                var cols = activeColumns[i];

                for (int j = 0; j < cols.Count - 1; j += 1)
                {
                    int k0 = cols[j];
                    int k1 = cols[j + 1];
                    dks[k0][i] = Math.Abs(deltaKs[k0][i] - deltaKs[k1][i])
                        + 0.4 * Math.Max(0, Math.Max(deltaKs[k0][i], deltaKs[k1][i]) - 0.11);
                }
            }

            var AStep = new double[aCorners.Length];

            for (int i = 0; i < AStep.Length; i += 1)
                AStep[i] = 1;

            for (int i = 0; i < aCorners.Length; i += 1)
            {
                int idx = BisectLeft(baseCorners, aCorners[i]);
                idx = Math.Max(0, Math.Min(idx, baseCorners.Length - 1));

                var cols = activeColumns[idx];

                for (int j = 0; j < cols.Count - 1; j += 1)
                {
                    int k0 = cols[j];
                    int k1 = cols[j + 1];
                    double dVal = dks[k0][idx];
                    double dk0 = deltaKs[k0][idx];
                    double dk1 = deltaKs[k1][idx];

                    if (dVal < 0.02)
                        AStep[i] *= Math.Min(0.75 + 0.5 * Math.Max(dk0, dk1), 1);
                    else if (dVal < 0.07)
                        AStep[i] *= Math.Min(0.65 + 5 * dVal + 0.5 * Math.Max(dk0, dk1), 1);
                }
            }

            return smoothOnCorners(aCorners, AStep, 250, 1.0, "avg");
        }

        /// <summary>
        /// danielAlgorithm.js:481 <c>calculateDaniel</c>。
        /// <paramref name="code"/> 是 JS 那几个数字返回码：
        /// -1 = 解析失败，-2 = 不是 mania，-3 = 不是 4K，0 = 正常。
        /// 正常时返回 star/lnRatio/columnCount。
        /// </summary>
        internal static (double Star, double LnRatio, int ColumnCount)? Calculate(
            string osuText, double speedRate, ParsedChart parsed, out int code)
        {
            code = 0;

            var chart = preprocessDaniel(parsed, speedRate);

            if (chart.Status == "Fail")
            {
                code = -1;
                return null;
            }

            if (chart.Status == "NotMania")
            {
                code = -2;
                return null;
            }

            if (chart.Status == "UnsupportedKeys")
            {
                code = -3;
                return null;
            }

            if (chart.NoteSeq.Count == 0 || chart.K <= 0 || chart.T <= 0)
            {
                code = -1;
                return null;
            }

            int K = chart.K;
            double T = chart.T;

            var (allCorners, baseCorners, aCorners) = getCorners(T, chart.NoteSeq);

            var keyUsage = getKeyUsage(K, T, chart.NoteSeq, baseCorners);

            var activeColumns = new List<int>[baseCorners.Length];

            for (int i = 0; i < baseCorners.Length; i += 1)
            {
                var active = new List<int>();

                for (int k = 0; k < K; k += 1)
                {
                    if (keyUsage[k][i])
                        active.Add(k);
                }

                activeColumns[i] = active;
            }

            var keyUsage400 = getKeyUsage400(K, chart.NoteSeq, baseCorners);
            var anchor = computeAnchor(K, keyUsage400, baseCorners);

            var (deltaKs, JbarBase) = computeJbar(K, chart.X, chart.NoteSeqByColumn, baseCorners);
            var Jbar = interpValues(allCorners, baseCorners, JbarBase);

            var XbarBase = computeXbar(K, chart.X, chart.NoteSeqByColumn, activeColumns, baseCorners);
            var Xbar = interpValues(allCorners, baseCorners, XbarBase);

            var PbarBase = computePbar(chart.X, chart.NoteSeq, anchor, baseCorners);
            var Pbar = interpValues(allCorners, baseCorners, PbarBase);

            var AbarBase = computeAbar(K, activeColumns, deltaKs, aCorners, baseCorners);
            var Abar = interpValues(allCorners, aCorners, AbarBase);

            var (CStep, KsStep) = computeCAndKs(K, chart.NoteSeq, keyUsage, baseCorners);
            var CArr = stepInterp(allCorners, baseCorners, CStep);
            var KsArr = stepInterp(allCorners, baseCorners, KsStep);

            var DAll = new double[allCorners.Length];

            for (int i = 0; i < allCorners.Length; i += 1)
            {
                double leftPart = 0.4 * Math.Pow(
                    Math.Pow(Abar[i], 3.0 / KsArr[i]) * Math.Min(Jbar[i], 8 + 0.85 * Jbar[i]), 1.5);
                double rightPart = 0.6 * Math.Pow(
                    Math.Pow(Abar[i], 2.0 / 3) * (0.8 * Pbar[i]), 1.5);
                double SAll = Math.Pow(leftPart + rightPart, 2.0 / 3);
                double TAll = (Math.Pow(Abar[i], 3.0 / KsArr[i]) * Xbar[i]) / (Xbar[i] + SAll + 1);
                DAll[i] = 2.7 * Math.Pow(SAll, 0.5) * Math.Pow(TAll, 1.5) + SAll * 0.27;
            }

            var gaps = new double[allCorners.Length];

            if (allCorners.Length > 1)
            {
                gaps[0] = (allCorners[1] - allCorners[0]) / 2;
                gaps[gaps.Length - 1] = (allCorners[allCorners.Length - 1] - allCorners[allCorners.Length - 2]) / 2;

                for (int i = 1; i < allCorners.Length - 1; i += 1)
                    gaps[i] = (allCorners[i + 1] - allCorners[i - 1]) / 2;
            }

            var effectiveWeights = new double[CArr.Length];

            for (int i = 0; i < CArr.Length; i += 1)
                effectiveWeights[i] = CArr[i] * gaps[i];

            // JS: DAll.map((_, i) => i).sort((a, b) => DAll[a] - DAll[b])
            //     —— Array.sort 是**稳定**的，所以等值时按下标升序；用 OrderBy 保证同样行为。
            var sortedIndices = Enumerable.Range(0, DAll.Length)
                .OrderBy(i => DAll[i])
                .ToArray();

            var DSorted = sortedIndices.Select(i => DAll[i]).ToArray();
            var wSorted = sortedIndices.Select(i => effectiveWeights[i]).ToArray();

            var cumWeights = new double[wSorted.Length];
            double running = 0;

            for (int i = 0; i < wSorted.Length; i += 1)
            {
                running += wSorted[i];
                cumWeights[i] = running;
            }

            double totalWeight = cumWeights[cumWeights.Length - 1];

            if (!double.IsFinite(totalWeight) || totalWeight <= 0)
            {
                code = 0;
                return (0, chart.LnRatio, chart.ColumnCount);
            }

            var normCumWeights = cumWeights.Select(w => w / totalWeight).ToArray();

            var percentileIndices = targetPercentiles
                .Select(p => BisectLeft(normCumWeights, p))
                .ToArray();

            var firstGroup = percentileIndices.Take(4)
                .Select(idx => DSorted[Math.Min(idx, DSorted.Length - 1)])
                .ToArray();
            var secondGroup = percentileIndices.Skip(4).Take(4)
                .Select(idx => DSorted[Math.Min(idx, DSorted.Length - 1)])
                .ToArray();

            double percentile93 = firstGroup.Sum() / firstGroup.Length;
            double percentile83 = secondGroup.Sum() / secondGroup.Length;

            double num = 0;
            double den = 0;

            for (int i = 0; i < DSorted.Length; i += 1)
            {
                num += Math.Pow(DSorted[i], 5) * wSorted[i];
                den += wSorted[i];
            }

            double weightedMean = Math.Pow(num / Math.Max(den, 1e-9), 0.2);

            double sr = (0.88 * percentile93) * 0.25 + (0.94 * percentile83) * 0.2 + weightedMean * 0.55;
            sr *= chart.NoteSeq.Count / (chart.NoteSeq.Count + 60.0);
            sr = rescaleHigh(sr) * 0.975;

            code = 0;
            return (sr, chart.LnRatio, chart.ColumnCount);
        }
    }

}
