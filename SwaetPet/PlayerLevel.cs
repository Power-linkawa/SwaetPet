using System;
using System.Text;

namespace SwaetPet
{
    /// <summary>
    /// 「主人自己填的水平」——以及**拿它当尺子**的判断（这张图对他难不难 / 这局打得怎么样）。
    ///
    /// 数据来源：设置面板里的两个自报项 <c>RcDan</c>（米段位）/ <c>LnDan</c>（面段位），默认「未设置」。
    /// ⚠️ 这是他**自己填的**，不是官方数据 —— 所以：
    ///   • 他问「我填的什么水平」→ 照实说（填了念填的、没填就说没填）；
    ///   • 评价打图时拿它当尺子（现在**允许**自然地说「以你 alpha 的水平…」，这是用户 2026-10-02 改的要求）；
    ///   • **绝不许**把「未设置」当填了、也不许自己换算/编造他别的水平数据。
    ///
    /// ⚠️ 用户反馈（2026-10-02）：以前这套只活在一句"内部提醒"里（<see cref="ManiaDan.ToneHint"/>），
    ///    聊天上下文里**根本没有它** —— 于是他问"我填的是什么水平"她答不出来，
    ///    打图评论里也感觉不到她拿这个当尺子（"没有以玩家填写的数据评价打图"）。
    ///    现在收成一个模块，聊天和评论两条路共用同一份措辞。
    /// </summary>
    public static class PlayerLevel
    {
        public const string unset = "未设置";

        /// <summary>他填的两项（原始字符串，可能有一项是「未设置」）。</summary>
        public readonly record struct Self(string Rc, string Ln)
        {
            public bool RcSet => isSet(Rc);
            public bool LnSet => isSet(Ln);
            public bool AnySet => RcSet || LnSet;

            /// <summary>给人看的短描述，例如「米「alpha」、面「10」」。没填的项也会写出来。</summary>
            public string Short => (RcSet ? $"米「{Rc}」" : "米没填") + "、" + (LnSet ? $"面「{Ln}」" : "面没填");
        }

        public static Self FromConfig(SwaetConfig? cfg) => new(cfg?.RcDan ?? unset, cfg?.LnDan ?? unset);

        private static bool isSet(string? tier) => !string.IsNullOrWhiteSpace(tier) && tier != unset;

        // ==================== 比较：这张图对他的水平 ====================

        /// <summary>
        /// 谱面档位 vs 他自报水平的比较结果。
        /// <c>Diff</c> 正 = 图比他水平高；<c>Verdict</c> 是人话结论；<c>Scale</c> 说明用的哪把尺子。
        /// </summary>
        public readonly record struct Compare(double Diff, string Verdict, string Scale)
        {
            // ⚠️ `default(Compare)` 里的 Verdict 是 **null**（record struct 的默认值），
            //    所以这里必须用 IsNullOrEmpty —— 用 `Verdict.Length` 会直接 NRE（踩过一次）。
            public bool Ok => double.IsFinite(Diff) && !string.IsNullOrEmpty(Verdict);
        }

        /// <summary>
        /// 比一比。规则：
        ///   • **面（LN）优先** —— 面图和米图是两把尺子，他填了面段位、而这张图算出了面档位就按面比；
        ///   • 否则按米段位比（数值优先用 Azusa 估的那个，没有就用档位名换算）；
        ///   • 档位名是 <c>&lt; …</c> / <c>&gt; …</c>（表格外）或他没填那一项 → 比不了，返回 <c>Ok = false</c>，
        ///     **不许硬猜**。
        /// </summary>
        public static Compare CompareTo(MapDifficultyReport? report, Self self)
        {
            if (report == null)
                return default;

            if (self.LnSet && !string.IsNullOrEmpty(report.LnLabel))
            {
                double map = ManiaDan.LabelToNumeric(report.LnLabel!, true);
                double me = ManiaDan.LabelToNumeric(self.Ln, true);

                if (double.IsFinite(map) && double.IsFinite(me))
                    return new Compare(map - me, verdict(map - me), "面（LN）");
            }

            if (self.RcSet && report.RcLabel.Length > 0)
            {
                double map = report.Numeric ?? ManiaDan.LabelToNumeric(report.RcLabel, false);
                double me = ManiaDan.LabelToNumeric(self.Rc, false);

                if (double.IsFinite(map) && double.IsFinite(me))
                    return new Compare(map - me, verdict(map - me), "米（RC）");
            }

            return default;
        }

