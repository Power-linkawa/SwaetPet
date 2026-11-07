using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// **按「键型段落」切开一张谱，再逐段跑 rework。**
    ///
    /// 为什么需要它：Sunny / Azusa 这些 rework 估计器都是**整张图**一个数，
    /// 一张「前面散点、中间长条、后面双押」的图会被平均成一个没有意义的中间值。
    /// 用户 2026-11-07 的要求就是：
    ///   1. 像 tosu 的 patterns 那样看**键型**（不是只看 NPS）；
    ///   2. 按键型变化把谱面分段；
    ///   3. 每一段单独跑 rework，再结合该段星级判断难度；
    ///   4. 这些信息只存在报告里，**他不问就不主动背**；
    ///   5. 她平时说话要能把「这一段的感觉」和主人的日常/打图状态揉在一起。
    ///
    /// 分段方法（可解释、不训练模型）：
    ///   • 每秒统计密度 / 长条覆盖 / 和弦 / 同列连打 / 切分度；
    ///   • 对相邻 8 秒窗口做变化点打分（密度权重最高，长条次之）；
    ///   • 递归切分，直到没有明显变化、段太短、或达到 8 段上限；
    ///   • 每段再跑 <see cref="SunnyDiff"/>，用段星数和全图星数的差、以及段与段之间的
    ///     相对高低来标「开场 / 中段 / 收尾」和「缓 / 常规 / 偏难 / 高压」。
    ///
    /// ⚠️ 段星数是**独立成段**跑出来的，不等于整图星数；只用于比较段与段、
    ///    以及回答「哪一段更难」，不能当成「这张图多少星」报。
    /// </summary>
    public static class ChartSegments
    {
        public sealed class Segment
        {
            public int Index;

            /// <summary>绝对时间（毫秒，和 .osu 里一致）。</summary>
            public double StartMs;
            public double EndMs;

            public int Notes;
            public int Columns;
            public double Nps;
            public double PeakNps;

            public double LnRatio;
            public double LnCoverage;
            public double ChordRatio;
            public double JackRatio;
            public double TechRatio;

            /// <summary>每一行平均按几个键（除以键数：0.25 ≈ 全单键，0.5 ≈ 双押为主，1 ≈ 全押）。</summary>
            public double RowSize;

            /// <summary>每一行平均几个键（不除键数；4K/6K 的双押都约等于 2）。</summary>
            public double AvgRowNotes;

            /// <summary>左右手来回滚（roll / trill）的行占比。</summary>
            public double RollRatio;

            /// <summary>这一段单独跑 rework 得到的星数。</summary>
            public double Star;

            /// <summary>段星数 - 整图星数（只用来描述相对高低）。</summary>
            public double DeltaFromMap;

            /// <summary>「开场常规 / 中段高压 / 收尾偏难」这种位置 + 难度标签。</summary>
            public string Role = "";

            /// <summary>社区术语键型（轻切 / 中切 / 强切 / 胶囊 / 叠 / 面 / 散点…）。他问键型时用。</summary>
            public string Pattern = "";

            /// <summary>大白话键型（长条 / 双押 / 多押 / 纵连…）。日常背景、评论用。</summary>
            public string PatternPlain = "";

            /// <summary>不带数字的手感一句话。</summary>
            public string Feel = "";

            public double StartSeconds => StartMs / 1000.0;
            public double EndSeconds => EndMs / 1000.0;
            public double DurationSeconds => Math.Max(0.1, (EndMs - StartMs) / 1000.0);
        }

        public sealed class Result
        {
            public double MapStar;
            public double DurationSeconds;
            public List<Segment> Segments = new();

            public bool IsEmpty => Segments.Count == 0;

            /// <summary>整张图的走向（不带数字）。</summary>
            public string Shape = "";

            /// <summary>
            /// 给聊天 / 评论用的**背景手感**：只有段落位置、键型和感觉，**没有星数/百分比**。
            /// 用户要求「存在信息里、不可直接引用除非被问起」——所以默认只给这种不带数的版本。
            /// </summary>
            public string DescribeBackground()
            {
                if (Segments.Count == 0)
                    return "";

                var sb = new StringBuilder();
                sb.Append("【这张图的分段手感（背景资料；他没问就别主动报数字）】\n");

                foreach (var seg in Segments)
                    sb.Append("- 第").Append(seg.Index).Append("段（").Append(Clock(seg.StartSeconds))
                      .Append(" 左右）：").Append(seg.PatternPlain).Append('，')
                      .Append(backgroundFeel(seg)).Append('\n');

                if (Shape.Length > 0)
                    sb.Append("整体：").Append(Shape).Append('\n');

                sb.Append("（平时最多顺口提一句「后半那串长条挺磨人」这种；**不许**背时间、星数、百分比。")
                  .Append("只有他问「哪段难 / 分段 / 第几段」时，才照下面的详细分段报。）");

                return sb.ToString();
            }

            /// <summary>
            /// 给「他明确问分段」时用的详细表：段号、时间、键型、段星数、与整图的差、各项比例。
            /// **只准在他问分段/哪段难时给**。
            /// </summary>
            public string DescribeDetailed()
            {
                if (Segments.Count == 0)
                    return "";

                var sb = new StringBuilder();
                sb.Append("【分段数据（只有他问到分段/哪段难/第几段时才准引用；平时聊天不许背）】\n");

                foreach (var seg in Segments)
                {
                    sb.Append("第").Append(seg.Index).Append("段 ")
                      .Append(Clock(seg.StartSeconds)).Append('–').Append(Clock(seg.EndSeconds))
                      .Append("｜").Append(seg.Role).Append('｜').Append(seg.Pattern)
                      .Append("｜rework ").Append(seg.Star.ToString("F3", CultureInfo.InvariantCulture))
                      .Append("（整图 ").Append(MapStar.ToString("F3", CultureInfo.InvariantCulture))
                      .Append("，").Append(DeltaText(seg.DeltaFromMap)).Append("）")
                      .Append("｜NPS ").Append(seg.Nps.ToString("F1", CultureInfo.InvariantCulture))
                      .Append("｜LN ").Append((seg.LnRatio * 100).ToString("F0", CultureInfo.InvariantCulture)).Append('%')
                      .Append("｜双押 ").Append((seg.ChordRatio * 100).ToString("F0", CultureInfo.InvariantCulture)).Append('%')
                      .Append("｜纵连 ").Append((seg.JackRatio * 100).ToString("F0", CultureInfo.InvariantCulture)).Append('%')
                      .Append('\n');
                }

                if (Shape.Length > 0)
                    sb.Append("整体：").Append(Shape).Append('\n');

                sb.Append("（段星数是每一段**单独**跑 rework 得到的，不等于整图星数；")
                  .Append("只用来比较段与段、回答「哪一段更难」，不能当成「这张图多少星」报。）");

                return sb.ToString();
            }

            /// <summary>
            /// **随时可查的分段备查表**（2026-11-07 用户反馈）。
            ///
            /// 用户实锤：他先问「刚刚那坨是啥配置」，她答「看不全，不敢瞎说」；
            /// 后面问「你的分段 rework 呢」，她又把整段数据报了出来 —— 同一份数据，
            /// 只有命中特定问法才进上下文，看起来就像「接收到特定问题才产生特定回答」。
            ///
            /// 所以这份表**只要当前有谱面报告就进聊天上下文**，不再等 `asksSegments`：
            ///   • 每段都有键型 + 段星数 + NPS + LN 占比；
            ///   • 明确写死「来自本地谱面分析，不是屏幕」——暂停、遮挡、没截图都不影响；
            ///   • 仍然写死「他没问就别主动背数字」，避免她变成报点机器。
            ///
            /// ⚠️ 这是**给模型看的备查表**，不是台词；出口有 <see cref="SwaetLeakGate"/> 兜底。
            /// </summary>
            public string DescribeForPrompt()
            {
                if (Segments.Count == 0)
                    return "";

                var sb = new StringBuilder();
                sb.AppendLine("【分段备查（本地谱面分析，不是屏幕；暂停/遮挡不影响；他没问就别主动背数字）】");

                foreach (var seg in Segments)
                {
                    sb.Append("第").Append(seg.Index).Append("段 ")
                      .Append(Clock(seg.StartSeconds)).Append('–').Append(Clock(seg.EndSeconds))
                      .Append("｜").Append(seg.Role).Append('｜').Append(patternOf(seg))
                      .Append("｜rework ").Append(seg.Star.ToString("F2", CultureInfo.InvariantCulture))
                      .Append("｜NPS ").Append(seg.Nps.ToString("F1", CultureInfo.InvariantCulture))
                      .Append("｜LN ").Append((seg.LnRatio * 100).ToString("F0", CultureInfo.InvariantCulture)).Append('%')
                      .Append('\n');
                }

                if (Shape.Length > 0)
                    sb.Append("整体：").Append(Shape).Append('\n');

                sb.Append("（他问「刚刚那段 / 什么配置 / 哪段难 / 分段 rework」时，直接从这份查；")
                  .Append("**不许**说看不见、被挡住、没截图。段星数只用于段间比较，不是整图星数。）");

                return sb.ToString();
            }

            /// <summary>给主动评论 / 场景用的一句极短走向，不带任何数字。</summary>
            public string DescribeForComment()
            {
                if (Segments.Count == 0)
                    return "";

                return "（这张图的分段走向：" + Shape + "）";
            }

            /// <summary>
            /// 当前打到哪一段（按毫秒）。
            /// <paramref name="includeData"/> = true 时给社区术语 + 段星数（聊天问这段时用）；
            /// false 时只给大白话手感（主动评论 / 当前场景用）。
            /// </summary>
            public string DescribeAt(double timeMs, bool includeData = false)
            {
                if (Segments.Count == 0)
                    return "";

                foreach (var seg in Segments)
                {
                    if (timeMs < seg.StartMs || timeMs > seg.EndMs)
                        continue;

                    if (!includeData)
                        return $"（现在这段：{seg.PatternPlain}，{seg.Feel}）";

                    return $"（现在这段：{seg.Pattern}（{seg.PatternPlain}），{seg.Feel}；"
                           + $"段星 {seg.Star.ToString("F2", CultureInfo.InvariantCulture)}"
                           + $"（整图 {MapStar.ToString("F2", CultureInfo.InvariantCulture)}，{DeltaText(seg.DeltaFromMap)}）"
                           + "——只有他问这段难度/键型时才报这些数）";
                }

                return "";
            }

            /// <summary>
            /// 主人明确问「分段 / 哪段难 / 第几段」时的代码兜底回答。不是问这个返回 null。
            ///
            /// ⚠️ 这个方法是**会说出口的**，绝不能返回 <see cref="DescribeDetailed"/> 那种内部数据表：
            ///    真机 2026-11-07 截图里她把「【分段数据…】第1段…rework…」整段念了出来，
            ///    就是这里泛问分支直接拼了详细表。表只给模型看，台词只留人话。
            ///
            /// <paramref name="nowMs"/> 是打图时的当前时间（毫秒）；有它才能答「刚刚那段 / 现在这段」。
            /// </summary>
            public string? Answer(string? userText, double? nowMs = null)
            {
                if (string.IsNullOrWhiteSpace(userText) || Segments.Count == 0)
                    return null;

                string text = userText!;
                bool asks = SwaetRemarkGate.AsksAboutSegments(text);

                if (!asks)
                    return null;

                // 1) 点名第几段
                var indexMatch = Regex.Match(text, @"第\s*([0-9一二三四五六七八九十]+)\s*段");

                if (indexMatch.Success && tryParseIndex(indexMatch.Groups[1].Value, out int asked))
                {
                    var seg = Segments.FirstOrDefault(s => s.Index == asked);

                    if (seg != null)
                        return describeOne(seg, "", wantsData(text));
                }

                // 2) 「刚刚那段 / 现在这段」——打图时必须答当前这一段，不能拿整张表糊过去。
                if (nowMs.HasValue && asksCurrent(text))
                {
                    bool justNow = text.Contains("刚刚", StringComparison.Ordinal)
                                   || text.Contains("刚才", StringComparison.Ordinal);

                    return describeCurrent(segmentAt(nowMs.Value, justNow), wantsData(text), justNow);
                }

                // 3) drop / 高潮 / 副歌：按「最炸的那一段」找，而不是说不知道
                if (text.Contains("drop", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("高潮", StringComparison.Ordinal)
                    || text.Contains("副歌", StringComparison.Ordinal)
                    || text.Contains("最炸", StringComparison.Ordinal))
                {
                    var seg = Segments.OrderByDescending(s => s.Star).First();
                    return describeOne(seg, "最炸的那段是", wantsData(text));
                }

                // 4) 最难 / 最简单
                if (text.Contains("最难", StringComparison.Ordinal) || text.Contains("最凶", StringComparison.Ordinal)
                    || text.Contains("最吃力", StringComparison.Ordinal) || text.Contains("最难打", StringComparison.Ordinal))
                {
                    var seg = Segments.OrderByDescending(s => s.Star).First();
                    return describeOne(seg, "最吃力的是", true) + " 整张图就这一段最需要留体力。";
                }

                if (text.Contains("最简单", StringComparison.Ordinal) || text.Contains("最轻松", StringComparison.Ordinal)
                    || text.Contains("最缓", StringComparison.Ordinal))
                {
                    var seg = Segments.OrderBy(s => s.Star).First();
                    return describeOne(seg, "最轻松的是", true);
                }

                // 4) 前半 / 后半 / 中段
                if (text.Contains("前半", StringComparison.Ordinal))
                {
                    var seg = Segments.Where(s => s.Index <= Math.Max(1, Segments.Count / 2))
                                      .OrderByDescending(s => s.Star).First();
                    return describeOne(seg, "前半段里最吃力的是", wantsData(text));
                }

                if (text.Contains("后半", StringComparison.Ordinal))
                {
                    var seg = Segments.Where(s => s.Index > Math.Max(1, Segments.Count / 2))
                                      .OrderByDescending(s => s.Star).FirstOrDefault()
                              ?? Segments.OrderByDescending(s => s.Star).First();
                    return describeOne(seg, "后半段里最吃力的是", wantsData(text));
                }

                if (text.Contains("中段", StringComparison.Ordinal) || text.Contains("中间", StringComparison.Ordinal))
                {
                    var seg = Segments.OrderByDescending(s => Math.Abs(s.Index - (Segments.Count + 1) / 2.0))
                                      .ThenByDescending(s => s.Star)
                                      .First();
                    return describeOne(seg, "中段里最吃力的是", wantsData(text));
                }

                if (text.Contains("开头", StringComparison.Ordinal) || text.Contains("开场", StringComparison.Ordinal))
                    return describeOne(Segments[0], "开头是", wantsData(text));

                if (text.Contains("结尾", StringComparison.Ordinal) || text.Contains("收尾", StringComparison.Ordinal))
                    return describeOne(Segments[^1], "收尾是", wantsData(text));

                // 5) 他明确问「各个部分 / 每段」→ 给一份**紧凑的键型清单**（仍然不念内部表）。
                if (asksAll(text))
                    return describeAll(wantsData(text));

                // 6) 泛问「这图什么配置」→ 一句走向 + 反问，不背表。
                return describeShape();
            }

            /// <summary>打图时按毫秒找当前段；「刚刚」且刚跨过边界 2.5 秒内算上一段。</summary>
            private Segment segmentAt(double ms, bool preferPrevious)
            {
                Segment seg = Segments.FirstOrDefault(s => ms >= s.StartMs && ms <= s.EndMs)
                              ?? (ms <= Segments[0].StartMs ? Segments[0]
                                  : ms >= Segments[^1].EndMs ? Segments[^1]
                                  : Segments.OrderBy(s => Math.Abs((s.StartMs + s.EndMs) / 2.0 - ms)).First());

                if (preferPrevious && seg.Index > 1 && ms - seg.StartMs <= 2500)
                    seg = Segments[seg.Index - 2];

                return seg;
            }

            private string describeCurrent(Segment seg, bool includeData, bool justNow)
            {
                string s = (justNow ? "刚刚这段" : "现在这段")
                           + "是" + patternOf(seg) + "，" + seg.Feel;

                if (includeData)
                    s += "；单独算大概 " + seg.Star.ToString("F2", CultureInfo.InvariantCulture) + " 星";

                return trimSentence(s);
            }

            private string describeAll(bool includeData = false)
            {
                var parts = Segments.Select(s =>
                {
                    string line = "第" + s.Index + "段 "
                                  + (string.IsNullOrWhiteSpace(s.Pattern) ? s.PatternPlain : s.Pattern);

                    if (includeData)
                        line += "（约 " + s.Star.ToString("F2", CultureInfo.InvariantCulture) + " 星）";

                    return line;
                });

                return "这张图大概分 " + Segments.Count + " 段："
                       + string.Join("；", parts) + "。想细问哪段？";
            }

            private string describeShape()
            {
                if (Segments.Count == 1)
                    return trimSentence("这张图基本就一段，" + patternOf(Segments[0]) + "，" + Segments[0].Feel);

                string shape = string.IsNullOrWhiteSpace(Shape) ? "段落起伏不算大" : Shape.Trim().TrimEnd('。');

                return "这张图大概分 " + Segments.Count + " 段，" + shape + "。你想问哪段？";
            }

            /// <summary>社区术语 + 大白话（两者相同就只留一个）。</summary>
            private static string patternOf(Segment seg)
            {
                string pattern = string.IsNullOrWhiteSpace(seg.Pattern) ? seg.PatternPlain : seg.Pattern;

                if (string.IsNullOrWhiteSpace(pattern))
                    return "说不清";

                if (string.IsNullOrWhiteSpace(seg.PatternPlain)
                    || seg.PatternPlain == seg.Pattern
                    || pattern.Contains(seg.PatternPlain, StringComparison.Ordinal))
                    return pattern;

                return pattern + "（" + seg.PatternPlain + "）";
            }

            private string describeOne(Segment seg, string prefix, bool includeData)
            {
                string s = $"{prefix}第 {seg.Index} 段（{Clock(seg.StartSeconds)}–{Clock(seg.EndSeconds)}）："
                           + $"{seg.Role}，{patternOf(seg)}，{seg.Feel}";

                if (includeData)
                    s += "；单独算大概 " + seg.Star.ToString("F2", CultureInfo.InvariantCulture)
                         + " 星（整图 " + MapStar.ToString("F2", CultureInfo.InvariantCulture)
                         + "，" + DeltaText(seg.DeltaFromMap) + "）";

                return trimSentence(s);
            }

            private static bool wantsData(string text) =>
                text.Contains("难度", StringComparison.Ordinal)
                || text.Contains("多难", StringComparison.Ordinal)
                || text.Contains("几星", StringComparison.Ordinal)
                || text.Contains("多少星", StringComparison.Ordinal)
                || text.Contains("星数", StringComparison.Ordinal)
                || text.Contains("rework", StringComparison.OrdinalIgnoreCase)
                || text.Contains("难打", StringComparison.Ordinal);

            private static bool asksCurrent(string text) =>
                text.Contains("这段", StringComparison.Ordinal)
                || text.Contains("这一段", StringComparison.Ordinal)
                || text.Contains("当前段", StringComparison.Ordinal)
                || text.Contains("这节", StringComparison.Ordinal)
                || text.Contains("这一节", StringComparison.Ordinal)
                || text.Contains("那坨", StringComparison.Ordinal)
                || text.Contains("那块", StringComparison.Ordinal)
                || text.Contains("这部分", StringComparison.Ordinal)
                || ((text.Contains("刚刚", StringComparison.Ordinal) || text.Contains("刚才", StringComparison.Ordinal))
                    && (text.Contains("段", StringComparison.Ordinal)
                        || text.Contains("那", StringComparison.Ordinal)));

            private static bool asksAll(string text) =>
                text.Contains("各个部分", StringComparison.Ordinal)
                || text.Contains("每个部分", StringComparison.Ordinal)
                || text.Contains("每段", StringComparison.Ordinal)
                || text.Contains("每个段", StringComparison.Ordinal)
                || text.Contains("每一段", StringComparison.Ordinal)
                || text.Contains("所有段", StringComparison.Ordinal)
                || text.Contains("全部段", StringComparison.Ordinal)
                || text.Contains("这几段", StringComparison.Ordinal)
                || text.Contains("各段", StringComparison.Ordinal)
                || text.Contains("段落", StringComparison.Ordinal)
                || text.Contains("分段", StringComparison.Ordinal);

            /// <summary>去掉句尾已有的标点，保证兜底句只以一个「。」收尾。</summary>
            private static string trimSentence(string s)
            {
                s = s.Trim();

                while (s.Length > 0 && (s[^1] == '。' || s[^1] == '，' || s[^1] == '；' || s[^1] == '、'))
                    s = s[..^1];

                return s + "。";
            }

            private string backgroundFeel(Segment seg)
            {
                string feel = seg.Feel;

                if (seg.Role.Contains("高压", StringComparison.Ordinal))
                    feel += "，这一段最吃手";
                else if (seg.Role.EndsWith("缓", StringComparison.Ordinal))
                    feel += "，能稍微喘口气";
                else if (seg.Role.Contains("偏难", StringComparison.Ordinal))
                    feel += "，会比前后更顶一点";

                if (seg.Index == 1)
                    feel += "，先热身";
                else if (seg.Index == Segments.Count && seg.Star >= MapStar * 0.98)
                    feel += "，别在收尾掉";

                return feel;
            }

            private static string DeltaText(double delta) =>
                Math.Abs(delta) < 0.05 ? "差不多"
                : delta > 0 ? "高 " + delta.ToString("F2", CultureInfo.InvariantCulture)
                : "低 " + Math.Abs(delta).ToString("F2", CultureInfo.InvariantCulture);
        }

        // ==================== 分段 ====================

        private const int max_segments = 8;
        private const double min_segment_seconds = 12;
        private const double split_window_seconds = 8;
        private const double split_threshold = 0.30;

        public static Result? Analyze(IReadOnlyList<SunnyDiff.Note> notes, int columns, double od,
                                      double speedRate, double mapStar)
        {
            try
            {
                if (notes == null || notes.Count < 64 || columns <= 0)
                    return null;

                speedRate = speedRate > 0 ? speedRate : 1.0;

                var sorted = notes.OrderBy(n => n.Start).ThenBy(n => n.Column).ToList();
                double first = sorted[0].Start;
                double last = sorted.Max(n => n.End >= 0 ? n.End : n.Start);
                double duration = (last - first) / 1000.0;

                if (duration < 24 || sorted.Count < 96)
                    return null;

                var features = buildFeatures(sorted, columns, first, last, speedRate);

                if (features == null)
                    return null;

                var ranges = new List<(double Start, double End)>();
                splitRecursive(features, 0, features.Seconds - 1, 0, ranges);

                // 变化点不够明显时，也不能让半张图挤成一段：超过 60 秒的长段再按最强变化点切一刀。
                // 这样「前面散点、中间长条、后面双押」这种图至少能分出前 / 中 / 后。
                ranges = enforceMaxLength(ranges, features);

                if (ranges.Count == 0)
                    return null;

                var result = new Result
                {
                    MapStar = mapStar,
                    DurationSeconds = duration,
                };

                var pending = new List<Segment>();

                foreach (var (start, end) in ranges)
                {
                    double startMs = first + start * 1000;
                    double endMs = first + end * 1000;
                    var segNotes = sorted.Where(n => n.Start >= startMs - 1 && n.Start < endMs).ToList();

                    if (segNotes.Count < 16)
                        continue;

                    var seg = summarize(segNotes, columns, od, speedRate, startMs, endMs, mapStar);

                    if (seg != null)
                        pending.Add(seg);
                }

                if (pending.Count == 0)
                    return null;

                // 段太少/太碎时合并相邻段：不足 10 秒、或不足 24 个音符的段并到后一段。
                pending = mergeTiny(pending, sorted, columns, od, speedRate, mapStar);
                pending = pending.OrderBy(s => s.StartMs).ToList();

                for (int i = 0; i < pending.Count; i++)
                    pending[i].Index = i + 1;

                double median = medianStar(pending);
                assignRoles(pending, median);

                result.Segments = pending;
                result.Shape = buildShape(pending);

                SwaetLog.Log($"[分段] {pending.Count} 段：" + string.Join(" / ",
                    pending.Select(s => $"{Clock(s.StartSeconds)} {s.Role} {s.Pattern} {s.Star:F2}")));

                return result;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "谱面分段失败（这次只按整图算）");
                return null;
            }
        }

        private sealed class Features
        {
            public int Seconds;
            public double[] Density = Array.Empty<double>();
            public double[] Ln = Array.Empty<double>();
            public double[] Chord = Array.Empty<double>();
            public double[] Jack = Array.Empty<double>();
            public double[] Tech = Array.Empty<double>();
            public double[] RowSize = Array.Empty<double>();
            public double[] Roll = Array.Empty<double>();
            public double[] Direction = Array.Empty<double>();
            public double[] Notes = Array.Empty<double>();
        }

        private static Features? buildFeatures(List<SunnyDiff.Note> notes, int columns, double first, double last,
                                               double speedRate)
        {
            double duration = (last - first) / 1000.0;
            int seconds = Math.Max(1, (int)Math.Ceiling(duration) + 1);

            var density = new double[seconds];
            var ln = new double[seconds];
            var chord = new double[seconds];
            var jack = new double[seconds];
            var tech = new double[seconds];
            var rowSize = new double[seconds];
            var rowCount = new double[seconds];
            var roll = new double[seconds];
            var direction = new double[seconds];
            var noteCount = new double[seconds];

            // 长条覆盖：差分数组
            var lnDiff = new double[seconds + 1];

            foreach (var n in notes)
            {
                double start = (n.Start - first) / 1000.0;
                int idx = (int)Math.Floor(start);

                if (idx < 0)
                    idx = 0;

                if (idx >= seconds)
                    idx = seconds - 1;

                noteCount[idx] += 1;

                if (n.End >= 0)
                {
                    double lnStart = (n.Start - first) / 1000.0;
                    double lnEnd = (n.End - first) / 1000.0;
                    int a = Math.Clamp((int)Math.Floor(lnStart), 0, seconds);
                    int b = Math.Clamp((int)Math.Ceiling(lnEnd), 0, seconds);

                    if (b > a)
                    {
                        lnDiff[a] += 1;
                        lnDiff[b] -= 1;
                    }
                }
            }

            // 行级特征：每一行按几个键、有没有左右手 roll、方向有没有换 —— 这是 tosu patterns 的看家维度。
            var rows = buildRows(notes);
            string previousDirection = "None";

            for (int ri = 0; ri < rows.Count; ri++)
            {
                var row = rows[ri];

                if (row.Columns.Count == 0)
                    continue;

                int idx = (int)((row.Start - first) / 1000);
                idx = Math.Clamp(idx, 0, seconds - 1);

                rowSize[idx] += row.Columns.Count / (double)columns;
                rowCount[idx] += 1;

                if (ri == 0)
                    continue;

                var (dir, isRoll) = detectDirection(rows[ri - 1], row);

                if (isRoll)
                    roll[idx] += 1;

                if (dir != "None" && previousDirection != "None" && dir != previousDirection)
                    direction[idx] += 1;

                if (dir != "None")
                    previousDirection = dir;
            }

            for (int i = 0; i < seconds; i++)
            {
                if (rowCount[i] > 0)
                {
                    rowSize[i] /= rowCount[i];
                    roll[i] /= rowCount[i];
                    direction[i] /= rowCount[i];
                }
            }

            // 和弦：同一时刻 2 个以上音符
            for (int i = 0; i < notes.Count;)
            {
                int j = i + 1;

                while (j < notes.Count && notes[j].Start - notes[i].Start <= 1)
                    j++;

                int size = j - i;

                if (size >= 2)
                {
                    int idx = (int)((notes[i].Start - first) / 1000);
                    idx = Math.Clamp(idx, 0, seconds - 1);
                    chord[idx] += size;
                }

                i = j;
            }

            // 同列连打：**相邻两行**里同一列都被按到，才算 jack。
            // ⚠️ 不能按「同一列的相邻音符间隔」算：4K 散点里每列本来就每 4 个音符出现一次，
            //    那个间隔很小，会把整张散点图都误判成纵连（第一版就这么错了）。
            var rowGaps = new List<double>();

            for (int i = 1; i < rows.Count; i++)
            {
                double gap = (rows[i].Start - rows[i - 1].Start) / speedRate;

                if (gap > 1)
                    rowGaps.Add(gap);
            }

            double jackGap = Math.Clamp((rowGaps.Count > 0 ? median(rowGaps) : 150) * 1.9, 90, 320);

            for (int i = 1; i < rows.Count; i++)
            {
                double gap = (rows[i].Start - rows[i - 1].Start) / speedRate;

                if (gap > jackGap)
                    continue;

                int hits = 0;

                foreach (int col in rows[i].Columns)
                {
                    if (rows[i - 1].Columns.Contains(col))
                        hits++;
                }

                if (hits == 0)
                    continue;

                int idx = (int)((rows[i].Start - first) / 1000);
                idx = Math.Clamp(idx, 0, seconds - 1);
                jack[idx] += hits;
            }

            // 切分度：每一秒内起音间隔的变异系数
            var onsets = notes.Select(n => n.Start).OrderBy(t => t).ToList();

            for (int i = 0; i < seconds; i++)
            {
                double from = first + i * 1000.0;
                double to = from + 1000.0;
                var inside = onsets.Where(t => t >= from && t < to).ToList();

                if (inside.Count < 3)
                    continue;

                var local = new List<double>();

                for (int k = 1; k < inside.Count; k++)
                {
                    double d = (inside[k] - inside[k - 1]) / speedRate;

                    if (d > 1)
                        local.Add(d);
                }

                if (local.Count < 2)
                    continue;

                double mean = local.Average();
                double var = local.Sum(d => (d - mean) * (d - mean)) / local.Count;
                tech[i] = mean > 0 ? Math.Min(1, Math.Sqrt(var) / mean) : 0;
            }

            double active = 0;

            for (int i = 0; i < seconds; i++)
            {
                active += lnDiff[i];
                ln[i] = Math.Clamp(active / columns, 0, 1);

                double n = Math.Max(1, noteCount[i]);
                density[i] = noteCount[i] * 4.0 / columns;
                chord[i] = Math.Min(1, chord[i] / n);
                jack[i] = Math.Min(1, jack[i] / n);
            }

            // 平滑，避免某一秒的单个事件把分段点带偏
            density = smooth(density, 4);
            ln = smooth(ln, 4);
            chord = smooth(chord, 4);
            jack = smooth(jack, 4);
            tech = smooth(tech, 4);
            rowSize = smooth(rowSize, 4);
            roll = smooth(roll, 4);
            direction = smooth(direction, 4);

            return new Features
            {
                Seconds = seconds,
                Density = density,
                Ln = ln,
                Chord = chord,
                Jack = jack,
                Tech = tech,
                RowSize = rowSize,
                Roll = roll,
                Direction = direction,
                Notes = noteCount,
            };
        }

        /// <summary>递归找变化点。每一段最多切到 8 段；没有明显变化就停。</summary>
        private static void splitRecursive(Features f, double start, double end, int depth,
                                           List<(double Start, double End)> output)
        {
            double length = end - start;

            // 最多 8 段（2^3）：再多就成碎段了，玩家也不会按「第 16 段」理解一张图。
            if (depth >= 3 || length < min_segment_seconds * 2.2)
            {
                output.Add((start, end));
                return;
            }

            double window = Math.Min(split_window_seconds, length / 4);
            double bestScore = 0;
            double bestSplit = -1;

            for (double split = start + min_segment_seconds; split <= end - min_segment_seconds; split += 1)
            {
                double score = changeScore(f, split, window);

                if (score > bestScore)
                {
                    bestScore = score;
                    bestSplit = split;
                }
            }

            if (bestSplit < 0 || bestScore < split_threshold)
            {
                output.Add((start, end));
                return;
            }

            splitRecursive(f, start, bestSplit, depth + 1, output);
            splitRecursive(f, bestSplit, end, depth + 1, output);
        }

        /// <summary>把超过 60 秒的段再切一刀（最多 8 段）。切点仍选变化最大的位置，不拍脑袋取中点。</summary>
        private static List<(double Start, double End)> enforceMaxLength(
            List<(double Start, double End)> ranges, Features f)
        {
            const double max_seconds = 60;

            while (ranges.Count < max_segments)
            {
                int index = -1;
                double longest = 0;

                for (int i = 0; i < ranges.Count; i++)
                {
                    double length = ranges[i].End - ranges[i].Start;

                    if (length > longest)
                    {
                        longest = length;
                        index = i;
                    }
                }

                if (index < 0 || longest <= max_seconds)
                    break;

                var (start, end) = ranges[index];
                double window = Math.Min(split_window_seconds, longest / 4);
                double bestScore = -1;
                double bestSplit = -1;

                for (double split = start + min_segment_seconds; split <= end - min_segment_seconds; split += 1)
                {
                    double score = changeScore(f, split, window);

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestSplit = split;
                    }
                }

                if (bestSplit < 0)
                    break;

                ranges.RemoveAt(index);
                ranges.Add((start, bestSplit));
                ranges.Add((bestSplit, end));
            }

            ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
            return ranges;
        }

        private static double changeScore(Features f, double split, double window)
        {
            int from = Math.Max(0, (int)Math.Floor(split - window));
            int mid = Math.Clamp((int)Math.Round(split), 0, f.Seconds - 1);
            int to = Math.Min(f.Seconds - 1, (int)Math.Ceiling(split + window));

            if (mid - from < 2 || to - mid < 2)
                return 0;

            double density = Math.Abs(mean(f.Density, from, mid) - mean(f.Density, mid, to)) / 2.8;
            double ln = Math.Abs(mean(f.Ln, from, mid) - mean(f.Ln, mid, to)) / 0.28;
            double chord = Math.Abs(mean(f.Chord, from, mid) - mean(f.Chord, mid, to)) / 0.24;
            double jack = Math.Abs(mean(f.Jack, from, mid) - mean(f.Jack, mid, to)) / 0.20;
            double tech = Math.Abs(mean(f.Tech, from, mid) - mean(f.Tech, mid, to)) / 0.22;
            double rowSize = Math.Abs(mean(f.RowSize, from, mid) - mean(f.RowSize, mid, to)) / 0.16;
            double roll = Math.Abs(mean(f.Roll, from, mid) - mean(f.Roll, mid, to)) / 0.18;
            double dir = Math.Abs(mean(f.Direction, from, mid) - mean(f.Direction, mid, to)) / 0.20;

            return 0.30 * density + 0.22 * ln + 0.11 * chord + 0.10 * rowSize
                   + 0.09 * jack + 0.07 * tech + 0.06 * roll + 0.05 * dir;
        }

        private static Segment? summarize(List<SunnyDiff.Note> notes, int columns, double od, double speedRate,
                                          double startMs, double endMs, double mapStar)
        {
            double duration = Math.Max(0.1, (endMs - startMs) / 1000.0);
            var star = SunnyDiff.Calculate(notes, columns, od, speedRate);
            double segStar = star?.Star ?? mapStar;

            int chordNotes = 0;

            for (int i = 0; i < notes.Count;)
            {
                int j = i + 1;

                while (j < notes.Count && notes[j].Start - notes[i].Start <= 1)
                    j++;

                if (j - i >= 2)
                    chordNotes += j - i;

                i = j;
            }

            int lnHeads = notes.Count(n => n.End >= 0);
            double lnCoverage = coverage(notes, startMs, endMs);

            // 同列连打（段内，按实际播放速度）：相邻两行同一列才算 jack。
            int jackNotes = 0;
            var rows = buildRows(notes);
            var rowGaps = new List<double>();

            for (int i = 1; i < rows.Count; i++)
            {
                double gap = (rows[i].Start - rows[i - 1].Start) / speedRate;

                if (gap > 1)
                    rowGaps.Add(gap);
            }

            double jackGap = Math.Clamp((rowGaps.Count > 0 ? median(rowGaps) : 150) * 1.9, 90, 320);

            for (int i = 1; i < rows.Count; i++)
            {
                if ((rows[i].Start - rows[i - 1].Start) / speedRate > jackGap)
                    continue;

                foreach (int col in rows[i].Columns)
                {
                    if (rows[i - 1].Columns.Contains(col))
                        jackNotes++;
                }
            }

            double rowSize = rows.Count > 0 ? rows.Average(r => r.Columns.Count / (double)columns) : 0;
            int rollRows = 0;

            for (int i = 1; i < rows.Count; i++)
            {
                var (_, isRoll) = detectDirection(rows[i - 1], rows[i]);

                if (isRoll)
                    rollRows++;
            }

            double rollRatio = rows.Count > 1 ? rollRows / (double)(rows.Count - 1) : 0;

            // 段内节奏切分
            double tech = 0;

            var onsets = notes.Select(n => n.Start).OrderBy(t => t).ToList();

            if (onsets.Count >= 6)
            {
                var local = new List<double>();

                for (int i = 1; i < onsets.Count; i++)
                {
                    double d = (onsets[i] - onsets[i - 1]) / speedRate;

                    if (d > 1)
                        local.Add(d);
                }

                if (local.Count >= 4)
                {
                    double m = local.Average();
                    double v = local.Sum(d => (d - m) * (d - m)) / local.Count;
                    tech = m > 0 ? Math.Min(1, Math.Sqrt(v) / m) : 0;
                }
            }

            int peak = 0;
            var perSecond = new Dictionary<int, int>();

            foreach (var n in notes)
            {
                int bucket = (int)((n.Start - startMs) / 1000);
                perSecond.TryGetValue(bucket, out int c);
                perSecond[bucket] = c + 1;
                peak = Math.Max(peak, c + 1);
            }

            var seg = new Segment
            {
                StartMs = startMs,
                EndMs = endMs,
                Notes = notes.Count,
                Columns = columns,
                Nps = notes.Count / duration,
                PeakNps = peak,
                LnRatio = (double)lnHeads / notes.Count,
                LnCoverage = lnCoverage,
                ChordRatio = (double)chordNotes / notes.Count,
                JackRatio = (double)jackNotes / notes.Count,
                TechRatio = tech,
                RowSize = rowSize,
                AvgRowNotes = rowSize * columns,
                RollRatio = rollRatio,
                Star = segStar,
                DeltaFromMap = segStar - mapStar,
            };

            assignPattern(seg);
            return seg;
        }

        private static void assignPattern(Segment seg)
        {
            // 1) 先给日常聊天用的大白话标签（长条 / 双押 / 多押 / 纵连 / 交互 / 碎拍）。
            var plainTags = new List<(string Name, double Weight)>();

            if (seg.LnCoverage >= 0.28 || seg.LnRatio >= 0.24)
                plainTags.Add(("长条", 1.0 + seg.LnCoverage));

            if (seg.JackRatio >= 0.20)
                plainTags.Add(("纵连", 0.9 + seg.JackRatio));

            // 行宽比音符占比更接近 tosu 的 Chordstream：0.25 = 全单键，0.5 = 双押为主。
            if (seg.RowSize >= 0.62)
                plainTags.Add(("多押", 0.95 + seg.RowSize));
            else if (seg.RowSize >= 0.38)
                plainTags.Add(("双押", 0.85 + seg.RowSize));
            else if (seg.ChordRatio >= 0.38)
                plainTags.Add(("多押", 0.75 + seg.ChordRatio));
            else if (seg.ChordRatio >= 0.22)
                plainTags.Add(("双押", 0.70 + seg.ChordRatio));

            if (seg.RollRatio >= 0.62 && seg.RowSize < 0.42 && seg.LnCoverage < 0.35)
                plainTags.Add(("交互", 0.55 + seg.RollRatio));

            if (seg.Nps >= 7.5 && seg.RowSize < 0.36 && seg.LnCoverage < 0.28)
                plainTags.Add(("散点", 0.7 + seg.Nps / 20));

            if (seg.TechRatio >= 0.28)
                plainTags.Add(("碎拍", 0.6 + seg.TechRatio));

            string plain = joinTop(plainTags, "综合");

            if (plain == "综合" && seg.Nps >= 5)
                plain = "散点";

            seg.PatternPlain = plain;

            // 2) 再给社区术语（他问「这段什么键型」时用）。
            //    例：双押为主 + 中高密度 = jumpstream，按社区说法分「轻切 / 中切」；
            //    三押以上 = handstream「强切」；四押密集 = chordstream「胶囊」。
            double avgRow = seg.AvgRowNotes > 0
                ? seg.AvgRowNotes
                : seg.RowSize * Math.Max(1, seg.Columns);

            var termTags = new List<(string Name, double Weight)>();

            if (seg.LnCoverage >= 0.28 || seg.LnRatio >= 0.24)
                termTags.Add(("面", 1.0 + seg.LnCoverage));

            if (seg.JackRatio >= 0.24)
                termTags.Add(("叠", 0.95 + seg.JackRatio));

            if (avgRow >= 3.2)
                termTags.Add((seg.Nps >= 14 ? "胶囊" : "强切", 1.25));
            else if (avgRow >= 2.35)
                termTags.Add(("强切", 1.25));
            else if (avgRow >= 1.65 || (seg.ChordRatio >= 0.35 && avgRow >= 1.30))
                termTags.Add((seg.Nps >= 14 ? "中切" : "轻切", 1.20 + seg.ChordRatio * 0.2));

            if (seg.Nps >= 8 && seg.ChordRatio < 0.28 && avgRow < 1.45)
                termTags.Add(("散点", 1.0 + seg.Nps / 100));

            if (seg.TechRatio >= 0.35)
                termTags.Add(("技", 0.70 + seg.TechRatio));

            if (seg.RollRatio >= 0.62 && avgRow < 1.8)
                termTags.Add(("交互", 0.65 + seg.RollRatio));

            string term = joinTop(termTags, "");

            if (term.Length == 0)
                term = seg.Nps >= 8 ? "散点" : "综合";

            seg.Pattern = term;

            seg.Feel = plain switch
            {
                var p when p.Contains("长条", StringComparison.Ordinal) && p.Contains("双押", StringComparison.Ordinal)
                    => "长条和双押混着，按住之后还要接着走",
                var p when p.Contains("长条", StringComparison.Ordinal)
                    => "按住之后还要接下一个",
                var p when p.Contains("纵连", StringComparison.Ordinal)
                    => "同列连着点，手指容易僵",
                var p when p.Contains("多押", StringComparison.Ordinal)
                    => "多押一片一片压过来",
                var p when p.Contains("双押", StringComparison.Ordinal)
                    => "双押跟着节奏走",
                var p when p.Contains("交互", StringComparison.Ordinal)
                    => "左右手来回滚，很容易打乱",
                var p when p.Contains("碎拍", StringComparison.Ordinal)
                    => "节奏碎，落点不好猜",
                var p when p.Contains("散点", StringComparison.Ordinal)
                    => "散点铺开，手要一直跟",
                _ => "不算特别凶，能把节奏稳住",
            };
        }

        private static string joinTop(List<(string Name, double Weight)> tags, string fallback)
        {
            tags = tags.OrderByDescending(t => t.Weight).ToList();

            if (tags.Count >= 2 && tags[0].Weight - tags[1].Weight < 0.55)
                return tags[0].Name + " + " + tags[1].Name;

            if (tags.Count > 0)
                return tags[0].Name;

            return fallback;
        }

        private static void assignRoles(List<Segment> segments, double median)
        {
            if (segments.Count == 0)
                return;

            for (int i = 0; i < segments.Count; i++)
            {
                string pos = i == 0 ? "开场" : i == segments.Count - 1 ? "收尾" : "中段";

                string diff;

                if (segments[i].Star >= median + 0.45)
                    diff = "高压";
                else if (segments[i].Star >= median + 0.15)
                    diff = "偏难";
                else if (segments[i].Star <= median - 0.45)
                    diff = "缓";
                else
                    diff = "常规";

                segments[i].Role = segments.Count == 1 ? "整张" : pos + diff;
            }

            if (segments.Count > 1)
            {
                // 最高的一段直接叫高压（相对中位数可能只高 0.4，但玩家感觉就是它最凶）
                var max = segments.OrderByDescending(s => s.Star).First();

                if (!max.Role.Contains("高压", StringComparison.Ordinal))
                    max.Role = max.Role[..2] + "高压";

                var min = segments.OrderBy(s => s.Star).First();

                if (segments.Count >= 3 && !min.Role.Contains("缓", StringComparison.Ordinal))
                    min.Role = min.Role[..2] + "缓";
            }
        }

        private static string buildShape(List<Segment> segments)
        {
            if (segments.Count == 0)
                return "";

            if (segments.Count == 1)
                return $"整张都是{segments[0].PatternPlain}，{segments[0].Feel}。";

            var max = segments.OrderByDescending(s => s.Star).First();
            var first = segments[0];
            var last = segments[^1];

            double trend = last.Star - first.Star;
            string trendText = trend > 0.35 ? "越到后面越吃紧"
                              : trend < -0.35 ? "后面反而松一点"
                              : "难度起伏不算大";

            var sb = new StringBuilder();
            sb.Append("开头").Append(first.PatternPlain);

            if (max.Index == last.Index)
            {
                // 收尾就是最凶的一段：不要再在后面重复一遍「收尾…」。
                sb.Append("，").Append(last.Role).Append("（").Append(last.PatternPlain).Append("）最吃力");
            }
            else if (max.Index == first.Index)
            {
                sb.Append("，最吃力的就是开头这一段");
                sb.Append("，收尾").Append(last.PatternPlain);
            }
            else
            {
                sb.Append("，").Append(max.Role).Append("（").Append(max.PatternPlain).Append("）最吃力");
                sb.Append("，收尾").Append(last.PatternPlain);
            }

            sb.Append("；").Append(trendText).Append("。");
            return sb.ToString();
        }

        private static List<Segment> mergeTiny(List<Segment> segments, List<SunnyDiff.Note> allNotes, int columns,
                                               double od, double speedRate, double mapStar)
        {
            if (segments.Count <= 1)
                return segments;

            var result = new List<Segment>();

            foreach (var seg in segments.OrderBy(s => s.StartMs))
            {
                if (result.Count > 0 && (seg.DurationSeconds < min_segment_seconds || seg.Notes < 24))
                {
                    var prev = result[^1];
                    var mergedNotes = allNotes.Where(n => n.Start >= prev.StartMs - 1 && n.Start < seg.EndMs).ToList();
                    var merged = summarize(mergedNotes, columns, od, speedRate, prev.StartMs, seg.EndMs, mapStar);

                    if (merged != null)
                    {
                        result[^1] = merged;
                        continue;
                    }
                }

                result.Add(seg);
            }

            return result;
        }

        private static double coverage(List<SunnyDiff.Note> notes, double startMs, double endMs)
        {
            double total = Math.Max(1, endMs - startMs);
            var ranges = new List<(double Start, double End)>();

            foreach (var n in notes)
            {
                if (n.End < 0)
                    continue;

                double s = Math.Max(startMs, n.Start);
                double e = Math.Min(endMs, n.End);

                if (e > s)
                    ranges.Add((s, e));
            }

            if (ranges.Count == 0)
                return 0;

            ranges.Sort((a, b) => a.Start.CompareTo(b.Start));

            double covered = 0;
            double cs = ranges[0].Start;
            double ce = ranges[0].End;

            for (int i = 1; i < ranges.Count; i++)
            {
                if (ranges[i].Start <= ce)
                {
                    ce = Math.Max(ce, ranges[i].End);
                }
                else
                {
                    covered += ce - cs;
                    cs = ranges[i].Start;
                    ce = ranges[i].End;
                }
            }

            covered += ce - cs;
            return Math.Clamp(covered / total, 0, 1);
        }

        // ==================== 小工具 ====================

        private readonly record struct Row(double Start, HashSet<int> Columns);

        /// <summary>照 tosu patterns 的 <c>detectDirection</c>：看左右边界往哪边挪，以及是不是整行滚过去。</summary>
        private static (string Direction, bool IsRoll) detectDirection(Row previous, Row current)
        {
            if (previous.Columns.Count == 0 || current.Columns.Count == 0)
                return ("None", false);

            int pLeft = previous.Columns.Min();
            int pRight = previous.Columns.Max();
            int cLeft = current.Columns.Min();
            int cRight = current.Columns.Max();

            int leftChange = cLeft - pLeft;
            int rightChange = cRight - pRight;

            string direction;

            if (leftChange > 0)
                direction = rightChange > 0 ? "Right" : "Inwards";
            else if (leftChange < 0)
                direction = rightChange < 0 ? "Left" : "Outwards";
            else if (rightChange < 0)
                direction = "Inwards";
            else if (rightChange > 0)
                direction = "Outwards";
            else
                direction = "None";

            // 只有「单键 → 单键」的左右横跳才算 roll；和弦行整体移动不算（那多半是跳押）。
            bool isRoll = previous.Columns.Count == 1 && current.Columns.Count == 1
                          && (pLeft > cRight || pRight < cLeft);

            return (direction, isRoll);
        }

        /// <summary>把同一时刻（±1ms）的音符合并成一行；每一行记下按了哪几列。</summary>
        private static List<Row> buildRows(IReadOnlyList<SunnyDiff.Note> notes)
        {
            var rows = new List<Row>();

            foreach (var n in notes)
            {
                if (rows.Count > 0 && Math.Abs(n.Start - rows[^1].Start) <= 1)
                {
                    rows[^1].Columns.Add(n.Column);
                    continue;
                }

                rows.Add(new Row(n.Start, new HashSet<int> { n.Column }));
            }

            return rows;
        }

        private static double[] smooth(double[] values, int radius)
        {
            if (values.Length < 3 || radius <= 0)
                return values;

            var result = new double[values.Length];

            for (int i = 0; i < values.Length; i++)
            {
                double sum = 0;
                int count = 0;

                for (int k = Math.Max(0, i - radius); k <= Math.Min(values.Length - 1, i + radius); k++)
                {
                    sum += values[k];
                    count++;
                }

                result[i] = count > 0 ? sum / count : 0;
            }

            return result;
        }

        private static double mean(double[] values, int from, int to)
        {
            from = Math.Clamp(from, 0, values.Length);
            to = Math.Clamp(to, 0, values.Length);

            if (to <= from)
                return 0;

            double sum = 0;

            for (int i = from; i < to; i++)
                sum += values[i];

            return sum / (to - from);
        }

        private static double median(List<double> values)
        {
            if (values.Count == 0)
                return 0;

            var sorted = values.OrderBy(v => v).ToList();
            return sorted[sorted.Count / 2];
        }

        private static double medianStar(List<Segment> segments)
        {
            if (segments.Count == 0)
                return 0;

            var values = segments.Select(s => s.Star).OrderBy(v => v).ToList();
            return values[values.Count / 2];
        }

        private static bool tryParseIndex(string raw, out int index)
        {
            index = 0;

            if (int.TryParse(raw, out index))
                return index > 0;

            string[] cn = { "一", "二", "三", "四", "五", "六", "七", "八", "九", "十" };
            int pos = Array.IndexOf(cn, raw);
            index = pos + 1;
            return pos >= 0;
        }

        public static string Clock(double seconds)
        {
            if (double.IsNaN(seconds) || seconds < 0)
                seconds = 0;

            int total = (int)Math.Floor(seconds);
            return $"{total / 60}:{total % 60:00}";
        }
    }
}
