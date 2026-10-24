using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// 「她嘴里冒出来的数字」闸门。
    ///
    /// 背景（2026-10-02 用户截图）：问她一张图的段位，她念完官方星数之后**自己编**了
    /// 「20984 经验 / 31609 / 5174 连」这种数据里根本没有的数 ——
    /// 提示词里虽然写了「上面没有的数字就别提」，但模型该编还是编。
    ///
    /// 所以加一道**代码层的**闸门：把「她能看到的全部文本」里的数字收起来，
    /// 回答里出现对不上的数字就（1）带着提醒重生成一次，（2）还不行就换成不含数字的兜底台词。
    ///
    /// ⚠️ 判定要宽，别把正常说话拦下来：
    ///   • 小于 <see cref="free_below"/> 的数字（「说两句」「第 3 次」）一律放行；
    ///   • 和允许值**接近**（四舍五入 / 约等于）也算对；
    ///   • 主人自己说的数字、她的历史记录里的数字，都算允许（都会进 <see cref="CollectAllowed"/>）。
    /// </summary>
    public static class SwaetNumberGate
    {
        /// <summary>
        /// 这么小的**整数**一律放行（日常说法里到处都是：「说两句」「第 3 次」）。
        ///
        /// ⚠️ 只放行整数：实测踩到过漏洞（2026-10-02 用户截图）—— 她编了
        /// 「rework 难度 **7.9057**」，而 7.9057 &lt; 21 被这条当小数字放过去了 ✗。
        /// 难度值、准度这类**带小数的**数一律要跟数据对得上才放行。
        /// </summary>
        private const int free_below = 21;

        private static readonly Regex number_re = new(@"\d+(?:[.,]\d+)?", RegexOptions.Compiled);

        /// <summary>
        /// 和允许值差这么点以内算「四舍五入 / 约等于」。
        ///
        /// ⚠️ 只能**相对**（1%，最小 0.05）：以前写成 <c>max(1, 1%)</c>，
        ///    结果 7.9057 落在 7.310 的 ±1 里被放行 ✗（用户截图里那个编造的难度值就这么漏过去的）。
        ///    现在：96.77 → 97 ✓ 放行；7.310 → 7.9057 ✗ 抓出来。
        /// </summary>
        private static double tolerance(double allowed) => Math.Max(0.05, Math.Abs(allowed) * 0.01);

        /// <summary>
        /// 把若干段文本里的数字都收进允许集合。
        /// 除了原样数字，还会把 <c>2:14</c> / <c>96.77</c> / <c>1,288,468</c> 这种拆开后的每一段也放进去
        /// （她说「2 分 14 秒」「97%」都该算对）。
        /// </summary>
        public static HashSet<double> CollectAllowed(params string?[] sources)
        {
            var set = new HashSet<double>();

            foreach (string? source in sources)
            {
                if (string.IsNullOrEmpty(source))
                    continue;

                foreach (Match m in number_re.Matches(source))
                    addToken(set, m.Value);
            }

            return set;
        }

        private static void addToken(HashSet<double> set, string token)
        {
            // ⚠️ 千分位必须先还原：账号画像里写的是「pp 10,700 / 排名 #5,230」，
            //    而正则把 `10,700` 整串抓下来之后按小数点解析 → 变成 **10.7**，
            //    于是她说「你 pp 都 10700 了」被判成"数据里没有的数字"（真机 2026-10-03 11:19 实锤，
            //    日志 `[闸门] 她说了数据里没有的数字：10700`，其实那是账号画像里的真数）。
            string plain = stripThousands(token);

            if (double.TryParse(plain.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double whole))
                set.Add(whole);

            foreach (string part in plain.Split(':', '.', ','))
            {
                if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double piece))
                    set.Add(piece);
            }
        }

        /// <summary>
        /// 把「10,700」「6,003,694,446」这种**千分位写法**还原成纯数字（10700 / 6003694446）。
        ///
        /// 只有「逗号后面正好三位、整串只有数字和逗号」才当千分位 ——
        /// 「1,5」这种（欧洲写法的小数）不碰，留给小数点的逻辑。
        /// </summary>
        private static string stripThousands(string token)
            => thousands_re.IsMatch(token) ? token.Replace(",", "") : token;

        private static readonly Regex thousands_re = new(@"^\d{1,3}(?:,\d{3})+$", RegexOptions.Compiled);

        /// <summary>找出回答里「数据中没有」的数字（原样文本，便于放进重生成提示和日志）。</summary>
        public static List<string> FindSuspicious(string? reply, HashSet<double> allowed)
        {
            var bad = new List<string>();

            if (string.IsNullOrEmpty(reply))
                return bad;

            foreach (Match m in number_re.Matches(reply))
            {
                string token = m.Value;

                if (!double.TryParse(stripThousands(token).Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                    continue;

                // 小整数放行；带小数的一律要核对（编出来的难度值大多是小数）
                bool isInteger = Math.Abs(value - Math.Round(value)) < 1e-9;

                if (isInteger && Math.Abs(value) < free_below)
                    continue;

                bool ok = false;

                foreach (double a in allowed)
                {
                    if (Math.Abs(a - value) <= tolerance(a))
                    {
                        ok = true;
                        break;
                    }
                }

                if (!ok && !bad.Contains(token))
                    bad.Add(token);
            }

            return bad;
        }

        /// <summary>
        /// 这段文字里有没有「约等于 <paramref name="value"/>」的数字（容差同 <see cref="FindSuspicious"/>）。
        /// 「问她难度，五项里这一项报了没有」就靠它判（见 <see cref="MapDifficulty.MissingItems"/>）。
        /// </summary>
        public static bool ContainsNear(string? text, double value)
        {
            if (string.IsNullOrEmpty(text) || !double.IsFinite(value))
                return false;

            foreach (Match m in number_re.Matches(text!))
            {
                if (!double.TryParse(stripThousands(m.Value).Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                    continue;

                if (Math.Abs(v - value) <= tolerance(value))
                    return true;
            }

            return false;
        }

        /// <summary>重生成时追加在她那句话后面的提醒。</summary>
        public static string BuildWarning(List<string> bad) =>
            $"\n\n（⚠️ 你上一句里出现了数据里没有的数字：{string.Join("、", bad)}。"
            + "那些是你自己编的 —— 上面根本没有这些数。**重说一句**："
            + "除了上面给过的数据，**一个数字都不许出现**（不许编经验值、分数、连击、名次、时长）；"
            + "想表达程度就用文字，而且仍然 1~2 句、不超过 80 字。）";
    }
}
