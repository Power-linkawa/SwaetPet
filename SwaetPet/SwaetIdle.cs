using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Platform;
using osu.Game;
using osu.Game.Beatmaps;
using osu.Game.Online.API;
using osu.Game.Online.API.Requests;
using osu.Game.Online.Leaderboards;
using osu.Game.Screens.Play.Leaderboards;

namespace SwaetPet
{
    /// <summary>
    /// 「她自己开口」的那部分：她露面时主动搭话。
    ///
    /// 两类：
    ///   1. **选歌界面**：评价当前选的图 + 这张图的排行榜（其他玩家的成绩）
    ///   2. **日常闲聊**：没在打图时冒一句生活化的话（几点、在哪个界面、主人在干什么）
    ///
    /// 都只在**她确实显示着**的时候触发 —— 她不显示就没必要说话。
    /// </summary>
    public partial class SwaetIdle : Component
    {
        [Resolved]
        private OsuGame? game { get; set; }

        /// <summary>lazer 的排行榜管理器：选歌时它已经在拉当前这张图的成绩了，我们只读不拉。</summary>
        [Resolved]
        private LeaderboardManager? leaderboard { get; set; }

        /// <summary>用来单独拉**全球**榜（面板上那份可能是「本地」，只有主人自己的成绩）。</summary>
        [Resolved]
        private IAPIProvider? api { get; set; }

        /// <summary>截图用（osu.Framework 自带，全屏也能截）。</summary>
        [Resolved]
        private GameHost? host { get; set; }

        /// <summary>下一次开口的时间点（Time.Current 坐标系）。</summary>
        private double nextTalkAt;

        /// <summary>上一次开口的时间（用来压住「换图就狂说话」）。</summary>
        private double lastTalkAt = double.NegativeInfinity;
        private double lastSentinelAt = double.NegativeInfinity;

        /// <summary>这次切到后台是从什么时候开始的（前台回来后把自动开口的时间轴整体顺延）。</summary>
        private double backgroundAt = -1;

        /// <summary>换图之后至少隔这么久才允许再开口。</summary>
        private const double min_gap_after_talk = 25_000;

        /// <summary>选歌界面里，选中新图之后先等这么久（等封面/排行榜加载出来）。</summary>
        private const double after_select_delay = 5_000;

        /// <summary>
        /// 选中一张图之后，最少要**稳定停留**这么久才允许评价它。
        ///
        /// ⚠️ 用户反馈（2026-10-02）：「让在选歌界面对图的评价稍微难触发一些，停留久一些再触发，
        ///    防止大量切图导致的胡乱评价」。
        ///    根因不只是间隔太短 —— 换图那句 <c>nextTalkAt = Math.Min(nextTalkAt, candidate)</c>
        ///    在**旧的 nextTalkAt 已经过期**时会留下那个过期值，于是下一帧立刻开口：
        ///    狂切图 = 每张图都被"随口评价"一句。现在换图直接**重置**，并且加这道停留门槛。
        /// </summary>
        private const double select_dwell_ms = 6_000;

        /// <summary>当前这张图是什么时候被选中的（Time.Current 坐标系），用来算"稳定停留了多久"。</summary>
        private double selectedAt;

        /// <summary>上次记下的选中谱面，用来发现「换图了」。</summary>
        private string lastSelectionKey = "";

        /// <summary>排行榜没读到时打一次诊断，别刷屏。</summary>
        private bool leaderboardDiagLogged;

        /// <summary>下一次「读图」的时间点。</summary>
        private double nextLookAt = double.NegativeInfinity;

        /// <summary>正在截图/编码，别重叠。</summary>
        private volatile bool capturing;

        /// <summary>「读图」失败过一次就别反复试（比如模型不支持视觉）。</summary>
        private bool visionFailed;

        /// <summary>
        /// 「读图」这一次让她重点看哪一类 —— **插件轮换**，四类权重一样。
        ///
        /// ⚠️ 用户反馈（2026-10-02）：「她在选歌界面老是评价那个曲绘，让评价曲绘和其他的元素权重差不多一些」。
        ///    以前提示词只点名"曲绘里画的是什么"，而曲绘又是截图里最显眼的东西，所以几乎每次都聊曲绘 ✗。
        /// </summary>
        private static readonly string[] look_focus =
        {
            "曲绘（人物 / 颜色 / 氛围 / 一个小细节）",
            "界面本身（停在哪个界面、面板上那排键型条形、进度条、mod 图标、鼠标停在哪）",
            "图本身（歌名、难度名、4K/7K、BPM、长度 —— 用图上那行里的数字）",
            "主人此刻的状态（挑图挑了多久、刚打完还是刚进选歌、有没有在翻别的窗口）",
        };

        private int lookFocusIndex;

        private readonly Random rng = new();

        [BackgroundDependencyLoader]
        private void load()
        {
            // 刚进来别立刻说话，先安静一会儿
            nextTalkAt = Time.Current + 20_000;
        }

        protected override void Update()
        {
            base.Update();

            try
            {
                tick();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "主动搭话出错（已忽略）");
                nextTalkAt = Time.Current + 60_000;
            }
        }

