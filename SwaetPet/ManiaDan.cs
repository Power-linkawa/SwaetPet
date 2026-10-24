using System;
using System.Collections.Generic;

namespace SwaetPet
{
    /// <summary>
    /// 「难度 ↔ 段位」对照表 + 查表逻辑。
    ///
    /// ⚠️ 数据**不是我自己编的**：来自 tosu 计数器插件 ManiaMapAnalyser by Leo_Black ——
    ///     static/ManiaMapAnalyser.by.Leo_Black/js/estimator/intervals/4k-rc-ext.js
    ///     static/ManiaMapAnalyser.by.Leo_Black/js/estimator/intervals/4k-ln-ext.js
    ///     以及 estimator/rcDifficultyFormat.js（数值 ↔ 档位名的换算，本文件后半段照搬）
    ///   每行是 [难度下界, 上界, "段位名"]。
    ///
    /// 🔴 **第一列的难度值不是 osu! 星级！**（2026-10-02 用户纠正 + 实测确认）
    ///    它是 **rework 难度**（sunny / daniel / azusa / roxy 那套算法算出来的值），
    ///    两个刻度完全不对等：用户截图那张图官方 **2.84★**，插件给的是 **3.71 / Reform 3 low**。
    ///    第一版我拿 osu! 星数直接查表 —— 错的，所以查表的入口
    ///    <see cref="Classify"/> 现在把参数名改成 difficulty 并且写死了这句警告。
    /// </summary>
    public static class ManiaDan
    {
        /// <summary>4K 米（rice / reform）区间表。</summary>
        private static readonly (double Min, double Max, string Label)[] rc_table =
        {
            (1.502f, 1.631f, "Intro 1 low"),
            (1.631f, 1.76f, "Intro 1 mid/low"),
            (1.76f, 1.89f, "Intro 1 mid"),
            (1.89f, 2.019f, "Intro 1 mid/high"),
            (2.019f, 2.148f, "Intro 1 high"),
            (2.148f, 2.278f, "Intro 2 low"),
            (2.278f, 2.407f, "Intro 2 mid/low"),
            (2.407f, 2.502f, "Intro 2 mid"),
            (2.502f, 2.56f, "Intro 2 mid/high"),
            (2.56f, 2.619f, "Intro 2 high"),
            (2.619f, 2.679f, "Intro 3 low"),
            (2.679f, 2.737f, "Intro 3 mid/low"),
            (2.737f, 2.821f, "Intro 3 mid"),
            (2.821f, 2.929f, "Intro 3 mid/high"),
            (2.929f, 3.037f, "Intro 3 high"),
            (3.037f, 3.145f, "Reform 1 low"),
            (3.145f, 3.253f, "Reform 1 mid/low"),
            (3.253f, 3.346f, "Reform 1 mid"),
            (3.346f, 3.424f, "Reform 1 mid/high"),
            (3.424f, 3.503f, "Reform 1 high"),
            (3.503f, 3.581f, "Reform 2 low"),
            (3.581f, 3.659f, "Reform 2 mid/low"),
            (3.659f, 3.701f, "Reform 2 mid"),
            (3.701f, 3.708f, "Reform 2 mid/high"),
            (3.708f, 3.714f, "Reform 2 high"),
            (3.714f, 3.72f, "Reform 3 low"),
            (3.72f, 3.727f, "Reform 3 mid/low"),
            (3.727f, 3.81f, "Reform 3 mid"),
            (3.81f, 3.97f, "Reform 3 mid/high"),
            (3.97f, 4.13f, "Reform 3 high"),
            (4.13f, 4.29f, "Reform 4 low"),
            (4.29f, 4.45f, "Reform 4 mid/low"),
            (4.45f, 4.569f, "Reform 4 mid"),
            (4.569f, 4.648f, "Reform 4 mid/high"),
            (4.648f, 4.726f, "Reform 4 high"),
            (4.726f, 4.804f, "Reform 5 low"),
            (4.804f, 4.883f, "Reform 5 mid/low"),
            (4.883f, 4.972f, "Reform 5 mid"),
            (4.972f, 5.072f, "Reform 5 mid/high"),
            (5.072f, 5.173f, "Reform 5 high"),
            (5.173f, 5.273f, "Reform 6 low"),
            (5.273f, 5.373f, "Reform 6 mid/low"),
            (5.373f, 5.441f, "Reform 6 mid"),
            (5.441f, 5.476f, "Reform 6 mid/high"),
            (5.476f, 5.511f, "Reform 6 high"),
            (5.511f, 5.547f, "Reform 7 low"),
            (5.547f, 5.582f, "Reform 7 mid/low"),
            (5.582f, 5.646f, "Reform 7 mid"),
            (5.646f, 5.738f, "Reform 7 mid/high"),
            (5.738f, 5.829f, "Reform 7 high"),
            (5.829f, 5.921f, "Reform 8 low"),
            (5.921f, 6.013f, "Reform 8 mid/low"),
            (6.013f, 6.069f, "Reform 8 mid"),
            (6.069f, 6.09f, "Reform 8 mid/high"),
            (6.09f, 6.11f, "Reform 8 high"),
            (6.11f, 6.13f, "Reform 9 low"),
            (6.13f, 6.151f, "Reform 9 mid/low"),
            (6.151f, 6.205f, "Reform 9 mid"),
            (6.205f, 6.294f, "Reform 9 mid/high"),
            (6.294f, 6.382f, "Reform 9 high"),
            (6.382f, 6.471f, "Reform 10 low"),
            (6.471f, 6.56f, "Reform 10 mid/low"),
            (6.56f, 6.616f, "Reform 10 mid"),
            (6.616f, 6.641f, "Reform 10 mid/high"),
            (6.641f, 6.666f, "Reform 10 high"),
            (6.666f, 6.691f, "Alpha low"),
            (6.691f, 6.716f, "Alpha mid/low"),
            (6.716f, 6.773f, "Alpha mid"),
            (6.773f, 6.86f, "Alpha mid/high"),
            (6.86f, 6.947f, "Alpha high"),
            (6.947f, 7.034f, "Beta low"),
            (7.034f, 7.121f, "Beta mid/low"),
            (7.121f, 7.214f, "Beta mid"),
            (7.214f, 7.312f, "Beta mid/high"),
            (7.312f, 7.41f, "Beta high"),
            (7.41f, 7.509f, "Gamma low"),
            (7.509f, 7.607f, "Gamma mid/low"),
            (7.607f, 7.705f, "Gamma mid"),
            (7.705f, 7.803f, "Gamma mid/high"),
            (7.803f, 7.901f, "Gamma high"),
            (7.901f, 8f, "Delta low"),
            (8f, 8.098f, "Delta mid/low"),
            (8.098f, 8.244f, "Delta mid"),
            (8.244f, 8.438f, "Delta mid/high"),
            (8.438f, 8.631f, "Delta high"),
            (8.631f, 8.825f, "Epsilon low"),
            (8.825f, 9.019f, "Epsilon mid/low"),
            (9.019f, 9.172f, "Epsilon mid"),
            (9.172f, 9.285f, "Epsilon mid/high"),
            (9.285f, 9.398f, "Epsilon high"),
            (9.398f, 9.511f, "Emik Zeta low"),
            (9.511f, 9.624f, "Emik Zeta mid/low"),
            (9.624f, 9.742f, "Emik Zeta mid"),
            (9.742f, 9.867f, "Emik Zeta mid/high"),
            (9.867f, 9.991f, "Emik Zeta high"),
            (9.991f, 10.116f, "Thaumiel Eta low"),
            (10.116f, 10.241f, "Thaumiel Eta mid/low"),
            (10.241f, 10.358f, "Thaumiel Eta mid"),
            (10.358f, 10.468f, "Thaumiel Eta mid/high"),
            (10.468f, 10.578f, "Thaumiel Eta high"),
            (10.578f, 10.689f, "CloverWisp Theta low"),
            (10.689f, 10.799f, "CloverWisp Theta mid/low"),
            (10.799f, 10.909f, "CloverWisp Theta mid"),
            (10.909f, 11.019f, "CloverWisp Theta mid/high"),
            (11.019f, 11.129f, "CloverWisp Theta high"),
            (11.129f, 11.544f, "Iota low"),
            (11.544f, 11.7373f, "Iota mid/low"),
            (11.7373f, 11.919f, "Iota mid"),
            (11.919f, 12.0888f, "Iota mid/high"),
            (12.0888f, 12.2586f, "Iota high"),
            (12.2586f, 12.4285f, "Kappa low"),
            (12.4285f, 12.5983f, "Kappa mid/low"),
            (12.5983f, 12.7319f, "Kappa mid"),
            (12.7319f, 12.8291f, "Kappa mid/high"),
            (12.8291f, 12.9264f, "Kappa high"),
            (12.9264f, 13.0236f, "Lambda low"),
            (13.0236f, 13.1209f, "Lambda mid/low"),
            (13.1209f, 13.2368f, "Lambda mid"),
            (13.2368f, 13.3715f, "Lambda mid/high"),
            (13.3715f, 13.5061f, "Lambda high"),
            (13.5061f, 13.6407f, "Mu low"),
            (13.6407f, 13.7754f, "Mu mid/low"),
            (13.7754f, 13.952f, "Mu mid"),
            (13.952f, 14.1707f, "Mu mid/high"),
            (14.1707f, 14.3894f, "Mu high"),
            (14.3894f, 14.6081f, "Nu low"),
            (14.6081f, 14.8268f, "Nu mid/low"),
            (14.8268f, 15.1225f, "Nu mid"),
            (15.1225f, 15.4952f, "Nu mid/high"),
            (15.4952f, 15.8678f, "Nu high"),
            (15.8678f, 16.2405f, "Xi low"),
            (16.2405f, 16.6132f, "Xi mid/low"),
            (16.6132f, 16.837f, "Xi mid"),
            (16.837f, 16.9121f, "Xi mid/high"),
            (16.9121f, 16.9871f, "Xi high"),
            (16.9871f, 17.0621f, "Omicron low"),
            (17.0621f, 17.1371f, "Omicron mid/low"),
            (17.1371f, 17.5279f, "Omicron mid"),
            (17.5279f, 18.2344f, "Omicron mid/high"),
            (18.2344f, 18.941f, "Omicron high"),
            (18.941f, 19.6475f, "Pi low"),
            (19.6475f, 20.3541f, "Pi mid/low"),
            (20.3541f, 21.0125f, "Pi mid"),
            (21.0125f, 21.6229f, "Pi mid/high"),
            (21.6229f, 22.2332f, "Pi high"),
            (22.2332f, 22.8436f, "Rho low"),
            (22.8436f, 23.4539f, "Rho mid/low"),
            (23.4539f, 24.0643f, "Rho mid"),
            (24.0643f, 24.6747f, "Rho mid/high"),
            (24.6747f, 25.285f, "Rho high"),
        };

