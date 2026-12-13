using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// **打图评价的两条底线**（2026-11-21，用户四点里的第 1、2 条）：
    ///
    /// ① 不许说「你能收 / 该收 / 平时该收 / 收歌」——
    ///    这是 <see cref="SwaetMemory.LongTerm"/> 里他亲口定过的规矩（「他把打高分和能收分得很清」）。
    ///    真机 11-21 13:00 她还是说了「这张你本来就该收」——
    ///    根因是 <see cref="PlayerLevel"/> 的提示词里一直写着「你可以自然地说这张你该收」，
    ///    把后来的禁令顶掉了。提示词已经改掉，这里再留一道**代码兜底**。
    ///
    /// ② 不许把 acc / 连 / miss / FC / 分数**挨个念一遍**——
    ///    真机同一局：「0 miss，还 FC，这张你本来就该收，acc 再高一点就完美了」，
    ///    一句话报了四项。用户要的是评价，不是成绩单朗读。
    ///
    /// 这两条只用于**打图评价**（评论）；聊天里他主动问数据时照实答，不在这里拦。
    /// </summary>
    public static class SwaetToneGate
    {
        /// <summary>打图评价里禁止出现的「催收 / 预言收歌」说法。</summary>
        private static readonly string[] forbidden =
        {
            "该收", "能收", "该收了", "本来该收", "平时该收", "平常该收",
            "可以收", "收掉", "收歌", "稳收",
        };

        /// <summary>命中就返回那个说法；没有返回 null。</summary>
        public static string? FindForbidden(string? reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return null;

            foreach (string w in forbidden)
            {
                if (reply!.Contains(w, StringComparison.Ordinal))
                    return w;
            }

            return null;
        }

        /// <summary>
        /// 打图评价里的**比喻 / 解说词 / 教练腔**（2026-11-21 用户第 3 条）：
        /// 「前面连得挺顺的」「这段别急着跟节拍」「手开始散了」「白攒了」——
        /// 用户原话：「是什么就说什么，AI 味太浓了」。
        ///
        /// 这一类不是"错"，是**不像人**：真人看朋友打图，说的是「刚才那两下你没接上」，
        /// 不会说「前面连得挺顺的，这段别急着跟节拍」——那是对着回放写解说。
        /// </summary>
        private static readonly string[] cliches =
        {
            // 评价「顺不顺」的笼统说法（用户点名的第一句）
            "连得挺顺", "接得挺顺", "前面挺顺", "挺顺的", "很顺",
            // 教练腔 / 解说腔（用户点名的第二句）
            "跟节拍", "踩着节拍", "对着节拍", "跟拍子", "别急着", "慢半拍",
            // 比喻：手「散」、连击「攒」
            "手开始散", "打散了", "散了架", "散了", "白攒", "攒了", "攒着",
            // 手感类比喻（「手没热开」这种打法黑话，用户也不要）
            "热开", "手感凉", "手感热", "手感冷", "手感没了",
            // ★ 2026-11-21（用户：不要用不合适的词形容）：真机里出现过的形容 / 教练腔
            "挤成一团", "挤成一坨", "熬人", "松劲", "别松", "白忙活", "堵着",
            "喘不过气", "透不过气", "手跟上了", "手跟得上", "跟得上他的",
            // 其它常见 AI / 解说比喻
            "过山车", "坐牢", "心电图", "喂饭", "像打仗",
        };

        /// <summary>比上面那串词更宽的句式（"像…一样"这种比喻句）。</summary>
        private static readonly Regex[] clichePatterns =
        {
            new(@"像.{1,12}一样", RegexOptions.Compiled),
            new(@"(跟|踩|对|追).{0,3}(节拍|拍子)", RegexOptions.Compiled),
            new(@"(手|节奏|准度|连击).{0,3}散", RegexOptions.Compiled),
        };

        /// <summary>命中就返回那个说法；没有返回 null。</summary>
        public static string? FindCliche(string? reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return null;

            string t = reply!;

            foreach (string w in cliches)
            {
                if (t.Contains(w, StringComparison.Ordinal))
                    return w;
            }

            foreach (var re in clichePatterns)
            {
                var m = re.Match(t);

                if (m.Success)
                    return m.Value;
            }

            return null;
        }

        /// <summary>被比喻 / 解说词抓到后的重说提醒。</summary>
        public static string ClicheWarning(string phrase)
            => $"\n\n（⚠️ 你上一句用了「{phrase}」这种**比喻 / 解说词**，他不爱听这个 —— 他原话是"
               + "「是什么就说什么，AI 味太浓了」。\n"
               + "**重说一句**：只说你真的看见的那一下 —— 哪一段、哪个动作、哪里没接上（手慢了 / 按早了 / 那两下没接住）；"
               + "**不许用比喻、不许当教练**（不要「别急着」「跟节拍」「散了」「攒了」这类词）。"
               + "1 句、不超过 40 字。）";

        /// <summary>
        /// 打图评价里的**解释腔**（2026-12-13 用户：「说话别那么多解释」）。
        /// 只抓「也就是说 / 指的是 / 相当于 / 原因是 / 简单来说」这种明显的科普句，
        /// 不抓普通的「因为刚才断了」——那是正常说话。
        /// </summary>
        private static readonly string[] explanationMarks =
        {
            "也就是说", "换句话说", "指的是", "意思是", "相当于", "简单来说",
            "原因是", "这是因为", "解释一下", "科普一下", "说明一下", "它的原理",
        };

        /// <summary>命中就返回那个说法；没有返回 null。</summary>
        public static string? FindExplanation(string? reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return null;

            foreach (string w in explanationMarks)
            {
                if (reply!.Contains(w, StringComparison.Ordinal))
                    return w;
            }

            return null;
        }

        /// <summary>解释腔被抓到后的重说提醒。</summary>
        public static string ExplanationWarning(string phrase)
            => $"\n\n（⚠️ 你上一句用了「{phrase}」这种**解释 / 科普**的说法。他不爱听讲道理，"
               + "也不想被当成不懂键型的人。\n"
               + "**重说一句**：直接说你的判断 / 感受 / 吐槽（哪一段、哪个动作、哪里没接上），"
               + "不要讲原因、不要解释键型、不要总结。1 句、不超过 40 字。）";

        /// <summary>被禁说法抓到后的重说提醒（模型自己重写，不用罐头台词）。</summary>
        public static string ForbiddenWarning(string phrase)
            => $"\n\n（⚠️ 你上一句说了「{phrase}」。他明确说过：打图时**不许**说「你能收 / 该收 / 平时该收 / 收歌」"
               + "以及任何变体 —— 他把「打高分」和「能收」分得很清，这句话会让他很不舒服。\n"
               + "**重说一句**：只说这一局你真正看见的一个具体点（哪一段、哪一下、他的手感），"
               + "**不许评价他该不该收**。1~2 句、不超过 50 字。）";

        /// <summary>
        /// 这段旧话要不要在**喂给她之前**处理一下：
        /// 含禁句（该收 / 能收 / 收歌…），或者一句话里报了两类以上成绩。
        /// </summary>
        public static bool NeedsSanitize(string? text)
            => FindForbidden(text) != null || CountMetrics(text) >= 2;

        /// <summary>
        /// 把**她自己的旧话**改成可以安全放进 prompt 的版本。
        ///
        /// 为什么需要：真机 13:00 / 13:06 那两句「这张你本来就该收」「你这把本来能收的」
        /// 还留在 History 里，会被当成【当前话题】/【你刚才说过的话】/【最近开头】再喂回去 ——
        /// 提示词里刚写死「不许说该收」，她自己上一句就摆在那儿，等于教她继续说。
        /// 不删整句（会断话题），只把禁句换成中性说法；如果整句报了两类以上成绩，
        /// 就只留一句占位，免得把「成绩单朗读」当范文。
        /// </summary>
        public static string Sanitize(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "";

            string t = text!;

            foreach (var (from, to) in replacements)
            {
                if (t.Contains(from, StringComparison.Ordinal))
                    t = t.Replace(from, to, StringComparison.Ordinal);
            }

            if (CountMetrics(t) >= 2)
                return "（这里当时是一句报成绩的评价，已经过时了；这一轮别照着学）";

            return t;
        }

        private static readonly (string From, string To)[] replacements =
        {
            ("本来就该收", "本来就打得稳"),
            ("本来该收", "本来打得稳"),
            ("本来能收的", "本来打得挺好"),
            ("平时该收", "平时打得动"),
            ("该收了", "打得挺稳"),
            ("该收", "打得挺稳"),
            ("能收的", "打得挺好"),
            ("能收", "打得动"),
            ("收歌", "打完整首"),
            ("稳收", "打稳"),
            ("收掉", "打完"),
        };

        /// <summary>
        /// 这一句里报了几类成绩数据（acc / miss / 连 / FC / 分数 / 星数 / 血量）。
        /// 打图评价里 ≥ 2 类就算「把成绩单念了一遍」。
        /// </summary>
        public static int CountMetrics(string? reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return 0;

            string t = reply!;
            int kinds = 0;

            if (Regex.IsMatch(t, @"acc|准度|%", RegexOptions.IgnoreCase))
                kinds++;

            if (Regex.IsMatch(t, @"\bmiss\b|miss\s*\d|\d\s*miss|漏了\s*\d", RegexOptions.IgnoreCase))
                kinds++;

            if (Regex.IsMatch(t, @"\d+\s*(连|x|combo)|连击|最高连|断连", RegexOptions.IgnoreCase))
                kinds++;

            if (Regex.IsMatch(t, @"\bfc\b|全连|满连", RegexOptions.IgnoreCase))
                kinds++;

            if (Regex.IsMatch(t, @"分数|\d{5,}|\d{1,3}(,\d{3})+|rank|结算\s*[SAB]", RegexOptions.IgnoreCase))
                kinds++;

            if (Regex.IsMatch(t, @"\d+(\.\d+)?\s*星|星数|难度\s*\d", RegexOptions.IgnoreCase))
                kinds++;

            if (Regex.IsMatch(t, @"\d+\s*%?\s*(血|hp)|残血", RegexOptions.IgnoreCase))
                kinds++;

            return kinds;
        }

        /// <summary>报太多数据时的重说提醒。</summary>
        public static string ReciteWarning()
            => "\n\n（⚠️ 你上一句把成绩挨个念了一遍（acc / 连 / miss / FC 之类）。他要的是**评价**，不是成绩单。\n"
               + "**挑一个你最在意的点**说，其余数据都别报；**最多提一个数字**，1~2 句、不超过 45 字。）";

        /// <summary>测试 / 日志用：这一句报的几类数据。</summary>
        public static IReadOnlyList<string> Metrics(string? reply)
        {
            var list = new List<string>();

            if (string.IsNullOrWhiteSpace(reply))
                return list;

            string t = reply!;

            if (Regex.IsMatch(t, @"acc|准度|%", RegexOptions.IgnoreCase)) list.Add("acc");
            if (Regex.IsMatch(t, @"\bmiss\b|miss\s*\d|\d\s*miss", RegexOptions.IgnoreCase)) list.Add("miss");
            if (Regex.IsMatch(t, @"\d+\s*(连|x|combo)|连击|最高连|断连", RegexOptions.IgnoreCase)) list.Add("连");
            if (Regex.IsMatch(t, @"\bfc\b|全连|满连", RegexOptions.IgnoreCase)) list.Add("FC");
            if (Regex.IsMatch(t, @"分数|\d{5,}|\d{1,3}(,\d{3})+|rank|结算\s*[SAB]", RegexOptions.IgnoreCase)) list.Add("分数");
            if (Regex.IsMatch(t, @"\d+(\.\d+)?\s*星|星数", RegexOptions.IgnoreCase)) list.Add("星");
            if (Regex.IsMatch(t, @"\d+\s*%?\s*(血|hp)|残血", RegexOptions.IgnoreCase)) list.Add("血");

            return list;
        }
    }
}
