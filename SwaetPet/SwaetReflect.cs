using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SwaetPet
{
    /// <summary>定期思考整理里的一条「发生过的事」（finish / miss / pattern / pet / chat）。</summary>
    public sealed class ReflectEvent
    {
        public string Kind { get; set; } = "";

        /// <summary>一句话细节（取自记忆里的那条记录，已截断）。</summary>
        public string Detail { get; set; } = "";

        public long AtMs { get; set; }
    }

    /// <summary>
    /// 「一件值得记住的具体事」的**候选**。
    ///
    /// 为什么不直接写进长期记忆：模型每次整理都会顺手写一句「值得记住的事」，
    /// 但单次整理很容易写出「他打图很努力」这种听着像回事、其实什么都没说的事。
    /// 所以先进候选区，**同一条（相似度 ≥0.65）在不同次整理里出现 2 次**才提升进
    /// <see cref="SwaetMemory.Notes"/> —— 两次独立整理都想起来的，才算真的值得记。
    /// </summary>
    public sealed class ReflectCandidate
    {
        public string Text { get; set; } = "";

        /// <summary>这条在不同次整理里被写出来过几次。</summary>
        public int Seen { get; set; } = 1;

        public long FirstAtMs { get; set; }
        public long LastAtMs { get; set; }

        /// <summary>已经提升进长期记忆（候选留着，方便她自己想起来）。</summary>
        public bool Promoted { get; set; }
    }

    /// <summary>思考整理的状态（存 reflect.json，**不塞进 memory.json**）。</summary>
    public sealed class ReflectState
    {
        /// <summary>上次**成功**整理的时间（Unix 毫秒；0 = 从来没整理过）。失败不动它。</summary>
        public long LastReflectAtMs { get; set; }

        /// <summary>上次**发起**整理的时间（含失败）。只用于日志 / 排查。</summary>
        public long LastAttemptMs { get; set; }

        /// <summary>上次失败的时间（失败后也要歇一会儿，别连着打接口）。</summary>
        public long LastFailAtMs { get; set; }

        /// <summary>失败次数（成功不清零，方便看「这套配置到底能不能跑通」）。</summary>
        public int Failures { get; set; }

        /// <summary>一共成功整理过几次。</summary>
        public int Total { get; set; }

        /// <summary>今天（yyyyMMdd）前台整理了几次。</summary>
        public int FgDay { get; set; }
        public int FgCount { get; set; }

        /// <summary>今天（yyyyMMdd）后台整理了几次 —— 用户明确要求后台每天最多 2 次。</summary>
        public int BgDay { get; set; }
        public int BgCount { get; set; }

        // ---- 以下四个计数都按「上次整理以来」累计，整理成功就清零 ----
        public int FinishSince { get; set; }
        public int ChatSince { get; set; }
        public int PetSince { get; set; }
        public int PatternSince { get; set; }

        /// <summary>最近一件材料是什么时候（用来判断「安静了多久」）。</summary>
        public long LastMaterialAtMs { get; set; }

        /// <summary>素材扫描游标：记忆里已经看过哪一条（AtMs），避免同一件事重复计数。</summary>
        public long ScanUntilMs { get; set; }

        /// <summary>最近的事件（最多 <see cref="SwaetReflect.MaxEvents"/> 条）。</summary>
        public List<ReflectEvent> Events { get; set; } = new();

        /// <summary>记忆候选（最多 <see cref="SwaetReflect.MaxCandidates"/> 条）。</summary>
        public List<ReflectCandidate> Candidates { get; set; } = new();

        /// <summary>最近 10 条自己琢磨出来的念头（防重复用；也给 prompt 当「别跟这些像」的参照）。</summary>
        public List<string> RecentThoughts { get; set; } = new();

        /// <summary>上次整理出来的念头（写进下一次的素材）。</summary>
        public string LastThought { get; set; } = "";

        /// <summary>视角轮换游标（8 个角度轮着来，防模板化）。</summary>
        public int ViewIndex { get; set; }

        /// <summary>今天（yyyyMMdd）已经提升了几条候选进长期记忆。</summary>
        public int PromotedDay { get; set; }
        public int PromotedCount { get; set; }

        /// <summary>设置页 / 日志用的一行摘要。</summary>
        public string LastSummary { get; set; } = "";
    }

    /// <summary>
    /// 触发判断要用的上下文。
    ///
    /// 抽成独立的类而不是直接读插件单例：测试（不启动游戏）要能用假时钟、假的前后台状态
    /// 把每一条触发条件都验一遍，不联网、不碰游戏。
    /// </summary>
    public sealed class ReflectContext
    {
        /// <summary>当前时间（Unix 毫秒）。0 = 用模块自己的时钟。</summary>
        public long NowMs { get; set; }

        public bool InBackground { get; set; }
        public bool InGameplay { get; set; }
        public bool InEditor { get; set; }
        public bool BrainBusy { get; set; }
        public bool HasApiKey { get; set; } = true;

        /// <summary>上次真聊天的时间（刚聊完 20 秒内不整理）。</summary>
        public long LastChatAtMs { get; set; }

        public int Favor { get; set; }
    }

    /// <summary>一次思考整理解析出来的内容。</summary>
    public sealed class ReflectResult
    {
        public string MoodKind { get; set; } = "";
        public double MoodDelta { get; set; }
        public string MoodReason { get; set; } = "";
        public string Thought { get; set; } = "";
        public string Memory { get; set; } = "";

        /// <summary>有心情名、也有具体原因，才允许改心情。</summary>
        public bool HasMood => MoodKind.Length > 0 && MoodReason.Length > 0;

        public bool IsEmpty => !HasMood && Thought.Length == 0 && Memory.Length == 0;
    }

    /// <summary>
    /// **定期思考整理**（2026-12-12 用户第 2 条：「定期思考整理」，但触发要短、后台最多两次、防模板化记忆）。
    ///
    /// 跟 <see cref="SwaetGrowth"/> 的分工：
    ///   • 成长是**每几天**回顾一次大事（写日记 / 改自我认识 / 改性子），素材几千字；
    ///   • 这里是**每隔一两分钟**自己发一会儿呆：只看一小撮材料（<1500 字），
    ///     想出一句念头、一个心情变化、一条「值得记住的具体事」。
    ///
    /// 三条硬约束（用户点名要的）：
    ///   ① **触发要短**：打完 2 局 / 聊了 6 句 / 安静 3 分钟 / 12 分钟没想了 —— 任意一条就够，
    ///      最小间隔 90 秒，前台每天最多 8 次；
    ///   ② **后台最多两次**：osu! 不在前台时也允许想，但每个本地自然日**硬上限 2 次**（写进状态）；
    ///   ③ **防模板化**：8 个视角轮回 + 最近 3 条念头「不要重复」+ 出口用二元组 Jaccard（≥0.70 丢弃）
    ///      把套话和重复挡在外面。
    ///
    /// 状态单独存 `reflect.json`（跟 `growth.json` 同目录），不塞进 `memory.json`。
    /// </summary>
    public static class SwaetReflect
    {
        // ==================== 常量 ====================

        /// <summary>候选记忆最多留几条。</summary>
        public const int MaxCandidates = 30;

        /// <summary>最近事件最多留几条（素材里取最后 10 条）。</summary>
        public const int MaxEvents = 12;

        /// <summary>最近念头保留几条（防重复用）。</summary>
        public const int MaxRecentThoughts = 10;

        /// <summary>同一条候选每天最多提升几条进长期记忆。</summary>
        public const int MaxPromotePerDay = 2;

        /// <summary>写进 <see cref="SwaetMemory.Notes"/> 的条数上限（跟记忆模块自己的上限一致）。</summary>
        public const int MaxNotes = 40;

        /// <summary>候选相似度达到这个就算「同一条」。</summary>
        public const double CandidateDupThreshold = 0.65;

        /// <summary>念头相似度达到这个就丢弃（用户：≥0.70 丢弃）。</summary>
        public const double ThoughtDupThreshold = 0.70;

        /// <summary>念头长度范围（字）。</summary>
        public const int ThoughtMin = 8;
        public const int ThoughtMax = 48;

        /// <summary>心情变化量夹在 ±0.2。</summary>
        public const double MoodDeltaMax = 0.2;

        /// <summary>素材字数上限（用户要求 <1500 字，别把全量上下文塞进去）。</summary>
        public const int MaxMaterialChars = 1500;

        /// <summary>一次整理最多输出多少 token（三行而已，320 足够）。</summary>
        public const int MaxOutputTokens = 320;

        /// <summary>Tick 的节流：5 秒判一次（SwaetIdle.tick 是每帧调的）。</summary>
        private const int tick_interval_ms = 5_000;

        /// <summary>刚聊完这么多毫秒内不整理（让这一轮话说完）。</summary>
        private const long chat_quiet_ms = 20_000;

        /// <summary>「安静很久」那条触发里，距上次整理至少要多久（5 分钟）。</summary>
        private const long quiet_min_since_reflect_ms = 5 * 60_000;

        /// <summary>启动后这条触发：距上次整理 ≥3 小时。</summary>
        private const long startup_stale_ms = 3 * 60 * 60_000;

        /// <summary>
        /// **8 个视角**，每次轮换一个写进 prompt。
        ///
        /// 这是防模板化的第一道：同样是「打图 / 聊天 / 沉默」，从不同角度看，
        /// 模型写出来的句式和意象就不会每次一样（用户：「防模板化记忆」）。
        /// </summary>
        public static readonly string[] Views =
        {
            "他今天说过的一句话",
            "你自己的身体感觉",
            "你看到的图（画面 / 界面 / 曲绘）",
            "你们之间的沉默",
            "一件很小的事",
            "你最近在意的东西",
            "他打图时的小动作",
            "你今天没说完的话",
        };

        /// <summary>出口要挡掉的套话（「正确的废话」——听着对，其实什么都没说）。</summary>
        private static readonly string[] bland_words =
        {
            "他很重要", "他是我最重要的人", "我喜欢他", "今天也很开心", "要好好陪他",
            "我要一直陪着他", "希望他一直开心", "他开心就好", "有他在就好", "今天也很充实",
            "我会好好珍惜", "要多关心他", "他一直都很好", "他对我很重要", "我会努力的",
        };

        // ==================== 状态 ====================

        private static ReflectState state = new();
        private static string directory = "";
        private static string filePath = "";
        private static long lastTickTicks;
        private static bool running;

        /// <summary>测试用假时钟偏移（<see cref="DebugAdvance"/> 推动它）。</summary>
        private static long debugOffsetMs;

        /// <summary>素材有变化但还没落盘（节流用）。</summary>
        private static bool dirty;

        private static long lastSaveTicks;

        private static long lastSkipLogTicks;

        /// <summary>提升候选的出口。默认写进 <see cref="SwaetPlugin.Instance"/> 的 Notes；测试可以换成假的。</summary>
        public static Action<string>? Promoter { get; set; }

        /// <summary>状态会被后台线程（整理请求回来）改、更新线程读 / 存 —— 一把锁防止边加边读。</summary>
        private static readonly object gate = new();

        public static ReflectState State => state;

        /// <summary>状态可用了没有（<see cref="Initialize"/> 之后才是 true）。</summary>
        public static bool Ready { get; private set; }

        public static string FilePath => filePath;

        // ==================== 存取 ====================

        /// <summary>由 <see cref="SwaetMemory.Load"/> 调（跟 growth.json 同目录，独立文件）。</summary>
        public static void Initialize(string? dir)
        {
            directory = dir ?? "";
            filePath = string.IsNullOrEmpty(directory) ? "" : Path.Combine(directory, "reflect.json");
            state = new ReflectState();
            Ready = false;

            try
            {
                if (filePath.Length > 0 && File.Exists(filePath))
                {
                    var loaded = JsonSerializer.Deserialize<ReflectState>(File.ReadAllText(filePath, Encoding.UTF8));

                    if (loaded != null)
                    {
                        state = loaded;
                        state.Events ??= new List<ReflectEvent>();
                        state.Candidates ??= new List<ReflectCandidate>();
                        state.RecentThoughts ??= new List<string>();
                        state.LastThought ??= "";
                        state.LastSummary ??= "";
                    }
                }

                state.Candidates.RemoveAll(c => c == null || string.IsNullOrWhiteSpace(c.Text));
                state.Events.RemoveAll(e => e == null);

                // ★ 第一次装 / 刚删过 reflect.json：不要把「从来没有想过」当成「已经 3 小时没想」，
                //   否则一启动就会拿旧聊天记录想一次、白花一次 token。
                //   把起点记成现在，之后靠「打完 2 局 / 聊 6 句 / 安静 3 分钟」这些真实材料触发。
                if (state.LastReflectAtMs <= 0)
                    state.LastReflectAtMs = NowMs();

                Ready = filePath.Length > 0;
                SwaetLog.Log($"[整理] 状态就绪（{(state.Total > 0 ? $"想过 {state.Total} 次，" : "")}"
                             + $"候选 {state.Candidates.Count} 条 / 今天的次数 前台 {state.FgCount}、后台 {state.BgCount}）");
            }
            catch (Exception e)
            {
                Ready = false;
                SwaetLog.Warn(e, "读取思考整理状态失败（这轮先不想）");
            }
        }

        /// <summary>测试 / 换存档用。</summary>
        public static void ResetForTests()
        {
            lock (gate)
            {
                state = new ReflectState();
                Ready = false;
                directory = "";
                filePath = "";
                debugOffsetMs = 0;
                running = false;
                Promoter = null;
                dirty = false;
                lastTickTicks = 0;
                lastSaveTicks = 0;
                lastSkipLogTicks = 0;
                moodWhyChecked = false;
                moodWhyMethod = null;
                moodCauseChecked = false;
                moodCauseMethod = null;
            }
        }

        /// <summary>测试用：直接换一份状态（不落盘）。</summary>
        public static void Adopt(ReflectState next, bool ready = true)
        {
            lock (gate)
            {
                state = next ?? new ReflectState();
                state.Events ??= new List<ReflectEvent>();
                state.Candidates ??= new List<ReflectCandidate>();
                state.RecentThoughts ??= new List<string>();
                Ready = ready;
            }
        }

        /// <summary>测试用：把模块时钟往前推（模拟过了这么久）。</summary>
        public static void DebugAdvance(double ms) => debugOffsetMs += (long)ms;

        /// <summary>模块现在认为的「现在」（Unix 毫秒，含测试偏移）。</summary>
        public static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + debugOffsetMs;

        /// <summary>本地自然日（yyyyMMdd）。测试要造「今天已经 2 次」的状态需要它。</summary>
        public static int DayOf(long nowMs)
        {
            DateTime local = DateTimeOffset.FromUnixTimeMilliseconds(nowMs).LocalDateTime;
            return local.Year * 10000 + local.Month * 100 + local.Day;
        }

        public static void Save()
        {
            if (!Ready || filePath.Length == 0)
                return;

            try
            {
                lock (gate)
                {
                    File.WriteAllText(filePath, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
                    dirty = false;
                    lastSaveTicks = Environment.TickCount64;
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "保存思考整理状态失败");
            }
        }

        /// <summary>素材每几秒就多一条：别每次都落盘，攒够 30 秒写一次。</summary>
        private static void SaveThrottled()
        {
            if (!dirty)
                return;

            if (Environment.TickCount64 - lastSaveTicks < 30_000)
                return;

            Save();
        }

        // ==================== 什么时候想 ====================

        /// <summary>
        /// 每帧被 <see cref="SwaetIdle"/> 调（自己节流成 5 秒一次）。
        ///
        /// 顺序：先收素材（记忆里新出现的打图 / 聊天 / 被摸）→ 再判要不要整理。
        /// 每次不管触发还是跳过都打日志说明原因，方便真机核对。
        /// </summary>
        public static void Tick()
        {
            if (!Ready)
                return;

            long nowTicks = Environment.TickCount64;

            if (nowTicks - lastTickTicks < tick_interval_ms)
                return;

            lastTickTicks = nowTicks;

            var plugin = SwaetPlugin.Instance;
            var config = plugin?.Config;

            if (plugin == null || config == null)
                return;

            try
            {
                Harvest(plugin.Memory);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[整理] 收素材出错（已忽略）");
            }

            SaveThrottled();

            if (running)
            {
                LogSkip("上一次整理还没回来", nowTicks);
                return;
            }

            var ctx = BuildContext(plugin, config);

            if (!ShouldRun(state, config, ctx, out string why))
            {
                LogSkip(why, nowTicks);
                return;
            }

            int fgCap = Math.Max(1, config.ReflectForegroundDailyCap);
            int bgCap = Math.Max(1, config.ReflectBackgroundDailyCap);

            SwaetLog.Log($"[整理] 触发：{why}（{(ctx.InBackground ? "后台" : "前台")}；"
                         + $"今天 前台 {state.FgCount}/{fgCap}、后台 {state.BgCount}/{bgCap}）");

            _ = ReflectNow(force: false);
        }

        /// <summary>
        /// 把跳过理由打出来，但别每 5 秒刷一行。
        /// 理由里的秒数一直在变（「距上次整理 26 秒」），按整条比较会永远不相等 → 统一 2 分钟一条。
        /// </summary>
        private static void LogSkip(string why, long nowTicks)
        {
            if (nowTicks - lastSkipLogTicks < 120_000)
                return;

            lastSkipLogTicks = nowTicks;
            SwaetLog.Log($"[整理] 跳过：{why}");
        }

        /// <summary>从插件单例拼一份判断上下文（测试不走这条）。</summary>
        public static ReflectContext BuildContext(SwaetPlugin? plugin, SwaetConfig? config) => new()
        {
            NowMs = NowMs(),
            InBackground = SwaetPresence.InBackground,
            InGameplay = plugin?.Watcher?.InGameplay == true,
            InEditor = plugin?.InEditor == true,
            BrainBusy = plugin?.Brain?.Busy == true,
            HasApiKey = !string.IsNullOrWhiteSpace(config?.ApiKey),
            LastChatAtMs = SwaetMind.State.LastChatAtMs,
            Favor = config?.Favor ?? 0,
        };

        /// <summary>
        /// **要不要现在想**（纯函数：喂状态 + 配置 + 上下文，不联网、不读插件）。
        ///
        /// 顺序：先过全部「跳过条件」，再看五条触发里的任意一条。
        /// 会顺手把「今天几次」按本地日期翻页（跨日清零）。
        /// </summary>
        public static bool ShouldRun(ReflectState? s, SwaetConfig? cfg, ReflectContext? ctx, out string why)
        {
            why = "";

            if (s == null)
            {
                why = "状态是空的";
                return false;
            }

            if (!Ready)
            {
                why = "还没初始化（reflect.json 没就绪）";
                return false;
            }

            if (cfg == null)
            {
                why = "还没有配置";
                return false;
            }

            if (!cfg.ReflectEnabled)
            {
                why = "设置里关掉了定期思考";
                return false;
            }

            if (!cfg.Enabled)
            {
                why = "桌宠总开关关着";
                return false;
            }

            ctx ??= new ReflectContext();

            if (!ctx.HasApiKey)
            {
                why = "没有 API Key";
                return false;
            }

            if (ctx.InEditor)
            {
                why = "他在编辑器里";
                return false;
            }

            if (ctx.InGameplay)
            {
                why = "他正在打图，别分神";
                return false;
            }

            if (ctx.BrainBusy)
            {
                why = "她正在说话 / 回话";
                return false;
            }

            long now = ctx.NowMs > 0 ? ctx.NowMs : NowMs();

            long sinceChat = ctx.LastChatAtMs > 0 ? now - ctx.LastChatAtMs : long.MaxValue;

            if (sinceChat < chat_quiet_ms)
            {
                why = $"刚聊完 {sinceChat / 1000.0:F0} 秒（不到 {chat_quiet_ms / 1000} 秒）";
                return false;
            }

            lock (gate)
            {
                EnsureDay(s, now);
            }

            long minGap = Math.Max(30, cfg.ReflectMinGapSeconds) * 1000L;
            long sinceReflect = s.LastReflectAtMs > 0 ? now - s.LastReflectAtMs : long.MaxValue;

            if (sinceReflect < minGap)
            {
                why = $"距上次整理 {sinceReflect / 1000.0:F0} 秒（最小间隔 {minGap / 1000} 秒）";
                return false;
            }

            // 上一次没想成：也歇一个最小间隔，别一失败就每 5 秒重打一次接口（那是白烧 token）
            if (s.LastFailAtMs > 0 && now - s.LastFailAtMs < minGap)
            {
                why = $"上次没想成（累计失败 {s.Failures} 次），先歇 {minGap / 1000} 秒";
                return false;
            }

            // ---- 每日上限：后台是用户点名的硬上限（每个自然日最多 2 次）----
            int bgCap = Math.Max(1, cfg.ReflectBackgroundDailyCap);
            int fgCap = Math.Max(1, cfg.ReflectForegroundDailyCap);

            if (ctx.InBackground)
            {
                if (s.BgCount >= bgCap)
                {
                    why = $"后台今天已经整理 {s.BgCount} 次（上限 {bgCap}）";
                    return false;
                }
            }
            else if (s.FgCount >= fgCap)
            {
                why = $"前台今天已经整理 {s.FgCount} 次（上限 {fgCap}）";
                return false;
            }

            // ---- 触发条件 ----
            int finishEvery = Math.Max(1, cfg.ReflectFinishEvery);
            int chatEvery = Math.Max(1, cfg.ReflectChatEvery);

            if (s.FinishSince >= finishEvery)
            {
                why = $"上次整理后打了 {s.FinishSince} 局（≥{finishEvery} 局）";
                return true;
            }

            if (s.ChatSince >= chatEvery)
            {
                why = $"上次整理后聊了 {s.ChatSince} 句（≥{chatEvery} 句）";
                return true;
            }

            bool hasMaterial = MaterialCount(s) > 0;

            // ⑤ 启动后很久没想了（≥3 小时）：先判它，日志里更好认
            if (sinceReflect >= startup_stale_ms && hasMaterial)
            {
                why = $"距上次整理已经 {(sinceReflect == long.MaxValue ? "很久" : (sinceReflect / 60000.0).ToString("F0") + " 分钟")}（≥3 小时），有材料";
                return true;
            }

            // ④ 12 分钟没想了，这期间有材料
            long staleMs = Math.Max(1, cfg.ReflectStaleMinutes) * 60_000L;

            if (sinceReflect >= staleMs && hasMaterial)
            {
                why = $"距上次整理 {(sinceReflect / 60000.0):F0} 分钟（≥{staleMs / 60000} 分钟），这期间有材料";
                return true;
            }

            // ③ 安静 3 分钟 + 这期间至少有一件打图 / 聊天 / 抚摸的事 + 距上次整理 ≥5 分钟
            long quietGapMs = Math.Max(30, cfg.ReflectQuietGapSeconds) * 1000L;
            long quietMs = s.LastMaterialAtMs > 0 ? now - s.LastMaterialAtMs : long.MaxValue;

            if (quietMs >= quietGapMs && hasMaterial && sinceReflect >= quiet_min_since_reflect_ms)
            {
                why = $"安静了 {quietMs / 60000.0:F1} 分钟（≥{quietGapMs / 1000} 秒），这期间有材料";
                return true;
            }

            why = $"没什么可想的（上次整理后：打完 {s.FinishSince} 局 / 聊了 {s.ChatSince} 句 / 被摸 {s.PetSince} 次 / 键型 {s.PatternSince} 段；"
                  + $"安静 {(quietMs == long.MaxValue ? "很久" : (quietMs / 60000.0).ToString("F1") + " 分钟")}）";
            return false;
        }

        /// <summary>「上次整理之后」攒了多少件材料（打图 / 聊天 / 抚摸 / 键型段）。</summary>
        public static int MaterialCount(ReflectState? s)
        {
            if (s == null)
                return 0;

            return s.FinishSince + s.ChatSince + s.PetSince + s.PatternSince;
        }

        /// <summary>前台 / 后台的次数按本地自然日翻页。</summary>
        private static void EnsureDay(ReflectState s, long nowMs)
        {
            int day = DayOf(nowMs);

            if (s.FgDay != day)
            {
                s.FgDay = day;
                s.FgCount = 0;
            }

            if (s.BgDay != day)
            {
                s.BgDay = day;
                s.BgCount = 0;
            }
        }

        // ==================== 收素材 ====================

        /// <summary>
        /// 从记忆里把上次扫描之后的新动静收进来：打完一局 / 他说了一句话 / 被摸 / 换键型段。
        ///
        /// 为什么不直接在各个调用点埋钩子：记忆（<see cref="SwaetMemory.History"/>）已经是
        /// 所有路径的汇聚点（聊天、打图评论、抚摸都会走 <c>AddScene</c>），
        /// 在这一个地方扫一遍就够，也不用改打图 / 抚摸那边的代码。
        /// </summary>
        private static void Harvest(SwaetMemory? memory)
        {
            if (memory == null)
                return;

            long now = NowMs();

            lock (gate)
            {
                if (state.ScanUntilMs <= 0)
                {
                    // 第一次跑：只从现在开始收，免得把一年的旧记忆当成「这次的材料」
                    state.ScanUntilMs = now;
                    return;
                }

                long cursor = state.ScanUntilMs;
                long maxSeen = cursor;

                foreach (var m in memory.History)
                {
                    if (m == null || m.AtMs <= cursor || string.IsNullOrWhiteSpace(m.Content))
                        continue;

                    if (m.AtMs > maxSeen)
                        maxSeen = m.AtMs;

                    string text = m.Content.Trim();

                    if (!m.IsScene)
                    {
                        // 只有**他说的话**算真聊天；她自己的回答不算（不然她自己跟自己聊就触发了）
                        if (m.IsUser)
                            NoteEventLocked("chat", text, m.AtMs);

                        continue;
                    }

                    if (text.StartsWith("[打完]", StringComparison.Ordinal))
                        NoteEventLocked("finish", text, m.AtMs);
                    else if (text.StartsWith("[被摸", StringComparison.Ordinal))
                        NoteEventLocked("pet", text, m.AtMs);
                    else if (text.StartsWith("[换了个键型段]", StringComparison.Ordinal))
                        NoteEventLocked("pattern", text, m.AtMs);
                    else if (text.StartsWith("[miss", StringComparison.Ordinal)
                             || text.StartsWith("[断连", StringComparison.Ordinal)
                             || text.StartsWith("[残血", StringComparison.Ordinal))
                        NoteEventLocked("miss", text, m.AtMs);
                }

                if (maxSeen > cursor)
                {
                    state.ScanUntilMs = maxSeen;
                    dirty = true;
                }
            }
        }

        /// <summary>
        /// 记一件事（打图 / 聊天 / 抚摸…）。正常运行由 <see cref="Harvest"/> 从记忆里抽，
        /// 测试可以直接喂。
        /// </summary>
        public static void NoteEvent(string kind, string? detail, long atMs = 0)
        {
            lock (gate)
                NoteEventLocked(kind, detail, atMs > 0 ? atMs : NowMs());
        }

        private static void NoteEventLocked(string? kind, string? detail, long atMs)
        {
            string k = (kind ?? "").Trim().ToLowerInvariant();

            switch (k)
            {
                case "finish":
                    state.FinishSince++;
                    break;

                case "chat":
                    state.ChatSince++;
                    break;

                case "pet":
                case "headpat":
                    state.PetSince++;
                    k = "pet";
                    break;

                case "pattern":
                    state.PatternSince++;
                    break;

                case "miss":
                    // miss 只进「最近发生的事」，不算触发的计数（一局里 miss 会连着来，计数没意义）
                    break;

                default:
                    return;
            }

            state.LastMaterialAtMs = atMs;

            state.Events.Add(new ReflectEvent { Kind = k, Detail = Clip(detail, 40), AtMs = atMs });

            while (state.Events.Count > MaxEvents)
                state.Events.RemoveAt(0);

            dirty = true;
        }

        // ==================== 想一次 ====================

        private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(60) };

        /// <summary>
        /// 现在整理一次（<paramref name="force"/> = 设置按钮 / 测试直接跑，不看触发条件）。
        ///
        /// 只发**一次**请求：失败或被闸门挡下就结束本次，**不重试**（省 token）。
        /// 成功才更新 <see cref="ReflectState.LastReflectAtMs"/> 并清零计数；
        /// 失败只记次数和时间（不动「上次整理」，避免卡住）。
        /// </summary>
        public static async Task<bool> ReflectNow(bool force = false)
        {
            if (running)
                return false;

            var plugin = SwaetPlugin.Instance;
            var config = plugin?.Config;
            var memory = plugin?.Memory;

            if (config == null)
                return false;

            var ctx = BuildContext(plugin, config);

            if (!force && !ShouldRun(state, config, ctx, out string skipWhy))
            {
                SwaetLog.Log($"[整理] 这次不想：{skipWhy}");
                return false;
            }

            if (string.IsNullOrWhiteSpace(config.ApiKey))
            {
                SwaetLog.Log("[整理] 没有 API Key，想不了");
                return false;
            }

            running = true;

            // 每次请求都花钱：先把「今天第几次」记账（后台每日上限是硬上限，失败的尝试也算一次）
            lock (gate)
            {
                EnsureDay(state, ctx.NowMs);
                state.LastAttemptMs = ctx.NowMs;

                if (ctx.InBackground)
                    state.BgCount++;
                else
                    state.FgCount++;
            }

            Save();

            string view = PickView();
            string material = BuildMaterial(memory, config, ctx.NowMs);
            string system = BuildSystemPrompt(view);

            SwaetLog.Log($"[整理] 开始（第 {state.Total + 1} 次，视角「{view}」，素材 {material.Length} 字 / 提示 {system.Length} 字，"
                         + $"{(ctx.InBackground ? "后台" : "前台")}）");

            try
            {
                string? raw = await AskAsync(config, system, material).ConfigureAwait(false);

                if (string.IsNullOrWhiteSpace(raw))
                {
                    NoteFailure("接口没给结果");
                    return false;
                }

                var result = Parse(raw!);

                if (result.IsEmpty)
                {
                    NoteFailure($"结果里没有可用内容：{Shorten(raw!)}");
                    return false;
                }

                // 解析在**后台线程**；改她（心情 / 念头 / Memory.Notes）必须切回**更新线程** ——
                // 那几处的字典和列表都没有锁，线程池直接改会和 UI 线程读 prompt 撞上。
                SwaetLog.Log("[整理] 后台线程 → 更新线程应用（心情 / 念头 / 记忆候选）");

                bool landed = await ApplyOnUpdateThread(plugin, result, ctx.NowMs).ConfigureAwait(false);

                if (!landed)
                {
                    // 全被闸门挡了（套话 / 重复）：不算成功，不动「上次整理」，但也不重试
                    NoteFailure("这次的内容全被闸门挡了（套话 / 重复）");
                    return false;
                }

                lock (gate)
                {
                    state.LastReflectAtMs = ctx.NowMs;
                    state.Total++;
                    state.FinishSince = 0;
                    state.ChatSince = 0;
                    state.PetSince = 0;
                    state.PatternSince = 0;
                }

                SwaetLog.Log($"[整理] 想完了：{state.LastSummary}");
                Save();
                return true;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[整理] 整理失败（这次不动她的状态）");
                NoteFailure(e.GetType().Name);
                return false;
            }
            finally
            {
                running = false;
            }
        }

        /// <summary>
        /// 把解析结果切回**游戏更新线程**再落地。
        ///
        /// 为什么必须切：HTTP 在 <c>RunAsync</c> 里已经跑到线程池了，而
        /// <see cref="SwaetMood"/> / <see cref="SwaetMind"/> / <see cref="SwaetMemory.Notes"/>
        /// 都是**没有锁**的静态字典 / 列表，UI 线程正在读它们拼 prompt —— 线程池直接改会撞。
        /// <see cref="SwaetPlugin.Post"/> 在没有 Watcher / 立绘时是**内联执行**的，
        /// 所以测试 / 无游戏环境照样能跑（纯逻辑入口 <see cref="Apply"/> 仍然同步可调）。
        /// </summary>
        private static async Task<bool> ApplyOnUpdateThread(SwaetPlugin? plugin, ReflectResult result, long nowMs)
        {
            if (plugin == null)
                return Apply(result, nowMs);

            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            void run()
            {
                try
                {
                    done.TrySetResult(Apply(result, nowMs));
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, "[整理] 应用结果失败（这次的东西丢掉）");
                    done.TrySetResult(false);
                }
            }

            try
            {
                plugin.Post(run);
            }
            catch (Exception e)
            {
                // 调度器没挂上（极端情况）：直接应用，总比整次整理作废好
                SwaetLog.Warn(e, "[整理] 切更新线程失败，直接应用");
                run();
                return done.Task.IsCompleted && done.Task.Result;
            }

            // 更新线程要是长时间不跑（游戏停住 / 挂后台），别让 running 卡死在这里
            var finished = await Task.WhenAny(done.Task, Task.Delay(8_000)).ConfigureAwait(false);

            if (finished != done.Task)
            {
                SwaetLog.Warn("[整理] 更新线程 8 秒没接上，这次的结果丢掉（不算成功）");
                return false;
            }

            return done.Task.Result;
        }

        private static void NoteFailure(string reason)
        {
            lock (gate)
            {
                state.Failures++;
                state.LastFailAtMs = NowMs();
            }

            SwaetLog.Log($"[整理] 这次没成：{reason}（累计失败 {state.Failures} 次；不重试，下次触发再说）");
            Save();
        }

        /// <summary>直接发一次整理请求（整理不是聊天：关思维链，只给 320 token）。</summary>
        public static async Task<string?> AskAsync(SwaetConfig config, string system, string material, CancellationToken token = default)
        {
            try
            {
                var messages = new object[]
                {
                    new Dictionary<string, object?> { ["role"] = "system", ["content"] = system },
                    new Dictionary<string, object?> { ["role"] = "user", ["content"] = material },
                };

                var payload = new Dictionary<string, object?>
                {
                    ["model"] = config.EffectiveModel,
                    ["messages"] = messages,
                    ["temperature"] = 0.75,
                    ["max_tokens"] = MaxOutputTokens,
                    ["stream"] = false,
                };

                // 整理不是聊天：思维链会把额度吃光（正文直接被截断），一律关掉
                if (config.ThinkingSupported)
                    payload["thinking"] = new Dictionary<string, string> { ["type"] = "disabled" };

                using var request = new HttpRequestMessage(HttpMethod.Post, config.ApiBaseUrl);
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + (config.ApiKey ?? "").Trim());
                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

                using var response = await http.SendAsync(request, token).ConfigureAwait(false);
                string body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    SwaetLog.Warn($"[整理] 接口返回 {(int)response.StatusCode}：{Clip(body, 200)}");
                    return null;
                }

                using var doc = JsonDocument.Parse(body);

                if (!doc.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
                    return null;

                var message = choices[0].GetProperty("message");

                return message.TryGetProperty("content", out var content) ? content.GetString() : null;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[整理] 接口调用失败");
                return null;
            }
        }

        // ==================== 素材 / 提示词 ====================

        /// <summary>
        /// 整理用的素材（**小**：目标 <1500 字）。
        ///
        /// 成长那边会把几千字的全量上下文塞进去（每几天一次，划算）；
        /// 这里一两分钟就可能跑一次，只能给最近的一小撮：6 句对话 + 10 条事件 + 心情 + 关系 + 念头。
        /// </summary>
        public static string BuildMaterial(SwaetMemory? memory, SwaetConfig? config, long nowMs)
        {
            var sb = new StringBuilder();
            sb.AppendLine("【她是谁】swaet，住在 osu!lazer 里，平时就陪着他打图。");

            IEnumerable<ChatMessage> history = memory?.History ?? Enumerable.Empty<ChatMessage>();

            var chats = history
                        .Where(m => m != null && !m.IsScene && !string.IsNullOrWhiteSpace(m.Content))
                        .TakeLast(6)
                        .ToList();

            if (chats.Count > 0)
            {
                sb.AppendLine("【最近几句对话】（旧 → 新）");

                foreach (var m in chats)
                    sb.AppendLine($"{(m.IsUser ? "他" : "你")}：{Clip(m.Content, 60)}");

                sb.AppendLine();
            }

            List<ReflectEvent> events;

            lock (gate)
                events = state.Events.Skip(Math.Max(0, state.Events.Count - 10)).ToList();

            if (events.Count > 0)
            {
                sb.AppendLine("【最近发生的事】（旧 → 新）");

                foreach (var e in events)
                    sb.AppendLine($"- {EventWord(e.Kind)}：{Clip(e.Detail, 40)}");

                sb.AppendLine();
            }

            sb.AppendLine($"【她此刻的心情】{MoodText()}");

            int favor = config?.Favor ?? SwaetMind.State.Favor;
            DateTime local = DateTimeOffset.FromUnixTimeMilliseconds(nowMs > 0 ? nowMs : NowMs()).LocalDateTime;

            sb.AppendLine($"【关系】好感 {favor}/1000（{Persona.TierName(favor)}）；现在 {local:yyyy-MM-dd HH:mm}。");

            var thoughts = SwaetMind.State.Thoughts
                                  .Where(t => !string.IsNullOrWhiteSpace(t))
                                  .TakeLast(3)
                                  .ToList();

            if (thoughts.Count > 0)
                sb.AppendLine("【脑子里刚闪过的】" + string.Join("；", thoughts.Select(t => Clip(t, 24))));

            string last;

            lock (gate)
                last = state.LastThought ?? "";

            if (last.Length > 0)
                sb.AppendLine("【上次整理想出来的】" + Clip(last, 40));

            string text = sb.ToString();

            // 兜底刹车：真出现异常长的材料就砍掉，别把全量上下文塞进接口
            return text.Length <= MaxMaterialChars ? text : text[..MaxMaterialChars];
        }

        /// <summary>
        /// 整理的 system 提示。
        ///
        /// 防模板化的三道都在这 / 在解析里：
        ///   ① 每轮只给**一个视角**（8 个轮换），并要求别重复上次的句式和意象；
        ///   ② 把最近 3 条念头列进去，明说「不要重复、换说法也不行」；
        ///   ③ 解析后还有长度 / 套话 / 相似度三道闸门（见 <see cref="AcceptThought"/>）。
        /// </summary>
        public static string BuildSystemPrompt(string? view = null)
        {
            string v = string.IsNullOrWhiteSpace(view) ? CurrentView() : view!;
            var recent = RecentThoughts(3);

            var sb = new StringBuilder();
            sb.AppendLine("你在帮 swaet 一个人发呆时想点事 —— **不是跟她说话，也不是替她回话**，更不是写总结报告。");
            sb.AppendLine("看完材料，用她自己的口吻写，就像她盯着屏幕走神时脑子里冒出来的东西。");
            sb.AppendLine();
            sb.AppendLine($"**这次只看一个角度：{v}。** 别写别的角度，也不要重复上次的句式和意象。");
            sb.AppendLine();
            sb.AppendLine("只输出下面三行（能写几行写几行，没有就整行不写；不要解释、不要复述材料、不要加标题）：");
            sb.AppendLine("[mood] 心情英文名 +0.12 | 为什么（一行，≤30 字，必须具体到刚才发生的某件事）");
            sb.AppendLine("[think] 一个念头（≤40 字，具体，不要套话）");
            sb.AppendLine("[memory] 一件值得记住的具体事（≤30 字；没有就写 无）");
            sb.AppendLine();
            sb.AppendLine("规则：");
            sb.AppendLine("- 心情名只能用这几个：" + string.Join(" / ", SwaetMood.Kinds) + "；");
            sb.AppendLine("- 变化量在 -0.2 ~ +0.2 之间；**说不出具体原因就整行不写 [mood]**；");
            sb.AppendLine("- 念头要像人自己嘀咕的一句，不要金句、不要总结；「他很重要」「今天也很开心」这种正确的废话不算；");

            if (recent.Count > 0)
            {
                sb.AppendLine("- **不要和下面这几条以前想过的重复（换个说法也不行）**：");

                foreach (string t in recent)
                    sb.AppendLine("  · " + Clip(t, 40));
            }

            sb.AppendLine("- [memory] 只写**具体发生过的事**（谁做了什么、哪张图、哪句话），别写感受和道理；");
            sb.AppendLine("- 不许编没发生的事；不许提「AI」「模型」「设定」；不许报数字（好感、心情分都别提）。");
            return sb.ToString();
        }

        /// <summary>当前这一轮的视角（不推进游标）。</summary>
        public static string CurrentView()
        {
            lock (gate)
                return Views[Math.Abs(state.ViewIndex) % Views.Length];
        }

        /// <summary>取这一轮的视角并推进游标（8 个轮着来）。</summary>
        public static string PickView()
        {
            lock (gate)
            {
                int i = Math.Abs(state.ViewIndex) % Views.Length;
                state.ViewIndex = (i + 1) % Views.Length;
                return Views[i];
            }
        }

        /// <summary>最近 <paramref name="count"/> 条自己琢磨出来的念头（旧的 → 新的）。</summary>
        public static List<string> RecentThoughts(int count)
        {
            lock (gate)
            {
                if (count <= 0)
                    return new List<string>();

                return state.RecentThoughts.Skip(Math.Max(0, state.RecentThoughts.Count - count)).ToList();
            }
        }

        private static string EventWord(string kind) => kind switch
        {
            "finish" => "打完一局",
            "miss" => "打图时出了状况",
            "pattern" => "换了个键型段",
            "pet" => "被他碰了一下",
            "chat" => "他说了句话",
            _ => "发生了点事",
        };

        /// <summary>
        /// 她**自己琢磨出来**的东西 → system 里的一段（2~4 行）。
        ///
        /// 由 <see cref="SwaetMind.BuildWakeBlock"/> 追加在「脑子里刚闪过」后面：
        /// 念头是刚才闪过的，这里是**攒下来的**，两样不一样。
        /// </summary>
        public static string BuildPromptBlock()
        {
            lock (gate)
            {
                if (!Ready)
                    return "";

                var lines = new List<string>();

                if (!string.IsNullOrWhiteSpace(state.LastThought))
                    lines.Add("- 你自己琢磨的：" + Clip(state.LastThought, 40));

                var candidates = state.Candidates
                                      .Where(c => c != null && !c.Promoted && !string.IsNullOrWhiteSpace(c.Text))
                                      .TakeLast(3)
                                      .ToList();

                foreach (var c in candidates)
                {
                    if (lines.Count >= 3)
                        break;

                    lines.Add("- 你记着的：" + Clip(c.Text, 30));
                }

                if (lines.Count == 0)
                    return "";

                // 表头 + 最多 3 行 = 最多 4 行（别把她自己的想法也堆成一大段）
                var sb = new StringBuilder();
                sb.AppendLine("【你最近自己琢磨出来的（不一定对）】");

                foreach (string line in lines)
                    sb.AppendLine(line);

                return sb.ToString();
            }
        }

        // ==================== 解析 ====================

        /// <summary>
        /// 解析接口回复里的三行（允许缺行）：
        /// <code>
        /// [mood] happy +0.12 | 他把三星图当四星打
        /// [think] 他刚才那句「别再提醒我」是在跟自己较劲
        /// [memory] 他连打三张五星图，第三张才收
        /// </code>
        /// </summary>
        public static ReflectResult Parse(string? text)
        {
            var result = new ReflectResult();

            if (string.IsNullOrWhiteSpace(text))
                return result;

            foreach (Match m in Regex.Matches(text!, @"[\[【]\s*(mood|think|memory)\s*[\]】]\s*([^\r\n]*)", RegexOptions.IgnoreCase))
            {
                string kind = m.Groups[1].Value.ToLowerInvariant();
                string value = m.Groups[2].Value.Trim();

                if (value.Length == 0)
                    continue;

                switch (kind)
                {
                    case "mood":
                        ParseMood(value, result);
                        break;

                    case "think":
                        if (result.Thought.Length == 0 && !IsNone(value))
                            result.Thought = Clean(value);
                        break;

                    case "memory":
                        if (result.Memory.Length == 0 && !IsNone(value))
                            result.Memory = Clean(value);
                        break;
                }
            }

            return result;
        }

        /// <summary>「心情英文名 +0.12 | 为什么」（也认中文名；没有具体原因就不算数）。</summary>
        private static void ParseMood(string value, ReflectResult result)
        {
            string head = value;
            string reason = "";

            int bar = value.IndexOf('|', StringComparison.Ordinal);

            if (bar < 0)
                bar = value.IndexOf('｜', StringComparison.Ordinal);   // 全角竖线也算

            if (bar >= 0)
            {
                head = value[..bar].Trim();
                reason = Clean(value[(bar + 1)..]);
            }

            var m = Regex.Match(head, @"([-+]?\d+(?:\.\d+)?)");

            if (!m.Success || !double.TryParse(m.Groups[1].Value, out double delta))
                return;

            string name = head.Remove(m.Index, m.Length).Trim().Trim('：', ':', '，', ',', ' ');

            if (!TryMoodKind(name, out string kind))
                return;

            if (reason.Length == 0)
                return;

            result.MoodKind = kind;
            result.MoodDelta = Math.Clamp(delta, -MoodDeltaMax, MoodDeltaMax);
            result.MoodReason = Clip(reason, 30);
        }

        /// <summary>心情名 → <see cref="SwaetMood.Kinds"/> 里的英文名（也认中文两字名）。</summary>
        public static bool TryMoodKind(string? name, out string kind)
        {
            kind = "";
            string n = (name ?? "").Trim().Trim('。', '，', ' ', '"', '“', '”', '「', '」');

            n = n.Replace("，", "").Replace(" ", "");

            if (n.Length == 0)
                return false;

            foreach (string k in SwaetMood.Kinds)
            {
                if (string.Equals(k, n, StringComparison.OrdinalIgnoreCase))
                {
                    kind = k;
                    return true;
                }
            }

            // 中文名（开心 / 不悦 / 讨好…）：用 NameOf 反查 —— 只认 Kinds 里的那 8 种
            foreach (string k in SwaetMood.Kinds)
            {
                for (int i = 0; i < 3; i++)
                {
                    // 三个程度档（浅 / 中 / 深）各取一次，凑齐这个名字的所有写法
                    double probe = i switch { 0 => 0.10, 1 => 0.55, _ => 0.95 };

                    if (string.Equals(SwaetMood.NameOf(k, probe), n, StringComparison.Ordinal))
                    {
                        kind = k;
                        return true;
                    }
                }
            }

            return false;
        }

        // ==================== 闸门 / 落地 ====================

        /// <summary>
        /// 念头能不能留下：长度 8~48 字、不是套话、跟最近 10 条不够像（二元组 Jaccard ≥0.70 丢弃）。
        ///
        /// <paramref name="why"/> 会写进日志，方便真机上看着调。
        /// </summary>
        public static bool AcceptThought(string? raw, out string why)
        {
            why = "";
            string t = Clean(raw);

            if (t.Length == 0)
            {
                why = "空的";
                return false;
            }

            if (t.Length < ThoughtMin)
            {
                why = $"太短（{t.Length} 字，要 {ThoughtMin}~{ThoughtMax} 字）";
                return false;
            }

            if (t.Length > ThoughtMax)
            {
                why = $"太长（{t.Length} 字，要 {ThoughtMin}~{ThoughtMax} 字）";
                return false;
            }

            if (IsBland(t))
            {
                why = "套话（正确的废话）";
                return false;
            }

            lock (gate)
            {
                foreach (string old in state.RecentThoughts)
                {
                    if (string.IsNullOrWhiteSpace(old))
                        continue;

                    double sim = Similarity(old, t);

                    if (sim >= ThoughtDupThreshold)
                    {
                        why = $"跟以前想过的「{Clip(old, 20)}」太像（{sim:F2} ≥ {ThoughtDupThreshold:F2}）";
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>[memory] 能不能进候选：不是「无」、不是套话、长度别太离谱。</summary>
        public static bool AcceptMemory(string? raw, out string why)
        {
            why = "";
            string t = Clean(raw);

            if (t.Length == 0 || IsNone(t))
            {
                why = "空 / 无";
                return false;
            }

            if (t.Length < 6)
            {
                why = $"太短（{t.Length} 字），不像一件具体的事";
                return false;
            }

            if (IsBland(t))
            {
                why = "套话（正确的废话）";
                return false;
            }

            lock (gate)
            {
                // 已经提升过的同一条不再重复收
                foreach (var c in state.Candidates)
                {
                    if (!c.Promoted || string.IsNullOrWhiteSpace(c.Text))
                        continue;

                    if (Similarity(c.Text, t) >= CandidateDupThreshold)
                    {
                        why = "已经记进长期记忆了";
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// 把一条 [memory] 收进候选区：跟已有候选相似（≥0.65）就 <c>Seen++</c>，
        /// **第 2 次**出现才提升进 <see cref="SwaetMemory.Notes"/>（每天最多 2 条）。
        /// </summary>
        public static ReflectCandidate? AdoptCandidate(string? raw, long nowMs)
        {
            string t = Clean(raw);

            // 状态机自己再挡一次「无 / 套话」：就算以后有别的调用点绕过 Apply，候选区也不会攒垃圾
            if (t.Length == 0 || IsNone(t) || IsBland(t))
                return null;

            lock (gate)
            {
                var existing = state.Candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.Text)
                                                                   && Similarity(c.Text, t) >= CandidateDupThreshold);

                if (existing != null)
                {
                    existing.Seen++;
                    existing.LastAtMs = nowMs;

                    if (!existing.Promoted && existing.Seen >= 2)
                        existing.Promoted = TryPromote(existing.Text, nowMs);

                    dirty = true;
                    return existing;
                }

                var candidate = new ReflectCandidate { Text = t, Seen = 1, FirstAtMs = nowMs, LastAtMs = nowMs };
                state.Candidates.Add(candidate);

                while (state.Candidates.Count > MaxCandidates)
                {
                    // 先丢已经提升过的、最旧的（它们已经进长期记忆了，候选留着只是方便回想）
                    var drop = state.Candidates.FirstOrDefault(c => c.Promoted) ?? state.Candidates[0];
                    state.Candidates.Remove(drop);
                }

                dirty = true;
                return candidate;
            }
        }

        /// <summary>候选 → 长期记忆（每天最多 <see cref="MaxPromotePerDay"/> 条）。</summary>
        public static bool TryPromote(string? text, long nowMs)
        {
            string t = Clean(text);

            if (t.Length == 0)
                return false;

            lock (gate)
            {
                int day = DayOf(nowMs > 0 ? nowMs : NowMs());

                if (state.PromotedDay != day)
                {
                    state.PromotedDay = day;
                    state.PromotedCount = 0;
                }

                if (state.PromotedCount >= MaxPromotePerDay)
                {
                    SwaetLog.Log($"[整理] 「{Clip(t, 20)}」今天已经记满 {MaxPromotePerDay} 条，先留在候选区");
                    return false;
                }

                bool ok = false;

                try
                {
                    if (Promoter != null)
                    {
                        Promoter(t);
                        ok = true;
                    }
                    else
                    {
                        var notes = SwaetPlugin.Instance?.Memory?.Notes;

                        if (notes != null)
                        {
                            if (!notes.Contains(t))
                                notes.Add(t);

                            while (notes.Count > MaxNotes)
                                notes.RemoveAt(0);

                            SwaetPlugin.Instance?.Memory?.Save();
                            ok = true;
                        }
                    }
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, "[整理] 提升候选记忆失败（已忽略）");
                }

                if (!ok)
                    return false;

                state.PromotedCount++;
                dirty = true;

                SwaetLog.Log($"[整理] 「{Clip(t, 30)}」在两次整理里都想到了 → 记进长期记忆（今天第 {state.PromotedCount} 条）");
                return true;
            }
        }

        /// <summary>把一次解析结果落到她身上（心情 / 念头 / 候选）。返回有没有东西真的落地。</summary>
        public static bool Apply(ReflectResult? result, long nowMs)
        {
            if (result == null)
                return false;

            var bits = new List<string>();
            bool landed = false;

            if (result.HasMood)
            {
                double delta = Math.Clamp(result.MoodDelta, -MoodDeltaMax, MoodDeltaMax);
                BumpMood(result.MoodKind, delta, "你自己想明白的：" + Clip(result.MoodReason, 30));

                bits.Add($"心情 {result.MoodKind} {delta:+0.00;-0.00}");
                landed = true;
            }

            string thought = Clean(result.Thought);

            if (AcceptThought(thought, out string thinkWhy))
            {
                SwaetMind.AddThought(thought);

                lock (gate)
                {
                    state.RecentThoughts.Add(thought);

                    while (state.RecentThoughts.Count > MaxRecentThoughts)
                        state.RecentThoughts.RemoveAt(0);

                    state.LastThought = thought;
                    dirty = true;
                }

                bits.Add("一个念头");
                landed = true;
                SwaetLog.Log($"[整理] 念头：{thought}");
            }
            else if (thought.Length > 0)
            {
                SwaetLog.Log($"[整理] 念头丢掉（{thinkWhy}）：{Shorten(thought, 60)}");
            }

            string memory = Clean(result.Memory);

            if (AcceptMemory(memory, out string memWhy))
            {
                var candidate = AdoptCandidate(memory, nowMs);

                bits.Add(candidate?.Promoted == true ? "一条候选（这次提升进记忆）" : "一条候选");
                landed = true;
                SwaetLog.Log($"[整理] 记忆候选（第 {candidate?.Seen ?? 1} 次）：{Clip(memory, 30)}");
            }
            else if (memory.Length > 0)
            {
                SwaetLog.Log($"[整理] 记忆候选丢掉（{memWhy}）：{Shorten(memory, 60)}");
            }

            lock (gate)
                state.LastSummary = bits.Count == 0 ? "这次没什么" : string.Join(" · ", bits);

            return landed;
        }

        // ==================== 心情的运行时兼容 ====================

        /// <summary>
        /// 给**整理材料**用的一句「现在什么心情、因为什么」。
        ///
        /// ⚠️ 不要用 <see cref="SwaetMood.LogLine"/>：那是日志格式，带 `happy=0.80` 这种数字。
        /// 数字进了材料，模型很可能在 [think] / [memory] 里照抄一句「开心值 0.8」，
        /// 这条又会被存进候选区，之后还得想办法洗掉。这里只给两字名 + 原因。
        /// </summary>
        private static string MoodText()
        {
            var ranked = new List<(string Name, string? Why, double Score, bool Calm)>();

            foreach (string kind in SwaetMood.Kinds)
            {
                double v = SwaetMood.ScoreOf(kind);

                if (v < SwaetMood.SpeakThreshold)
                    continue;

                ranked.Add((SwaetMood.NameOf(kind, v), SwaetMood.ReasonOf(kind), v, kind == "calm"));
            }

            if (ranked.Count == 0)
                return "平静";

            // 平静只是底噪：有别的情绪时别把它也写进去，不然材料里会变成「平静 + 害羞」。
            if (ranked.Exists(x => !x.Calm))
                ranked.RemoveAll(x => x.Calm);

            ranked.Sort((a, b) => b.Score.CompareTo(a.Score));

            // 最多四样；再长就只是把同一件事换几个词说。
            return string.Join("；", ranked.Take(4).Select(x =>
                x.Why == null ? x.Name : x.Name + "（" + Clip(x.Why, 26) + "）"));
        }

        private static MethodInfo? moodWhyMethod;
        private static bool moodWhyChecked;

        private static MethodInfo? moodCauseMethod;
        private static bool moodCauseChecked;

        /// <summary>
        /// 「为什么是这个心情」——心情那边可能已经有 <c>Explain()</c> 或 <c>DominantReason()</c>
        /// （另一路正在加），也可能都还没有。用反射做**运行时兼容**：能调就调，不能就只用 LogLine()。
        /// </summary>
        private static string MoodWhy()
        {
            try
            {
                if (!moodWhyChecked)
                {
                    moodWhyChecked = true;

                    var t = typeof(SwaetMood);
                    moodWhyMethod = t.GetMethod("Explain", Type.EmptyTypes)
                                    ?? t.GetMethod("DominantReason", Type.EmptyTypes);
                }

                if (moodWhyMethod != null && moodWhyMethod.Invoke(null, null) is string s && s.Trim().Length > 0)
                    return s.Trim();
            }
            catch
            {
                // 心情那边签名对不上 / 自己抛了：当作没有，不影响整理本身
            }

            return "";
        }

        /// <summary>
        /// 改心情。心情那边要是已经有「带原因」的重载（<c>Bump(kind, delta, cause)</c>）就带上原因；
        /// 没有就用现有的两参数版本 —— 不为了这个去改 <see cref="SwaetMood"/>。
        /// </summary>
        private static void BumpMood(string kind, double delta, string cause)
        {
            try
            {
                if (!moodCauseChecked)
                {
                    moodCauseChecked = true;
                    moodCauseMethod = typeof(SwaetMood).GetMethod("Bump", new[] { typeof(string), typeof(double), typeof(string) });
                }

                if (moodCauseMethod != null)
                {
                    moodCauseMethod.Invoke(null, new object?[] { kind, delta, cause });
                    return;
                }
            }
            catch (Exception e)
            {
                moodCauseMethod = null;
                SwaetLog.Warn(e, "[整理] 带原因的心情调用失败（退回两参数）");
            }

            SwaetMood.Bump(kind, delta);
        }

        // ==================== 小工具 ====================

        /// <summary>
        /// 两个字符串的**字符二元组 Jaccard 相似度**（0~1）。
        ///
        /// 为什么用这个而不是编辑距离：两句话差几个语气词（「他」「刚才」）编辑距离就很大，
        /// 但二元组看的是「有没有一样的搭配」，对「换个说法重复同一件事」更灵敏。
        /// </summary>
        public static double Similarity(string? a, string? b)
        {
            var sa = Bigrams(a);
            var sb = Bigrams(b);

            if (sa.Count == 0 || sb.Count == 0)
                return 0;

            int inter = 0;

            foreach (string x in sa)
            {
                if (sb.Contains(x))
                    inter++;
            }

            int union = sa.Count + sb.Count - inter;
            return union <= 0 ? 0 : (double)inter / union;
        }

        private static HashSet<string> Bigrams(string? text)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);

            if (string.IsNullOrWhiteSpace(text))
                return set;

            string t = Regex.Replace(text!, @"\s+", "");

            if (t.Length == 0)
                return set;

            if (t.Length == 1)
            {
                set.Add(t);
                return set;
            }

            for (int i = 0; i + 1 < t.Length; i++)
                set.Add(t.Substring(i, 2));

            return set;
        }

        /// <summary>套话判定（「他很重要」这类正确的废话）。</summary>
        public static bool IsBland(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return true;

            string t = Regex.Replace(text!, @"[\s，。、！？,.!?…~～""'「」『』（）()]", "");

            foreach (string w in bland_words)
            {
                if (t.Contains(w, StringComparison.Ordinal))
                    return true;
            }

            // 短句里只有「很重要 / 最喜欢 / 开心就好」这种，也算套话
            return t.Length <= 12 && (t.Contains("很重要", StringComparison.Ordinal)
                                      || t.Contains("最喜欢", StringComparison.Ordinal)
                                      || t.Contains("开心就好", StringComparison.Ordinal));
        }

        private static bool IsNone(string value)
        {
            string t = Clean(value);
            return t is "无" or "没有" or "暂无" or "没" or "无。" or "没有。" or "没有值得记的" or "无值得记的";
        }

        private static string Clean(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return "";

            string t = raw!.Trim().Trim('「', '」', '『', '』', '"', '\'', '“', '”', '《', '》', '【', '】', '[', ']', '（', '）', '(', ')', ' ', '。', '，');

            return Regex.Replace(t, @"\s+", " ");
        }

        private static string Clip(string? text, int max)
        {
            if (string.IsNullOrEmpty(text))
                return "";

            string t = text!.Replace('\n', ' ').Replace('\r', ' ').Trim();
            return t.Length <= max ? t : t[..max] + "…";
        }

        private static string Shorten(string? s, int max = 120)
        {
            if (string.IsNullOrEmpty(s))
                return "";

            string t = s!.Replace('\n', ' ').Trim();
            return t.Length <= max ? t : t[..max] + "…";
        }
    }
}