        /// <summary>4K LN（面）区间表。</summary>
        private static readonly (double Min, double Max, string Label)[] ln_table =
        {
            (4.832f, 4.898f, "LN 5 mid"),
            (4.898f, 4.963f, "LN 5 mid/high"),
            (4.963f, 5.095f, "LN 5 high"),
            (5.095f, 5.143f, "LN 6 low"),
            (5.143f, 5.16f, "LN 6 mid/low"),
            (5.16f, 5.213f, "LN 6 mid"),
            (5.213f, 5.264f, "LN 6 mid/high"),
            (5.264f, 5.314f, "LN 6 high"),
            (5.314f, 5.446f, "LN 7 low"),
            (5.446f, 5.521f, "LN 7 mid/low"),
            (5.521f, 5.577f, "LN 7 mid"),
            (5.577f, 5.631f, "LN 7 mid/high"),
            (5.631f, 5.686f, "LN 7 high"),
            (5.686f, 5.74f, "LN 8 low"),
            (5.74f, 5.794f, "LN 8 mid/low"),
            (5.794f, 5.853f, "LN 8 mid"),
            (5.853f, 5.917f, "LN 8 mid/high"),
            (5.917f, 5.981f, "LN 8 high"),
            (5.981f, 6.044f, "LN 9 low"),
            (6.044f, 6.108f, "LN 9 mid/low"),
            (6.108f, 6.175f, "LN 9 mid"),
            (6.175f, 6.246f, "LN 9 mid/high"),
            (6.246f, 6.318f, "LN 9 high"),
            (6.318f, 6.389f, "LN 10 low"),
            (6.389f, 6.461f, "LN 10 mid/low"),
            (6.461f, 6.534f, "LN 10 mid"),
            (6.534f, 6.611f, "LN 10 mid/high"),
            (6.611f, 6.687f, "LN 10 high"),
            (6.687f, 6.763f, "LN 11 low"),
            (6.763f, 6.839f, "LN 11 mid/low"),
            (6.839f, 6.898f, "LN 11 mid"),
            (6.898f, 6.92f, "LN 11 mid/high"),
            (6.92f, 6.941f, "LN 11 high"),
            (6.941f, 7.023f, "LN 12 low"),
            (7.023f, 7.068f, "LN 12 mid/low"),
            (7.068f, 7.136f, "LN 12 mid"),
            (7.136f, 7.225f, "LN 12 mid/high"),
            (7.225f, 7.313f, "LN 12 high"),
            (7.313f, 7.401f, "LN 13 low"),
            (7.401f, 7.49f, "LN 13 mid/low"),
            (7.49f, 7.578f, "LN 13 mid"),
            (7.578f, 7.665f, "LN 13 mid/high"),
            (7.665f, 7.753f, "LN 13 high"),
            (7.753f, 7.841f, "LN 14 low"),
            (7.841f, 7.929f, "LN 14 mid/low"),
            (7.929f, 8.013f, "LN 14 mid"),
            (8.013f, 8.093f, "LN 14 mid/high"),
            (8.093f, 8.173f, "LN 14 high"),
            (8.173f, 8.253f, "LN 15 low"),
            (8.253f, 8.333f, "LN 15 mid/low"),
            (8.333f, 8.389f, "LN 15 mid"),
            (8.389f, 8.428f, "LN 15 mid/high"),
            (8.428f, 8.47f, "LN 15 high"),
            (8.47f, 8.509f, "Hypersovae LN 16 low"),
            (8.509f, 8.548f, "Hypersovae LN 16 mid/low"),
            (8.548f, 8.586f, "Hypersovae LN 16 mid"),
            (8.586f, 8.635f, "Hypersovae LN 16 mid/high"),
            (8.635f, 8.908f, "Hypersovae LN 16 high"),
            (8.908f, 9.044f, "Lnlism LN 17 low"),
            (9.044f, 9.18f, "Lnlism LN 17 mid/low"),
            (9.18f, 9.2059f, "Lnlism LN 17 mid"),
            (9.2059f, 9.2546f, "Lnlism LN 17 mid/high"),
            (9.2546f, 9.3034f, "Lnlism LN 17 high"),
            (9.3034f, 9.3522f, "LN 18 low"),
            (9.3522f, 9.401f, "LN 18 mid/low"),
            (9.401f, 9.486f, "LN 18 mid"),
            (9.486f, 9.6074f, "LN 18 mid/high"),
            (9.6074f, 9.7287f, "LN 18 high"),
            (9.7287f, 9.85f, "LN 19 low"),
            (9.85f, 9.9713f, "LN 19 mid/low"),
            (9.9713f, 10.0612f, "LN 19 mid"),
            (10.0612f, 10.1196f, "LN 19 mid/high"),
            (10.1196f, 10.178f, "LN 19 high"),
            (10.178f, 10.2364f, "LN 20 low"),
            (10.2364f, 10.2949f, "LN 20 mid/low"),
            (10.2949f, 10.3533f, "LN 20 mid"),
            (10.3533f, 10.4117f, "LN 20 mid/high"),
            (10.4117f, 10.4702f, "LN 20 high"),
        };

