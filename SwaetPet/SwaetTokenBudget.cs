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
                return 100;

            // 问难度 / 分段 / 键型：模型要先想再报，500 在「自适应思考」下会被思维链吃光。
            // 真机日志里多次出现 finish_reason=length + reasoning_content、正文为空，
            // 她只能走本地兜底 —— 用户看到的就是「没回答 / 没去搜」。
            if (dataQuestion)
                return 900;

            // 账号 / 好友 / 推荐难度：答案短，但也可能触发思考；给足余量，别让正文被吃。
            if (profileQuestion)
                return 600;

            int byInfo = infoScore switch
            {
                <= 0 => 200,
                <= 1 => 240,
                <= 3 => 320,
                <= 5 => 400,
                _ => 460,
            };

            // 目标字数 × 2 + 60：80 字的目标给 220 左右，110 字给 280 左右。
            int byLength = Math.Clamp(targetChars * 2 + 60, 160, 520);

            return Math.Clamp(Math.Max(byInfo, byLength), 160, 520);
        }

        /// <summary>
        /// 自动评论的 max_tokens。
        ///
        /// ★ 2026-11-21（用户第 1 条）：判断类（结算 / 开局 / 段落 / 准度回升）要开思考，
        ///   思维链会吃额度 —— 结算给 600，其余判断类 400；事件类（断连 / miss / 残血）
        ///   要快、不开思考，200 就够。
        /// </summary>
        public static int Comment(string? sceneType)
        {
            if (sceneType == "finish")
                return 600;

            if (sceneType is "start" or "section" or "accrise" or "pattern")
                return 400;

            return 200;
        }

        /// <summary>
        /// 这次带多少条历史原话：
        ///   • 问数据 / 账号 / 谱面 → 24 条（怕他提“刚才那张 / 前面说的”）；
        ///   • 日常闲聊 → 20 条（约 10 轮，接话和连续感更稳；再多就会把旧话全背一遍）。
        /// 更早的内容仍由当前话题 / 重要旧话 / 长期记忆 / 滚动摘要兜底。
        /// </summary>
        public static int History(bool needsFullContext) => needsFullContext ? 24 : 20;
    }
}