        private static string verdict(double diff) =>
            diff >= 1.0 ? "偏难（对他来说越级了）"
            : diff >= 0.4 ? "稍难（比他平时打的高一点）"
            : diff <= -1.0 ? "偏简单（他平时打得动）"
            : diff <= -0.4 ? "稍简单（比他平时打的低一点）"
            : "和他平时差不多";

        /// <summary>给日志用的一行（算不出来就返回空串）。</summary>
        public static string DescribeForLog(MapDifficultyReport? report, Self self)
        {
            var cmp = CompareTo(report, self);

            if (!cmp.Ok)
                return "";

            return $"{cmp.Verdict}（差 {cmp.Diff:+0.0;-0.0;0.0} 档，按他的{cmp.Scale}段位比；"
                   + $"谱面 {report?.RcLabel}{(report?.LnLabel != null ? " / " + report.LnLabel : "")}，他 {self.Short}）";
        }

        // ==================== 打图评论的「敏感度」（按图 + 他的水平综合定）====================

        /// <summary>
        /// 这一局的评论**敏感度**（用户 2026-10-03：「断连（连击&gt;30、掉&gt;10）、准度掉（&gt;5）、miss
        /// 这些数据应该**根据图的数据和玩家的水平综合决定**」）。
        ///
        /// 以前是三个写死的常数（连击 &gt; 30、掉 &gt; 10、准度掉 &gt; 5）——
        /// 结果**简单图**上他随手掉 8 连就被念一顿，**难图**上他掉 20 连却不吭声，两边都别扭。
        /// 现在按 <see cref="CompareTo"/> 的档位差（正 = 图比他水平高）分三档：
        ///   • 图**明显低于**他的水平（≤ −2 档）→ **严格**：这种图他本来就该稳，松一点都值得说；
        ///   • 差不多（−2 ~ 2 档）→ **正常**；
        ///   • 图**高于**他的水平（≥ 2 档）→ **宽松**：断连掉准度是意料之中，只有在他本来打得很好时
        ///     那一下才值得提。
        /// 比不了（他没填水平 / 难度没算出来）→ 走**正常**档（保守，不装懂）。
        /// </summary>
        public readonly record struct Sensitivity(
            int MinCombo,        // 断连 / miss 之前，至少要打到过多少连
            int MinBreak,        // 断连掉了多少连才算"较大变化"
            double MinAccDrop,   // 准度掉了多少才算
            double MinAccBefore, // 掉之前准度要低于这个数（本来就不准的就不用念叨了）
            string Why)
        {
            public bool Ok => MinCombo > 0;
        }

        /// <summary>
        /// **过段的准度线**（用户 2026-10-03：「reform dan 过段标准是 acc 96%，ln dan 过段 acc 要求 97%，
        /// 很严格，所以应该分更多档来定」）。
        ///
        /// 这两条线是判"准度还能不能看"的**硬标准**，所以敏感度里的准度门槛就以它为锚点，
        /// 而不是我之前拍脑袋的 99.9 / 99.5 / 99.0。
        /// </summary>
        public const double RcPassAcc = 96.0;

        /// <inheritdoc cref="RcPassAcc"/>
        public const double LnPassAcc = 97.0;

        /// <summary>
        /// 这张图按哪条过段线看（用户 2026-10-04：「可以根据 **rework 之后图的米面比例**来定夺准度线」）。
        ///
        /// 不再是"LN 图就 97、米图就 96"的一刀切，而是按**长条占比**在两条线之间插值：
        ///   `过段线 = 96 + (97 − 96) × 长条占比`  → 纯米图 96.0、纯面图 97.0、各一半 96.5。
        /// 长条占比取 <see cref="MapDifficultyReport.SunnyLnRatio"/>（卡片上那个 LN%，
        /// 是**按 mod 算过的**，所以 DT/HR 下的比例也会跟着变）；
        /// 它读不到时退回 <see cref="MapDifficultyReport.LnPartsRatio"/>（LN 段占比）；
        /// 两个都没有、或者报告是 null → 中间值 96.5。
        /// </summary>
        public static double PassAccFor(MapDifficultyReport? report)
        {
            if (report == null)
                return (RcPassAcc + LnPassAcc) / 2;

            double lnRatio = report.SunnyLnRatio;

            if (!double.IsFinite(lnRatio) || lnRatio <= 0)
                lnRatio = report.LnPartsRatio ?? 0;

            if (!double.IsFinite(lnRatio) || lnRatio < 0)
                lnRatio = 0;

            if (lnRatio > 1)
                lnRatio = 1;

            // 一点米面都没有的图（lnRatio = 0）→ 96；全是长条（= 1）→ 97
            return RcPassAcc + (LnPassAcc - RcPassAcc) * lnRatio;
        }