        private static (double Min, double Max, string Label)[] TableOf(bool lnChart) => lnChart ? ln_table : rc_table;

        /// <summary>
        /// 查表：**rework 难度** → 段位名（查不到返回空串）。
        ///
        /// 🔴 <paramref name="difficulty"/> **不是 osu! 星级**！它是 rework 算法
        ///    （sunny / daniel / azusa / roxy…）算出来的那个难度值 —— 这两个刻度**完全不对等**：
        ///    用户截图那张图官方 **2.84★**，插件给的是 **3.71**（差 0.87）。
        ///    第一版我直接喂 osu! 星数，是错的（2026-10-02 用户纠正）。
        /// </summary>
        public static string Classify(bool lnChart, double difficulty)
        {
            var table = TableOf(lnChart);

            if (table.Length == 0)
                return "";

            foreach (var row in table)
            {
                if (difficulty >= row.Min - 0.0005 && difficulty < row.Max + 0.0005)
                    return row.Label;
            }

            // 超出表范围时用它自己的写法（intervalLookup 就是这么返回的）：
            //   低于最低档 → "< LN 5 mid"；高于最高档 → "> xxx high"
            // ⚠️ 以前我返回「低于表内最低档」这种自造词 —— 用户看到会以为是出错，
            //    而 "< LN 5 mid" 才是它表里真正的说法（意思是「比 LN 5 还低」）。
            if (difficulty < table[0].Min)
                return $"< {table[0].Label}";

            return $"> {table[table.Length - 1].Label}";
        }

