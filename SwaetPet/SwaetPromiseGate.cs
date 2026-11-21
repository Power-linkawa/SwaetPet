using System;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// **不许假装在后台干活**（2026-11-14 真机）。
    ///
    /// 用户让她「在谱面库里找一首同曲风的」，她没有这个后台任务，
    /// 却连续几分钟回「在翻 / 快好了 / 就差最后两首 / 别催」——
    /// 这不是人设里的嘴硬，是**用假进度骗人**。
    ///
    /// 这里只拦“没有真实检索 / 没有真实本地结果，却宣称在翻、快好了”的句子；
    /// 真搜过、真读了本地资料时不管。
    /// </summary>
    public static class SwaetPromiseGate
    {
        private static readonly Regex progress = new(
            @"(还在翻|在翻|我去翻|我翻|翻到|翻完|翻得|翻了半天|翻半天|翻了一圈|还差|就差|"
            + @"快好了|马上就好|等我一下|再等我|最后[两几]?首|对完|捋一遍|别催|"
            + @"正在(翻|找|查)|稍等|再给我.{0,3}(分钟|秒)|翻没翻|坐这儿半天|心里没数)",
            RegexOptions.Compiled);

        /// <summary>被抓包后还在嘴硬 / 反问 / 装委屈的说法。</summary>
        private static readonly Regex defensive = new(
            @"(翻没翻|心里没数|害我翻|坐这儿半天|我没骗|真在翻|你这话说得|你就这么凶|至于吗)",
            RegexOptions.Compiled);

        /// <summary>这句像不像在假装“后台正在处理”。</summary>
        public static string? Find(string? reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return null;

            var m = progress.Match(reply!);
            return m.Success ? m.Value : null;
        }

        /// <summary>他被抓包后，她是不是还在嘴硬 / 反问 / 装委屈。</summary>
        public static bool IsDefensive(string? reply)
            => !string.IsNullOrWhiteSpace(reply) && defensive.IsMatch(reply!);

        /// <summary>被抓包时的重说提示：让她自己认，不用固定台词。</summary>
        public static string ApologyHint(bool localMapStyle)
            => "\n\n（⚠️ 他刚抓到你根本没在查 / 只是拿假进度拖他。**先用你自己的话认**"
               + "（别反问「你心里没数」、别装委屈、别把自己说成受害者），"
               + "再说你现在**真能做什么**"
               + (localMapStyle
                   ? "（只能按标签 / 星数 / 键数查，查不到就说没有）。"
                   : "（给他一个具体条件，现在就能查；查不到就直说）。")
               + "一两句，别背现成模板。）";

        /// <summary>假进度被抓后的重说提示：如实说能力边界，但用自己的话。</summary>
        public static string HonestHint(bool localMapStyle)
            => "\n\n（⚠️ 你上一句说「还在翻 / 快好了」——可这一轮你**没有真实检索、也没有本地结果**，"
               + "你根本没有后台任务。**用你自己的话**如实说这一点，再给他一个你现在真能做的办法"
               + (localMapStyle
                   ? "（按标签 / 星数 / 键数查；标签里没有就说没有）。"
                   : "（让他给一个具体条件，你现在就查；查不到就直说）。")
               + "别用「我这边没法…」这句固定话，一两句。）";

        /// <summary>被抓包时先认错，再说现在真能做什么。</summary>
        public static string Apology(bool localMapStyle)
        {
            if (localMapStyle)
            {
                return "刚才说在翻是我不对，我确实没有后台任务，也没真的翻你的谱库。"
                       + "你要找同曲风的话，给我一个标签词（比如 happy hardcore），我现在按标签查；查不到我就说没有。";
            }

            return "刚才说在查是我不对，我确实没有后台任务。你给我一个具体条件，我现在就查；查不到就直说。";
        }

        /// <summary>被拦下后用的实话；<paramref name="localMapStyle"/> 时点明只能按标签查。</summary>
        public static string Honest(bool localMapStyle)
        {
            if (localMapStyle)
            {
                return "我这边没法在后台一直翻你的谱库。你给个具体标签（比如 happy hardcore / techcore）"
                       + "或者星数范围，我现在按标签查；标签里没有，我就直说没有。";
            }

            return "我这边没法在后台一直弄这个；你给我一个具体条件，我现在就查，查不到就直说。";
        }
    }
}
