using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// 「她嘴里念的档位名」闸门 —— 和 <see cref="SwaetNumberGate"/>（数字）、
    /// <see cref="SwaetPatternGate"/>（键型词）是一套里的第三道：
    /// **档位名（`Reform 10 mid/high` / `< LN 5 mid` / `Epsilon` …）以前没人管**。
    ///
    /// 真机实锤（2026-10-02 15:12→15:21，日志 + <c>F:\osu-lazer\swaet\memory.json</c>）：
    ///   主人说了一句「这张是 epsilon」，她当场**编**了
    ///   「Hitsugi to Futago ~ Epsilon ~ 这图 rework 难度 8.878，米档位 Epsilon mid/high，长条占比 0.0%」。
    ///   数字被闸门拦下重说了（8.878 去掉），但**档位名没有闸门** → 这条假回答留在历史里，
    ///   之后每问一次「这张什么难度」，她都**原样复述**那条假数据（连问三次一模一样），
    ///   换成《Fractured Angel》也照样答那张不存在的 Epsilon 图 —— 用户看到的
    ///   「她没有识别到当前选图的 rework 数据」就是这么来的。
    ///
    /// 判定：回复里出现的**档位形状**的词，必须能在「她这一次真正看到的文本」
    /// （system 上下文 + 主人说过的话）里找到；小档（low / mid / high）也要对得上 ——
    /// 数据里只给了「Epsilon」，她就不许自己补成「Epsilon mid/high」。
    ///
    /// ⚠️ 只认**固定的档位词汇**（Intro / Reform n / 希腊名 / LN n），
    ///    她说别的词一律不拦（宁可少拦，也别把正常说话拦下来）。
    /// </summary>
    public static class SwaetTierGate
    {
        /// <summary>
        /// 档位名长什么样（照 <see cref="ManiaDan.NumericToRcLabel"/> / 它的区间表来）：
        ///   `Reform 10 mid/high`、`Intro 2 low`、`< LN 5 mid`、`> LN 20 high`、
        ///   希腊整套（Alpha…Kappa，含 `Emik Zeta` / `Thaumiel Eta` / `CloverWisp Theta` 这种复合名）。
        ///
        /// 复合名必须排在裸名前面（`Emik Zeta` 在 `Zeta` 之前），否则只会匹配到后半截。
        /// </summary>
        private static readonly Regex label_re = new(
            @"(?:<\s*|>\s*)?\b(?:"
            + @"LN\s*\d+|Reform\s*\d+|Intro\s*\d+|"
            + @"Emik\s+Zeta|Thaumiel\s+Eta|CloverWisp\s+Theta|"
            + @"Alpha|Beta|Gamma|Delta|Epsilon|Zeta|Eta|Theta|Iota|Kappa"
            + @")\b(?:\s*(?:mid\s*/\s*low|mid\s*/\s*high|mid|low|high))?",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>五个小档，**长的在前**（`mid/low` 不能被 `mid` 截断）。</summary>
        private static readonly string[] suffix_words = { "mid/low", "mid/high", "mid", "low", "high" };

        /// <summary>把档位名归一化：小写、去掉尖括号/引号、去掉所有空格、`/` 两侧也归一。</summary>
        private static string norm(string label)
        {
            string t = label.Trim().Trim('<', '>', '「', '」', '『', '』', ' ', '\u3000');
            t = Regex.Replace(t, @"\s*/\s*", "/");
            t = t.Replace(" ", "").Replace("\u3000", "");
            return t.ToLowerInvariant();
        }

        private static (string Base, string Suffix) split(string normalized)
        {
            foreach (string s in suffix_words)
            {
                if (normalized.EndsWith(s, StringComparison.Ordinal))
                    return (normalized.Substring(0, normalized.Length - s.Length), s);
            }

            return (normalized, "");
        }

        /// <summary>这段文字里出现的所有档位名（归一化后、去重、保序）。</summary>
        public static List<string> FindLabels(string? text)
        {
            var list = new List<string>();

            if (string.IsNullOrEmpty(text))
                return list;

            foreach (Match m in label_re.Matches(text!))
            {
                string label = norm(m.Value);

                if (label.Length > 0 && !list.Contains(label))
                    list.Add(label);
            }

            return list;
        }

        /// <summary>这段文字里有没有档位名（记忆卫生用：含档位名的旧回答要清掉）。</summary>
        public static bool HasLabel(string? text) => FindLabels(text).Count > 0;

        /// <summary>
        /// 这段文字里**提到过**这个档位吗（只看"基名"：`Alpha mid` / `Alpha` 都算提到 `Alpha mid/high`）。
        /// 「问他难度，五项里米/面档位报了没有」用得上（见 <see cref="MapDifficulty.MissingItems"/>）。
        /// </summary>
        public static bool MentionsLabel(string? text, string? label)
        {
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(label))
                return false;

            string target = split(norm(label!)).Base;

            if (target.Length == 0)
                return false;

            foreach (string l in FindLabels(text))
            {
                if (string.Equals(split(l).Base, target, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 找出回复里「数据中没有」的档位名（**原样文本**，便于放进日志/重说提醒）。
        ///
        /// <paramref name="allowedText"/> = 她这一次真正看到的文本
        /// （system 里的难度行 + 主人说过的话 + 主人这一句）。
        /// </summary>
        public static List<string> FindForeign(string? reply, string? allowedText)
        {
            var foreign = new List<string>();

            if (string.IsNullOrEmpty(reply))
                return foreign;

            var allowedLabels = FindLabels(allowedText);
            var seen = new HashSet<string>();

            foreach (Match m in label_re.Matches(reply!))
            {
                string raw = m.Value.Trim();

                if (raw.Length == 0)
                    continue;

                string r = norm(raw);

                if (r.Length == 0 || !seen.Add(r))
                    continue;

                var (rBase, rSuffix) = split(r);

                bool ok = false;

                foreach (string a in allowedLabels)
                {
                    var (aBase, aSuffix) = split(a);

                    if (!string.Equals(aBase, rBase, StringComparison.Ordinal))
                        continue;

                    // 她说得更简略（少了小档）→ 放行；
                    // 数据里没有小档、她自己补了一个（「Epsilon」→「Epsilon mid/high」）→ 那是编的，不放行。
                    if (rSuffix.Length == 0)
                    {
                        ok = true;
                        break;
                    }

                    if (aSuffix.Length == 0)
                        continue;

                    if (string.Equals(aSuffix, rSuffix, StringComparison.Ordinal)
                        || aSuffix.StartsWith(rSuffix, StringComparison.Ordinal)
                        || rSuffix.StartsWith(aSuffix, StringComparison.Ordinal))
                    {
                        ok = true;
                        break;
                    }
                }

                if (!ok)
                    foreign.Add(raw);
            }

            return foreign;
        }

        /// <summary>重生成时追加在她那句话后面的提醒。</summary>
        public static string BuildWarning(List<string> foreign, string? currentMapName = null)
        {
            string who = string.IsNullOrWhiteSpace(currentMapName)
                ? "现在这张图"
                : $"现在这张图（「{currentMapName}」）";

            return $"\n\n（⚠️ 你上一句里念了**数据里没有的档位名**：{string.Join("、", foreign)}。"
                   + "那要么是**别的图**的（你以前说过的那张，已经作废了），要么是你自己编的 —— 上面根本没有这个档位。\n"
                   + $"主人问的是{who}。**重说一句**：只许照抄这次上下文里给的那张图的档位名（一个字都别改），"
                   + "数据里没有的档位、没有的小档（mid/high 这种）一个字都不许出现；"
                   + "真的没给数据就直接说「这张图我这边还没算出来」，**不许拿历史里别的图的数答**。"
                   + "1~2 句、不超过 80 字。）";
        }
    }
}
