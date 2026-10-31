using System;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// 把模型回答里那些**攻略组 / 客服腔**的词，换成 osu! 玩家平时会说的说法。
    ///
    /// 为什么不只靠提示词：
    ///   • 场景数据本身写着「准度 / 最高连击 / 谱面信息 / 成绩单」，模型会照着这些标签说；
    ///   • 真机里她已经多次说「S 评级」「以你水平」「这图比你水平低不少」这类话，
    ///     提示词写几遍也挡不住。
    ///
    /// 这里只做**低风险、同义**的替换（不碰数字、不碰歌名/人名/键型术语）：
    ///   准度 → acc、谱面 → 图、成绩单 → 结算页、最高连击 → 最高连、
    ///   S 评级 → S 级、连击 2784 → 2784 连、miss 5 个 → 5 miss、血量 → 血。
    ///
    /// ⚠️ 这是显示层的最后一道，不是数据层：数字闸门 / 键型闸门先跑，替换不会新增数字。
    /// </summary>
    public static class SwaetSpeech
    {
        private static readonly Regex rating_suffix = new(@"([SABCDX])\s*评级", RegexOptions.Compiled);
        private static readonly Regex rating_prefix = new(@"评级\s*([SABCDX])", RegexOptions.Compiled);
        private static readonly Regex combo_number = new(@"连击\s*(\d[\d,]*)", RegexOptions.Compiled);
        private static readonly Regex miss_number = new(@"miss\s*(\d+)\s*个", RegexOptions.Compiled, TimeSpan.FromSeconds(1));
        private static readonly Regex number_miss = new(@"(\d+)\s*个\s*miss", RegexOptions.Compiled, TimeSpan.FromSeconds(1));
        private static readonly Regex play_count = new(@"游玩\s*(\d[\d,]*) 次", RegexOptions.Compiled);

        public static string Naturalize(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text ?? "";

            string t = text!;

            // 正式词 → 玩家词
            t = t.Replace("准确度", "acc", StringComparison.Ordinal)
                 .Replace("准度", "acc", StringComparison.Ordinal)
                 .Replace("谱面信息", "图的信息", StringComparison.Ordinal)
                 .Replace("谱面", "图", StringComparison.Ordinal)
                 .Replace("成绩单", "结算页", StringComparison.Ordinal)
                 .Replace("最高连击", "最高连", StringComparison.Ordinal)
                 .Replace("最大连击", "最高连", StringComparison.Ordinal)
                 .Replace("断连了", "断了", StringComparison.Ordinal)
                 .Replace("断连", "断", StringComparison.Ordinal)
                 .Replace("掉连", "断", StringComparison.Ordinal)
                 .Replace("血量", "血", StringComparison.Ordinal)
                 .Replace("段落密度", "这段密度", StringComparison.Ordinal)
                 .Replace("段落", "段", StringComparison.Ordinal);

            // S 评级 / 评级 S / 评级是 S → S 级
            t = Regex.Replace(t, @"评级是\s*([SABCDX])", "$1 级");
            t = rating_suffix.Replace(t, "$1 级");
            t = rating_prefix.Replace(t, "$1 级");
            t = t.Replace("评级", "结算", StringComparison.Ordinal);

            // 连击 2784 → 2784 连；miss 5 个 → 5 miss
            t = combo_number.Replace(t, "$1 连");
            t = miss_number.Replace(t, "$1 miss");
            t = number_miss.Replace(t, "$1 miss");
            t = play_count.Replace(t, "打了 $1 次");

            return t;
        }
    }
}
