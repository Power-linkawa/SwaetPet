using System;
using System.Collections.Generic;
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
        };

        private static readonly Regex pp_re = new(@"pp\s*([\d,]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex global_re = new(@"全球排名\s*#?([\d,]+)", RegexOptions.Compiled);
        private static readonly Regex country_re = new(@"国内排名\s*#?([\d,]+)", RegexOptions.Compiled);
        private static readonly Regex acc_re = new(@"acc\s*([\d.]+%)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex hours_re = new(@"时长\s*([\d.]+)\s*小时", RegexOptions.Compiled);
        private static readonly Regex digit_re = new(@"\d", RegexOptions.Compiled);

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

            bool wantsPP = text.Contains("pp", StringComparison.OrdinalIgnoreCase);
            bool wantsRank = text.Contains("排名", StringComparison.Ordinal);
            bool wantsAcc = text.Contains("acc", StringComparison.OrdinalIgnoreCase)
                            || text.Contains("准度", StringComparison.Ordinal);
            bool wantsTime = text.Contains("时长", StringComparison.Ordinal)
                             || text.Contains("小时", StringComparison.Ordinal);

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