        // ==================== 档位 ↔ 数值（照搬 rcDifficultyFormat.js）====================

        /// <summary>希腊档位（>= 11 档）的名字，顺序和它文件里一模一样。</summary>
        private static readonly string[] greek_by_index =
        {
            "Alpha", "Beta", "Gamma", "Delta", "Epsilon",
            "Emik Zeta", "Thaumiel Eta", "CloverWisp Theta", "Iota", "Kappa",
        };

        /// <summary>五个小档位与「整档中心」的偏移（照搬 RC_TIER_CANDIDATES）。</summary>
        private static readonly (string Suffix, double Offset)[] tier_candidates =
        {
            ("low", -0.4), ("mid/low", -0.2), ("mid", 0.0), ("mid/high", 0.2), ("high", 0.4),
        };

        private static readonly Dictionary<string, int> greek_base_map = new(StringComparer.OrdinalIgnoreCase)
        {
            ["alpha"] = 11, ["beta"] = 12, ["gamma"] = 13, ["delta"] = 14, ["epsilon"] = 15,
            ["zeta"] = 16, ["eta"] = 17, ["theta"] = 18, ["iota"] = 19, ["kappa"] = 20,
        };

        /// <summary>数值 → 「Reform 3 low」这种标签（照搬 numericToRcLabel）。</summary>
        public static string NumericToRcLabel(double numeric)
        {
            if (!double.IsFinite(numeric))
                return "Invalid";

            double clamped = Math.Clamp(numeric, -2.4, 20.4);
            int bestBase = 0;
            string bestSuffix = "mid";
            double bestDistance = double.MaxValue;

            for (int b = -2; b <= 20; b++)
            {
                foreach (var tier in tier_candidates)
                {
                    double distance = Math.Abs(clamped - (b + tier.Offset));

                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        bestBase = b;
                        bestSuffix = tier.Suffix;
                    }
                }
            }

