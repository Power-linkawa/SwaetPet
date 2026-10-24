using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// 「她搬了**别的图的名字**过来」闸门 —— 和 <see cref="SwaetNumberGate"/>（数字）、
    /// <see cref="SwaetPatternGate"/>（键型词）、<see cref="SwaetTierGate"/>（档位名）凑成一套。
    ///
    /// 真机实锤（2026-10-02 15:46→15:48，`1790926932.runtime.log`）：
    /// ```
    /// 07:46:35 她说：Murumo's Hard 才 3.35 星…                      ← 图名进了历史
    /// 07:47:48 她说：这张 3.35 星，Murumo's Hard。键型是 HB 加 chordjack…   ← 已经换成别的图了，名字照搬
    /// 07:48:30 她说：Murumo's Hard 这张，3.35 星，键型是 HB 加 chordjack…   ← 换第三张图还在说 Murumo
    /// ```
    /// 那条旧回答**没有数字、没有档位名** → 数字闸门/档位名闸门都看不见它、
    /// 记忆卫生也认不出它 → 它就留在历史里当"我说过的话"，被她一遍遍复述。
    ///
    /// 判据（不需要任何词表，**用她自己的旧话当词源**）：
    ///   把**她自己以前说过、而这一次没给过她**的英文词（≥4 字母，图名/曲名/难度名都是这个形状）
    ///   收集起来；她这次的回答里再出现这些词 → 判定她在搬旧图的名字。
    ///
    /// ⚠️ 只拦"她自己曾经说过、而现在没给"的词：她说这次上下文里的词（键型、档位、曲名）一律放行，
    ///    所以不会因为"说了个英文词"就误拦。
    /// </summary>
    public static class SwaetStaleNameGate
    {
        /// <summary>英文词的样子（图名 / 曲名 / 难度名 / 键型名都是这样）：≥4 个字母，允许 `' ’ -`。</summary>
        private static readonly Regex word_re = new(@"[A-Za-z][A-Za-z'’\-]{3,}", RegexOptions.Compiled);

        /// <summary>
        /// 聊天里天天出现的英文/缩写，**不**当"图名"看（宁可少拦，也别误伤正常说话）。
        /// 真正会出问题的都是 `Murumo` / `Akasha` / `ADVANCED` 这种**专名**。
        /// </summary>
        private static readonly string[] chatty =
        {
            "yeah", "hmm", "well", "please", "sorry", "thanks", "thank", "rank", "good",
            "luck", "nice", "cool", "okay", "wait", "really", "just", "like", "this", "that",
            "with", "your", "okay", "fine", "more", "less", "much", "very", "also", "then",
            "than", "from", "have", "will", "would", "could", "should", "what", "when",
            "where", "which", "there", "here", "they", "them", "best", "only", "even",
            "ever", "never", "again", "still", "haha", "lol", "wow", "hey", "bye",
            // 曲名里的通用词（真机日志里 `feat` 被当成"旧图名"过一次）：
            // 它们既不是专名、也不该让她的回答被拦下。
            "feat", "ver", "version", "cut", "remix", "edit", "inst", "size", "extended",
            "original", "short", "full", "game", "mix", "kbps", "video",
        };

        private static bool isChatty(string word) =>
            Array.IndexOf(chatty, word.ToLowerInvariant()) >= 0;

        /// <summary>去掉所有格尾巴：`Murumo's` → `Murumo`（她可能带也可能不带）。</summary>
        private static string bare(string word)
        {
            string w = word.Trim('\'', '’', '-', '.');

            if (w.EndsWith("'s", StringComparison.OrdinalIgnoreCase)
                || w.EndsWith("’s", StringComparison.OrdinalIgnoreCase))
                w = w.Substring(0, w.Length - 2);

            return w;
        }

        /// <summary>
        /// 从她**以前说过的回答**里收集「这一次没给过她」的英文词。
        ///
        /// <paramref name="allowedText"/> = 她这一次真正看到的文本
        /// （system 的难度行/键型明细/人格文本 + 主人说过的话 + 主人这一句）。
        /// </summary>
        public static List<string> StaleWords(IEnumerable<string?> oldAssistantTexts, string? allowedText)
        {
            var stale = new List<string>();

            if (oldAssistantTexts == null)
                return stale;

            string allowed = allowedText ?? "";

            foreach (string? text in oldAssistantTexts)
            {
                if (string.IsNullOrWhiteSpace(text))
                    continue;

                foreach (Match m in word_re.Matches(text!))
                {
                    string word = bare(m.Value);

                    if (word.Length < 4 || isChatty(word))
                        continue;

                    if (allowed.Contains(word, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (!stale.Contains(word))
                        stale.Add(word);
                }
            }

            return stale;
        }

        /// <summary>她这次的回答里有没有用到这些"旧名字"。</summary>
        public static List<string> FindStale(string? reply, List<string> staleWords)
        {
            var hits = new List<string>();

            if (string.IsNullOrEmpty(reply) || staleWords == null || staleWords.Count == 0)
                return hits;

            foreach (string word in staleWords)
            {
                if (word.Length < 4)
                    continue;

                if (reply!.Contains(word, StringComparison.OrdinalIgnoreCase))
                    hits.Add(word);
            }

            return hits;
        }

        /// <summary>这条旧回答要不要**从这次的请求里去掉**（它提到了别的图的名字 → 只会被复述）。</summary>
        public static bool ShouldDrop(string? oldAssistantText, List<string> staleWords) =>
            FindStale(oldAssistantText, staleWords).Count > 0;

        /// <summary>
        /// 不删轮次，原位换成这一句（用户 2026-10-24「上下文能力不够强」）：
        /// 整条删掉会让下一句主人话失去前文（"这张？"变成没有指代对象），保留占位才知道"这里她提过一张图"。
        /// </summary>
        public const string Placeholder = "（你在这里提过另一张图的名字，这次不许再说那个名字）";

        /// <summary>重生成时追加在她那句话后面的提醒。</summary>
        public static string BuildWarning(List<string> stale, string? currentMapName)
        {
            string who = string.IsNullOrWhiteSpace(currentMapName)
                ? "现在这张图"
                : $"现在这张图「{currentMapName}」";

            return $"\n\n（⚠️ 你这句话里出现了 {string.Join("、", stale)} —— "
                   + "那是**你以前说过的那张图**的名字，**这一次的数据里根本没有它**。\n"
                   + $"主人问的是**{who}**。**重说一句**：图名/曲名/难度名**只许用这一次上下文里给的那个**"
                   + "（一个字都别改），旧图的名字、旧图的数据一个字都不许提；"
                   + "数据也照这一次给的报。1~2 句、不超过 80 字。）";
        }
    }
}
