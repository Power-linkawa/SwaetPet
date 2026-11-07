using System;

namespace SwaetPet
{
    /// <summary>
    /// 按「这句话有多少信息 / 要不要报数据」决定这次最多生成多少 token。
    ///
    /// 2026-11-07 用户建议：「正常聊天按照信息量来使用不同量的 token 来回答」。
    /// 以前所有聊天都发 `max_tokens=500`，回一句「嗯」也留 500 额度；
    /// 虽然不一定会用完，但模型偶尔会把它写成一段，成本也不可控。
    ///
    /// ⚠️ 这里只调**输出额度**，不动输入上下文；数据问答仍然给足 500，
    ///    避免把难度/分段报告截断。
    /// </summary>
    public static class SwaetTokenBudget
    {
        /// <summary>聊天这一轮的 max_tokens。</summary>
        public static int Chat(int infoScore, int targetChars, bool dataQuestion, bool profileQuestion, bool quiet)
        {
            if (quiet)
                return 80;

            // 问难度 / 分段 / 键型 / 账号：报告可能超过一两句，给足。
            if (dataQuestion)
                return 500;

            if (profileQuestion)
                return 220;

            int byInfo = infoScore switch
            {
                <= 0 => 100,
                <= 1 => 140,
                <= 3 => 200,
                <= 5 => 280,
                _ => 360,
            };

            // 目标字数 × 2 + 40：80 字的目标给 200 左右，110 字给 260 左右。
            int byLength = Math.Clamp(targetChars * 2 + 40, 100, 420);

            return Math.Clamp(Math.Max(byInfo, byLength), 100, 420);
        }

        /// <summary>自动评论的 max_tokens（评论本来就要求 45~60 字）。</summary>
        public static int Comment(string? sceneType)
            => sceneType == "finish" ? 180 : 120;

        /// <summary>
        /// 这次带多少条历史原话：
        ///   • 问数据 / 账号 / 谱面 → 24 条（怕他提“刚才那张 / 前面说的”）；
        ///   • 日常闲聊 → 16 条（约 8 轮，够接话，也不至于把旧话全背一遍）。
        /// 更早的内容仍由当前话题 / 重要旧话 / 长期记忆 / 滚动摘要兜底。
        /// </summary>
        public static int History(bool needsFullContext) => needsFullContext ? 24 : 16;
    }
}