        /// <summary>按"图 vs 他水平"的档位差给出敏感度（<paramref name="ok"/> = 比得了吗）。</summary>
        public static Sensitivity FromDiff(double diff, bool ok, string why, double passAcc = RcPassAcc)
        {
            // 比不了（没填水平 / 难度没算出来）→ **正常档**（保守，不装懂）
            if (!ok)
                return new Sensitivity(60, 15, 3.5, passAcc + 2.5, $"{why} → 正常档（过段线 {passAcc:F0}%）");

            // ★ 用户要求「分更多档」：把档位差切成 −3 … +3 共 **7 档**（以前只有严格/正常/宽松三档）。
            //   负数 = 图比他简单（他本来就该稳 → 门槛低、更严格）。
            int level = (int)Math.Round(Math.Clamp(diff, -3, 3));

            (int Combo, int BreakSize, double AccDrop, double Margin) row = level switch
            {
                <= -3 => (12, 6, 1.5, 4.0),
                -2 => (20, 8, 2.0, 3.5),
                -1 => (35, 11, 2.5, 3.0),
                0 => (60, 15, 3.5, 2.5),
                1 => (90, 20, 4.0, 2.0),
                2 => (130, 26, 5.0, 1.5),
                _ => (180, 34, 6.0, 1.0),
            };

            string tier = level <= -2 ? "严格" : level >= 2 ? "宽松" : "正常";

            // 准度门槛以**过段线**为锚：`过段线 + margin` 之上不用念叨，掉下去了才值得说。
            return new Sensitivity(row.Combo, row.BreakSize, row.AccDrop, passAcc + row.Margin,
                                   $"{why}；过段线 {passAcc:F0}% → {tier}档（{level:+0;-0;0} 级）");
        }

        /// <summary>给某一局算敏感度（在 <see cref="GameplayWatcher"/> 里每局算一次）。</summary>
        public static Sensitivity SensitivityFor(MapDifficultyReport? report, Self self)
        {
            var cmp = CompareTo(report, self);

            string why = cmp.Ok
                ? $"这张图对他{cmp.Verdict}（差 {cmp.Diff:+0.0;-0.0;0.0} 档）"
                : "没填水平 / 难度没算出来";

            return FromDiff(cmp.Diff, cmp.Ok, why, PassAccFor(report));
        }

        // ==================== 聊天：他填了什么 + 这张图对他怎么样 ====================

        /// <summary>
        /// 给**聊天**用的一段。没填也要写清楚「没填」——否则她会编一个。
        /// </summary>
        public static string DescribeForChat(MapDifficultyReport? report, Self self)
        {
            var sb = new StringBuilder();

            sb.Append("【主人自己填的水平（设置里的「米段位 / 面段位」，**他自己填的，不是官方数据**）】");
            sb.Append(self.Short).Append("。\n");

            var cmp = CompareTo(report, self);

            if (cmp.Ok)
            {
                sb.Append($"（拿它当尺子：现在这张图对他 **{cmp.Verdict}**，"
                          + $"相差 {cmp.Diff:+0.0;-0.0;0.0} 档（按他的{cmp.Scale}段位比）。\n");
            }
            else if (report != null)
            {
                sb.Append("（现在这张图的档位没算出来，或者他填的那项对不上这张图的类型 —— "
                          + "那就**别比较**，也**不许自己估**。\n");
            }

            sb.Append("他问起「我填的什么水平 / 我什么水平」就照实说 —— **两项都要念**"
                      + "（米段位和面段位，填了什么念什么、没填的那项就说没填，别只念一项）；"
                      + "评价他打图时可以拿它当尺子，也可以自然地说出他的水平（例如「以你 alpha 的水平…」）。"
                      + "⚠️ **不许**把「没填」说成填了、**不许**自己换算档位差、**不许**编他别的水平数据"
                      + "（pp / 排名 / 段位进步这类上面没给的一律不许提），也别把这段当报表念。）");

            return sb.ToString();
        }

