using System;
using System.Collections.Generic;
using System.Linq;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// 心情「为什么」+ 变化速度的测试。
    /// 单独一个文件，避免和 TestMain 里的大段测试互相冲突。
    ///
    /// 对应用户 2026-12-12 第 3 条：
    ///   ① 她要知道自己为什么是这个心情（原因 + Describe 里的「因为…」）；
    ///   ② 心情要比较容易改变（4 分钟半衰期、幅度变大、反向抑制），但不能随机跳。
    /// 全部是**纯本地**断言：不联网、不用真模型。
    /// </summary>
    internal static class MoodTests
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

        /// <summary>一串话里有没有数字（她给她自己看的心情指引里**一个数字都不许有**）。</summary>
        private static bool HasDigit(string text) => text.Any(char.IsDigit);

        /// <summary>取出「…」里引用他的那一段（没有引号就返回空串）。</summary>
        private static string QuotedIn(string text)
        {
            int open = text.IndexOf('「');
            int close = text.IndexOf('」');

            return open >= 0 && close > open ? text.Substring(open + 1, close - open - 1) : "";
        }

        public static (int Pass, int Fail) Run()
        {
            pass = 0;
            fail = 0;

            // ==================== A. 归因：她得知道自己为什么是这个心情 ====================

            SwaetMood.Reset();
            SwaetMood.ApplyUserText("别烦我");

            string annoyedWhy = SwaetMood.ReasonOf("annoyed") ?? "";
            string moodBlock = SwaetMood.Describe();

            Check("心情归因：他一凶，她记下的原因是「他刚说「别烦我」」",
                  annoyedWhy == "他刚说「别烦我」",
                  annoyedWhy);

            Check("心情归因：Describe 里带「因为…」和「为什么」，而且一个数字都没有",
                  moodBlock.Contains("因为")
                  && moodBlock.Contains("为什么")
                  && moodBlock.Contains("别烦我")
                  && !HasDigit(moodBlock),
                  moodBlock.Split('\n')[0]);

            // 原因最多 3 条，新的在前
            SwaetMood.Reset();
            SwaetMood.Bump("happy", 0.30, "他这把全连了");
            SwaetMood.Bump("happy", 0.20, "他夸你了");
            SwaetMood.Bump("happy", 0.20, "他说想你");
            SwaetMood.Bump("happy", 0.20, "他牵着你的手");

            var happyReasons = SwaetMood.ReasonsOf("happy");

            Check("原因最多留 3 条，新的排在最前面",
                  happyReasons.Count == 3
                  && happyReasons[0] == "他牵着你的手"
                  && !happyReasons.Contains("他这把全连了"),
                  string.Join(" / ", happyReasons));

            // 同一个原因重复出现 → 叠强度（不是堆三条一样的）
            SwaetMood.Reset();
            SwaetMood.ApplyEvent("miss");
            SwaetMood.ApplyEvent("miss");
            SwaetMood.ApplyEvent("miss");
            var missReasons = SwaetMood.ReasonsOf("worried");

            Check("同一件事反复发生 → 只留一条原因（强度叠加，不刷屏）",
                  missReasons.Count == 1 && missReasons[0] == "他又漏了",
                  $"worried={SwaetMood.ScoreOf("worried"):F2} 原因数={missReasons.Count}：{string.Join(" / ", missReasons)}");

            // ==================== B. 容易改变：抚摸分部位 ====================

            // 同一个部位（腰），关系浅是「被冒犯」，关系深是「心动」
            SwaetMind.SetFavor(120);
            SwaetMood.Reset();
            SwaetMood.ApplyEvent("pet", part: "腰");
            var waistShallow = SwaetMood.Dominant();
            string waistShallowWhy = SwaetMood.ReasonOf("annoyed") ?? "";

            SwaetMind.SetFavor(900);
            SwaetMood.Reset();
            SwaetMood.ApplyEvent("pet", part: "腰");
            var waistClose = SwaetMood.Dominant();
            string waistCloseWhy = SwaetMood.ReasonOf("happy") ?? "";

            SwaetMood.Reset();
            SwaetMood.ApplyEvent("headpat");
            var headpatMood = SwaetMood.Dominant();

            SwaetMood.Reset();
            SwaetMood.ApplyEvent("pet", part: "肩膀");
            var shoulderMood = SwaetMood.Dominant();

            Check("抚摸分部位：头 → 害羞、肩膀 → 平静、浅好感的腰 → 不悦、深好感的腰 → 开心",
                  headpatMood.Kind == "shy"
                  && shoulderMood.Kind == "calm"
                  && waistShallow.Kind == "annoyed"
                  && waistClose.Kind == "happy",
                  $"头={headpatMood.Name} 肩={shoulderMood.Name} "
                  + $"腰(浅)={waistShallow.Name}·{waistShallowWhy} 腰(深)={waistClose.Name}·{waistCloseWhy}");

            Check("被摸的原因按部位写清楚（「不让碰的腰」/「摸你的腰，你没躲」）",
                  waistShallowWhy == "他碰了你不让碰的腰"
                  && waistCloseWhy == "他摸你的腰，你没躲",
                  $"{waistShallowWhy} ｜ {waistCloseWhy}");

            // 明确拒绝：不高兴 + 低落，不是「有点害羞」
            SwaetMood.Reset();
            SwaetMood.ApplyEvent("pet_refuse", part: "大腿");

            Check("被拒绝的抚摸 → 不悦 + 低落（原因说明她为什么翻脸）",
                  SwaetMood.ScoreOf("annoyed") >= 0.35
                  && SwaetMood.ScoreOf("down") >= 0.25
                  && (SwaetMood.ReasonOf("annoyed") ?? "").Contains("不想被碰"),
                  $"annoyed={SwaetMood.ScoreOf("annoyed"):F2} down={SwaetMood.ScoreOf("down"):F2} "
                  + $"原因={SwaetMood.ReasonOf("annoyed")}");

            // ==================== B. 容易改变：对话 / 打图幅度 ====================

            SwaetMood.Reset();
            SwaetMood.ApplyUserText("你真的很可爱");
            double shyOneLine = SwaetMood.ScoreOf("shy");
            string shyCause = SwaetMood.ReasonOf("shy") ?? "";

            Check("心情容易推动：他一句话就能让她明显害羞（但不会一次顶满）",
                  shyOneLine >= 0.5 && shyOneLine < 0.95 && shyCause == "他夸你了",
                  $"shy={shyOneLine:F2} 原因={shyCause}");

            SwaetMood.Reset();
            SwaetMood.ApplyEvent("finish", acc: 99.8, fullCombo: true);
            double fcHappy = SwaetMood.ScoreOf("happy");
            double fcShy = SwaetMood.ScoreOf("shy");

            SwaetMood.Reset();
            SwaetMood.ApplyEvent("finish", acc: 85, miss: 12);
            double badWorried = SwaetMood.ScoreOf("worried");
            double badDown = SwaetMood.ScoreOf("down");

            Check("打图结算起伏更大：全连明显开心 + 一点害羞；打得糟明显担心 + 低落",
                  fcHappy >= 0.5 && fcShy >= 0.2 && badWorried >= 0.25 && badDown >= 0.2,
                  $"全连 happy={fcHappy:F2} shy={fcShy:F2}；打砸 worried={badWorried:F2} down={badDown:F2}");

            // acc 为 0（一个键都没判定的假数据）不许让她难过
            SwaetMood.Reset();
            SwaetMood.ApplyEvent("finish", acc: 0);

            Check("结算 acc 为 0（假数据）不会把她推成担心/低落",
                  SwaetMood.ScoreOf("worried") < 0.05 && SwaetMood.ScoreOf("down") < 0.05,
                  $"worried={SwaetMood.ScoreOf("worried"):F2} down={SwaetMood.ScoreOf("down"):F2}");

            // 道歉 / 想她 / 敷衍 / 再见 这几类明确信号各自能推动心情，而且都带原因
            SwaetMood.Reset();
            SwaetMood.Bump("annoyed", 0.8);
            SwaetMood.ApplyUserText("对不起，是我不好");
            double annoyedAfterSorry = SwaetMood.ScoreOf("annoyed");
            string sorryCause = SwaetMood.ReasonOf("calm") ?? "";

            SwaetMood.Reset();
            SwaetMood.ApplyUserText("我想你了");
            double eagerMissing = SwaetMood.ScoreOf("eager");
            string missingCause = SwaetMood.ReasonOf("eager") ?? "";

            SwaetMood.Reset();
            SwaetMood.ApplyUserText("嗯");
            double annoyedPerfunctory = SwaetMood.ScoreOf("annoyed");
            string perfunctoryCause = SwaetMood.ReasonOf("annoyed") ?? "";

            SwaetMood.Reset();
            SwaetMood.ApplyUserText("我先走了，晚安");
            double downGoodbye = SwaetMood.ScoreOf("down");
            string goodbyeCause = SwaetMood.ReasonOf("down") ?? "";

            Check("几类明确信号：道歉压火、说想你 → 亲近、敷衍「嗯」→ 不悦、说走了 → 舍不得",
                  annoyedAfterSorry < 0.2
                  && sorryCause == "他跟你道歉了"
                  && eagerMissing >= 0.4 && missingCause == "他说想你"
                  && annoyedPerfunctory >= 0.2 && perfunctoryCause.Contains("敷衍")
                  && downGoodbye >= 0.2 && goodbyeCause == "他说要走了",
                  $"道歉后恼火={annoyedAfterSorry:F2}（{sorryCause}）；想你 eager={eagerMissing:F2}（{missingCause}）；"
                  + $"敷衍 annoyed={annoyedPerfunctory:F2}（{perfunctoryCause}）；走了 down={downGoodbye:F2}（{goodbyeCause}）");

            // ==================== B. 反向抑制：正面事件把「恼火」压下去 ====================

            SwaetMood.Reset();
            SwaetMood.Bump("annoyed", 0.85);
            double annoyedBefore = SwaetMood.ScoreOf("annoyed");
            double strictBefore = SwaetMood.Strictness();

            SwaetMood.ApplyEvent("finish", acc: 99.8, fullCombo: true);
            double annoyedAfterFc = SwaetMood.ScoreOf("annoyed");
            double happyAfterFc = SwaetMood.ScoreOf("happy");
            double strictAfterFc = SwaetMood.Strictness();

            Check("反向抑制：他这把全连会把原来的恼火压下去（不是只加开心分）",
                  annoyedAfterFc < annoyedBefore - 0.15
                  && happyAfterFc >= 0.5
                  && strictAfterFc < strictBefore - 0.2,
                  $"恼火 {annoyedBefore:F2} → {annoyedAfterFc:F2}（开心 {happyAfterFc:F2}），"
                  + $"尺度 {strictBefore:F2} → {strictAfterFc:F2}");

            SwaetMood.ApplyUserText("对不起，是我不好");
            double strictAfterSorry = SwaetMood.Strictness();
            var happyReasonsAfterSorry = SwaetMood.ReasonsOf("happy");

            Check("反向抑制：他一道歉，那股火直接退掉、尺度从严变宽（原因里写明是道歉）",
                  strictAfterSorry < strictAfterFc - 0.2
                  && SwaetMood.ScoreOf("annoyed") < 0.2
                  && happyReasonsAfterSorry.Contains("他跟你道歉了"),
                  $"尺度 {strictAfterFc:F2} → {strictAfterSorry:F2}，"
                  + $"恼火 {SwaetMood.ScoreOf("annoyed"):F2}，开心原因={string.Join(" / ", happyReasonsAfterSorry)}");

            // ==================== B. 回落：半衰期 4 分钟，原因一起过期 ====================

            Check("半衰期改成 4 分钟（用户 2026-12-12 第 3 条）",
                  Math.Abs(SwaetMood.HalfLifeMs - 240_000) < 1e-9,
                  $"{SwaetMood.HalfLifeMs:F0} 毫秒");

            SwaetMood.Reset();
            SwaetMood.Bump("happy", 0.8, "他这把全连了");
            double beforeDecay = SwaetMood.ScoreOf("happy");
            SwaetMood.DebugAdvance(SwaetMood.HalfLifeMs);
            SwaetMood.Decay();
            double afterFourMin = SwaetMood.ScoreOf("happy");
            string fourMinCause = SwaetMood.ReasonOf("happy") ?? "";

            SwaetMood.DebugAdvance(SwaetMood.ReasonTtlMs);
            SwaetMood.Decay();
            double afterLong = SwaetMood.ScoreOf("happy");
            string longCause = SwaetMood.ReasonOf("happy") ?? "";

            Check("4 分钟掉一半、二十分钟后连原因一起清掉（不留一件早就过去的事解释心情）",
                  afterFourMin > beforeDecay * 0.45 && afterFourMin < beforeDecay * 0.55
                  && fourMinCause == "他这把全连了"
                  && afterLong < 0.05 && longCause.Length == 0,
                  $"{beforeDecay:F2} → {afterFourMin:F2}（原因还在：{fourMinCause}）"
                  + $" → {afterLong:F2}（原因：{(longCause.Length == 0 ? "已清" : longCause)}）");

            // ==================== C. 拒绝评价：仍然很难触发（固定 roll，不随机） ====================

            SwaetMood.Reset();
            SwaetMood.Bump("annoyed", 0.85);
            bool refuseOnlyAngry = SwaetMood.WouldRefuse(0.01, out string whyOnlyAngry);

            SwaetMood.Bump("down", 0.50);
            bool refuseHit = SwaetMood.WouldRefuse(0.05, out string whyHit);
            bool refuseBoundaryLow = SwaetMood.WouldRefuse(0.119, out _);
            bool refuseBoundaryHigh = SwaetMood.WouldRefuse(0.12, out _);
            bool refuseMiss = SwaetMood.WouldRefuse(0.30, out string whyMiss);

            SwaetMood.Roll = () => 0.02;
            bool firstRefuse = SwaetMood.TryRefuse(out string whyFirst);
            bool secondRefuse = SwaetMood.TryRefuse(out string whySecond);
            SwaetMood.UseDefaultRoll();

            Check("拒绝评价：只有恼火高还不够（低落/疲惫也得高）",
                  !refuseOnlyAngry,
                  whyOnlyAngry);

            Check("拒绝评价：恼火很高 + 低落也高时，仍然只有 12% 才中（掷到 0.12 就不中）",
                  refuseHit && refuseBoundaryLow && !refuseBoundaryHigh && !refuseMiss,
                  whyHit + " ｜ " + whyMiss);

            Check("拒绝评价：30 分钟冷却（第二次一定不拒，哪怕掷到 0.02）",
                  firstRefuse && !secondRefuse,
                  whyFirst + " ｜ " + whySecond);

            SwaetMood.Reset();

            // ==================== A. 读档：分数还高但原因没了 → 补一句诚实的模糊原因 ====================

            SwaetMood.Restore(new Dictionary<string, double> { ["happy"] = 0.8 }, 0);
            string restoredCause = SwaetMood.ReasonOf("happy") ?? "";
            string restoredBlock = SwaetMood.Describe();

            Check("读档后分数还高、但原因早没了 → 补「这股情绪是之前留下来的」（不许当场编一个事）",
                  restoredCause.Contains("之前留下来的")
                  && restoredBlock.Contains("因为")
                  && !HasDigit(restoredBlock),
                  restoredCause);

            SwaetMood.Reset();

            // ==================== 原因引用他的话：最多 12 个字 ====================

            SwaetMood.Reset();
            SwaetMood.ApplyUserText("我今天真的被那个同学气死了，他一直在背后说我坏话，烦死了");

            string longWhy = SwaetMood.ReasonOf("worried") ?? "";
            string longQuote = QuotedIn(longWhy);

            Check("原因引用他的话最多 12 个字（长句不会整句塞进 prompt）",
                  longQuote.Length > 0 && longQuote.Length <= 12 && !longWhy.Contains("背后说我坏话"),
                  $"{longWhy}（引用了 {longQuote.Length} 字）");

            // ==================== 平静不能抢走主导 ====================
            // 用户第 3 条的直觉检查：他刚夸完她，胶囊应该变「害羞 / 脸红」，不能还是「从容」。
            SwaetMood.Reset();
            SwaetMood.ApplyUserText("谢谢你，你真好");

            var (praiseKind, praiseName, _) = SwaetMood.Dominant();
            string praiseBlock = SwaetMood.Describe();

            Check("平静不抢主导：他夸一句 → 主导变成害羞（胶囊是两字心情，不是「从容」）",
                  praiseKind == "shy" && praiseName.Length == 2
                  && praiseName != "从容" && !praiseBlock.Contains("平静"),
                  $"主导={praiseName}（{praiseKind}）；心情块={praiseBlock.Split('\n')[0]}");

            SwaetMood.Reset();

            for (int i = 0; i < 12; i++)
                SwaetMood.ApplyUserText("今天天气不错");

            Check("平静封顶：聊再多也只是「平静」，不会堆成「从容 / 安宁」",
                  SwaetMood.ScoreOf("calm") <= SwaetMood.CalmCap + 1e-9
                  && SwaetMood.NameOf("calm", SwaetMood.ScoreOf("calm")) == "平静",
                  $"calm={SwaetMood.ScoreOf("calm"):F2} → {SwaetMood.NameOf("calm", SwaetMood.ScoreOf("calm"))}");

            SwaetMood.Reset();
            SwaetMood.UseDefaultRoll();

            return (pass, fail);
        }
    }
}
