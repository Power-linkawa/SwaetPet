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

            /// <summary>键型大类：切 / 叠 / 技 / 乱 / HB / 面 / 综合（用户 2026-12-12 的六类口径）。</summary>
            public string Family = "";

            /// <summary>键型细分：散点 / 轻切 / 中切 / 强切 / 算叠 / 碎切 / 小纵连 / 纵连 / 切叠 / 叠 / 交互…</summary>
            public string Sub = "";

            /// <summary>英文键型名（照抄 ManiaMapAnalyser 的 specific type，例如 Jumpstream / Handstream）。</summary>
            public string English = "";

            /// <summary>这一段具体难在哪（给她评价用的手感句，不是数字）。</summary>
            public string Evaluation = "";

            /// <summary>
            /// 这一段**吃玩家什么**（手型 / 耐力 / 换手 / 读谱）。评论只准用这个，
            /// 不用 <see cref="Evaluation"/> 那种键型解释（用户 2026-12-13）。
            /// </summary>
            public string Demand = "";

            /// <summary>
            /// 是不是**休息段**：难度远低于整图、持续够长（一般是 break / breakdown）。
            /// 谱面可以没有休息段。
            /// </summary>
            public bool IsRest;

            /// <summary>
            /// 这一段单独的近似档位：整图档位按「段星 − 整图星」平移得到（不是拿段星直接查表）。
            /// 面 / HB 段留空（不查米表）。
            /// </summary>
            public string DanLabel = "";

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

            /// <summary>这张图有没有休息段（没有很正常）。</summary>
            public bool HasRest => Segments.Exists(s => s.IsRest);

            /// <summary>当前毫秒是不是落在休息段里（边界外不算，别把开头/收尾外推段当休息）。</summary>
            public bool IsRestAt(double timeMs) =>
                Segments.Any(s => s.IsRest && timeMs >= s.StartMs && timeMs <= s.EndMs);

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
                      .Append(" 左右）：").Append(patternDisplay(seg)).Append('，')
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
                      .Append("｜").Append(seg.Role).Append('｜').Append(patternDisplay(seg))
                      .Append(seg.DanLabel.Length > 0 ? "｜≈" + seg.DanLabel : "")
                      .Append("｜").Append(demandOf(seg))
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
                  .Append("只用来比较段与段、回答「哪一段更难」，不能当成「这张图多少星」报。")
                  .Append("段位「≈…」是按**整图档位 + 段星差**平移出来的近似值（不是单独拿这段去测的官方档），")
                  .Append("只用来比段与段；面 / HB 段不查米表。别把它和面板上那个 Azusa 档位混着说。）");

                return sb.ToString();
            }

            /// <summary>
            /// **随时可查的分段键型备查**（2026-11-07 用户反馈；2026-12-13 收紧）。
            ///
            /// 用户实锤：他先问「刚刚那坨是啥配置」，她答「看不全，不敢瞎说」；
            /// 后面问「你的分段 rework 呢」，她又把整段数据报了出来 —— 同一份数据，
            /// 只有命中特定问法才进上下文，看起来就像「接收到特定问题才产生特定回答」。
            ///
            /// 所以这份表**只要当前有谱面报告就进聊天上下文**：
            ///   • 每段只有「段号 + 时间 + 角色 + 键型 + 一句判断」；
            ///   • **不带**段星数 / NPS / LN% / 档位 —— 他问的是「这段什么键型」，
            ///     以前把这些数字一起塞进来，她就整段 rework 数据照念（2026-12-13 实锤）；
            ///   • 数字另走 <see cref="DescribeDetailed"/>，只在他明确问难度/星数时才给；
            ///   • 明确写死「来自本地谱面分析，不是屏幕」——暂停、遮挡、没截图都不影响。
            ///
            /// ⚠️ 这是**给模型看的备查表**，不是台词；出口有 <see cref="SwaetLeakGate"/> 兜底。
            /// </summary>
            public string DescribeForPrompt()
            {
                if (Segments.Count == 0)
                    return "";

                var sb = new StringBuilder();
                sb.AppendLine("【分段备查（只有键型 / 手感，不是屏幕；暂停/遮挡不影响；他没问就别主动背）】");

                foreach (var seg in Segments)
                {
                    sb.Append("第").Append(seg.Index).Append("段 ")
                      .Append(Clock(seg.StartSeconds)).Append('–').Append(Clock(seg.EndSeconds))
                      .Append("｜").Append(seg.Role).Append('｜').Append(patternDisplay(seg))
                      .Append("｜").Append(demandOf(seg))
                      .Append('\n');
                }

                if (Shape.Length > 0)
                    sb.Append("整体：").Append(Shape).Append('\n');

                sb.Append("（他问「这段 / 刚刚那段 / 什么配置 / 哪段难」时，直接从这份查**键型和手感**；")
                  .Append("**不许**说看不见、被挡住、没截图。")
                  .Append("他问的是键型时，**别**顺带报难度数字 —— 那些不在这份里，")
                  .Append("他明确问难度 / 星数时才会另外给。）");

                return sb.ToString();
            }

            /// <summary>
            /// 当前这一段的**键型 + 这段难在哪**（不带数字、不带段号时间）。
            /// 用于「这段什么键型」这类问句，以及干净局的「抓准」评论。
            /// </summary>
            public string DescribeNow(double timeMs)
            {
                var seg = At(timeMs);

                if (seg == null)
                    return "";

                return "现在这段：" + commentPattern(seg);
            }

            /// <summary>
            /// **接下来那一段**的键型 + 难点（只在离得够近时给）。
            ///
            /// 用户 2026-12-13：「如果 miss 很少，她应该判定这张要『抓准』，
            /// 识别接下来的键型……来为抓准的这把做评价」——
            /// 所以这里给的是**区域**（接下来这段）而不是「双押 / 纵连」这种没指向的词。
            /// </summary>
            public string DescribeUpcoming(double timeMs, double withinSeconds = 35)
            {
                Segment? next = Next(timeMs);

                if (next == null)
                    return "";

                if (next.StartMs - timeMs > withinSeconds * 1000)
                    return "";

                return "接下来这段：" + commentPattern(next);
            }

            /// <summary>当前段之后的那一段（没有就 null）。</summary>
            public Segment? Next(double timeMs)
            {
                var cur = At(timeMs);

                if (cur == null)
                    return null;

                foreach (var seg in Segments)
                {
                    if (seg.Index == cur.Index + 1)
                        return seg;
                }

                return null;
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
                        return $"（现在这段：{patternDisplay(seg)}，{demandOf(seg)}）";

                    return $"（现在这段：{patternDisplay(seg)}，{demandOf(seg)}；"
                           + (seg.DanLabel.Length > 0 ? $"单独定级 ≈ {seg.DanLabel}，" : "")
                           + $"段星 {seg.Star.ToString("F2", CultureInfo.InvariantCulture)}"
                           + $"（整图 {MapStar.ToString("F2", CultureInfo.InvariantCulture)}，{DeltaText(seg.DeltaFromMap)}）"
                           + "——只有他问这段难度/键型时才报这些数）";
                }

                return "";
            }

            /// <summary>当前毫秒落在哪一段（给打图事件用；找不到返回 null）。</summary>
            public Segment? At(double timeMs)
            {
                if (Segments.Count == 0)
                    return null;

                foreach (var seg in Segments)
                {
                    if (timeMs >= seg.StartMs && timeMs <= seg.EndMs)
                        return seg;
                }

                return timeMs < Segments[0].StartMs ? Segments[0] : Segments[^1];
            }

            /// <summary>
            /// **「一段键型落下」那一刻**给她的一句材料（2026-12-12 用户要求）：
            /// 现在进到第几段、这段是什么键型、具体难在哪、单独算什么档。
            /// 不含 NPS/LN% 这类报表数字；段号只用于定位，出口不许背。
            /// </summary>
            public string DescribeArrival(double timeMs)
            {
                var seg = At(timeMs);

                if (seg == null)
                    return "";

                var sb = new StringBuilder();
                sb.Append($"第 {seg.Index}/{Segments.Count} 段（{Clock(seg.StartSeconds)} 起）：")
                  .Append(commentPattern(seg));

                return sb.ToString();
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
                if (nowMs.HasValue && AsksCurrentSegment(text))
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
                           + "是" + commentPattern(seg);

                if (includeData)
                    s += "；单独算大概 " + seg.Star.ToString("F2", CultureInfo.InvariantCulture) + " 星";

                return trimSentence(s);
            }

            private string describeAll(bool includeData = false)
            {
                var parts = Segments.Select(s =>
                {
                    string line = "第" + s.Index + "段 " + patternDisplay(s);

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
                    return trimSentence("这张图基本就一段，" + commentPattern(Segments[0]));

                string shape = string.IsNullOrWhiteSpace(Shape) ? "段落起伏不算大" : Shape.Trim().TrimEnd('。');

                return "这张图大概分 " + Segments.Count + " 段，" + shape + "。你想问哪段？";
            }

            /// <summary>
            /// **只要键型名**（评论 / 分段备查用）—— 后面不跟「三押连成一片」这种科普。
            /// 用户 2026-12-13：玩家知道什么是强切、纵连，不用她解释。
            /// </summary>
            private static string patternName(Segment seg) =>
                string.IsNullOrWhiteSpace(seg.Pattern) ? (seg.PatternPlain.Length > 0 ? seg.PatternPlain : "说不清") : seg.Pattern;

            /// <summary>给聊天 / 评论看的区域名：休息段就直说休息段，不硬报键型。</summary>
            private static string patternDisplay(Segment seg) => seg.IsRest ? "休息段" : patternName(seg);

            /// <summary>「键型名，吃玩家什么」——评论里的「这段是 X，怎么样」。</summary>
            private static string commentPattern(Segment seg)
            {
                string name = patternDisplay(seg);
                string demand = demandOf(seg);

                return string.IsNullOrWhiteSpace(demand) ? name : name + "，" + demand;
            }

            /// <summary>这一段吃玩家什么（没有就用旧手感句兜底；休息段就是能喘口气）。</summary>
            private static string demandOf(Segment seg) =>
                seg.IsRest ? "能喘口气"
                : string.IsNullOrWhiteSpace(seg.Demand) ? seg.Feel : seg.Demand;

            private string describeOne(Segment seg, string prefix, bool includeData)
            {
                string s = $"{prefix}第 {seg.Index} 段（{Clock(seg.StartSeconds)}–{Clock(seg.EndSeconds)}）："
                           + $"{seg.Role}，{commentPattern(seg)}";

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
                string feel = demandOf(seg);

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

        /// <summary>
        /// 他问的是不是**眼前这一段**（「这段 / 刚刚那段 / 那坨」）。
        /// 给聊天路由用：问眼前这段就只答这一段，不许把整张分段表倒出来。
        /// </summary>
        public static bool AsksCurrentSegment(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            string t = text!;

            return t.Contains("这段", StringComparison.Ordinal)
                   || t.Contains("这一段", StringComparison.Ordinal)
                   || t.Contains("当前段", StringComparison.Ordinal)
                   || t.Contains("这节", StringComparison.Ordinal)
                   || t.Contains("这一节", StringComparison.Ordinal)
                   || t.Contains("那坨", StringComparison.Ordinal)
                   || t.Contains("那块", StringComparison.Ordinal)
                   || t.Contains("这部分", StringComparison.Ordinal)
                   || ((t.Contains("刚刚", StringComparison.Ordinal) || t.Contains("刚才", StringComparison.Ordinal))
                       && (t.Contains("段", StringComparison.Ordinal) || t.Contains("那", StringComparison.Ordinal)));
        }

        // ==================== 分段 ====================

        private const int max_segments = 10;
        private const double min_segment_seconds = 8;
        private const double split_window_seconds = 6;
        private const double split_threshold = 0.28;

        public static Result? Analyze(IReadOnlyList<SunnyDiff.Note> notes, int columns, double od,
                                      double speedRate, double mapStar, double? mapLengthFactor = null,
                                      string mapRcLabel = "")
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

                // ★ 2026-12-12：段星数按**整图长度因子**换算（ManiaLiveDan 的 estimateRange
                //   就是这么传的），这样每段单独算出来的星数和整图同一刻度，可以互相比较、
                //   也能直接查 ManiaDan 区间表。以前用各段自己的长度因子，短段会被系统性压低。
                double lengthFactor = mapLengthFactor is > 0 and <= 1
                    ? mapLengthFactor.Value
                    : SunnyDiff.LengthFactorOf(sorted);

                var features = buildFeatures(sorted, columns, first, last, speedRate);

                if (features == null)
                    return null;

                var ranges = new List<(double Start, double End)>();
                splitRecursive(features, 0, features.Seconds - 1, 0, ranges);

                // 变化点不够明显时，也不能让半张图挤成一段：超过 32 秒的长段再按最强变化点切一刀
                // （ManiaLiveDan 的 segmentMaxMs = 32000；这样「前面散点、中间长条、后面双押」至少能分开）。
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

                    var seg = summarize(segNotes, columns, od, speedRate, startMs, endMs, mapStar, lengthFactor,
                                        mapRcLabel);

                    if (seg != null)
                        pending.Add(seg);
                }

                if (pending.Count == 0)
                    return null;

                // 段太少/太碎时合并相邻段：不足 min_segment_seconds、或不足 24 个音符的段并到前一段。
                pending = mergeTiny(pending, sorted, columns, od, speedRate, mapStar, lengthFactor, mapRcLabel);
                pending = mergeSimilar(pending, sorted, columns, od, speedRate, mapStar, lengthFactor, mapRcLabel);
                pending = pending.OrderBy(s => s.StartMs).ToList();

                for (int i = 0; i < pending.Count; i++)
                    pending[i].Index = i + 1;

                double median = medianStar(pending);
                assignRoles(pending, median);
                markRestSegments(pending, mapStar);

                result.Segments = pending;
                result.Shape = buildShape(pending);

                SwaetLog.Log($"[分段] {pending.Count} 段：" + string.Join(" / ",
                    pending.Select(s => $"{Clock(s.StartSeconds)} {s.Role} {s.Pattern}" +
                                        (s.DanLabel.Length > 0 ? $" ≈{s.DanLabel}" : "") +
                                        $" {s.Star:F2}")));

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

        /// <summary>把超过 32 秒的段再切一刀（最多 10 段）。切点仍选变化最大的位置，不拍脑袋取中点。</summary>
        private static List<(double Start, double End)> enforceMaxLength(
            List<(double Start, double End)> ranges, Features f)
        {
            const double max_seconds = 32;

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
                                          double startMs, double endMs, double mapStar, double lengthFactor,
                                          string mapRcLabel)
        {
            double duration = Math.Max(0.1, (endMs - startMs) / 1000.0);
            var star = SunnyDiff.Calculate(notes, columns, od, speedRate, lengthFactor);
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

            assignPattern(seg, notes);

            // 段位（2026-12-12）：不直接拿段星查表 —— 那会和整图面板的 Azusa 档位差好几档。
            // 用「整图档位 + 段星与整图星的差」平移，保持同一套刻度；面 / HB 段不查米表。
            if (seg.Family is not ("面" or "HB"))
                seg.DanLabel = segmentDanLabel(seg.Star, mapStar, mapRcLabel);

            return seg;
        }

        /// <summary>
        /// 段位近似：整图档位（面板那个 RcLabel）按段星差平移。
        /// 例：整图 Reform 4 low、这段比整图低 0.7 → Reform 3 mid/low。
        /// ⚠️ 这是给「段与段比」的近似值，不是单独把这一段拿去测段的官方档位。
        /// </summary>
        private static string segmentDanLabel(double segStar, double mapStar, string mapRcLabel)
        {
            if (string.IsNullOrWhiteSpace(mapRcLabel)
                || mapRcLabel.StartsWith("<", StringComparison.Ordinal)
                || mapRcLabel.StartsWith(">", StringComparison.Ordinal))
                return ManiaDan.Classify(false, segStar);

            double mapNumeric = ManiaDan.LabelToNumeric(mapRcLabel, lnChart: false);

            if (double.IsNaN(mapNumeric) || !double.IsFinite(mapNumeric))
                return ManiaDan.Classify(false, segStar);

            return ManiaDan.NumericToRcLabel(mapNumeric + (segStar - mapStar));
        }

        /// <summary>
        /// 给一段定键型。
        ///
        /// 2026-12-12 用户要求：**不能只停在「开头 / 中段 / 尾杀」**，要能说出
        /// 「这段是强切 Handstream，手型容易卡」这种具体的话。所以这里分三层：
        ///   1. 把这一段单独合成一份 .osu 文本，丢给 <see cref="PatternDiff"/>（= ManiaMapAnalyser
        ///      / ManiaLiveDan 同一套 patterns）拿 specific type（Jumpstream / Handstream / Chordjacks…）；
        ///   2. 用段内比例兜底（长条覆盖、纵连、密度、切分度）；
        ///   3. 映射成社区中文名 + 一句「这段难在哪」。
        ///
        /// ⚠️ PatternDiff 的 specific type 是**窗口计数比例**，不是时长占比；这里只用它判「主导键型」，
        ///    不把百分比报给她。算不出来就退回比例法，绝不硬编一个名字。
        /// </summary>
        private static void assignPattern(Segment seg, List<SunnyDiff.Note> notes)
        {
            double avgRow = seg.AvgRowNotes > 0
                ? seg.AvgRowNotes
                : seg.RowSize * Math.Max(1, seg.Columns);

            // 归一化到 4K 的密度（和 PatternAnalyzer.buildTags 同一口径）
            double density4K = seg.Nps * 4.0 / Math.Max(1, seg.Columns);

            bool lnDominant = seg.LnCoverage >= 0.45 || seg.LnRatio >= 0.38;
            bool hb = !lnDominant && (seg.LnCoverage >= 0.16 || seg.LnRatio >= 0.155);
            bool jack = seg.JackRatio >= 0.22;
            bool tech = seg.TechRatio >= 0.30;
            bool speed = seg.PeakNps >= Math.Max(9, seg.Nps * 1.55) && density4K >= 8;

            var rows = buildRows(notes);
            double stair = stairRatio(rows);
            double anchor = anchorStrength(notes, seg.Columns);

            // ---- 1) 先问 ManiaMapAnalyser 那套 specific type ----
            PatternNames.Info info = default;
            bool got = false;

            try
            {
                string text = buildSegmentOsuText(notes, seg.Columns);
                var diff = PatternDiff.Calculate(text);

                if (diff != null)
                {
                    var top = diff.MergedClusters.OrderByDescending(c => c.Importance).FirstOrDefault();

                    if (top != null)
                    {
                        string? specific = top.SpecificTypes
                            .Where(kv => kv.Value > 0)
                            .OrderByDescending(kv => kv.Value)
                            .Select(kv => kv.Key)
                            .FirstOrDefault();

                        var found = PatternNames.FromSpecific(specific);

                        if (found == null)
                            found = PatternNames.FromCore(top.Pattern);

                        // Jumpstream 的轻/中切按密度再分一次（代码里同一套阈值）
                        if (found?.English == "Jumpstream")
                            found = PatternNames.Jumpstream(density4K);

                        if (found != null)
                        {
                            info = found.Value;
                            got = true;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                // 段太短 / 合成文本有重复行时 PatternDiff 会抛；只记一条，继续用比例法
                SwaetLog.Warn(e, "分段键型（PatternDiff）算失败，改用比例判断");
            }

            // ---- 2) 比例法兜底 / 修正 ----
            //   ⚠️ PatternDiff 的 specific type 是**窗口计数**，有时会把双押段里的单键窗口
            //      判成 Rolls / Trills（整图 Category 也会被带偏）。这里用段内实际行宽做一致性闸门：
            //      单键型只在确实以单键为主时采信，和弦型只在确实有和弦时采信。
            if (got && !lnDominant && !hb)
            {
                bool streamish = info.Sub is "对拍" or "交互" or "散点" or "双散" or "叠滚";
                bool chordish = info.Sub is "轻切" or "中切" or "强切" or "算叠" or "叠" or "对切"
                    or "分切" or "密叠" or "轻叠" or "括号";
                bool jackish = info.Family == "叠";

                if (streamish && avgRow >= 1.75)
                    got = false;

                if (chordish && avgRow < 1.35)
                    got = false;

                if (jackish && seg.JackRatio < 0.10)
                    got = false;

                if (info.Family == "面" && seg.LnCoverage < 0.10)
                    got = false;
            }

            if (!got)
            {
                if (lnDominant)
                {
                    info = new PatternNames.Info("面", avgRow >= 2.4 ? "面纵" : "面", "LN",
                        "长条堆着来", avgRow >= 2.4 ? "长条上还叠着别的键，松手时机很紧" : "按住长条还要接下一根，松早了就断");
                }
                else if (hb)
                {
                    info = new PatternNames.Info("HB", "HB", "HB", "面和米混着", "手型一直在面和米之间切");
                }
                else if (jack)
                {
                    if (avgRow >= 2.4 || seg.ChordRatio >= 0.45)
                        info = new PatternNames.Info("叠", "叠", "Chordjacks", "多押上再连同一列", "多押上再叠同列，最容易乱");
                    else if (avgRow >= 1.6)
                        info = new PatternNames.Info("叠", "切叠", "Jumpjack", "双押上叠同一列", "双押上再叠同列，手型容易卡");
                    else if (seg.JackRatio >= 0.32)
                        info = new PatternNames.Info("叠", "纵连", "Longjacks", "同一列连着敲", "同列连着敲，手指会僵");
                    else
                        info = new PatternNames.Info("叠", "小纵连", "Minijacks", "同一列连两三下", "同列连几下，容易抢拍");
                }
                else if (tech)
                {
                    info = new PatternNames.Info("技", "技", "Tech", "节奏碎、落点不齐", "节奏碎，靠数拍容易崩");
                }
                else if (speed)
                {
                    info = new PatternNames.Info("乱", "乱", "Speed", "突然提速的连打", "速度突然提，前面稳后面容易抢");
                }
                else if (avgRow >= 3.2)
                {
                    info = new PatternNames.Info("叠", "算叠", "Quadstream", "四押连成串", "四押成串，体力掉得比准度快");
                }
                else if (avgRow >= 2.35)
                {
                    info = new PatternNames.Info("切", "强切", "Handstream", "三押连成一片的切", "三押连着来，一只手要同时管两列");
                }
                else if (avgRow >= 1.65 || (seg.ChordRatio >= 0.35 && avgRow >= 1.30))
                {
                    info = PatternNames.Jumpstream(density4K);
                }
                else if (seg.RollRatio >= 0.60)
                {
                    info = new PatternNames.Info("切", "对拍", "Rolls", "左右手来回滚的单点", "左右手来回滚，容易越打越快");
                }
                else if (density4K >= 7.5)
                {
                    info = new PatternNames.Info("切", "散点", "Stream", "单点连成一片", "单点铺开，手要一直跟");
                }
                else
                {
                    info = PatternNames.FromCore("Wildcard");
                }
            }

            // ---- 3) 面 / HB 优先于 MMA（patterns 在 RC 图里不统计协调类，别被它带偏） ----
            if (lnDominant)
            {
                info = new PatternNames.Info("面", avgRow >= 2.4 ? "面纵" : "面",
                    info.English is "Shield" or "Inverse" or "Release" or "Column Lock" or "JS Density" or "HS Density" ? info.English : "LN",
                    "长条堆着来",
                    avgRow >= 2.4 ? "长条上还叠着别的键，松手时机很紧" : "按住长条还要接下一根，松早了就断");
            }
            else if (hb)
            {
                info = new PatternNames.Info("HB", "HB", "HB", "面和米混着", "手型一直在面和米之间切");
            }
            else if (jack && info.Family != "叠")
            {
                // 纵连比例很高时，别被「切」的窗口盖掉
                info = new PatternNames.Info("叠", avgRow >= 2.4 ? "叠" : "纵连",
                    avgRow >= 2.4 ? "Chordjacks" : "Longjacks",
                    avgRow >= 2.4 ? "多押上再连同一列" : "同一列连着敲",
                    avgRow >= 2.4 ? "多押上再叠同列，最容易乱" : "同列连着敲，手指会僵");
            }

            // 同一行反复按同两列（chordjack）比 long jack 准；MMA 的窗口有时只抓到 Longjacks
            if (jack && avgRow >= 1.8 && info.Sub is "纵连" or "小纵连" or "乱纵")
            {
                info = new PatternNames.Info("叠", "叠", "Chordjacks",
                    "多押上再连同一列", "多押上再叠同列，最容易乱");
            }

            // ---- 4) 楼梯 / 锚键：MMA 不输出这两个，只有特别明显时才补（高阈值防误判） ----
            if (!lnDominant && !hb && !jack && info.Family == "切")
            {
                if (stair >= 0.34 && avgRow < 1.55 && density4K < 12)
                {
                    info = new PatternNames.Info("切", "楼梯", "Staircase", "一路往上或往下", "一路往上/下，眼睛要跟住");
                }
                else if (anchor >= 1.60 && avgRow < 1.45)
                {
                    info = new PatternNames.Info("切", "锚键", "Anchors", "有一列反复用", "有一列反复用，那根手指最累");
                }
            }

            seg.Family = info.Family;
            seg.Sub = info.Sub;
            seg.English = info.English;
            seg.Pattern = PatternNames.Label(info);
            seg.PatternPlain = info.Plain;
            seg.Evaluation = info.Eval;
            seg.Demand = PatternNames.DemandOf(info);
            seg.Feel = info.Eval;
        }

        /// <summary>把一段音符合成最小可解析的 .osu 文本，交给 PatternDiff（只用于键型判断）。</summary>
        private static string buildSegmentOsuText(List<SunnyDiff.Note> notes, int columns)
        {
            var sb = new StringBuilder(notes.Count * 28);
            sb.AppendLine("osu file format v14");
            sb.AppendLine();
            sb.AppendLine("[Difficulty]");
            sb.Append("CircleSize:").AppendLine(columns.ToString());
            sb.AppendLine();
            sb.AppendLine("[HitObjects]");

            foreach (var n in notes)
            {
                int x = (int)Math.Floor((n.Column + 0.5) * 512.0 / columns);
                x = Math.Clamp(x, 0, 511);

                long start = (long)Math.Floor(n.Start);

                if (n.End > n.Start)
                {
                    long end = (long)Math.Floor(n.End);
                    sb.Append(x).Append(",192,").Append(start).Append(",128,0,").Append(end).Append(":0:0:0:0:")
                      .AppendLine();
                }
                else
                {
                    sb.Append(x).Append(",192,").Append(start).Append(",1,0,0:0:0:0:").AppendLine();
                }
            }

            return sb.ToString();
        }

        /// <summary>连续 4 行「单键、每行只挪一列」的行占比（楼梯）。</summary>
        private static double stairRatio(List<Row> rows)
        {
            if (rows.Count < 8)
                return 0;

            int stairRows = 0;
            int direction = 0;
            int run = 1;

            for (int i = 1; i < rows.Count; i++)
            {
                if (rows[i].Columns.Count != 1 || rows[i - 1].Columns.Count != 1)
                {
                    direction = 0;
                    run = 1;
                    continue;
                }

                int d = rows[i].Columns.Min() - rows[i - 1].Columns.Min();

                if (Math.Abs(d) != 1)
                {
                    direction = 0;
                    run = 1;
                    continue;
                }

                int sign = Math.Sign(d);

                if (sign == direction)
                    run++;
                else
                {
                    direction = sign;
                    run = 2;
                }

                if (run >= 4)
                    stairRows++;
            }

            return (double)stairRows / rows.Count;
        }

        /// <summary>有一列被反复用（锚键）：最多那列占比 ÷ 平均每列占比。</summary>
        private static double anchorStrength(List<SunnyDiff.Note> notes, int columns)
        {
            if (columns <= 0 || notes.Count < 32)
                return 1;

            var counts = new int[columns];

            foreach (var n in notes)
            {
                if (n.Column >= 0 && n.Column < columns)
                    counts[n.Column]++;
            }

            double average = notes.Count / (double)columns;
            return average > 0 ? counts.Max() / average : 1;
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

        /// <summary>
        /// 标出**休息段**：难度远低于整图、持续够长（一般就是 break / breakdown）。
        ///
        /// 用户 2026-12-13：休息段可以增大说话密度、更偏日常；谱面可以没有休息段。
        /// 判据故意简单可解释，不训练模型：
        ///   • 至少 6 秒；
        ///   • 6~10 秒的短段：段星 ≤ 整图星 × 0.55 且密度 ≤ 5 键/秒；
        ///   • ≥10 秒的段：段星 ≤ 整图星 × 0.65 且密度 ≤ 6 键/秒。
        /// </summary>
        private static void markRestSegments(List<Segment> segments, double mapStar)
        {
            if (mapStar <= 0)
                return;

            foreach (var seg in segments)
            {
                if (seg.DurationSeconds < 6 || seg.Star <= 0)
                    continue;

                double ratio = seg.Star / mapStar;

                // 很短的 break（6~10 秒）只有在**明显低**且**不密**时才算；
                // 长一点的缓段用宽松一档的阈值。用户 2026-12-13：15 秒才认太长了。
                bool veryLow = ratio <= 0.55 && seg.Nps <= 5.0;
                bool longLow = seg.DurationSeconds >= 10 && ratio <= 0.65 && seg.Nps <= 6.0;

                seg.IsRest = veryLow || longLow;
            }
        }

        private static string buildShape(List<Segment> segments)
        {
            if (segments.Count == 0)
                return "";

            if (segments.Count == 1)
            {
                string demand = segments[0].IsRest ? "能喘口气" : segments[0].Demand;

                return $"整张都是{nameOf(segments[0])}，{demand}。";
            }

            static string nameOf(Segment s) => s.IsRest ? "休息段"
                : string.IsNullOrWhiteSpace(s.Pattern) ? s.PatternPlain : s.Pattern;

            var max = segments.OrderByDescending(s => s.Star).First();
            var first = segments[0];
            var last = segments[^1];

            double trend = last.Star - first.Star;
            string trendText = trend > 0.35 ? "越到后面越吃紧"
                              : trend < -0.35 ? "后面反而松一点"
                              : "难度起伏不算大";

            var sb = new StringBuilder();
            sb.Append("开头").Append(nameOf(first));

            if (max.Index == last.Index)
            {
                // 收尾就是最凶的一段：不要再在后面重复一遍「收尾…」。
                sb.Append("，").Append(last.Role).Append("（").Append(nameOf(last)).Append("）最吃力");
            }
            else if (max.Index == first.Index)
            {
                sb.Append("，最吃力的就是开头这一段");
                sb.Append("，收尾").Append(nameOf(last));
            }
            else
            {
                sb.Append("，").Append(max.Role).Append("（").Append(nameOf(max)).Append("）最吃力");
                sb.Append("，收尾").Append(nameOf(last));
            }

            sb.Append("；").Append(trendText).Append("。");
            return sb.ToString();
        }

        private static List<Segment> mergeTiny(List<Segment> segments, List<SunnyDiff.Note> allNotes, int columns,
                                               double od, double speedRate, double mapStar, double lengthFactor,
                                               string mapRcLabel)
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
                    var merged = summarize(mergedNotes, columns, od, speedRate, prev.StartMs, seg.EndMs, mapStar,
                                           lengthFactor, mapRcLabel);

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

        /// <summary>
        /// 相邻段键型相同、难度差很小、合起来不超过 45 秒 → 并成一段
        /// （ManiaLiveDan 的 mergeSimilarSegments 也是这个思路；避免同一段切被切成两截，
        /// 她会在两分钟内把同一句话说两遍）。
        /// </summary>
        private static List<Segment> mergeSimilar(List<Segment> segments, List<SunnyDiff.Note> allNotes, int columns,
                                                  double od, double speedRate, double mapStar, double lengthFactor,
                                                  string mapRcLabel)
        {
            if (segments.Count <= 1)
                return segments;

            var result = new List<Segment>();

            foreach (var seg in segments.OrderBy(s => s.StartMs))
            {
                if (result.Count > 0)
                {
                    var prev = result[^1];
                    double combined = (seg.EndMs - prev.StartMs) / 1000.0;
                    bool sameKind = prev.Family == seg.Family && prev.Sub == seg.Sub;
                    bool similarStar = Math.Abs(prev.Star - seg.Star) < 0.22;
                    bool similarShape = Math.Abs(prev.RowSize - seg.RowSize) < 0.18
                                        && Math.Abs(prev.LnCoverage - seg.LnCoverage) < 0.20;

                    if (sameKind && similarStar && similarShape && combined <= 45)
                    {
                        var mergedNotes = allNotes.Where(n => n.Start >= prev.StartMs - 1 && n.Start < seg.EndMs).ToList();
                        var merged = summarize(mergedNotes, columns, od, speedRate, prev.StartMs, seg.EndMs, mapStar,
                                               lengthFactor, mapRcLabel);

                        if (merged != null)
                        {
                            result[^1] = merged;
                            continue;
                        }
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
