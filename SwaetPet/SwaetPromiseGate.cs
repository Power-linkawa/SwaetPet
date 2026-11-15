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