        // ==================== 判断题：「我能不能打」 ====================

        /// <summary>
        /// 他问**判断题**（「这图我能不能打 / 打得了吗」）时，**代码**给出的确定性回答。
        ///
        /// 用户 2026-10-03 反馈（截图）：问「我能不能打」，她**无脑念一遍 rework 数据**（截图原文
        /// 「…rework 4.036，米档 Reform 3 high，面档 LN 5 mid，长条 27.7%，键型 LN 加 tech。」）——
        /// 那是**答非所问**：他要的是判断。所以模型答砸时由这里给判断：
        /// 依据只有两样 —— **他自报的水平** + **这张图的 rework 难度**（绝不用官方星数，见踩坑 91/116）。
        /// </summary>
        public static string? AnswerJudgement(MapDifficultyReport? report, Self self)
        {
            if (report == null)
                return "（凑近屏幕）这张图我这边还没算出难度，我可不敢替你判断能不能打……等算出来我再说。";

            var cmp = CompareTo(report, self);

            if (!cmp.Ok)
                return "（凑近屏幕）你填的水平对不上这张图（或者没填），我不敢替你决定能不能打 —— "
                       + "先打一把试试，掉得厉害就换一张。";

            string mine = cmp.Scale.StartsWith("面") ? self.Ln : self.Rc;

            string rel =
                cmp.Diff >= 1.0 ? "比你水平高一档以上"
                : cmp.Diff >= 0.4 ? "比你水平高一点"
                : cmp.Diff <= -1.0 ? "比你水平低一档以上"
                : cmp.Diff <= -0.4 ? "比你水平低一点"
                : "正对你水平";

            string advice =
                cmp.Diff >= 1.0 ? "打是能打，但别指望稳 —— 想试就上，崩了随时退。"
                : cmp.Diff >= 0.4 ? "可以打，注意别掉 acc。"
                : cmp.Diff <= -1.0 ? "随便打，当热身都行。"
                : cmp.Diff <= -0.4 ? "你这水平打它没问题。"
                : "打就是了。";

            return $"（凑近屏幕）rework 难度 {report.SunnyStar:F3}，按你填的{cmp.Scale}水平「{mine}」算，"
                   + $"这张图{rel} —— {advice}";
        }

        // ==================== 评论：这局成绩在他水平里算什么 ====================

