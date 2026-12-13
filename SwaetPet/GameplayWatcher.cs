using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Reflection;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Screens;
using osu.Game;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Mods;
using System.Threading.Tasks;
using osu.Game.Rulesets.Scoring;
using osu.Game.Screens.Play;

namespace SwaetPet
{
    /// <summary>
    /// 盯着游戏：判断什么时候进了 mania 游玩，并每隔 150ms 读一次连击/准度/miss/血量，
    /// 达到条件就让大脑说话。
    /// </summary>
    public partial class GameplayWatcher : CompositeDrawable
    {
        private readonly OsuGame game;

        private Player? player;
        private ScoreProcessor? score;
        private HealthProcessor? health;
        private IBeatmapInfo? beatmapInfo;
        private double beatmapBpm;
        private double beatmapKeys;

        private bool inGameplay;
        private double nextPollTime;

        /// <summary>刚打完的一局是不是 mania（离开 Player 之后就问不到了，得先存下来）。</summary>
        private bool lastPlayWasMania;

        /// <summary>还没发出去的「打完了」评价：等结算界面出现再发。</summary>
        private SwaetScene? pendingFinish;
        private double pendingFinishDeadline;
        private bool resultsAttached;

        /// <summary>
        /// 刚打完、正在结算界面里的那一局。
        ///
        /// ⚠️ 2026-10-24 真机：从结算界面按返回时，osu! 会先把**被挂起的同一个 Player**
        ///    恢复成当前屏幕（日志：<c>exit from SoloResultsScreen</c> →
        ///    <c>resume to SoloPlayer#277</c>），紧接着才让 Player 退出。
        ///    以前 <c>onScreenChanged</c> 看到 <c>newScreen is Player</c> 就 <c>attach</c>，
        ///    把这一瞬间当成"又开了一局"；等 Player 真正退出时又生成一份 finish 快照，
        ///    于是同一个结算被评了两遍。这里记住已经结算过的 Player，恢复它时不再 attach。
        /// </summary>
        private Player? finishedPlayer;

        /// <summary>下一次自动重读账号画像的时间。</summary>
        private double nextProfileRefresh;

        /// <summary>「读不到谱面」的诊断每局只打一次，别每 150ms 刷屏。</summary>
        private bool beatmapDiagLogged;

        /// <summary>这一局的键型画像（后台算，算好之前是 null）。</summary>
        private PatternProfile? pattern;

        /// <summary>这一局的计时源自检是否已经打过（只打一次）。</summary>
        private bool playTimeLogged;

        /// <summary>现在是不是在打图。</summary>
        public bool InGameplay => inGameplay;

        // ==================== 实时感官用的只读快照（2026-10-24）====================
        // ★ 用户：「让她能实时获取和玩家看见听见一样的信息并为它所用」——
        //   SwaetSenses 每 100ms 读一次这里，靠连击/miss 的**增量**还原「这一下游戏放的是什么声音」。
        //   ⚠️ 只在更新线程读（score / player 都是框架对象），SwaetSenses.Update 就在更新线程。

        /// <summary>当前连击（读不到就是 0）。</summary>
        public int LiveCombo
        {
            get
            {
                try
                {
                    return score?.Combo.Value ?? 0;
                }
                catch
                {
                    return 0;
                }
            }
        }

        /// <summary>当前 miss 数（读不到就沿用上次的值）。</summary>
        public int LiveMiss => countMisses();

        /// <summary>这一局打到第几秒。</summary>
        public double LivePlaySeconds
        {
            get
            {
                try
                {
                    // ⚠️ 2026-11-07 真机抓到的坑：`player.Time.Current` **不是这一局的谱面时间**，
                    //    而是 osu! 进程启动以来的时间。那局 6:36 的图刚开始 6 秒，
                    //    日志里却写成「已经打到 17:11 了」（= 游戏从 20:42 启动到 20:59 的秒数）。
                    //    她于是把「开头什么配置」当成打到尾段，还会在聊天里报错进度。
                    //
                    //    正确的时间在 Player 持有的 GameplayClockContainer.CurrentTime（毫秒），
                    //    它随当前这一局的 gameplay clock 走，重开 / 换图都会重置。
                    object? container = ReadMember(player, "GameplayClockContainer");
                    object? current = ReadMember(container, "CurrentTime");

                    if (current != null)
                    {
                        double ms = toDouble(current);

                        if (ms >= 0)
                            return ms / 1000.0;
                    }

                    // 极早期（容器还没建好）：用本局开始的墙钟兜底，至少不会把上一局/进程时间算进来。
                    double elapsed = (DateTimeOffset.Now.ToUnixTimeMilliseconds() - PlayStartedAtMs) / 1000.0;
                    return Math.Max(0, elapsed);
                }
                catch
                {
                    return 0;
                }
            }
        }

        /// <summary>这一局见过的最高连击。</summary>
        public int LiveMaxCombo => maxComboSeen;

        /// <summary>当前谱面长度（秒）；读不到就是 0。评论预算按它算。</summary>
        public double MapLengthSeconds => Math.Max(0, beatmapInfo?.Length ?? 0) / 1000.0;

        /// <summary>距上一次打图采样多久（毫秒；还没采过 = -1）。哨兵用来发现"卡住"。</summary>
        public long LastPollAgeMs => lastPollTick == 0 ? -1 : Math.Max(0, Environment.TickCount64 - lastPollTick);

        public long GameplayIdleMs => LastPollAgeMs;

        private long lastPollTick;

        /// <summary>这一局是什么时候开始的；聊天 / 评论只拿本局的活动记录，不把上一局的数字当现在。</summary>
        public long PlayStartedAtMs { get; private set; }

        /// <summary>这一局的编号；换图 / 重开会变，旧快照不能再用。</summary>
        public long CurrentPlayToken { get; private set; }

        /// <summary>哨兵用：打图采样卡住时强制下一次 Update 立刻重采（不重置成绩数据）。</summary>
        public void RecoverStale()
        {
            nextPollTime = 0;
            lastPollTick = Environment.TickCount64;
        }

        /// <summary>
        /// 把一条打图快照刷新成**现在**的数据。评论请求发出去之前调用，
        /// 避免「断连时采的 218 连」到几秒后才被说出来。
        ///
        /// 只刷新实时字段，事件专用的 <see cref="SwaetScene.ValueBefore"/> / 里程碑保留。
        /// 换图 / 已经离开 Player 时返回 false，这条旧评论就不要说了。
        /// </summary>
        public bool RefreshScene(SwaetScene scene)
        {
            if (!NeedsLiveRefresh(scene.Type))
                return true;

            if (!inGameplay || score == null)
                return false;

            if (scene.PlayToken > 0 && scene.PlayToken != CurrentPlayToken)
                return false;

            try
            {
                double acc = normaliseAcc(score.Accuracy.Value);
                int combo = score.Combo.Value;

                scene.Combo = combo;
                scene.Acc = acc > 0 ? acc : scene.Acc;
                scene.Miss = countMisses();
                scene.Hp = health?.Health.Value ?? scene.Hp;
                scene.Score = score.TotalScore.Value;
                scene.MaxCombo = Math.Max(maxComboSeen, combo);
                scene.Progress = progressNow();
                scene.Section = sectionName(scene.Progress);
                scene.HasJudged = Judged;
                scene.DensityNow = currentNps();
                scene.AccTrend = scene.HasJudged
                    ? (scene.Acc - lastAcc > 0.15 ? "在回升" : scene.Acc - lastAcc < -0.15 ? "在往下掉" : "还算稳")
                    : "";

                if (pattern != null && scene.Type != "pattern")
                {
                    try
                    {
                        scene.PatternNow = pattern.DescribeCurrent(LivePlaySeconds * 1000.0);
                    }
                    catch
                    {
                        // 忽略
                    }
                }

                if (scene.Type is "pattern" or "aim")
                {
                    applyPatternMaterial(scene);
                }

                scene.LevelNote = buildLevelNote(scene);
                scene.CapturedAtMs = DateTimeOffset.Now.ToUnixTimeMilliseconds();
                return true;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "刷新打图快照失败（已忽略）");
                return false;
            }
        }

        /// <summary>响应回来时再核对：同一局、数据还没过期，才允许把这条评论说出口。</summary>
        public bool SceneStillCurrent(SwaetScene scene, int maxAgeMs = 15_000)
        {
            if (!NeedsLiveRefresh(scene.Type))
                return true;

            if (!inGameplay || score == null)
                return false;

            if (scene.PlayToken > 0 && scene.PlayToken != CurrentPlayToken)
                return false;

            if (scene.CapturedAtMs <= 0)
                return true;

            return DateTimeOffset.Now.ToUnixTimeMilliseconds() - scene.CapturedAtMs <= maxAgeMs;
        }

        /// <summary>只有打图中的实时事件才需要刷新；结算 / 摸头 / 选歌不属于这一类。</summary>
        private static bool NeedsLiveRefresh(string type)
            => type is "break" or "miss" or "accdrop" or "accrise" or "lowhp" or "section" or "daily"
                or "pattern" or "aim" or "rest";