            return $"{formatRcBaseLabel(bestBase)} {bestSuffix}";
        }

        private static string formatRcBaseLabel(int baseLevel)
        {
            if (baseLevel <= 0)
                return $"Intro {Math.Clamp(baseLevel + 3, 1, 3)}";

            if (baseLevel <= 10)
                return $"Reform {baseLevel}";

            return greek_by_index[Math.Clamp(baseLevel - 11, 0, greek_by_index.Length - 1)];
        }

        /// <summary>
        /// 「Reform 10」这种档位名 → 表里的**数值区间中点**（≈6.52）。
        ///
        /// 用途：他让你推荐「rf10 的图」时，得把档位换成**星数窗口**才能去谱库里筛。
        /// ⚠️ 这只是"粗筛"用的近似值 —— 真报告里绝不许把星数说成 rework 档位。
        /// </summary>
        public static double RcNumericOf(string? label) => numericOf(rc_table, label);

        /// <inheritdoc cref="RcNumericOf"/>
        public static double LnNumericOf(string? label) => numericOf(ln_table, label);

        private static double numericOf((double Min, double Max, string Label)[] table, string? label)
        {
            if (string.IsNullOrWhiteSpace(label))
                return double.NaN;

            string want = label.Trim().ToLowerInvariant();
            double sum = 0;
            int count = 0;

            foreach (var row in table)
            {
                string l = row.Label.ToLowerInvariant();

                if (l == want || l.StartsWith(want + " ", StringComparison.Ordinal))
                {
                    sum += (row.Min + row.Max) / 2;
                    count++;
                }
            }

            return count > 0 ? sum / count : double.NaN;
        }

