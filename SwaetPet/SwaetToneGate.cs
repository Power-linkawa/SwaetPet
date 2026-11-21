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