        /// <summary>
        /// 给聊天 / 评论的「当前实时数据」块。它排在活动记录之后，明确告诉模型：
        /// 旧的 218 连 / miss 0 只是历史，以这里为准。
        /// </summary>
        public string DescribeLiveForPrompt()
        {
            if (!inGameplay || score == null || LastPollAgeMs < 0 || LastPollAgeMs > 1500)
                return "";

            // ★ 2026-12-12：一个键都没判定时，ScoreProcessor 给的是 acc 100 / combo 0 —— 假数据，别给
            if (!Judged)
                return "";

            try
            {
                int combo = score.Combo.Value;
                double acc = normaliseAcc(score.Accuracy.Value);
                int miss = countMisses();
                double progress = progressNow();

                if (acc <= 0 && combo <= 0 && miss <= 0)
                    return "";

                var sb = new StringBuilder();
                sb.Append($"【当前实时数据（刚刚读取，优先于任何旧记录）】现在 {combo} 连");
                if (acc > 0)
                    sb.Append($"，acc {acc:F2}%");
                sb.Append($"，{miss} miss");
                if (progress > 0)
                    sb.Append($"，进度 {progress * 100:F0}%");
                sb.Append("。");
                return sb.ToString();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "读取实时打图数据失败（已忽略）");
                return "";
            }
        }

        /// <summary>
        /// 「主人现在在打什么」—— 给**聊天**用。
        ///
        /// 实测踩到的坑：键型以前只挂在打图评论的 scene 上，聊天路径完全拿不到，
        /// 于是主人问「我现在在打的这张图是什么键型」时她只能打岔。
        /// </summary>
        public string DescribeCurrentContext(bool includeKeyTerms = false, bool includeSegmentData = false,
                                             bool includeDifficulty = true, bool currentSegmentOnly = false)
        {
            if (!inGameplay || beatmapInfo == null)
                return "";

            try
            {
                var sb = new StringBuilder();

                sb.Append($"【主人现在正在打的图】{describeBeatmap()}");

                if (beatmapKeys > 0)
                    sb.Append($"，{beatmapKeys:F0}K");

                if (beatmapBpm > 0)
                    sb.Append($"，BPM {beatmapBpm:F0}");

                sb.AppendLine();

                // 用本局 gameplay clock，不用 `player.Time`（后者是进程时间，见 LivePlaySeconds 的注释）。
                double now = LivePlaySeconds * 1000.0;

                if (pattern != null && !currentSegmentOnly)
                {
                    sb.AppendLine(pattern.Describe(includeKeyTerms));

                    string current = pattern.DescribeCurrent(now);

                    if (current.Length > 0)
                        sb.AppendLine(current);
                }
                else if (pattern != null)
                {
                    // 他问的是眼前这一段：整张图的「双押多 / 纵连多」不算答案，
                    // 让他看下面那行区域键型（2026-12-13 用户要求：不要没指向性的键型）。
                    sb.AppendLine("（他问的是眼前这一段，别拿整张图的「双押多 / 纵连多」顶；按下面这段说。）");
                }
                else if (report?.Segments == null || report.Segments.Segments.Count == 0)
                {
                    sb.AppendLine("（这张图的键型还在后台分析，暂时不知道）");
                }

                // 2026-11-07：他现在具体打到哪一段。
                // 即使整图 pattern 还没分析完，只要分段报告在，当前段的键型就该答得出来。
                // 他问「这段什么键型/难度」时 includeSegmentData=true，把段星数和社区术语也给她。
                string segmentNow = report?.Segments?.DescribeAt(now, includeSegmentData) ?? "";

                if (segmentNow.Length > 0)
                    sb.AppendLine(segmentNow);

                // ★ 本地难度（rework 刻度）—— 用户要求问难度时如实报，所以打图这条上下文也必须带上。
                //   （实测：以前只有选歌那条路才算，于是暂停时问她难度，她念完官方星数就开始编数字。）
                // ★ 2026-12-13：他问的是「这段什么键型」时**别把难度数字摆出来** —— 摆了她就顺手报。
                if (includeDifficulty && sunnyText.Length > 0)
                    sb.AppendLine(sunnyText);

                try
                {
                    if (score != null && Judged)
                    {
                        sb.AppendLine($"他打到第 {now / 1000:F0} 秒，现在 {score.Combo.Value} 连，" +
                                      $"acc {normaliseAcc(score.Accuracy.Value):F2}%。");
                    }
                    else if (score != null)
                    {
                        sb.AppendLine($"他打到第 {now / 1000:F0} 秒，这局还没落下几个键（acc / 连击都还不算数）。");
                    }
                }
                catch
                {
                    // 忽略
                }

                sb.Append("（他问起这张图时，就照上面的数据回答，别打岔、别说你不知道。）");
                return sb.ToString();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "拼当前打图上下文失败（已忽略）");
                return "";
            }
        }

        /// <summary>
        /// 后台算一遍键型（jack / 和弦 / LN / 手平衡 / 体力段 / 切分 / 密度）。
        ///
        /// 放后台是因为万音符的大图在 update 线程上算会卡帧；
        /// 算好之前 scene.Pattern 是空的，她只是暂时不提键型。
        /// </summary>
        private void startPatternAnalysis(object player)
        {
            pattern = null;

            try
            {
                object? raw = GetMemberRaw(player, "Beatmap");
                object? unwrapped = unwrapBindable(raw);

                if (unwrapped is not WorkingBeatmap working)
                    return;

                currentWorking = working;

                var info = working.BeatmapInfo;

                if (info == null)
                    return;

                string mode = info.Ruleset?.ShortName ?? "";
                int keys = beatmapKeys > 0 ? (int)Math.Round(beatmapKeys) : (int)Math.Round(info.Difficulty?.CircleSize ?? 0);

                // 带上 mod（DT 会让密度真的变高，分析结果才对得上他实际在打的东西）
                Mod[] mods = Array.Empty<Mod>();

                try
                {
                    var playing = GetMemberRaw(player, "Mods");

                    if (playing is IEnumerable<Mod> list)
                        mods = list.ToArray();
                }
                catch
                {
                    // 忽略
                }

                Task.Run(() =>
                {
                    try
                    {
                        var playable = working.GetPlayableBeatmap(info.Ruleset, mods);
                        var analysed = PatternAnalyzer.Analyze(playable, mode, keys, SwaetMods.Read(mods).SpeedRate);

                        if (analysed == null)
                            return;

                        // 社区 / 谱师标签也并进判断（用户建议：结合其他人对这张图的评价）
                        analysed.ApplyCommunityTags( info.Metadata?.Tags, info.Metadata?.UserTags);

                        pattern = analysed;

                        SwaetLog.Log($"[键型] {describeBeatmap()} → {string.Join(" + ", analysed.Tags)}" +
                                     $"（{analysed.Notes} 音符，平均 {analysed.AvgNps:F1} / 峰值 {analysed.PeakNps:F1} NPS，" +
                                     $"jack {analysed.JackRatio * 100:F0}%，和弦 {analysed.ChordRatio * 100:F0}%，" +
                                     $"面 {analysed.LnRatio * 100:F0}%（覆盖 {analysed.LnCoverage * 100:F0}%），" +
                                     $"体力段 {analysed.StaminaSeconds:F0}s）");

                        // ★ 本地难度（rework 刻度 + Azusa 米档位 + LN 窗口面档位）——
                        //    一次算好、缓存，后面每次评论直接用。
                        //    ⚠️ OD 用**谱面原始 OD**（它那边 HR/EZ 是用 odFlag 单独换算的，别重复应用）。
                        try
                        {
                            double baseOd = info.Difficulty?.OverallDifficulty ?? 8;
                            var rep = MapDifficulty.ComputeForBeatmap(working, playable, mode, keys, baseOd,
                                                                     string.Join(" + ", analysed.Tags), SwaetMods.Read(mods),
                                                                     info.StarRating);

                            if (rep != null)
                            {
                                report = rep;
                                sunnyStar = rep.SunnyStar;
                                sunnyLnRatio = rep.SunnyLnRatio;
                                sunnyText = MapDifficulty.DescribeForChat(rep);

                                SwaetLog.Log($"[键型] 本地难度：{rep.LogLine}{SwaetMods.Note(mods)}，{keys}K");
                            }
                        }
                        catch (Exception e)
                        {
                            SwaetLog.Warn(e, "本地难度计算失败（已忽略）");
                        }
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "键型分析失败（这次就不提键型了）");
                    }
                });
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "启动键型分析失败（已忽略）");
            }
        }

        private readonly HashSet<int> comboMilestonesHit = new();

        /// <summary>断连 / 掉准度评论的门槛：连击至少这么高、或者准度至少这么高，才值得提一句。</summary>
        private const int break_comment_min_combo = 80;
        private const double break_comment_min_acc = 98.5;

        /// <summary>本地 rework 难度（<see cref="SunnyDiff"/> 算的，每局分析谱面时算一次）。</summary>
        private double? sunnyStar;

        /// <summary>长条占比（它那边 <c>estDiff</c> 用 0.15 决定要不要一并给 LN 档位）。</summary>
        private double sunnyLnRatio;

        /// <summary>给聊天用的那行「这张图的难度」（算出来之后一直留着，暂停时问也答得出）。</summary>
        private string sunnyText = "";

        /// <summary>这张图的完整难度报告（米/面档位、键型占比都在里面）。</summary>
        private MapDifficultyReport? report;

        /// <summary>这一局是否已经同步补算过难度（失败了也不重算，见 <see cref="EnsureDifficultyReady"/>）。</summary>
        private bool difficultyTried;

        /// <summary>
        /// 这一局是**自动播放 / 电影模式 / 看回放**（不是真打）——不评论、不加好感。
        /// 见 <see cref="detectAutomatedPlay"/>。
        /// </summary>
        private bool automatedPlay;

        /// <summary>打图时解包好的谱面（同步补算难度要用）。</summary>
        private WorkingBeatmap? currentWorking;

        /// <summary>
        /// 主人问数据那一刻，保证难度行已经在（同 <see cref="SwaetIdle.EnsureDifficultyReady"/> 的理由：
        /// 分析是异步的，他开局/暂停时问的话也来不及）。
        /// </summary>
        public void EnsureDifficultyReady()
        {
            if (sunnyText.Length > 0 || currentWorking == null || beatmapInfo == null)
                return;

            // ⚠️ 这一局算过一次就别每问一句重算一次（同步跑在更新线程上，重算会卡帧）。
            if (difficultyTried)
                return;

            difficultyTried = true;

            try
            {
                string mode = beatmapInfo.Ruleset?.ShortName ?? "";
                int keys = beatmapKeys > 0
                    ? (int)Math.Round(beatmapKeys)
                    : (int)Math.Round(beatmapInfo.Difficulty?.CircleSize ?? 0);

                Mod[] mods = Array.Empty<Mod>();

                try
                {
                    if (player?.Mods.Value is IEnumerable<Mod> list)
                        mods = list.ToArray();
                }
                catch
                {
                    // 忽略
                }

                var playable = currentWorking.GetPlayableBeatmap(beatmapInfo.Ruleset, mods);
                double od = beatmapInfo.Difficulty?.OverallDifficulty ?? 8;
                var rep = MapDifficulty.ComputeForBeatmap(currentWorking, playable, mode, keys, od,
                                                          pattern != null ? string.Join(" + ", pattern.Tags) : "",
                                                          SwaetMods.Read(mods), beatmapInfo.StarRating);

                if (rep == null)
                {
                    // 算不出来就**当没有**：聊天那边只能说不知道（不许拿别的图的数答）
                    report = null;
                    sunnyText = "";
                    SwaetLog.Log("[键型] 这张图的难度没算出来（聊天里只能说不知道，不许拿别的图的数答）");
                    return;
                }

                report = rep;
                sunnyStar = rep.SunnyStar;
                sunnyLnRatio = rep.SunnyLnRatio;
                sunnyText = MapDifficulty.DescribeForChat(rep);

                SwaetLog.Log($"[键型] 本地难度（问的时候同步补算）：{rep.LogLine}{SwaetMods.Note(mods)}，{keys}K");
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "同步补算难度失败（已忽略）");
            }
        }

        private readonly Random commentRng = new();

        /// <summary>按概率决定这次要不要开口（让评论节奏不那么规律）。</summary>
        private bool chance(double p) => commentRng.NextDouble() < p;
        private int lastCombo;
        private int lastMiss;
        private double lastAcc = 100;

        /// <summary>
        /// 这一局**见过的最大连击**。
        ///
        /// ⚠️ `ScoreProcessor.Combo` 是"当前连击"，一断连就归零 —— 拿它当"最高连击"报出去必错。
        /// 用户 2026-10-03 图二实锤：成绩单是 2995 连 / miss 5，她却在念「218 连 / miss 0」。
        /// 结算界面上那份 <c>ScoreInfo.MaxCombo</c> 才是权威值（见 <see cref="refreshFromResultsScore"/>），
        /// 这里只是"没有结算界面时"的兜底。
        /// </summary>
        private int maxComboSeen;

        /// <summary>这一局的评论敏感度（按图 + 他的水平算，见 <see cref="PlayerLevel.SensitivityFor"/>）。</summary>
        private PlayerLevel.Sensitivity sensitivity;

        /// <summary>上面那份敏感度是拿哪份难度报告算的（报告一变就重算）。</summary>
        private MapDifficultyReport? sensitivityFor;
        private bool hpLowWarned;

        // ★ 用户 2026-10-24 第 2 条：让评论不只盯着断连。
        //   段落 / 准度回升 / 打图途中闲聊各留一个冷却，避免同一件事反复说。
        private int lastSection = -1;
        private long lastSectionComment;
        private long lastSectionTry;
        private long lastAccRiseComment;
        private long lastDailyComment;
        private long lastDailyTry;

        // ★ 2026-12-12：这一局到底有没有物件被判定过（开局 acc=100 / combo=0 是假数据）
        private bool judgedSeen;
        private int lastSegmentIndex = -1;
        private bool segmentSynced;
        private long lastPatternComment;
        private string lastPatternFamily = "";
        private string lastPatternSub = "";

        // ★ 2026-12-13：干净局（miss 很少 / acc 很高）也要有话说 ——
        //   以前没有断连 / miss 事件，她几乎整局沉默；现在按「下一段键型」主动评价抓准。
        private long lastAimComment;
        private long lastAimTry;

        // ★ 2026-12-13：休息段（break / breakdown）——说话密度更高，内容偏日常。
        private long lastRestComment;
        private long lastRestTry;

        /// <summary>这一局有没有真的判定过音符（没落键前不许评价 acc / combo）。</summary>
        public bool Judged => judgedSeen || maxComboSeen > 0 || lastMiss > 0;

        private SwaetConfig config => SwaetPlugin.Instance.Config!;

        public GameplayWatcher(OsuGame game)
        {
            this.game = game;
            RelativeSizeAxes = Axes.Both;
            // ⚠️ 不能设 Alpha = 0：不可见的控件不会 Update()，采样就全废了（EmptyDrawable 本来就看不见）
            Depth = float.MinValue;
        }

        public override bool HandlePositionalInput => false;
        public override bool HandleNonPositionalInput => false;

        /// <summary>
        /// 把回调切回游戏更新线程。
        /// ⚠️ 不能用 PetOverlay 的 Scheduler —— 它隐藏时 Alpha=0 不可见，
        /// Scheduler 的任务不会被处理（实测：语音合成完了却永远不播放、AI 回复显示不出来）。
        /// 监视器是常驻且可见的，用它的最稳。
        /// </summary>
        public void Post(Action action) => Scheduler.Add(action);

        /// <summary>延迟执行的 Post：设置面板里的防抖保存用它。</summary>
        public void PostDelayed(Action action, double delayMs) => Scheduler.AddDelayed(action, delayMs);

        [BackgroundDependencyLoader]
        private void load()
        {
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            game.ScreenStack.ScreenPushed += onScreenChanged;
            game.ScreenStack.ScreenExited += onScreenChanged;

            // 不需要真打一局的自检：把「全局 Beatmap 能不能解开」打进日志
            logGameBeatmapDiagnostics();

            updateEditorState();

            if (game.ScreenStack.CurrentScreen is Player p)
                attach(p);
        }

        protected override void Dispose(bool isDisposing)
        {
            if (isDisposing)
            {
                game.ScreenStack.ScreenPushed -= onScreenChanged;
                game.ScreenStack.ScreenExited -= onScreenChanged;
            }

            base.Dispose(isDisposing);
        }

        private void onScreenChanged(IScreen? oldScreen, IScreen? newScreen)
        {
            try
            {
                // ⚠️ 编辑器里绝对不能出现立绘（实测踩到过）
                updateEditorState();

                // 结算界面已经关掉：还没发出去的那份快照不能再兜底发，
                // 否则会变成同一局的第二条评价（真机 2026-10-24 20:30 的重复就是这样来的）。
                bool leftResults = isResultsScreen(oldScreen) && !isResultsScreen(newScreen);
                if (leftResults)
                {
                    pendingFinish = null;
                    pendingFinishDeadline = 0;
                    resultsAttached = false;
                }

                if (newScreen is Player p)
                {
                    // ⚠️ 从结算界面返回时，osu! 会短暂把**刚才那个已结算的 Player** 恢复成当前屏幕，
                    //    紧接着才让 Player 退出。这一瞬间不是"又开了一局"：
                    //    以前照常 attach，Player 随后退出时又生成一份 finish 快照，
                    //    同一个结算就被评了两遍（第二份连击还是过程值 162）。
                    if (ReferenceEquals(p, finishedPlayer))
                    {
                        SwaetLog.Log("[打图] 结算退回的是刚才那一局（已经算过）→ 不重新 attach");
                        return;
                    }

                    finishedPlayer = null;
                    attach(p);
                    return;
                }

                // 结算界面：让她留在这里评价成绩（原版结果页是 osu.Game.Screens.Ranking.*）
                if (isResultsScreen(newScreen))
                {
                    if (inGameplay)
                        detach(finished: true, keepVisible: true);

                    // ⚠️ 不能一进结算就一直重算：onScreenChanged 会被连续触发
                    if (!resultsAttached)
                        showOnResults(newScreen);

                    return;
                }

                finishedPlayer = null;

                if (inGameplay)
                    detach(finished: true);
                else
                    resultsAttached = false;
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "处理界面切换时出错（已忽略）");
            }
        }

        /// <summary>是不是结算界面（用类型全名匹配，避免直接引用可能改名的类型）。</summary>
        private static bool isResultsScreen(IScreen? screen)
        {
            string name = screen?.GetType().FullName ?? "";
            return name.StartsWith("osu.Game.Screens.Ranking.ResultsScreen", StringComparison.Ordinal)
                   || name.StartsWith("osu.Game.Screens.Ranking.SoloResultsScreen", StringComparison.Ordinal);
        }

        /// <summary>进入结算界面：把她叫出来，并把这一局的成绩评出去。</summary>
        private void showOnResults(IScreen? resultsScreen)
        {
            resultsAttached = true;

            bool mania = lastPlayWasMania;
            bool show = config.Enabled && (!config.OnlyMania || mania);
            SwaetPlugin.Instance.PetOverlay?.SetVisible(show);

            SwaetLog.Log($"进入结算界面：显示={show}");

            if (pendingFinish != null && config.CommentOnFinish)
            {
                var scene = pendingFinish;
                pendingFinish = null;
                pendingFinishDeadline = 0;
                scene.OnResults = true;

                // ★ 结算界面上那份 ScoreInfo 才是权威成绩（最大连击 / miss / 准度 / 评级）：
                //   打图过程中的 ScoreProcessor 只有"当前连击"和"当前准度"，断连就归零。
                //   用户 2026-10-03 图二实锤：成绩单 98.01% / 2995 连 / miss 5，
                //   她却念「miss 0、218 连」——就是拿了过程数据当最终成绩。
                refreshFromResultsScore(scene, resultsScreen);

                // 还是在结算界面（说明真的打完了）；数据仍是空的就闭嘴
                if (scene.MaxCombo <= 0 && scene.Miss <= 0 && scene.Combo <= 0)
                {
                    SwaetLog.Log("[打图] 结算界面的成绩是空的（没判定过任何一个键）→ 不评论");
                    return;
                }

                // 稍等一下再评，让结算界面先动画完，不然气泡会被成绩面板压住
                Scheduler.AddDelayed(() => SwaetPlugin.Instance.Brain?.Consider(scene), 900);
            }
        }

        /// <summary>
        /// 用**结算界面上的 <c>ScoreInfo</c>** 覆盖这一局的成绩 —— 那才是权威值。
        ///
        /// 为什么必须这么做（用户 2026-10-03 图二）：
        /// 打图过程中能拿到的只有 `ScoreProcessor`，它的「连击」是**当前连击**（断一次就归零）、
        /// 「评级」还是过程中的 F —— 直接当最终成绩报出去，就会出现
        /// 「成绩单 98.01% / 2995 连 / miss 5，她却在念 miss 0、218 连」。
        /// </summary>
        private void refreshFromResultsScore(SwaetScene scene, IScreen? resultsScreen)
        {
            try
            {
                // ⚠️ 用传进来的那个屏幕对象：`ScreenPushed` 触发的当下 `ScreenStack.CurrentScreen`
                //    有可能还是旧屏幕（拿不到成绩就白改了），所以显式传 + 再兜一次 CurrentScreen。
                object? info = ReadMember(resultsScreen, "Score")
                               ?? ReadMember(SwaetPlugin.Instance.Game?.ScreenStack?.CurrentScreen, "Score");

                if (info == null)
                {
                    SwaetLog.Log("[打图] 结算界面上没读到 Score（这次用打图过程中的快照）");
                    return;
                }

                int maxCombo = toInt(ReadMember(info, "MaxCombo"));
                int miss = countMissesIn(ReadMember(info, "Statistics"));
                double acc = toDouble(ReadMember(info, "Accuracy"));
                long total = (long)toDouble(ReadMember(info, "TotalScore"));
                int objects = sumJudgements(ReadMember(info, "MaximumStatistics"));
                string rank = ReadMember(info, "Rank")?.ToString() ?? "";

                if (maxCombo > 0)
                {
                    scene.MaxCombo = maxCombo;
                    scene.Combo = Math.Max(scene.Combo, maxCombo);
                }

                scene.Miss = miss;

                if (acc > 0)
                    scene.Acc = normaliseAcc(acc);

                if (total > 0)
                    scene.Score = total;

                if (rank.Length > 0)
                    scene.Rank = rank;

                // 全连 = 一个 miss 都没有，而且最大连击就等于这张谱面的可判定物件总数
                scene.FullCombo = miss == 0 && maxCombo > 0 && (objects <= 0 || maxCombo >= objects);

                SwaetLog.Log($"[打图] 结算成绩（以结算界面为准）：准度 {scene.Acc:F2}% 最大连击 {maxCombo} miss {miss} 评级 {scene.Rank}"
                             + (scene.FullCombo ? " · 全连" : ""));

                // ★ 把**原始判定明细**也打出来（用户 2026-10-03 图一就靠这个定位：
                //   成绩单 MISS 5，我们却报了 8 —— 原来 `IgnoreMiss` 也被算进 miss 了）。
                //   以后任何"她念的数和成绩单不一致"的问题，先看这一行就知道是谁的锅。
                SwaetLog.Log("[打图] 结算判定明细：" + describeStats(ReadMember(info, "Statistics")));
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[打图] 读结算界面的成绩失败（退回打图过程中的那份快照）");
            }
        }

        private static int toInt(object? v)
        {
            try { return v == null ? 0 : Convert.ToInt32(v); } catch { return 0; }
        }

        /// <summary>把判定明细摊平成一行（`Perfect=743 Great=270 …`），日志排查用。</summary>
        public static string describeStats(object? stats)
        {
            try
            {
                if (stats is not IDictionary dict)
                    return "（没有判定明细）";

                var parts = new List<string>();

                foreach (DictionaryEntry entry in dict)
                    parts.Add($"{entry.Key}={entry.Value}");

                return parts.Count == 0 ? "（空的）" : string.Join(" ", parts);
            }
            catch
            {
                return "（读不了）";
            }
        }

        private static double toDouble(object? v)
        {
            try { return v == null ? 0 : Convert.ToDouble(v); } catch { return 0; }
        }

        /// <summary>
        /// 把 <c>Statistics</c>（判定结果 → 次数）里所有 Miss 类的结果加起来。
        /// （public 是为了让 <c>测试\SwaetTest.exe</c> 能对它做回归测试。）
        /// </summary>
        public static int countMissesIn(object? stats)
        {
            try
            {
                if (stats is not IDictionary dict)
                    return 0;

                int total = 0;

                foreach (DictionaryEntry entry in dict)
                {
                    // ⚠️ 必须**精确等于** Miss：以前用 `Contains("Miss")`，
                    //    于是把 `IgnoreMiss`（还有各种 TickMiss）也算成 miss 了 ——
                    //    真机实锤（用户 2026-10-03 图一）：成绩单上 MISS 5，
                    //    她念「miss 八个」（= Miss 5 + IgnoreMiss 3）。
                    if ((entry.Key?.ToString() ?? "").Equals("Miss", StringComparison.OrdinalIgnoreCase))
                        total += Convert.ToInt32(entry.Value);
                }

                return total;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// 只数**真正的判定结果**（Perfect / Great / Good / Ok / Meh / Miss）—— 用来算"这张谱面有多少个音符"。
        ///
        /// ⚠️ 真机实证（2026-10-04）：那张 **558 个音符**的图（Perfect 388 / Great 161 / Good 9 / miss 0、
        ///    最大连击 **558**）本来是**全连**，可 `MaximumStatistics` 里还有 `IgnoreHit=476`，
        ///    全加起来 = 1034 ≠ 558 → 全连被算成"没全连"，于是闸门去罚她说错了 ✗。
        ///    所以必须把 `Ignore*` / `*Tick*` / `*Bonus*` / `ComboBreak` / `SliderTailHit` 排除掉。
        /// </summary>
        public static int sumJudgements(object? stats)
        {
            try
            {
                if (stats is not IDictionary dict)
                    return 0;

                int total = 0;

                foreach (DictionaryEntry entry in dict)
                {
                    string key = entry.Key?.ToString() ?? "";

                    if (key.Equals("Perfect", StringComparison.OrdinalIgnoreCase)
                        || key.Equals("Great", StringComparison.OrdinalIgnoreCase)
                        || key.Equals("Good", StringComparison.OrdinalIgnoreCase)
                        || key.Equals("Ok", StringComparison.OrdinalIgnoreCase)
                        || key.Equals("Meh", StringComparison.OrdinalIgnoreCase)
                        || key.Equals("Miss", StringComparison.OrdinalIgnoreCase))
                        total += Convert.ToInt32(entry.Value);
                }

                return total;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// 把 <c>MaximumStatistics</c> 全加起来（**不推荐再用于判全连** —— 它会把 `IgnoreHit` 之类也算进去，
        /// 见 <see cref="sumJudgements"/> 里那条真机实证）。留着只给测试和排查用。
        /// （public 是为了让 <c>测试\SwaetTest.exe</c> 能对它做回归测试。）
        /// </summary>
        public static int sumAll(object? stats)
        {
            try
            {
                if (stats is not IDictionary dict)
                    return 0;

                int total = 0;

                foreach (DictionaryEntry entry in dict)
                    total += Convert.ToInt32(entry.Value);

                return total;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>没有结算界面时的兜底：离开游玩界面几秒后就把评价发掉。</summary>
        private void flushPendingFinishIfLate()
        {
            if (pendingFinish == null || pendingFinishDeadline <= 0 || Time.Current < pendingFinishDeadline)
                return;

            var scene = pendingFinish;
            pendingFinish = null;
            pendingFinishDeadline = 0;

            // ★ 2026-11-22：结算不再「必须说」——交给她自己判（结算分量最重，通常都会开口）
            if (config.CommentOnFinish)
                SwaetPlugin.Instance.Brain?.Consider(scene);
        }

        /// <summary>
        /// 当前是不是在编辑器里。
        /// 要把**整条界面栈**都看一遍：皮肤编辑器会先推 SkinEditor 再推 Player（游玩界面预览），
        /// 只看最新那个的话会被 Player 覆盖掉 —— 实测立绘就是这么漏进皮肤编辑器的。
        /// 用类型全名匹配，避免直接引用可能改名的编辑器类型。
        /// </summary>
        private void updateEditorState()
        {
            bool inEditor = false;

            try
            {
                // 界面栈里的每一层都是上一层的子控件，所以顺着 Parent 往上走就能看全
                var drawable = game.ScreenStack.CurrentScreen as Drawable;

                while (drawable != null)
                {
                    string name = drawable.GetType().FullName ?? "";

                    if (name.StartsWith("osu.Game.Screens.Edit", StringComparison.Ordinal)
                        || name.StartsWith("osu.Game.Overlays.SkinEditor", StringComparison.Ordinal))
                    {
                        inEditor = true;
                        break;
                    }

                    drawable = drawable.Parent;
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "判断编辑器状态失败（已忽略）");
            }

            SwaetPlugin.Instance.SetEditorActive(inEditor);
        }

        // ==================== 进图 / 出图 ====================

        private void attach(Player p)
        {
            if (ReferenceEquals(player, p))
                return;

            player = p;
            score = GetMember<ScoreProcessor>(p, "ScoreProcessor");
            health = GetMember<HealthProcessor>(p, "HealthProcessor");
            readBeatmapInfo(p);

            // Player 那边读不到就从游戏全局的 Beatmap 兜底（2026.921 上 Player.Beatmap 是
            // LeasedBindable，以前解不开 → 一直是「未知谱面」）
            if (beatmapInfo == null)
                readBeatmapInfoFromGame();

            startPatternAnalysis(p);

            beatmapDiagLogged = false;

            comboMilestonesHit.Clear();
            lastCombo = 0;
            lastMiss = 0;
            lastAcc = 100;
            maxComboSeen = 0;
            hpLowWarned = false;
            lastSection = -1;
            lastSectionComment = 0;
            lastSectionTry = 0;
            lastAccRiseComment = 0;
            lastDailyComment = 0;
            lastDailyTry = 0;
            judgedSeen = false;
            lastSegmentIndex = -1;
            segmentSynced = false;
            lastPatternComment = 0;
            lastPatternFamily = "";
            lastPatternSub = "";
            lastAimComment = 0;
            lastAimTry = 0;
            lastRestComment = 0;
            lastRestTry = 0;
            SwaetCommentDirector.Reset();
            difficultyTried = false;
            report = null;
            sunnyStar = null;
            sunnyLnRatio = 0;
            sunnyText = "";
            inGameplay = true;
            playTimeLogged = false;
            PlayStartedAtMs = DateTimeOffset.Now.ToUnixTimeMilliseconds();
            CurrentPlayToken++;
            nextPollTime = Time.Current + 1000;

            // ★ 2026-12-12：热身 / 游玩密度（只影响说话分寸，不改数据）
            SwaetWarmup.BeginPlay(report?.SunnyStar ?? beatmapInfo?.StarRating ?? 0, (int)Math.Round(beatmapKeys),
                                  MapLengthSeconds);

            // 新的一局：把「本局已评论次数」清零（配合设置里的每局上限）
            SwaetPlugin.Instance.Brain?.ResetPlayCounter();

            // 进图必须把输入框的焦点放掉：输入框有焦点时按键全变成打字，打图就没法玩了
            SwaetPlugin.Instance.Sidebar?.Unfocus();

            // 新的一局开始，结算界面的「已评价」标记要清掉
            resultsAttached = false;

            bool mania = isMania();
            bool show = config.Enabled && (!config.OnlyMania || mania) && !config.HidePetDuringGameplay;
            SwaetPlugin.Instance.PetOverlay?.SetVisible(show);

            // ★ 自动播放 / 电影模式 / 看回放**不是真打图**（用户 2026-10-03 第 3 条）：
            //   当作"不在打图"处理 —— 不评论、也不加好感（结算那条也一样）。
            automatedPlay = detectAutomatedPlay(p);

            SwaetLog.Log($"进入游玩：{describeBeatmap()} mania={mania} 显示={show} 分数可读={score != null} 血量可读={health != null}"
                         + (automatedPlay ? " ⚠️ 自动播放/回放 → 这次不评论、不加好感" : ""));

            if (automatedPlay)
                return;

            // ★ 用户 2026-10-03：「她从游戏中获得的所有信息都不该**公式地**在某处跳出
            //   （除了问 rework 难度和结尾评价）」——
            //   所以**开局那条固定开场白不再发**：那正是"到点必冒一句"的公式。
            //   这张图的资料照样在她手里（`EnsureDifficultyReady` / 聊天上下文），
            //   他要聊、要问，随时能拿出来用；只是不再"进图必念一句"。
            if (show && config.CommentOnStart)
            {
                SwaetLog.Log("[打图] 开局评论按用户要求关掉了（信息留着当材料，不再进图必冒一句）");
            }
        }

        private void detach(bool finished, bool keepVisible = false)
        {
            // ★ 2026-12-12：这一把（含中途退出）计进热身曲线（EndPlay 自己防重复）
            if (!automatedPlay && inGameplay)
            {
                try
                {
                    SwaetWarmup.EndPlay(LivePlaySeconds, report?.SunnyStar ?? sunnyStar ?? 0,
                                        score != null ? (long)(score.Combo.Value + countMisses()) : 0,
                                        score != null ? normaliseAcc(score.Accuracy.Value) : 0, Judged);
                }
                catch
                {
                    // 热身统计失败不影响正常离开
                }
            }

            if (finished && inGameplay && !automatedPlay && config.CommentOnFinish)
            {
                // 不在这里直接评：先把这一局的成绩快照存下来，
                // 等结算界面出现时再评（那里她也在场，而且数据更全）。
                var snapshot = buildScene("finish");

                // ★ 用户 2026-10-03 图一：「开局连击 0 是很正常的事情」——
                //   一进图就退（暂停→退出 / 直接退）时，ScoreProcessor 给的是
                //   「准度 100.00% / 最高连击 0 / miss 0 / 评级 F」，她照着这个说
                //   「准度好看是好看，连击挂零是几个意思，开局就放了啊？」——**在骂一个不存在的成绩**。
                //   一个键都没判定过（连击 0、miss 0、也没见过连击）→ 这不算一局，什么都不说。
                if (snapshot.Combo > 0 || snapshot.Miss > 0 || snapshot.MaxCombo > 0)
                {
                    pendingFinish = snapshot;
                    pendingFinishDeadline = Time.Current + 6000;
                }
                else
                {
                    SwaetLog.Log("[打图] 这局一个键都没判定就退出了（连击 0 / miss 0 / 没见过连击）→ 不当成一局，不评论");
                }
            }

            lastPlayWasMania = inGameplay && isMania();

            // 去结算界面时记下这一局的 Player：结算返回会短暂恢复它，
            // 不能再把它当成新的一局（见 finishedPlayer 的说明）。
            if (keepVisible)
                finishedPlayer = player;

            inGameplay = false;
            player = null;
            score = null;
            health = null;
            beatmapInfo = null;
            automatedPlay = false;

            if (!keepVisible)
                SwaetPlugin.Instance.PetOverlay?.SetVisible(false);
        }

        private bool isMania()
        {
            try
            {
                return player?.Ruleset.Value?.ShortName == "mania";
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 这一局是不是**自动播放 / 电影模式 / 看回放**（用户 2026-10-03 第 3 条）。
        ///
        /// 判据两条：
        ///   • mod 里有 <c>AP</c>（Autoplay）或 <c>CN</c>（Cinema）；
        ///   • 当前屏幕是 lazer 的 <c>ReplayPlayer</c>（看回放走的是这个子类）。
        /// 命中就当"他不在真打图" —— 不评论、不加好感。
        /// </summary>
        private bool detectAutomatedPlay(Player? p)
        {
            try
            {
                if (p != null)
                {
                    var mods = p.Mods.Value;
                    var ctx = SwaetMods.Read(mods);

                    if (ctx.Automated)
                        return true;
                }

                string? screen = SwaetPlugin.Instance.Game?.ScreenStack?.CurrentScreen?.GetType().FullName;

                return screen != null && screen.Contains("ReplayPlayer", StringComparison.Ordinal);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[打图] 判断自动播放/回放失败（当作真打）");
                return false;
            }
        }

        // ==================== 每帧采样 ====================

        protected override void Update()
        {
            base.Update();

            // 异常隔离：采样出错也不能让游戏崩
            try
            {
                // v0.5：侧边栏不会自动抢输入焦点；进图时由上面的 Unfocus 负责放掉。
                // 结算界面的评价如果还没发出去，超时兜底发一次（比如中途退出没有结算界面）
                flushPendingFinishIfLate();

                // 账号数据定期自动重读：lazer 只在部分时机抛 StatisticsUpdated，
                // 这里兜个底，保证「个人主页信息变了」能及时带进对话。
                if (Time.Current >= nextProfileRefresh)
                {
                    nextProfileRefresh = Time.Current + 300000; // 5 分钟
                    SwaetPlugin.Instance.RefreshProfile();
                }

                // 误切模式保护：一旦被切到 swaet 空壳模式就立刻切回来
                SwaetPlugin.Instance.Guard?.Update();

                if (!inGameplay || Time.Current < nextPollTime || automatedPlay)
                    return;

                nextPollTime = Time.Current + 150;

                // ⚠️ 谱面信息要延迟读：屏幕刚推入时 Player.Beatmap 还没赋值（lazer 稍后才填）。
                //    这一步必须放在 score == null 的提前返回之前，否则拿不到分数时
                //    谱面信息就永远补不上（AI 会只知道"未知谱面"）。
                if (beatmapInfo == null && player != null)
                    readBeatmapInfo(player);

                if (score == null)
                    return;

                poll();
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "游玩状态采样异常（已忽略）");
            }
        }

        /// <summary>
        /// 这一局的评论**敏感度**（按「这张图对他难不难」算，见 <see cref="PlayerLevel.SensitivityFor"/>）。
        ///
        /// 报告换了（难度刚算出来 / 换图）就重算一次，并打一行日志 —— 这样真机上一眼能看出
        /// 这一局用的是"严格 / 正常 / 宽松"哪一档、以及为什么。
        /// </summary>
        private PlayerLevel.Sensitivity sensitivityNow()
        {
            if (sensitivity.Ok && ReferenceEquals(sensitivityFor, report))
                return sensitivity;

            sensitivity = PlayerLevel.SensitivityFor(report, PlayerLevel.FromConfig(config));
            sensitivityFor = report;

            SwaetLog.Log($"[打图] 这一局的评论敏感度：断连要「连击≥{sensitivity.MinCombo} 且掉了≥{sensitivity.MinBreak}」、"
                         + $"准度掉≥{sensitivity.MinAccDrop:F1}、miss 也要求连击≥{sensitivity.MinCombo}"
                         + $"（{sensitivity.Why}）");

            return sensitivity;
        }

        private double progressNow()
        {
            try
            {
                double length = beatmapInfo?.Length ?? 0;

                if (length <= 0 || score == null)
                    return 0;

                return Math.Clamp(LivePlaySeconds * 1000.0 / length, 0, 1);
            }
            catch
            {
                return 0;
            }
        }

        private static string sectionName(double progress) => progress <= 0
            ? ""
            : progress < 0.25 ? "开头"
            : progress < 0.5 ? "中间"
            : progress < 0.75 ? "后半"
            : "尾杀";

        private double currentNps()
        {
            try
            {
                return pattern?.CurrentNps(LivePlaySeconds * 1000.0) ?? 0;
            }
            catch
            {
                return 0;
            }
        }

        private void poll()
        {
            lastPollTick = Environment.TickCount64;

            if (!playTimeLogged)
            {
                playTimeLogged = true;

                try
                {
                    object? clock = ReadMember(player, "GameplayClockContainer");
                    SwaetLog.Log($"[打图] 计时源自检：GameplayClockContainer={clock?.GetType().Name ?? "无"}"
                                 + $"，当前 {LivePlaySeconds:F1}s / 谱面 {(beatmapInfo?.Length ?? 0) / 1000.0:F1}s");
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, "[打图] 计时源自检失败（已忽略）");
                }
            }
            int combo = score!.Combo.Value;
            double acc = score.Accuracy.Value;

            // ⚠️ lazer 里 mania 的准度是 0~1 的比例（实测 0.94 其实是 94%），
            // 有些规则集会直接给 0~100，所以这里统一归一成百分比。
            if (acc <= 1.0)
                acc *= 100;
            int miss = countMisses();
            double hp = health?.Health.Value ?? 1;

            // 记下这一局见过的最大连击（"当前连击"断一次就归零，不能当最高连击用）
            if (combo > maxComboSeen)
                maxComboSeen = combo;

            if (combo > 0 || miss > 0)
                judgedSeen = true;

            // 热身 / 游玩密度（只用于说话分寸）
            SwaetWarmup.Tick(LivePlaySeconds, sunnyStar ?? 0,
                             score != null ? (long)(combo + miss) : 0, acc, judgedSeen);

            var brain = SwaetPlugin.Instance.Brain;

            // ★ 用户 2026-10-03：「不该公式地在某处跳出」——
            //   **连击到达某个数字就播报**是典型的公式，已经去掉（数据仍然实时进上下文，
            //   他问起来随时能答）。留下的只有"数据出现较大变化 / 不符合预期"的那一刻。
            _ = config.ParseComboMilestones();

            // ★ 用户 2026-10-03：「断连（连击>30、掉>10）、准度掉（>5）、miss 这些数据
            //   应该**根据图的数据和玩家的水平综合决定**」——
            //   所以这三道门槛不再是写死的常数，而是每局按「这张图对他难不难」算一次（见 PlayerLevel.SensitivityFor）。
            var sens = sensitivityNow();

            // ★ 2026-12-13：干净局（miss 很少 / acc 很高）也是「有东西可说」的 ——
            //   以前只有断连 / miss 才触发，一旦这局没 miss，她整局几乎不吭声。
            //   现在把这种局判成「抓准」，让她看**下一段的键型**来评价。
            bool cleanRun = judgedSeen && miss <= 1 && acc >= 96.0 && combo >= 20 && hp >= 0.35;

            // ⚠️ 用户要求：断连 / 掉准度这类「数落」**只在本来打得不错的时候**才说 ——
            //    连击很高或准度很高（说明他本来状态好，这一下才值得提）。
            // ★ 2026-11-22（用户：「去除触发式的定式回答」）：这里不再掷骰子决定说不说 ——
            //   只把「发生了什么」告诉她，说 / 不说由她自己判（SwaetMind）。
            bool runWasGood = lastCombo >= sens.MinCombo || lastAcc >= sens.MinAccBefore;

            if (config.CommentOnComboBreak && lastCombo - combo > sens.MinBreak && lastCombo > sens.MinCombo
                && runWasGood)
                brain?.Consider(buildScene("break", combo: combo, acc: acc, miss: miss, valueBefore: lastCombo));

            if (config.CommentOnAccDrop && lastAcc - acc > sens.MinAccDrop && lastAcc < sens.MinAccBefore
                && runWasGood)
                brain?.Consider(buildScene("accdrop", combo: combo, acc: acc, miss: miss, valueBefore: lastAcc));

            // ★ 用户 2026-10-03：「尽量在**数据出现较大变化、不符合预期**时才评论（包括 miss、准度等）」——
            //   所以 miss 不再"一 miss 就播报"：只有**本来打得好**（连击或准度在线，门槛同上、按图和水平定）时
            //   那一下才值得说；一路乱掉的局里，miss 只是意料之中，不必每一下都念。
            if (config.CommentOnMiss && miss > lastMiss && runWasGood)
                brain?.Consider(buildScene("miss", combo: combo, acc: acc, miss: miss));

            if (config.CommentOnLowHp)
            {
                if (hp < 0.2 && !hpLowWarned)
                {
                    hpLowWarned = true;
                    brain?.Consider(buildScene("lowhp", combo: combo, acc: acc, miss: miss, hp: hp));
                }
                else if (hp > 0.4)
                {
                    hpLowWarned = false;
                }
            }

            // ★ 用户 2026-10-24 第 2 条：加入「段落 / 准度回升 / 打图途中闲聊」三类，
            //   让评论不只有断连。都有冷却 + 概率，且 Brain 那边还有全局评论冷却兜底。
            long nowTick = Environment.TickCount64;
            double progress = progressNow();
            int section = progress > 0 ? Math.Min(3, (int)(progress * 4)) : -1;

            // 话题锁 / 他要求别说话时，评论会被 Brain 挡掉；这里**不要**把"这一段说过了"
            // 记成已消费，否则锁一结束就再也不会补段落评论（真机 09:52 就是这样只剩断连）。
            bool canComment = SwaetTopic.GameTalkAllowed && !SwaetRequest.BlocksComments
                              && !SwaetRules.SilencesGameplayComments;

            // ★ 2026-12-13：现在是不是休息段。休息段由 ChartSegments 按键型 / 段星标出来，
            //   谱面可以没有；没有就是普通的 false。
            bool restNow = report?.Segments?.IsRestAt(LivePlaySeconds * 1000.0) == true;

            // 段落评论：换段时优先；同一段超过一分钟也允许再挑一次（45 秒频控 + 概率）。
            // ★ 2026-12-12：**一个键都没判定过**时不许发段落评论 —— 那时候 acc 是 100、连击是 0，
            //   全是假数据，她会照着念「acc 满分、连击挂零」。
            bool sectionDue = judgedSeen && section >= 0
                              && (section != lastSection || nowTick - lastSectionComment > 60_000);

            if (canComment && !restNow && sectionDue && nowTick - lastSectionTry > 45_000)
            {
                lastSectionTry = nowTick;

                if (chance(section != lastSection ? 0.6 : 0.2))
                {
                    lastSection = section;
                    lastSectionComment = nowTick;
                    brain?.Consider(buildScene("section", combo: combo, acc: acc, miss: miss));
                }
            }

            // ★ 2026-12-12：一段具体键型「落下来」时，让她有机会评价**这一段本身**
            //   （不只是「开头 / 中段 / 尾杀」）。只在键型真的换了时触发，且有 20 秒频控；
            //   分析报告是异步到的，第一次到的时候只同步位置、不补评之前那段。
            try
            {
                var currentSegment = report?.Segments?.At(LivePlaySeconds * 1000.0);

                if (currentSegment != null)
                {
                    if (!segmentSynced)
                    {
                        segmentSynced = true;
                        lastSegmentIndex = currentSegment.Index;
                        lastPatternFamily = currentSegment.Family;
                        lastPatternSub = currentSegment.Sub;
                    }
                    else if (currentSegment.Index != lastSegmentIndex)
                    {
                        lastSegmentIndex = currentSegment.Index;

                        bool changed = currentSegment.Family != lastPatternFamily
                                       || currentSegment.Sub != lastPatternSub;

                        if (changed && judgedSeen && canComment && !currentSegment.IsRest
                            && nowTick - lastPatternComment > 20_000
                            && chance(0.55))
                        {
                            lastPatternComment = nowTick;
                            lastAimComment = cleanRun ? nowTick : lastAimComment;
                            brain?.Consider(buildScene(cleanRun ? "aim" : "pattern",
                                                       combo: combo, acc: acc, miss: miss));
                        }

                        lastPatternFamily = currentSegment.Family;
                        lastPatternSub = currentSegment.Sub;
                    }
                }
            }
            catch
            {
                // 分段报告还没到 / 换图 → 下一轮再同步
            }

            // ★ 2026-12-13：休息段（break / breakdown）—— 说话密度比平时高，内容偏日常。
            //   22 秒冷却 / 10 秒尝试；比普通日常（100 秒）密，但不会一直刷。
            if (canComment && judgedSeen && restNow
                && nowTick - lastRestComment > 22_000 && nowTick - lastRestTry > 10_000)
            {
                lastRestTry = nowTick;

                if (chance(0.65))
                {
                    lastRestComment = nowTick;
                    brain?.Consider(buildScene("rest", combo: combo, acc: acc, miss: miss));
                }
            }

            // ★ 2026-12-13：干净局的中段也要有「抓准」评价 —— 不是只在换段时。
            //   有「接下来这段」的材料就更容易开口；没有就拿现在这段。
            //   ⚠️ chance 不能每个 poll 都掷：条件会持续为真，10Hz 下必中；
            //      所以先按 15 秒试一次，真正说出口后 50 秒内不再提。
            if (canComment && cleanRun && !restNow && (report?.Segments?.Segments.Count ?? 0) > 0
                && progress > 0.12 && progress < 0.93
                && nowTick - lastAimComment > 50_000 && nowTick - lastAimTry > 15_000)
            {
                lastAimTry = nowTick;

                string upcoming = report?.Segments?.DescribeUpcoming(LivePlaySeconds * 1000.0) ?? "";
                bool hasNext = upcoming.Length > 0;

                if (chance(hasNext ? 0.65 : 0.45))
                {
                    lastAimComment = nowTick;
                    brain?.Consider(buildScene("aim", combo: combo, acc: acc, miss: miss));
                }
            }

            if (canComment && acc - lastAcc >= 0.35 && acc >= 97 && lastAcc < 99
                && nowTick - lastAccRiseComment > 60_000 && chance(0.5))
            {
                lastAccRiseComment = nowTick;
                brain?.Consider(buildScene("accrise", combo: combo, acc: acc, miss: miss, valueBefore: lastAcc));
            }

            // 打图途中也可以聊一句日常（休息段之外至少隔 100 秒；休息段另有更高密度）。
            // ⚠️ chance 不能每个 poll 都掷：这个条件会持续为真，10Hz 下几乎必中。
            //    所以先按 30 秒频控，再掷一次 40% —— 实际大约两分钟内有一次。
            if (canComment && !restNow && combo > 0 && hp >= 0.3 && nowTick - lastDailyComment > 100_000
                && nowTick - lastDailyTry > 30_000)
            {
                lastDailyTry = nowTick;

                if (chance(0.40))
                {
                    lastDailyComment = nowTick;
                    brain?.Consider(buildScene("daily", combo: combo, acc: acc, miss: miss));
                }
            }

            lastCombo = combo;
            lastAcc = acc;
            lastMiss = miss;
        }

        private int countMisses()
        {
            if (score == null)
                return lastMiss;

            try
            {
                if (GetMemberRaw(score, "ScoreResultCounts") is not IDictionary dict)
                    return lastMiss;

                int total = 0;
                foreach (DictionaryEntry entry in dict)
                {
                    // ⚠️ 精确等于 Miss（不是 Contains）：`IgnoreMiss` / `*TickMiss` 都不是 miss。
                    //    真机实锤（用户 2026-10-03 图一）：成绩单 MISS 5，她念「miss 八个」。
                    if ((entry.Key?.ToString() ?? "").Equals("Miss", StringComparison.OrdinalIgnoreCase))
                        total += Convert.ToInt32(entry.Value);
                }

                return total;
            }
            catch
            {
                return lastMiss;
            }
        }

        // ==================== 组装场景 ====================

        /// <summary>
        /// 把准度统一成百分比。不同规则集 / 不同 API 给的量纲不一样：
        /// <c>ScoreProcessor.Accuracy</c> 是 0~1 的比例，而我们自己算出来的已经是 0~100。
        /// </summary>
        private static double normaliseAcc(double acc) => acc <= 1.0001 ? acc * 100 : acc;

        /// <summary>
        /// 把键型材料装进场景（整图标签 / 当前区域键型 / 换段材料）。
        ///
        /// 2026-12-13 收成一处：以前 `refresh` 和 `buildScene` 各写一遍，
        /// 结果一边改了另一边忘（aim 的「接下来这段」就漏过）；现在两边都调这里。
        /// 评论里**只给区域键型 + 一句判断**，不再塞「双押多 / 纵连多」这种整图标签。
        /// </summary>
        private void applyPatternMaterial(SwaetScene scene)
        {
            try
            {
                double nowMs = LivePlaySeconds * 1000.0;

                if (pattern != null)
                {
                    scene.Pattern = pattern.Describe();

                    // 整张图的分段走向（不带数字）：只当背景，不许背表。
                    string shape = report?.Segments?.DescribeForComment() ?? "";

                    if (shape.Length > 0)
                        scene.Pattern = scene.Pattern.Length > 0 ? scene.Pattern + "\n" + shape : shape;
                }

                scene.PatternNow = "";

                if (scene.Type == "pattern")
                {
                    scene.SegmentLine = report?.Segments?.DescribeArrival(nowMs) ?? "";
                }
                else if (scene.Type == "aim")
                {
                    scene.SegmentLine = report?.Segments?.DescribeNow(nowMs) ?? "";
                    scene.UpcomingLine = report?.Segments?.DescribeUpcoming(nowMs) ?? "";
                }
                else
                {
                    // 其它评论（section / accrise / daily…）也给当前区域键型；
                    // 没有分段数据时才退回整图的「现在很密 / 双押多」。
                    string segmentNow = report?.Segments?.DescribeNow(nowMs) ?? "";

                    if (segmentNow.Length > 0)
                        scene.PatternNow = "（" + segmentNow + "）";
                    else if (pattern != null)
                        scene.PatternNow = pattern.DescribeCurrent(nowMs);
                }
            }
            catch
            {
                // 分段还没算好 / 换图 → 这一条就当没有键型材料
            }
        }

        private SwaetScene buildScene(string type, int milestone = 0, int combo = 0, double acc = 0,
                                      int miss = 0, double hp = 1, double valueBefore = 0)
        {
            var scene = new SwaetScene
            {
                Type = type,
                CapturedAtMs = DateTimeOffset.Now.ToUnixTimeMilliseconds(),
                PlayToken = CurrentPlayToken,
                Combo = combo > 0 ? combo : (score?.Combo.Value ?? 0),
                // ⚠️ 必须归一化：ScoreProcessor.Accuracy 是 0~1 的比例，而 poll() 那边已经乘过 100。
                //    以前这里直接用原值，于是「开局 / 打完」这两条会告诉她「acc 0.97%」——
                //    她拿着错数字评论，自然牛头不对马嘴。
                // ⚠️ 读不到成绩时**给 0（= 没有这个数据）**，不要兜底成 100：
                //    实测那个假的「100.00%」被她当成真准度编进了评论
                //    （用户抓到的胡话「纯手打分一挤就是98.9」）。
                //    0 会被 Persona 那边理解成「这项没数据」，直接不提准度。
                Acc = acc > 0 ? acc : normaliseAcc(score?.Accuracy.Value ?? 0),
                // ⚠️ miss 也要自己读：`detach()` 那条路是 `buildScene("finish")`，
                //    以前没传 miss → **结算评论里的 miss 永远是 0**（用户 2026-10-03 图二实锤：
                //    成绩单 miss 5，她念 miss 0）。这里不给就从 ScoreProcessor 现读。
                Miss = miss > 0 ? miss : countMisses(),
                Hp = hp,
                Milestone = milestone,
                ValueBefore = valueBefore,
                Mode = player?.Ruleset.Value?.ShortName ?? "",
                Bpm = beatmapBpm,
                HasJudged = Judged,
            };

            if (beatmapInfo != null)
            {
                string artist = beatmapInfo.Metadata?.Artist ?? "";
                string title = beatmapInfo.Metadata?.Title ?? "";
                scene.Song = string.IsNullOrWhiteSpace(artist) ? title : $"{artist} - {title}";
                scene.Difficulty = beatmapInfo.DifficultyName;
                scene.Stars = beatmapInfo.StarRating;

                try
                {
                    scene.Mapper = beatmapInfo.Metadata?.Author?.Username ?? "";
                }
                catch
                {
                    scene.Mapper = "";
                }

                double length = beatmapInfo.Length;
                if (length > 0)
                    scene.Length = $"{(int)length / 60000}:{(int)length / 1000 % 60:00}";
            }

            if (beatmapKeys > 0)
                scene.Mods = $"{beatmapKeys:F0}K";

            try
            {
                var mods = player?.Mods.Value;
                if (mods != null)
                {
                    string acronyms = string.Join("", mods.Where(m => m.Acronym != "NM").Select(m => m.Acronym));
                    if (!string.IsNullOrEmpty(acronyms))
                        scene.Mods = string.IsNullOrEmpty(scene.Mods) ? acronyms : scene.Mods + " " + acronyms;
                }
            }
            catch
            {
                // 忽略
            }

            // ---- 最终成绩（结算/打完时才有意义）----
            try
            {
                if (score != null)
                {
                    scene.Score = score.TotalScore.Value;
                    // ⚠️ 不是 score.Combo.Value：那是"当前连击"，一断连就归零 →
                    //    报给她的"最高连击"会变成 0（用户 2026-10-03 图二就是这么错的）。
                    scene.MaxCombo = Math.Max(maxComboSeen, score.Combo.Value);

                    // 直接 ToString() 拿枚举名（不写死类型名，免得换版本时找不到 ScoreRank）
                    scene.Rank = score.Rank.Value.ToString();

                    // 全连 = 最终连击等于这张谱面的最大可连击数（断了就不可能相等）
                    scene.FullCombo = score.MaximumCombo > 0 && score.Combo.Value >= score.MaximumCombo;
                }
            }
            catch
            {
                // 忽略
            }

            // ---- 键型材料（整图标签 / 当前区域键型 / 换段材料）----
            applyPatternMaterial(scene);

            // ★ 他自报的水平 + 这张图对他难不难 + 这局成绩在他水平里算什么。
            //   用户 2026-10-02 改要求：**允许他看出她拿这个当尺子**（以前是"不许让他看出来"）。
            scene.LevelNote = buildLevelNote(scene);

            // ★ 评论材料：走到哪一段、这一段多密、准度趋势（只在打图中才有意义）。
            double progress = progressNow();
            scene.Progress = progress;
            scene.Section = sectionName(progress);
            scene.DensityNow = currentNps();

            double delta = scene.Acc > 0 && lastAcc > 0 ? scene.Acc - lastAcc : 0;
            scene.AccTrend = !scene.HasJudged ? ""
                             : delta > 0.15 ? "在回升"
                             : delta < -0.15 ? "在往下掉"
                             : "还算稳";

            return scene;
        }

        /// <summary>
        /// 算「他自报的水平 + 这张图对他难不难 + 这局成绩在他水平里算什么」，塞进场景里。
        ///
        /// 难度用 <see cref="MapDifficulty"/>（= 真机面板那一套：Sunny + Azusa + LN 窗口），
        /// 比较逻辑全在 <see cref="PlayerLevel"/>（面优先、档位在表外就比不了、绝不硬猜）。
        /// 判断不出来（他没填 / 难度还没算好）就返回空串，等于没有这回事。
        /// </summary>
        private string buildLevelNote(SwaetScene scene)
        {
            try
            {
                var cfg = this.config;

                if (cfg == null)
                    return "";

                var self = PlayerLevel.FromConfig(cfg);

                // 只在一局的开头/结尾打日志：这段每句评论都要拼，别刷屏。
                if (scene.Type is "start" or "finish")
                {
                    string log = PlayerLevel.DescribeForLog(report, self);

                    if (log.Length > 0)
                        SwaetLog.Log($"[水平] {log}");
                }

                string note = PlayerLevel.DescribeForComment(report, self, scene.Acc, scene.Miss,
                                                            (int)Math.Round(scene.Combo), scene.OnResults);

                // ★ 2026-12-12：他这轮热没热开（只影响说话分寸；还没热开时不许拿水平压他）
                string warm = SwaetWarmup.DescribeForPrompt();

                return warm.Length > 0 ? note + "\n" + warm : note;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "算水平提示失败（已忽略）");
                return "";
            }
        }

        /// <summary>
        /// 给聊天用：**现在正在打的这张图**的难度报告 —— 手里那份不是这张图的就返回 null
        /// （同 <see cref="SwaetIdle.CurrentDifficulty"/>：宁可她答「不知道」，也不许拿别的图的数顶）。
        /// </summary>
        public MapDifficultyReport? CurrentDifficulty
        {
            get
            {
                var r = report;

                if (r == null || beatmapInfo == null)
                    return null;

                string key = MapDifficulty.KeyOf(beatmapInfo);

                if (key.Length == 0 || r.Key.Length == 0 || r.Key != key)
                    return null;

                return r;
            }
        }

        /// <summary>现在正在打的谱面指纹（给聊天核对报告用）。</summary>
        public string CurrentMapKey => beatmapInfo == null ? "" : MapDifficulty.KeyOf(beatmapInfo);

        /// <summary>现在正在打的谱面名（给她"没算出来"时说明是哪张图）。</summary>
        public string CurrentMapName => MapDifficulty.NameOf(beatmapInfo);

        private string describeBeatmap()
        {
            if (beatmapInfo == null)
                return "(未知谱面)";

            return $"{beatmapInfo.Metadata?.Artist} - {beatmapInfo.Metadata?.Title} [{beatmapInfo.DifficultyName}] {beatmapInfo.StarRating:F2}星";
        }

        private void readBeatmapInfo(object target)
        {
            beatmapInfo = null;
            beatmapBpm = 0;
            beatmapKeys = 0;

            try
            {
                object? raw = GetMemberRaw(target, "Beatmap");
                object? value = unwrapBindable(raw);

                switch (value)
                {
                    case IBeatmap b:
                        beatmapInfo = b.BeatmapInfo;
                        beatmapBpm = b.BeatmapInfo.BPM;
                        beatmapKeys = b.Difficulty.CircleSize;
                        break;

                    case WorkingBeatmap w:
                    {
                        IBeatmapInfo? info = w.BeatmapInfo;
                        if (info == null)
                        {
                            try { info = w.Beatmap?.BeatmapInfo; } catch { }
                        }

                        if (info != null)
                        {
                            beatmapInfo = info;
                            beatmapBpm = info.BPM;
                            try { beatmapKeys = w.Beatmap?.Difficulty?.CircleSize ?? 0; } catch { }
                            SwaetLog.Log($"谱面信息已读取：{describeBeatmap()} BPM {beatmapBpm:F0} 键位 {beatmapKeys:F0}K");
                        }

                        break;
                    }

                    case IBeatmapInfo i:
                        beatmapInfo = i;
                        beatmapBpm = i.BPM;
                        break;
                }

                // 读不到就把每一层实际拿到了什么打进日志（每局只打一次，别刷屏）
                if (beatmapInfo == null && !beatmapDiagLogged)
                {
                    beatmapDiagLogged = true;
                    SwaetLog.Warn($"[诊断] 没读到谱面信息：Beatmap 成员={(raw == null ? "null" : raw.GetType().FullName)}" +
                                  $" → 解包后={(value == null ? "null" : value.GetType().FullName)}");
                }
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "读取谱面信息失败");
            }
        }

        /// <summary>
        /// 兜底：从**游戏全局**的 Beatmap 绑定里读当前谱面。
        ///
        /// <c>Player.Beatmap</c> 万一又因为版本变化读不到，这里还能救回来 ——
        /// 全局 Beatmap 是 lazer 一直维护着的「当前选中谱面」。
        /// </summary>
        private void readBeatmapInfoFromGame()
        {
            try
            {
                object? raw = GetMemberRaw(game, "Beatmap");
                object? value = unwrapBindable(raw);

                if (value is WorkingBeatmap w && w.BeatmapInfo != null)
                {
                    beatmapInfo = w.BeatmapInfo;
                    beatmapBpm = w.BeatmapInfo.BPM;

                    try
                    {
                        beatmapKeys = w.Beatmap?.Difficulty?.CircleSize ?? 0;
                    }
                    catch
                    {
                        // 忽略
                    }

                    SwaetLog.Log($"[兜底] 从游戏全局读到谱面：{describeBeatmap()} BPM {beatmapBpm:F0} 键位 {beatmapKeys:F0}K");
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "从游戏全局读谱面失败（已忽略）");
            }
        }

        /// <summary>
        /// 启动时把「游戏全局 Beatmap 到底是什么类型、能不能解开」打进日志。
        /// 这既是排查手段，也是**不需要真打一局**就能验证解包逻辑的真机自检：
        /// 以前 <c>LeasedBindable</c> 就是在这里露馅的。
        /// </summary>
        private void logGameBeatmapDiagnostics()
        {
            try
            {
                object? raw = GetMemberRaw(game, "Beatmap");
                object? value = unwrapBindable(raw);

                string rawName = raw == null ? "null" : raw.GetType().Name;
                string valueName = value == null ? "null" : value.GetType().Name;

                string song = value is WorkingBeatmap w && w.BeatmapInfo != null
                    ? $"{w.BeatmapInfo.Metadata?.Artist} - {w.BeatmapInfo.Metadata?.Title} [{w.BeatmapInfo.DifficultyName}]"
                    : "（还没选图 / 读不到）";

                bool ok = value is WorkingBeatmap;

                SwaetLog.Log($"谱面解包自检：Beatmap={rawName} → 解包后={valueName} → {song}" +
                             (ok ? "  ✓" : "  ✗（解包逻辑有问题）"));
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "谱面解包自检失败（已忽略）");
            }
        }

        /// <summary>
        /// 如果拿到的是 Bindable，就取出它包着的值。
        ///
        /// ⚠️ 这里踩过大坑：<c>Player.Beatmap</c> 在 2026.921 上是
        /// <c>LeasedBindable&lt;WorkingBeatmap&gt;</c>，而原来的判断只认名字以
        /// <c>"Bindable"</c> 开头的类型 —— <c>LeasedBindable</c> 不匹配，直接原样返回，
        /// 于是 switch 一个 case 都命中不了，**谱面信息永远是「未知谱面」**，
        /// 她拿着空场景去评论，自然牛头不对马嘴。
        /// 现在只要类型名里含 "Bindable" 就取 Value，并支持层层解包。
        ///
        /// （internal 是为了让 <c>测试\SwaetTest.exe</c> 能对它做回归测试。）
        /// </summary>
        internal static object? unwrapBindable(object? value)
        {
            for (int i = 0; i < 3 && value != null; i++)
            {
                var type = value.GetType();

                if (!type.Name.Contains("Bindable", StringComparison.Ordinal))
                    break;

                try
                {
                    object? inner = type.GetProperty("Value")?.GetValue(value);

                    if (inner == null || ReferenceEquals(inner, value))
                        break;

                    value = inner;
                }
                catch
                {
                    return null;
                }
            }

            return value;
        }

        // ==================== 反射读取 protected 成员 ====================

        private static T? GetMember<T>(object target, string name) where T : class
            => GetMemberRaw(target, name) as T;

        /// <summary>
        /// 给别的模块用的**反射读成员**（和上面同一条路：先属性后字段、公开/非公开都试）。
        ///
        /// 为什么需要：lazer 有些东西是 <c>protected</c> 的（例如 <c>OsuGameBase.BeatmapManager</c>，
        /// 2026-10-03 用 `SwaetTest.exe api member` 侦察确认过）——编译期拿不到，只能反射。
        /// 推荐图那条路要用它去读**他自己的谱库**（见 <see cref="MapLibrary"/>）。
        /// </summary>
        public static object? ReadMember(object? target, string name)
            => target == null ? null : GetMemberRaw(target, name);

        private static object? GetMemberRaw(object target, string name)
        {
            try
            {
                Type? t = target.GetType();
                while (t != null)
                {
                    var p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (p != null)
                        return p.GetValue(target);

                    var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (f != null)
                        return f.GetValue(target);

                    t = t.BaseType;
                }
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, $"反射读取 {name} 失败");
            }

            return null;
        }
    }
}