        /// <summary>
        /// 给**打图评论**（开局/连击/断连/掉准度/miss/残血/结算都用）的一段。
        ///
        /// ★ 用户 2026-10-03 要求：「她对用户打图的评价应该取决于**当前图的 rework 难度**，而不是星数」。
        ///   所以这段现在**永远**先把这张图的 rework 难度（+米/面档位）当**唯一的难度基准**摆出来，
        ///   并写死「不许拿官方星数当难度基准」（两个刻度不一样，见 <see cref="ManiaDan.Classify"/> 的注释）。
        ///   他没填水平、或者他填的档位对不上这张图时，就只按 rework 难度说事，**不许自己估**。
        ///
        /// <paramref name="report"/> 为 null（这张图的 rework 难度还没算出来）时，只给这条规矩、
        /// 不给任何难度数字 —— 宁可不说，也不许编。
        /// </summary>
        public static string DescribeForComment(MapDifficultyReport? report, Self self, double acc, int miss, int combo, bool finished)
        {
            var sb = new StringBuilder();

            sb.Append("\n（⚠️ 判断他这局打得好不好、这张图难不难，**难度基准只有这一个**：");

            if (report != null)
            {
                sb.Append($"这张图的 **rework 难度 {report.SunnyStar:F3}**（米档位「{report.RcLabel}」");

                if (report.LnLabel != null)
                    sb.Append($"，面档位「{report.LnLabel}」");

                sb.Append("）");
            }
            else
            {
                sb.Append("这张图的 **rework 难度我这边还没算出来**");
            }

            sb.Append("。**不许**拿官方星数（上面图那行里的 `x.xx★`）当难度基准 —— 它是另一套刻度，"
                      + "和 rework 难度不是一回事，也不许拿它去推这个数。这个数是你心里的尺子，"
                      + "**句子里别念出来**（他问起难度才报）。");

            var cmp = CompareTo(report, self);

            if (cmp.Ok)
            {
                sb.Append($"\n他自报的水平：{self.Short}；这张图对他 **{cmp.Verdict}**"
                          + $"（相差 {cmp.Diff:+0.0;-0.0;0.0} 档，按他的{cmp.Scale}段位比）。");

                string judge = judgeRun(cmp, acc, miss);

                // ⚠️ **刚开始打**时报"这一局"就出怪事了（用户 2026-10-03 图一）：
                //    开局那一刻 `ScoreProcessor` 给的准度是 **100%**、连击 0、miss 0 →
                //    她照着念就是「准度满分一个 miss 都没有，结果连击是 0，你是不是开头就松手了？」
                //    —— 明明才刚开始。**没有真打过（没连击 / 没 miss / 准度没掉）就不报"这一局"**。
                bool hasRun = combo > 0 || miss > 0 || (acc > 0 && acc < 99.99);

                if (hasRun && judge.Length > 0)
                {
                    // ★ 2026-11-21：只给结论，不把 acc / 连 / miss 再抄一遍 ——
                    //   BuildScene 里已经给过一次，这里重复等于教她照着念。
                    sb.Append($"他这局" + (finished ? "最终" : "目前") + $"的判断：{judge}。");
                }

                sb.Append("⚠️ 你可以自然地说「这张图越级了 / 这把你打崩了」这类判断"
                          + "（这是他同意知道的），但**只许用这一行里的数据**："
                          + "不许自己换算档位差、不许编他别的水平/成绩/进步；"
                          + "**不许说「你该收 / 你能收 / 平时该收 / 本来该收」及其任何变体**；"
                          + "也不许把这段当报表念，出口最多一个数。）");
                sb.Append("\n（⚠️ 说**事实**，不用比喻、不当教练：手慢了就说手慢了，按早了就说按早了；"
                          + "不许用「连得挺顺 / 跟节拍 / 手散了 / 白攒了 / 没热开」这类说法。"
                          + "一句话只留**一个主要信息 + 你的态度**，其余都别说。）");

                // ★ 2026-12-12：他还坐着冷板凳时，就算这张图低于他的水平，也不许拿水平压他
                string warmGuard = SwaetWarmup.LevelGuard();

                if (warmGuard.Length > 0)
                    sb.Append('\n').Append(warmGuard);
            }
            else
            {
                sb.Append("他自报的水平这一项对不上这张图（或者他压根没填）→ "
                          + "**那就别比较、别自己估**，只按上面那个 rework 难度说事。）");
            }

            return sb.ToString();
        }

        /// <summary>
        /// 这局成绩在他水平里的结论 —— 只做**能从数据推出来**的判断，
        /// 不许出现"感觉""大概"这类要她自由发挥的说法。
        /// </summary>
        private static string judgeRun(Compare cmp, double acc, int miss)
        {
            if (acc <= 0)
                return "";

            if (cmp.Diff >= 1.0)
            {
                if (acc >= 95)
                    return "这张图越级了还能打这么稳，**夸**（语气软一点）";

                if (acc >= 90)
                    return "这张图本来就偏越级，打成这样正常（别挑刺）";

                return "这张图对他偏难，**别挑刺**（多给台阶）";
            }

            if (cmp.Diff <= -1.0)
            {
                if (acc >= 99 && miss == 0)
                    return "这张图对他来说不算难，这成绩正常（淡淡夸一句就够，别大惊小怪）";

                if (acc >= 97)
                    return "这张图不算难，打成这样一般（可以要求高点）";

                return "这张图不算难还打成这样，比他平时差（可以损两句）";
            }

            if (acc >= 97)
                return "**打得不错**（可以夸）";

            if (acc >= 93)
                return "**一般**（别夸太满）";

            return "**没打好**（可以说两句，但别上纲上线）";
        }
    }
}
