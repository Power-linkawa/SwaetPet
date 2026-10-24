using System;
using System.Collections.Generic;

namespace SwaetPet
{
    /// <summary>
    /// 「他问的是正事，你却突然来一句感情/撒娇」闸门。
    ///
    /// 用户反馈（2026-10-03）：「总是出现**不合时宜的对话** —— 和她讨论图的难度时她时不时蹦出一句
    /// 「才没有更喜欢你」，要让**上下文联系更通顺**一些」。
    ///
    /// 根因（两处叠加）
    ///   1. `Persona.BuildSystem` 把 <see cref="SwaetLines.StyleSamples"/> 当
    ///      「【你这一档平时说话的语气（参考）】」喂给她，而 `close` 档的样例里就有
    ///      「（脸红）……我、我才没有更喜欢你呢！」（`SwaetLines.cs` 的 `tierUp`）——
    ///      模型把**样例台词当内容**抄进了难度回答；
    ///   2. 提示词还写着「带上情绪：…害羞…」「大部分回复里放一个括号动作」，
    ///      等于鼓励她在任何话题上都加一句情绪化的台词。
    ///
    /// 修法：① **问正事时不喂样例台词**（`Persona.BuildSystem(..., answerMode: true)`）；
    ///       ② 代码层闸门（本类）：他问的是**游戏里的事**（难度/数据/键型/能不能打…）时，
    ///          她的回答里**不许**出现感情/撒娇那类与问题无关的话 → 重说一次。
    ///
    /// ⚠️ 只在「他问的是游戏里的事」时拦：他自己在聊感情、或者日常闲聊时，
    ///    这些话本来就是人设的一部分，**不拦**（宁可少拦，也别把正常撒娇拦掉）。
    /// </summary>
    public static class SwaetOffTopicGate
    {
        /// <summary>
        /// 感情/撒娇类的说法 —— 在"他问正事"的语境里出现就是不合适。
        /// 都是**成词**的写法（不会因为出现单个「心」「亲」字就误拦）。
        /// </summary>
        private static readonly string[] noise =
        {
            "喜欢你", "喜欢上你", "最喜欢你", "才没有更喜欢", "才不是喜欢",
            "告白", "表白", "害羞", "脸红", "沦陷", "撒娇",
            "抱抱", "抱住", "亲亲", "亲你", "亲一下", "摸头", "心疼你",
            "想你", "想你了", "恋爱", "心动", "害羞了",
        };

        /// <summary>她这句里有没有「不合时宜的感情台词」（返回原样短语，便于日志/重说提醒）。</summary>
        public static List<string> FindRelationshipNoise(string? reply)
        {
            var hits = new List<string>();

            if (string.IsNullOrEmpty(reply))
                return hits;

            foreach (string mark in noise)
            {
                if (reply!.Contains(mark, StringComparison.Ordinal))
                    hits.Add(mark);
            }

            return hits;
        }

        /// <summary>这段文字里有没有这类台词（给记忆卫生用：别让它当范文）。</summary>
        public static bool HasRelationshipNoise(string? text) => FindRelationshipNoise(text).Count > 0;

        /// <summary>重生成时追加在她那句话后面的提醒。</summary>
        public static string BuildWarning(List<string> hits, string? currentMapName)
        {
            string who = string.IsNullOrWhiteSpace(currentMapName) ? "现在这张图" : $"现在这张图（「{currentMapName}」）";

            return $"\n\n（⚠️ 主人这一句问的是**{who}的事**，可你上一句里冒出了：{string.Join("、", hits)} —— "
                   + "那**跟他的问题没关系**，是**不合时宜**的。\n"
                   + "**重说一句**：**先把他问的说清楚**（数据 / 判断 / 回答），"
                   + "情绪可以有，但**必须是跟这件事有关的**（惊讶 / 嫌弃 / 起哄都行）；"
                   + "**不许**在回答里提关系、感情、害羞、撒娇这些 —— 他没在聊这个。"
                   + "1~2 句、不超过 80 字。）";
        }
    }
}
