using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// 「她嘴里冒出来的键型术语」闸门 —— 和 <see cref="SwaetNumberGate"/> 一个思路，
    /// 只不过拦的是**术语**而不是数字。
    ///
    /// 为什么需要（用户 2026-10-02 强调「一定不要胡编乱造内容」）：
    ///   数字已经有闸门兜着了，但**键型词没有** —— 数据里明明没有 jumptrill，
    ///   她完全可能张口就来「这图全是 jumptrill」。提示词那条「不许编」是拦不住模型的。
    ///
    /// 判定用的是**卡片上那套术语表**（计数器的键型模块产出的词），而且只在
    /// 「她说了这个词、但她这次看到的文本里根本没出现过」时才判为可疑 ——
    /// 也就是说：**数据给的词随便用，数据没给的词一个都不许说**。
    ///
    /// ⚠️ 只收**英文卡片术语**（中文说法如「纵连」「双押」不在表里）：
    ///   中文那边本来就允许她换说法，硬拦会误伤。
    /// </summary>
    public static class SwaetPatternGate
    {
        /// <summary>
        /// 卡片上出现过的全部键型术语（按长度降序，避免短词先命中）。
        /// 来源：计数器 `js/patterns/patternsDef.js` 的类别/具体类型名。
        /// </summary>
        private static readonly string[] terms =
        {
            "Split Trill", "Speedy WC", "Jacky WC", "JS Density", "HS Density",
            "Wildcard", "Coordination", "Chordstream", "Jumpstream", "Handstream",
            "Jumptrill", "Minitrills", "Minitrill", "Chordjacks", "Chordjack",
            "Longjacks", "Longjack", "Minijacks", "Minijack", "Density", "Inverse",
            "Shield", "Release", "Streams", "Stream", "Trills", "Trill",
            "Rolls", "Roll", "Jacks", "Jack", "Gluts", "Glut", "Vibro",
        };

        private static readonly Dictionary<string, Regex> regex_cache = new();

        private static Regex wordRegex(string term)
        {
            if (!regex_cache.TryGetValue(term, out var re))
            {
                // \b 对纯字母词有效；术语里带空格的也走同一套
                re = new Regex(@"\b" + Regex.Escape(term) + @"\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
                regex_cache[term] = re;
            }

            return re;
        }

        /// <summary>
        /// 找出回答里「她这次看到的文本（<paramref name="allowedText"/>）中没有」的键型术语。
        /// 返回原样术语，便于放进重生成提示和日志。
        /// </summary>
        public static List<string> FindForeign(string? reply, string? allowedText)
        {
            var bad = new List<string>();

            if (string.IsNullOrEmpty(reply))
                return bad;

            string allowed = (allowedText ?? "").ToLowerInvariant();

            foreach (string term in terms)
            {
                if (!wordRegex(term).IsMatch(reply))
                    continue;

                // 数据里出现过这个词（哪怕只是别的形式）→ 放行
                if (allowed.Contains(term.ToLowerInvariant(), StringComparison.Ordinal))
                    continue;

                if (!bad.Contains(term))
                    bad.Add(term);
            }

            return bad;
        }

        /// <summary>重生成时追加在她那句话后面的提醒。</summary>
        public static string BuildWarning(List<string> bad) =>
            $"\n\n（⚠️ 你上一句里出现了数据里**没有的键型**：{string.Join("、", bad)} ——"
            + "上面根本没给这些，是你自己加上的。**重说一句**：键型只能提上面真的出现过的那些，"
            + "没有的就别提，也别换个说法硬凑；仍然 1~2 句、不超过 80 字。）";
    }
}
