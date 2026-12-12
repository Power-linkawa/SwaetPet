using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// 定期思考整理（SwaetReflect）的测试。
    /// 单独一个文件，避免和 TestMain 里的大段测试互相冲突。
    ///
    /// 全部**不联网、不启动游戏**：触发判断喂 ReflectContext（假时钟 / 假前后台），
    /// 解析和闸门都是纯函数，落地那一步用 <see cref="SwaetReflect.Apply"/> 直接调。
    /// </summary>
    internal static class ReflectTests
    {
        private static int pass;
        private static int fail;

        private static void Check(string name, bool ok, string detail = "")
        {
            Console.WriteLine($"{(ok ? "  [OK]  " : "  [FAIL]")} {name}{(detail.Length > 0 ? "  -> " + detail : "")}");

            if (ok)
                pass++;
            else
                fail++;
        }

        public static (int Pass, int Fail) Run()
        {
            pass = 0;
            fail = 0;

            Console.WriteLine();
            Console.WriteLine("[整理] 定期思考整理（SwaetReflect）");

            SwaetReflect.ResetForTests();

            long now = SwaetReflect.NowMs();
            var cfg = new SwaetConfig();

            RunParseTests(now);
            RunThoughtGateTests(now);
            RunDailyCapTests(now, cfg);
            RunTriggerTests(now, cfg);
            RunSkipTests(now, cfg);
            RunCandidateTests(now);
            RunApplyTests(now);
            RunPromptTests(now);
            RunMaterialTests(now);
            RunPersistTests(now);
            RunConfigTests();

            SwaetReflect.ResetForTests();
            return (pass, fail);
        }

        // ==================== 工具 ====================

        private static ReflectContext Ctx(long now, bool background = false) => new()
        {
            NowMs = now,
            InBackground = background,
            HasApiKey = true,
        };

        /// <summary>造一份「上次整理在 sinceReflectMs 之前」的状态并装上。</summary>
        private static ReflectState State(long now, long sinceReflectMs, long quietMs = 0,
                                          int finish = 0, int chat = 0, int pet = 0, int pattern = 0)
        {
            int day = SwaetReflect.DayOf(now);

            var state = new ReflectState
            {
                LastReflectAtMs = now - sinceReflectMs,
                FgDay = day,
                BgDay = day,
                FinishSince = finish,
                ChatSince = chat,
                PetSince = pet,
                PatternSince = pattern,
                LastMaterialAtMs = now - quietMs,
            };

            SwaetReflect.Adopt(state, ready: true);
            return state;
        }

        // ==================== ① 解析 ====================

        private static void RunParseTests(long now)
        {
            var r = SwaetReflect.Parse(
                "[mood] happy +0.12 | 他把三星图当四星打，尾段还能连上\n"
                + "[think] 他刚才那句「别再提醒我」其实是跟自己较劲\n"
                + "[memory] 他连打三张五星图，第三张才收");

            Check("解析：正常三行 → 心情 / 念头 / 记忆都拿到",
                  r.HasMood && r.MoodKind == "happy" && Math.Abs(r.MoodDelta - 0.12) < 1e-9
                  && r.MoodReason.Length > 0 && r.Thought.Contains("别再提醒我")
                  && r.Memory.Contains("三张五星图"),
                  $"mood={r.MoodKind} {r.MoodDelta:F2} / think={r.Thought} / memory={r.Memory}");

            var missing = SwaetReflect.Parse("[think] 他今晚一句话都没说，只在选歌界面停着");

            Check("解析：缺行 → 只有念头，不算改心情",
                  !missing.HasMood && missing.MoodKind.Length == 0
                  && missing.Thought.Length > 0 && missing.Memory.Length == 0,
                  $"HasMood={missing.HasMood} / thought={missing.Thought}");

            var bad = SwaetReflect.Parse("[mood] 无所谓 +0.10 | 他随便打了一把");

            Check("解析：心情名不在 Kinds 里 → 整行作废（不改心情）",
                  !bad.HasMood && bad.MoodKind.Length == 0, $"kind=「{bad.MoodKind}」");

            var over = SwaetReflect.Parse("[mood] annoyed -0.90 | 他连着 miss 了一整段");

            Check("解析：delta 超范围被夹到 ±0.2",
                  over.HasMood && over.MoodKind == "annoyed" && Math.Abs(over.MoodDelta + 0.2) < 1e-9,
                  $"{over.MoodDelta:F2}");

            var noReason = SwaetReflect.Parse("[mood] happy +0.12 |");

            Check("解析：没写原因 → 不改心情（说不出为什么就别改）",
                  !noReason.HasMood, $"HasMood={noReason.HasMood}");

            var cn = SwaetReflect.Parse("[mood] 开心 +0.08 | 他把最后一段连回来了");

            Check("解析：中文心情名也认（反查 Kinds，不新增心情）",
                  cn.HasMood && cn.MoodKind == "happy", $"kind=「{cn.MoodKind}」");

            Check("解析：全角括号也认（模型偶尔会写成【think】）",
                  SwaetReflect.Parse("【think】他今晚把那张图翻来覆去选了三遍").Thought.Contains("选了三遍"));

            Check("解析：空输入不会炸",
                  SwaetReflect.Parse("").IsEmpty && SwaetReflect.Parse(null).IsEmpty);
        }

        // ==================== ② 念头闸门 ====================

        private static void RunThoughtGateTests(long now)
        {
            SwaetReflect.Adopt(new ReflectState
            {
                RecentThoughts = new List<string> { "他把那张图的尾杀拆开重新打了三遍" },
            }, ready: true);

            Check("念头：套话被拒（「他是我最重要的人」）",
                  !SwaetReflect.AcceptThought("他是我最重要的人", out string why1), why1);

            Check("念头：短于 8 字被拒",
                  !SwaetReflect.AcceptThought("他按到第四段", out string why2) && why2.Contains("太短"), why2);

            Check("念头：长于 48 字被拒",
                  !SwaetReflect.AcceptThought(new string('他', 49), out string why3) && why3.Contains("太长"), why3);

            Check("念头：跟最近想过的太像被拒（二元组 Jaccard ≥0.70）",
                  !SwaetReflect.AcceptThought("他把那张图的尾杀拆开重新打了三遍了", out string why4)
                  && why4.Contains("太像"), why4);

            Check("念头：换句话但一样的意思也被拒",
                  !SwaetReflect.AcceptThought("他把那张图的尾杀拆开重新打了四遍", out string why5)
                  && why5.Contains("太像"), why5);

            Check("念头：新角度 + 具体 → 收下",
                  SwaetReflect.AcceptThought("他按到第四段时手指开始跟不上", out string why6), why6);

            Check("念头：相似度算法本身可验（同一句 1.00，两句无关 0.00 附近）",
                  Math.Abs(SwaetReflect.Similarity("他连打三张五星图", "他连打三张五星图") - 1.0) < 1e-9
                  && SwaetReflect.Similarity("他连打三张五星图", "窗外在下雨") < 0.1,
                  $"{SwaetReflect.Similarity("他连打三张五星图", "窗外在下雨"):F2}");

            SwaetReflect.Adopt(new ReflectState(), ready: true);
        }

        // ==================== ③④ 每日上限 ====================

        private static void RunDailyCapTests(long now, SwaetConfig cfg)
        {
            // ---- 后台：同一自然日第 3 次被拒（上限 2）----
            var bg = State(now, 200_000, finish: 3);
            bg.BgCount = 2;

            bool bgThird = SwaetReflect.ShouldRun(bg, cfg, Ctx(now, background: true), out string bgWhy);

            Check("后台：同一自然日第 3 次被拒（硬上限 2）",
                  !bgThird && bgWhy.Contains("后台") && cfg.ReflectBackgroundDailyCap == 2, bgWhy);

            // ---- 后台：第 2 次还能跑 ----
            var bg2 = State(now, 200_000, finish: 3);
            bg2.BgCount = 1;

            Check("后台：当天第 2 次仍然可以跑",
                  SwaetReflect.ShouldRun(bg2, cfg, Ctx(now, background: true), out string bgWhy2), bgWhy2);

            // ---- 跨日重置 ----
            var across = State(now, 200_000, finish: 3);
            across.BgDay = SwaetReflect.DayOf(now) - 1;
            across.BgCount = 2;

            bool acrossOk = SwaetReflect.ShouldRun(across, cfg, Ctx(now, background: true), out string acrossWhy);

            Check("后台：跨自然日计数清零 → 又能跑",
                  acrossOk && across.BgCount == 0 && across.BgDay == SwaetReflect.DayOf(now),
                  $"{acrossWhy} / BgCount={across.BgCount}");

            // ---- 前台：每天 8 次 ----
            var fg8 = State(now, 200_000, finish: 3);
            fg8.FgCount = 8;

            Check("前台：当天第 9 次被拒（上限 8）",
                  !SwaetReflect.ShouldRun(fg8, cfg, Ctx(now), out string fgWhy)
                  && fgWhy.Contains("前台") && cfg.ReflectForegroundDailyCap == 8, fgWhy);

            var fg7 = State(now, 200_000, finish: 3);
            fg7.FgCount = 7;

            Check("前台：当天第 8 次仍然可以跑",
                  SwaetReflect.ShouldRun(fg7, cfg, Ctx(now), out string fgWhy2), fgWhy2);

            // ---- 后台被拒时前台照常（两边上限互不影响）----
            var both = State(now, 200_000, finish: 3);
            both.BgCount = 2;

            Check("后台记满不影响前台（两本账分开记）",
                  SwaetReflect.ShouldRun(both, cfg, Ctx(now), out string bothWhy), bothWhy);
        }

        // ==================== ⑤⑥ 触发条件 ====================

        private static void RunTriggerTests(long now, SwaetConfig cfg)
        {
            // ---- 最小间隔 90 秒 ----
            var gap = State(now, 60_000, finish: 5);

            Check("距上次整理 <90 秒不触发（哪怕刚打完 5 局）",
                  !SwaetReflect.ShouldRun(gap, cfg, Ctx(now), out string gapWhy)
                  && gapWhy.Contains("最小间隔"), gapWhy);

            // ---- ① 打完 2 局 ----
            var finish = State(now, 200_000, finish: 2);

            Check("触发①：上次整理后打完 ≥2 局",
                  SwaetReflect.ShouldRun(finish, cfg, Ctx(now), out string finishWhy)
                  && finishWhy.Contains("局"), finishWhy);

            // ---- ② 真聊 6 句 ----
            var chat = State(now, 200_000, chat: 6);

            Check("触发②：上次整理后真聊 ≥6 句",
                  SwaetReflect.ShouldRun(chat, cfg, Ctx(now), out string chatWhy)
                  && chatWhy.Contains("句"), chatWhy);

            var chat5 = State(now, 200_000, chat: 5);

            Check("触发②：只聊 5 句还不够（别太黏）",
                  !SwaetReflect.ShouldRun(chat5, cfg, Ctx(now), out string chat5Why), chat5Why);

            // ---- ③ 安静 3 分钟 + 有材料 + 距上次 ≥5 分钟 ----
            var quiet = State(now, 400_000, quietMs: 200_000, finish: 1);

            Check("触发③：安静 ≥3 分钟，这期间有 1 局 → 触发",
                  SwaetReflect.ShouldRun(quiet, cfg, Ctx(now), out string quietWhy)
                  && quietWhy.Contains("安静"), quietWhy);

            var quietShort = State(now, 400_000, quietMs: 60_000, finish: 1);

            Check("触发③：只安静了 1 分钟不触发",
                  !SwaetReflect.ShouldRun(quietShort, cfg, Ctx(now), out string quietShortWhy), quietShortWhy);

            var quietFresh = State(now, 120_000, quietMs: 200_000, finish: 1, chat: 0);

            Check("触发③：安静够了但距上次整理只有 2 分钟 → 还不到 5 分钟",
                  !SwaetReflect.ShouldRun(quietFresh, cfg, Ctx(now), out string quietFreshWhy), quietFreshWhy);

            var quietNoMaterial = State(now, 400_000, quietMs: 250_000);

            Check("触发③：安静但一件材料都没有 → 不想",
                  !SwaetReflect.ShouldRun(quietNoMaterial, cfg, Ctx(now), out string qmWhy), qmWhy);

            // ---- ④ 12 分钟陈旧 ----
            var stale = State(now, 13 * 60_000, quietMs: 30_000, chat: 1);

            Check("触发④：距上次整理 ≥12 分钟且这期间有材料",
                  SwaetReflect.ShouldRun(stale, cfg, Ctx(now), out string staleWhy)
                  && staleWhy.Contains("分钟"), staleWhy);

            var staleNoMaterial = State(now, 13 * 60_000, quietMs: 30_000);

            Check("触发④：12 分钟但没材料 → 不想（没东西可想）",
                  !SwaetReflect.ShouldRun(staleNoMaterial, cfg, Ctx(now), out string snmWhy), snmWhy);

            // ---- ⑤ 启动后 ≥3 小时 ----
            var startup = State(now, 4 * 3600_000L, quietMs: 30_000, chat: 1);

            Check("触发⑤：启动后距上次整理 ≥3 小时且有材料",
                  SwaetReflect.ShouldRun(startup, cfg, Ctx(now), out string startupWhy)
                  && startupWhy.Contains("3 小时"), startupWhy);

            // ---- 计数器 ----
            SwaetReflect.Adopt(new ReflectState(), ready: true);
            SwaetReflect.NoteEvent("finish", "[打完] 某图 5.2★ 98.1%");
            SwaetReflect.NoteEvent("finish", "[打完] 另一张 4.8★ 99.0%");
            SwaetReflect.NoteEvent("chat", "他说今天手臂有点酸");
            SwaetReflect.NoteEvent("pet", "[被摸头]");
            SwaetReflect.NoteEvent("miss", "[miss 4] 某图");
            SwaetReflect.NoteEvent("pattern", "[换了个键型段]");

            var counted = SwaetReflect.State;

            Check("计数：finish / chat / pet / pattern 各记各的，miss 不进触发计数",
                  counted.FinishSince == 2 && counted.ChatSince == 1 && counted.PetSince == 1
                  && counted.PatternSince == 1 && SwaetReflect.MaterialCount(counted) == 5
                  && counted.Events.Count == 6,
                  $"finish={counted.FinishSince} chat={counted.ChatSince} pet={counted.PetSince} "
                  + $"pattern={counted.PatternSince} events={counted.Events.Count}");
        }

        // ==================== 跳过条件 ====================

        private static void RunSkipTests(long now, SwaetConfig cfg)
        {
            var ready = State(now, 200_000, finish: 3);

            Check("跳过：设置里关掉了",
                  !SwaetReflect.ShouldRun(ready, new SwaetConfig { ReflectEnabled = false }, Ctx(now), out string w1), w1);

            Check("跳过：没有 API Key",
                  !SwaetReflect.ShouldRun(ready, cfg, new ReflectContext { NowMs = now, HasApiKey = false }, out string w2), w2);

            Check("跳过：她正在说话 / 回话",
                  !SwaetReflect.ShouldRun(ready, cfg, new ReflectContext { NowMs = now, HasApiKey = true, BrainBusy = true }, out string w3), w3);

            Check("跳过：他正在打图",
                  !SwaetReflect.ShouldRun(ready, cfg, new ReflectContext { NowMs = now, HasApiKey = true, InGameplay = true }, out string w4), w4);

            Check("跳过：在编辑器里",
                  !SwaetReflect.ShouldRun(ready, cfg, new ReflectContext { NowMs = now, HasApiKey = true, InEditor = true }, out string w5), w5);

            Check("跳过：刚聊完 20 秒内",
                  !SwaetReflect.ShouldRun(ready, cfg,
                                          new ReflectContext { NowMs = now, HasApiKey = true, LastChatAtMs = now - 5_000 }, out string w6), w6);

            // 还没读到 reflect.json（Ready=false）时一律不想
            SwaetReflect.Adopt(ready, ready: false);
            bool notReady = SwaetReflect.ShouldRun(ready, cfg, Ctx(now), out string w7);
            SwaetReflect.Adopt(ready, ready: true);

            Check("跳过：还没初始化（还没读到 reflect.json）",
                  !notReady && w7.Contains("初始化"), w7);

            // 没有配置 / 没有插件单例时，一次请求都不该发出去（不联网）
            SwaetReflect.ResetForTests();
            Check("没有配置时不发请求（ReflectNow 直接返回 false，不联网）",
                  !SwaetReflect.ReflectNow(force: true).GetAwaiter().GetResult());
        }

        // ==================== ⑦ 候选提升 ====================

        private static void RunCandidateTests(long now)
        {
            SwaetReflect.ResetForTests();

            var promoted = new List<string>();
            SwaetReflect.Promoter = t => promoted.Add(t);

            SwaetReflect.Adopt(new ReflectState { PromotedDay = SwaetReflect.DayOf(now) }, ready: true);

            const string factA = "他把那张图的尾杀拆开重新打了三遍";

            var first = SwaetReflect.AdoptCandidate(factA, now);

            Check("候选：第一次只进候选区，不写长期记忆",
                  first != null && first.Seen == 1 && !first.Promoted && promoted.Count == 0
                  && SwaetReflect.State.Candidates.Count == 1,
                  $"Seen={first?.Seen} Promoted={first?.Promoted} 提升={promoted.Count}");

            // 换句话但说的是同一件事（多一个「了」）→ 相似度远高于 0.65
            var second = SwaetReflect.AdoptCandidate(factA + "了", now + 1000);

            Check("候选：第 2 次（换个说法）→ 提升进长期记忆，并且只算一条候选",
                  second != null && second.Seen == 2 && second.Promoted
                  && promoted.Count == 1 && promoted[0] == factA
                  && SwaetReflect.State.Candidates.Count == 1,
                  $"Seen={second?.Seen} Promoted={second?.Promoted} 提升={string.Join(" / ", promoted)}");

            // 已经提升过的同一条，再来一次不收（Apply 里 AcceptMemory 会挡）
            Check("候选：已经提升过的同一条不再重复收",
                  !SwaetReflect.AcceptMemory(factA + "了", out string dupWhy), dupWhy);

            // 当天第 3 条：一天最多 2 条
            var p2 = SwaetReflect.AdoptCandidate("他今天第一次主动说手臂有点酸", now + 2000);
            SwaetReflect.AdoptCandidate("他今天第一次主动说手臂有点酸", now + 3000);
            var p3 = SwaetReflect.AdoptCandidate("他半夜两点还在挑图，最后一张都没打", now + 4000);
            SwaetReflect.AdoptCandidate("他半夜两点还在挑图，最后一张都没打", now + 5000);

            Check("候选：一天最多提升 2 条（第 3 条只留在候选区）",
                  promoted.Count == 2 && p2 != null && p2.Promoted && p3 != null && !p3.Promoted,
                  $"提升 {promoted.Count} 条 / 第3条 Promoted={p3?.Promoted}");

            // 跨日：第 3 天又能提升
            int tomorrow = SwaetReflect.DayOf(now + 24 * 3600_000L);
            bool crossDay = SwaetReflect.TryPromote("他换了个键型段之后就没再 miss", now + 24 * 3600_000L);

            Check("候选：跨自然日又能提升（PromotedCount 按天清零）",
                  crossDay && SwaetReflect.State.PromotedDay == tomorrow && SwaetReflect.State.PromotedCount == 1,
                  $"day={SwaetReflect.State.PromotedDay} count={SwaetReflect.State.PromotedCount}");

            // 30 条上限：喂 40 件**互不相似**的具体事
            string[] subs =
            {
                "在选歌界面停了两分钟", "把双押段连着过了三遍", "半夜还在挑图", "说手臂有点酸",
                "换了张六星图", "把音量调小了一格", "在结算界面看了很久", "一句话没说就开图了",
            };

            string[] tails =
            {
                "最后只打了一把", "结果没收", "然后就去听歌了", "连着喝了口水",
                "屏幕调暗了", "跟我说了一句晚安", "把耳机摘了", "盯着曲绘看了半天",
            };

            for (int i = 0; i < 40; i++)
                SwaetReflect.AdoptCandidate($"他{subs[i % subs.Length]}，{tails[(i / subs.Length) % tails.Length]}",
                                            now + 6000 + i * 10);

            Check("候选：最多留 30 条（超了先丢已经提升过的）",
                  SwaetReflect.State.Candidates.Count == SwaetReflect.MaxCandidates,
                  $"{SwaetReflect.State.Candidates.Count} 条");

            // 套话 / 「无」过滤
            bool noNone = SwaetReflect.AdoptCandidate("无", now) == null
                          && SwaetReflect.AdoptCandidate("他很重要", now) == null;

            bool noBlandMemory = !SwaetReflect.AcceptMemory("要好好陪他", out string blandWhy);

            Check("候选：「无」和套话都不进候选区", noNone && noBlandMemory, blandWhy);

            SwaetReflect.ResetForTests();
        }

        // ==================== 落地（心情 / 念头 / 候选）====================

        private static void RunApplyTests(long now)
        {
            var moodSnap = SwaetMood.Snapshot();
            long moodAt = SwaetMood.SnapshotAt;
            var mindSnap = SwaetMind.Snapshot();

            try
            {
                SwaetMood.Restore(new Dictionary<string, double>(), Environment.TickCount64);
                SwaetReflect.ResetForTests();
                SwaetReflect.Adopt(new ReflectState { PromotedDay = SwaetReflect.DayOf(now) }, ready: true);

                var result = SwaetReflect.Parse(
                    "[mood] happy +0.12 | 他刚才把那段双押连着两遍都过了\n"
                    + "[think] 他今天没催我说话，反倒有点不习惯\n"
                    + "[memory] 他连着两遍过了那段双押");

                bool landed = SwaetReflect.Apply(result, now);

                Check("落地：心情 / 念头 / 候选三样都进去了",
                      landed
                      && Math.Abs(SwaetMood.ScoreOf("happy") - 0.12) < 1e-6
                      && SwaetMind.State.Thoughts.Contains("他今天没催我说话，反倒有点不习惯")
                      && SwaetReflect.State.Candidates.Count == 1
                      && SwaetReflect.State.LastThought.Contains("不习惯"),
                      $"happy={SwaetMood.ScoreOf("happy"):F2} 念头={SwaetMind.State.Thoughts.Count} "
                      + $"候选={SwaetReflect.State.Candidates.Count}");

                // 全被挡下时不返回 true（这样 LastReflectAtMs 不会被更新）
                var rejected = SwaetReflect.Parse(
                    "[mood] 无所谓 +0.10 | 他随便打了一把\n"
                    + "[think] 他很重要\n"
                    + "[memory] 无");

                Check("落地：内容全被闸门挡下 → 返回 false（不算成功、不动上次整理时间）",
                      !SwaetReflect.Apply(rejected, now) && SwaetReflect.State.Total == 0, SwaetReflect.State.LastSummary);

                Check("念头：AddThought 复用 Remember（去重、最多 3 条）",
                      SwaetMind.State.Thoughts.Count <= 3
                      && SwaetMind.State.Thoughts.Count(t => t == "他今天没催我说话，反倒有点不习惯") == 1,
                      $"{SwaetMind.State.Thoughts.Count} 条");
            }
            finally
            {
                SwaetMind.Restore(mindSnap);
                SwaetMood.Restore(moodSnap, moodAt);
                SwaetReflect.ResetForTests();
            }
        }

        // ==================== ⑧ prompt 里的防模板化 ====================

        private static void RunPromptTests(long now)
        {
            SwaetReflect.Adopt(new ReflectState
            {
                ViewIndex = 0,
                RecentThoughts = new List<string>
                {
                    "他把那张图的尾杀拆开重新打了三遍",
                    "他今晚一句话都没说，只在选歌界面停着",
                },
                LastThought = "他按到第四段时手指开始跟不上",
                Candidates = new List<ReflectCandidate>
                {
                    new() { Text = "他连着两遍过了那段双押" },
                },
            }, ready: true);

            string prompt = SwaetReflect.BuildSystemPrompt();

            Check("prompt：包含本轮视角（第 1 个角度）",
                  prompt.Contains(SwaetReflect.Views[0]), SwaetReflect.Views[0]);

            Check("prompt：带最近想过的念头（要求别跟它们相似）",
                  prompt.Contains("尾杀拆开重新打了三遍") && prompt.Contains("选歌界面停着")
                  && prompt.Contains("不要和"));

            Check("prompt：明确说「不要重复」上次的句式和意象",
                  prompt.Contains("不要重复"));

            Check("prompt：固定三行格式 + 心情名只能用 Kinds",
                  prompt.Contains("[mood]") && prompt.Contains("[think]") && prompt.Contains("[memory]")
                  && prompt.Contains(string.Join(" / ", SwaetMood.Kinds)));

            // 视角轮换：8 个角度转一圈回到第一个
            var state = SwaetReflect.State;
            state.ViewIndex = 0;

            var got = new List<string>();

            for (int i = 0; i < SwaetReflect.Views.Length; i++)
                got.Add(SwaetReflect.PickView());

            Check("prompt：8 个视角轮着来，转一圈回到第一个",
                  got.Distinct().Count() == SwaetReflect.Views.Length && got[0] == SwaetReflect.Views[0]
                  && SwaetReflect.CurrentView() == SwaetReflect.Views[0],
                  string.Join(" / ", got));

            // BuildPromptBlock：≤4 行、含「不一定对」
            string block = SwaetReflect.BuildPromptBlock();
            int lines = block.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;

            Check("system 块：2~4 行「你最近自己琢磨出来的（不一定对）」",
                  block.Contains("不一定对") && lines is >= 2 and <= 4
                  && block.Contains("他连着两遍过了那段双押") && block.Contains("手指开始跟不上"),
                  $"{lines} 行 / {block.Length} 字");

            // 真的挂进 BuildWakeBlock
            var mindSnap = SwaetMind.Snapshot();

            try
            {
                SwaetMind.Reset();
                SwaetMind.AddThought("他今天没催我说话，反倒有点不习惯");
                string wake = SwaetMind.BuildWakeBlock(200);

                Check("system：BuildWakeBlock 里跟在「脑子里刚闪过」后面（没改 SwaetBrain）",
                      wake.Contains("脑子里刚闪过") && wake.Contains("你最近自己琢磨出来的")
                      && wake.IndexOf("你最近自己琢磨出来的", StringComparison.Ordinal)
                         > wake.IndexOf("脑子里刚闪过", StringComparison.Ordinal),
                      $"{wake.Length} 字");
            }
            finally
            {
                SwaetMind.Restore(mindSnap);
            }

            SwaetReflect.ResetForTests();
        }

        // ==================== 素材大小 ====================

        private static void RunMaterialTests(long now)
        {
            var mindSnap = SwaetMind.Snapshot();

            try
            {
                // 上次整理出来过一条念头，而且她脑子里还闪着一件别的事 —— 素材两样都要带上
                SwaetMind.Reset();
                SwaetMind.AddThought("他今晚在选歌界面停了两分钟才开图");
                SwaetReflect.Adopt(new ReflectState { LastThought = "他按到第四段时手指开始跟不上" }, ready: true);

                for (int i = 0; i < 12; i++)
                    SwaetReflect.NoteEvent(i % 3 == 0 ? "finish" : "chat",
                                           "[打完] 某张图 5.20★ 134x 97.12%", now - (12 - i) * 1000);

                var memory = new SwaetMemory();

                for (int i = 0; i < 12; i++)
                {
                    memory.History.Add(new ChatMessage
                    {
                        Role = i % 2 == 0 ? "user" : "assistant",
                        Content = $"这是第 {i} 句话，他说得挺长，还带了点细节和当时的情绪，用来测试截断",
                        Kind = "chat",
                        AtMs = now - (12 - i) * 1000,
                    });
                }

                memory.History.Add(new ChatMessage { Role = "user", Content = "[打完] 某图 5.2★", Kind = "scene", AtMs = now });

                string material = SwaetReflect.BuildMaterial(memory, new SwaetConfig(), now);

                Check("素材：小（<1500 字），不塞全量上下文",
                      material.Length > 0 && material.Length < 1500, $"{material.Length} 字");

                Check("素材：对话标明谁说的、并且最多 6 条",
                      material.Contains("他：") && material.Contains("你：")
                      && material.Split('\n').Count(l => l.StartsWith("他：", StringComparison.Ordinal)) <= 6,
                      $"{material.Split('\n').Count(l => l.Contains("："))} 行带说话人");

                Check("素材：有心情（LogLine）+ 关系 + 最近念头 + 上次整理的念头",
                      material.Contains("她此刻的心情") && material.Contains("好感")
                      && material.Contains("脑子里刚闪过的") && material.Contains("两分钟才开图")
                      && material.Contains("上次整理想出来的") && material.Contains("手指开始跟不上"),
                      $"{material.Length} 字");

                Check("素材：最近发生的事最多 10 条",
                      material.Split('\n').Count(l => l.StartsWith("- ", StringComparison.Ordinal)) <= 10,
                      $"{material.Split('\n').Count(l => l.StartsWith("- ", StringComparison.Ordinal))} 条");

                string prompt = SwaetReflect.BuildSystemPrompt("你自己的身体感觉");

                // 给报告用的实际数字（真机是这个量级）
                Console.WriteLine($"         素材 {material.Length} 字 / 提示 {prompt.Length} 字 → "
                                  + $"合计 {material.Length + prompt.Length} 字");
            }
            finally
            {
                SwaetMind.Restore(mindSnap);
                SwaetReflect.ResetForTests();
            }
        }

        // ==================== 配置兼容 ====================

        private static void RunConfigTests()
        {
            // 老 config.json 里没有 Reflect* 这些字段：JsonSerializer 只覆盖 JSON 里出现过的属性，
            // 其余的留在属性初始化器的默认值上（这里实测一遍，不靠「应该会」）。
            var old = System.Text.Json.JsonSerializer.Deserialize<SwaetConfig>(
                "{\"ApiKey\":\"k\",\"GrowthEnabled\":true,\"Model\":\"deepseek-flash\"}");

            Check("配置：老 config.json 没有新字段 → 自动用默认值",
                  old != null && old.ReflectEnabled && old.ReflectForegroundDailyCap == 8
                  && old.ReflectBackgroundDailyCap == 2 && old.ReflectMinGapSeconds == 90
                  && old.ReflectQuietGapSeconds == 180 && old.ReflectFinishEvery == 2
                  && old.ReflectChatEvery == 6 && old.ReflectStaleMinutes == 12
                  && old.ApiKey == "k",
                  $"后台上限 {old?.ReflectBackgroundDailyCap} / 最小间隔 {old?.ReflectMinGapSeconds} 秒");

            var explicitValue = System.Text.Json.JsonSerializer.Deserialize<SwaetConfig>(
                "{\"ReflectBackgroundDailyCap\":1,\"ReflectEnabled\":false}");

            Check("配置：写进 JSON 的值会覆盖默认（后台可以调成 1 次、可以整个关掉）",
                  explicitValue != null && explicitValue.ReflectBackgroundDailyCap == 1 && !explicitValue.ReflectEnabled);
        }

        // ==================== 存档 ====================

        private static void RunPersistTests(long now)
        {
            string dir = Path.Combine(Path.GetTempPath(), "swaet_reflect_test_" + Guid.NewGuid().ToString("N"));

            try
            {
                Directory.CreateDirectory(dir);
                SwaetReflect.Initialize(dir);

                // 第一次装（没有 reflect.json）：上一次整理时间要记成“现在”，
                // 不能把“从来没有想过”当成“已经 3 小时没想”而在启动时白烧一次请求。
                bool firstDue = SwaetReflect.ShouldRun(SwaetReflect.State, new SwaetConfig(),
                                                       new ReflectContext { NowMs = SwaetReflect.NowMs(), HasApiKey = true },
                                                       out string firstWhy);

                Check("存档：第一次装不把「从没想过」当成 3 小时没想（启动不立刻整理）",
                      SwaetReflect.State.LastReflectAtMs > 0 && !firstDue
                      && (firstWhy.Contains("最小间隔") || firstWhy.Contains("没什么可想的")),
                      firstWhy);

                Check("存档：状态存在自己的 reflect.json（不塞进 memory.json）",
                      SwaetReflect.Ready
                      && SwaetReflect.FilePath.EndsWith("reflect.json", StringComparison.OrdinalIgnoreCase),
                      SwaetReflect.FilePath);

                SwaetReflect.State.BgDay = SwaetReflect.DayOf(now);
                SwaetReflect.State.BgCount = 2;
                SwaetReflect.State.Total = 3;
                SwaetReflect.State.LastThought = "他按到第四段时手指开始跟不上";
                SwaetReflect.State.Candidates.Add(new ReflectCandidate { Text = "他连着两遍过了那段双押", Seen = 1 });
                SwaetReflect.Save();

                SwaetReflect.ResetForTests();
                SwaetReflect.Initialize(dir);

                var loaded = SwaetReflect.State;

                Check("存档：重启后读回来（今天后台 2 次 / 整理过 3 次 / 念头 / 候选都在）",
                      loaded.BgCount == 2 && loaded.BgDay == SwaetReflect.DayOf(now) && loaded.Total == 3
                      && loaded.LastThought.Contains("手指开始跟不上")
                      && loaded.Candidates.Count == 1,
                      $"BgCount={loaded.BgCount} Total={loaded.Total} 候选={loaded.Candidates.Count}");

                // 老规则接着生效：后台当天已经 2 次 → 重启也不给第 3 次。
                // 把「上次整理」放到 200 秒前，先过掉最小间隔，才验得到后台上限。
                loaded.LastReflectAtMs = now - 200_000;

                Check("存档：重启后后台上限照样拦（2 次就是 2 次）",
                      !SwaetReflect.ShouldRun(loaded, new SwaetConfig(),
                                              new ReflectContext { NowMs = now, InBackground = true, HasApiKey = true },
                                              out string why) && why.Contains("后台"), why);
            }
            finally
            {
                try
                {
                    Directory.Delete(dir, true);
                }
                catch
                {
                    // 临时目录删不掉不影响测试结论
                }

                SwaetReflect.ResetForTests();
            }
        }
    }
}
