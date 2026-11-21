using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SwaetPet
{
    /// <summary>
    /// **按天记的话题日记**（2026-11-20，用户：「上周和她聊的话题无法被记得了，长期记忆无效」）。
    ///
    /// 真机复现：11-20 22:32 他问「你还记得之前和你聊的那个哲学问题吗」，
    /// 她答「哲学问题？我这边真没这个印象」；而 11-14 23:57 她自己的那句
    /// 「按唯物主义这个说法……意识就会跟着出现」**还躺在 memory.json 里**。
    ///
    /// 为什么她拿不到：
    ///   • 短期历史（messages）只发最近 16 条，11-14 的原话根本到不了模型面前；
    ///   • 长期记忆（<see cref="SwaetMemory.LongTerm"/>）的压缩口径只留「稳定的偏好 / 规矩」，
    ///     按设计就把「聊过什么话题」丢掉了；
    ///   • 滚动摘要（<see cref="SwaetSummary"/>）本来该兜住这段，但它每重写一次就更短一点，
    ///     而且优先级只有 65，被 2600 字的上下文预算整块丢掉（一天日志里丢了 81 次）。
    /// 于是「上周聊过什么」**没有任何一处存着** —— 她只能如实说没印象。
    ///
    /// 这里补的是最笨、但不会丢的一层：每说一句就按**本地日期**记一条原话摘要（双方都记），
    /// 不调模型、不改写、不做摘要；一天最多 <see cref="MaxPerDay"/> 条，留 <see cref="KeepDays"/> 天。
    /// 他问「之前 / 上次 / 上周 / 记得吗」时，把对应日期的条目**原样**列进 system。
    ///
    /// ⚠️ 只记真聊天（kind=chat），不记打图事件 / 弹幕 / 她念过的数据：
    ///    那些进了日记只会让「上周聊过什么」变成一片成绩数字。
    /// </summary>
    public static class SwaetTopicDiary
    {
        /// <summary>一天最多记几条（超了丢最早的，保留当天最新的说法）。</summary>
        public const int MaxPerDay = 12;

        /// <summary>日记保留多少天（再多也不会被问到了，且别让记忆文件无限涨）。</summary>
        public const int KeepDays = 45;

        /// <summary>每条原话截多长（够认出话题，又不至于把整段回复塞进 system）。</summary>
        public const int SnippetChars = 46;

        /// <summary>「他在问以前的事」的触发词。</summary>
        private static readonly string[] recall_marks =
        {
            "记得", "记不记得", "还记得", "记得吗", "记不记得", "忘了", "忘记", "想起来", "想得起来",
            "聊过", "说过", "提过", "讲过",
            "上次", "上回", "之前", "以前", "上周", "上星期", "上个星期", "前几天", "那天", "那次",
            "什么话题", "聊了什么", "聊些什么", "都聊了",
        };

        /// <summary>把一条聊天记进日记；返回是否真的写入了（重复 / 场景 / 空串 → false）。</summary>
        public static bool Remember(SwaetMemory memory, ChatMessage? message)
        {
            if (memory == null || message == null)
                return false;

            if (message.IsScene || string.IsNullOrWhiteSpace(message.Content))
                return false;

            // 她念过数据的旧回答（逐字数字）不进日记：那不是话题，还会污染「上周聊了什么」。
            if (!message.IsUser && SwaetMemory.IsDataDump(message.Content))
                return false;

            // ★ 2026-11-21：她自己评论里的成绩（「0 miss，还 FC…」）也不算话题 ——
            //   记进日记只会在「上周聊过什么」里塞一串数字，还教她继续念。
            if (!message.IsUser && SwaetToneGate.CountMetrics(message.Content) >= 1)
                return false;

            // 直播间弹幕不是他说的，不能混进「你们聊过的事」。
            if (message.Content.StartsWith("〔直播间观众〕", StringComparison.Ordinal))
                return false;

            long at = AtOf(message);

            if (at <= 0)
                return false;

            DateTime day = DateTimeOffset.FromUnixTimeMilliseconds(at).LocalDateTime.Date;
            string key = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            if (memory.DayLog == null)
                memory.DayLog = new Dictionary<string, List<string>>();

            if (!memory.DayLog.TryGetValue(key, out var lines) || lines == null)
            {
                lines = new List<string>();
                memory.DayLog[key] = lines;
            }

            string line = (message.IsUser ? "他：" : "你：") + Snippet(message.Content);

            if (lines.Contains(line))
                return false;

            lines.Add(line);

            while (lines.Count > MaxPerDay)
                lines.RemoveAt(0);

            Prune(memory, day);
            return true;
        }

        /// <summary>
        /// 从现有短期历史里补记（读档时跑一次）。返回补了几条。
        ///
        /// 为什么要回填：这个功能是后加的，11-14 / 11-15 那两天的话只在 History 里；
        /// 不回填的话，「上周」永远空着 —— 而 History 一被裁剪就再也补不回来了。
        /// </summary>
        public static int Backfill(SwaetMemory? memory)
        {
            if (memory == null || memory.History == null)
                return 0;

            int added = 0;

            foreach (var m in memory.History)
            {
                if (Remember(memory, m))
                    added++;
            }

            if (added > 0)
                SwaetLog.Log($"[日记] 从短期记忆回填了 {added} 条按天话题（共 {memory.DayLog.Count} 天）");

            return added;
        }

        /// <summary>他这句话是不是在问「以前聊过的事」。</summary>
        public static bool LooksLikeRecallQuestion(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            return recall_marks.Any(k => text.Contains(k, StringComparison.Ordinal));
        }

        /// <summary>
        /// 他问的是哪段时间。默认最近 14 天；说「上周」就只给上周一～周日。
        /// 返回的是**本地日期**（含首尾）。
        /// </summary>
        public static (DateTime From, DateTime To) Range(string? text, DateTime today)
        {
            string t = text ?? "";
            DateTime day = today.Date;
            int sinceMonday = ((int)day.DayOfWeek + 6) % 7;   // 周一 = 0
            DateTime monday = day.AddDays(-sinceMonday);

            if (t.Contains("上上周", StringComparison.Ordinal))
                return (monday.AddDays(-14), monday.AddDays(-8));

            if (t.Contains("上周", StringComparison.Ordinal) || t.Contains("上星期", StringComparison.Ordinal)
                || t.Contains("上个星期", StringComparison.Ordinal))
                return (monday.AddDays(-7), monday.AddDays(-1));

            if (t.Contains("这周", StringComparison.Ordinal) || t.Contains("本周", StringComparison.Ordinal)
                || t.Contains("这星期", StringComparison.Ordinal))
                return (monday, day);

            if (t.Contains("前天", StringComparison.Ordinal))
                return (day.AddDays(-2), day.AddDays(-2));

            if (t.Contains("昨天", StringComparison.Ordinal))
                return (day.AddDays(-1), day.AddDays(-1));

            if (t.Contains("前几天", StringComparison.Ordinal) || t.Contains("最近", StringComparison.Ordinal))
                return (day.AddDays(-7), day);

            return (day.AddDays(-14), day);
        }

        /// <summary>
        /// 拼进 system 的日记块。
        /// <paramref name="full"/> = true（他明着问以前）→ 列 8 天、每天挑 3 条；
        /// false → 只列最近 2 天、每天 3 条，当背景用。
        /// 没有任何条目就返回空串。
        /// </summary>
        public static string BuildBlock(SwaetMemory? memory, string? query, bool full)
        {
            if (memory?.DayLog == null || memory.DayLog.Count == 0)
                return "";

            DateTime today = DateTime.Today;
            var (from, to) = full ? Range(query, today) : (today.AddDays(-2), today);

            var days = new List<(DateTime Day, List<string> Lines)>();

            foreach (var kv in memory.DayLog)
            {
                if (kv.Value == null || kv.Value.Count == 0)
                    continue;

                if (!DateTime.TryParseExact(kv.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                                           DateTimeStyles.None, out DateTime day))
                    continue;

                if (day < from.Date || day > to.Date)
                    continue;

                days.Add((day, kv.Value.Where(l => !string.IsNullOrWhiteSpace(l)).ToList()));
            }

            if (days.Count == 0)
                return "";

            days.Sort((a, b) => a.Day.CompareTo(b.Day));

            int maxDays = full ? 8 : 2;

            if (days.Count > maxDays)
                days = days.Skip(days.Count - maxDays).ToList();

            int perDay = 3;

            var sb = new StringBuilder();

            if (full)
                sb.AppendLine($"【你们以前聊过的事（按天记的，{from:MM-dd}～{to:MM-dd}；「他：」=主人，「你：」=你自己）】");
            else
                sb.AppendLine("【你们这两天聊过的事（按天记的，只是背景；「他：」=主人，「你：」=你自己）】");

            foreach (var (day, lines) in days)
            {
                // ★ 2026-11-21：日记里也可能躺着她以前那句「本来就该收 / 念一串成绩」——
                //   原样列出来等于自己教自己。列之前先洗成中性说法。
                var picked = PickForDay(lines, perDay)
                             .Select(l => SwaetToneGate.Sanitize(l).Trim())
                             .Where(l => l.Length > 0)
                             .ToList();

                string joined = string.Join("；", picked);

                if (joined.Length > 140)
                    joined = joined[..140].TrimEnd() + "…";

                sb.AppendLine($"- {day:MM-dd}：" + joined);
            }

            if (full)
            {
                sb.Append("⚠️ 这是**按天记下来的旧事**，不是他刚说的。他问「记得吗 / 之前 / 上周 / 上次 / 那天」"
                          + "就照这里答：先说出你们聊过什么，他追问再讲细节；**不许再说「我没这个印象」**"
                          + "（这里记着，说没印象就是没看记忆）。"
                          + "「你：」那些是**你自己当时说的**，别当成他说的；「他：」才是主人说的。");
            }
            else
            {
                sb.Append("⚠️ 只是背景，别主动翻旧账；他提起就接，没提起就别念。");
            }

            return sb.ToString().TrimEnd();
        }

        /// <summary>测试 / 排错用：某一天记了什么。</summary>
        public static IReadOnlyList<string> LinesOf(SwaetMemory? memory, DateTime day)
        {
            if (memory?.DayLog == null)
                return Array.Empty<string>();

            string key = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return memory.DayLog.TryGetValue(key, out var lines) && lines != null
                ? lines
                : Array.Empty<string>();
        }

        /// <summary>
        /// 一天里挑几条：**先保他说的（一天最多 2 条，均匀取）**，再保她最后说的那句。
        ///
        /// 为什么优先「他：」：被问「上周聊过什么」时，话题几乎都在他起的话头里；
        /// 她的回答只留**最后一条** —— 那常常是话题落点（11-14 最后一句就是「按唯物主义…意识…」）。
        /// </summary>
        private static List<string> PickForDay(List<string> lines, int count)
        {
            if (lines.Count <= count)
                return lines.ToList();

            var mine = lines.Where(l => l.StartsWith("他：", StringComparison.Ordinal)).ToList();
            var hers = lines.Where(l => l.StartsWith("你：", StringComparison.Ordinal)).ToList();

            var picked = new List<string>();

            if (mine.Count > 0)
                picked.AddRange(PickSpread(mine, Math.Min(2, Math.Min(count, mine.Count))));

            if (picked.Count < count && hers.Count > 0)
                picked.Add(hers[^1]);

            if (picked.Count < count)
            {
                foreach (string line in PickSpread(lines, count))
                {
                    if (!picked.Contains(line))
                        picked.Add(line);
                }
            }

            // 按当天的原顺序摆，读起来才像"那天先聊了什么、后来聊了什么"。
            return picked.OrderBy(lines.IndexOf).ToList();
        }

        /// <summary>一天里挑几条**均匀分布**的（保证当天最后聊的话题也能被看到）。</summary>
        private static List<string> PickSpread(List<string> lines, int count)
        {
            if (lines.Count <= count)
                return lines.ToList();

            if (count <= 1)
                return new List<string> { lines[^1] };

            var picked = new List<string>();

            for (int i = 0; i < count; i++)
            {
                int index = (int)Math.Round(i * (lines.Count - 1) / (double)(count - 1));
                picked.Add(lines[index]);
            }

            return picked.Distinct().ToList();
        }

        private static string Snippet(string text)
        {
            string t = text.Replace("\r", " ").Replace("\n", " ").Trim();

            while (t.Contains("  ", StringComparison.Ordinal))
                t = t.Replace("  ", " ", StringComparison.Ordinal);

            if (t.Length > SnippetChars)
                t = t[..SnippetChars].TrimEnd() + "…";

            return t;
        }

        /// <summary>老消息没有 atMs 时，退回按 when（"MM-dd HH:mm"）折算。</summary>
        private static long AtOf(ChatMessage m)
        {
            if (m.AtMs > 0)
                return m.AtMs;

            if (string.IsNullOrWhiteSpace(m.When))
                return 0;

            if (!DateTime.TryParseExact(m.When.Trim(), "MM-dd HH:mm", CultureInfo.InvariantCulture,
                                        DateTimeStyles.None, out DateTime t))
                return 0;

            DateTime now = DateTime.Now;
            var guess = new DateTime(now.Year, t.Month, t.Day, t.Hour, t.Minute, 0, DateTimeKind.Local);

            // 12 月底存 1 月初的 "when" 会落到明年 → 往回收一年。
            if (guess > now.AddDays(1))
                guess = guess.AddYears(-1);

            return new DateTimeOffset(guess).ToUnixTimeMilliseconds();
        }

        private static void Prune(SwaetMemory memory, DateTime today)
        {
            DateTime cut = today.AddDays(-KeepDays);

            foreach (string key in memory.DayLog.Keys.ToList())
            {
                if (!DateTime.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                                            DateTimeStyles.None, out DateTime day))
                {
                    memory.DayLog.Remove(key);
                    continue;
                }

                if (day < cut)
                    memory.DayLog.Remove(key);
            }
        }
    }
}
