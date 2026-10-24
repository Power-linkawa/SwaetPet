using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SwaetPet
{
    /// <summary>
    /// **键型分析** —— 逐行移植 ManiaMapAnalyser by Leo_Black 的
    /// <c>js/parser/patternOsuParser.js</c> + <c>js/patterns/*.js</c>。
    ///
    /// 它是什么：卡片上那块「键型」（Wildcard / Density / Coordination / Stream / Chordstream / Jacks
    /// 一排一排的条形，底下一串具体类型百分比，例如 <c>Jumpstream (50.1%)、Handstream (6.1%)</c>）
    /// 就是这套东西算的。入口链（<c>patterns/service.js:4-13</c>）：
    /// <code>
    /// analyzePatternFromText(text, rate)  // rate 在 JS 里是 void rate; 直接丢掉，所以这里没有这个参数
    ///   ├─ parseOsuManiaFromText(text)    // parser/patternOsuParser.js 自带一套解析（不是 osuFileParser.js）
    ///   └─ summary.fromChart(chart)       // → { report, topFiveClusters }
    /// </code>
    ///
    /// ⚠️ 移植规矩：**数值和顺序都要一模一样** —— 常数、括号顺序、<c>&lt;</c> 还是 <c>&lt;=</c>、
    ///    循环边界、数组下标、<c>Map</c>/<c>Set</c> 的**插入顺序**、<c>Array.sort</c> 的**稳定性**
    ///    （所以一律 <c>OrderBy/ThenBy</c>，绝不用 <c>List.Sort</c>）全部照抄。
    ///    注释里的 <c>js文件:行号</c> 方便以后核对。
    ///
    /// JS 数值语义坑（这份移植里实际踩到的，逐条留在代码里）：
    ///   • <c>Math.round</c> → <see cref="JsRound"/>（<c>floor(x+0.5)</c>，**不是** C# 的银行家舍入）。
    ///   • <c>Math.trunc</c> → <c>Math.Truncate</c>，而 <c>Math.trunc(NaN)</c> = NaN（C# 也是 NaN）。
    ///   • <c>parseFloat</c> / <c>parseInt(s,10)</c> 是**前缀解析**（解析不出给 NaN，不抛），
    ///     和 C# 的 <c>double.Parse</c> 完全不同 → 见 <see cref="JsParseFloat"/> / <see cref="JsParseInt"/>。
    ///   • JS 的 <c>arr[i]</c> 越界给 <c>undefined</c>、<c>arr[NaN]</c> 落在"额外属性"上
    ///     → 见 <see cref="JsNumArray"/>。
    ///   • 数字转字符串（<c>${x}</c>、<c>String(arr)</c>）用 <see cref="JsNumToString"/>（整数不带小数点）。
    ///   • JS 的对象/Map 保插入序；<c>Array.prototype.sort</c> 自 ES2019 起**稳定**
    ///     → 全部用 LINQ <c>OrderBy/OrderByDescending</c>（稳定），并在需要时 <c>ThenBy</c> 补原下标。
    ///   • <c>Math.max(0, NaN)</c> = NaN（.NET 的 <c>Math.Max</c> 同样返回 NaN，可以直接用）。
    ///
    /// 验证：<c>测试\PatternCheck.cs</c> 拿 25+ 张谱面和原版 JS 的输出（<c>测试\sunny_ref\_pattern_ref.json</c>
    /// + <c>_pattern_ref_extra.json</c>）逐位对照。
    /// </summary>
    public static class PatternDiff
    {
        // ==================================================================================
        //  对外类型（照抄 JS 的 report / cluster 形状）
        // ==================================================================================

        /// <summary>一个键型簇（对应 JS <c>clustering.js:specificClusters</c> 里 push 的那个对象）。</summary>
        public sealed class Cluster
        {
            /// <summary>核心键型名（Stream / Chordstream / Jacks / Coordination / Density / Wildcard）。</summary>
            public string Pattern = "";

            /// <summary>该簇覆盖的时间长度（毫秒）。</summary>
            public double Amount;

            /// <summary>代表 BPM（<c>clustering.js:34</c> 的 Math.round 结果，整数）。</summary>
            public double Bpm;

            /// <summary>簇内 MsPerBeat 是否不稳定（<c>findPatterns.js:43</c>）。</summary>
            public bool Mixed;

            /// <summary>评分倍率（<c>patternsDef.js:resolveRatingMultiplier</c>）。</summary>
            public double RatingMultiplier;

            /// <summary>具体类型 → 比值（不是百分比）。顺序照 JS 原样。</summary>
            public List<KeyValuePair<string, double>> SpecificTypes = new();

            /// <summary>JS 的 <c>get Importance()</c>：<c>Amount * RatingMultiplier * Number(BPM)</c>。</summary>
            public double Importance => Amount * RatingMultiplier * Bpm;
        }

        /// <summary>一次分析的完整结果（对应 <c>summary.fromChart</c> 的返回值 + 卡片合并视图）。</summary>
        public sealed class Result
        {
            /// <summary><c>categorise.js:categoriseChart</c> 的返回值。</summary>
            public string Category = "";

            /// <summary>RC / LN / HB / Mix（<c>config.js:modeTagFromLnRatio</c> + summary 的 HB 兜底）。</summary>
            public string ModeTag = "";

            /// <summary>长条头占全部音符的比（<c>primitives.js:lnPercent</c>）。</summary>
            public double LnPercent;

            /// <summary>同一行既有 LN 头又有普通键的行占比（<c>summary.js:hbRowRatio</c>）。</summary>
            public double HbRowRatio;

            /// <summary>SV 总量（<c>primitives.js:svTime</c>）。</summary>
            public double SvAmount;

            /// <summary><c>LastNote - FirstNote</c>。</summary>
            public double Duration;

            /// <summary>原样 cluster（对应 report.Clusters）。</summary>
            public List<Cluster> Clusters = new();

            /// <summary>卡片视图：同名合并 + 百分比归一化 + 降序（照抄 display.js mergeDuplicateClusters）。</summary>
            public List<Cluster> MergedClusters = new();
        }

        /// <summary>解析失败 / JS 会抛错的情况 → null（并把原因记进 <see cref="LastError"/>）。</summary>
        public static Result? Calculate(string osuText)
        {
            LastError = "";

            try
            {
                // ── service.js:4-13 analyzePatternFromText(text, rate) ──
                // void rate;  —— 那个 rate 在 JS 里被直接丢掉，所以这里没有这个参数。
                Chart chart = ParseOsuManiaFromText(osuText);
                Result report = FromChart(chart);

                report.MergedClusters = MergeDuplicateClusters(report.Clusters);

                return report;
            }
            catch (PatternJsException e)
            {
                LastError = e.Message;
                return null;
            }
            catch (Exception e)
            {
                // JS 那边其它异常（比如 categoriseChart 里读 undefined 属性）也一律吞掉 → null
                LastError = e.GetType().Name + ": " + e.Message;
                return null;
            }
        }

        /// <summary>上一次失败的原因（调试/日志用）。</summary>
        public static string LastError { get; private set; } = "";

        /// <summary>JS 侧抛 <c>new Error(...)</c> 的等价物 —— 消息逐字照抄。</summary>
        private sealed class PatternJsException : Exception
        {
            public PatternJsException(string message)
                : base(message)
            {
            }
        }

        // ==================================================================================
        //  chart.js —— NoteType / createTimeItem / createBPM / createChart
        // ==================================================================================

        // chart.js:1-7
        private const double NOTE_NOTHING = 0;
        private const double NOTE_NORMAL = 1;
        private const double NOTE_HOLDHEAD = 2;
        private const double NOTE_HOLDBODY = 3;
        private const double NOTE_HOLDTAIL = 4;

        // primitives.js:4-10 的 Direction
        private const string DIR_NONE = "None";
        private const string DIR_LEFT = "Left";
        private const string DIR_RIGHT = "Right";
        private const string DIR_OUTWARDS = "Outwards";
        private const string DIR_INWARDS = "Inwards";

        /// <summary>chart.js:9-11 createTimeItem —— <c>{ Time, Data }</c>，Data 是原始值（数值或数组）。</summary>
        private sealed class TimeItem
        {
            public double Time;
            public double Data;
        }

        /// <summary>chart.js:13-15 createBPM —— <c>{ Meter, MsPerBeat }</c>。</summary>
        private sealed class BpmData
        {
            public double Meter;
            public double MsPerBeat;
        }

        /// <summary>chart.js:13-15 的 <c>{ Time, Data: { Meter, MsPerBeat } }</c>。</summary>
        private sealed class BpmItem
        {
            public double Time;
            public BpmData Data = new();
        }

        /// <summary>chart.js:17-29 createChart 里 <c>Notes</c> 的一项（<c>createTimeItem(time, Data[])</c>）。</summary>
        private sealed class RowItem
        {
            public double Time;

            /// <summary>长度 = keys（可能为 0，对应 <c>Array.from({length: NaN})</c>）。</summary>
            public JsNumArray Data = new(0, null);
        }

        /// <summary>createChart 造出来的谱面对象。</summary>
        private sealed class Chart
        {
            /// <summary><c>chart.Keys</c> —— JS 里这个值**可以是 NaN**（CircleSize 解析不出来时），照抄。</summary>
            public double Keys;

            public List<RowItem> Notes = new();
            public List<BpmItem> Bpm = new();
            public List<TimeItem> Sv = new();

            public double FirstNote => Notes[0].Time;
            public double LastNote => Notes[^1].Time;
        }

        // ==================================================================================
        //  JS 数值/字符串工具（移植里到处要用，先摆出来）
        // ==================================================================================

        /// <summary>JS 的 <c>Number.isFinite</c>（注意：不是 <c>!double.IsNaN</c>，∞ 不算有限）。</summary>
        private static bool JsIsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>
        /// JS 的 <c>Math.round</c> —— **不是** C# 的 <c>Math.Round</c>（那个是银行家舍入）。
        /// 规范：整数直接返回，否则 <c>floor(x + 0.5)</c>。
        /// </summary>
        private static double JsRound(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x))
                return x;

            if (x == Math.Floor(x))
                return x;

            return Math.Floor(x + 0.5);
        }

        private static bool JsIsWhitespace(char c)
        {
            // JS 的 StrWhiteSpace：Tab/VT/FF/SP/NBSP/ZWNBSP + Unicode Zs + 行终止符
            return c == '\t' || c == '\v' || c == '\f' || c == ' ' || c == '\u00A0' || c == '\uFEFF'
                   || c == '\n' || c == '\r' || c == '\u2028' || c == '\u2029' || char.IsWhiteSpace(c);
        }

        /// <summary>
        /// JS 的 <c>Number.parseFloat</c>：跳过前导空白，吃**最长合法数字前缀**，吃不下就给 NaN（不抛）。
        /// </summary>
        private static double JsParseFloat(string? s)
        {
            if (s == null)
                return double.NaN;

            int i = 0;
            while (i < s.Length && JsIsWhitespace(s[i]))
                i += 1;

            int start = i;

            if (i < s.Length && (s[i] == '+' || s[i] == '-'))
                i += 1;

            // Infinity（parseFloat("Infinityx") 也是 Infinity）
            if (i + 8 <= s.Length && string.CompareOrdinal(s, i, "Infinity", 0, 8) == 0)
                return s[start] == '-' ? double.NegativeInfinity : double.PositiveInfinity;

            int digitsStart = i;
            while (i < s.Length && char.IsAsciiDigit(s[i]))
                i += 1;

            if (i < s.Length && s[i] == '.')
            {
                i += 1;
                while (i < s.Length && char.IsAsciiDigit(s[i]))
                    i += 1;
            }

            // 一个数字都没吃到（".", "+.", "e5" …）
            if (i == digitsStart || (i == digitsStart + 1 && s[digitsStart] == '.'))
                return double.NaN;

            // 指数部分只有在后面真的跟着数字时才吃
            if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
            {
                int j = i + 1;
                if (j < s.Length && (s[j] == '+' || s[j] == '-'))
                    j += 1;

                int k = j;
                while (k < s.Length && char.IsAsciiDigit(s[k]))
                    k += 1;

                if (k > j)
                    i = k;
            }

            string num = s.Substring(start, i - start);

            try
            {
                return double.Parse(num, NumberStyles.Float, CultureInfo.InvariantCulture);
            }
            catch
            {
                return double.NaN;
            }
        }

        /// <summary>JS 的 <c>Number.parseInt(s, 10)</c>：前缀解析十进制整数，吃不下给 NaN。</summary>
        private static double JsParseInt(string? s, int radix)
        {
            // JS 侧两处调用都写死 10，所以这里只实现十进制（其它进制留个断言位）
            if (s == null || radix != 10)
                return double.NaN;

            int i = 0;
            while (i < s.Length && JsIsWhitespace(s[i]))
                i += 1;

            int start = i;

            if (i < s.Length && (s[i] == '+' || s[i] == '-'))
                i += 1;

            int digitsStart = i;
            while (i < s.Length && char.IsAsciiDigit(s[i]))
                i += 1;

            if (i == digitsStart)
                return double.NaN;

            try
            {
                // JS 的整数也是双精度，所以直接当 double 解析（超长串两边都是"最近的双精度"）
                return double.Parse(s.Substring(start, i - start), NumberStyles.Integer, CultureInfo.InvariantCulture);
            }
            catch
            {
                return double.NaN;
            }
        }

        /// <summary>JS 的 <c>ToInt32</c>（位运算前那一步）：NaN/±∞ → 0，否则截断再取模 2^32。</summary>
        private static int JsToInt32(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v))
                return 0;

            double t = Math.Truncate(v);
            double m = t % 4294967296.0;
            if (m < 0)
                m += 4294967296.0;

            if (m >= 2147483648.0)
                m -= 4294967296.0;

            return (int)m;
        }

        /// <summary>JS 的 <c>String(number)</c> / 模板串 <c>${number}</c>。</summary>
        private static string JsNumToString(double v)
        {
            if (double.IsNaN(v))
                return "NaN";

            if (double.IsPositiveInfinity(v))
                return "Infinity";

            if (double.IsNegativeInfinity(v))
                return "-Infinity";

            if (v == 0)
                return "0";

            // 整数且 |v| < 1e21 → 纯十进制（和 JS 一样不带指数、不带小数点）
            if (v == Math.Floor(v) && Math.Abs(v) < 1e21)
                return v.ToString("F0", CultureInfo.InvariantCulture);

            string s = v.ToString("R", CultureInfo.InvariantCulture);
            int e = s.IndexOfAny(new[] { 'E', 'e' });

            if (e < 0)
                return s;

            double mantissa = double.Parse(s.Substring(0, e), CultureInfo.InvariantCulture);
            int exp = int.Parse(s.Substring(e + 1), CultureInfo.InvariantCulture);

            return mantissa.ToString("R", CultureInfo.InvariantCulture)
                   + "e" + (exp >= 0 ? "+" : "-") + Math.Abs(exp).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>JS 的 <c>String([a, b, c])</c>（Array.prototype.toString = join(",")）。</summary>
        private static string JsArrayToString(List<double> items)
            => string.Join(",", items.Select(JsNumToString));

        /// <summary>JS 的 SameValueZero（Map/Set/.includes 的键比较）：NaN 等于 NaN。</summary>
        private static bool SameValueZero(double a, double b)
            => a == b || (double.IsNaN(a) && double.IsNaN(b));

        /// <summary>
        /// JS 数组的数值下标语义：
        ///   • <c>arr[i]</c>（i 是 0..length-1 的整数）落在元素上；
        ///   • <c>arr[NaN]</c> / <c>arr[-1]</c> / <c>arr[4.5]</c> / 越界 → 落在"额外属性"上，读不到就是 undefined。
        /// 注意 <c>for (const x of arr)</c> 只遍历**元素**，不遍历额外属性 —— <see cref="Length"/> 就是这个意思。
        /// null 同时代表 JS 的 <c>null</c> 和 <c>undefined</c>（这份移植里两者从不被区分）。
        /// </summary>
        private sealed class JsNumArray
        {
            private readonly double?[] elements;
            private readonly Dictionary<string, double?> extras = new();

            public JsNumArray(int length, double? fill)
            {
                elements = new double?[length];

                for (int i = 0; i < length; i += 1)
                    elements[i] = fill;
            }

            public int Length => elements.Length;

            public double? Get(double index)
            {
                if (IsElementIndex(index))
                    return elements[(int)index];

                return extras.TryGetValue(JsNumToString(index), out double? v) ? v : null;
            }

            public void Set(double index, double? value)
            {
                if (IsElementIndex(index))
                    elements[(int)index] = value;
                else
                    extras[JsNumToString(index)] = value;
            }

            /// <summary><c>arr.length = 0</c> 之外，这里还给 lnPercent/hbRowRatio 直接遍历元素用。</summary>
            public IEnumerable<double?> Elements()
            {
                for (int i = 0; i < elements.Length; i += 1)
                    yield return elements[i];
            }

            private bool IsElementIndex(double index)
                => !double.IsNaN(index) && !double.IsInfinity(index)
                   && index >= 0 && index < elements.Length && index == Math.Truncate(index);
        }

        // ==================================================================================
        //  parser/noteColumn.js —— xToColumn
        // ==================================================================================

        /// <summary>
        /// noteColumn.js:6-11 <c>xToColumn(x, keys)</c>。
        /// ⚠️ <c>OsuTextParser.cs</c> 里那份是 private，**不要去改它** —— 这里另写一个等价副本。
        /// keys 在 JS 里可能是 NaN（CircleSize 解析不出来）→ <c>col</c> 也是 NaN，两个比较都 false，照抄。
        /// </summary>
        private static double XToColumn(double x, double keys)
        {
            double col = Math.Truncate(x / 512.0 * keys);

            if (col < 0)
                col = 0;

            if (col > keys - 1)
                col = keys - 1;

            return col;
        }

        // ==================================================================================
        //  parser/patternOsuParser.js
        // ==================================================================================

        // patternOsuParser.js:4-20 parseSections
        private static Dictionary<string, List<string>> ParseSections(string[] lines)
        {
            string? sec = null;
            var outp = new Dictionary<string, List<string>>();

            foreach (string raw in lines)
            {
                string line = raw.Trim();

                if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
                    continue;

                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    sec = line.Substring(1, line.Length - 2);

                    if (!outp.ContainsKey(sec))
                        outp[sec] = new List<string>();
                }
                else if (sec != null)
                {
                    outp[sec].Add(line);
                }
            }

            return outp;
        }

        // patternOsuParser.js:22-30 parseKV
        private static Dictionary<string, string> ParseKv(List<string> sectionLines)
        {
            var outp = new Dictionary<string, string>();

            foreach (string line in sectionLines)
            {
                int idx = line.IndexOf(':');

                if (idx < 0)
                    continue;

                // 后面的同名键覆盖前面的（JS 对象赋值语义）
                outp[line.Substring(0, idx).Trim()] = line.Substring(idx + 1).Trim();
            }

            return outp;
        }

        /// <summary>HitCircle / Hold —— patternOsuParser.js:238/240 的两个形状。</summary>
        private sealed class HitObject
        {
            public string Kind = "";
            public double X;
            public double Time;
            public double EndTime;
        }

        // patternOsuParser.js:32-38 findEarliestUpcomingRelease
        private static double FindEarliestUpcomingRelease(JsNumArray holdingUntil)
        {
            double earliest = double.PositiveInfinity;

            // for...of 只走元素，不走额外属性
            foreach (double? h in holdingUntil.Elements())
            {
                if (h != null && h.Value < earliest)
                    earliest = h.Value;
            }

            return earliest;
        }

        // patternOsuParser.js:40-129 convertHitObjects
        private static List<RowItem> ConvertHitObjects(List<HitObject> objects, double keys)
        {
            var output = new List<RowItem>();

            // Array.from({ length: keys }, () => null)：keys 可能是 NaN → 长度 0
            int keysLen = double.IsNaN(keys) || keys <= 0 ? 0 : (int)keys;
            var holdingUntil = new JsNumArray(keysLen, null);
            var lastRow = new RowItem { Time = double.NegativeInfinity, Data = new JsNumArray(0, null) };

            // patternOsuParser.js:45-72 finishHolds
            void FinishHolds(double time)
            {
                double earliest = FindEarliestUpcomingRelease(holdingUntil);

                while (earliest < time)
                {
                    for (double k = 0; k < keys; k += 1)
                    {
                        double? hk = holdingUntil.Get(k);

                        if (hk != null && hk.Value == earliest)
                        {
                            if (earliest > lastRow.Time)
                            {
                                lastRow = new RowItem { Time = earliest, Data = new JsNumArray(keysLen, NOTE_NOTHING) };
                                output.Add(lastRow);

                                for (double kk = 0; kk < keys; kk += 1)
                                {
                                    if (holdingUntil.Get(kk) != null)
                                        lastRow.Data.Set(kk, NOTE_HOLDBODY);
                                }
                            }

                            double? cur = lastRow.Data.Get(k);

                            if (cur == NOTE_NOTHING || cur == NOTE_HOLDBODY)
                            {
                                lastRow.Data.Set(k, NOTE_HOLDTAIL);
                                holdingUntil.Set(k, null);
                            }
                            else
                            {
                                throw new PatternJsException("impossible (HOLDTAIL overwrite conflict)");
                            }
                        }
                    }

                    earliest = FindEarliestUpcomingRelease(holdingUntil);
                }
            }

            // patternOsuParser.js:74-93 addNote
            void AddNote(double column, double time)
            {
                FinishHolds(time);

                if (time > lastRow.Time)
                {
                    lastRow = new RowItem { Time = time, Data = new JsNumArray(keysLen, NOTE_NOTHING) };
                    output.Add(lastRow);

                    for (double k = 0; k < keys; k += 1)
                    {
                        if (holdingUntil.Get(k) != null)
                            lastRow.Data.Set(k, NOTE_HOLDBODY);
                    }
                }

                double? cur = lastRow.Data.Get(column);

                if (cur == NOTE_NOTHING)
                {
                    lastRow.Data.Set(column, NOTE_NORMAL);
                }
                else if (cur == NOTE_NORMAL || cur == NOTE_HOLDHEAD)
                {
                    // keep stacked note behavior
                }
                else
                {
                    throw new PatternJsException(
                        $"Stacked note at {JsNumToString(time)}, column {JsNumToString(column + 1)}, "
                        + $"coincides with {(cur.HasValue ? JsNumToString(cur.Value) : "undefined")}");
                }
            }

            // patternOsuParser.js:95-113 startHold
            void StartHold(double column, double time, double endTime)
            {
                FinishHolds(time);

                if (time > lastRow.Time)
                {
                    lastRow = new RowItem { Time = time, Data = new JsNumArray(keysLen, NOTE_NOTHING) };
                    output.Add(lastRow);

                    for (double k = 0; k < keys; k += 1)
                    {
                        if (holdingUntil.Get(k) != null)
                            lastRow.Data.Set(k, NOTE_HOLDBODY);
                    }
                }

                double? cur = lastRow.Data.Get(column);

                if (cur == NOTE_NOTHING || cur == NOTE_NORMAL)
                {
                    lastRow.Data.Set(column, NOTE_HOLDHEAD);
                    holdingUntil.Set(column, endTime);
                }
                else
                {
                    throw new PatternJsException(
                        $"Stacked LN at {JsNumToString(time)}, column {JsNumToString(column + 1)}, "
                        + $"head coincides with {(cur.HasValue ? JsNumToString(cur.Value) : "undefined")}");
                }
            }

            // patternOsuParser.js:115-125
            foreach (HitObject obj in objects)
            {
                if (obj.Kind == "HitCircle")
                {
                    AddNote(XToColumn(obj.X, keys), obj.Time);
                }
                else if (obj.Kind == "Hold")
                {
                    if (obj.EndTime > obj.Time)
                        StartHold(XToColumn(obj.X, keys), obj.Time, obj.EndTime);
                    else
                        AddNote(XToColumn(obj.X, keys), obj.Time);
                }
            }

            FinishHolds(double.PositiveInfinity);

            return output;
        }

        // patternOsuParser.js:131-152 findBpmDurations
        private static List<KeyValuePair<double, double>> FindBpmDurations(List<TimingPoint> points, double endTime)
        {
            var uninherited = points.Where(p => p.Kind == "Uninherited").ToList();

            if (uninherited.Count == 0)
                throw new PatternJsException("Beatmap has no BPM points set");

            // JS 的 Map：保插入序，键是 double（SameValueZero）
            var data = new List<KeyValuePair<double, double>>();

            void MapAdd(double key, double delta)
            {
                for (int i = 0; i < data.Count; i += 1)
                {
                    if (SameValueZero(data[i].Key, key))
                    {
                        data[i] = new KeyValuePair<double, double>(key, data[i].Value + delta);
                        return;
                    }
                }

                data.Add(new KeyValuePair<double, double>(key, delta));
            }

            double current = uninherited[0].MsPerBeat;
            double time = uninherited[0].Time;

            for (int i = 1; i < uninherited.Count; i += 1)
            {
                TimingPoint b = uninherited[i];

                if (!data.Any(kv => SameValueZero(kv.Key, current)))
                    MapAdd(current, 0);

                MapAdd(current, b.Time - time);
                time = b.Time;
                current = b.MsPerBeat;
            }

            if (!data.Any(kv => SameValueZero(kv.Key, current)))
                MapAdd(current, 0);

            MapAdd(current, Math.Max(endTime - time, 0));

            return data;
        }

        /// <summary>TimingPoint —— patternOsuParser.js:212/214 的两种形状。</summary>
        private sealed class TimingPoint
        {
            public string Kind = "";       // "Uninherited" / "Inherited"
            public double Time;
            public double MsPerBeat;       // Uninherited
            public double Meter;           // Uninherited
            public double Multiplier;      // Inherited
        }

        // patternOsuParser.js:154-174 convertTimingPoints
        private static (List<BpmItem> Bpm, List<TimeItem> Sv) ConvertTimingPoints(List<TimingPoint> points, double endTime)
        {
            List<KeyValuePair<double, double>> durations = FindBpmDurations(points, endTime);

            // [...durations.entries()].sort((a, b) => b[1] - a[1])[0][0]
            // ⚠️ Array.sort 稳定 → 用 OrderByDescending（LINQ 稳定）保留插入序
            double mostCommonMspb = durations.OrderByDescending(kv => kv.Value).First().Key;

            var sv = new List<TimeItem>();
            var bpm = new List<BpmItem>();
            double currentBpmMult = 1;

            foreach (TimingPoint p in points)
            {
                if (p.Kind == "Uninherited")
                {
                    double mspb = p.MsPerBeat;

                    bpm.Add(new BpmItem { Time = p.Time, Data = new BpmData { Meter = p.Meter, MsPerBeat = mspb } });

                    currentBpmMult = mspb != 0 ? mostCommonMspb / mspb : 1;
                    sv.Add(new TimeItem { Time = p.Time, Data = currentBpmMult });
                }
                else
                {
                    sv.Add(new TimeItem { Time = p.Time, Data = currentBpmMult * p.Multiplier });
                }
            }

            return (bpm, sv);
        }

        // patternOsuParser.js:176-198 cleanedSv
        private static List<TimeItem> CleanedSv(List<TimeItem> sv)
        {
            if (sv.Count == 0)
                return new List<TimeItem>();

            // 先反向遍历去重（保留"最后一个"同 Time 项），再去掉和上一个保留值差 <= 0.005 的
            var seen = new List<double>();
            var dedupRev = new List<TimeItem>();

            for (int i = sv.Count - 1; i >= 0; i -= 1)
            {
                TimeItem item = sv[i];

                if (seen.Any(t => SameValueZero(t, item.Time)))
                    continue;

                seen.Add(item.Time);
                dedupRev.Add(item);
            }

            dedupRev.Reverse();

            var outp = new List<TimeItem>();
            double previousValue = 1;

            foreach (TimeItem s in dedupRev)
            {
                if (Math.Abs(s.Data - previousValue) > 0.005)
                {
                    outp.Add(s);
                    previousValue = s.Data;
                }
            }

            return outp;
        }

        // patternOsuParser.js:200-218 parseTimingPoints
        private static List<TimingPoint> ParseTimingPoints(List<string> lines)
        {
            var outp = new List<TimingPoint>();

            foreach (string line in lines)
            {
                string[] parts = line.Split(',').Select(p => p.Trim()).ToArray();

                if (parts.Length < 2)
                    continue;

                double t = JsParseFloat(parts[0]);
                double beatLen = JsParseFloat(parts[1]);
                double meter = parts.Length > 2 && parts[2].Length > 0 ? JsParseInt(parts[2], 10) : 4;
                double uninherited = parts.Length > 6 && parts[6].Length > 0 ? JsParseInt(parts[6], 10) : 1;

                if (uninherited == 1)
                {
                    outp.Add(new TimingPoint
                    {
                        Kind = "Uninherited",
                        Time = t,
                        MsPerBeat = Math.Max(0, beatLen),
                        Meter = meter,
                    });
                }
                else if (beatLen != 0)
                {
                    outp.Add(new TimingPoint
                    {
                        Kind = "Inherited",
                        Time = t,
                        Multiplier = -100.0 / beatLen,
                    });
                }
            }

            return outp;
        }

        // patternOsuParser.js:220-244 parseHitObjects
        private static List<HitObject> ParseHitObjects(List<string> lines)
        {
            var outp = new List<HitObject>();

            foreach (string line in lines)
            {
                string[] parts = line.Split(',').Select(p => p.Trim()).ToArray();

                if (parts.Length < 5)
                    continue;

                double x = JsParseFloat(parts[0]);
                double time = Math.Truncate(JsParseFloat(parts[2]));
                double typ = JsParseInt(parts[3], 10);

                bool isHold = (JsToInt32(typ) & 128) != 0;

                if (isHold)
                {
                    double endTime = time;

                    if (parts.Length >= 6 && parts[5].Length > 0)
                    {
                        string endPart = parts[5].Split(':')[0];
                        double parsed = JsParseFloat(endPart);

                        if (!double.IsNaN(parsed))
                            endTime = Math.Truncate(parsed);
                    }

                    outp.Add(new HitObject { Kind = "Hold", X = x, Time = time, EndTime = endTime });
                }
                else
                {
                    outp.Add(new HitObject { Kind = "HitCircle", X = x, Time = time });
                }
            }

            return outp;
        }

        // patternOsuParser.js:246-279 parseOsuManiaFromText
        private static Chart ParseOsuManiaFromText(string osuText)
        {
            // JS 的 split(/\r?\n/)：注意末尾不会多出一个空串的语义差异对我们无影响（parseSections 会跳过空行）
            string[] lines = SplitLinesCrLf(osuText);
            Dictionary<string, List<string>> sections = ParseSections(lines);

            Dictionary<string, string> diff = ParseKv(
                sections.TryGetValue("Difficulty", out List<string>? d) ? d : new List<string>());

            double keys = 4;

            // try { keys = Math.trunc(Number.parseFloat(diff.CircleSize || "4")) } catch { keys = 4 }
            // parseFloat 不抛，所以 catch 那支实际进不去；照抄。
            string cs = diff.TryGetValue("CircleSize", out string? csv) && csv.Length > 0 ? csv : "4";
            keys = Math.Truncate(JsParseFloat(cs));

            List<TimingPoint> timingPoints = ParseTimingPoints(
                sections.TryGetValue("TimingPoints", out List<string>? tp) ? tp : new List<string>());
            List<HitObject> hitObjects = ParseHitObjects(
                sections.TryGetValue("HitObjects", out List<string>? ho) ? ho : new List<string>());

            List<RowItem> snaps = ConvertHitObjects(hitObjects, keys);

            if (snaps.Count == 0)
                throw new PatternJsException("Beatmap has no hitobjects after conversion");

            double endTime = snaps[^1].Time;
            var bpm = new List<BpmItem>();
            var sv = new List<TimeItem>();

            if (timingPoints.Count > 0)
            {
                (bpm, sv) = ConvertTimingPoints(timingPoints, endTime);
                sv = CleanedSv(sv);
            }
            else
            {
                bpm = new List<BpmItem>
                {
                    new BpmItem { Time = 0, Data = new BpmData { Meter = 4, MsPerBeat = 500.0 } },
                };
                sv = new List<TimeItem> { new TimeItem { Time = 0, Data = 1.0 } };
            }

            return new Chart { Keys = keys, Notes = snaps, Bpm = bpm, Sv = sv };
        }

        /// <summary>JS 的 <c>osuText.split(/\r?\n/)</c>（CRLF 或 LF 都切开）。</summary>
        private static string[] SplitLinesCrLf(string text)
        {
            var outp = new List<string>();
            int start = 0;

            for (int i = 0; i < text.Length; i += 1)
            {
                if (text[i] == '\r')
                {
                    outp.Add(text.Substring(start, i - start));

                    if (i + 1 < text.Length && text[i + 1] == '\n')
                        i += 1;

                    start = i + 1;
                }
                else if (text[i] == '\n')
                {
                    outp.Add(text.Substring(start, i - start));
                    start = i + 1;
                }
            }

            outp.Add(text.Substring(start));

            return outp.ToArray();
        }

        // ==================================================================================
        //  patterns/primitives.js
        // ==================================================================================

        // primitives.js:12-22 keysOnLeftHand
        private static double KeysOnLeftHand(double keymode)
        {
            if (keymode == 3) return 2;
            if (keymode == 4) return 2;
            if (keymode == 5) return 3;
            if (keymode == 6) return 3;
            if (keymode == 7) return 4;
            if (keymode == 8) return 4;
            if (keymode == 9) return 5;
            if (keymode == 10) return 5;

            return Math.Max(1, Math.Floor(keymode / 2));
        }

        // primitives.js:24-32 beatLengthAt
        private static double BeatLengthAt(Chart chart, double time)
        {
            if (chart.Bpm.Count == 0)
                return 500;

            double current = chart.Bpm[0].Data.MsPerBeat;

            foreach (BpmItem item in chart.Bpm)
            {
                if (item.Time > time)
                    break;

                current = item.Data.MsPerBeat;
            }

            return current;
        }

        /// <summary>primitives.js:110-126 那个 primitive 对象（以及 patternsDef.js:90-107 的头点行）。</summary>
        private sealed class Prim
        {
            public int Index;
            public double Time;
            public double MsPerBeat;
            public double BeatLength;
            public int Notes;
            public int Jacks;
            public string Direction = DIR_NONE;
            public bool Roll;
            public double Keys;
            public double LeftHandKeys;
            public List<double> LNHeads = new();
            public List<double> LNBodies = new();
            public List<double> LNTails = new();
            public List<double> NormalNotes = new();
            public List<double> RawNotes = new();
        }

        // 数组越界读出来是 undefined → 参与算术就是 NaN，参与比较一律 false。用 NaN 表示刚好等价。
        private static double At(List<double> list, int index)
            => index >= 0 && index < list.Count ? list[index] : double.NaN;

        // primitives.js:34-56 detectDirection
        private static (string Direction, bool IsRoll) DetectDirection(List<double> previousRow, List<double> currentRow)
        {
            double pleftmost = At(previousRow, 0);
            double prightmost = At(previousRow, previousRow.Count - 1);
            double cleftmost = At(currentRow, 0);
            double crightmost = At(currentRow, currentRow.Count - 1);

            double leftmostChange = cleftmost - pleftmost;
            double rightmostChange = crightmost - prightmost;

            string direction = DIR_NONE;

            if (leftmostChange > 0)
                direction = rightmostChange > 0 ? DIR_RIGHT : DIR_INWARDS;
            else if (leftmostChange < 0)
                direction = rightmostChange < 0 ? DIR_LEFT : DIR_OUTWARDS;
            else if (rightmostChange < 0)
                direction = DIR_INWARDS;
            else if (rightmostChange > 0)
                direction = DIR_OUTWARDS;

            bool isRoll = pleftmost > crightmost || prightmost < cleftmost;

            return (direction, isRoll);
        }

        // primitives.js:58-133 calculatePrimitives
        private static List<Prim> CalculatePrimitives(Chart chart)
        {
            double firstNote = chart.Notes[0].Time;
            JsNumArray firstRow = chart.Notes[0].Data;

            var previousRow = new List<double>();

            for (double k = 0; k < chart.Keys; k += 1)
            {
                double? v = firstRow.Get(k);

                if (v == NOTE_NORMAL || v == NOTE_HOLDHEAD)
                    previousRow.Add(k);
            }

            if (previousRow.Count == 0)
                return new List<Prim>();

            double previousTime = firstNote;
            int index = 0;
            double leftHandKeys = KeysOnLeftHand(chart.Keys);
            var outp = new List<Prim>();

            for (int ni = 1; ni < chart.Notes.Count; ni += 1)
            {
                RowItem item = chart.Notes[ni];
                double t = item.Time;
                JsNumArray row = item.Data;
                index += 1;

                var currentRow = new List<double>();
                var normalNotes = new List<double>();
                var lnHeads = new List<double>();
                var lnBodies = new List<double>();
                var lnTails = new List<double>();

                for (double k = 0; k < chart.Keys; k += 1)
                {
                    double? n = row.Get(k);

                    if (n == NOTE_NORMAL || n == NOTE_HOLDHEAD)
                        currentRow.Add(k);

                    if (n == NOTE_NORMAL)
                        normalNotes.Add(k);

                    if (n == NOTE_HOLDHEAD)
                        lnHeads.Add(k);
                    else if (n == NOTE_HOLDBODY)
                        lnBodies.Add(k);
                    else if (n == NOTE_HOLDTAIL)
                        lnTails.Add(k);
                }

                if (currentRow.Count == 0 && lnHeads.Count == 0 && lnBodies.Count == 0 && lnTails.Count == 0)
                    continue;

                string direction = DIR_NONE;
                bool isRoll = false;
                int jacks = 0;

                if (currentRow.Count > 0)
                {
                    (direction, isRoll) = DetectDirection(previousRow, currentRow);

                    var prevSet = new List<double>(previousRow);
                    jacks = currentRow.Count(x => prevSet.Any(p => SameValueZero(p, x)));
                }

                outp.Add(new Prim
                {
                    Index = index,
                    Time = t - firstNote,
                    MsPerBeat = (t - previousTime) * 4.0,
                    BeatLength = BeatLengthAt(chart, t),
                    Notes = currentRow.Count,
                    Jacks = jacks,
                    Direction = direction,
                    Roll = isRoll,
                    Keys = chart.Keys,
                    LeftHandKeys = leftHandKeys,
                    LNHeads = lnHeads,
                    LNBodies = lnBodies,
                    LNTails = lnTails,
                    NormalNotes = normalNotes,
                    RawNotes = currentRow,
                });

                if (currentRow.Count > 0)
                    previousRow = currentRow;

                previousTime = t;
            }

            return outp;
        }

        // primitives.js:135-150 lnPercent
        private static double LnPercent(Chart chart)
        {
            double notes = 0;
            double lnotes = 0;

            foreach (RowItem item in chart.Notes)
            {
                foreach (double? n in item.Data.Elements())
                {
                    if (n == NOTE_NORMAL)
                        notes += 1;
                    else if (n == NOTE_HOLDHEAD)
                    {
                        notes += 1;
                        lnotes += 1;
                    }
                }
            }

            return notes > 0 ? lnotes / notes : 0;
        }

        // primitives.js:152-222 svTime
        private static double SvTime(Chart chart)
        {
            if (chart.Sv.Count == 0)
                return 0;

            double total = 0;
            double time = chart.FirstNote;
            double vel = 1;
            int nonOneIntervals = 0;
            bool inNonOne = false;

            foreach (TimeItem sv in chart.Sv)
            {
                double curVel = sv.Data;
                bool curNonOne = !JsIsFinite(curVel) || Math.Abs(curVel - 1) > SV_SPEED_EPS;

                if (!JsIsFinite(vel) || Math.Abs(vel - 1) > SV_SPEED_EPS)
                    total += sv.Time - time;

                if (curNonOne && !inNonOne)
                {
                    nonOneIntervals += 1;
                    inNonOne = true;
                }
                else if (!curNonOne)
                {
                    inNonOne = false;
                }

                vel = curVel;
                time = sv.Time;
            }

            if (!JsIsFinite(vel) || Math.Abs(vel - 1) > SV_SPEED_EPS)
                total += chart.LastNote - time;

            if (nonOneIntervals <= 1)
                return 0;

            bool extreme = false;
            List<BpmItem> bpms = chart.Bpm ?? new List<BpmItem>();

            if (bpms.Count >= 1)
            {
                double? prevMsPerBeat = null;

                foreach (BpmItem item in bpms)
                {
                    double msPerBeat = item?.Data?.MsPerBeat ?? double.NaN;

                    if (!JsIsFinite(msPerBeat) || msPerBeat <= 0)
                    {
                        extreme = true;
                        break;
                    }

                    double bpm = 60000.0 / msPerBeat;

                    if (bpm <= SV_EXTREME_BPM_MIN || bpm >= SV_EXTREME_BPM_MAX)
                    {
                        extreme = true;
                        break;
                    }

                    if (prevMsPerBeat.HasValue && JsIsFinite(prevMsPerBeat.Value) && prevMsPerBeat.Value > 0)
                    {
                        double ratio = Math.Max(prevMsPerBeat.Value / msPerBeat, msPerBeat / prevMsPerBeat.Value);

                        if (ratio >= SV_EXTREME_BPM_RATIO)
                        {
                            extreme = true;
                            break;
                        }
                    }

                    prevMsPerBeat = msPerBeat;
                }
            }

            if (extreme)
                return Math.Max(total, SV_AMOUNT_THRESHOLD + 1.0);

            return total;
        }

        // ==================================================================================
        //  patterns/config.js —— PATTERNS_CONFIG
        // ==================================================================================

        // config.js:92-124
        private const double RC_CORE_LN_SCALE = 0.3;
        private const double RC_LN_CORE_SCALE = 0.0;
        private const double RELEASE_WITH_DW_MULTIPLIER = 0.8;
        private const double LN_MODE_LOW_THRESHOLD = 0.15;
        private const double LN_MODE_HIGH_THRESHOLD = 0.9;
        private const double HB_ROW_RATIO_THRESHOLD = 0.1;
        private const double BPM_CLUSTER_THRESHOLD = 5.0;
        private const double PATTERN_STABILITY_THRESHOLD = 5.0;
        private const double IMPORTANT_CLUSTER_RATIO = 0.5;
        private const double CATEGORY_JS_HS_SECONDARY_RATIO = 0.4;
        private const double SV_AMOUNT_THRESHOLD = 2000.0;
        private const double SV_SPEED_EPS = 0.05;
        private const double SV_EXTREME_BPM_MIN = 20.0;
        private const double SV_EXTREME_BPM_MAX = 450.0;
        private const double SV_EXTREME_BPM_RATIO = 4.0;
        private const long LONGJACK_VIBRO_RATIO_THRESHOLD = 0;    // 下面几个本模块用不到，只为对齐常数表
        private const long LONGJACK_VIBRO_MIN_BPM = 180;
        private const double CLUSTER_SPECIFIC_NAME_MIN_RATIO = 0.0;
        private const bool ENABLE_MULTI_LABEL_SAME_WINDOW = true;
        private const double JACKY_MIN_BPM = 90.0;
        private const double SHIELD_MAX_BEAT_RATIO = 0.25;
        private const double INVERSE_GAP_TOLERANCE_MS = 5.0;
        private const int INVERSE_MIN_FILLED_LANES = 3;
        private const int RELEASE_SCAN_ROWS = 4;
        private const int RELEASE_MIN_TAIL_ROWS = 4;
        private const int RELEASE_ROLL_POINTS = 2;
        private const int RELEASE_FULL_MATCH_ROWS = 5;
        private const int JACKY_CONTEXT_WINDOW = 6;
        private const double JACKY_FALLBACK_MAX_MSPB = 185.0;

        // config.js:111-113
        private static readonly string[] COORDINATION_SPECIFIC_ORDER = { "Column Lock", "Shield", "Release" };
        private static readonly string[] DENSITY_SPECIFIC_ORDER =
            { "Inverse", "JS Density", "HS Density", "DS Density", "DCS Density", "LCS Density" };
        private static readonly string[] WILDCARD_SPECIFIC_ORDER = { "Speedy WC", "Jacky WC" };

        // config.js:1-19 RC_SUBTYPE_BASE
        private static readonly Dictionary<string, double> RC_SUBTYPE_BASE = new()
        {
            ["Rolls"] = 1.0 / 3.0,
            ["Trills"] = 1.0 / 3.0,
            ["Minitrills"] = 1.0 / 3.0,
            ["Handstream"] = 0.65,
            ["Split Trill"] = 0.65,
            ["Jumptrill"] = 0.65,
            ["Jumpstream"] = 0.65,
            ["Brackets"] = 0.65,
            ["Double Stream"] = 0.65,
            ["Dense Chordstream"] = 0.65,
            ["Light Chordstream"] = 0.65,
            ["Chord Rolls"] = 0.65,
            ["Longjacks"] = 0.9,
            ["Quadstream"] = 0.9,
            ["Gluts"] = 0.9,
            ["Chordjacks"] = 0.9,
            ["Minijacks"] = 0.9,
        };

        // config.js:21-33 LN_SUBTYPE_BASE（RC 那张表 = RC_SUBTYPE_BASE ∪ LN_SUBTYPE_BASE，两张表键不重叠）
        private static readonly Dictionary<string, double> LN_SUBTYPE_BASE = new()
        {
            ["Column Lock"] = 1.5,
            ["Release"] = 0.73,
            ["Shield"] = 0.8,
            ["JS Density"] = 1.0,
            ["HS Density"] = 1.0,
            ["DS Density"] = 1.0,
            ["LCS Density"] = 1.0,
            ["DCS Density"] = 1.0,
            ["Inverse"] = 1.5,
            ["Jacky WC"] = 0.55,
            ["Speedy WC"] = 0.8,
        };

        // config.js:36-43 CORE_RATING_MULTIPLIER
        private static readonly Dictionary<string, double> CORE_RATING_MULTIPLIER = new()
        {
            ["Stream"] = 1.0 / 3.0,
            ["Chordstream"] = 0.65,
            ["Jacks"] = 0.9,
            ["Coordination"] = 0.75,
            ["Density"] = 0.9,
            ["Wildcard"] = 1.0,
        };

        // config.js:44-91 SUBTYPE_RATING_MULTIPLIER_BY_MODE（对象展开 + 后面的显式覆盖，逐条照抄）
        private static readonly Dictionary<string, Dictionary<string, double>> SUBTYPE_RATING_MULTIPLIER_BY_MODE = BuildSubtypeMap();

        private static Dictionary<string, Dictionary<string, double>> BuildSubtypeMap()
        {
            static Dictionary<string, double> Merge(
                Dictionary<string, double> baseMap, params (string Key, double Value)[] overrides)
            {
                var outp = new Dictionary<string, double>(baseMap);

                foreach ((string key, double value) in overrides)
                    outp[key] = value;

                return outp;
            }

            var rc = Merge(RC_SUBTYPE_BASE);

            foreach (KeyValuePair<string, double> kv in LN_SUBTYPE_BASE)
                rc[kv.Key] = kv.Value;

            var ln = Merge(
                RC_SUBTYPE_BASE,
                ("Column Lock", 1.5),
                ("Release", 1.0),
                ("Shield", 0.8),
                ("JS Density", 0.9),
                ("HS Density", 0.9),
                ("DS Density", 0.9),
                ("LCS Density", 0.9),
                ("DCS Density", 0.9),
                ("Inverse", 1.5),
                ("Jacky WC", 0.55),
                ("Speedy WC", 0.8));

            var hb = Merge(
                RC_SUBTYPE_BASE,
                ("Column Lock", 1.5),
                ("Release", 0.3),
                ("Shield", 0.8),
                ("JS Density", 0.9),
                ("HS Density", 0.9),
                ("DS Density", 0.9),
                ("LCS Density", 0.9),
                ("DCS Density", 0.9),
                ("Inverse", 0.0),
                ("Jacky WC", 0.65),
                ("Speedy WC", 0.45));

            var mix = Merge(
                RC_SUBTYPE_BASE,
                ("Column Lock", 1.5),
                ("Release", 0.3),
                ("Shield", 0.8),
                ("JS Density", 0.9),
                ("HS Density", 0.9),
                ("DS Density", 0.9),
                ("LCS Density", 0.9),
                ("DCS Density", 0.9),
                ("Inverse", 0.0),
                ("Jacky WC", 0.45),
                ("Speedy WC", 0.45));

            return new Dictionary<string, Dictionary<string, double>>
            {
                ["RC"] = rc,
                ["LN"] = ln,
                ["HB"] = hb,
                ["Mix"] = mix,
            };
        }

        // config.js:128-139 modeTagFromLnRatio
        private static string ModeTagFromLnRatio(double lnRatio)
        {
            if (!JsIsFinite(lnRatio))
                return "Mix";

            if (lnRatio <= LN_MODE_LOW_THRESHOLD)
                return "RC";

            if (lnRatio >= LN_MODE_HIGH_THRESHOLD)
                return "LN";

            return "Mix";
        }

        // ==================================================================================
        //  patterns/patternsDef.js
        // ==================================================================================

        // patternsDef.js:24-33
        private const string CORE_STREAM_NAME = "Stream";
        private const string CORE_CHORDSTREAM_NAME = "Chordstream";
        private const string CORE_JACKS_NAME = "Jacks";
        private const string CORE_COORDINATION_NAME = "Coordination";
        private const string CORE_DENSITY_NAME = "Density";
        private const string CORE_WILDCARD_NAME = "Wildcard";

        /// <summary>patternsDef.js:33 <c>CORE_PATTERN_LIST = Object.values(CorePattern)</c>。</summary>
        private static readonly string[] CORE_PATTERN_LIST =
        {
            CORE_STREAM_NAME, CORE_CHORDSTREAM_NAME, CORE_JACKS_NAME,
            CORE_COORDINATION_NAME, CORE_DENSITY_NAME, CORE_WILDCARD_NAME,
        };

        private static readonly HashSet<string> LN_CORE_PATTERNS =
            new() { CORE_COORDINATION_NAME, CORE_DENSITY_NAME, CORE_WILDCARD_NAME };

        private static readonly HashSet<string> RC_CORE_PATTERNS =
            new() { CORE_STREAM_NAME, CORE_CHORDSTREAM_NAME, CORE_JACKS_NAME };

        // patternsDef.js:35-37 ratingMultiplier
        private static double RatingMultiplier(string pattern)
            => CORE_RATING_MULTIPLIER.TryGetValue(pattern, out double v) ? v : 1.0;

        // patternsDef.js:39-64 resolveRatingMultiplier
        private static double ResolveRatingMultiplier(string pattern, string? specificType, string modeTag = "Mix")
        {
            double defaultMultiplier = RatingMultiplier(pattern);

            Dictionary<string, double> subtypeMap =
                SUBTYPE_RATING_MULTIPLIER_BY_MODE.TryGetValue(modeTag, out Dictionary<string, double>? m)
                    ? m
                    : SUBTYPE_RATING_MULTIPLIER_BY_MODE["Mix"];

            double value = specificType == null
                ? defaultMultiplier
                : (subtypeMap.TryGetValue(specificType, out double sv) ? sv : defaultMultiplier);

            if (modeTag == "RC" && LN_CORE_PATTERNS.Contains(pattern))
            {
                Dictionary<string, double> mixMap = SUBTYPE_RATING_MULTIPLIER_BY_MODE["Mix"];

                double baseValue = specificType == null
                    ? defaultMultiplier
                    : (mixMap.TryGetValue(specificType, out double mv) ? mv : defaultMultiplier);

                value = baseValue * RC_LN_CORE_SCALE;
            }

            if (modeTag == "LN" && RC_CORE_PATTERNS.Contains(pattern))
                value *= RC_CORE_LN_SCALE;

            return value;
        }

        /// <summary>具体类型的匹配函数表（patternsDef.js 里那些 <c>NAME(xs)</c>）。</summary>
        private delegate double SpecificMatcher(List<Prim> xs);

        private sealed class SpecificList : List<KeyValuePair<string, SpecificMatcher>>
        {
            public SpecificList()
            {
            }

            public SpecificList(IEnumerable<KeyValuePair<string, SpecificMatcher>> src)
                : base(src)
            {
            }

            public void Add(string name, SpecificMatcher matcher) => Add(new KeyValuePair<string, SpecificMatcher>(name, matcher));
        }

        // patternsDef.js:66-78 reorderSpecific
        private static SpecificList ReorderSpecific(SpecificList items, string[] preferredOrder)
        {
            if (items.Count <= 1 || preferredOrder.Length == 0)
                return items;

            var orderRank = new Dictionary<string, int>();

            for (int i = 0; i < preferredOrder.Length; i += 1)
                orderRank[preferredOrder[i]] = i;

            // ⚠️ sort 的比较器已经用原下标兜底了，但排序本身也得是稳定排序 → LINQ
            return new SpecificList(items
                .Select((item, index) => (item, index))
                .OrderBy(t => orderRank.TryGetValue(t.item.Key, out int r) ? r : orderRank.Count)
                .ThenBy(t => t.index)
                .Select(t => t.item));
        }

        // patternsDef.js:80-107 asHeadPointRow
        private static Prim AsHeadPointRow(Prim row, List<double> previousHeadCols)
        {
            List<double> headCols = row.LNHeads;

            int jacks = headCols.Count > 0
                ? headCols.Count(c => previousHeadCols.Any(p => SameValueZero(p, c)))
                : 0;

            string direction = DIR_NONE;
            bool roll = false;

            if (previousHeadCols.Count > 0 && headCols.Count > 0)
                (direction, roll) = DetectDirection(previousHeadCols, headCols);

            return new Prim
            {
                Index = row.Index,
                Time = row.Time,
                MsPerBeat = row.MsPerBeat,
                BeatLength = row.BeatLength,
                Notes = headCols.Count,
                Jacks = jacks,
                Direction = direction,
                Roll = roll,
                Keys = row.Keys,
                LeftHandKeys = row.LeftHandKeys,
                LNHeads = row.LNHeads,
                LNBodies = row.LNBodies,
                LNTails = row.LNTails,
                NormalNotes = new List<double>(),
                RawNotes = headCols,
            };
        }

        // patternsDef.js:109-118 headRows
        private static List<Prim> HeadRows(List<Prim> xs, int n)
        {
            var rows = new List<Prim>();
            var prev = new List<double>();

            foreach (Prim row in xs.Take(n))
            {
                Prim hr = AsHeadPointRow(row, prev);
                rows.Add(hr);

                if (hr.RawNotes.Count > 0)
                    prev = hr.RawNotes;
            }

            return rows;
        }

        // patternsDef.js:120-123 isSameHandAdjacent
        private static bool IsSameHandAdjacent(double colA, double colB, double split)
        {
            if (Math.Abs(colA - colB) != 1)
                return false;

            return (colA < split) == (colB < split);
        }

        // patternsDef.js:127-130 jackBpm
        private static double JackBpm(double deltaMs)
        {
            if (deltaMs <= 0)
                return 230;

            return Math.Min(15000 / deltaMs, 230);
        }

        // patternsDef.js:132-134 isLnHeadContext
        private static bool IsLnHeadContext(List<Prim> xs)
            => xs.Count > 0 && xs[0].LNHeads.Count > 0;

        // patternsDef.js:136-141 hasLnContext
        private static bool HasLnContext(List<Prim> xs, int window)
        {
            foreach (Prim row in xs.Take(window))
            {
                if (row.LNHeads.Count > 0 || row.LNBodies.Count > 0 || row.LNTails.Count > 0)
                    return true;
            }

            return false;
        }

        // patternsDef.js:143-158 inverseReady
        private static bool InverseReady(List<Prim> xs)
        {
            if (xs.Count < 5)
                return false;

            List<Prim> win = xs.Take(5).ToList();

            if (win.Any(r => r.NormalNotes.Count > 0))
                return false;

            int maxBodies = win.Max(r => r.LNBodies.Count);

            if (maxBodies < INVERSE_MIN_FILLED_LANES)
                return false;

            var gaps = new List<double>();

            for (int i = 0; i < win.Count - 1; i += 1)
            {
                if (win[i].LNTails.Count > 0 && win[i + 1].LNHeads.Count > 0)
                    gaps.Add(win[i + 1].Time - win[i].Time);
            }

            if (gaps.Count < 2)
                return false;

            return (gaps.Max() - gaps.Min()) <= INVERSE_GAP_TOLERANCE_MS;
        }

        // patternsDef.js:160-173 CORE_STREAM
        private static double CoreStream(List<Prim> xs)
        {
            if (xs.Count < 5)
                return 0;

            Prim a = xs[0], b = xs[1], c = xs[2], d = xs[3], e = xs[4];

            if (a.Notes == 1 && a.Jacks == 0
                && b.Notes == 1 && b.Jacks == 0
                && c.Notes == 1 && c.Jacks == 0
                && d.Notes == 1 && d.Jacks == 0
                && e.Notes == 1 && e.Jacks == 0)
            {
                if (At(a.RawNotes, 0) != At(e.RawNotes, 0))
                    return 5;
            }

            return 0;
        }

        // patternsDef.js:175-179 CORE_JACKS
        private static double CoreJacks(List<Prim> xs)
        {
            if (xs.Count == 0)
                return 0;

            Prim x0 = xs[0];

            return x0.Jacks > 1 && x0.MsPerBeat < 2000 ? 1 : 0;
        }

        // patternsDef.js:181-188 CORE_CHORDSTREAM
        private static double CoreChordstream(List<Prim> xs)
        {
            if (xs.Count < 4)
                return 0;

            Prim a = xs[0], b = xs[1], c = xs[2], d = xs[3];

            if (a.Notes > 1 && a.Jacks == 0 && b.Jacks == 0 && c.Jacks == 0 && d.Jacks == 0)
            {
                if (b.Notes > 1 || c.Notes > 1 || d.Notes > 1)
                    return 4;
            }

            return 0;
        }

        // patternsDef.js:190-194 CORE_COORDINATION
        private static double CoreCoordination(List<Prim> xs)
        {
            if (xs.Count == 0)
                return 0;

            Prim a = xs[0];

            return a.LNHeads.Count > 0 || a.LNBodies.Count > 0 || a.LNTails.Count > 0 ? 1 : 0;
        }

        // patternsDef.js:196-199 CORE_DENSITY
        private static double CoreDensity(List<Prim> xs)
        {
            if (xs.Count == 0)
                return 0;

            return IsLnHeadContext(xs) ? 1 : 0;
        }

        // patternsDef.js:201-204 CORE_WILDCARD
        private static double CoreWildcard(List<Prim> xs)
        {
            if (xs.Count == 0)
                return 0;

            return IsLnHeadContext(xs) ? 1 : 0;
        }

        // patternsDef.js:206-213 JACKS_CHORDJACKS
        private static double JacksChordjacks(List<Prim> xs)
        {
            if (xs.Count < 2)
                return 0;

            Prim a = xs[0], b = xs[1];

            if (a.Notes > 2 && b.Notes > 1 && b.Jacks >= 1 && ((b.Notes < a.Notes) || (b.Jacks < b.Notes)))
                return 2;

            return 0;
        }

        // patternsDef.js:215-219 JACKS_MINIJACKS
        private static double JacksMinijacks(List<Prim> xs)
        {
            if (xs.Count < 2)
                return 0;

            Prim a = xs[0], b = xs[1];

            return a.Jacks > 0 && b.Jacks == 0 ? 2 : 0;
        }

        // patternsDef.js:221-232 JACKS_LONGJACKS
        private static double JacksLongjacks(List<Prim> xs)
        {
            if (xs.Count < 5)
                return 0;

            Prim a = xs[0], b = xs[1], c = xs[2], d = xs[3], e = xs[4];

            if (a.Jacks > 0 && b.Jacks > 0 && c.Jacks > 0 && d.Jacks > 0 && e.Jacks > 0)
            {
                foreach (double x in a.RawNotes)
                {
                    if (b.RawNotes.Any(v => SameValueZero(v, x))
                        && c.RawNotes.Any(v => SameValueZero(v, x))
                        && d.RawNotes.Any(v => SameValueZero(v, x))
                        && e.RawNotes.Any(v => SameValueZero(v, x)))
                    {
                        return 5;
                    }
                }
            }

            return 0;
        }

        // patternsDef.js:234-238 JACKS_4K_QUADSTREAM —— const [a, , c, d] = xs
        private static double Jacks4KQuadstream(List<Prim> xs)
        {
            if (xs.Count < 4)
                return 0;

            Prim a = xs[0], c = xs[2], d = xs[3];

            return a.Notes == 4 && c.Jacks == 0 && d.Jacks == 0 ? 4 : 0;
        }

        // patternsDef.js:240-250 JACKS_4K_GLUTS
        private static double Jacks4KGluts(List<Prim> xs)
        {
            if (xs.Count < 3)
                return 0;

            Prim a = xs[0], b = xs[1], c = xs[2];

            if (b.Jacks == 1 && c.Jacks == 1)
            {
                foreach (double x in a.RawNotes)
                {
                    if (b.RawNotes.Any(v => SameValueZero(v, x)) && c.RawNotes.Any(v => SameValueZero(v, x)))
                        return 0;
                }

                return 3;
            }

            return 0;
        }

        // patternsDef.js:252-256 CHORDSTREAM_4K_HANDSTREAM
        private static double Chordstream4KHandstream(List<Prim> xs)
        {
            if (xs.Count < 4)
                return 0;

            Prim a = xs[0], b = xs[1], c = xs[2], d = xs[3];

            return a.Notes == 3 && a.Jacks == 0 && b.Jacks == 0 && c.Jacks == 0 && d.Jacks == 0 ? 4 : 0;
        }

        // patternsDef.js:258-265 CHORDSTREAM_4K_JUMPSTREAM
        private static double Chordstream4KJumpstream(List<Prim> xs)
        {
            if (xs.Count < 4)
                return 0;

            Prim a = xs[0], b = xs[1], c = xs[2], d = xs[3];

            if (a.Notes == 2 && a.Jacks == 0 && b.Notes == 1 && b.Jacks == 0 && c.Jacks == 0 && d.Jacks == 0)
            {
                if (c.Notes < 3 && d.Notes < 3)
                    return 4;
            }

            return 0;
        }

        // patternsDef.js:267-274 CHORDSTREAM_4K_DOUBLE_JUMPSTREAM
        // ⚠️ 原文件导出了但**当前三张具体类型表都没引用它**，这里照样保留（逐行移植）。
        private static double Chordstream4KDoubleJumpstream(List<Prim> xs)
        {
            if (xs.Count < 4)
                return 0;

            Prim a = xs[0], b = xs[1], c = xs[2], d = xs[3];

            if (a.Notes == 1 && a.Jacks == 0 && b.Notes == 2 && b.Jacks == 0
                && c.Notes == 2 && c.Jacks == 0 && d.Notes == 1 && d.Jacks == 0)
            {
                return 4;
            }

            return 0;
        }

        // patternsDef.js:276-283 CHORDSTREAM_4K_TRIPLE_JUMPSTREAM（同样未被引用，保留）
        private static double Chordstream4KTripleJumpstream(List<Prim> xs)
        {
            if (xs.Count < 5)
                return 0;

            Prim a = xs[0], b = xs[1], c = xs[2], d = xs[3], e = xs[4];

            if (a.Notes == 1 && a.Jacks == 0 && b.Notes == 2 && b.Jacks == 0 && c.Notes == 2 && c.Jacks == 0
                && d.Notes == 2 && d.Jacks == 0 && e.Notes == 1 && e.Jacks == 0)
            {
                return 4;
            }

            return 0;
        }

        // patternsDef.js:285-289 CHORDSTREAM_4K_JUMPTRILL
        private static double Chordstream4KJumptrill(List<Prim> xs)
        {
            if (xs.Count < 4)
                return 0;

            Prim a = xs[0], b = xs[1], c = xs[2], d = xs[3];

            return a.Notes == 2 && b.Notes == 2 && c.Notes == 2 && d.Notes == 2 && b.Roll && c.Roll && d.Roll ? 4 : 0;
        }

        // patternsDef.js:291-295 CHORDSTREAM_4K_SPLITTRILL
        private static double Chordstream4KSplittrill(List<Prim> xs)
        {
            if (xs.Count < 3)
                return 0;

            Prim a = xs[0], b = xs[1], c = xs[2];

            return a.Notes == 2 && b.Notes == 2 && c.Notes == 2
                   && b.Jacks == 0 && c.Jacks == 0 && !b.Roll && !c.Roll
                ? 3
                : 0;
        }

        // patternsDef.js:297-306 STREAM_4K_ROLL
        private static double Stream4KRoll(List<Prim> xs)
        {
            if (xs.Count < 3)
                return 0;

            Prim a = xs[0], b = xs[1], c = xs[2];

            if (a.Notes == 1 && b.Notes == 1 && c.Notes == 1)
            {
                bool left = a.Direction == DIR_LEFT && b.Direction == DIR_LEFT && c.Direction == DIR_LEFT;
                bool right = a.Direction == DIR_RIGHT && b.Direction == DIR_RIGHT && c.Direction == DIR_RIGHT;

                if (left || right)
                    return 3;
            }

            return 0;
        }

        // patternsDef.js:308-315 STREAM_4K_TRILL（String(a.RawNotes) === String(c.RawNotes)）
        private static double Stream4KTrill(List<Prim> xs)
        {
            if (xs.Count < 4)
                return 0;

            Prim a = xs[0], b = xs[1], c = xs[2], d = xs[3];

            if (b.Jacks == 0 && c.Jacks == 0 && d.Jacks == 0)
            {
                if (JsArrayToString(a.RawNotes) == JsArrayToString(c.RawNotes)
                    && JsArrayToString(b.RawNotes) == JsArrayToString(d.RawNotes))
                {
                    return 4;
                }
            }

            return 0;
        }

        // patternsDef.js:317-324 STREAM_4K_MINITRILL
        private static double Stream4KMinitrill(List<Prim> xs)
        {
            if (xs.Count < 4)
                return 0;

            Prim a = xs[0], b = xs[1], c = xs[2], d = xs[3];

            if (b.Jacks == 0 && c.Jacks == 0)
            {
                if (JsArrayToString(a.RawNotes) == JsArrayToString(c.RawNotes)
                    && JsArrayToString(b.RawNotes) != JsArrayToString(d.RawNotes))
                {
                    return 4;
                }
            }

            return 0;
        }

        // patternsDef.js:326-330 CHORDSTREAM_7K_DOUBLE_STREAMS
        private static double Chordstream7KDoubleStreams(List<Prim> xs)
        {
            if (xs.Count < 2)
                return 0;

            Prim a = xs[0], b = xs[1];

            return a.Notes == 2 && b.Notes == 2 && b.Jacks == 0 && !b.Roll ? 2 : 0;
        }

        // patternsDef.js:332-336 CHORDSTREAM_7K_DENSE_CHORDSTREAM
        private static double Chordstream7KDenseChordstream(List<Prim> xs)
        {
            if (xs.Count < 2)
                return 0;

            Prim a = xs[0], b = xs[1];

            return a.Notes > 1 && b.Notes > 1 && b.Jacks == 0 ? 2 : 0;
        }

        // patternsDef.js:338-342 CHORDSTREAM_7K_LIGHT_CHORDSTREAM
        private static double Chordstream7KLightChordstream(List<Prim> xs)
        {
            if (xs.Count < 2)
                return 0;

            Prim a = xs[0], b = xs[1];

            return a.Notes > 1 && b.Notes == 1 && b.Jacks == 0 ? 2 : 0;
        }

        // patternsDef.js:344-353 CHORDSTREAM_7K_CHORD_ROLL
        private static double Chordstream7KChordRoll(List<Prim> xs)
        {
            if (xs.Count < 3)
                return 0;

            Prim a = xs[0], b = xs[1], c = xs[2];

            if (a.Notes > 1 && b.Notes > 1 && c.Notes > 1 && b.Roll && c.Roll)
            {
                if ((b.Direction == DIR_LEFT && c.Direction == DIR_LEFT)
                    || (b.Direction == DIR_RIGHT && c.Direction == DIR_RIGHT))
                {
                    return 3;
                }
            }

            return 0;
        }

        // patternsDef.js:355-362 CHORDSTREAM_7K_BRACKETS
        private static double Chordstream7KBrackets(List<Prim> xs)
        {
            if (xs.Count < 3)
                return 0;

            Prim a = xs[0], b = xs[1], c = xs[2];

            if (a.Notes > 2 && b.Notes > 2 && c.Notes > 2
                && !b.Roll && !c.Roll && b.Jacks == 0 && c.Jacks == 0)
            {
                if ((a.Notes + b.Notes + c.Notes) > 9)
                    return 3;
            }

            return 0;
        }

        // patternsDef.js:369-395 COORDINATION_COLUMN_LOCK
        private static double CoordinationColumnLock(List<Prim> xs)
        {
            if (xs.Count < 3)
                return 0;

            double split = xs[0].LeftHandKeys;
            double? lnCol = xs[0].LNHeads.Count > 0 ? xs[0].LNHeads[0] : null;

            if (lnCol == null)
                return 0;

            var adjCols = new List<double> { lnCol.Value - 1, lnCol.Value + 1 }
                .Where(c => c >= 0 && c < xs[0].Keys && IsSameHandAdjacent(lnCol.Value, c, split))
                .ToList();

            if (adjCols.Count == 0)
                return 0;

            foreach (double adj in adjCols)
            {
                var hits = new List<double>();

                foreach (Prim row in xs.Take(8))
                {
                    if (row.LNBodies.Any(v => SameValueZero(v, lnCol.Value))
                        && row.NormalNotes.Any(v => SameValueZero(v, adj)))
                    {
                        hits.Add(row.Time);
                    }
                }

                if (hits.Count < 3)
                    continue;

                var bpms = new List<double>();

                for (int i = 0; i < hits.Count - 1; i += 1)
                    bpms.Add(JackBpm(hits[i + 1] - hits[i]));

                if (bpms.Count > 0 && bpms.Max() >= JACKY_MIN_BPM)
                    return 3;
            }

            return 0;
        }

        // patternsDef.js:397-411 COORDINATION_SHIELD
        private static double CoordinationShield(List<Prim> xs)
        {
            if (xs.Count < 2)
                return 0;

            Prim a = xs[0], b = xs[1];
            double dt = b.Time - a.Time;
            double beatLimit = b.BeatLength * SHIELD_MAX_BEAT_RATIO;

            if (dt < 0 || dt > beatLimit)
                return 0;

            foreach (double col in a.NormalNotes)
            {
                if (b.LNHeads.Any(v => SameValueZero(v, col)))
                    return 2;
            }

            foreach (double col in a.LNTails)
            {
                if (b.NormalNotes.Any(v => SameValueZero(v, col)))
                    return 2;
            }

            return 0;
        }

        // patternsDef.js:413-468 COORDINATION_RELEASE
        private static double CoordinationRelease(List<Prim> xs)
        {
            if (xs.Count < RELEASE_MIN_TAIL_ROWS)
                return 0;

            if (CoordinationShield(xs) != 0)
                return 0;

            if (InverseReady(xs))
                return 0;

            if (WildcardJack(xs) != 0)
                return 0;

            List<Prim> pickedRows = xs.Take(RELEASE_SCAN_ROWS).Where(r => r.LNTails.Count == 1).ToList();

            if (pickedRows.Count < RELEASE_MIN_TAIL_ROWS)
                return 0;

            int useRows = Math.Min(RELEASE_FULL_MATCH_ROWS, pickedRows.Count);
            List<double> tails = pickedRows.Take(useRows).Select(r => r.LNTails[0]).ToList();

            var prev = new List<double> { tails[0] };
            var rows = new List<Prim>();

            for (int i = 0; i < useRows; i += 1)
            {
                Prim row = pickedRows[i];
                var cur = new List<double> { tails[i] };
                (string direction, bool roll) = DetectDirection(prev, cur);

                rows.Add(new Prim
                {
                    Index = row.Index,
                    Time = row.Time,
                    MsPerBeat = row.MsPerBeat,
                    BeatLength = row.BeatLength,
                    Notes = 1,
                    Jacks = SameValueZero(cur[0], At(prev, 0)) ? 1 : 0,
                    Direction = direction,
                    Roll = roll,
                    Keys = row.Keys,
                    LeftHandKeys = row.LeftHandKeys,
                    LNHeads = row.LNHeads,
                    LNBodies = row.LNBodies,
                    LNTails = row.LNTails,
                    NormalNotes = new List<double>(),
                    RawNotes = cur,
                });

                prev = cur;
            }

            List<Prim> effectiveRows = rows.Count > 1 ? rows.Skip(1).ToList() : new List<Prim>();

            if (effectiveRows.Count < RELEASE_ROLL_POINTS)
                return 0;

            bool matched;

            // ⚠️ RELEASE_ROLL_POINTS = 2，所以 >= 3 那支是常量折叠出来的**死代码**（JS 里也永远进不去），
            //    这里照抄保留，用 pragma 压掉编译器"无法访问的代码"警告。
#pragma warning disable CS0162
            if (RELEASE_ROLL_POINTS >= 3)
            {
                matched = Stream4KRoll(effectiveRows.Take(RELEASE_ROLL_POINTS).ToList()) != 0;
            }
            else
            {
                double a = At(effectiveRows[0].RawNotes, 0);
                double b = effectiveRows.Count > 1 ? At(effectiveRows[1].RawNotes, 0) : a;
                double dt = effectiveRows.Count > 1 ? (effectiveRows[1].Time - effectiveRows[0].Time) : 0;
                matched = a != b && dt > 0;
            }
#pragma warning restore CS0162

            if (matched)
                return useRows >= RELEASE_FULL_MATCH_ROWS ? 5 : 4;

            return 0;
        }

        // patternsDef.js:470-473 DENSITY_4K_JUMPSTREAM
        private static double Density4KJumpstream(List<Prim> xs)
        {
            if (xs.Count < 4 || !IsLnHeadContext(xs))
                return 0;

            return Chordstream4KJumpstream(HeadRows(xs, 4)) != 0 ? 4 : 0;
        }

        // patternsDef.js:475-478 DENSITY_4K_HANDSTREAM
        private static double Density4KHandstream(List<Prim> xs)
        {
            if (xs.Count < 4 || !IsLnHeadContext(xs))
                return 0;

            return Chordstream4KHandstream(HeadRows(xs, 4)) != 0 ? 4 : 0;
        }

        // patternsDef.js:480-482 DENSITY_4K_INVERSE
        private static double Density4KInverse(List<Prim> xs)
            => InverseReady(xs) ? 5 : 0;

        // patternsDef.js:484-487 DENSITY_7K_DOUBLE_STREAMS
        private static double Density7KDoubleStreams(List<Prim> xs)
        {
            if (xs.Count < 2 || !IsLnHeadContext(xs))
                return 0;

            return Chordstream7KDoubleStreams(HeadRows(xs, 2)) != 0 ? 2 : 0;
        }

        // patternsDef.js:489-492 DENSITY_7K_DENSE_CHORDSTREAM
        private static double Density7KDenseChordstream(List<Prim> xs)
        {
            if (xs.Count < 2 || !IsLnHeadContext(xs))
                return 0;

            return Chordstream7KDenseChordstream(HeadRows(xs, 2)) != 0 ? 2 : 0;
        }

        // patternsDef.js:494-497 DENSITY_7K_LIGHT_CHORDSTREAM
        private static double Density7KLightChordstream(List<Prim> xs)
        {
            if (xs.Count < 2 || !IsLnHeadContext(xs))
                return 0;

            return Chordstream7KLightChordstream(HeadRows(xs, 2)) != 0 ? 2 : 0;
        }

        // patternsDef.js:505-520 WILDCARD_JACK
        private static double WildcardJack(List<Prim> xs)
        {
            if (xs.Count < 2 || !HasLnContext(xs, JACKY_CONTEXT_WINDOW))
                return 0;

            List<Prim> rows = xs.Take(Math.Max(4, JACKY_CONTEXT_WINDOW)).Where(r => r.Notes > 0).ToList();

            if (rows.Count < 2)
                return 0;

            if (JacksChordjacks(rows) != 0 || JacksMinijacks(rows) != 0)
                return 4;

            List<Prim> checkRows = rows.Take(Math.Min(4, rows.Count)).ToList();
            int jackRows = checkRows.Count(r => r.Jacks > 0);

            if (jackRows >= 2 && checkRows.Any(r => r.Notes >= 2))
                return 3;

            double fastestMspb = checkRows.Min(r => r.MsPerBeat);

            if (jackRows >= 2 && fastestMspb <= JACKY_FALLBACK_MAX_MSPB)
                return 3;

            return 0;
        }

        // patternsDef.js:522-543 WILDCARD_SPEED
        private static double WildcardSpeed(List<Prim> xs)
        {
            if (xs.Count < 2 || !HasLnContext(xs, 4))
                return 0;

            List<Prim> rows = HeadRows(xs, Math.Min(4, xs.Count));

            if (xs[0].Keys == 4)
            {
                if (rows.Count >= 3 && Stream4KRoll(rows.Take(3).ToList()) != 0)
                    return 3;

                if (rows.Count >= 2)
                {
                    bool sameDir = (rows[0].Direction == DIR_LEFT || rows[0].Direction == DIR_RIGHT)
                                   && rows[0].Direction == rows[1].Direction;

                    if (sameDir || rows[0].MsPerBeat <= 180)
                        return 3;
                }
            }
            else
            {
                if (rows.Count >= 3 && Chordstream7KChordRoll(rows.Take(3).ToList()) != 0)
                    return 3;

                if (rows.Count >= 2)
                {
                    bool cond = rows[0].Notes >= 2 && rows[1].Notes >= 2
                                && rows[0].Direction == rows[1].Direction
                                && (rows[0].Direction == DIR_LEFT || rows[0].Direction == DIR_RIGHT);

                    if (cond || rows[0].MsPerBeat <= 170)
                        return 3;
                }
            }

            return 0;
        }

        // patternsDef.js:545-554 makeSpecificPatterns
        private sealed class SpecificPatterns
        {
            public SpecificList Stream = new();
            public SpecificList Chordstream = new();
            public SpecificList Jack = new();
            public SpecificList Coordination = new();
            public SpecificList Density = new();
            public SpecificList Wildcard = new();
        }

        // patternsDef.js:556-582 SPECIFIC_4K
        private static SpecificPatterns Specific4K()
        {
            SpecificList coordination = ReorderSpecific(
                new SpecificList
                {
                    { "Column Lock", CoordinationColumnLock },
                    { "Release", CoordinationRelease },
                    { "Shield", CoordinationShield },
                },
                COORDINATION_SPECIFIC_ORDER);

            SpecificList density = ReorderSpecific(
                new SpecificList
                {
                    { "JS Density", Density4KJumpstream },
                    { "HS Density", Density4KHandstream },
                    { "Inverse", Density4KInverse },
                },
                DENSITY_SPECIFIC_ORDER);

            SpecificList wildcard = ReorderSpecific(
                new SpecificList
                {
                    { "Jacky WC", WildcardJack },
                    { "Speedy WC", WildcardSpeed },
                },
                WILDCARD_SPECIFIC_ORDER);

            return MakeSpecificPatterns(
                new SpecificList
                {
                    { "Rolls", Stream4KRoll },
                    { "Trills", Stream4KTrill },
                    { "Minitrills", Stream4KMinitrill },
                },
                new SpecificList
                {
                    { "Handstream", Chordstream4KHandstream },
                    { "Split Trill", Chordstream4KSplittrill },
                    { "Jumptrill", Chordstream4KJumptrill },
                    { "Jumpstream", Chordstream4KJumpstream },
                },
                new SpecificList
                {
                    { "Longjacks", JacksLongjacks },
                    { "Quadstream", Jacks4KQuadstream },
                    { "Gluts", Jacks4KGluts },
                    { "Chordjacks", JacksChordjacks },
                    { "Minijacks", JacksMinijacks },
                },
                coordination,
                density,
                wildcard);
        }

        // patternsDef.js:584-611 SPECIFIC_7K
        private static SpecificPatterns Specific7K()
        {
            SpecificList coordination = ReorderSpecific(
                new SpecificList
                {
                    { "Column Lock", CoordinationColumnLock },
                    { "Release", CoordinationRelease },
                    { "Shield", CoordinationShield },
                },
                COORDINATION_SPECIFIC_ORDER);

            SpecificList density = ReorderSpecific(
                new SpecificList
                {
                    { "DS Density", Density7KDoubleStreams },
                    { "DCS Density", Density7KDenseChordstream },
                    { "LCS Density", Density7KLightChordstream },
                    { "Inverse", Density4KInverse },    // DENSITY_7K_INVERSE = DENSITY_4K_INVERSE
                },
                DENSITY_SPECIFIC_ORDER);

            SpecificList wildcard = ReorderSpecific(
                new SpecificList
                {
                    { "Jacky WC", WildcardJack },
                    { "Speedy WC", WildcardSpeed },
                },
                WILDCARD_SPECIFIC_ORDER);

            return MakeSpecificPatterns(
                new SpecificList(),
                new SpecificList
                {
                    { "Brackets", Chordstream7KBrackets },
                    { "Double Stream", Chordstream7KDoubleStreams },
                    { "Dense Chordstream", Chordstream7KDenseChordstream },
                    { "Light Chordstream", Chordstream7KLightChordstream },
                },
                new SpecificList
                {
                    { "Longjacks", JacksLongjacks },
                    { "Chordjacks", JacksChordjacks },
                    { "Minijacks", JacksMinijacks },
                },
                coordination,
                density,
                wildcard);
        }

        // patternsDef.js:613-639 SPECIFIC_OTHER
        private static SpecificPatterns SpecificOther()
        {
            SpecificList coordination = ReorderSpecific(
                new SpecificList
                {
                    { "Column Lock", CoordinationColumnLock },
                    { "Release", CoordinationRelease },
                    { "Shield", CoordinationShield },
                },
                COORDINATION_SPECIFIC_ORDER);

            SpecificList density = ReorderSpecific(
                new SpecificList
                {
                    { "DS Density", Density7KDoubleStreams },
                    { "DCS Density", Density7KDenseChordstream },
                    { "LCS Density", Density7KLightChordstream },
                    { "Inverse", Density4KInverse },
                },
                DENSITY_SPECIFIC_ORDER);

            SpecificList wildcard = ReorderSpecific(
                new SpecificList
                {
                    { "Jacky WC", WildcardJack },
                    { "Speedy WC", WildcardSpeed },
                },
                WILDCARD_SPECIFIC_ORDER);

            return MakeSpecificPatterns(
                new SpecificList(),
                new SpecificList
                {
                    { "Chord Rolls", Chordstream7KChordRoll },
                    { "Double Stream", Chordstream7KDoubleStreams },
                    { "Dense Chordstream", Chordstream7KDenseChordstream },
                    { "Light Chordstream", Chordstream7KLightChordstream },
                },
                new SpecificList
                {
                    { "Longjacks", JacksLongjacks },
                    { "Chordjacks", JacksChordjacks },
                    { "Minijacks", JacksMinijacks },
                },
                coordination,
                density,
                wildcard);
        }

        private static SpecificPatterns MakeSpecificPatterns(
            SpecificList stream,
            SpecificList chordstream,
            SpecificList jack,
            SpecificList coordination,
            SpecificList density,
            SpecificList wildcard)
            => new()
            {
                Stream = stream,
                Chordstream = chordstream,
                Jack = jack,
                Coordination = coordination,
                Density = density,
                Wildcard = wildcard,
            };

        // ==================================================================================
        //  patterns/findPatterns.js
        // ==================================================================================

        /// <summary>findPatterns.js:55-62 里 push 的那个「找到的键型」。</summary>
        private sealed class FoundPattern
        {
            public string Pattern = "";
            public string? SpecificType;
            public bool Mixed;
            public double Start;
            public double End;
            public double MsPerBeat;
        }

        // findPatterns.js:16-22 pickSpecificFirst
        private static (double N, string Name)? PickSpecificFirst(SpecificList specificList, List<Prim> remaining)
        {
            foreach (KeyValuePair<string, SpecificMatcher> entry in specificList)
            {
                double n = entry.Value(remaining);

                if (n != 0)
                    return (n, entry.Key);
            }

            return null;
        }

        // findPatterns.js:24-31 pickSpecificAll
        private static List<(double N, string Name)> PickSpecificAll(SpecificList specificList, List<Prim> remaining)
        {
            var matched = new List<(double N, string Name)>();

            foreach (KeyValuePair<string, SpecificMatcher> entry in specificList)
            {
                double n = entry.Value(remaining);

                if (n != 0)
                    matched.Add((n, entry.Key));
            }

            return matched;
        }

        // findPatterns.js:33-38 resolvedMspb
        private static double ResolvedMspb(string pattern, string? specificType, double meanMspb)
        {
            if (pattern == CORE_DENSITY_NAME && specificType == "Inverse")
                return 0.0;

            return meanMspb;
        }

        // findPatterns.js:40-63 appendFoundPattern
        private static void AppendFoundPattern(
            List<FoundPattern> results,
            string pattern,
            string? specificType,
            int n2,
            List<Prim> remaining,
            double lastNote)
        {
            List<Prim> d = remaining.Take(n2).ToList();
            double meanMspb = d.Sum(x => x.MsPerBeat) / d.Count;
            bool mixed = !d.All(x => Math.Abs(x.MsPerBeat - meanMspb) < PATTERN_STABILITY_THRESHOLD);

            double start = remaining[0].Time;
            double end;

            if (pattern == CORE_JACKS_NAME)
            {
                double endCandidate = n2 < remaining.Count ? remaining[n2].Time : lastNote;
                end = Math.Max(remaining[0].Time + remaining[0].MsPerBeat * 0.5, endCandidate);
            }
            else
            {
                end = n2 < remaining.Count ? remaining[n2].Time : lastNote;
            }

            results.Add(new FoundPattern
            {
                Pattern = pattern,
                SpecificType = specificType,
                Mixed = mixed,
                Start = start,
                End = end,
                MsPerBeat = ResolvedMspb(pattern, specificType, meanMspb),
            });
        }

        // findPatterns.js:65-89 appendCoreMatches
        private static void AppendCoreMatches(
            List<FoundPattern> results,
            string pattern,
            double coreN,
            SpecificList specificList,
            List<Prim> remaining,
            double lastNote)
        {
            if (coreN == 0)
                return;

            if (ENABLE_MULTI_LABEL_SAME_WINDOW)
            {
                List<(double N, string Name)> matched = PickSpecificAll(specificList, remaining);

                if (matched.Count == 0)
                {
                    AppendFoundPattern(results, pattern, null, (int)coreN, remaining, lastNote);
                    return;
                }

                foreach ((double m, string specificType) in matched)
                    AppendFoundPattern(results, pattern, specificType, (int)Math.Max(coreN, m), remaining, lastNote);

                return;
            }

            // ENABLE_MULTI_LABEL_SAME_WINDOW 常量是 true，这支进不去 —— 照抄保留，
            // 用 pragma 压掉编译器"无法访问的代码"警告。
#pragma warning disable CS0162
            (double N, string Name)? picked = PickSpecificFirst(specificList, remaining);

            if (picked == null)
            {
                AppendFoundPattern(results, pattern, null, (int)coreN, remaining, lastNote);
                return;
            }

            AppendFoundPattern(results, pattern, picked.Value.Name, (int)Math.Max(coreN, picked.Value.N), remaining, lastNote);
#pragma warning restore CS0162
        }

        // findPatterns.js:97 MATCHER_WINDOW
        private const int MATCHER_WINDOW = 8;

        // findPatterns.js:99-116 matches
        private static List<FoundPattern> Matches(SpecificPatterns specificPatterns, double lastNote, List<Prim> primitives)
        {
            var results = new List<FoundPattern>();
            int start = 0;

            while (start < primitives.Count)
            {
                List<Prim> remaining = primitives.Skip(start).Take(MATCHER_WINDOW).ToList();

                AppendCoreMatches(results, CORE_STREAM_NAME, CoreStream(remaining), specificPatterns.Stream, remaining, lastNote);
                AppendCoreMatches(results, CORE_CHORDSTREAM_NAME, CoreChordstream(remaining), specificPatterns.Chordstream, remaining, lastNote);
                AppendCoreMatches(results, CORE_JACKS_NAME, CoreJacks(remaining), specificPatterns.Jack, remaining, lastNote);
                AppendCoreMatches(results, CORE_COORDINATION_NAME, CoreCoordination(remaining), specificPatterns.Coordination, remaining, lastNote);
                AppendCoreMatches(results, CORE_DENSITY_NAME, CoreDensity(remaining), specificPatterns.Density, remaining, lastNote);
                AppendCoreMatches(results, CORE_WILDCARD_NAME, CoreWildcard(remaining), specificPatterns.Wildcard, remaining, lastNote);

                start += 1;
            }

            return results;
        }

        // findPatterns.js:118-127 find
        private static List<FoundPattern> Find(Chart chart)
        {
            List<Prim> primitives = CalculatePrimitives(chart);
            SpecificPatterns keymodePatterns;

            if (chart.Keys == 4)
                keymodePatterns = Specific4K();
            else if (chart.Keys == 7)
                keymodePatterns = Specific7K();
            else
                keymodePatterns = SpecificOther();

            return Matches(keymodePatterns, chart.LastNote - chart.FirstNote, primitives);
        }

        // ==================================================================================
        //  patterns/clustering.js
        // ==================================================================================

        // clustering.js:4-20 patternAmount
        private static double PatternAmount(List<(double Start, double End)> sortedStartsEnds)
        {
            double totalTime = 0;
            (double currentStart, double currentEnd) = sortedStartsEnds[0];

            foreach ((double start, double end) in sortedStartsEnds)
            {
                if (currentEnd < end)
                {
                    totalTime += currentEnd - currentStart;
                    currentStart = start;
                    currentEnd = end;
                }
                else
                {
                    currentEnd = Math.Max(currentEnd, end);
                }
            }

            totalTime += currentEnd - currentStart;

            return totalTime;
        }

        // clustering.js:22-40 createClusterBuilder
        private sealed class ClusterBuilder
        {
            public double SumMs;
            public double OriginalMsPerBeat;
            public int Count;
            public double Bpm;

            public ClusterBuilder(double value)
            {
                SumMs = value;
                OriginalMsPerBeat = value;
                Count = 1;
            }

            public void Add(double v)
            {
                Count += 1;
                SumMs += v;
            }

            public void Calculate()
            {
                double average = SumMs / Count;
                Bpm = average <= 0 ? 0 : JsRound(60000.0 / average);
            }

            public double Value => Bpm;
        }

        // clustering.js:42-79 assignClusters
        private static List<(FoundPattern Pattern, ClusterBuilder Cluster)> AssignClusters(List<FoundPattern> patterns)
        {
            var bpmsNonMixed = new List<ClusterBuilder>();
            var bpmsMixed = new List<KeyValuePair<string, ClusterBuilder>>();

            ClusterBuilder AddToCluster(double msPerBeat)
            {
                foreach (ClusterBuilder c in bpmsNonMixed)
                {
                    if (Math.Abs(c.OriginalMsPerBeat - msPerBeat) < BPM_CLUSTER_THRESHOLD)
                    {
                        c.Add(msPerBeat);
                        return c;
                    }
                }

                var created = new ClusterBuilder(msPerBeat);
                bpmsNonMixed.Add(created);
                return created;
            }

            ClusterBuilder AddToMixedCluster(string pattern, double value)
            {
                for (int i = 0; i < bpmsMixed.Count; i += 1)
                {
                    if (bpmsMixed[i].Key == pattern)
                    {
                        ClusterBuilder existing = bpmsMixed[i].Value;
                        existing.Add(value);
                        return existing;
                    }
                }

                var created = new ClusterBuilder(value);
                bpmsMixed.Add(new KeyValuePair<string, ClusterBuilder>(pattern, created));
                return created;
            }

            var patternsWithClusters = new List<(FoundPattern, ClusterBuilder)>();

            foreach (FoundPattern p in patterns)
            {
                ClusterBuilder c = p.Mixed ? AddToMixedCluster(p.Pattern, p.MsPerBeat) : AddToCluster(p.MsPerBeat);
                patternsWithClusters.Add((p, c));
            }

            foreach (ClusterBuilder c in bpmsNonMixed)
                c.Calculate();

            foreach (KeyValuePair<string, ClusterBuilder> kv in bpmsMixed)
                kv.Value.Calculate();

            return patternsWithClusters;
        }

        // clustering.js:81-144 specificClusters
        private static List<Cluster> SpecificClusters(
            List<(FoundPattern Pattern, ClusterBuilder Cluster)> patternsWithClusters, string modeTag)
        {
            var groups = new List<(string Key, string Pattern, bool Mixed, double Bpm, List<(FoundPattern, ClusterBuilder)> Data)>();

            foreach ((FoundPattern p, ClusterBuilder c) in patternsWithClusters)
            {
                string key = $"{p.Pattern}@@{(p.Mixed ? 1 : 0)}@@{JsNumToString(c.Value)}";
                int idx = groups.FindIndex(g => g.Key == key);

                if (idx < 0)
                {
                    groups.Add((key, p.Pattern, p.Mixed, c.Value, new List<(FoundPattern, ClusterBuilder)>()));
                    idx = groups.Count - 1;
                }

                groups[idx].Data.Add((p, c));
            }

            var outp = new List<Cluster>();

            foreach ((string _, string groupPattern, bool groupMixed, double groupBpm, List<(FoundPattern, ClusterBuilder)> data)
                     in groups)
            {
                List<(double Start, double End)> startsEnds = data
                    .Select(t => (t.Item1.Start, t.Item1.End))
                    .OrderBy(t => t.Start)      // 稳定排序
                    .ToList();

                int dataCount = data.Count;
                var counter = new List<KeyValuePair<string, int>>();

                foreach ((FoundPattern m, ClusterBuilder _) in data)
                {
                    if (m.SpecificType != null)
                    {
                        int idx = counter.FindIndex(kv => kv.Key == m.SpecificType);

                        if (idx < 0)
                            counter.Add(new KeyValuePair<string, int>(m.SpecificType, 1));
                        else
                            counter[idx] = new KeyValuePair<string, int>(counter[idx].Key, counter[idx].Value + 1);
                    }
                }

                // ⚠️ sort((a, b) => b[1] - a[1]) 稳定 —— LINQ OrderByDescending 也是稳定，平局保持 counter 的插入序
                List<KeyValuePair<string, double>> specificTypes = counter
                    .Select(kv => new KeyValuePair<string, double>(kv.Key, kv.Value / (double)dataCount))
                    .OrderByDescending(kv => kv.Value)
                    .ToList();

                string? dominantSpecific = specificTypes.Count > 0 ? specificTypes[0].Key : null;
                double amount = startsEnds.Count > 0 ? PatternAmount(startsEnds) : 0;

                outp.Add(new Cluster
                {
                    Pattern = groupPattern,
                    SpecificTypes = specificTypes,
                    RatingMultiplier = ResolveRatingMultiplier(groupPattern, dominantSpecific, modeTag),
                    Bpm = groupBpm,
                    Mixed = groupMixed,
                    Amount = amount,
                });
            }

            // clustering.js:134-141 —— 有 Density/Wildcard 时，带 Release 的簇乘一个 0.8
            bool hasDw = outp.Any(c => c.Pattern == CORE_DENSITY_NAME || c.Pattern == CORE_WILDCARD_NAME);

            if (hasDw && RELEASE_WITH_DW_MULTIPLIER != 1.0)
            {
                foreach (Cluster c in outp)
                {
                    if (c.SpecificTypes.Any(kv => kv.Key == "Release" && kv.Value > 0))
                        c.RatingMultiplier *= RELEASE_WITH_DW_MULTIPLIER;
                }
            }

            return outp;
        }

        // clustering.js:146-149 calculateClusteredPatterns
        private static List<Cluster> CalculateClusteredPatterns(List<FoundPattern> patterns, string modeTag)
        {
            List<(FoundPattern, ClusterBuilder)> pwc = AssignClusters(patterns);

            return SpecificClusters(pwc, modeTag);
        }

        // ==================================================================================
        //  patterns/categorise.js
        // ==================================================================================

        // categorise.js:3-7 isHybridChart —— 恒 false（JS 里就是 void 掉参数、return false）
        private static bool IsHybridChart(object? primary, object? secondary) => false;

        // categorise.js:9-51 categoriseChart
        private static string CategoriseChart(double keys, List<Cluster> orderedClusters, double svAmount)
        {
            if (orderedClusters.Count == 0)
                return "Uncategorised";

            double firstImportance = orderedClusters[0].Importance;
            var important = new List<Cluster>();

            foreach (Cluster cluster in orderedClusters)
            {
                if (cluster.Importance / firstImportance > IMPORTANT_CLUSTER_RATIO)
                    important.Add(cluster);
                else
                    break;
            }

            if (important.Count == 0)
            {
                // JS：const cluster1 = important[0] → undefined；随后 cluster1.Mixed 抛 TypeError
                throw new PatternJsException("TypeError: Cannot read properties of undefined (reading 'Mixed')");
            }

            Cluster cluster1 = important[0];
            Cluster? cluster2 = important.Count > 1 ? important[1] : null;

            bool hybrid = IsHybridChart(cluster1, cluster2);
            bool tech = cluster1.Mixed;

            string name;

            if (cluster1.SpecificTypes.Count > 0 && cluster1.SpecificTypes[0].Value > 0.05)
            {
                name = cluster1.SpecificTypes[0].Key;
            }
            else if (cluster1.SpecificTypes.Count >= 2
                     && cluster1.SpecificTypes[0].Key == "Jumpstream"
                     && cluster1.SpecificTypes[1].Key == "Handstream")
            {
                double a1 = cluster1.SpecificTypes[0].Value;
                double a2 = cluster1.SpecificTypes[1].Value;
                name = (a2 / a1) > CATEGORY_JS_HS_SECONDARY_RATIO ? "Jumpstream/Handstream" : cluster1.Pattern;
            }
            else
            {
                name = cluster1.Pattern;
            }

            return $"{name}{(hybrid ? " Hybrid" : "")}{(tech ? " Tech" : "")}";
        }

        // ==================================================================================
        //  patterns/summary.js
        // ==================================================================================

        // summary.js:9
        private static readonly HashSet<string> LN_CORE_PATTERN_SET =
            new() { CORE_COORDINATION_NAME, CORE_DENSITY_NAME, CORE_WILDCARD_NAME };

        // summary.js:11-26 hbRowRatio
        private static double HbRowRatio(Chart chart)
        {
            List<RowItem> rows = chart.Notes;

            if (rows.Count == 0)
                return 0;

            int hbRows = 0;

            foreach (RowItem row in rows)
            {
                bool hasHead = row.Data.Elements().Any(n => n == NOTE_HOLDHEAD);
                bool hasNormal = row.Data.Elements().Any(n => n == NOTE_NORMAL);

                if (hasHead && hasNormal)
                    hbRows += 1;
            }

            return hbRows / (double)rows.Count;
        }

        // summary.js:28-33 resolveModeTag
        private static string ResolveModeTag(double lnRatio, double hbRatio)
        {
            string tag = ModeTagFromLnRatio(lnRatio);

            if (tag != "Mix")
                return tag;

            if (hbRatio >= HB_ROW_RATIO_THRESHOLD)
                return "HB";

            return "Mix";
        }

        // summary.js:35-88 fromChart
        private static Result FromChart(Chart chart)
        {
            double lnRatio = LnPercent(chart);
            double hbRatio = HbRowRatio(chart);
            string modeTag = ResolveModeTag(lnRatio, hbRatio);

            List<FoundPattern> patterns = Find(chart);

            if (modeTag == "RC")
                patterns = patterns.Where(p => !LN_CORE_PATTERN_SET.Contains(p.Pattern)).ToList();

            List<Cluster> clusters = CalculateClusteredPatterns(patterns, modeTag)
                .Where(c => c.Bpm > 25 || c.Bpm == 0)
                .OrderByDescending(c => c.Amount)
                .ToList();

            bool CanBePruned(Cluster cluster)
            {
                foreach (Cluster other in clusters)
                {
                    if (other.Pattern == cluster.Pattern
                        && other.Amount * 0.5 > cluster.Amount
                        && other.Bpm > cluster.Bpm)
                    {
                        return true;
                    }
                }

                return false;
            }

            List<Cluster> filtered = clusters.Where(c => !CanBePruned(c)).ToList();

            var prunedClusters = new List<Cluster>();

            foreach (string pattern in CORE_PATTERN_LIST)
                prunedClusters.AddRange(filtered.Where(c => c.Pattern == pattern).Take(3));

            prunedClusters = prunedClusters.OrderByDescending(c => c.Importance).ToList();

            double svAmount = SvTime(chart);
            string category = CategoriseChart(chart.Keys, prunedClusters, svAmount);

            return new Result
            {
                Clusters = prunedClusters,
                Category = category,
                LnPercent = lnRatio,
                HbRowRatio = hbRatio,
                ModeTag = modeTag,
                SvAmount = svAmount,
                Duration = chart.LastNote - chart.FirstNote,
            };
        }

        // ==================================================================================
        //  js/app/display.js:309-347 mergeDuplicateClusters —— 卡片上那串百分比
        // ==================================================================================

        /// <summary>JS 的 <c>Number(x) || 0</c>：0 / NaN / -0 → 0，其余（含 ±∞）原样。</summary>
        private static double JsNumberOrZero(double v) => v == 0 || double.IsNaN(v) ? 0 : v;

        private static List<Cluster> MergeDuplicateClusters(List<Cluster> clusters)
        {
            var mergedMap = new List<(string Key, string Pattern, double Amount, double Bpm, List<KeyValuePair<string, double>> SpecificTypes)>();

            foreach (Cluster cluster in clusters)
            {
                string key = cluster.Pattern;
                int idx = mergedMap.FindIndex(m => m.Key == key);

                if (idx < 0)
                {
                    // { Pattern, Amount: 0, BPM: cluster.BPM, SpecificTypes: new Map() }
                    mergedMap.Add((key, cluster.Pattern, 0, cluster.Bpm, new List<KeyValuePair<string, double>>()));
                    idx = mergedMap.Count - 1;
                }

                (string Key, string Pattern, double Amount, double Bpm, List<KeyValuePair<string, double>> SpecificTypes) merged
                    = mergedMap[idx];

                // merged.Amount += Number(cluster.Amount) || 0
                double amount = merged.Amount + JsNumberOrZero(cluster.Amount);

                // merged.BPM = Math.max(Number(merged.BPM) || 0, Number(cluster.BPM) || 0)
                double bpm = Math.Max(JsNumberOrZero(merged.Bpm), JsNumberOrZero(cluster.Bpm));

                List<KeyValuePair<string, double>> specifics = merged.SpecificTypes;

                foreach (KeyValuePair<string, double> kv in cluster.SpecificTypes)
                {
                    double weighted = JsNumberOrZero(kv.Value) * JsNumberOrZero(cluster.Amount);

                    int si = specifics.FindIndex(x => x.Key == kv.Key);

                    if (si < 0)
                        specifics.Add(new KeyValuePair<string, double>(kv.Key, weighted));
                    else
                        specifics[si] = new KeyValuePair<string, double>(specifics[si].Key, specifics[si].Value + weighted);
                }

                mergedMap[idx] = (key, merged.Pattern, amount, bpm, specifics);
            }

            var outp = new List<Cluster>();

            foreach ((string _, string pattern, double amount, double bpm, List<KeyValuePair<string, double>> specifics) in mergedMap)
            {
                double total = amount > 0 ? amount : 1;

                List<KeyValuePair<string, double>> normalized = specifics
                    .Select(kv => new KeyValuePair<string, double>(kv.Key, kv.Value / total))
                    .OrderByDescending(kv => kv.Value)      // 稳定排序，平局保持插入序
                    .ToList();

                outp.Add(new Cluster
                {
                    Pattern = pattern,
                    Amount = amount,
                    Bpm = bpm,
                    SpecificTypes = normalized,
                });
            }

            return outp;
        }
    }
}
