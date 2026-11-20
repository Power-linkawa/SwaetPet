using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SwaetPet
{
    /// <summary>
    /// **滚动摘要**（用户 2026-10-24 第 1 条：「加滚动摘要」）。
    ///
    /// 以前的长期记忆是"攒够 44 条 → 把权重最低的 12 条压缩成 1~3 行"，
    /// 那是**记忆卫生**（防止旧成绩/旧数据占地方），不是"记得住这段日子聊过什么"：
    /// 一局图打下来，评论权重低，先被压掉的偏偏是日常对话。
    ///
    /// 这里单独维护一段**对话摘要**：
    ///   • 只看**真聊天**（不看作图评论 / 场景记录）；
    ///   • 永远保留最近 <see cref="KeepRecentChat"/> 条原话，不摘要（保证接得上眼前这几句）；
    ///   • 比这更早的聊天，每攒够 <see cref="MinNewChat"/> 条，就带着**旧摘要**一起重写成一段新摘要；
    ///   • 摘要进 system 的身份是「你们更早以前聊过的（你自己整理的）」，
    ///     和「他刚说的」严格分开 —— 不许拿摘要冒充原话。
    ///
    /// ⚠️ 摘要是**异步**更新的（失败就下次再试），不能卡住聊天；也不写任何游戏数据。
    /// </summary>
    public static class SwaetSummary
    {
        /// <summary>
        /// 摘要口径版本（2026-11-20）。
        ///
        /// v0：只留「稳定的偏好 / 计划 / 关系变化」，话题被当成一次性内容丢掉 ——
        ///     真机滚了十几轮后只剩 80 字「主人叫 Ekiro，玩音游」，
        ///     于是他问「之前聊的那个哲学问题」时摘要里一个字都没有。
        /// v1：**按日期保留聊过的话题**（哪怕只是随口聊的哲学 / 音乐 / 动画）。
        /// 读档发现版本更低 → 清空摘要和游标，按新口径重滚（见 <see cref="SwaetMemory.Load"/>）。
        /// </summary>
        public const int CurrentVersion = 1;

        /// <summary>至少攒了这么多条"还没摘要过的"旧聊天，才值得再花一次接口。</summary>
        public const int MinNewChat = 8;

        /// <summary>最近这么多条真聊天**永远保留原话**，不进摘要（否则眼前的事会被压成一句话）。</summary>
        public const int KeepRecentChat = 12;

        /// <summary>一次最多喂多少条给摘要器（省 token，也避免它写成流水账）。</summary>
        public const int MaxBatch = 14;

        /// <summary>摘要最长多少字（再长就只是换一种方式塞满上下文）。</summary>
        public const int MaxChars = 600;

        public const string SystemPrompt =
            "你是对话摘要器。把「旧摘要」和「这一批新对话」合并成一段**更早以前的对话摘要**。\n"
            + "**必须留下**：① 你们**聊过的话题**（哪怕只是随口聊的哲学、音乐、动画、新闻，"
            + "写清**日期**，例如「11-14 聊了唯物主义和死后意识去哪」）；"
            + "② 主人明确说过的事实 / 偏好 / 计划 / 约定；③ 关系或情绪上的明显变化。\n"
            + "可以丢：某一局的具体成绩数字、当时的天气、重复的客套。\n"
            + "输出纯文本一段，不超过三百字；**按时间顺序**写；不要标题、不要编号、不要解释；"
            + "**不许编对话里没有的事**，拿不准就不写。";

        /// <summary>现在该不该更新摘要（纯函数，测试直接调）。</summary>
        public static bool ShouldUpdate(SwaetMemory? memory)
        {
            if (memory == null)
                return false;

            var chat = ChatOnly(memory);

            if (chat.Count < KeepRecentChat + MinNewChat)
                return false;

            int older = chat.Count - KeepRecentChat;
            int fresh = 0;

            for (int i = 0; i < older; i++)
            {
                if (chat[i].AtMs > 0 && chat[i].AtMs > memory.SummaryUntilMs)
                    fresh++;
            }

            return fresh >= MinNewChat;
        }

        /// <summary>挑这一批要摘要的旧聊天（最近 12 条不动；只取还没摘要过的）。</summary>
        public static List<ChatMessage> PickBatch(SwaetMemory? memory)
        {
            if (memory == null)
                return new List<ChatMessage>();

            var chat = ChatOnly(memory);
            var batch = new List<ChatMessage>();

            int older = Math.Max(0, chat.Count - KeepRecentChat);

            for (int i = 0; i < older && batch.Count < MaxBatch; i++)
            {
                if (chat[i].AtMs > 0 && chat[i].AtMs > memory.SummaryUntilMs)
                    batch.Add(chat[i]);
            }

            return batch;
        }

        /// <summary>拼给摘要器的 user：旧摘要 + 这一批对话。</summary>
        public static string BuildUser(SwaetMemory memory, List<ChatMessage> batch)
        {
            var sb = new StringBuilder();

            sb.AppendLine("【已有的更早摘要】");
            sb.AppendLine(string.IsNullOrWhiteSpace(memory.RollingSummary)
                ? "（还没有）"
                : memory.RollingSummary.Trim());
            sb.AppendLine();
            sb.AppendLine("【这一批新对话（按时间；主人 / 你）】");

            foreach (var m in batch)
            {
                if (string.IsNullOrWhiteSpace(m.Content))
                    continue;

                string who = m.IsUser ? "主人" : "你";
                string text = m.Content.Replace("\n", " ").Trim();

                if (text.Length > 120)
                    text = text[..120] + "…";

                // ★ 2026-11-20：带上日期。不带日期的话，摘要里写不出「11-14 聊了唯物主义」，
                //   他问「上周」时摘要就没法对上。
                string when = string.IsNullOrWhiteSpace(m.When) ? "" : "[" + m.When.Trim() + "] ";
                sb.AppendLine($"{when}{who}：{text}");
            }

            sb.AppendLine();
            sb.Append("把上面的旧摘要和这批新对话**合并**成一段新的更早摘要。"
                      + "**每一批里聊到的话题都要留下名字**（哪怕只是随口聊的哲学 / 音乐 / 动画），"
                      + "最好带上日期（如「11-14 聊了唯物主义和死后意识」）；"
                      + "别把话题当成一次性内容删掉。不超过三百字。");
            return sb.ToString();
        }

        /// <summary>把模型输出清洗成能存的一段摘要；没东西就返回空串。</summary>
        public static string Clean(string? reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return "";

            string t = reply!.Trim();

            foreach (string prefix in new[] { "摘要：", "摘要:", "更早摘要：", "更早摘要:" })
            {
                if (t.StartsWith(prefix, StringComparison.Ordinal))
                    t = t[prefix.Length..].Trim();
            }

            t = t.Replace("\r\n", "\n").Replace("\r", "\n");

            // 模型偶尔会写成列表 / 带标题；摘要只要一段话，去掉行首符号。
            var lines = t.Split('\n')
                         .Select(l => l.Trim().TrimStart('-', '·', '*', '#', ' '))
                         .Where(l => l.Length > 0)
                         .ToList();

            if (lines.Count == 0)
                return "";

            t = string.Join(" ", lines);

            if (t.Length > MaxChars)
                t = t[..MaxChars].TrimEnd() + "…";

            return t;
        }

        /// <summary>写进记忆；返回摘要长度（0 = 没写）。</summary>
        public static int Apply(SwaetMemory memory, string? reply, List<ChatMessage> batch)
        {
            string clean = Clean(reply);

            if (clean.Length == 0 || batch.Count == 0)
                return 0;

            memory.RollingSummary = clean;
            memory.SummaryVersion = CurrentVersion;

            long newest = memory.SummaryUntilMs;

            foreach (var m in batch)
            {
                if (m.AtMs > newest)
                    newest = m.AtMs;
            }

            memory.SummaryUntilMs = newest > 0 ? newest : DateTimeOffset.Now.ToUnixTimeMilliseconds();
            memory.Save();

            SwaetLog.Log($"[摘要] 更早的对话已更新（{clean.Length} 字 / 覆盖 {batch.Count} 条）");
            return clean.Length;
        }

        /// <summary>拼进 system 的摘要块；没有摘要就返回空串。</summary>
        public static string Block(SwaetMemory? memory)
        {
            if (memory == null || string.IsNullOrWhiteSpace(memory.RollingSummary))
                return "";

            var sb = new StringBuilder();
            sb.AppendLine("【你们更早以前聊过的（这是你自己整理的摘要，不是原话）】");
            sb.AppendLine(memory.RollingSummary.Trim());
            sb.Append("⚠️ 这些是**更早**的事，别当成他刚说的；只在他问起、或者接得上时才用，");
            sb.Append("也别把摘要里的说法当原话复述。");
            sb.Append("他问「之前 / 上周 / 上次聊过什么」时，**先在这里找**，找到就说出来，别直接说没印象。");

            return sb.ToString();
        }

        /// <summary>测试用：清掉摘要状态（不碰别的记忆）。</summary>
        public static void Clear(SwaetMemory memory)
        {
            memory.RollingSummary = "";
            memory.SummaryUntilMs = 0;
        }

        private static List<ChatMessage> ChatOnly(SwaetMemory memory)
            => memory.History.Where(m => !m.IsScene && !string.IsNullOrWhiteSpace(m.Content)).ToList();
    }
}
