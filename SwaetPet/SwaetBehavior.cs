using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// **游戏内用对话改她的行为**（2026-11-07）。
    ///
    /// 解决的是「每次想调她的说话方式都要找开发者改代码」：
    ///   • 他说「以后回答短一点」「打图的时候别念数据」「以后叫我阿辰」→
    ///     落成一条**有来源、可撤销、会持久化**的规矩；
    ///   • 规矩编译成两块：进 prompt 的说明 + 少数几个硬开关（主动开口 / 短回复 / 禁用词）；
    ///   • 「刚才那条不算」「你都记了什么设定」「恢复默认设定」由代码直接答，保证准确。
    ///
    /// ⚠️ 只认**明确、可执行**的说法。像「以后别熬夜」这种是在说他自己，不是在改她，
    ///    不能当成行为设定；宁可漏认，也别把普通聊天变成设置命令。
    /// </summary>
    public static class SwaetBehavior
    {
        public sealed class Directive
        {
            public string Key = "";
            public string Value = "";
            public string Condition = "";
            public long CreatedAt;
            public string Source = "";
        }

        public sealed class Store
        {
            public int Version { get; set; } = 1;
            public List<Directive> Directives { get; set; } = new();
        }

        private static readonly List<Directive> active = new();
        private static string storePath = "";

        private static readonly JsonSerializerOptions jsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            IncludeFields = true, // Directive 用的是 public 字段，不是属性
        };

        private static readonly Regex nickname_after = new(
            @"(?:以后|今后|从现在起)\s*(?:叫我|喊我)\s*([^\s，。！？,.!?]{1,8})",
            RegexOptions.Compiled);

        private static readonly Regex nickname_replace = new(
            @"(?:别|不要)叫我\s*([^\s，。！？,.!?]{1,8})[，, ]*(?:叫我|喊我)\s*([^\s，。！？,.!?]{1,8})",
            RegexOptions.Compiled);

        private static readonly Regex avoid_word = new(
            @"(?:别|不要)(?:再|老|总是)?(?:用|说|讲|提)\s*(.{1,12})",
            RegexOptions.Compiled);

        public static void Load(string path)
        {
            storePath = path ?? "";
            LoadFrom(storePath);
        }

        public static void LoadFrom(string path)
        {
            active.Clear();

            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    return;

                var store = JsonSerializer.Deserialize<Store>(File.ReadAllText(path, Encoding.UTF8), jsonOptions);

                if (store?.Directives != null)
                {
                    foreach (var d in store.Directives)
                    {
                        if (d != null && !string.IsNullOrWhiteSpace(d.Key))
                            active.Add(d);
                    }
                }

                SwaetLog.Log($"[行为] 读档 {active.Count} 条长期规矩");
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[行为] 读档失败（这次按没有设定处理）");
            }
        }

        public static void Save() => SaveTo(storePath);

        public static void SaveTo(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                    return;

                string dir = Path.GetDirectoryName(path) ?? "";

                if (dir.Length > 0 && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var store = new Store { Directives = active.ToList() };
                File.WriteAllText(path, JsonSerializer.Serialize(store, jsonOptions), new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[行为] 保存失败（这次设定只在本次运行有效）");
            }
        }

        /// <summary>测试用：清空静态状态，不影响磁盘。</summary>
        public static void ResetForTests()
        {
            active.Clear();
            storePath = "";
        }

        /// <summary>测试 / 审计用：当前生效的规矩。</summary>
        public static IReadOnlyList<Directive> Active => active;

        public static bool ShortReplies => active.Any(d => d.Key == "verbosity" && d.Value == "short");
        public static bool LongReplies => active.Any(d => d.Key == "verbosity" && d.Value == "long");
        public static bool DataQuiet => active.Any(d => d.Key == "data_talk" && d.Value == "quiet");

        public static bool BlocksProactive => active.Any(d => d.Key == "proactive" && d.Value == "off");

        /// <summary>她这一句要不要按「短回复」收一下。</summary>
        public static string ApplyToReply(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text ?? "";

            string t = text!;

            foreach (var d in active.Where(d => d.Key == "avoid_words"))
            {
                if (d.Value.Length > 0)
                    t = t.Replace(d.Value, "那个", StringComparison.Ordinal);
            }

            if (ShortReplies)
                t = SwaetLength.FitShort(t, 60, 1.3);

            return t;
        }

        /// <summary>
        /// 这句话是不是在改她的行为 / 查询 / 撤销设定。
        /// 是 → 返回 true，并给出她该说的一句；不是 → false，交给正常聊天。
        /// </summary>
        public static bool TryHandle(string? text, out string reply)
        {
            reply = "";

            if (string.IsNullOrWhiteSpace(text))
                return false;

            string t = text!.Trim();

            if (IsUndo(t))
            {
                reply = UndoLast();
                return true;
            }

            if (IsClear(t))
            {
                Clear();
                reply = "行，都恢复默认了。";
                return true;
            }

            if (IsList(t))
            {
                reply = Describe();
                return true;
            }

            // 「别叫我主人，叫我阿辰」——没有「以后」也算长期称呼。
            var replace = nickname_replace.Match(t);

            if (replace.Success)
            {
                string name = replace.Groups[2].Value.Trim();
                return Apply("nickname", name, "", t, out reply);
            }

            var after = nickname_after.Match(t);

            if (after.Success)
                return Apply("nickname", after.Groups[1].Value.Trim(), "", t, out reply);

            // 其余设定必须带「以后 / 每次 / 打图的时候」这种长期/条件标记。
            bool future = HasFuture(t);
            string condition = ConditionOf(t);

            if (!future && condition.Length == 0)
                return false;

            if (LooksLikeQuiet(t))
                return Apply("proactive", "off", condition, t, out reply);

            if (LooksLikeDataQuiet(t))
                return Apply("data_talk", "quiet", condition, t, out reply);

            if (LooksLikeDataNormal(t))
                return Apply("data_talk", "normal", condition, t, out reply);

            if (LooksLikeProactiveOff(t))
                return Apply("proactive", "off", condition, t, out reply);

            if (LooksLikeProactiveOn(t))
                return Apply("proactive", "on", condition, t, out reply);

            if (LooksLikeShort(t))
                return Apply("verbosity", "short", condition, t, out reply);

            if (LooksLikeLong(t))
                return Apply("verbosity", "long", condition, t, out reply);

            if (LooksLikeSoft(t))
                return Apply("tone", "soft", condition, t, out reply);

            if (LooksLikeSerious(t))
                return Apply("tone", "serious", condition, t, out reply);

            if (LooksLikeBlunt(t))
                return Apply("tone", "blunt", condition, t, out reply);

            if (TryAvoidWord(t, out string word))
                return Apply("avoid_words", word, condition, t, out reply);

            return false;
        }

        /// <summary>拼进 system 的长期规矩；没有就返回空串。</summary>
        public static string PromptBlock()
        {
            if (active.Count == 0)
                return "";

            var sb = new StringBuilder();
            sb.AppendLine("【他给你定下的长期规矩（已经生效，必须照做）】");

            foreach (var d in active.OrderBy(d => d.CreatedAt))
            {
                string when = d.Condition switch
                {
                    "gameplay" => "打图的时候，",
                    "select" => "选歌的时候，",
                    _ => "",
                };

                sb.Append("- ").Append(when).AppendLine(Meaning(d));
            }

            sb.Append("⚠️ 这些不是这次聊天的一时要求，是长期规矩；别复述这条说明，照做就行。");
            return sb.ToString();
        }

        /// <summary>她回答「你记得什么设定」时用；只列人话，不读 JSON。</summary>
        public static string Describe()
        {
            if (active.Count == 0)
                return "你没给我定什么长期规矩。";

            var parts = active.OrderBy(d => d.CreatedAt).Select(DescribeOne);
            return "现在记着：" + string.Join("；", parts) + "。要改就说「刚才那条不算」。";
        }

        private static bool Apply(string key, string value, string condition, string source, out string reply)
        {
            // 同一个键 + 同一个条件 → 覆盖，不堆一串互相打架的规矩。
            // 禁用词例外：不同词要能同时生效，只有同一个词重复说才覆盖。
            if (key == "avoid_words")
                active.RemoveAll(d => d.Key == key && d.Condition == condition && d.Value == value);
            else
                active.RemoveAll(d => d.Key == key && d.Condition == condition);
            active.Add(new Directive
            {
                Key = key,
                Value = value,
                Condition = condition,
                CreatedAt = DateTimeOffset.Now.ToUnixTimeMilliseconds(),
                Source = source.Length > 120 ? source[..120] : source,
            });

            Save();
            reply = "行，记下了：" + DescribeOne(active[^1]) + "。要反悔就说「刚才那条不算」。";
            SwaetLog.Log($"[行为] 新规矩：{key}={value} condition={condition}（来源：{source}）");
            return true;
        }

        private static string UndoLast()
        {
            if (active.Count == 0)
                return "刚才没记什么设定。";

            var last = active.OrderByDescending(d => d.CreatedAt).First();
            active.Remove(last);
            Save();
            SwaetLog.Log($"[行为] 撤销：{last.Key}={last.Value}");
            return "好，刚才那条不算。";
        }

        private static void Clear()
        {
            active.Clear();
            Save();
            SwaetLog.Log("[行为] 已恢复默认设定");
        }

        private static string DescribeOne(Directive d) => d.Key switch
        {
            "verbosity" => d.Value == "short" ? "回答短一点" : "回答可以长一点",
            "proactive" => d.Value == "off" ? "别主动开口" : "可以主动开口",
            "data_talk" => d.Value == "quiet" ? "别主动念数据" : "可以主动念数据",
            "nickname" => $"叫你「{d.Value}」",
            "avoid_words" => $"别用「{d.Value}」",
            "tone" => d.Value switch
            {
                "soft" => "说话温柔点",
                "serious" => "说话正经点",
                "blunt" => "说话直接点",
                _ => "换个语气",
            },
            _ => d.Key,
        };

        private static string Meaning(Directive d) => d.Key switch
        {
            "verbosity" => d.Value == "short" ? "每次一两句，别铺开" : "可以多说一点，但别列报告",
            "proactive" => d.Value == "off" ? "别主动开口；他找你，你再答" : "可以主动开口",
            "data_talk" => d.Value == "quiet" ? "别主动念数据；他明确问才报" : "可以主动提数据",
            "nickname" => $"叫他「{d.Value}」",
            "avoid_words" => $"别用「{d.Value}」这个词",
            "tone" => d.Value switch
            {
                "soft" => "说话温柔一点，别凶",
                "serious" => "说话正经一点，别撒娇",
                "blunt" => "说话直接一点，别绕",
                _ => "换个语气",
            },
            _ => "",
        };

        private static bool HasFuture(string t) =>
            t.Contains("以后", StringComparison.Ordinal)
            || t.Contains("今后", StringComparison.Ordinal)
            || t.Contains("从现在起", StringComparison.Ordinal)
            || t.Contains("每次", StringComparison.Ordinal)
            || t.Contains("一直", StringComparison.Ordinal)
            || t.Contains("永远", StringComparison.Ordinal);

        private static string ConditionOf(string t)
        {
            if (t.Contains("打图", StringComparison.Ordinal)
                || t.Contains("打的时候", StringComparison.Ordinal)
                || t.Contains("游戏里", StringComparison.Ordinal)
                || t.Contains("玩的时候", StringComparison.Ordinal))
                return "gameplay";

            if (t.Contains("选歌", StringComparison.Ordinal) || t.Contains("选图", StringComparison.Ordinal))
                return "select";

            return "";
        }

        private static bool LooksLikeQuiet(string t) =>
            t.Contains("别说话", StringComparison.Ordinal)
            || t.Contains("不要说话", StringComparison.Ordinal)
            || t.Contains("别开口", StringComparison.Ordinal)
            || t.Contains("别出声", StringComparison.Ordinal)
            || t.Contains("别理我", StringComparison.Ordinal)
            || t.Contains("安静点", StringComparison.Ordinal);

        private static bool LooksLikeDataQuiet(string t) =>
            (t.Contains("别", StringComparison.Ordinal) || t.Contains("不要", StringComparison.Ordinal))
            && (t.Contains("念数据", StringComparison.Ordinal)
                || t.Contains("报数据", StringComparison.Ordinal)
                || t.Contains("提数据", StringComparison.Ordinal)
                || t.Contains("说数据", StringComparison.Ordinal)
                || t.Contains("念难度", StringComparison.Ordinal)
                || t.Contains("报难度", StringComparison.Ordinal));

        private static bool LooksLikeDataNormal(string t) =>
            t.Contains("可以", StringComparison.Ordinal)
            && (t.Contains("念数据", StringComparison.Ordinal) || t.Contains("报数据", StringComparison.Ordinal));

        private static bool LooksLikeProactiveOff(string t) =>
            t.Contains("主动", StringComparison.Ordinal)
            && (t.Contains("别", StringComparison.Ordinal) || t.Contains("不要", StringComparison.Ordinal));

        private static bool LooksLikeProactiveOn(string t) =>
            t.Contains("主动", StringComparison.Ordinal)
            && (t.Contains("可以", StringComparison.Ordinal) || t.Contains("多点", StringComparison.Ordinal));

        private static bool LooksLikeShort(string t) =>
            t.Contains("短", StringComparison.Ordinal)
            || t.Contains("少说", StringComparison.Ordinal)
            || t.Contains("别啰嗦", StringComparison.Ordinal)
            || t.Contains("话少", StringComparison.Ordinal);

        private static bool LooksLikeLong(string t) =>
            t.Contains("多说", StringComparison.Ordinal)
            || t.Contains("长一点", StringComparison.Ordinal)
            || t.Contains("详细", StringComparison.Ordinal)
            || t.Contains("话多", StringComparison.Ordinal);

        private static bool LooksLikeSoft(string t) =>
            t.Contains("温柔", StringComparison.Ordinal) || t.Contains("别凶", StringComparison.Ordinal);

        private static bool LooksLikeSerious(string t) =>
            t.Contains("正经", StringComparison.Ordinal) || t.Contains("认真", StringComparison.Ordinal);

        private static bool LooksLikeBlunt(string t) =>
            (t.Contains("凶", StringComparison.Ordinal) || t.Contains("直接", StringComparison.Ordinal))
            && !t.Contains("别凶", StringComparison.Ordinal);

        private static bool TryAvoidWord(string t, out string word)
        {
            word = "";

            var m = avoid_word.Match(t);

            if (!m.Success)
                return false;

            string w = m.Groups[1].Value.Trim();

            foreach (string suffix in new[] { "这个词", "这个字", "这种词", "这个", "这种" })
            {
                if (w.EndsWith(suffix, StringComparison.Ordinal))
                    w = w[..^suffix.Length];
            }

            w = w.Trim('「', '」', '“', '”', '"', '\'', '‘', '’', ' ', '，', ',', '。', '.', '！', '!', '？', '?');

            // 「那种语气 / 这种态度」不是具体词，别记成禁用词。
            if (w.Length == 0 || w.Length > 8)
                return false;

            if (w.Contains("语气", StringComparison.Ordinal)
                || w.Contains("态度", StringComparison.Ordinal)
                || w.Contains("方式", StringComparison.Ordinal)
                || w.Contains("表情", StringComparison.Ordinal)
                || w.Contains("这样", StringComparison.Ordinal)
                || w.Contains("那样", StringComparison.Ordinal)
                || w is "说话" or "开口" or "出声" or "理我" or "回我" or "烦我" or "闭嘴")
                return false;

            word = w;
            return true;
        }

        private static bool IsUndo(string t) =>
            t.Contains("刚才那条不算", StringComparison.Ordinal)
            || t.Contains("刚才那句不算", StringComparison.Ordinal)
            || t.Contains("上一条不算", StringComparison.Ordinal)
            || t.Contains("取消刚才那条", StringComparison.Ordinal)
            || t.Contains("撤销刚才那条", StringComparison.Ordinal);

        private static bool IsClear(string t) =>
            t.Contains("恢复默认设定", StringComparison.Ordinal)
            || t.Contains("全部恢复默认", StringComparison.Ordinal)
            || t.Contains("把设定都清掉", StringComparison.Ordinal)
            || t.Contains("忘掉所有设定", StringComparison.Ordinal);

        private static bool IsList(string t) =>
            t.Contains("你都记了什么设定", StringComparison.Ordinal)
            || t.Contains("你现在是什么设定", StringComparison.Ordinal)
            || t.Contains("你记得我什么设定", StringComparison.Ordinal)
            || t.Contains("你现在记得什么", StringComparison.Ordinal)
            || t.Contains("你学了什么", StringComparison.Ordinal);
    }
}