        /// <summary>
        /// 一次性自检：证明「谱面 bindable 是从 game 上取到的」。
        ///
        /// 为什么要专门打这条：`Beatmap` 挂在 <c>OsuGameBase</c>（= <c>game</c>）上，
        /// 从 <c>GameHost</c>（= <c>host</c>）上取**永远是 null** ——
        /// 这里曾经写错成 host，导致选歌界面的键型/难度一次都没算出来
        /// （真机日志：`含难度数据=False` ×N），而她只能说「上面没给」。
        /// 这条日志让「到底取到没取到」一眼可见，不用进选歌界面试。
        /// </summary>
        private void checkBeatmapBindableOnce()
        {
            if (bindableChecked)
                return;

            bindableChecked = true;

            try
            {
                object? fromGame = game == null ? null : getMember(game, "Beatmap");
                object? fromHost = host == null ? null : getMember(host, "Beatmap");

                SwaetLog.Log("[自检] 谱面 bindable：" +
                             $"game({game?.GetType().Name ?? "null"}) → {(fromGame == null ? "取不到 ✗" : fromGame.GetType().Name + " ✓")}；" +
                             $"host({host?.GetType().Name ?? "null"}) → {(fromHost == null ? "取不到（本来就不该从这取）" : fromHost.GetType().Name)}");
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "自检查找谱面 bindable 失败（已忽略）");
            }
        }

        private bool bindableChecked;

        private void tick()
        {
            var plugin = SwaetPlugin.Instance;
            var config = plugin.Config;

            if (config == null || plugin.InEditor || !plugin.Mounted)
                return;

            // osu! 不在前台时，所有**自动** AI 请求都停（主动评论 / 读图 / 摘要 / 记忆压缩）。
            // 主人主动聊天不受影响；这里只决定"她自己要不要开口"。
            bool foreground = SwaetPresence.Note();

            // ★ 长期记忆压缩（用户 2026-10-03 第 5 条）：短期攒够就把权重最低的一批压进长期记忆。
            //   放在这里是为了覆盖**所有**写记忆的路径（聊天 / 打图评论 / 选歌 / 读图）；
            //   它内部只是个计数比较，没到阈值什么都不做。
            if (foreground)
            {
                SwaetPlugin.Instance.Brain?.MaybeCompressMemory();
                SwaetPlugin.Instance.Brain?.MaybeUpdateRollingSummary();
            }

            checkBeatmapBindableOnce();

            // ★ 直播弹幕 → 短期记忆（用户 2026-10-23 第 1 条）。
            //   故意放在「她可见吗」那道判断**前面**：收弹幕、写记忆属于"准备"，
            //   不是"开口"；她没露脸时主人照样可能在直播（踩坑 #100 的同一个教训）。
            try
            {
                SwaetLive.Instance.Tick(config, plugin.Memory);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[直播] 收弹幕出错（已忽略）");
            }

            // ★ 显示守护（用户 2026-10-23 第 2 条「时不时她会自动消失」）：
            //   osu.Framework 对 Alpha=0 的 drawable 不再 Update，她自己醒不过来，
            //   所以由这里（每帧都在跑）兜一次：该显示却透明了就直接补回来。
            try
            {
                SwaetPlugin.Instance.PetOverlay?.HealIfInvisible();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[显示] 自动补显示出错（已忽略）");
            }

            double now = Time.Current;

            // ★ 实时感官（用户 2026-10-24：「让她能实时获取和玩家看见听见一样的信息并为她所用」）：
            //   采样「看见的画面 / 听见的声音」——**放在她可见与否的判断之前**，
            //   她没露脸时主人照样可能在打图、在问话，感官不能断。
            try
            {
                SwaetSenses.Update(game, plugin.Watcher, config.LiveSenses);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[感官] 采样出错（已忽略）");
            }

            // ★ 用户 2026-10-24 第 4 条：「监视游戏界面，自主发现问题并解决」。
            //   每秒一次：卡死的 Busy / 透明没补回来 / 有图没难度 / 打图采样不动 → 自动修。
            try
            {
                if (Time.Current - lastSentinelAt > 1000)
                {
                    lastSentinelAt = Time.Current;
                    SwaetSentinel.Tick(plugin);

                    // ★ 2026-11-07：聊天中压着的结算评价，等这一轮真的安静下来再补。
                    plugin.Brain?.ReleaseHeldSceneIfQuiet();
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[哨兵] 检查出错（已忽略）");
            }

            string? screen = game?.ScreenStack?.CurrentScreen?.GetType().FullName;
            bool inSongSelect = screen != null && screen.StartsWith("osu.Game.Screens.Select.", StringComparison.Ordinal);
            bool inPlayerLoader = screen != null && screen.Contains("PlayerLoader", StringComparison.Ordinal);

            // ⚠️ 真机类型是 `osu.Game.Screens.Play.SoloPlayer`，不是 `Play.Player`。
            //    只看 `Play.Player` 会让打图中被当成「不在打图」，于是日常闲聊在打图时插嘴
            //    （2026-11-07 实测：break 评论后 6 秒又冒出一句「没在打图，你闲着」）。
            bool inGameplay = plugin.Watcher?.InGameplay == true
                              || (screen != null && screen.StartsWith("osu.Game.Screens.Play.", StringComparison.Ordinal));

            // 结算界面也是 GameplayWatcher 的地盘（她要说成绩），别在这里插一句日常
            bool inResults = screen != null
                             && (screen.Contains("Ranking", StringComparison.Ordinal)
                                 || screen.Contains("Results", StringComparison.Ordinal));

            // ⚠️ 后台：到此为止。后面全是"她自己开口"的逻辑（选歌评价 / 读图 / 日常闲聊），
            //    人不在电脑前就没必要花钱；自动请求的时间轴等回来时再顺延。
            if (!foreground)
            {
                if (backgroundAt < 0)
                    backgroundAt = now;

                return;
            }

            if (backgroundAt >= 0)
            {
                double paused = Math.Max(0, now - backgroundAt);
                backgroundAt = -1;

                // 把"到点"整体往后推：后台两小时，回来不该立刻补一串话。
                if (!double.IsNegativeInfinity(lastTalkAt))
                    lastTalkAt += paused;

                nextTalkAt += paused;
                nextLookAt += paused;

                if (selectedAt > 0)
                    selectedAt += paused;

                // 至少先安静 20 秒，别让她一回到前台就抢着说。
                nextTalkAt = Math.Max(nextTalkAt, now + 20_000);
                nextLookAt = Math.Max(nextLookAt, now + 20_000);

                if (paused >= 1000)
                    SwaetLog.Log($"[后台] 回到前台 → 主动开口顺延 {paused / 1000.0:F0} 秒，先安静 20 秒");
            }

            // ⚠️ 选歌界面的**数据**要照算，哪怕她此刻不可见：
            //    主人可能是在聊天框里问她「这张图什么难度」—— 那是他主动发起的，
            //    不该因为她没露脸就问不出来（2026-10-02 用户反馈：日志里 含难度数据=False ×N）。
            if (inSongSelect)
                ensureSelectedPattern();

            // 她得真的显示着才**说话**（下面的评论 / 读图 / 搭话都算说话）
            if (plugin.PetOverlay?.WantedVisible != true)
                return;

            // ★ 2026-11-07：他还在跟她聊 → 选歌 / 主菜单的主动搭话先停。
            //   不是永久闭嘴：45 秒没再说话就自动恢复；打图评论由 <see cref="SwaetBrain.Comment"/> 挡。
            if (SwaetSituation.ConversationActive())
            {
                nextTalkAt = Math.Max(nextTalkAt, now + 15_000);
                return;
            }

            // ⚠️ 以前这里会调 SetSongSelectVisible(mayAppear)：「评价选图」开着就让她在选歌界面露面。
            //    用户反馈这样和「立绘常驻」冲突（常驻关了她照样出现）→ 已经去掉这条路：
            //    她只按「游戏需要 / 立绘常驻」出现，而「不在画面上就不说话」由 PetOverlay.Say 兜底。
            // 打图 / 进图加载 / 结算都由 GameplayWatcher 负责，这里不抢
            if (inGameplay || inResults || inPlayerLoader)
                return;

            if (inSongSelect)
            {
                string key = currentSelectionKey();

                // 顺手把「这张图的键型」算出来（异步 + 按图缓存），主人问数据时要答得出
                ensureSelectedPattern();

                if (key.Length > 0 && key != lastSelectionKey)
                {
                    lastSelectionKey = key;

                    // 自检（和「谱面解包自检」一个思路）：主人在这时候问「这张图的数据」，
                    // 聊天到底拿不拿得到东西 —— 日志里一眼能看到，不用进游戏问一遍。
                    try
                    {
                        string ctx = DescribeSelectedMap();
                        SwaetLog.Log($"[自检] 选歌上下文（{ctx.Length} 字，聊天问数据用的就是它）：" +
                                     (ctx.Length > 150 ? ctx[..150] + "…" : ctx));
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "选歌上下文自检失败（已忽略）");
                    }

                    // 换图了 → 等封面和排行榜加载完，再说一句。
                    // ⚠️ 这里**必须重置**、不能再用 `Math.Min(nextTalkAt, candidate)`：
                    //    旧时间点已经过期时 Min 会留下过期值 → 下一帧立刻开口，
                    //    狂切图时就是"每张图都随口评价一句"（用户反馈的胡乱评价）。
                    selectedAt = now;

                    double candidate = now + after_select_delay;

                    if (candidate < lastTalkAt + min_gap_after_talk)
                        candidate = lastTalkAt + min_gap_after_talk;

                    nextTalkAt = candidate;
                    nextLookAt = Math.Max(nextLookAt, now + after_select_delay);
                    leaderboardDiagLogged = false;
                }

                if (config.CommentOnSongSelect && config.SongSelectIntervalSeconds > 0 && now >= nextTalkAt)
                {
                    // 还得**稳定停留够久**才评价这张图：刚换过来（或一直在切图）就不开口。
                    if (now - selectedAt < select_dwell_ms)
                        return;

                    // ★ 用户 2026-10-03：「不是定时的在某处跳出某条固定的对话」——
                    //   到点了还得**有理由**（新图 / 数据变了 / 他很久没动静）才开口。
                    if (!hasReasonToSpeak(now))
                    {
                        nextTalkAt = now + 15_000;
                        return;
                    }

                    lastMaterialSig = currentSelectionKey() + "|" + lastModsSig;

                    // 「读图」优先：到点了就先看一眼屏幕再说
                    if (config.ReadScreen && config.ReadScreenIntervalSeconds > 0 && !visionFailed
                        && now >= nextLookAt && tryLook())
                    {
                        lastTalkAt = now;
                        nextLookAt = now + jitter(config.ReadScreenIntervalSeconds * 1000);
                        nextTalkAt = now + jitter(config.SongSelectIntervalSeconds * 1000);
                        return;
                    }

                    saySongSelect();
                    lastTalkAt = now;
                    nextTalkAt = now + jitter(config.SongSelectIntervalSeconds * 1000);
                    return;
                }

                // 还没到点就再等等
                if (now < nextTalkAt)
                    return;
            }

            if (config.IdleChatter && config.IdleIntervalSeconds > 0 && now >= nextTalkAt)
            {
                // ★ 同上：主菜单也要有理由（这里只有"他很久没动静"）。
                if (!hasReasonForIdle(now))
                {
                    nextTalkAt = now + 20_000;
                    return;
                }

                sayIdle(screen);
                lastTalkAt = now;
                nextTalkAt = now + jitter(config.IdleIntervalSeconds * 1000);
            }
            else if (now >= nextTalkAt)
            {
                // 两个都关掉了：别空转
                nextTalkAt = now + 30_000;
            }
        }

        /// <summary>间隔加 ±35% 抖动，免得像定时器一样准点开口。</summary>
        private double jitter(double ms)
        {
            double factor = 0.65 + rng.NextDouble() * 0.7;
            return Math.Max(15_000, ms * factor);
        }

        /// <summary>上一次开口时手里那张图的「材料指纹」（图 + mod 一起算，换哪个都会变）。</summary>
        private string lastMaterialSig = "";

        /// <summary>
        /// 这次**有没有理由**开口（用户 2026-10-03：「不是定时的在某处跳出某条固定的对话，由此可以避免割裂」）。
        ///
        /// 定时器只当**最早可以开口**的时间；真开口还得有个理由：
        ///   ① 他刚停在一张新图上（停留门槛已经满足）；
        ///   ② 这张图的数据刚变过（换了 mod，难度/键型跟着变）；
        ///   ③ 他真很久没动静了（超过设置间隔的 3 倍，最少 90 秒）。
        /// 光"到点了"**不算**理由 —— 那就是"定时冒一句"的来源。
        /// </summary>
        private bool hasReasonToSpeak(double now)
        {
            double interval = Math.Max(30_000, (SwaetPlugin.Instance.Config?.SongSelectIntervalSeconds ?? 30) * 1000);

            if (now >= lastTalkAt + interval * 3)
                return true;                       // ③ 太久没动静

            string sig = currentSelectionKey() + "|" + lastModsSig;

            return sig != lastMaterialSig;         // ① 新图 / ② 数据变了（含换 mod）
        }

        /// <summary>主菜单这类界面：手里没有"新东西"可接，那就只剩「他很久没动静」一个理由。</summary>
        private bool hasReasonForIdle(double now)
        {
            double interval = Math.Max(30_000, (SwaetPlugin.Instance.Config?.IdleIntervalSeconds ?? 30) * 1000);

            return now >= lastTalkAt + interval * 2;
        }

        /// <summary>
        /// **备着的材料**（用户 2026-10-03：「让她把这些图的信息结合到和她的对话中让她**接下来备用**，
        /// 而不是定时的在某处跳出某条固定的对话，由此可以避免割裂」）。
        ///
        /// 内容：这张图的数据（难度/档位/键型/占比…她本来就算好了）+ **使用规则**。
        /// 关键在那几句规则：**别主动念**、**先接话头**、真要提就**只挑一个点**。
        /// </summary>
        private string buildMaterial(string sceneType)
        {
            var sb = new StringBuilder();
            string data = "";

            try
            {
                data = DescribeSelectedMap();
            }
            catch
            {
                // 读不到就算了（材料本来就是"备着"的）
            }

            if (data.Length > 0)
            {
                sb.Append("\n【你手里备着的东西（是材料，不是台词）】\n");
                sb.Append(data).Append('\n');
            }

            sb.Append("⚠️ 上面这些是**备着**的，不是要你念的稿子：**别主动报数据**（他没问就别念难度/档位/键型/占比）；"
                      + "先接住你们刚才的话头，接得上就接着说；"
                      + "真要提这张图，就**只挑一个点**自然带出来（比如「这张太长」「这段全是长条」），"
                      + "别一项一项地报；没有值得说的就别提这张图，聊别的也行。");

            // ★ 用户 2026-10-04 第 2、4 条：主动开口的**话题多样性** + **按当前在做的事定权重**
            //   （打图时少聊别的、选图/闲时多聊日常）—— 具体方向和规矩见 SwaetSmallTalk。
            sb.Append(SwaetSmallTalk.Build(sceneType, rng.NextDouble()));

            return sb.ToString();
        }

        /// <summary>「只在 osu!mania 出现」用得上：当前规则集是不是 mania。</summary>
        private bool currentRulesetIsMania()
        {
            try
            {
                object? ruleset = game == null ? null : GameplayWatcher.unwrapBindable(getMember(game, "Ruleset"));

                if (ruleset != null)
                {
                    string? id = getMember(ruleset, "OnlineID")?.ToString();
                    string? name = getMember(ruleset, "ShortName") as string;

                    return id == "3" || name == "mania";
                }
            }
            catch
            {
                // 读不到就当作允许
            }

            return true;
        }

        /// <summary>「当前选中的是哪个难度」的指纹。读不到就返回空串。</summary>
        private string currentSelectionKey()
        {
            try
            {
                object? beatmap = game == null ? null : GameplayWatcher.unwrapBindable(getMember(game, "Beatmap"));

                if (beatmap is WorkingBeatmap w && w.BeatmapInfo is { } info)
                    return MapDifficulty.KeyOf(info);
            }
            catch
            {
                // 读不到就算了，退回「按间隔说话」
            }

            return "";
        }

        /// <summary>当前选中的谱面指纹（给聊天用：核对手里那份难度报告是不是这张图的）。</summary>
        public string CurrentMapKey => currentSelectionKey();

        /// <summary>
        /// 自测钩子（调试用，跑一次自动关）：选歌界面**第一张分析完成的图**上自动问一句。
        /// 走的是 `Brain.Chat(..., dryRun: true)` —— **只写日志**，不出声、不弹气泡、不写记忆。
        /// </summary>
        private void maybeDebugAsk()
        {
            try
            {
                var cfg = SwaetPlugin.Instance.Config;

                if (cfg == null || debugAsked || !cfg.DebugAskOnSelect || string.IsNullOrWhiteSpace(cfg.DebugAskText))
                    return;

                if (report == null)
                    return;

                debugAsked = true;

                string ask = cfg.DebugAskText;

                SwaetLog.Log($"[自检] 选歌界面自动问一句（{report.MapName}）：{ask}");

                cfg.DebugAskOnSelect = false;
                SwaetPlugin.Instance.SaveConfigQuietly();

                SwaetPlugin.Instance.Brain?.Chat(ask, dryRun: true);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[自检] 选歌自动问句失败");
            }
        }

        /// <summary>自测钩子这一局是否已经问过（防止每张图都问一遍）。</summary>
        private bool debugAsked;

        /// <summary>当前选中的谱面名（给她"没算出来"时说明是哪张图）。</summary>
        public string CurrentMapName => MapDifficulty.NameOf(currentBeatmapInfo());

        // ==================== 选歌界面 ====================

        private void saySongSelect()
        {
            var scene = new SwaetScene { Type = "select" };
            fillBeatmapInfo(scene);
            scene.Material = buildMaterial("select");

            string panelNote = buildLeaderboardNote();

            var info = currentBeatmapInfo();

            if (info == null)
            {
                scene.Note = panelNote;
                fire(scene, "（没读到谱面）");
                return;
            }

            SwaetLog.Log($"[主动] 选歌界面开口：{(scene.Song.Length > 0 ? scene.Song : "（没读到谱面）")}，正在拉全球榜…");

            // 本地导入的图没有 OnlineID，服务端查不了成绩 —— 预判掉，别白跑一次还丢个异常
            if (info.OnlineID <= 0)
            {
                scene.Note = panelNote;
                fire(scene, "本地图（没有 OnlineID），只能用手上那份榜单");
                return;
            }

            // ★ 面板上那份可能是「本地」范围（= 主人自己的成绩），不是「其他人的成绩」。
            //   所以这里单独按 Global 拉一份，不碰面板的显示状态。
            Task.Run(async () =>
            {
                // ⚠️ 必须给超时：api.PerformAsync 万一一直不回来（没登录/断网/服务端卡住），
                //    这个 Task 就永远不结束，Schedule 永远不执行 —— 她就**再也不说话了**
                //    （实测踩到过：选歌界面干等一分多钟一声不吭）。
                string global = "";

                try
                {
                    var fetch = fetchGlobalLeaderboard(info);
                    var finished = await Task.WhenAny(fetch, Task.Delay(6000)).ConfigureAwait(false);

                    if (finished == fetch)
                        global = await fetch.ConfigureAwait(false);
                    else
                        SwaetLog.Warn("拉全球榜超时（6 秒），用手上那份兜底");
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, "拉全球榜出错（用手上那份兜底）");
                }

                try
                {
                    Schedule(() =>
                    {
                        scene.Note = global.Length > 0 ? global : panelNote;
                        fire(scene, global.Length > 0 ? "带上了全球榜" : (panelNote.Length > 0 ? "只拿到面板上的榜单" : "没读到榜单"));
                    });
                }
                catch
                {
                    // 组件可能已经销毁，忽略
                }
            });
        }

        private void fire(SwaetScene scene, string what)
        {
            SwaetLog.Log($"[主动] 选歌界面开口：{(scene.Song.Length > 0 ? scene.Song : "（没读到谱面）")}，{what}");
            SwaetPlugin.Instance.Brain?.Comment(scene, force: true);
        }

        // ==================== 给聊天用：「现在选中的这张图」====================

        private string patternKey = "";
        private string patternText = "";

        /// <summary>上面那次键型分析用的 mod 指纹（换了 mod 要重新分析，真机踩过「DT 不生效」）。</summary>
        private string patternModsSig = "";

        /// <summary>
        /// 主人问数据的那一刻，保证「难度行」一定在。
        ///
        /// ⚠️ 实测（2026-10-02 用户截图）：选图后的分析是**异步**的（重），
        ///    他选完图立刻问「这张图什么难度」，日志里 `含难度数据=False` ——
        ///    她手上什么都没有，就编了「rework 难度 7.9057 / 面档 30 级」+ 一串乱语。
        ///    所以这里**同步**补算一次：只算 Sunny（毫秒级），键型分析继续异步跑。
        /// </summary>
        public void EnsureDifficultyReady()
        {
            try
            {
                string key = currentSelectionKey();

                if (key.Length == 0 || game == null)
                    return;

                // ★ 选好的 mod 也要参与「这份数据是不是当前的」判断：
                //   同一张图把 NM 换成 DT，rework 数字必须跟着变（用户 2026-10-03 图二）。
                var selMods = selectedMods();
                string modsSig = modsSignature(selMods);

                // ⚠️ 手里那份必须是**现在这张图**的：换图后旧报告一律作废（见 MapDifficultyReport.Key 的注释）。
                if (report != null && (report.Key != key || lastModsSig != modsSig))
                {
                    report = null;
                    difficultyText = "";
                }

                // 这张图 + 这套 mod 已经有数据了 → 不用重算
                if (difficultyText.Length > 0 && report != null && report.Key == key && lastModsSig == modsSig)
                    return;

                // ⚠️ 同一张图 + 同一套 mod **算过一次失败就别每问一句重算一次**（这是同步调用，
                //    跑在主线程上；失败了还每句重试的话，问几句就卡几下）。
                if (key == difficultyFailedKey && lastModsSig == modsSig)
                    return;

                object? working = GameplayWatcher.unwrapBindable(getMember(game, "Beatmap"));

                if (working is not osu.Game.Beatmaps.WorkingBeatmap map)
                    return;

                var info = map.BeatmapInfo;

                if (info == null)
                    return;

                string mode = info.Ruleset?.ShortName ?? "";
                int keys = (int)Math.Round(info.Difficulty?.CircleSize ?? 0);
                var songSelectMods = selMods;
                var playable = map.GetPlayableBeatmap(info.Ruleset, songSelectMods);
                double od = info.Difficulty?.OverallDifficulty ?? 8;
                report = MapDifficulty.ComputeForBeatmap(map, playable, mode, keys, od, "",
                                                         SwaetMods.Read(songSelectMods), info.StarRating);

                if (report == null)
                {
                    // 算不出来就**当没有**：聊天那边只能说不知道，绝不拿上一张图的数顶（真机踩过）。
                    difficultyText = "";
                    difficultyFailedKey = key;
                    lastModsSig = modsSig;
                    SwaetLog.Log("[键型] 这张图的难度没算出来（聊天里只能说不知道，不许拿别的图的数答）");
                    return;
                }

                difficultyText = MapDifficulty.DescribeForChat(report);
                lastModsSig = modsSig;
                SwaetLog.Log($"[键型] 本地难度（问的时候同步补算）：{report.LogLine}{modsNote(songSelectMods)}，{keys}K");

                maybeDebugAsk();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "同步补算难度失败（已忽略）");
            }
        }

        /// <summary>
        /// 选歌面板上**当前选好的 mod**（用户 2026-10-03 第 3 条：加了 mod 就要按加 mod 的数据算）。
        ///
        /// ⚠️ 真机踩坑（2026-10-03 图二「测试 dt 的 rework 数字并没有变化」）：
        ///    `SongSelect` **根本没有 `Mods` 成员** —— 用
        ///    `SwaetTest.exe api member osu.Game.Screens.Select.SongSelect` 侦察实锤，
        ///    那上面只有 `private ModSelectOverlay modSelectOverlay` 字段和 `CreateModSelectOverlay()`。
        ///    所以老写法这条读取**永远返回空** → 选了 DT 也按 NM 算，rework 数字当然一动不动。
        ///
        /// 真正的位置（同一次 api 侦察确认）：
        ///   ① `OsuGameBase.SelectedMods` —— `protected Bindable<IReadOnlyList<Mod>>`，
        ///      也就是全局"这套规则集现在选着什么 mod"（`OsuGame.modsChanged` 就是它的回调）；
        ///   ② 兜底：`SongSelect.modSelectOverlay.SelectedMods`。
        /// 读不到就当作无 mod（宁可按 NM 估，也别编）。
        /// </summary>
        private IReadOnlyList<osu.Game.Rulesets.Mods.Mod> selectedMods()
        {
            try
            {
                // ① game（OsuGame : OsuGameBase）上那个全局 SelectedMods
                object? mods = GameplayWatcher.unwrapBindable(GameplayWatcher.ReadMember(game, "SelectedMods"));

                // ② 兜底：选歌屏幕自己那个 mod 选择面板
                if (mods == null)
                {
                    object? screen = game?.ScreenStack?.CurrentScreen;
                    object? overlay = GameplayWatcher.ReadMember(screen, "modSelectOverlay");
                    mods = GameplayWatcher.unwrapBindable(GameplayWatcher.ReadMember(overlay, "SelectedMods"));
                }

                if (mods is IEnumerable<osu.Game.Rulesets.Mods.Mod> list)
                    return list.ToArray();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[mod] 读选歌面板的 mod 失败（按 NM 处理）");
            }

            return Array.Empty<osu.Game.Rulesets.Mods.Mod>();
        }

        /// <summary>当前这套 mod 的指纹 —— 换 mod 之后，缓存下来的难度报告必须作废重算。</summary>
        private static string modsSignature(IReadOnlyList<osu.Game.Rulesets.Mods.Mod> mods)
        {
            if (mods.Count == 0)
                return "";

            return string.Join("+", mods.Select(m => m.Acronym).OrderBy(a => a, StringComparer.Ordinal));
        }

        /// <summary>日志里带上 mod 口径（真机排查「DT 到底有没有生效」就靠这一行）。</summary>
        private static string modsNote(IReadOnlyList<osu.Game.Rulesets.Mods.Mod> mods) => SwaetMods.Note(mods);

        /// <summary>
        /// 「这张图的难度」那一行（rework 难度 + 米档位（Azusa）+ 面档位（LN 窗口）+ 段落占比 + 键型）。
        /// 由 <see cref="MapDifficulty.DescribeForChat"/> 拼，选歌 / 打图两条路共用同一份格式。
        /// 用户要求：主人问难度/段位时**如实报、一项都不许漏**，所以这里把要报的数原样给她。
        /// </summary>
        private string difficultyText = "";

        /// <summary>同步补算**失败过**的谱面 key（同一张图不再重复重算，见 <see cref="EnsureDifficultyReady"/>）。</summary>
        private string difficultyFailedKey = "";

        /// <summary>当前这张图的难度报告（聊天里要比"他自报的水平"时要用）。</summary>
        private MapDifficultyReport? report;

        /// <summary>算上面那份报告时用的 mod 指纹（换了 mod 就要重算；真机踩过「DT 不生效」）。</summary>
        private string lastModsSig = "";

        /// <summary>
        /// 给聊天用：**现在选中这张图**的难度报告 —— 手里那份不是这张图的就返回 null
        /// （宁可她答「不知道」，也不许拿上一张图的数据顶上；真机实锤见 <see cref="MapDifficultyReport.Key"/>）。
        /// </summary>
        public MapDifficultyReport? CurrentDifficulty
        {
            get
            {
                var r = report;

                if (r == null)
                    return null;

                string key = currentSelectionKey();

                if (key.Length == 0 || r.Key.Length == 0 || r.Key != key)
                    return null;

                return r;
            }
        }

        /// <summary>
        /// 主人问「这张图什么数据 / 多少星 / 什么键型」时要答得出来。
        ///
        /// 以前聊天只在**打图时**才有上下文（<c>DescribeCurrentContext</c>），
        /// 在选歌界面问「这张图的数据」，她手上什么都没有，只能打岔或瞎编。
        /// 这里把「当前选中的谱面信息 + 榜单 + 键型（算好了才有）」拼成一段给她。
        /// </summary>
        public string DescribeSelectedMap()
        {
            try
            {
                var scene = new SwaetScene { Type = "select" };
                fillBeatmapInfo(scene);

                if (scene.Song.Length == 0 && scene.Difficulty.Length == 0)
                    return "";

                var sb = new StringBuilder();
                sb.Append("【主人现在选中的这张图（就在选歌界面上）】");
                sb.Append(Persona.DescribeBeatmap(scene));

                string note = buildLeaderboardNote();

                if (note.Length > 0)
                    sb.Append('\n').Append(note);

                if (patternText.Length > 0)
                    sb.Append('\n').Append(patternText);

                // ⚠️ 难度行必须和「现在这张图」对得上才给她：`report` 就是带粘性缓存踩过的那处
                //    （真机 2026-10-02 15:20），这里再核一次指纹 —— 宁可少给一行，也不许给旧图的数。
                if (difficultyText.Length > 0 && CurrentDifficulty != null)
                    sb.Append('\n').Append(difficultyText);
                else if (difficultyText.Length > 0)
                    SwaetLog.Warn("[键型] 手里的难度行不是现在这张图的 → 这次不给她（免得她拿旧数据答）");

                return sb.ToString();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "读选中的图失败（已忽略）");
                return "";
            }
        }

        /// <summary>
        /// 选歌时把这张图的键型也算出来（异步 + 按图缓存），这样主人一问就能答。
        /// ⚠️ 分析结果**只给聊天**，不塞进选歌评论 —— 键型块对「主动开口」那类句子
        ///    很容易被当成台词拼词（第十五轮踩坑 80）。
        /// </summary>
        private void ensureSelectedPattern()
        {
            try
            {
                string key = currentSelectionKey();
                var selMods = selectedMods();
                string modsSig = modsSignature(selMods);

                // ★ 同一张图换了 mod（比如 NM → DT）也必须重新分析：
                //   以前只比 key，于是选完图再加 DT，她手里那份难度/键型一直是 NM 的
                //   （用户 2026-10-03 图二：「测试 dt 的 rework 数字并没有变化」）。
                if (key.Length == 0 || (key == patternKey && modsSig == patternModsSig))
                    return;

                patternKey = key;
                patternModsSig = modsSig;
                patternText = "";
                difficultyText = "";

                // ⚠️ **必须连报告一起清掉**：这两个字段以前只清文本、不清 `report`，
                //    而聊天取的是 `report`（玩家水平那一段），于是换图后她手里还是上一张图的数
                //    （真机 2026-10-02 15:20 实锤：选着《Fractured Angel》，她答《Hitsugi to Futago ~ Epsilon ~》）。
                report = null;
                difficultyFailedKey = "";
                lastModsSig = "";

                if (game == null)
                    return;

                // ⚠️ 必须用 game（OsuGameBase）而不是 host（GameHost）！
                //    `Beatmap` 这个 bindable 挂在 OsuGameBase 上，从 GameHost 上取永远是 null ——
                //    这处曾写成 host，于是「选中的图键型/难度」一次都没算出来过
                //    （真机日志：含难度数据=False ×N，她也只能说「上面没给」）。
                object? working = GameplayWatcher.unwrapBindable(getMember(game, "Beatmap"));

                if (working is not osu.Game.Beatmaps.WorkingBeatmap map)
                    return;

                var info = map.BeatmapInfo;

                if (info == null)
                    return;

                string mode = info.Ruleset?.ShortName ?? "";
                int keys = (int)Math.Round(info.Difficulty?.CircleSize ?? 0);

                Task.Run(() =>
                {
                    try
                    {
                        // selMods 是进 Task 之前在主线程读好的（mod 列表属于 UI 状态，别在后台线程反射读）
                        var playable = map.GetPlayableBeatmap(info.Ruleset, selMods);
                        var analysed = PatternAnalyzer.Analyze(playable, mode, keys, SwaetMods.Read(selMods).SpeedRate);

                        if (analysed == null)
                            return;

                        // 社区 / 谱师标签也并进判断（用户建议：结合其他人对这张图的评价）
                        analysed.ApplyCommunityTags( info.Metadata?.Tags, info.Metadata?.UserTags);

                        // ⚠️ includeTerms: true —— 这份**只给聊天用**（主人问键型时才需要术语表，
                        //    主动评论那条路是禁止她用术语的，见第十五轮踩坑 58）。
                        string text = analysed.Describe(includeTerms: true);

                        // 本地难度（Sunny / Azusa / LN 窗口）—— 和键型一起算好，主人问难度时**原样报**。
                        string diffText = "";
                        MapDifficultyReport? computed = null;

                        try
                        {
                            double baseOd = info.Difficulty?.OverallDifficulty ?? 8;
                            computed = MapDifficulty.ComputeForBeatmap(map, playable, mode, keys, baseOd, string.Join(" + ", analysed.Tags),
                                                                      SwaetMods.Read(selMods), info.StarRating);

                            if (computed != null)
                            {
                                SwaetLog.Log($"[键型] 本地难度：{computed.LogLine}{modsNote(selMods)}，{keys}K");
                                diffText = MapDifficulty.DescribeForChat(computed);
                            }
                        }
                        catch (Exception e)
                        {
                            SwaetLog.Warn(e, "本地难度计算失败（已忽略）");
                        }

                        Schedule(() =>
                        {
                            // 期间换图 / 换 mod 了就丢掉，别把 A 图的难度说成 B 图的
                            if (patternKey == key && patternModsSig == modsSig)
                            {
                                patternText = text;
                                difficultyText = diffText;
                                report = computed;
                                lastModsSig = modsSig;

                                maybeDebugAsk();
                            }
                        });

                        SwaetLog.Log($"[键型] 选中的图已分析（聊天问起来能答）：{string.Join(" + ", analysed.Tags)}");
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "选歌界面的键型分析失败（这次就不提键型了）");
                    }
                });
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "启动选歌键型分析失败（已忽略）");
            }
        }

        // ==================== 读图（视觉模型）====================

        /// <summary>
        /// 截一张游戏画面，缩小 + 转成 data URL 让模型「看」。
        /// 返回 false 表示这次读图没发起来（会退回普通的选歌评论）。
        /// </summary>
        private bool tryLook()
        {
            if (capturing || host == null || SwaetPresence.AutoPaused)
                return false;

            var scene = new SwaetScene { Type = "look" };
            fillBeatmapInfo(scene);
            scene.Material = buildMaterial("look");

            // 「这一次重点看哪一类」**由插件轮换**（不让模型自己挑 —— 它每次都挑最显眼的曲绘，
            // 用户反馈「老是评价那个曲绘」）。四类权重一样，轮流来。
            scene.LookFocus = look_focus[lookFocusIndex % look_focus.Length];
            lookFocusIndex++;

            // ⚠️ 读图**故意不给榜单**：给了榜单 + 截图，她就会去念屏幕上的数字，
            //    然后把两个来源的数字拼成胡话（实测：「960倍的星数」「959,143」）。
            //    读图只让她聊「画面里看得见的东西」，数字一律用图那行。

            // ★ 截图前**先把她自己藏起来**（用户 2026-10-03 第 4 条：
            //   「有时对于曲绘的评论会把她自己的立绘加进去，导致怪异」）。
            //   她是画在游戏画面里的立绘，截图里当然有她 —— 模型就会把自己的立绘当成"曲绘里的人物"。
            //   做法：把她的 alpha 临时置 0 → 等一帧让画面重画 → 截图 → **立刻恢复**。
            var pet = SwaetPlugin.Instance.PetOverlay;

            pet?.SetCaptureHidden(true);

            try
            {
                // 必须在 update 线程发起（osu.Framework 内部会安排到正确的线程去截）。
                // ⚠️ 整条链路放进 AddDelayed 里（**不能在这里 Sleep 等** —— 那会卡住游戏更新线程）。
                Scheduler.AddDelayed(() =>
                {
                    Task<Image<Rgba32>>? shot;

                    try
                    {
                        shot = host.TakeScreenshotAsync();
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "读图：截图失败（已退回普通评论）");
                        return;
                    }
                    finally
                    {
                        pet?.SetCaptureHidden(false);
                    }

                    capturing = true;
                    SwaetLog.Log($"[主动] 读图：截了一张 {scene.Song} 的屏幕（这次重点：{scene.LookFocus}，"
                                 + "拍之前把自己藏起来了），发给模型看…");

                    Task.Run(async () =>
                    {
                        try
                        {
                            using var image = await shot.ConfigureAwait(false);
                            string dataUrl = encodeForVision(image);

                            SwaetLog.Log($"[主动] 读图：图已编码（{dataUrl.Length / 1024} KB）");

                            Schedule(() =>
                            {
                                capturing = false;
                                SwaetPlugin.Instance.Brain?.Comment(scene, force: true, imageDataUrl: dataUrl);
                            });
                        }
                        catch (Exception e)
                        {
                            SwaetLog.Warn(e, "读图失败（已停用读图，可在设置里重新打开）");

                            try
                            {
                                Schedule(() =>
                                {
                                    capturing = false;
                                    visionFailed = true;
                                });
                            }
                            catch
                            {
                                // 组件已销毁
                            }
                        }
                    });
                }, 60);
            }
            catch (Exception e)
            {
                pet?.SetCaptureHidden(false);
                SwaetLog.Warn(e, "读图：发起截图失败（已退回普通评论）");
                return false;
            }

            return true;
        }

        // ==================== 按需截图（聊天里「她要看一眼」）====================

        /// <summary>
        /// 聊天里**按需**截一张游戏画面（用户 2026-10-24 实时感官）。
        ///
        /// 和 <see cref="tryLook"/> 的区别：那条是「到点了主动读图、顺便点评」，
        /// 这条是**他让她看 / 她打了 `[[look]]`** 时截一张，图片跟着这次聊天请求一起发出去。
        ///
        /// 返回 data URL；失败 / 超时 / 正在截别的 都返回 null ——
        /// 调用方据此按「这次没看见」处理（**不许她硬说看见了**，见 SwaetSenses.LookFailedNote）。
        /// </summary>
        public async Task<string?> CaptureForChatAsync(CancellationToken token)
        {
            if (host == null || capturing)
                return null;

            var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);

            capturing = true;

            try
            {
                // ⚠️ 和读图一样：先把自己的立绘藏起来，等一帧让画面重画再截，截完立刻恢复。
                Scheduler.AddDelayed(() =>
                {
                    var pet = SwaetPlugin.Instance.PetOverlay;
                    pet?.SetCaptureHidden(true);

                    Task<Image<Rgba32>>? shot;

                    try
                    {
                        shot = host!.TakeScreenshotAsync();
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "[感官] 聊天截图失败");
                        pet?.SetCaptureHidden(false);
                        capturing = false;
                        tcs.TrySetResult(null);
                        return;
                    }
                    finally
                    {
                        // 和 tryLook 同一套：发起截图后立刻恢复（卡住时 PetOverlay 还有 2.5 秒兜底）
                        pet?.SetCaptureHidden(false);
                    }

                    if (shot == null)
                    {
                        capturing = false;
                        tcs.TrySetResult(null);
                        return;
                    }

                    Task.Run(async () =>
                    {
                        try
                        {
                            using var image = await shot.ConfigureAwait(false);
                            string dataUrl = encodeForVision(image);

                            SwaetLog.Log($"[感官] 截图好了（{dataUrl.Length / 1024} KB），这一句让她看着画面说");
                            tcs.TrySetResult(dataUrl);
                        }
                        catch (Exception e)
                        {
                            SwaetLog.Warn(e, "[感官] 截图编码失败");
                            tcs.TrySetResult(null);
                        }
                        finally
                        {
                            capturing = false;
                        }
                    });
                }, 60);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[感官] 发起截图失败");
                capturing = false;
                return null;
            }

            // 截图链路卡住（窗口最小化 / 设备丢失）时别让聊天一直等：最多 6 秒。
            try
            {
                var finished = await Task.WhenAny(tcs.Task, Task.Delay(6000, token)).ConfigureAwait(false);

                if (finished != tcs.Task)
                {
                    tcs.TrySetResult(null);
                    capturing = false;
                    SwaetLog.Warn("[感官] 聊天截图超时（6 秒）→ 这一句按「没看见」处理");
                    return null;
                }

                return await tcs.Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                tcs.TrySetResult(null);
                capturing = false;
                return null;
            }
        }

        /// <summary>
        /// 把截图缩到宽约 1280 并编成 JPEG 的 data URL。
        ///
        /// ⚠️ 我们只引了 `SixLabors.ImageSharp`（**没有** Processing 包），
        /// 所以不能用 `Mutate(x =&gt; x.Resize(...))`，这里按整数倍做最近邻降采样。
        /// 2560x1440 直接发又贵又慢，缩一半就够看清曲绘和数字了。
        /// </summary>
        private static string encodeForVision(Image<Rgba32> image)
        {
            int factor = Math.Max(1, image.Width / 1280);
            Image<Rgba32> target = image;

            if (factor > 1)
            {
                target = downsample(image, factor);

                // 还太大就再来一次
                if (target.Width > 1600)
                {
                    var again = downsample(target, 2);
                    target.Dispose();
                    target = again;
                }
            }

            try
            {
                using var stream = new MemoryStream();
                target.SaveAsJpeg(stream);
                return "data:image/jpeg;base64," + Convert.ToBase64String(stream.ToArray());
            }
            finally
            {
                if (!ReferenceEquals(target, image))
                    target.Dispose();
            }
        }

        private static Image<Rgba32> downsample(Image<Rgba32> source, int factor)
        {
            int width = Math.Max(1, source.Width / factor);
            int height = Math.Max(1, source.Height / factor);
            var result = new Image<Rgba32>(width, height);

            source.ProcessPixelRows(result, (srcRows, dstRows) =>
            {
                for (int y = 0; y < height; y++)
                {
                    var srcRow = srcRows.GetRowSpan(y * factor);
                    var dstRow = dstRows.GetRowSpan(y);

                    for (int x = 0; x < width; x++)
                        dstRow[x] = srcRow[x * factor];
                }
            });

            return result;
        }

        /// <summary>当前选中的谱面（BeatmapInfo）。</summary>
        private BeatmapInfo? currentBeatmapInfo()
        {
            try
            {
                object? beatmap = game == null ? null : GameplayWatcher.unwrapBindable(getMember(game, "Beatmap"));

                if (beatmap is WorkingBeatmap w)
                    return w.BeatmapInfo;
            }
            catch
            {
                // 忽略
            }

            return null;
        }

        /// <summary>
        /// 单独拉一次**全球**排行榜（前几名是谁、多少分、什么 mod）。
        /// 失败就返回空串，调用方会退回面板上那份。
        /// </summary>
        private async Task<string> fetchGlobalLeaderboard(BeatmapInfo info)
        {
            if (api == null)
                return "";

            try
            {
                var request = new GetScoresRequest(info, info.Ruleset, BeatmapLeaderboardScope.Global);
                await api.PerformAsync(request).ConfigureAwait(false);

                object? response = getMember(request, "Response");

                if (response == null)
                    return "";

                object? list = getMember(response, "Scores") ?? getMember(response, "TopScores");
                int total = toInt(getMember(response, "TotalScores"));

                var sb = new StringBuilder();

                if (total > 0)
                    sb.Append($"这张图全球共有 {total:N0} 条成绩记录。\n");

                int shown = 0;

                if (list is IEnumerable scores)
                {
                    foreach (object? score in scores)
                    {
                        if (score == null || shown >= 5)
                            continue;

                        string line = describeScore(score, shown + 1);

                        if (line.Length == 0)
                            continue;

                        sb.Append(line).Append('\n');
                        shown++;
                    }
                }

                return shown > 0 ? sb.ToString().TrimEnd() : "";
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "拉全球排行榜失败（用手上那份兜底）");
                return "";
            }
        }

        /// <summary>把当前选中的谱面信息填进 scene（和打图时用的是同一套字段）。</summary>
        private void fillBeatmapInfo(SwaetScene scene)
        {
            try
            {
                object? beatmap = game == null ? null : GameplayWatcher.unwrapBindable(getMember(game, "Beatmap"));

                if (beatmap is not WorkingBeatmap w || w.BeatmapInfo is not { } info)
                    return;

                var meta = info.Metadata;

                scene.Song = meta == null ? info.DifficultyName : $"{meta.Artist} - {meta.Title}";
                scene.Difficulty = info.DifficultyName;
                scene.Mapper = meta?.Author?.Username ?? "";
                scene.Stars = info.StarRating;
                scene.Bpm = info.BPM;
                scene.Length = TimeSpan.FromMilliseconds(info.Length).ToString(@"m\:ss");
                scene.Mode = info.Ruleset?.OnlineID == 3 ? "mania" : info.Ruleset?.ShortName ?? "";

                try
                {
                    int keys = (int)Math.Round(w.Beatmap?.Difficulty?.CircleSize ?? 0);
                    if (scene.Mode == "mania" && keys > 0)
                        scene.Mods = keys + "K";
                }
                catch
                {
                    // 忽略
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "选歌界面读谱面失败（已忽略）");
            }
        }

        /// <summary>
        /// 拼出「这张图的排行榜」文本：前几名是谁、什么成绩，以及主人自己排第几。
        /// 数据来自 lazer 自己的 LeaderboardManager（选歌时它已经在拉了，我们只读不额外请求）。
        /// </summary>
        private string buildLeaderboardNote()
        {
            if (leaderboard == null)
            {
                if (!leaderboardDiagLogged)
                {
                    leaderboardDiagLogged = true;
                    SwaetLog.Warn("[诊断] 拿不到 LeaderboardManager（排行榜数据读不到）");
                }

                return "";
            }

            try
            {
                object? raw = getMember(leaderboard, "Scores");
                object? scores = GameplayWatcher.unwrapBindable(raw);

                if (scores == null)
                    return "";

                int total = toInt(getMember(scores, "TotalScores"));
                object? topRaw = getMember(scores, "TopScores");

                var sb = new StringBuilder();

                // ⚠️ 去报表化（踩坑记录 57）：这块是给她「看懂 + 顺口说出来」的，**不是给她复述的**。
                //    上一版是「共 N 条记录」+ 最多 5 行、每行四个数字 —— 她就照着念，念成了胡话
                //    （实测「88分段」「750上加四分成绩」）。现在**只给榜上最好的那一条**。
                //    另外：这份是面板上「当前显示」的榜单，范围可能是「本地」= 主人自己的成绩，
                //    实测踩到过她把「榜单四个全是你自己」当成其他玩家的成绩来吐槽。
                sb.Append("（这是选歌面板上那份榜单，范围可能选的是「本地」＝主人自己的成绩，不代表别人。）\n");

                object? best = null;

                if (topRaw is IEnumerable top)
                {
                    foreach (object? score in top)
                    {
                        if (score == null)
                            continue;

                        best = score;
                        break;      // 只看第一条 = 成绩最好的那条
                    }
                }

                string bestLine = best == null ? "" : describeScore(best, 1);

                if (bestLine.Length > 0)
                    sb.Append("榜上最好的一条：").Append(bestLine).Append('\n');

                if (bestLine.Length == 0 && total == 0)
                    return "";

                object? userScore = getMember(scores, "UserScore");

                if (userScore != null)
                {
                    string own = describeScore(userScore, 0);

                    if (own.Length > 0)
                        sb.Append("（主人自己在这张图上的最好成绩：").Append(own.Trim()).Append("）\n");
                }

                return sb.ToString().TrimEnd();
            }
            catch (Exception e)
            {
                if (!leaderboardDiagLogged)
                {
                    leaderboardDiagLogged = true;
                    SwaetLog.Warn(e, "[诊断] 读排行榜失败");
                }

                return "";
            }
        }

        /// <summary>把一个 ScoreInfo 描述成一行。rank 传 0 表示「本人成绩」，不写名次。</summary>
        private static string describeScore(object score, int rank)
        {
            try
            {
                string name = "";

                if (getMember(score, "User") is { } user)
                    name = getMember(user, "Username") as string ?? "";

                if (name.Length == 0)
                    name = "某位玩家";

                // Accuracy 是 0~1 的比率
                double acc = toDouble(getMember(score, "Accuracy"));
                if (acc <= 1.0001)
                    acc *= 100;

                long total = (long)toDouble(getMember(score, "TotalScore"));
                int combo = toInt(getMember(score, "MaxCombo"));
                string mods = describeMods(score);

                string prefix = rank > 0 ? $"#{rank} " : "";

                var sb = new StringBuilder();
                sb.Append(prefix).Append(name);

                if (acc > 0)
                    sb.Append($"  {acc:F2}%");

                if (total > 0)
                    sb.Append($"  {total:N0} 分");

                if (combo > 0)
                    sb.Append($"  {combo}x");

                if (mods.Length > 0)
                    sb.Append($"  [{mods}]");

                return sb.ToString();
            }
            catch
            {
                return "";
            }
        }

        private static string describeMods(object score)
        {
            try
            {
                if (getMember(score, "Mods") is not IEnumerable mods)
                    return "";

                var sb = new StringBuilder();

                foreach (object? mod in mods)
                {
                    if (mod == null)
                        continue;

                    string? acronym = getMember(mod, "Acronym") as string;

                    if (!string.IsNullOrEmpty(acronym))
                        sb.Append(acronym);
                }

                return sb.ToString();
            }
            catch
            {
                return "";
            }
        }

        // ==================== 日常闲聊 ====================

        private void sayIdle(string? screen)
        {
            var plugin = SwaetPlugin.Instance;

            var scene = new SwaetScene
            {
                Type = "idle",
                Note = buildIdleNote(screen),
                Material = buildMaterial("idle"),
            };

            SwaetLog.Log("[主动] 日常闲聊开口");
            plugin.Brain?.Comment(scene, force: true);
        }

        /// <summary>拼出「现在是什么情况」：几点、她在哪个界面、主人在干什么。</summary>
        private string buildIdleNote(string? screen)
        {
            var config = SwaetPlugin.Instance.Config;
            var sb = new StringBuilder();

            DateTime now = DateTime.Now;
            sb.Append($"现在是 {now:HH:mm}（{describeTimeOfDay(now.Hour)}）。\n");

            string where = describeScreen(screen);
            sb.Append($"主人现在在 osu! 的「{where}」界面。\n");

            if (config?.SenseForegroundWindow == true)
            {
                string title = foregroundWindowTitle();

                if (title.Length > 0 && !title.Contains("osu!", StringComparison.OrdinalIgnoreCase))
                    sb.Append($"不过他当前切到了别的窗口：{Truncate(title, 60)}。\n");
            }

            sb.Append("（他是自己一个人，没在跟你说话。）");
            return sb.ToString();
        }

        private static string describeTimeOfDay(int hour) => hour switch
        {
            >= 0 and < 5 => "深夜",
            >= 5 and < 9 => "清早",
            >= 9 and < 12 => "上午",
            >= 12 and < 14 => "中午",
            >= 14 and < 18 => "下午",
            >= 18 and < 23 => "晚上",
            _ => "半夜",
        };

        private static string describeScreen(string? screen)
        {
            if (string.IsNullOrEmpty(screen))
                return "不知道什么";

            if (screen.Contains("SongSelect", StringComparison.Ordinal))
                return "选歌";

            if (screen.Contains("PlayerLoader", StringComparison.Ordinal))
                return "进图";

            if (screen.Contains("Play.", StringComparison.Ordinal))
                return "打图";

            if (screen.Contains("Ranking", StringComparison.Ordinal) || screen.Contains("Results", StringComparison.Ordinal))
                return "结算";

            if (screen.Contains("MainMenu", StringComparison.Ordinal) || screen.Contains("Menu", StringComparison.Ordinal))
                return "主菜单";

            if (screen.Contains("Editor", StringComparison.Ordinal))
                return "谱面编辑器";

            if (screen.Contains("Settings", StringComparison.Ordinal))
                return "设置";

            return "某个";
        }

        private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";

        // ==================== 前台窗口（和 oc.py 一样的思路，只读标题）====================

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder text, int count);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        private static string foregroundWindowTitle()
        {
            try
            {
                IntPtr hwnd = GetForegroundWindow();

                if (hwnd == IntPtr.Zero)
                    return "";

                var sb = new StringBuilder(512);
                GetWindowTextW(hwnd, sb, sb.Capacity);
                return sb.ToString().Trim();
            }
            catch
            {
                return "";
            }
        }

        // ==================== 反射小工具 ====================

        /// <summary>按名字读属性/字段（属性优先，含非公开），会往基类找。</summary>
        private static object? getMember(object? target, string name)
        {
            if (target == null)
                return null;

            for (Type? type = target.GetType(); type != null && type != typeof(object); type = type.BaseType)
            {
                try
                {
                    var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

                    if (property != null)
                        return property.GetValue(target);
                }
                catch
                {
                    // 换下一个
                }

                try
                {
                    var field = type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

                    if (field != null)
                        return field.GetValue(target);
                }
                catch
                {
                    // 换下一个
                }
            }

            return null;
        }

        private static int toInt(object? value)
        {
            try
            {
                return value == null ? 0 : Convert.ToInt32(value);
            }
            catch
            {
                return 0;
            }
        }

        private static double toDouble(object? value)
        {
            try
            {
                return value == null ? 0 : Convert.ToDouble(value);
            }
            catch
            {
                return 0;
            }
        }
    }
}
