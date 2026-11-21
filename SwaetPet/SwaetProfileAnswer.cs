using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// 账号数据问题的**代码兜底**。
    ///
    /// 2026-11-07 真机：他问「我的总 pp 多少」，她连续两次说
    /// 「账号里的东西我摸不着 / 只读得到屏幕」，还骂不还口。
    /// 查下来根因是账号块被上下文预算丢了（已修）；但模型仍可能沿用历史里的错误说法，
    /// 或者把问题当成谱面问题。所以这里留一条**确定性兜底**：
    /// 只要她的回答明显在说「看不到 / 摸不着 / 没数据」，就直接用本地账号画像回一句。
    ///
    /// ⚠️ 只在**明显拒答**时接管；正常回答不碰，避免把她的语气改成一板一眼的报表。
    /// </summary>
    public static class SwaetProfileAnswer
    {
        private static readonly string[] refusal_marks =
        {
            "看不到", "看不见", "摸不着", "碰不到", "读不到", "拿不到", "没有账号", "没有你的数据",
            "账号那页", "不归我", "只读得到屏幕", "只看得到屏幕", "只看得见屏幕", "查不到",
            "只看得见", "只显示", "没有这个", "没这份",
        };

        private static readonly Regex pp_re = new(@"pp\s*([\d,]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex global_re = new(@"全球排名\s*#?([\d,]+)", RegexOptions.Compiled);
        private static readonly Regex country_re = new(@"国内排名\s*#?([\d,]+)", RegexOptions.Compiled);
        private static readonly Regex acc_re = new(@"acc\s*([\d.]+%)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex hours_re = new(@"时长\s*([\d.]+)\s*小时", RegexOptions.Compiled);

        // 2026-11-08：谱面列表的 Recommended 星数 / 好友数也存在账号画像里。
        private static readonly Regex recommended_re = new(@"推荐难度\s*([\d.]+)\s*★", RegexOptions.Compiled);
        private static readonly Regex friends_re = new(@"好友\s*(\d+)\s*个", RegexOptions.Compiled);
        private static readonly Regex fourk_re = new(
            @"4K\s*(?:pp\s*[\d,]+\s*/\s*)?全球\s*#?([\d,]+)(?:\s*/\s*国内\s*#?([\d,]+))?",
            RegexOptions.Compiled);
        private static readonly Regex sevenk_re = new(
            @"7K\s*(?:pp\s*[\d,]+\s*/\s*)?全球\s*#?([\d,]+)(?:\s*/\s*国内\s*#?([\d,]+))?",
            RegexOptions.Compiled);
        private static readonly Regex digit_re = new(@"\d", RegexOptions.Compiled);

        /// <summary>账号画像里的「推荐难度」星数；没有就返回 null。</summary>
        public static double? RecommendedStar(string? profile)
        {
            if (string.IsNullOrWhiteSpace(profile))
                return null;

            var m = recommended_re.Match(profile!);

            if (!m.Success || !double.TryParse(m.Groups[1].Value, out double star))
                return null;

            return star > 0 ? star : null;
        }

        /// <summary>
        /// 账号画像里 pp 更高的那个键数（4K / 7K）—— 他没点名键数时用来推荐，
        /// 不能拿当前那张 dummy 图的键数（真机：peppy 5K 把她带去推荐 5K 图）。
        /// </summary>
        public static int PreferredKeys(string? profile)
        {
            if (string.IsNullOrWhiteSpace(profile))
                return 0;

            var four = Regex.Match(profile!, @"4K\s*pp\s*([\d,]+)", RegexOptions.IgnoreCase);
            var seven = Regex.Match(profile!, @"7K\s*pp\s*([\d,]+)", RegexOptions.IgnoreCase);

            double pp4 = parseNumber(four);
            double pp7 = parseNumber(seven);

            if (pp4 <= 0 && pp7 <= 0)
                return 0;

            return pp4 >= pp7 ? 4 : 7;
        }

        private static double parseNumber(Match m)
        {
            if (!m.Success)
                return 0;

            return double.TryParse(m.Groups[1].Value.Replace(",", ""), out double n) ? n : 0;
        }

        /// <summary>她这句是不是在明显拒答「账号数据」。 </summary>
        public static bool IsRefusal(string? reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return false;

            foreach (string mark in refusal_marks)
            {
                if (reply!.Contains(mark, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 要不要用代码兜底接管这句。
        /// 拒答、或者一个数字都没给（「你 pp 一万一」这种也算没给准数）→ 接管。
        /// </summary>
        public static bool ShouldReplace(string? reply, string? userText, string? profile)
        {
            if (string.IsNullOrWhiteSpace(profile) || string.IsNullOrWhiteSpace(userText))
                return false;

            if (IsRefusal(reply))
                return true;

            if (string.IsNullOrWhiteSpace(reply))
                return true;

            // 问什么却没提什么 → 多半在打岔（哪怕它念了这张图的数字）。
            string asked = userText!;
            string said = reply!;

            // 推荐难度：她在说「推荐难度」却没有给星数 / 或者直接说没有 → 接管。
            if (SwaetRemarkGate.AsksAboutRecommendedDifficulty(asked))
            {
                if (IsRefusal(said))
                    return true;

                if (!said.Contains("★", StringComparison.Ordinal)
                    && !said.Contains("星", StringComparison.Ordinal))
                    return true;
            }

            // 4K / 7K：问这个 variant 却没提它，就是在拿总排名糊弄。
            if (asked.Contains("4k", StringComparison.OrdinalIgnoreCase)
                && (!said.Contains("4K", StringComparison.OrdinalIgnoreCase)
                    || (!said.Contains("排名", StringComparison.Ordinal) && !said.Contains("#", StringComparison.Ordinal))))
                return true;

            if (asked.Contains("7k", StringComparison.OrdinalIgnoreCase)
                && (!said.Contains("7K", StringComparison.OrdinalIgnoreCase)
                    || (!said.Contains("排名", StringComparison.Ordinal) && !said.Contains("#", StringComparison.Ordinal))))
                return true;

            // 好友数：没提「好友」就是在答别的。
            if (asked.Contains("好友", StringComparison.Ordinal)
                && !said.Contains("好友", StringComparison.Ordinal))
                return true;

            if (asked.Contains("pp", StringComparison.OrdinalIgnoreCase)
                && !said.Contains("pp", StringComparison.OrdinalIgnoreCase))
                return true;

            if (asked.Contains("排名", StringComparison.Ordinal)
                && !said.Contains("排名", StringComparison.Ordinal))
                return true;

            if ((asked.Contains("acc", StringComparison.OrdinalIgnoreCase)
                 || asked.Contains("准度", StringComparison.Ordinal))
                && !said.Contains("acc", StringComparison.OrdinalIgnoreCase)
                && !said.Contains("准度", StringComparison.Ordinal))
                return true;

            if ((asked.Contains("时长", StringComparison.Ordinal)
                 || asked.Contains("小时", StringComparison.Ordinal))
                && !said.Contains("时长", StringComparison.Ordinal)
                && !said.Contains("小时", StringComparison.Ordinal))
                return true;

            return !digit_re.IsMatch(said);
        }

        /// <summary>
        /// 她拒答 / 打岔时，带着真实画像让她**自己重说一句**（2026-11-21）。
        /// 不再直接把代码拼的「你 pp 11,014。」甩出去 —— 那是关键词查表，不带语气也不带刚才的话。
        /// </summary>
        public static string RetryHint(string? profile, string? userText)
        {
            if (string.IsNullOrWhiteSpace(profile))
                return "";

            var sb = new StringBuilder();
            sb.AppendLine();
            sb.AppendLine("（⚠️ 你刚才在拒答 / 打岔。他的账号数据就在下面，**照着回答他这一句**：");
            sb.AppendLine("【主人账号】" + profile!.Trim());
            sb.AppendLine("他这一句问的是：" + (userText ?? "").Trim());
            sb.AppendLine("用你平时对他说话的语气，**一两句**把问的那项说清楚（可以带一点你的反应）；"
                          + "别报成报表，别再说「看不到 / 摸不着 / 只读得到屏幕」。）");
            return sb.ToString();
        }

        /// <summary>
        /// 从 <see cref="SwaetMemory.Profile"/> 里取数，拼一句直接回答。
        /// 取不到任何字段就返回空串（不硬编）。
        /// </summary>
        public static string Build(string? profile, string? userText)
        {
            if (string.IsNullOrWhiteSpace(profile))
                return "";

            string text = userText ?? "";

            string pp = match(pp_re, profile!);
            string global = match(global_re, profile!);
            string country = match(country_re, profile!);
            string acc = match(acc_re, profile!);
            string hours = match(hours_re, profile!);
            string recommended = match(recommended_re, profile!);
            string friends = match(friends_re, profile!);
            Match fourK = fourk_re.Match(profile!);
            Match sevenK = sevenk_re.Match(profile!);

            bool wantsPP = text.Contains("pp", StringComparison.OrdinalIgnoreCase);
            bool wantsRank = text.Contains("排名", StringComparison.Ordinal);
            bool wantsAcc = text.Contains("acc", StringComparison.OrdinalIgnoreCase)
                            || text.Contains("准度", StringComparison.Ordinal);
            bool wantsTime = text.Contains("时长", StringComparison.Ordinal)
                             || text.Contains("小时", StringComparison.Ordinal);
            bool wantsRecommended = SwaetRemarkGate.AsksAboutRecommendedDifficulty(text);
            bool wantsFriends = text.Contains("好友", StringComparison.Ordinal);
            bool wants4K = text.Contains("4k", StringComparison.OrdinalIgnoreCase);
            bool wants7K = text.Contains("7k", StringComparison.OrdinalIgnoreCase);

            // 他一次问了好几项（推荐难度 + 好友 + 4K）时，要**每项都答**，
            // 不能只抓第一项。以前这里逐项 return，复合问题会被截成半句。
            var direct = new List<string>();

            if (wantsRecommended && recommended.Length > 0)
                direct.Add($"列表推荐难度 {recommended}★");

            if (wantsFriends && friends.Length > 0)
                direct.Add($"好友 {friends} 个");

            if (wants4K && fourK.Success)
            {
                string rank = fourK.Groups[1].Value;
                string country4K = fourK.Groups[2].Value;
                direct.Add(country4K.Length > 0
                    ? $"4K 全球排名 #{rank}，国内排名 #{country4K}"
                    : $"4K 全球排名 #{rank}");
            }
            else if (wants7K && sevenK.Success)
            {
                string rank = sevenK.Groups[1].Value;
                string country7K = sevenK.Groups[2].Value;
                direct.Add(country7K.Length > 0
                    ? $"7K 全球排名 #{rank}，国内排名 #{country7K}"
                    : $"7K 全球排名 #{rank}");
            }

            if (direct.Count > 0)
                return string.Join("，", direct) + "。";

            var parts = new List<string>();

            // 他点名问什么就先报什么；没点名就按「pp → 排名 → acc → 时长」报。
            if (wantsPP && pp.Length > 0)
                parts.Add($"pp {pp}");
            if (wantsRank && global.Length > 0)
                parts.Add($"全球排名 #{global}");
            if (wantsAcc && acc.Length > 0)
                parts.Add($"acc {acc}");
            if (wantsTime && hours.Length > 0)
                parts.Add($"时长 {hours} 小时");

            if (parts.Count == 0)
            {
                if (pp.Length > 0)
                    parts.Add($"pp {pp}");
                if (global.Length > 0)
                    parts.Add($"全球排名 #{global}");
                if (country.Length > 0)
                    parts.Add($"国内排名 #{country}");
                if (acc.Length > 0)
                    parts.Add($"acc {acc}");
                if (hours.Length > 0)
                    parts.Add($"时长 {hours} 小时");
            }

            if (parts.Count == 0)
                return "";

            // 只问一项时不要把小作文甩出去；问「数据 / 账号」时多给两项。
            if (parts.Count == 1)
                return $"你{parts[0]}。";

            return "你" + string.Join("，", parts) + "。";
        }

        private static string match(Regex re, string text)
        {
            Match m = re.Match(text);
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }
    }
}
