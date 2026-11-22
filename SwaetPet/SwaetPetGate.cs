using System;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// **抚摸 / 摸头的出口闸门**（2026-11-21 用户：「抚摸时的对话会反复提到选图」）。
    ///
    /// 真机日志里连着十句都是「图上还没进呢 / 还在选图 / 选图磨这么久」——
    /// 根因是 system 里带了「画面：你现在在选歌界面，已经待了 2:17」，
    /// 而她又被要求「接住他这一阵的状态」，于是把屏幕当成了唯一话头。
    ///
    /// 现在两处一起改：
    ///   ① 交互场景不再喂「此刻画面 / 本局数据 / 活动记录」（见 BuildMemoryBlock 的 noScreen）；
    ///   ② 出口再兜一道：她这句如果又提选图 / 界面 / 次数，就让她重说；重说还犯，这条不说了。
    /// </summary>
    public static class SwaetPetGate
    {
        /// <summary>抚摸时不希望被提起的「屏幕上的事」。</summary>
        private static readonly string[] screen_marks =
        {
            "选图", "选歌", "选曲", "谱面", "界面",
            "还没选", "没选好", "图还没", "还没进图", "还没进",
            "开图", "进图", "这张图", "打图", "磨蹭", "犹豫",
        };

        /// <summary>第几次被摸（「第八回」「十一次」）—— 数数像机器，不该出现在抚摸回应里。</summary>
        private static readonly Regex count_pattern = new(@"第?\s*[0-9零一二三四五六七八九十百]+\s*(回|次)",
                                                           RegexOptions.Compiled);

        /// <summary>
        /// 这句是不是又扯到屏幕了。他本人正在说选图 / 打图时放行（那是他在聊，不是她跑题）。
        /// 返回命中的词，正常返回 null。
        /// </summary>
        public static string? FindScreenTalk(string? reply, string? lastUserText)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return null;

            if (MentionsAny(lastUserText, screen_marks))
                return null;

            return FirstMark(reply!, screen_marks);
        }

        /// <summary>这句有没有报「第几次」。返回命中的说法，正常返回 null。</summary>
        public static string? FindCountTalk(string? reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return null;

            var match = count_pattern.Match(reply!);
            return match.Success ? match.Value : null;
        }

        /// <summary>重说提醒（模型自己重写，不用罐头台词）。</summary>
        public static string ReminderBlock(string phrase)
            => $"\n\n（⚠️ 你上一句又提了「{phrase}」。他这会儿没在说选图 / 打图，"
               + "抚摸是你们两个人的事，别把屏幕上的东西塞进来。\n"
               + "**重说一句**：只对这次触碰做反应（可以害羞 / 嘴硬 / 嫌痒），"
               + "别提界面、图、谱面、选图、开图，也别报这是第几次；不超过 35 字。）";

        private static bool MentionsAny(string? text, string[] marks)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            foreach (string mark in marks)
            {
                if (text!.Contains(mark, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static string? FirstMark(string text, string[] marks)
        {
            foreach (string mark in marks)
            {
                if (text.Contains(mark, StringComparison.Ordinal))
                    return mark;
            }

            return null;
        }
    }
}