        /// <summary>
        /// 标签（或玩家自己填的档位）→ 数值；认不出来返回 NaN。
        ///
        /// RC 部分照搬 <c>rcLabelToNumeric</c>（Intro / Reform / 希腊 / 纯数字）；
        /// LN 部分**是我按同一套格式反推的**（它那边只有查表、没有反解）——
        /// 写法是「LN N 小档」，小档偏移和 RC 一样（low -0.4 … high +0.4）。
        /// 反正比较只需要**单调**：谁大谁难。
        /// </summary>
        public static double LabelToNumeric(string? label, bool lnChart)
        {
            if (string.IsNullOrWhiteSpace(label) || label == "未设置")
                return double.NaN;

            string primary = label.Split("||")[0].Replace("  ", " ").Trim();
            string lower = primary.ToLowerInvariant();

            if (primary.Length == 0)
                return double.NaN;

            double? baseLevel = null;

            if (lnChart)
            {
                var ln = System.Text.RegularExpressions.Regex.Match(lower, @"\bln\s*(\d+(?:\.\d+)?)\b");

                if (ln.Success)
                    baseLevel = double.Parse(ln.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            }
            else
            {
                var intro = System.Text.RegularExpressions.Regex.Match(lower, @"\bintro\s*([123])\b");

                if (intro.Success)
                    baseLevel = double.Parse(intro.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) - 3;
            }

            if (baseLevel == null && !lnChart)
            {
                var numbered = System.Text.RegularExpressions.Regex.Match(lower, @"\b(?:reform|rework|regular)\s*(-?\d+(?:\.\d+)?)\b");

                if (numbered.Success)
                    baseLevel = double.Parse(numbered.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            }

            if (baseLevel == null && !lnChart)
            {
                if (lower.Contains("finish") || lower.Contains("stellium"))
                    baseLevel = 10;
            }

            if (baseLevel == null && !lnChart)
            {
                foreach (var pair in greek_base_map)
                {
                    if (System.Text.RegularExpressions.Regex.IsMatch(lower, $@"\b{pair.Key}\b"))
                    {
                        baseLevel = pair.Value;
                        break;
                    }
                }
            }

            if (baseLevel == null)
            {
                // 兜底：抓一个纯数字（玩家填的「3」「5」走这里）
                var plain = System.Text.RegularExpressions.Regex.Match(lower, @"(^|\s)(-?\d+(?:\.\d+)?)(\s|$)");

                if (plain.Success)
                    baseLevel = double.Parse(plain.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            }

            if (baseLevel == null || !double.IsFinite(baseLevel.Value))
                return double.NaN;

            return baseLevel.Value + parseTierAdjustment(lower);
        }

        /// <summary>小档位（low / mid/low / mid / mid/high / high）→ 偏移（照搬 parseTierAdjustment）。</summary>
        private static double parseTierAdjustment(string lower)
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(lower, @"\bmid\s*[/-]\s*high\b|\bmidhigh\b"))
                return 0.2;

            if (System.Text.RegularExpressions.Regex.IsMatch(lower, @"\bmid\s*[/-]\s*low\b|\bmidlow\b"))
                return -0.2;

            if (System.Text.RegularExpressions.Regex.IsMatch(lower, @"\blow\b"))
                return -0.4;

            if (System.Text.RegularExpressions.Regex.IsMatch(lower, @"\bhigh\b"))
                return 0.4;

            if (System.Text.RegularExpressions.Regex.IsMatch(lower, @"\bmid\b"))
                return 0.0;

            return 0.0;
        }

        /// <summary>
        /// 给对话用的「分寸提示」：谱面比他水平高一截 → 让他一点；低一截 → 可以严一点。
        /// 返回给 prompt 的一句话（含「不许说出来」），判断不出来就返回空串。
        ///
        /// ⚠️ <paramref name="mapLabel"/> 必须是**查表查出来的 rework 档位**，
        ///    别拿 osu! 星数去查（见 <see cref="Classify"/> 的说明）。
        /// </summary>
        public static string ToneHint(string mapLabel, bool lnChart, string playerTier)
        {
            try
            {
                if (string.IsNullOrEmpty(mapLabel) || mapLabel.StartsWith("<") || mapLabel.StartsWith(">"))
                    return "";

                double mapValue = LabelToNumeric(mapLabel, lnChart);
                double playerValue = LabelToNumeric(playerTier, lnChart);

                if (double.IsNaN(mapValue) || double.IsNaN(playerValue))
                    return "";

                double diff = mapValue - playerValue;

                // ⚠️ 用户 2026-10-02 改要求了：以前这里写死「别向他提段位或难度对比」，
                //    现在**允许他看出她拿他的水平当尺子** —— 只要不许自己换算/编造。
                //    （她填的水平数据由 PlayerLevel.DescribeForComment 一起给。）
                if (diff >= 1.0)
                    return "（这张图对他来说偏难：他掉了 acc / 断了连也别挑刺，多给台阶、多鼓励，语气放软。"
                         + "可以说出「这图对你来说有点超纲」这类判断，但只用上面给的数据，**别自己换算档位**。）";

                if (diff <= -1.0)
                    return "（这张图对他来说不算难：可以损一点、要求高一点，别太客气。"
                         + "可以说出「以你的水平这不该掉」这类判断，但只用上面给的数据，**别自己换算档位**。）";

                return "";
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "段位换算失败（已忽略）");
                return "";
            }
        }
    }
}
