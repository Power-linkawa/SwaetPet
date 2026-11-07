using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace SwaetPet
{
    /// <summary>
    /// **对话反馈闭环**（2026-11-07）。
    ///
    /// 用户要求「好例子进示例库，坏例子进测试集」：
    ///   • 他说「刚才那句不错」→ 把上一轮（他的话 + 她的回答）存成好例子，
    ///     并立刻进 <see cref="SwaetExampleBank"/> 的运行时示例库（下次同类场合会用到）；
    ///   • 他说「刚才那句不像人话 / 太长 / 像客服」→ 存成坏例子，并追加到
    ///     `feedback_bad.md`（下次补测试时直接按这份清单写用例）；
    ///   • 「你收到多少反馈」→ 直接报数量，不经过模型。
    ///
    /// ⚠️ 不自动改编译后的测试代码 —— 那需要重新构建；这里只把坏例子落成
    ///    可读的用例清单。好例子也不是无条件进 prompt：带数字 / 键型词 /
    ///    机制词的会被 <see cref="SwaetExampleBank.AddLearned"/> 拒掉。
    /// </summary>
    public static class SwaetFeedback
    {
        public sealed class Item
        {
            public string Kind = "";
            public string User = "";
            public string Reply = "";
            public string Tags = "";
            public string Note = "";
            public long At;
        }

        public sealed class Store
        {
            public int Version { get; set; } = 1;
            public List<Item> Good { get; set; } = new();
            public List<Item> Bad { get; set; } = new();
        }

        private static Store store = new();
        private static string storePath = "";
        private static string badPath = "";

        private static readonly JsonSerializerOptions jsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            IncludeFields = true,
        };

        public static int GoodCount => store.Good.Count;
        public static int BadCount => store.Bad.Count;
        public static IReadOnlyList<Item> Good => store.Good;
        public static IReadOnlyList<Item> Bad => store.Bad;

        public static void Load(string path, string badMarkdownPath)
        {
            storePath = path ?? "";
            badPath = badMarkdownPath ?? "";
            store = new Store();

            SwaetExampleBank.ResetLearnedForTests();

            try
            {
                if (string.IsNullOrWhiteSpace(storePath) || !File.Exists(storePath))
                    return;

                var loaded = JsonSerializer.Deserialize<Store>(File.ReadAllText(storePath, Encoding.UTF8), jsonOptions);

                if (loaded != null)
                {
                    store.Good = loaded.Good ?? new List<Item>();
                    store.Bad = loaded.Bad ?? new List<Item>();
                }

                // 好例子恢复进运行时示例库；不合法（数字/术语/太长）的会被静默跳过。
                foreach (var item in store.Good)
                {
                    if (item == null)
                        continue;

                    SwaetExampleBank.AddLearned(item.User, item.Reply, SplitTags(item.Tags));
                }

                SwaetLog.Log($"[反馈] 读档：好例子 {store.Good.Count} 条 / 待改 {store.Bad.Count} 条");
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[反馈] 读档失败（这次按没有反馈处理）");
            }
        }

        public static void Save()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(storePath))
                    return;

                string dir = Path.GetDirectoryName(storePath) ?? "";

                if (dir.Length > 0 && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                File.WriteAllText(storePath, JsonSerializer.Serialize(store, jsonOptions), new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[反馈] 保存失败");
            }
        }

        public static void ResetForTests()
        {
            store = new Store();
            storePath = "";
            badPath = "";
            SwaetExampleBank.ResetLearnedForTests();
        }

        /// <summary>
        /// 这句话是不是在给上一句反馈 / 查反馈。
        /// 是 → 返回 true，并给出她该说的一句；不是 → false。
        /// </summary>
        public static bool TryHandle(string? text, SwaetMemory? memory, out string reply)
        {
            reply = "";

            if (string.IsNullOrWhiteSpace(text))
                return false;

            string t = text!.Trim();

            if (IsQuery(t))
            {
                reply = $"记着 {GoodCount} 条好的、{BadCount} 条要改的。";
                return true;
            }

            bool refers = t.Contains("刚才", StringComparison.Ordinal)
                          || t.Contains("上一句", StringComparison.Ordinal)
                          || t.Contains("这句", StringComparison.Ordinal)
                          || t.Contains("你刚才", StringComparison.Ordinal);

            if (!refers)
                return false;

            bool bad = LooksBad(t);
            bool good = !bad && LooksGood(t);

            if (!bad && !good)
                return false;

            if (memory == null)
                return false;

            var exchange = LastExchange(memory);

            if (exchange == null)
            {
                reply = "你还没听我说什么呢。";
                return true;
            }

            var (userText, replyText) = exchange.Value;
            var state = SwaetDialogueState.From(userText);
            var tags = state.Tags.Concat(new[] { "learned" }).Distinct(StringComparer.Ordinal).ToArray();

            var item = new Item
            {
                Kind = good ? "good" : "bad",
                User = Clip(userText, 200),
                Reply = Clip(replyText, 200),
                Tags = string.Join(",", tags),
                Note = bad ? "标为要改" : "标为不错",
                At = DateTimeOffset.Now.ToUnixTimeMilliseconds(),
            };

            if (good)
            {
                store.Good.RemoveAll(x => x.User == item.User && x.Reply == item.Reply);
                store.Good.Add(item);

                while (store.Good.Count > 50)
                    store.Good.RemoveAt(0);

                bool learned = SwaetExampleBank.AddLearned(item.User, item.Reply, tags);
                Save();

                SwaetLog.Log($"[反馈] 好例子 +1（进示例库={learned}）：{item.User} → {item.Reply}");
                reply = learned
                    ? "行，这句我记下了，以后多按这个来。"
                    : "行，这句我记下了；不过它带了数据，我先不放进示例里。";
                return true;
            }

            store.Bad.RemoveAll(x => x.User == item.User && x.Reply == item.Reply);
            store.Bad.Add(item);

            while (store.Bad.Count > 200)
                store.Bad.RemoveAt(0);

            Save();
            AppendBadMarkdown(item);

            SwaetLog.Log($"[反馈] 要改的 +1：{item.User} → {item.Reply}");
            reply = "好，我改。下次不这么说了。";
            return true;
        }

        private static (string User, string Reply)? LastExchange(SwaetMemory memory)
        {
            var transcript = memory.Transcript;

            if (transcript == null || transcript.Count == 0)
                return null;

            int replyIndex = -1;

            for (int i = transcript.Count - 1; i >= 0; i--)
            {
                var m = transcript[i];

                if (!m.IsUser && !string.IsNullOrWhiteSpace(m.Content))
                {
                    replyIndex = i;
                    break;
                }
            }

            if (replyIndex < 0)
                return null;

            string replyText = transcript[replyIndex].Content;

            for (int i = replyIndex - 1; i >= 0; i--)
            {
                var m = transcript[i];

                if (m.IsUser && !m.IsScene && !string.IsNullOrWhiteSpace(m.Content))
                    return (m.Content, replyText);
            }

            return null;
        }

        private static bool IsQuery(string t) =>
            t.Contains("收到多少反馈", StringComparison.Ordinal)
            || t.Contains("你记了多少反馈", StringComparison.Ordinal)
            || t.Contains("有多少反馈", StringComparison.Ordinal)
            || t.Contains("反馈记录", StringComparison.Ordinal);

        private static bool LooksGood(string t) =>
            t.Contains("不错", StringComparison.Ordinal)
            || t.Contains("像人", StringComparison.Ordinal)
            || t.Contains("自然", StringComparison.Ordinal)
            || t.Contains("这句好", StringComparison.Ordinal)
            || t.Contains("刚才那句好", StringComparison.Ordinal)
            || t.Contains("可以", StringComparison.Ordinal);

        private static bool LooksBad(string t) =>
            t.Contains("不像人话", StringComparison.Ordinal)
            || t.Contains("像客服", StringComparison.Ordinal)
            || t.Contains("太官方", StringComparison.Ordinal)
            || t.Contains("太生硬", StringComparison.Ordinal)
            || t.Contains("太长", StringComparison.Ordinal)
            || t.Contains("没接话", StringComparison.Ordinal)
            || t.Contains("重复", StringComparison.Ordinal)
            || t.Contains("不行", StringComparison.Ordinal)
            || t.Contains("别这样说", StringComparison.Ordinal);

        private static void AppendBadMarkdown(Item item)
        {
            if (string.IsNullOrWhiteSpace(badPath))
                return;

            try
            {
                string dir = Path.GetDirectoryName(badPath) ?? "";

                if (dir.Length > 0 && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var sb = new StringBuilder();
                sb.AppendLine("## " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
                sb.AppendLine("- 他：" + OneLine(item.User));
                sb.AppendLine("- 她：" + OneLine(item.Reply));
                sb.AppendLine("- 标签：" + item.Tags);
                sb.AppendLine();

                File.AppendAllText(badPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[反馈] 坏例子写文件失败");
            }
        }

        private static string[] SplitTags(string? tags) =>
            string.IsNullOrWhiteSpace(tags)
                ? Array.Empty<string>()
                : tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        private static string Clip(string? text, int max)
        {
            string t = (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            return t.Length > max ? t[..max] : t;
        }

        private static string OneLine(string? text) => Clip(text, 200);
    }
}
