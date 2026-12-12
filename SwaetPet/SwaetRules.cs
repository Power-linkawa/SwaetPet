using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// 一条「规矩」：主人用嘴说出来的、要她长期照做的事。
    ///
    /// 和 <see cref="SwaetRequest"/> 的区别：
    ///   • Request 是**这一会儿**的要求（10 分钟 / 1 小时，存在内存里）；
    ///   • Rule 是**永久**的，写进 config.json，重启、换图、过几天都还在。
    ///
    /// 三种：
    ///   • <c>word</c>     —— 什么词不该说（代码层检查，她真说了会被拦下重说）
    ///   • <c>silence</c>  —— 什么时候别开口（代码层直接挡掉主动评论）
    ///   • <c>behavior</c> —— 其它行为规范（只进提示词，靠她自己执行）
    ///
    /// 她可以拒绝：<see cref="Decide"/> 按心情/好感打分，拒绝的规矩会留着（记为「没答应」），
    /// 不执行、也不假装答应。
    /// </summary>
    public sealed class SwaetRule
    {
        public string Id { get; set; } = "";
        public string Text { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Words { get; set; } = "";
        public string Situation { get; set; } = "";
        public string Action { get; set; } = "";
        public bool Active { get; set; }
        public bool Refused { get; set; }
        public long CreatedAtUnix { get; set; }
    }

    public static class SwaetRules
    {
        public const string KindWord = "word";
        public const string KindSilence = "silence";
        public const string KindBehavior = "behavior";
        private const string kindRevoke = "revoke";

        private const int max_rules = 24;

        private static readonly List<SwaetRule> rules = new();
        private static SwaetConfig? config;
        private static string note = "";

        public static IReadOnlyList<SwaetRule> All => rules;

        public static void Initialize(SwaetConfig cfg)
        {
            config = cfg;
            rules.Clear();
            note = "";

            if (cfg.Rules == null)
                return;

            foreach (var r in cfg.Rules)
            {
                if (r == null || string.IsNullOrWhiteSpace(r.Text))
                    continue;

                if (string.IsNullOrWhiteSpace(r.Id))
                    r.Id = NewId();

                // ★ 2026-11-28：0.6.3 初版把「我的意思是，你以后看见叠图可以多关注一下 BPM」
                //   这种聊天误判成行为规矩（句子里有「多」）。加载时把不像要求的清掉。
                if (r.Kind == KindBehavior && !LooksImperative(r.Text))
                {
                    SwaetLog.Log($"[规矩] 丢掉一条不像要求的旧规矩：「{r.Text}」");
                    continue;
                }

                rules.Add(r);
            }
        }

        private static string NewId() => Guid.NewGuid().ToString("N")[..8];

        // ==================== 解析 ====================

        private static readonly string[] permanence =
        {
            "以后", "今后", "每次", "一直", "永远", "永久", "从现在开始", "从现在起",
            "记住", "给我记住", "规矩", "不许再", "不准再", "再也别",
        };

        private static readonly string[] silence_words =
        {
            "别说话", "不要说话", "别出声", "闭嘴", "别吵", "安静", "少说", "别开口", "别吭声",
        };

        private static readonly string[] quote_stops =
        {
            "话", "说话", "出声", "废话", "这个", "那个", "这些", "那些", "这", "那",
            "我", "你", "他", "它", "了", "啊", "吧", "哦", "嘛", "脏话",
        };

        private static readonly Regex quoted = new(@"[「“""『《]([^」”""』》]{1,12})[」”""』》]");

        private static readonly Regex unquoted = new(
            @"(?:别|不要|不许|不准|禁止|不能)(?:再)?(?:说|讲|提|用|喊)(?:那个|这个)?(?:词)?([\u4e00-\u9fa5A-Za-z0-9]{1,6})");

        /// <summary>
        /// 他这句话是不是在**定规矩**（永久那种）。不是就返回 false，交给原来的短时要求/指令。
        /// </summary>
        public static bool TryParse(string? text, out SwaetRule? rule)
        {
            rule = null;

            if (string.IsNullOrWhiteSpace(text))
                return false;

            string t = text.Trim();

            if (t.Length == 0 || t.Length > 60)
                return false;

            if (IsRevoke(t))
            {
                rule = new SwaetRule { Kind = kindRevoke, Text = t };
                return true;
            }

            bool permanent = permanence.Any(w => t.Contains(w, StringComparison.Ordinal));
            Match q = quoted.Match(t);
            bool forbidVerb = t.Contains("说") || t.Contains("讲") || t.Contains("提")
                              || t.Contains("用") || t.Contains("喊") || t.Contains("叫");

            // 没写「以后」但带引号：「别说「草」」也算规矩 —— 他是在点名一个词。
            if (!permanent && !(q.Success && forbidVerb))
                return false;

            // 1) 什么时候别开口
            if (HitsSilence(t) && !t.Contains("评价") && !t.Contains("吐槽") && !t.Contains("点评"))
            {
                rule = new SwaetRule
                {
                    Kind = KindSilence,
                    Text = t,
                    Situation = SituationOf(t),
                    Action = "别主动开口",
                };
                return true;
            }

            // 2) 说话方式（语气 / 长短 / 称呼 / 口癖 / 比喻…）—— 管「怎么说」，不是禁某个具体词。
            // ★ 2026-12-05（用户：想通过对话规范她的说话方式，并随发布包共用）：
            //   「以后说话短一点」「以后别用比喻」这类句子既不是禁词也不是沉默，
            //   以前会被 LooksImperative 挡掉（句首没有 别/要/少/多），这里单独接住。
            //   ⚠️ 带引号点名的**具体词**（「以后别用『草』」）仍然走禁词，别抢。
            if (LooksLikeStyle(t) && !(q.Success && forbidVerb && !IsAbstractStyleTerm(q.Groups[1].Value)))
            {
                rule = new SwaetRule
                {
                    Kind = KindBehavior,
                    Text = t,
                    Situation = SituationOf(t),
                    Action = t,
                };

                return true;
            }

            // 3) 什么词不该说（带引号最准）
            if (q.Success && forbidVerb && !t.Contains("叫我"))
            {
                rule = new SwaetRule
                {
                    Kind = KindWord,
                    Text = t,
                    Words = q.Groups[1].Value.Trim(),
                };
                return true;
            }

            // 3) 不带引号的禁词：「以后别再说菜了」
            if (!t.Contains("叫我") && TryUnquotedWord(t, out string words))
            {
                rule = new SwaetRule
                {
                    Kind = KindWord,
                    Text = t,
                    Words = words,
                };
                return true;
            }

            if (!permanent)
                return false;

            // 4) 其它行为：只进提示词。
            //    ⚠️ 必须像一句「要求」——「以后再说吧」「以后我请你吃饭」是聊天，
            //    不能因为带「以后」就变成永久规矩。
            if (t.Length < 6 || !LooksImperative(t))
                return false;

            rule = new SwaetRule
            {
                Kind = KindBehavior,
                Text = t,
                Situation = SituationOf(t),
                Action = t,
            };

            return true;
        }

        /// <summary>
        /// 「说话方式」的标记词。命中就算 style，不走禁词解析（「别用比喻」不是禁「比喻」这两个字）。
        /// </summary>
        private static readonly string[] style_phrases =
        {
            "说话", "语气", "句子", "字数", "称呼", "口癖", "叫我", "别叫",
            "简短", "短一点", "长一点", "别太长", "别太甜", "别撒娇", "少撒娇",
            "比喻", "成语", "括号", "网络词", "术语",
        };

        private static bool LooksLikeStyle(string t)
            => style_phrases.Any(w => t.Contains(w, StringComparison.Ordinal));

        /// <summary>带引号但点的是「比喻 / 成语」这类抽象东西 → 仍然算 style，不算禁词。</summary>
        private static bool IsAbstractStyleTerm(string w)
            => w is "比喻" or "成语" or "括号" or "网络词" or "术语" or "语气词" or "口癖";

        private static bool LooksImperative(string t)
        {
            // 「记住我不吃香菜」没有「别/要」，但它就是一句要他照做的话。
            if (t.StartsWith("记住", StringComparison.Ordinal) || t.StartsWith("给我记住", StringComparison.Ordinal))
                return true;

            string s = t;

            foreach (string p in new[]
                     {
                         "我的意思是", "我跟你说", "就是说", "以后", "今后", "从现在开始", "从现在起",
                         "每次", "一直", "永远", "规矩是", "给我记住", "记住",
                     })
            {
                s = s.Replace(p, "");
            }

            s = s.TrimStart('，', '。', '、', ' ', '：', ':', '\t');

            // ⚠️ 只看**句首**：以前是「整句里含多/少/要」，于是
            //   「可以多关注一下 BPM」这种聊天也会变成永久规矩（真机踩到）。
            foreach (string w in new[]
                     {
                         "别", "不要", "不许", "不准", "禁止", "不能", "记得", "必须", "给我",
                         "要", "先", "得", "少", "多",
                     })
            {
                if (s.StartsWith(w, StringComparison.Ordinal))
                    return true;
            }

            // 「以后打图的时候，别说话」这种：要求跟在逗号后面
            return Regex.IsMatch(s, @"[，,]\s*(别|不要|不许|不准|禁止|不能|记得|必须|要|先|少|多)");
        }

        private static bool IsRevoke(string t)
        {
            if (t.Contains("取消规矩", StringComparison.Ordinal)
                || t.Contains("忘掉规矩", StringComparison.Ordinal)
                || t.Contains("忘了规矩", StringComparison.Ordinal)
                || t.Contains("删掉规矩", StringComparison.Ordinal)
                || t.Contains("不要规矩", StringComparison.Ordinal))
                return true;

            return t.Contains("规矩", StringComparison.Ordinal)
                   && (t.Contains("取消", StringComparison.Ordinal) || t.Contains("作废", StringComparison.Ordinal));
        }

        private static bool HitsSilence(string t)
            => silence_words.Any(w => t.Contains(w, StringComparison.Ordinal));

        private static string SituationOf(string t)
        {
            if (t.Contains("打图", StringComparison.Ordinal) || t.Contains("打歌", StringComparison.Ordinal)
                || t.Contains("玩图", StringComparison.Ordinal) || t.Contains("游戏", StringComparison.Ordinal)
                || t.Contains("打的时候", StringComparison.Ordinal))
                return "打图";

            if (t.Contains("结算", StringComparison.Ordinal) || t.Contains("打完", StringComparison.Ordinal)
                || t.Contains("结束", StringComparison.Ordinal))
                return "结算";

            if (t.Contains("选歌", StringComparison.Ordinal) || t.Contains("选图", StringComparison.Ordinal))
                return "选歌";

            if (t.Contains("聊天", StringComparison.Ordinal) || t.Contains("跟我说话", StringComparison.Ordinal)
                || t.Contains("回我", StringComparison.Ordinal))
                return "聊天";

            return "任何";
        }

        private static bool TryUnquotedWord(string t, out string words)
        {
            words = "";

            Match m = unquoted.Match(t);

            if (!m.Success)
                return false;

            string w = m.Groups[1].Value.Trim();

            foreach (string suffix in new[] { "这个词", "那个词", "这词", "了", "啊", "吧", "哦", "嘛" })
            {
                if (w.EndsWith(suffix, StringComparison.Ordinal))
                    w = w[..^suffix.Length];
            }

            if (w.Length == 0 || quote_stops.Contains(w))
                return false;

            words = w;
            return true;
        }

        // ==================== 她要自己决定答不答应 ====================

        /// <summary>
        /// 按好感 + 当时心情打分：心情好/关系好就答应，正在气头上可能拒绝。
        /// 拒绝不是「忘了」——规矩会留成「没答应」，她也不会装作答应过。
        /// </summary>
        public static Compliance Decide(SwaetRule rule, int favor, double annoyed, double happy)
        {
            double score = 0.58
                           + Math.Clamp(favor, 0, 1000) / 1000.0 * 0.22
                           + happy * 0.10
                           - annoyed * 0.40;

            if (rule.Kind == KindSilence)
                score += 0.06;

            if (rule.Kind == KindBehavior)
                score -= 0.04;

            if (score >= 0.70)
                return Compliance.Obey;

            return score >= 0.42 ? Compliance.Grumble : Compliance.Refuse;
        }

        /// <summary>
        /// 处理一句可能是「定规矩」的话。返回 true = 这句话已经被规矩系统接住了，
        /// 不要再走「安静 10 分钟」那条短时指令。
        /// </summary>
        public static bool TryHandle(string? text, SwaetConfig cfg, out string log)
        {
            log = "";

            if (!TryParse(text, out SwaetRule? parsed) || parsed == null)
                return false;

            if (parsed.Kind == kindRevoke)
            {
                int removed = Remove(parsed.Text);

                note = removed > 0
                    ? $"他刚取消了 {removed} 条规矩 —— 你可以松口气，别表现得像被赦免。"
                    : "他要取消规矩，但你这边没找到对应的那条 —— 别硬编。";

                log = $"取消规矩 {removed} 条（{parsed.Text}）";
                Save();
                return true;
            }

            // 同一条重复提 → 重新决定一次（心情变了可能就答应了）
            var same = rules.FirstOrDefault(r => r.Text == parsed.Text);

            if (same != null)
                rules.Remove(same);

            parsed.Id = NewId();
            parsed.CreatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            var how = Decide(parsed, cfg.Favor, SwaetMood.ScoreOf("annoyed"), SwaetMood.ScoreOf("happy"));

            parsed.Active = how != Compliance.Refuse;
            parsed.Refused = how == Compliance.Refuse;

            if (rules.Count >= max_rules)
                rules.RemoveAt(0);

            rules.Add(parsed);

            note = how switch
            {
                Compliance.Refuse =>
                    $"他刚给你定了一条规矩「{parsed.Text}」，你没答应 —— 用你的话说清为什么不答应；这条不算数，别假装答应了。",
                Compliance.Grumble =>
                    $"他刚给你定了一条规矩「{parsed.Text}」，你嘴上不情愿但还是答应了（永久有效）。",
                _ =>
                    $"他刚给你定了一条规矩「{parsed.Text}」，你答应了（永久有效）。",
            };

            log = $"{how} · {parsed.Kind} · {parsed.Text}";
            Save();
            return true;
        }

        /// <summary>取消规矩：带引号的只删那一条，否则全删。</summary>
        public static int Remove(string text)
        {
            Match q = quoted.Match(text);

            if (q.Success)
            {
                string w = q.Groups[1].Value.Trim();
                int n = rules.RemoveAll(r => r.Words.Contains(w, StringComparison.Ordinal)
                                             || r.Text.Contains(w, StringComparison.Ordinal));
                return n;
            }

            int all = rules.Count;
            rules.Clear();
            return all;
        }

        public static void Clear()
        {
            rules.Clear();
            note = "";
            Save();
        }

        private static void Save()
        {
            if (config == null)
                return;

            config.Rules = rules.ToList();

            try
            {
                SwaetPlugin.Instance?.SaveConfigQuietly();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "保存规矩失败（这轮先只在内存里）");
            }
        }

        // ==================== 执行 ====================

        /// <summary>她主动开口前先看这个：任何场合都别说话，或打图时别说话。</summary>
        public static bool SilencesComments
            => rules.Any(r => r.Active && r.Kind == KindSilence
                              && (r.Situation == "任何" || r.Situation.Length == 0));

        public static bool SilencesGameplayComments
            => SilencesComments
               || rules.Any(r => r.Active && r.Kind == KindSilence && r.Situation == "打图")
               || rules.Any(r => r.Active && r.Kind == KindBehavior && r.Situation == "打图"
                                 && silence_words.Any(w => r.Action.Contains(w, StringComparison.Ordinal)));

        /// <summary>她这句话有没有踩「不许说某个词」的规矩。返回 null = 没踩。</summary>
        public static string? Violation(string? reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return null;

            foreach (var r in rules)
            {
                if (!r.Active || r.Kind != KindWord)
                    continue;

                foreach (string w in WordsOf(r))
                {
                    if (w.Length > 0 && reply.Contains(w, StringComparison.Ordinal))
                        return $"他给你定过规矩：不许说「{w}」";
                }
            }

            return null;
        }

        private static IEnumerable<string> WordsOf(SwaetRule r)
            => (r.Words ?? "").Split(new[] { '|', '、', '，', ',' }, StringSplitOptions.RemoveEmptyEntries)
                              .Select(w => w.Trim());

        // ==================== 提示词 / 状态 ====================

        /// <summary>这一轮要给她看的一句话（他刚定了规矩 / 取消了规矩），看完就清空。</summary>
        public static string TakeNote()
        {
            string n = note;
            note = "";
            return n;
        }

        public static string BuildPromptBlock()
        {
            if (rules.Count == 0)
                return "";

            var active = rules.Where(r => r.Active).ToList();
            var refused = rules.Where(r => r.Refused).ToList();

            var sb = new StringBuilder();

            if (active.Count > 0)
            {
                sb.AppendLine("【他给你定的规矩（永久有效，你答应过的）】");

                foreach (var r in active)
                    sb.AppendLine("- " + Describe(r));

                sb.AppendLine("⚠️ 这些是你自己答应的。做不到也别装没这回事，用你的话说。");
            }

            if (refused.Count > 0)
            {
                if (sb.Length > 0)
                    sb.AppendLine();

                sb.AppendLine("【他定过、但你没答应的规矩（不算数，也别假装答应了）】");

                foreach (var r in refused)
                    sb.AppendLine($"- 他原话：「{r.Text}」");
            }

            return sb.ToString().TrimEnd();
        }

        private static string Describe(SwaetRule r)
        {
            switch (r.Kind)
            {
                case KindWord:
                    return $"说话时别出现「{r.Words}」（他原话：「{r.Text}」）";

                case KindSilence:
                    return r.Situation == "任何"
                        ? $"不管什么时候，都别主动开口（他来找你聊还是可以回）（他原话：「{r.Text}」）"
                        : $"{r.Situation}的时候别主动开口（他原话：「{r.Text}」）";

                default:
                    return r.Situation == "任何"
                        ? $"「{r.Text}」"
                        : $"{r.Situation}的时候：「{r.Text}」";
            }
        }

        public static string StatusLine()
        {
            int active = rules.Count(r => r.Active);
            int refused = rules.Count(r => r.Refused);

            if (rules.Count == 0)
                return "还没定过规矩";

            return $"答应 {active} 条 · 没答应 {refused} 条 · 共 {rules.Count} 条";
        }

        /// <summary>设置页展示用：每条一行。</summary>
        public static string ListText()
        {
            if (rules.Count == 0)
                return "";

            var sb = new StringBuilder();

            foreach (var r in rules)
            {
                string state = r.Active ? "答应" : r.Refused ? "没答应" : "？";
                sb.AppendLine($"[{state}] {r.Text}");
            }

            return sb.ToString().TrimEnd();
        }
    }
}
