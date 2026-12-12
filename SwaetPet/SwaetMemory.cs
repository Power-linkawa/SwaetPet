using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// 一条聊天消息（就是发给接口的 messages 数组里的元素）。
    /// </summary>
    public class ChatMessage
    {
        [JsonPropertyName("role")]
        public string Role { get; set; } = "user";

        [JsonPropertyName("content")]
        public string Content { get; set; } = "";

        /// <summary>本地记录用，不发给接口。</summary>
        [JsonPropertyName("when")]
        public string When { get; set; } = "";

        /// <summary>
        /// 本地记录用，不发给接口。
        /// <c>"chat"</c> = 主人真的在跟她说话；<c>"scene"</c> = 自动生成的打图事件记录。
        /// 超出上限时**优先丢打图记录**，这样真实聊天不会被一局图挤掉。
        /// </summary>
        [JsonPropertyName("kind")]
        public string Kind { get; set; } = "chat";

        /// <summary>
        /// **重要性权重**（用户 2026-10-03：「她做的每一件事、说的每一句话都要**加权**之后存进短期记忆」）。
        ///
        /// 两个用途：① 超出上限时**先丢权重最低的**（而不是一律丢最旧的）；
        /// ② 压缩进长期记忆时**先压权重低的那批**（某局的成绩不值得占长期记忆）。
        /// 取值见 <see cref="SwaetMemory.WeightOf"/>。
        /// </summary>
        [JsonPropertyName("weight")]
        public double Weight { get; set; }

        /// <summary>
        /// **这条是什么时候说的**（Unix 毫秒）。
        /// 用户 2026-10-04 第 1 条要求「对话要完全依照**有时效性**的记忆回答」——
        /// 有时效性就得有精确时间戳：给模型看的每一行都会带上「几分钟前 / 昨天」这种**相对时间**，
        /// 她才知道"这是刚说的"还是"这是很久以前的"。
        /// （老记忆文件里没有这个字段 → 0，退回按 <see cref="When"/> 猜。）
        /// </summary>
        [JsonPropertyName("atMs")]
        public long AtMs { get; set; }

        public ChatMessage()
        {
        }

        public ChatMessage(string role, string content, string when = "", string kind = "chat", double weight = 0)
        {
            Role = role;
            Content = content;
            When = when;
            Kind = kind;
            Weight = weight > 0 ? weight : SwaetMemory.WeightOf(role, content, kind);
        }

        public bool IsUser => Role == "user";

        public bool IsScene => Kind == "scene";
    }

    /// <summary>
    /// 她的记忆。存到 lazer 数据目录 swaet/memory.json。
    ///
    /// • <see cref="History"/>：**真正的多轮对话**，直接作为 messages 数组喂给接口
    ///   （以前是把历史拼成一段文字塞进 system prompt，接话感很差 —— 已修掉）
    /// • <see cref="Notes"/>：值得长期记住的事（她自己要求记下的）
    /// • <see cref="Profile"/>：主人账号的画像（从 lazer 的 LocalUserStatisticsProvider 读到）
    /// </summary>
    public class SwaetMemory
    {
        /// <summary>多轮对话记录（user / assistant 交替）。</summary>
        public List<ChatMessage> History { get; set; } = new();

        /// <summary>
        /// **给侧边栏看的完整聊天记录**（2026-11-07）。
        ///
        /// 为什么另存一份：<see cref="History"/> 是给接口的短期记忆，会被权重裁剪 / 压缩 / 清数据，
        /// 所以重启后侧边栏只按 History 画，就会「有些消息不显示」。
        /// Transcript 只负责**显示**，裁剪上限更宽（<see cref="MaxTranscript"/>），不参与请求。
        /// </summary>
        public List<ChatMessage> Transcript { get; set; } = new();

        /// <summary>侧边栏最多回看多少条（不是发给接口的上限）。</summary>
        public const int MaxTranscript = 240;

        public List<string> Notes { get; set; } = new();

        /// <summary>
        /// **长期记忆**：短期对话攒够一批之后**压缩**出来的要点（用户 2026-10-03 第 5 条）。
        ///
        /// 和 <see cref="Notes"/> 的区别：`Notes` 是她自己要求记下的一句话；
        /// `LongTerm` 是**系统把一段对话压出来的**（只留稳定事实/偏好/目标/关系变化，
        /// 丢掉某局的成绩和当时的天气）。压缩由 <see cref="SwaetBrain"/> 调模型完成。
        /// </summary>
        public List<string> LongTerm { get; set; } = new();

        /// <summary>心情变量的存档（见 <see cref="SwaetMood"/>，用户 2026-10-04 第 3 条）。</summary>
        [JsonPropertyName("mood")]
        public Dictionary<string, double> MoodScores { get; set; } = new();

        /// <summary>她此刻的状态（精力 / 想说话的劲 / 手上在干嘛 / 念头）—— 见 <see cref="SwaetMind"/>。</summary>
        public MindSnapshot? Mind { get; set; }

        /// <summary>
        /// **更早以前的对话摘要**（用户 2026-10-24「加滚动摘要」，见 <see cref="SwaetSummary"/>）。
        /// 和 <see cref="LongTerm"/> 的区别：LongTerm 是"值得长期记住的要点"；
        /// 这里是**一段连续叙事**，用来接住十几轮以前聊过的事。
        /// </summary>
        public string RollingSummary { get; set; } = "";

        /// <summary>摘要已经覆盖到哪条消息（Unix 毫秒；0 = 还没摘要过）。</summary>
        public long SummaryUntilMs { get; set; }

        /// <summary>
        /// 摘要的**口径版本**（2026-11-20）。
        ///
        /// v0 的摘要只留「稳定的偏好」，越重写越短（真机只剩 80 字「主人叫 Ekiro，玩音游」）；
        /// v1 起要求按日期保留**聊过的话题**。读档发现还是 v0 → 清空摘要与游标，
        /// 让历史（只要还在 History 里）按新口径重新滚一遍，否则 11-14 那批会被
        /// 「已覆盖」永久跳过，再也进不了摘要。
        /// </summary>
        [JsonPropertyName("summaryVersion")]
        public int SummaryVersion { get; set; }

        /// <summary>
        /// **按天的话题日记**（2026-11-20，见 <see cref="SwaetTopicDiary"/>）。
        ///
        /// key = 本地日期 "yyyy-MM-dd"，value = 当天的原话摘要（"他：…" / "你：…"）。
        /// 和 LongTerm 的分工：LongTerm 记「稳定的规矩 / 偏好」；这里记「哪天聊过什么」。
        /// </summary>
        [JsonPropertyName("dayLog")]
        public Dictionary<string, List<string>> DayLog { get; set; } = new();

        /// <summary>心情上次更新的时间戳（进程内计时，只用于兼容旧档）。</summary>
        [JsonPropertyName("moodAtMs")]
        public long MoodAtMs { get; set; }

        /// <summary>长期记忆最多留几条（超了丢最旧的）。</summary>
        public const int MaxLongTerm = 20;

        /// <summary>
        /// 短期历史攒到这么多条**就该压缩了**（先把权重最低的一批压进长期记忆，再继续攒）。
        /// 比 <see cref="MaxMessages"/> 多留一点余量，免得刚压缩完又立刻触发。
        /// </summary>
        public const int CompressionThreshold = 8;

        public string Profile { get; set; } = "";

        /// <summary>账号画像上一次变化的时间（Unix 毫秒）。用来判断「刚更新过」。</summary>
        public long ProfileUpdatedAt { get; set; }

        /// <summary>
        /// 旧版格式（只有 Recent，没有 History）。留着只为读老 memory.json，
        /// 读进来之后会被迁移到 <see cref="History"/> 并清空。
        /// </summary>
        public List<Exchange> Recent { get; set; } = new();

        /// <summary>
        /// 最多记住多少条消息（太长会拖慢请求、也会跑题）。
        /// 由设置里的「记住多少轮对话」控制（1 轮 = 2 条消息）；0 表示不记。
        /// </summary>
        public static int MaxMessages = 24;

        private const int max_notes = 40;

        public class Exchange
        {
            public string Who { get; set; } = "";
            public string Text { get; set; } = "";
            public string When { get; set; } = "";
        }

        private string path = "";

        /// <summary>记忆 / 成长档所在目录（成长系统按这个目录存 growth.json）。</summary>
        public string DataDirectory { get; set; } = "";

        // ==================== 存取 ====================

        public static SwaetMemory Load(string? dataDirectory)
        {
            var memory = new SwaetMemory();

            try
            {
                string dir = string.IsNullOrEmpty(dataDirectory)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "osu", "swaet")
                    : Path.Combine(dataDirectory, "swaet");

                Directory.CreateDirectory(dir);
                memory.path = Path.Combine(dir, "memory.json");

                if (File.Exists(memory.path))
                {
                    var loaded = JsonSerializer.Deserialize<SwaetMemory>(File.ReadAllText(memory.path, Encoding.UTF8));

                    if (loaded != null)
                    {
                        memory.History = loaded.History ?? new List<ChatMessage>();
                        memory.Transcript = loaded.Transcript ?? new List<ChatMessage>();
                        memory.Notes = loaded.Notes ?? new List<string>();
                        memory.LongTerm = loaded.LongTerm ?? new List<string>();
                        memory.Profile = loaded.Profile ?? "";

                        // ⚠️ 以前这几项**没从 loaded 拷过来**：每次重启滚动摘要都从头再来
                        //    （17:54 / 17:56 / 17:58 各摘要一遍同一批），心情也一起丢。
                        memory.RollingSummary = loaded.RollingSummary ?? "";
                        memory.SummaryUntilMs = loaded.SummaryUntilMs;
                        memory.SummaryVersion = loaded.SummaryVersion;
                        memory.DayLog = loaded.DayLog ?? new Dictionary<string, List<string>>();
                        memory.MoodScores = loaded.MoodScores ?? new Dictionary<string, double>();
                        memory.MoodAtMs = loaded.MoodAtMs;

                        memory.fillMissingWeights();
                        memory.ReweightAll();
                        memory.migrateOldFormat(loaded.Recent);

                        // 老存档没有 transcript：用 History 垫上，保证侧边栏至少能看到短期记忆里的内容。
                        if (memory.Transcript.Count == 0 && memory.History.Count > 0)
                            memory.Transcript.AddRange(memory.History);

                        // ★ 2026-11-20：按天话题日记是后加的，先把 History 里还没记的补进去 ——
                        //   11-14 / 11-15 的「哲学 / 唯物主义」只剩在 History 里，删了就没了。
                        //   必须排在 DedupeLongTerm / PurgeDataDumps 之前：它们会 Save()，
                        //   而 Save() 会按上限裁 History（旧档上限更小时就把前几天的聊天削掉了）。
                        SwaetTopicDiary.Backfill(memory);

                        memory.PurgeDataDumps();
                        memory.DedupeLongTerm();

                        // ★ 2026-11-20：摘要口径升级（v0 只留偏好，话题全丢了）→ 清空重滚。
                        //   不清游标的话，11-14 那批已经被标成「已摘要」，新口径永远轮不到它们。
                        if (memory.SummaryVersion < SwaetSummary.CurrentVersion)
                        {
                            if (!string.IsNullOrWhiteSpace(memory.RollingSummary))
                                SwaetLog.Log("[摘要] 旧摘要只留了偏好、没留话题 → 按新口径重滚一遍");

                            memory.RollingSummary = "";
                            memory.SummaryUntilMs = 0;
                        }

                        // ★ 心情变量接着上次的状态（时间会按半衰期回落，见 SwaetMood.Decay）
                        SwaetMood.Restore(loaded.MoodScores, loaded.MoodAtMs);

                        // ★ 她此刻的状态（精力 / 念头 / 想不想说话）也接着上次
                        SwaetMind.Restore(loaded.Mind);
                    }
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "读取记忆失败（当作空记忆）");
            }

            // 全新安装（没有记忆文件）：心情从"平静"起步
            if (string.IsNullOrEmpty(memory.path) || !File.Exists(memory.path))
                SwaetMood.Reset();

            // ★ 2026-11-22（用户：「我需要成长系统」）：成长档和记忆放同一个目录。
            //   放在 Load 的末尾：无论有没有旧记忆，都能初始化到她该在的位置。
            try
            {
                memory.DataDirectory = string.IsNullOrEmpty(memory.path) ? "" : Path.GetDirectoryName(memory.path) ?? "";
                SwaetGrowth.Initialize(memory.DataDirectory);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "成长档初始化失败（这轮先不长）");
            }

            // ★ 2026-12-12（用户第 2 条「定期思考整理」）：状态单独存 reflect.json（跟 growth.json 同目录），
            //   **不塞进 memory.json** —— 它是她自己的节奏，跟对话记忆是两件事。
            try
            {
                SwaetReflect.Initialize(memory.DataDirectory);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "思考整理状态初始化失败（这轮先不想）");
            }

            return memory;
        }

        /// <summary>把旧版的 Recent（主人/swaet 的往来）迁移成标准 messages。</summary>
        private void migrateOldFormat(List<Exchange>? old)
        {
            if (History.Count > 0 || old == null || old.Count == 0)
                return;

            foreach (var e in old)
            {
                if (string.IsNullOrWhiteSpace(e.Text))
                    continue;

                History.Add(new ChatMessage(e.Who == "主人" ? "user" : "assistant", e.Text.Trim(), e.When));
            }

            Recent.Clear();
            SwaetLog.Log($"旧版对话记录已迁移为多轮 messages（{History.Count} 条）");
            Save();
        }

        /// <summary>
        /// **重要性的加权规则**（用户 2026-10-03 第 5 条：每一件事、每一句话都要加权之后存短期记忆）。
        ///
        /// 口径（都可解释，不是拍脑袋）：
        ///   • 主人**主动说**的话最重（3.0）—— 那里面有他的偏好和状态；
        ///   • 她自己的回答次之（1.5）—— 是上下文，但不是事实来源；
        ///   • 打图事件记录（1.0）/ 她当时的吐槽（0.5）最轻 —— 一局成绩过两天就没用了；
        ///   • 摸头、指令这种**交互**加一档（+1.0）；
        ///   • 提到好感/关系变化，或者她明确记下的东西，再加一档（+2.0）。
        /// </summary>
        public static double WeightOf(string? role, string? content, string? kind)
        {
            bool scene = string.Equals(kind, "scene", StringComparison.OrdinalIgnoreCase);
            bool user = string.Equals(role, "user", StringComparison.OrdinalIgnoreCase);

            // ★ 2026-11-01 真机抓到的洞：她自己的回答只有 1.5，主人每句 3.0，
            //   于是 44 条上限一满，**她的回答先被丢光**，memory.json 里只剩 32 条主人独白 +
            //   2 条一周前的回答；她看不到自己刚说过什么，就会反复用同一个口头禅、
            //   也接不上「你刚才说……」。对话必须**成对**保留：她的回答和主人的话同权重。
            double w = scene ? 0.5 : 3.0;

            if (scene && user)
                w = 1.0;   // 场景记录本身（含当时的连击/准度）比她的吐槽重要一点

            string text = content ?? "";

            // ★ 用户 2026-10-03：「按字数加权是否有些生硬，应该按照包含的信息的**价值**来加权」
            //   —— 所以内容分不再按长度档位，而是按"这句话里有没有值得长期记住的东西"（见 value_score）。
            //   ⚠️ 只对**聊天**算：打图事件记录（scene）是代码生成的短句，给它算"信息价值"没有意义。
            if (!scene)
                w += value_score(text);

            foreach (string mark in weight_interaction_marks)
            {
                if (text.Contains(mark, StringComparison.Ordinal))
                {
                    w += 1.0;
                    break;
                }
            }

            return w;
        }

        /// <summary>
        /// **内容的价值分**（用户 2026-10-03：「按字数加权是否有些生硬，应该按照包含的信息的**价值**来加权」）。
        ///
        /// 口径 = 这句话里有没有**值得长期记住的东西**（命中一类加一档，命中两类以上再加一点密度分）：
        /// <list type="bullet">
        ///   <item>**承诺 / 约定 / 保密**（他让你记住的事、你答应过的事）：+2.5</item>
        ///   <item>**他自己的事实**（喜好 / 习惯 / 目标 / 身份 / 主修 / 水平）：+2.0</item>
        ///   <item>**关系**（好感、关系变化、"你是我…"）：+2.0</item>
        ///   <item>**请求**（帮他 / 能不能 / 推荐 / 教我）：+1.0</item>
        ///   <item>**情绪与状态**（心情、累、饿…）：+1.0 —— 当时重要、长期价值一般</item>
        ///   <item>带**具体数字**（pp、时长、次数这类事实）：+0.5</item>
        ///   <item>命中 **≥2 类**：再 +0.5（信息密度）</item>
        ///   <item>**纯应声**（短、且上面一类都没命中、也没有数字：「嗯」「哦」「哈哈」）：**−0.5**</item>
        /// </list>
        /// ⚠️ **字数不单独加分** —— 一长串「好好好好」并不比一句「我答应你」更值得记
        ///    （这正是用户指出的"生硬"）。长度只用在"纯应声"的判定里。
        /// </summary>
        public static double value_score(string? content)
        {
            string text = content ?? "";

            if (text.Length == 0)
                return 0;

            int hits = 0;
            double score = 0;

            if (hits_any(text, value_marks_promise)) { score += 2.5; hits++; }
            if (hits_any(text, value_marks_fact)) { score += 2.0; hits++; }
            if (hits_any(text, value_marks_relation)) { score += 2.0; hits++; }
            if (hits_any(text, value_marks_request)) { score += 1.0; hits++; }
            if (hits_any(text, value_marks_mood)) { score += 1.0; hits++; }

            bool hasDigit = false;

            foreach (char c in text)
            {
                if (char.IsDigit(c))
                {
                    hasDigit = true;
                    break;
                }
            }

            if (hasDigit)
            {
                score += 0.5;
                hits++;
            }

            if (hits >= 2)
                score += 0.5;

            // 纯应声：短 + 什么信息都没有 → 负分（留着占位，不如早点丢）
            if (score == 0 && text.Trim().Length <= 4)
                score -= 0.5;

            return score;
        }

        private static bool hits_any(string text, string[] marks)
        {
            foreach (string mark in marks)
            {
                if (text.Contains(mark, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        /// <summary>承诺 / 约定 / 保密 —— 这类内容她**必须**记得住。</summary>
        private static readonly string[] value_marks_promise =
        {
            "答应", "保证", "记住", "别忘了", "别忘记", "别告诉", "不要告诉", "保密", "秘密",
            "约定", "说好了", "你发誓", "不许说",
        };

        /// <summary>关于他自己的事实：喜好 / 习惯 / 目标 / 身份 / 主修 / 水平。</summary>
        private static readonly string[] value_marks_fact =
        {
            "我喜欢", "我不喜欢", "我讨厌", "我最爱", "我爱", "我习惯", "我经常", "我平时",
            "我是", "我叫", "我的名字", "我生日", "我住在", "我在读", "我上班", "我工作",
            "我玩", "我练", "我主修", "我只玩", "我打", "我水平", "我段位", "我的水平",
            "我目标", "我想练", "我打算", "我计划", "我准备", "正在练", "在练", "我最近", "想打", "目标",
        };

        /// <summary>关系类。</summary>
        private static readonly string[] value_marks_relation =
        {
            "好感", "关系进入", "喜欢你", "爱你", "讨厌你", "你是我", "我们的关系",
        };

        /// <summary>请求 / 需要她做事。</summary>
        private static readonly string[] value_marks_request =
        {
            "帮我", "能不能", "可不可以", "要不要", "怎么办", "推荐", "教我", "给我讲", "你说说",
        };

        /// <summary>情绪与状态（当时重要，长期价值一般）。</summary>
        private static readonly string[] value_marks_mood =
        {
            "心情", "难过", "难受", "不开心", "开心", "高兴", "好爽", "烦", "郁闷", "焦虑",
            "压力", "累", "疲惫", "困", "失眠", "睡不着", "生气", "无聊", "饿", "孤独",
        };

        /// <summary>
        /// 旧的「关系/长期记忆标记」表 —— **v0.4.45 起已经并进 <see cref="value_score"/> 的分类词表**
        /// （好感/关系/记住/我叫/正在练/想打/目标…都在里面了），这里保留只是为了让老记忆的注释有处可查。
        /// ⚠️ 别再往这里加东西、也别在 <see cref="WeightOf"/> 里重复加分（会双重计分）。
        /// </summary>
        private static readonly string[] weight_bonus_marks =
        {
            "[被摸头", "关系进入", "好感", "[[remember", "记住", "我叫", "我的名字", "生日",
            "正在练", "想打", "目标",
        };

        /// <summary>交互类标记（主人主动来碰她 / 下指令）。</summary>
        private static readonly string[] weight_interaction_marks = { "[被摸头", "[指令", "[安静" };

        /// <summary>旧记忆文件里没有权重 → 按规则补上（读档时跑一次）。</summary>
        private void fillMissingWeights()
        {
            int filled = 0;

            foreach (var m in History)
            {
                if (m.Weight > 0)
                    continue;

                m.Weight = WeightOf(m.Role, m.Content, m.Kind);
                filled++;
            }

            if (filled > 0)
                SwaetLog.Log($"[记忆] 给 {filled} 条旧记录补了重要性权重（加权之后才知道先丢谁）");
        }

        /// <summary>
        /// 按**当前**的加权口径把全部历史重算一遍（读档时跑一次）。
        ///
        /// 为什么要重算：用户 2026-10-03 追加了「**根据内容量**加权」——
        /// 只给"没有权重"的旧记录补分的话，老记录会永远停在老口径（按角色一刀切），
        /// 新旧两套权重混在一起，裁剪和压缩挑出来的那一批就不是"最不重要的"了。
        /// 重算是**纯函数**（不调模型、不改内容），所以随手就能跑。
        /// </summary>
        private void ReweightAll()
        {
            int changed = 0;

            foreach (var m in History)
            {
                double w = WeightOf(m.Role, m.Content, m.Kind);

                if (Math.Abs(w - m.Weight) > 1e-9)
                {
                    m.Weight = w;
                    changed++;
                }
            }

            if (changed > 0)
                SwaetLog.Log($"[记忆] 按「角色 + 信息价值」重新算了 {changed} 条的权重（谁重要、谁先丢，看这个）");
        }

        /// <summary>这条内容是不是「难度/键型数据」—— 也就是说：**她当时念的那串数**。
        ///
        /// 这类回答留在历史里**只有坏处**（真机实锤 2026-10-02 15:12→15:21）：
        ///   她编了一条「Hitsugi to Futago ~ Epsilon ~ … 米档位 Epsilon mid/high … 8.878」，
        ///   之后每问一次「这张什么难度」，她就把那条**原样复述**一遍，换图也不改口 ——
        ///   因为在她眼里那不是"旧数据"，那就是"我说过的话"。
        ///   难度数据**永远应该以本次上下文为准**（见 <see cref="MapDifficulty.DescribeForChat"/>），
        ///   历史里的旧数据一律作废。
        /// </summary>
        public static bool IsDataDump(string? content) =>
            !string.IsNullOrWhiteSpace(content)
            && (SwaetRemarkGate.DumpsData(content) || SwaetTierGate.HasLabel(content));

        /// <summary>这句里有没有数字（用来把"念数字的旧回答"挡在范文清单之外）。</summary>
        private static bool hasDigit(string? content)
        {
            if (string.IsNullOrEmpty(content))
                return false;

            foreach (char c in content!)
            {
                if (char.IsDigit(c))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 把「念数据的旧回答」从记忆里清掉（读档时跑一次，顺手修好已经被污染的记忆文件）。
        /// 主人说的话**不清**（那是他真说过的）。
        /// </summary>
        public void PurgeDataDumps()
        {
            int removed = History.RemoveAll(m => !m.IsUser && IsDataDump(m.Content));

            if (removed <= 0)
                return;

            SwaetLog.Log($"[记忆] 清掉 {removed} 条念难度数据的旧回答（留着只会被原样复述，数据一律以当次上下文为准）");
            Save();
        }

        public void Save()
        {
            if (string.IsNullOrEmpty(path))
                return;

            try
            {
                // ⚠️ 落盘时的上限必须是 `HardCap`（= MaxMessages + CompressionThreshold），**不能是 MaxMessages**：
                //    Save() 在每条消息之后都会跑，如果它把历史削到 MaxMessages，
                //    那 `NeedsCompression`（≥ MaxMessages + 8）就**永远不可能成立** ——
                //    "压缩进长期记忆"又变成死代码（踩坑 #133 的同类错误，这次藏在 Save() 里：
                //    内存里多留的那 8 条余量，每次存盘就被削掉，用户看到的还是"记忆很弱")。
                TrimOldestToCap(History);

                while (Transcript.Count > MaxTranscript)
                    Transcript.RemoveAt(0);

                while (Notes.Count > max_notes)
                    Notes.RemoveAt(0);

                // ★ 心情变量跟着记忆一起落盘（用户 2026-10-04 第 3 条：心情实时变化，也要能活过重启）
                MoodScores = SwaetMood.Snapshot();
                MoodAtMs = SwaetMood.SnapshotAt;
                Mind = SwaetMind.Snapshot();

                File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "保存记忆失败");
            }
        }

        // ==================== 写入 ====================

        /// <summary>主人真的在跟她说话（聊天窗口）。</summary>
        public void AddPlayer(string text) => Add("user", text, "chat");

        /// <summary>
        /// 直播间观众的发言（用户 2026-10-23 第 1 条：「隔段时间将直播的评论加入短期记忆」）。
        ///
        /// ⚠️ 走现有的 <c>kind="scene"</c> 通道（不要新造 kind：<see cref="WeightOf"/>、
        /// <see cref="ImportantBlock"/>、聊天框的「（场面）」标记等 5 处都只认 chat/scene）；
        /// 场景记录权重 1.0 < 正常聊天 3.0，所以刷屏不会把主人真说过的话挤掉。
        /// 内容一律以「〔直播间观众〕」开头，模型才知道那不是主人说的。
        /// </summary>
        public void AddLive(string text) => Add("user", text, "scene");

        /// <summary>短期记忆里有没有直播间弹幕（有就要给她加一句「那是观众说的」说明）。</summary>
        public bool HasLiveComments()
            => History.Any(m => m.Content.StartsWith("〔直播间观众〕", StringComparison.Ordinal));

        /// <summary>自动生成的打图事件记录（开局 / 连击 / 断连…）。</summary>
        public void AddScene(string text) => Add("user", text, "scene");

        public void AddSwaet(string text) => Add("assistant", text, "chat");

        public void AddSwaetScene(string text) => Add("assistant", text, "scene");

        /// <summary>
        /// ⚠️ 这里**不再合并**连续的同角色消息。
        /// 以前「连着两条 assistant 就拼成一条」是为了对付请求失败，
        /// 结果把摸头台词粘到了上一句评论后面（`[打完] …` 那条后面挂了三句「你这个笨蛋」），
        /// 模型看到这种记录就学会了重复 —— 这就是「评价得不够随机」的主要来源。
        /// OpenAI 兼容接口本来就允许连续同角色消息，直接如实记下来最好。
        /// </summary>
        private void Add(string role, string text, string kind)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            var message = new ChatMessage(role, text.Trim(), now(), kind)
            {
                AtMs = DateTimeOffset.Now.ToUnixTimeMilliseconds(),
            };

            // 同一句 assistant 台词可能先由立绘气泡说出、随后又被 Brain / Comment 写一次；
            // 3 秒内内容相同就只保留第一条，避免侧边栏历史里出现重复。
            var previous = Transcript.LastOrDefault(m => !m.IsUser && !string.IsNullOrWhiteSpace(m.Content));
            if (!message.IsUser
                && previous != null
                && previous.AtMs > 0
                && message.AtMs - previous.AtMs <= 3000
                && string.Equals(previous.Content, message.Content, StringComparison.Ordinal))
            {
                return;
            }

            History.Add(message);

            // 侧边栏显示用：和短期记忆分开裁，重启后不会因为 History 被压缩/裁剪而少一截。
            Transcript.Add(message);

            // ★ 2026-11-20：真聊天同时记进「按天话题日记」。
            //   它不参与裁剪 / 压缩 / 摘要，是「上周聊过什么」唯一不会丢的底。
            SwaetTopicDiary.Remember(this, message);

            trim();

            Save();
        }

        /// <summary>
        /// 超出上限时按**权重**丢：先丢权重最低的（同权重时丢最旧的）。
        ///
        /// 以前是"先丢打图记录"（一刀切），现在改成加权 —— 用户 2026-10-03 第 5 条要求
        /// 「每一件事、每一句话都要**加权**之后存进短期记忆」。
        /// ⚠️ 最近 6 条**永远不丢**（那是当前的对话现场，丢了就接不上话）。
        /// </summary>
        private void trim()
        {
            if (MaxMessages <= 0)
            {
                History.Clear();
                return;
            }

            // ⚠️ 上限是 `HardCap` = `MaxMessages + CompressionThreshold`（不是 MaxMessages）：
            //    要让短期记忆**攒够一批**才谈得上"压缩进长期记忆"（用户 2026-10-03 第 5 条）。
            //    以前一到 MaxMessages 就删，`NeedsCompression` 永远不会成立 ✗（测试当场抓到的）。
            //    ⚠️ 落盘的 Save() 也必须用同一个上限，否则等于没改（见 HardCap 的注释）。
            int hardCap = HardCap;

            const int keepRecent = 6;

            while (History.Count > hardCap)
            {
                int limit = Math.Max(0, History.Count - keepRecent);
                int idx = -1;
                double lowest = double.MaxValue;

                for (int i = 0; i < limit; i++)
                {
                    double w = History[i].Weight;

                    if (w < lowest)
                    {
                        lowest = w;
                        idx = i;
                    }
                }

                if (idx < 0)
                    idx = 0;

                History.RemoveAt(idx);
            }
        }

        /// <summary>
        /// 撤回：把这条消息和它之后的全部对话从 History / Transcript 里删掉。
        ///
        /// 侧边栏右键「撤回」用它。用消息对象定位；如果对象是重新加载后的副本，
        /// 就按 AtMs 找到同一时间点，再退回「角色 + 内容」匹配。
        /// </summary>
        public bool RollbackTo(ChatMessage message)
        {
            if (message == null)
                return false;

            int transcriptIndex = rollbackIndex(Transcript, message);
            int historyIndex = rollbackIndex(History, message);

            if (transcriptIndex < 0 && historyIndex < 0)
                return false;

            int removedTranscript = 0;
            int removedHistory = 0;

            if (transcriptIndex >= 0)
            {
                removedTranscript = Transcript.Count - transcriptIndex;
                Transcript.RemoveRange(transcriptIndex, removedTranscript);
            }

            if (historyIndex >= 0)
            {
                removedHistory = History.Count - historyIndex;
                History.RemoveRange(historyIndex, removedHistory);
            }

            // 滚动摘要可能已经覆盖了被撤回的那段；清掉让它从剩下的对话重新滚。
            // （已经压进 LongTerm 的要点无法精确定位，保留不动。）
            RollingSummary = "";
            SummaryUntilMs = 0;

            Save();

            SwaetLog.Log($"撤回：到这条为止，删除显示记录 {removedTranscript} 条 / 短期记忆 {removedHistory} 条");
            return true;
        }

        /// <summary>在列表里找撤回点：对象 → 时间戳 → 角色 + 内容。</summary>
        private static int rollbackIndex(List<ChatMessage> list, ChatMessage target)
        {
            int exact = list.IndexOf(target);

            if (exact >= 0)
                return exact;

            if (target.AtMs > 0)
            {
                int byTime = list.FindIndex(m => m.AtMs >= target.AtMs);

                if (byTime >= 0)
                    return byTime;
            }

            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].Role == target.Role && list[i].Content == target.Content)
                    return i;
            }

            return -1;
        }

        // ==================== 长期记忆：把一段短期对话压缩进去 ====================

        /// <summary>短期历史攒够了没有（够了就该压缩一批进长期记忆）。</summary>
        // ★ 2026-11-07：打图事件/自动评论也会进 History，但它们不是“需要长期记住的对话”。
        //   以前 52 条里一半是 break/miss 场景，照样触发压缩，一天多打十几次接口。
        //   现在只要求“真聊天”也攒够 6 条，再谈压缩。
        public bool NeedsCompression => MaxMessages > 0
                                         && History.Count >= MaxMessages + CompressionThreshold
                                         && History.Count(m => !m.IsScene && !string.IsNullOrWhiteSpace(m.Content)) >= 6;

        /// <summary>
        /// 挑出**这一批要压缩掉**的消息：权重最低的 N 条（同权重时最旧的优先），
        /// 最近 6 条不参与（那是当前对话现场）。
        /// </summary>
        public List<ChatMessage> PickCompressionBatch(int count = 16)
        {
            const int keepRecent = 6;

            var candidates = new List<(int Index, ChatMessage Msg)>();

            for (int i = 0; i < Math.Max(0, History.Count - keepRecent); i++)
                candidates.Add((i, History[i]));

            return candidates
                   .OrderBy(c => c.Msg.Weight)
                   .ThenBy(c => c.Index)
                   .Take(Math.Max(1, count))
                   .OrderBy(c => c.Index)
                   .Select(c => c.Msg)
                   .ToList();
        }

        /// <summary>
        /// 把压缩结果写进长期记忆，并把那一批从短期历史里移除。
        /// （压缩本身由模型做，见 <see cref="SwaetBrain"/>；这里只管存取。）
        /// </summary>
        public void ApplyCompression(List<ChatMessage> batch, IEnumerable<string> longTermLines)
        {
            foreach (string line in longTermLines)
            {
                string t = (line ?? "").Trim().TrimStart('-', '·', '*', ' ').Trim();

                if (t.Length == 0)
                    continue;

                // ★ 真机实证（2026-10-04）：长期记忆攒满 20 条时，里面 6 条是同一件事的不同说法
                //   （「主人音游累计时长约 414/415 小时…」、「…挑图磨蹭」各五六个版本）——
                //   额度全浪费在重复上。所以同义的新版本要**替换**旧版本，而不是并列存着。
                LongTerm.RemoveAll(old => SameFact(old, t));

                if (!LongTerm.Contains(t))
                    LongTerm.Add(t);
            }

            while (LongTerm.Count > MaxLongTerm)
                LongTerm.RemoveAt(0);

            foreach (var m in batch)
                History.Remove(m);

            Save();
        }

        /// <summary>
        /// 长期记忆里同一件事的不同版本只留**最新那条**（读档时跑一次，顺手修好已经被写重复的记忆文件）。
        ///
        /// 真机实证（2026-10-04）：`LongTerm` 攒满 20 条时，里面 6 条是同一个意思
        /// （「音游累计时长约 414/415 小时…」和「…挑图磨蹭」各五六个版本）——
        /// 等于把长期记忆的额度全花在重复上，别的记忆挤不进来。
        /// </summary>
        public void DedupeLongTerm()
        {
            int removed = 0;
            var kept = new List<string>();

            // 从**最新**往旧看：新的先留下，旧的被判成"同一件事"就丢掉
            for (int i = LongTerm.Count - 1; i >= 0; i--)
            {
                string line = LongTerm[i];

                if (kept.Exists(k => SameFact(k, line)))
                {
                    LongTerm.RemoveAt(i);
                    removed++;
                    continue;
                }

                kept.Add(line);
            }

            if (removed <= 0)
                return;

            SwaetLog.Log($"[记忆] 长期记忆里去掉 {removed} 条重复（同一件事的旧版本，只留最新那条）");
            Save();
        }

        /// <summary>
        /// 两条长期记忆是不是**同一件事**（近重复）。
        ///
        /// 判据：字符二元组 Jaccard 相似度 ≥ <see cref="same_fact_threshold"/>。
        /// 中文短句用字符二元组就够，不需要分词。
        ///
        /// 阈值 0.53 是**拿真机的 memory.json 量出来的**（2026-10-04 及 2026-11-20 复量，20 条长期记忆）：
        ///   • 明显是同一件事的不同版本：0.809 ~ 0.943（「时长 414 ↔ 415 小时」、「…挑图磨蹭」各版本）
        ///   • 语义是同一件事、措辞差别较大的：**0.588**（「除打音游外还开发插件…闷头敲代码不理我」）
        ///   • 「打图时绝不能说你能收…」两条几乎同一规矩：**0.541**（原阈值 0.55 放过，白占一格）
        ///   • 相关但不是一件事的：**0.447**（两条「常无视我搭话」，一条多了「独自等他会觉得没意思」）
        /// → 取 0.53：能收掉 0.541 那对，又不会把 0.447 那对（有额外信息）并掉。
        /// </summary>
        public static bool SameFact(string a, string b) => similarity(a, b) >= same_fact_threshold;

        private const double same_fact_threshold = 0.53;

        private static double similarity(string a, string b)
        {
            a = (a ?? "").Trim();
            b = (b ?? "").Trim();

            if (a.Length == 0 || b.Length == 0)
                return 0;

            if (a == b)
                return 1;

            if (a.Length < 6 || b.Length < 6)
                return 0;

            var sa = bigrams(a);
            var sb = bigrams(b);

            if (sa.Count == 0 || sb.Count == 0)
                return 0;

            int inter = sa.Count(s => sb.Contains(s));

            return (double)inter / (sa.Count + sb.Count - inter);
        }

        private static HashSet<string> bigrams(string s)
        {
            var set = new HashSet<string>();

            for (int i = 0; i + 1 < s.Length; i++)
                set.Add(s.Substring(i, 2));

            return set;
        }

        /// <summary>
        /// 拼给模型的压缩请求（把一批对话压成 1~3 条长期记忆）。
        /// 抽成 public 是为了离线测试能跑同一套措辞。
        /// </summary>
        public static string BuildCompressionUser(IReadOnlyList<ChatMessage> batch, IReadOnlyList<string> existing)
        {
            var sb = new StringBuilder();
            sb.Append("（这是一段你和主人的旧对话，现在要**压缩成长期记忆**。\n");

            if (existing != null && existing.Count > 0)
                sb.Append("你已经记着的长期记忆：\n" + string.Join("\n", existing.Select(l => "- " + l)) + "\n");

            sb.Append("旧对话：\n");

            foreach (var m in batch)
            {
                string who = m.IsUser ? (m.IsScene ? "（场面）" : "主人") : "你";
                sb.Append($"{who}：{m.Content}\n");
            }

            sb.Append("\n要求：只留**长期有用**的 —— 主人的稳定偏好/习惯/目标、你们关系的变化、"
                      + "你答应过他的事、他反复提到的东西。\n"
                      + "**丢掉**：某一局的具体成绩（连击/准度/miss/分数）、某张图的具体难度数据、"
                      + "当时的天气和界面、一次性的吐槽。\n"
                      // ★ 2026-10-04 真机实证：长期记忆里出现过 6 条同一个意思的不同版本（时长 414/415、
                      //   「挑图磨蹭」五六版），把额度用光了。所以这里写死：同一件事只输出**最新合并版**。
                      + "⚠️ 如果这条内容和上面「你已经记着的长期记忆」里某一条是**同一件事**"
                      + "（只是数字/时间/说法更新了），就**只输出合并后的最新那一句**，"
                      + "**不要再并列一条**；真的不一样才新增。\n"
                      + "输出 **1~3 行**，每行以「- 」开头，一行一件事，不要编号、不要解释、不要复述原文。"
                      + "没有值得记的就只输出「- （无）」。）");

            return sb.ToString();
        }

        /// <summary>从模型输出里解析长期记忆行（`- xxx`）。</summary>
        public static List<string> ParseLongTerm(string? reply)
        {
            var list = new List<string>();

            if (string.IsNullOrWhiteSpace(reply))
                return list;

            foreach (string raw in reply!.Split('\n'))
            {
                string t = raw.Trim();

                if (!t.StartsWith("-", StringComparison.Ordinal) && !t.StartsWith("·", StringComparison.Ordinal))
                    continue;

                t = t.TrimStart('-', '·', '*', ' ').Trim();

                if (t.Length == 0 || t.Contains("（无）") || t.Contains("(无)"))
                    continue;

                if (!list.Contains(t))
                    list.Add(t);
            }

            return list;
        }

        private static string now() => DateTime.Now.ToString("MM-dd HH:mm");

        /// <summary>
        /// 「这句话是多久以前说的」——用户 2026-10-04 第 1 条：
        /// 对话要完全依照**有时效性**的记忆回答，那就得让她看得见时效。
        /// 有 <see cref="ChatMessage.AtMs"/> 就用它；老记忆没有时间戳 → 退回按 <c>When</c> 猜（猜不到给空串）。
        /// </summary>
        public static string RelativeLabel(ChatMessage m)
        {
            long at = m.AtMs;

            if (at <= 0)
                return WhenLabel(m.When);

            double minutes = (DateTimeOffset.Now.ToUnixTimeMilliseconds() - at) / 60000.0;

            if (minutes < 1)
                return "刚刚";

            if (minutes < 60)
                return $"{(int)minutes} 分钟前";

            if (minutes < 60 * 24)
                return $"{(int)(minutes / 60)} 小时前";

            if (minutes < 60 * 24 * 2)
                return "昨天";

            if (minutes < 60 * 24 * 14)
                return $"{(int)(minutes / (60 * 24))} 天前";

            return "更早以前";
        }

        /// <summary>老记忆（只有 "MM-dd HH:mm"）的兜底：拿月日跟今天比。</summary>
        private static string WhenLabel(string? when)
        {
            if (string.IsNullOrWhiteSpace(when))
                return "";

            if (!DateTime.TryParseExact(when, "MM-dd HH:mm", null,
                                        System.Globalization.DateTimeStyles.None, out DateTime parsed))
                return "";

            var guess = new DateTime(DateTime.Now.Year, parsed.Month, parsed.Day, parsed.Hour, parsed.Minute, 0);

            if (guess > DateTime.Now.AddDays(1))
                guess = guess.AddYears(-1);

            double minutes = (DateTime.Now - guess).TotalMinutes;

            if (minutes < 0)
                return "刚刚";

            if (minutes < 60)
                return $"{(int)minutes} 分钟前";

            if (minutes < 60 * 24)
                return $"{(int)(minutes / 60)} 小时前";

            return $"{(int)(minutes / (60 * 24))} 天前";
        }

        public void Remember(string note)
        {
            if (string.IsNullOrWhiteSpace(note))
                return;

            note = note.Trim();
            if (Notes.Contains(note))
                return;

            Notes.Add(note);
            SwaetLog.Log($"记下了：{note}");
            Save();
        }

        public void Forget()
        {
            History.Clear();
            Transcript.Clear();
            Notes.Clear();
            LongTerm.Clear();
            Recent.Clear();
            RollingSummary = "";
            SummaryUntilMs = 0;
            SwaetEmotionState.Reset();
            Save();
            SwaetLog.Log("记忆已清空（含长期记忆 / 滚动摘要）");
        }

        // ==================== 读给 AI ====================

        /// <summary>
        /// 取一份可以塞进 messages 数组的历史快照。
        /// 末尾那条还没被回答的 user 消息会被去掉 —— 因为这次的请求自己会带上当前这句话。
        ///
        /// ⚠️ **她念过数据（难度/档位/键型）的旧回答不原样进请求**（见 <see cref="IsDataDump"/>）：
        ///    这种回答会被模型当成"我说过的事实"直接复述，换图也不改口（真机实锤）。
        ///    但**整条删掉也不行**（用户 2026-10-24：「上下文能力还是不够强」）：
        ///    她上一句推荐完图、这一句被删了，下一句主人说「rf10 的哦」就变成**连着两条 user**，
        ///    她自然接不上"刚才推荐的是哪张"。所以现在**原位换成占位句**：
        ///    轮次还看得出来，数字一个都不留。
        ///
        /// ⚠️ 另外，超过半小时没有说话的**时间断层**会在那一条前面标上日期时间
        ///    （`〔10-04 00:55〕`）—— 她的历史里可能混着二十天前的对话，
        ///    不标时间的话模型会把它们当成"刚刚还在聊"，这就是"记混"的另一个来源。
        /// </summary>
        public List<ChatMessage> SnapshotForRequest(int maxMessages = 0)
        {
            int dataDumps = 0;
            int toneFixed = 0;
            int scenes = 0;
            long prevAt = 0;
            bool first = true;
            var list = new List<ChatMessage>();

            foreach (var h in History)
            {
                if (string.IsNullOrWhiteSpace(h.Content))
                    continue;

                // ★ 2026-10-24（上下文实锤）：「打图评论 / 主动开口」是**场景记录**，
                //   以前它们以 user / assistant 混在 messages 里 —— 模型会把她自己那句
                //   「打了个哈欠 / 别一直坐着」当成**主人说的**，于是主人只回一句
                //   「不能浪费时间」，她就能接成「睡觉怎么算浪费时间」。
                //   对话数组只留**真聊天**；她自己的评论由 system 的「你刚才说过的话」带着。
                if (h.IsScene)
                {
                    if (h.AtMs > 0)
                        prevAt = h.AtMs;

                    scenes++;
                    continue;
                }

                string content = h.Content;

                if (!h.IsUser && SwaetToneGate.NeedsSanitize(content))
                {
                    // ★ 2026-11-21：她以前说过「这张你本来就该收 / 0 miss 还 FC…」——
                    //   原样喂回去等于自己教自己继续说。先洗掉禁句 / 成绩单朗读。
                    content = SwaetToneGate.Sanitize(content);
                    toneFixed++;
                }
                else if (!h.IsUser && IsDataDump(content))
                {
                    content = DataDumpPlaceholder;
                    dataDumps++;
                }

                string? tag = timeTag(h, prevAt, first);

                if (tag != null)
                    content = "〔" + tag + "〕" + content;

                if (h.AtMs > 0)
                    prevAt = h.AtMs;

                first = false;

                // ⚠️ **保留 kind（chat / scene）**：闸门的"允许数字"要把打图记录剔掉
                //    （真机实锤 2026-10-03：她拿旧场景里的「218 连 / miss 0」给新一局做评价），
                //    以前这里 new ChatMessage(role, content) 把 kind 丢成默认的 "chat" → 分不出来。
                list.Add(new ChatMessage(h.Role, content, h.When, h.Kind, h.Weight) { AtMs = h.AtMs });
            }

            if (dataDumps > 0)
            {
                SwaetLog.Log($"[记忆] 本次请求把 {dataDumps} 条念过数据的旧回答改成了占位句"
                             + "（保留轮次，免得下一句接不上；数字一个都不留）");
            }

            if (toneFixed > 0)
            {
                SwaetLog.Log($"[记忆] 本次请求把 {toneFixed} 条「该收 / 念成绩」的旧回答洗成了中性说法"
                             + "（不让她照着自己以前那句学）");
            }

            if (scenes > 0)
                SwaetLog.Log($"[记忆] 本次请求把 {scenes} 条打图/主动开口的场景记录放进 system 的【活动记录】"
                             + "（不混进 messages，避免把她的评论当成主人说的）");

            while (list.Count > 0 && list[^1].IsUser)
                list.RemoveAt(list.Count - 1);

            // 2026-11-07：system 里已经有当前话题 / 摘要 / 重要旧话，messages 不必把
            // 四十条历史原样全发。只留最近这段；起点必须是主人，免得从她半句话开始。
            if (maxMessages > 0 && list.Count > maxMessages)
            {
                int start = list.Count - maxMessages;

                while (start < list.Count && !list[start].IsUser)
                    start++;

                if (start < list.Count)
                    list = list.GetRange(start, list.Count - start);
            }

            return list;
        }

        /// <summary>
        /// 她念过数据的旧回答在原位保留成这样一句 —— 不删轮次，也不给数字。
        /// </summary>
        public const string DataDumpPlaceholder = "（你在这里报过那张图的数据，已经过时了；这一轮不许再念那些数）";

        /// <summary>
        /// 时间断层标记：第一条、或者和上一条隔了半小时以上才标一次。
        /// 没时间戳的老记录用 <see cref="ChatMessage.When"/>（它本来就是 "MM-dd HH:mm"）。
        /// </summary>
        private static string? timeTag(ChatMessage m, long prevAt, bool first)
        {
            if (m.AtMs > 0)
            {
                if (!first && prevAt > 0 && m.AtMs - prevAt <= 30 * 60_000L)
                    return null;

                return DateTimeOffset.FromUnixTimeMilliseconds(m.AtMs).LocalDateTime.ToString("MM-dd HH:mm");
            }

            return first && !string.IsNullOrWhiteSpace(m.When) ? m.When : null;
        }

        /// <summary>
        /// 短期记忆的**真实上限**：`MaxMessages + CompressionThreshold`。
        ///
        /// 为什么不是 `MaxMessages`：要多留一批给"压缩进长期记忆"（见 <see cref="NeedsCompression"/>）。
        /// 内存裁剪（<see cref="trim"/>）和落盘（<see cref="Save"/>）**必须用同一个上限** ——
        /// 以前 Save() 用的是 MaxMessages，于是刚攒到阈值的消息一存盘就被删了，压缩永远不触发。
        /// </summary>
        public static int HardCap => MaxMessages > 0 ? MaxMessages + CompressionThreshold : 0;

        /// <summary>把最旧的削到上限之内（落盘用；public 是为了让 <c>测试\SwaetTest.exe</c> 直接验它）。</summary>
        public static void TrimOldestToCap(List<ChatMessage> history)
        {
            while (HardCap > 0 && history.Count > HardCap)
                history.RemoveAt(0);
        }

        /// <summary>
        /// 「你刚才说过的话」—— 主人回头问你之前说过的内容时，你要能对得上。
        ///
        /// 用户 2026-10-03：「有时候问她一些她刚说的话其中的内容，她马上不记得 / 说其他话题了」。
        /// 为什么以前对不上：她**念过数据的旧回答会被整个剔出请求**（见 <see cref="IsDataDump"/>），
        /// 于是"你刚才说的那个米档位是什么"——她手上根本没有那句话，只能换话题。
        /// 这里把最近这几句**逐字**列进 system，并明确标注：这是**你说过的话**，不是本局数据。
        /// </summary>
        public string RecallBlock(int count = 5)
        {
            // 打图评论 / 主动开口属于 scene，由 ActivityBlock 单独列（避免同一个 system 里出现两遍）
            var mine = History.Where(m => !m.IsUser && !m.IsScene && !string.IsNullOrWhiteSpace(m.Content))
                              .TakeLast(Math.Max(1, count))
                              .ToList();

            if (mine.Count == 0)
                return "";

            var sb = new StringBuilder();
            sb.AppendLine("【你刚才说过的话（逐字，主人回头问起就照着答）】");

            foreach (var m in mine)
                sb.AppendLine($"- （{RelativeLabel(m)}）" + SwaetToneGate.Sanitize(m.Content).Trim());

            sb.Append("⚠️ 上面是**你自己说过的话**，不是数据：主人问「你刚才说什么 / 你刚说的那个是什么意思」就照它答，");
            sb.Append("**不许说不记得、不许换话题**；里面的数字/档位是**当时**的，不许当成本局或这张图的数据再念一遍");
            sb.Append("（数据一律以当前上下文为准）；上面确实没有的，就如实说「这句我没记清，你再说一遍」。");

            return sb.ToString();
        }

        /// <summary>
        /// 【你最近的活动记录】—— 用户反复强调：「每句对话和行为都要登记进短期记忆，
        /// 每次生成都要根据记忆生成」。
        ///
        /// 为什么不能直接把这些 scene 记录塞进 messages：
        ///   2026-10-24 真机实锤 —— 她自己的「打了个哈欠 / 别一直坐着」以 user 角色混进 messages，
        ///   主人只回一句「不能浪费时间」，她就接成「睡觉怎么算浪费时间」，把自己的话当成主人说的。
        ///
        /// 所以这里以 **system** 形式列出，并逐条标「场上 / 你说」，角色不会错；
        /// 对话/行为的文字保留，但闸门会把这一段排除（旧数字不许当本局数据）。
        /// </summary>
        public string ActivityBlock(int count = 24, long sinceMs = 0)
        {
            var scenes = History.Where(m => m.IsScene && !string.IsNullOrWhiteSpace(m.Content)
                                            && (sinceMs <= 0 || m.AtMs >= sinceMs))
                                .TakeLast(Math.Max(1, count))
                                .ToList();

            if (scenes.Count == 0)
                return "";

            var sb = new StringBuilder();
            sb.AppendLine("【你最近的活动记录（都是**你自己**或场上发生的，不是主人说的话）】");

            foreach (var m in scenes)
            {
                string text = SwaetToneGate.Sanitize(m.Content).Trim().Replace("\n", " ");

                // 场上事件（[miss 3] / [断连…] 这种）只保留事件标签，别把整张图的数据再灌一遍
                if (m.IsUser)
                {
                    var label = Regex.Match(text, @"^\s*\[(.*?)\]");

                    if (label.Success)
                        text = "[" + label.Groups[1].Value + "]";
                }

                if (text.Length > 200)
                    text = text[..200] + "…";

                sb.AppendLine($"- （{RelativeLabel(m)}）" + (m.IsUser ? "场上：" : "你说：") + text);
            }

            sb.AppendLine("⚠️ 这些是你/场上发生过的事，**不是主人说的**：接话时可以用，但别把「场上」当成他的话，");
            sb.Append("旧数字只是当时的记录，**不许当成本局数据再念**；每次开口前先扫一眼这里 + 【你刚才说过的话】+ 当前话题，");
            sb.Append("**至少接住其中一件**，别装作没发生过、也别另起一个完全无关的话题。");

            return sb.ToString();
        }

        /// <summary>
        /// 把【活动记录】从一段 system 里剥掉，只给**数字/键型/档位闸门**用：
        /// 旧评论里的 342 连、miss 3 不能被当成这一局允许的数字。
        /// </summary>
        public static string StripActivityBlock(string? system)
        {
            if (string.IsNullOrEmpty(system))
                return system ?? "";

            int start = system.IndexOf("【你最近的活动记录", StringComparison.Ordinal);

            if (start < 0)
                return system;

            int end = system.IndexOf("\n\n【", start + 2, StringComparison.Ordinal);
            return end < 0 ? system[..start] : system[..start] + system[(end + 2)..];
        }


        /// <summary>
        /// 【她回答时要先依据的事】—— 用户 2026-10-03：
        /// 「她的每一句回答都要**基于记忆的权重**来回答」。
        ///
        /// 做法：① 长期记忆（最稳的、已经压过的）+ ② 短期记忆里**权重最高**的、主人说过的话，
        /// 按权重从高到低列出来，并按档位标注「他反复提过 / 他说过 / 当时随口说的」，
        /// 让模型取舍时**优先依据靠前的**，而不是被最近一句玩笑带跑。
        ///
        /// ⚠️ 故意**不写数字权重**（写成「权重 4.5」她会顺口念出来，数字闸门又得收拾一遍）。
        /// </summary>
        public string ImportantBlock(int count = 6, IReadOnlyCollection<ChatMessage>? skip = null,
                                     int maxLongTerm = 0, string? query = null)
        {
            var mine = new List<ChatMessage>();

            foreach (var m in History)
            {
                if (m.IsScene || !m.IsUser || string.IsNullOrWhiteSpace(m.Content))
                    continue;

                mine.Add(m);
            }

            if (mine.Count == 0 && LongTerm.Count == 0)
                return "";

            var sb = new StringBuilder();
            sb.AppendLine("【回答时先依据这些（按重要性排，越靠前越确定）】");

            if (LongTerm.Count > 0)
            {
                sb.AppendLine("① 你长期记得的事（最稳）：");

                // 2026-11-07：长期记忆攒满二十条时，system 里一次列二十行太贵。
                // 主对话只取最相关的十行（有当前这句话就按相似度 + 新近度挑），
                // 其它调用方不传 maxLongTerm，行为不变。
                IEnumerable<string> lines = LongTerm;

                if (maxLongTerm > 0 && LongTerm.Count > maxLongTerm)
                {
                    lines = LongTerm
                        .Select((t, i) => (Text: t, Index: i, Score: (query == null ? 0 : similarity(query, t)) + i * 0.0001))
                        .OrderByDescending(x => x.Score)
                        .Take(maxLongTerm)
                        .OrderBy(x => x.Index)
                        .Select(x => x.Text);
                }

                foreach (string t in lines)
                    sb.AppendLine("- " + t);
            }

            if (mine.Count > 0)
            {
                // ★ 2026-10-24（用户第 2 条「当前聊天的话题权重大一些」）：
                //   ① 已经在【你们此刻正在聊的话题】里**逐字列过**的那几句，这里不再列 ——
                //      重复列会让同一句话在 system 里出现两次，而且位置靠后会显得像"旧事"；
                //   ② 排序除了历史权重，再叠加**近因加成**（<see cref="RecencyBonus"/>）——
                //      以前是纯权重排序，于是 19 天前那句重话永远压着今天刚聊的。
                if (skip != null && skip.Count > 0)
                    mine = mine.Where(m => !skip.Contains(m)).ToList();

                if (mine.Count > 0)
                {
                    var top = mine.OrderByDescending(m => m.Weight + RecencyBonus(m))
                                  .ThenByDescending(m => m.AtMs)
                                  .Take(Math.Max(1, count)).ToList();

                    sb.AppendLine("② 他以前说过的、比较重要的话（旧话，只是背景）：");

                    foreach (var m in top)
                    {
                        string tag = m.Weight >= 4.5 ? "（他明确说过）"
                                   : m.Weight >= 3.5 ? "（他说过的）"
                                   : "（当时随口说的）";

                        sb.AppendLine($"- （{RelativeLabel(m)}）" + m.Content.Trim() + tag);
                    }
                }
            }

            sb.Append("⚠️ 取舍规则：和主人有关的事实/偏好，**优先依据靠前的**；")
              .Append("两条打架时**以靠前的为准**，别被最后一句玩笑话带跑；")
              .Append("标着「当时随口说的」那些**不许**当成他长期的偏好或事实（顶多当玩笑接一句）；")
              .Append("**但【你们此刻正在聊的话题】永远高于这里的一切** —— 上面这些都只是背景，别拿它们另起话题。");

            return sb.ToString();
        }

        /// <summary>
        /// 【你只知道这些】—— 用户 2026-10-04 第 1 条：
        /// 「对话要完全完全依照**有时效性的记忆和搜索内容**回答」。
        ///
        /// 写死三件事：① 只能用上面记忆块 + 这次上下文里的东西；② 不在这上面的**不许装记得、不许编**；
        /// ③ 记忆行上的**时间标注是有效的**（刚刚 / 昨天 / N 天前），要分清新旧。
        /// </summary>
        public static string GroundingBlock()
            => "【你只知道这些】\n"
               + "- 上面**记忆块**里的（每行都带「刚刚 / N 分钟前 / 昨天 / N 天前」这种**时间标注**）"
               + "+ 这次对话里我给你的上下文（图的数据、你的状态、他自己填的东西）。\n"
               + "- ⚠️ **不在这上面的，一个字都不许编**：不许说「我记得你以前…」（上面没有就是没有）、"
               + "不许编别人的事、也不许编网上/新闻/赛事的具体内容（你**没有联网**）。\n"
               + "- 拿不准**先翻一遍上面的记忆块和他这一句**（包括更早以前聊过的事）；"
               + "真没有就如实说没记住 / 不确定，比编了强 —— 但**别一开口就用「我这边没有」打发他**。\n"
               + "- **时间标注要用起来**：标「刚刚 / 几分钟前」的是刚发生的，标「昨天 / N 天前」的是旧的，"
               + "别把旧的当成刚说的、也别把刚说的当成老黄历。";

        /// <summary>
        /// 账号画像块（**单独一块**，不跟长笔记一起被预算丢掉）。
        ///
        /// 2026-11-07 真机：他问「我的总 pp 多少」，她却说「账号里的东西我摸不着，只读得到屏幕」。
        /// 查提示词原文发现 `【主人账号…】` 被 `SwaetContextAssembler` 当成「账号/笔记」整块丢了
        /// （预算不够时它的优先级只有 55），但账号数据其实早就在 <see cref="Profile"/> 里。
        ///
        /// 所以账号必须独立、高优先级、且带一句「这是本地读到的，不是屏幕」——
        /// 否则模型会拿「看不到屏幕」当理由，把他问 pp 当成问这张图。
        /// </summary>
        public string ProfileBlock()
        {
            if (string.IsNullOrWhiteSpace(Profile))
                return "";

            var sb = new StringBuilder();
            sb.AppendLine("【主人账号（本地 osu! 登录账号读到的，不是屏幕；随时会变，以这份为准）】"
                          + SwaetSpeech.Naturalize(Profile));

            // 数据刚变过就提醒她一句，聊天时更容易主动提到
            if (ProfileUpdatedAt > 0 && DateTimeOffset.Now.ToUnixTimeMilliseconds() - ProfileUpdatedAt < 30 * 60 * 1000)
                sb.AppendLine("（这份数据是刚刚才更新的，聊天时可以自然地提一句，但别把数字一个个念出来。）");

            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// 长期记忆 + 长期笔记 + 账号画像，对话历史走 messages 数组，不再拼进 system prompt。
        ///
        /// <paramref name="includeLongTerm"/> = false 时**不列长期记忆**：
        /// <see cref="ImportantBlock"/> 的「① 你长期记得的事（最稳）」已经逐条列过一遍了，
        /// 这里再列一次 = 同样的二十行写两遍（2026-10-24 实测：重复 20 行、1229 字，
        /// 占整个 system 的 14%，白烧 token）。主对话路径传 false，其它地方默认 true 不变。
        /// </summary>
        public string NotesBlock(bool includeLongTerm = true, bool includeProfile = true)
        {
            var sb = new StringBuilder();

            if (includeProfile)
            {
                string profileBlock = ProfileBlock();

                if (profileBlock.Length > 0)
                    sb.AppendLine(profileBlock);
            }

            if (LongTerm.Count > 0 && includeLongTerm)
            {
                if (sb.Length > 0)
                    sb.AppendLine();

                // ★ 用户 2026-10-03 第 5 条：短期记忆攒够 → **压缩进长期记忆** → 以后就靠这一段认人。
                sb.AppendLine("【长期记忆（以前的对话压缩来的，是**你记得的事**）】");
                foreach (string l in LongTerm)
                    sb.AppendLine("- " + l);
            }

            if (Notes.Count > 0)
            {
                if (sb.Length > 0)
                    sb.AppendLine();

                sb.AppendLine("【你记得的事】");
                foreach (string n in Notes)
                    sb.AppendLine("- " + n);
            }

            return sb.ToString().Trim();
        }

        /// <summary>
        /// **你们此刻正在聊的那几句**（最近的真聊天，不含打图事件 / 弹幕），按时间顺序。
        ///
        /// 末尾那条还没被回答的 user 会去掉（和 <see cref="SnapshotForRequest"/> 一致）——
        /// 那一条本来就会作为这次的「当前」发出去，不用再列一遍。
        ///
        /// 为什么需要这个（用户 2026-10-24：「让当前聊天的话题回复权重大一些，避免出现说不应景的话」）：
        ///   以前 system 里只有「① 长期记忆（最稳）」和「② 按**权重**排的他以前说过的话」——
        ///   而权重是**历史累计**的，于是 19 天前那句「推荐我打什么键型」能排到最前面，
        ///   今天刚聊的话题反而不在里面。她照着那份清单说话，自然就"不应景"。
        /// </summary>
        public List<ChatMessage> CurrentTopicMessages(int count = 4, int maxAgeMinutes = 45)
        {
            var list = History.Where(h => !h.IsScene && !string.IsNullOrWhiteSpace(h.Content)).ToList();

            while (list.Count > 0 && list[^1].IsUser)
                list.RemoveAt(list.Count - 1);

            // ⚠️ **只收"还在聊"的**：整局打图期间没有真聊天，历史尾巴上可能是几小时前、甚至几天前的对话。
            //    那种东西当"此刻正在聊的话题"喂给她，等于叫她接着几天前的话题说话 ——
            //    真机导出提示词时抓到的就是这样（「帮我查一下 osu!lazer 最新版本」，标着"更早以前"，
            //    却被摆在【最高优先级】里）。所以超过 maxAgeMinutes 的一律不要，全都太旧就直接返回空。
            long now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
            long maxAgeMs = Math.Max(1, maxAgeMinutes) * 60_000L;

            list = list.Where(m => m.AtMs > 0 && now - m.AtMs <= maxAgeMs).ToList();

            int take = Math.Max(2, count);

            return list.Count <= take ? list : list.GetRange(list.Count - take, take);
        }

        /// <summary>
        /// 【你们此刻正在聊的话题】—— 放在 system 记忆块的**最前面**，权重高于任何旧记忆。
        ///
        /// 用户 2026-10-24 第 2 条：「让**当前聊天的话题**回复权重大一些，避免出现说不应景的话」。
        /// 做法是把最近几轮真聊天**原样**摆到最前面，并写死三条：
        /// ① 这一句必须接着它说；② 不许把旧事搬出来当新话题；③ 话题和游戏无关时不许提游戏数据。
        /// （③ 是"不应景"最常见的样子：他在说学校的事，她回一句「连击稳一点」。）
        ///
        /// ⚠️ 只在**真的还在聊**的时候给：最近一句真聊天超过 45 分钟 → 这一段整块不出现
        /// （否则打了一晚上图，她会被告知"此刻正在聊"的是几小时前那句）。
        /// </summary>
        public string CurrentTopicBlock(int count = 4)
        {
            var recent = CurrentTopicMessages(count);

            if (recent.Count == 0)
                return "";

            var sb = new StringBuilder();
            sb.AppendLine("【你们此刻正在聊的话题（**最高优先级**，先接这个）】");

            foreach (var m in recent)
                sb.AppendLine($"- {(m.IsUser ? "主人" : "你")}（{RelativeLabel(m)}）："
                              + (m.IsUser ? m.Content.Trim() : SwaetToneGate.Sanitize(m.Content).Trim())
                                         .Replace("\n", " "));

            sb.AppendLine("⚠️ 你这一句**必须接着这里**说 —— 他刚问的 / 刚说的那个，就是你该答的那件事。");
            sb.AppendLine("⚠️ **不许另起话题**，也不许把下面【回答时先依据这些】里的**旧事**拿出来当新话题：");
            sb.AppendLine("   旧记忆只在**被他问起**时才是依据，**当下这一轮永远优先**。");
            sb.AppendLine("⚠️ 如果这个话题和屏幕上的游戏无关（他正在说自己的事），就**一个字都别提**");
            sb.AppendLine("   连击 / 准度 / miss / 难度 / 谱面 —— 那不是此刻该说的话。");

            return sb.ToString().Trim();
        }

        /// <summary>
        /// **近因加成**：越近说的话，排序时越靠前（用户 2026-10-24：「当前聊天的话题权重大一些」）。
        ///
        /// 为什么不改 <see cref="WeightOf"/>：那是"这句话值不值得长期记住"的口径，
        /// 会被裁历史 / 压缩长期记忆复用；改它会把 19 天前的重话也一起改写。
        /// 这里只在**排序**上给"刚刚说过"的东西加权：
        /// 一小时以内 +2（相当于跨一个重量级）、六小时以内 +1、更早的不加。
        /// </summary>
        public static double RecencyBonus(ChatMessage m)
        {
            if (m.AtMs <= 0)
                return 0;

            double hours = (DateTimeOffset.Now.ToUnixTimeMilliseconds() - m.AtMs) / 3600000.0;

            if (hours <= 1)
                return 2;
            if (hours <= 6)
                return 1;

            return 0;
        }

        /// <summary>
        /// 她最近说过的**开头**（给 system prompt 当「别再重复」的清单）。
        ///
        /// ⚠️ 实测踩坑：以前这里塞的是完整句子（最多 10 句、每句 60 字），
        ///    结果它变成了**风格范本** —— 她糊出来的那些乱七八糟的句子被存在这里，
        ///    她又照着自己的糊句子写，越滚越糊（用户：「你告诉我这句话是人看懂的？」）。
        ///    所以现在只给**很短的片段**（只够认出「这句话我说过了」），
        ///    并且不再要求「换句式」（那个要求会把她逼出更怪的句子）。
        /// </summary>
        public string RecentLinesBlock(int count = 6)
        {
            var lines = History.Where(m => !m.IsUser && !string.IsNullOrWhiteSpace(m.Content))
                               // ⚠️ 念过数据的旧回答**不能进"别重复"清单**：那个清单在 system 里，
                               //    等于把「（凑近屏幕）Hitsugi to Futago ~ Epsilon ~，米档位 Epsilon mid/high…」
                               //    当范文摆在她眼前（真机就是这么被复述走的）。见 IsDataDump。
                               .Where(m => !IsDataDump(m.Content))
                               // ★ 2026-11-21：说过「该收 / 能收」或一句念一串成绩的旧回答，
                               //   也不能当"最近开头"的范文（等于教她继续说）。
                               .Where(m => !SwaetToneGate.NeedsSanitize(m.Content))
                               // ⚠️ 带数字的句子也**不做范文**：那种基本是"3.35 星 / 195 BPM / 99.99%"
                               //    这类成绩或难度播报，学过去只会让她复述旧数（真机实锤见 SwaetStaleNameGate）。
                               .Where(m => !hasDigit(m.Content))
                               .Select(m => m.Content.Trim().Replace("\n", " "))
                               .Where(l => l.Length > 0)
                               .TakeLast(count)
                               .ToList();

            if (lines.Count == 0)
                return "";

            var sb = new StringBuilder();
            sb.AppendLine("【你最近说过的开头（别用一样的开头，但不用刻意换句式）】");

            // 只截很短的一段：够认出「说过了」，又不会变成照抄的范本
            foreach (string l in lines)
                sb.AppendLine("- " + (l.Length > 16 ? l[..16] + "…" : l));

            return sb.ToString().Trim();
        }

        public static void SetProfile(SwaetMemory memory, string profile)
        {
            if (string.IsNullOrWhiteSpace(profile) || memory.Profile == profile)
                return;

            memory.Profile = profile;
            memory.Save();
        }
    }
}
