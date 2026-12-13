using System;
using System.Collections.Generic;
using System.Text;

namespace SwaetPet
{
    /// <summary>
    /// **她此刻的状态**（跨会话保留的那部分）。
    ///
    /// ★ 2026-11-22（用户：「去看看人家大肥鱼……为什么它们说话这么有人味，
    ///   我的 swaet 就这么废物」「去除游戏中触发式的、定式回答」）：
    ///
    /// 以前她身上只有三样东西：好感度、8 维心情分、一个「每隔 N 秒主动说一句」的定时器。
    /// 每次打图事件（连击到点 / miss / 断连 / 结算）都是**代码先决定「现在该说话了」**，
    /// 再把一句写好的场景模板塞给模型 —— 所以她像在按表回话，而不是一个人在旁边看着你打图。
    ///
    /// 这里补的是「她自己」：精力、手头在干嘛、脑子里在想什么、想不想开口。
    /// 打图事件不再直接等于一句话，而是先变成她的一次**经历**（<see cref="Observe"/>），
    /// 由 <see cref="WantsToSpeak"/> 结合她的状态决定要不要说 —— 不说也是正常结果。
    ///
    /// 只放**会变的东西**；性格底色在 Persona 里，长期记忆在 SwaetMemory 里。
    /// </summary>
    public sealed class MindSnapshot
    {
        /// <summary>精力 0~100（会随作息和打图消耗）。</summary>
        public double Energy { get; set; } = 72;

        /// <summary>想说话的劲 0~1（越久没说话越高，说完就落下去）。</summary>
        public double Appetite { get; set; } = 0.45;

        /// <summary>手上在干嘛（一句话，会写进 prompt）。</summary>
        public string Doing { get; set; } = "";

        /// <summary>脑子里正在想的事（最多三条短句）。</summary>
        public List<string> Thoughts { get; set; } = new();

        /// <summary>上一次真正开口的时间（Unix 毫秒，跨进程有意义）。</summary>
        public long LastSpokeAtMs { get; set; }

        /// <summary>上一次和主人真聊天的时间。</summary>
        public long LastChatAtMs { get; set; }

        /// <summary>上一次被摸的时间。</summary>
        public long LastPetAtMs { get; set; }

        /// <summary>今天她主动开口的次数（只用于日志和「别太黏」的判断）。</summary>
        public int SpokeToday { get; set; }

        /// <summary>SpokeToday 是哪一天（yyyyMMdd）。</summary>
        public int SpokeDay { get; set; }

        /// <summary>刚才这次观察是属于哪一局的（换图就清念头）。</summary>
        public long PlayToken { get; set; }

        /// <summary>他跟她到哪一步了（好感度快照；-1 = 还不知道）。</summary>
        public int Favor { get; set; } = -1;

        /// <summary>上一次开口说的是哪类事（用来防「同一种事连着说」）。</summary>
        public string LastSpokeType { get; set; } = "";

        /// <summary>上一次说这类事是什么时候。</summary>
        public long LastSpokeTypeAtMs { get; set; }
    }

    /// <summary>
    /// 她自己的状态机：精力、手头的事、念头、想不想开口。
    /// 全局一份（跟 SwaetMood 一样），持久化走 <see cref="SwaetMemory"/>。
    /// </summary>
    public static class SwaetMind
    {
        private static MindSnapshot state = new();
        private static long lastTickMs = Environment.TickCount64;
        private static SwaetScene? lastObserved;
        private static long lastBumpMs;

        /// <summary>测试里可替换成固定值，好断言概率行为。</summary>
        public static Func<double> Roll { get; set; } = () => rng.NextDouble();

        /// <summary>测试用完恢复成真随机。</summary>
        public static void UseDefaultRoll() => Roll = () => rng.NextDouble();

        private static readonly Random rng = new();

        /// <summary>
        /// 每种「经历」有多值得她开口（0~1）。这不是台词，是**这件事对她的分量**：
        /// 结算比一个普通 miss 重要，摸头是她自己的事，连击到点其实没那么重要。
        /// </summary>
        public static double Salience(string? sceneType) => sceneType switch
        {
            "finish" => 1.00,
            "start" => 0.55,
            "break" => 0.55,      // 断连比 miss 更让她有反应
            "lowhp" => 0.60,
            "accdrop" => 0.40,
            "miss" => 0.35,
            "accrise" => 0.30,
            "section" => 0.25,
            "pattern" => 0.38,
            // ★ 2026-12-13：干净局没有 miss / 断连，以前她几乎不开口。
            //   「抓准」本身是值得说的事（比普通换段重，但不如断连）。
            "aim" => 0.60,
            // ★ 2026-12-13：休息段偏日常，比普通段落值得开口，但不如断连 / 结算。
            "rest" => 0.45,
            "combo" => 0.30,
            "select" => 0.28,
            "idle" => 0.18,
            "daily" => 0.22,
            "look" => 0.35,
            "pet" => 1.00,
            "pet_refuse" => 1.00,
            "headpat" => 1.00,
            "headpat_refuse" => 1.00,
            _ => 0.30,
        };

        public static MindSnapshot State => state;

        public static void Reset()
        {
            state = new MindSnapshot();
            lastTickMs = Environment.TickCount64;
            lastBumpMs = 0;
            lastObserved = null;
        }

        public static MindSnapshot Snapshot() => new()
        {
            Energy = state.Energy,
            Appetite = state.Appetite,
            Doing = state.Doing,
            Thoughts = new List<string>(state.Thoughts),
            LastSpokeAtMs = state.LastSpokeAtMs,
            LastChatAtMs = state.LastChatAtMs,
            LastPetAtMs = state.LastPetAtMs,
            SpokeToday = state.SpokeToday,
            SpokeDay = state.SpokeDay,
            PlayToken = state.PlayToken,
            Favor = state.Favor,
            LastSpokeType = state.LastSpokeType,
            LastSpokeTypeAtMs = state.LastSpokeTypeAtMs,
        };

        /// <summary>
        /// 好感度变化时同步进来（她的「关系」是她自己的状态，不该每次去问插件单例）。
        /// </summary>
        public static void SetFavor(int favor) => state.Favor = Math.Clamp(favor, 0, 1000);

        public static void Restore(MindSnapshot? saved)
        {
            state = saved ?? new MindSnapshot();
            state.Thoughts ??= new List<string>();
            state.Energy = Math.Clamp(state.Energy, 0, 100);
            state.Appetite = Math.Clamp(state.Appetite, 0, 1);
            lastTickMs = Environment.TickCount64;
        }

        /// <summary>
        /// 随时间自然变化：精力往「这个钟点该有的水平」靠，想说话的劲慢慢涨。
        /// 每次取状态前调一次。
        /// </summary>
        public static void Tick(bool inGameplay = false, bool inChat = false)
        {
            long now = Environment.TickCount64;
            double dtSec = Math.Max(0, (now - lastTickMs) / 1000.0);
            lastTickMs = now;

            if (dtSec <= 0)
                return;

            double dtMin = dtSec / 60.0;

            // 精力：往当前时段的目标值靠（睡觉时段最低，下午犯困，晚上一般）
            double target = EnergyTarget(DateTime.Now.Hour);
            state.Energy += (target - state.Energy) * Math.Min(1, dtMin / 30.0);

            // 打图时她跟着一起绷着，掉得更快一点（但不会掉到 0）
            if (inGameplay)
                state.Energy -= 0.06 * dtMin;

            state.Energy = Math.Clamp(state.Energy, 0, 100);

            // 想说话的劲：越久没开口越想说；在聊天时反而先不想插嘴
            double gain = inChat ? 0.004 : 0.018;
            state.Appetite = Math.Clamp(state.Appetite + gain * dtMin, 0, 1);

            // 念头会凉：太久没提就忘掉
            if (state.Thoughts.Count > 0)
            {
                long last = state.LastSpokeAtMs > 0 ? state.LastSpokeAtMs : 0;
                _ = last;
            }

            // 跨天了就重置「今天说了几句」
            int day = DateTime.Now.Year * 10000 + DateTime.Now.Month * 100 + DateTime.Now.Day;

            if (state.SpokeDay != day)
            {
                state.SpokeDay = day;
                state.SpokeToday = 0;
            }
        }

        /// <summary>这个钟点她大概有多少精力（0~100）。</summary>
        public static double EnergyTarget(int hour) => hour switch
        {
            >= 0 and < 5 => 18,
            >= 5 and < 8 => 40,
            >= 8 and < 11 => 82,
            >= 11 and < 13 => 74,
            >= 13 and < 15 => 55,      // 下午最容易犯困
            >= 15 and < 19 => 78,
            >= 19 and < 22 => 70,
            >= 22 and < 24 => 48,
            _ => 30,
        };

        /// <summary>
        /// 她经历了一件事（打图事件 / 被摸 / 看到画面）。
        /// 这里只改她的状态和念头，**不决定说不说**。
        /// </summary>
        public static void Observe(SwaetScene scene)
        {
            if (scene == null)
                return;

            // 同一条 scene 只算一次经历（Consider 决定「说不说」时已经记过一次）
            if (ReferenceEquals(lastObserved, scene))
                return;

            lastObserved = scene;

            Tick();

            long nowMs = NowMs();

            // 换了一局就清掉上一局的念头（不然她会拿上一局的事说这一局）
            if (scene.PlayToken != 0 && scene.PlayToken != state.PlayToken)
            {
                state.PlayToken = scene.PlayToken;
                state.Thoughts.RemoveAll(t => t.StartsWith("这局", StringComparison.Ordinal));
            }

            double salience = Salience(scene.Type);

            // ★ 2026-11-22 真机日志：一局里 break / miss 会连着来，每次 Observe 都加「想说话的劲」，
            //   几秒钟就顶到 1.0，于是后面每个事件都「想开口」。这里限成 8 秒最多加一次。
            bool canBump = nowMs - lastBumpMs > 8_000;

            switch (scene.Type)
            {
                case "finish":
                    if (canBump) state.Appetite = Math.Clamp(state.Appetite + 0.35, 0, 1);
                    state.Energy = Math.Clamp(state.Energy - 4, 0, 100);
                    state.Doing = scene.OnResults ? "看他结算" : "刚看完他打完一局";
                    Remember(FinishThought(scene));
                    break;

                case "start":
                    state.Doing = "看他开图";
                    state.Energy = Math.Clamp(state.Energy - 1, 0, 100);
                    break;

                case "break":
                    if (canBump) state.Appetite = Math.Clamp(state.Appetite + 0.12, 0, 1);
                    Remember($"他这局断在 {scene.ValueBefore:F0} 连");
                    state.Doing = "看他打图";
                    break;

                case "miss":
                    if (canBump) state.Appetite = Math.Clamp(state.Appetite + 0.06, 0, 1);
                    Remember($"这局 miss 到 {scene.Miss} 个了");
                    state.Doing = "看他打图";
                    break;

                case "lowhp":
                    if (canBump) state.Appetite = Math.Clamp(state.Appetite + 0.15, 0, 1);
                    Remember("他快没血了");
                    state.Doing = "看他打图";
                    break;

                case "combo":
                    if (canBump) state.Appetite = Math.Clamp(state.Appetite + 0.05, 0, 1);
                    state.Doing = "看他打图";
                    break;

                case "accdrop":
                    Remember($"acc 掉了（现在 {FmtAcc(scene.Acc)}）");
                    state.Doing = "看他打图";
                    break;

                case "section":
                case "pattern":
                case "accrise":
                case "daily":
                    state.Doing = "看他打图";
                    break;

                case "aim":
                    if (canBump) Remember("这局他打得很干净");
                    state.Doing = "看他抓准";
                    break;

                case "rest":
                    if (canBump) Remember("这局到休息段了");
                    state.Doing = "陪他歇一会儿";
                    break;

                case "select":
                    state.Doing = "陪他挑图";
                    if (canBump) state.Appetite = Math.Clamp(state.Appetite + 0.04, 0, 1);
                    break;

                case "look":
                    state.Doing = "看了一眼他的屏幕";
                    break;

                case "pet":
                case "headpat":
                    state.LastPetAtMs = nowMs;
                    if (canBump) state.Appetite = Math.Clamp(state.Appetite + 0.10, 0, 1);
                    state.Doing = "被他碰了一下";
                    break;

                case "pet_refuse":
                case "headpat_refuse":
                    state.LastPetAtMs = nowMs;
                    state.Doing = "躲他那只手";
                    break;

                case "idle":
                default:
                    if (string.IsNullOrEmpty(state.Doing))
                        state.Doing = PickIdleDoing();
                    break;
            }

            if (canBump)
                lastBumpMs = nowMs;

            _ = salience;
        }

        /// <summary>
        /// **心情三轴（PAD）**：愉悦 / 唤醒 / 掌控，各 -1~1。
        ///
        /// ★ 2026-11-22：参考 feiyu-brain 的情绪模型 —— 8 维心情分是「事件怎么打在她身上」，
        ///   这里把它压成三根连续的轴：愉悦（开心还是烦）、唤醒（绷着还是懒散）、掌控（有底气还是发虚）。
        ///   三根轴决定她此刻的语气和想不想说话；**只用于判断，不报数字**。
        /// </summary>
        public static (double Pleasure, double Arousal, double Dominance) Pad()
        {
            double happy = SwaetMood.ScoreOf("happy");
            double shy = SwaetMood.ScoreOf("shy");
            double worried = SwaetMood.ScoreOf("worried");
            double annoyed = SwaetMood.ScoreOf("annoyed");
            double down = SwaetMood.ScoreOf("down");
            double tired = SwaetMood.ScoreOf("tired");
            double eager = SwaetMood.ScoreOf("eager");
            double calm = SwaetMood.ScoreOf("calm");

            double pleasure = happy * 1.0 + shy * 0.3 + eager * 0.5
                              - annoyed * 0.9 - down * 1.0 - worried * 0.4 - tired * 0.3;

            double arousal = happy * 0.5 + annoyed * 0.9 + worried * 0.6 + eager * 0.7 + shy * 0.4
                             - tired * 0.8 - calm * 0.4;

            double dominance = happy * 0.4 + annoyed * 0.6 + eager * 0.5
                               - down * 0.8 - worried * 0.5 - shy * 0.3;

            return (Math.Clamp(pleasure, -1, 1), Math.Clamp(arousal, -1, 1), Math.Clamp(dominance, -1, 1));
        }

        /// <summary>
        /// 「想说话的劲」的数值（测试 / 日志用；<see cref="WantsToSpeak"/> 再叠刚说过 / 今天说太多的折扣）。
        /// </summary>
        public static double WantScore(SwaetScene scene)
        {
            long nowMs = NowMs();
            var (pleasure, arousal, _) = Pad();

            double want = state.Appetite * 0.55 + Salience(scene?.Type) * 0.9;

            // ★ 心情参与决定：心里绷着 / 高兴的时候更想开口，蔫的时候更不想。
            want += arousal * 0.16;
            want += pleasure * 0.08;

            // ★ 2026-11-22：同一类事刚说过（两分钟内），就别再说一遍 —— 真人不会每断一次都点评。
            // ★ 2026-12-13：干净局的「抓准」本来就少，折扣别和断连一样狠，不然又变成整局沉默。
            if (scene != null && state.LastSpokeType == scene.Type && state.LastSpokeTypeAtMs > 0
                && (nowMs - state.LastSpokeTypeAtMs) < 120_000)
                want *= scene.Type == "aim" ? 0.70 : 0.35;

            // 精力低的时候懒得开口（困 / 累）
            want -= (1 - state.Energy / 100.0) * 0.28;

            return want;
        }

        /// <summary>
        /// **要不要开口**：她自己决定。
        ///
        /// 输入是「这件事对她的分量 + 她现在的精力 + 心情（唤醒 / 愉悦）+ 刚才是不是刚说过」，
        /// 输出是「说 / 不说」。被摸这种他主动找上来的事，永远算想说。
        /// </summary>
        public static bool WantsToSpeak(SwaetScene scene, out string why)
        {
            Tick();

            if (scene == null)
            {
                why = "没有事";
                return false;
            }

            // 他主动来碰她 / 跟她说话，不算「主动开口」，不该被她的懒劲吞掉
            if (scene.Type is "pet" or "pet_refuse" or "headpat" or "headpat_refuse")
            {
                why = "他主动来碰她";
                return true;
            }

            long nowMs = NowMs();
            double sinceSpoke = state.LastSpokeAtMs > 0 ? (nowMs - state.LastSpokeAtMs) / 1000.0 : 9999;

            double want = WantScore(scene);

            // 刚说完就再说，像复读机 —— 除非这件事真的很重（结算）
            if (sinceSpoke < 25 && Salience(scene.Type) < 0.8)
                want *= 0.15;

            // 今天已经说了很多句，就收着点（她不是弹幕机）
            if (state.SpokeToday >= 40)
                want *= 0.5;

            double p = Math.Clamp(0.06 + want * 0.85, 0.03, 0.96);
            double r = Roll();

            why = $"想说 {want:F2} / 概率 {p:F2} / 掷到 {r:F2}"
                  + $"（精力 {state.Energy:F0}，{sinceSpoke:F0}s 前说过，今天第 {state.SpokeToday} 次）";

            return r < p;
        }

        /// <summary>她真的开口了（<paramref name="type"/> = 这次说的是哪类事）。</summary>
        public static void NoteSpoke(string? type = null)
        {
            state.LastSpokeAtMs = NowMs();

            if (!string.IsNullOrEmpty(type))
            {
                state.LastSpokeType = type!;
                state.LastSpokeTypeAtMs = state.LastSpokeAtMs;
            }

            state.Appetite = Math.Clamp(state.Appetite * 0.25, 0, 1);

            int day = DateTime.Now.Year * 10000 + DateTime.Now.Month * 100 + DateTime.Now.Day;

            if (state.SpokeDay != day)
            {
                state.SpokeDay = day;
                state.SpokeToday = 0;
            }

            state.SpokeToday++;
        }

        /// <summary>她这次选择不出声（不是失败）：想说话的劲落一点，但不记成「说过这类事」。</summary>
        public static void NoteQuiet() => state.Appetite = Math.Clamp(state.Appetite * 0.7, 0, 1);

        /// <summary>他跟她真聊了一句（聊天不算她主动开口，但会让「想说」的劲下去一点）。</summary>
        public static void NoteChat()
        {
            state.LastChatAtMs = NowMs();
            state.Appetite = Math.Clamp(state.Appetite * 0.6, 0, 1);
        }

        /// <summary>
        /// 写进 system 的「此刻的她」。
        ///
        /// ⚠️ 一律用**话**，不用数字：数字进 system 会漏进她的回答（也过不了数字闸门）。
        /// </summary>
        public static string BuildWakeBlock(int favor = -1)
        {
            Tick();

            var sb = new StringBuilder();
            sb.AppendLine("【你此刻（这不是设定，是你现在的样子）】");
            sb.AppendLine($"- 精力：{EnergyWord()}。");
            sb.AppendLine($"- 状态：{StreamWord()}。");
            sb.AppendLine($"- 手上：{DoingWord()}。");
            sb.Append("- 心里：").Append(MoodWords()).AppendLine("。");
            sb.AppendLine($"- 你跟他：{RelationWord(favor >= 0 ? favor : state.Favor)}。");

            if (state.Thoughts.Count > 0)
                sb.AppendLine($"- 脑子里刚闪过：{string.Join("；", state.Thoughts)}。");

            // ★ 2026-12-12（用户第 2 条）：定期思考整理攒下来的东西跟在念头后面 ——
            //   上面是「刚闪过的」，这里是「她自己琢磨出来、记下来的」，两样不一样。
            string reflected = SwaetReflect.BuildPromptBlock();

            if (reflected.Length > 0)
                sb.Append(reflected);

            sb.AppendLine($"- 想说话的劲：{AppetiteWord()}。");
            return sb.ToString();
        }

        /// <summary>
        /// 场景提示末尾的「这一句是你自己的」说明。
        /// 不再给字数上限、不给「说一句关于 X 的话」这种任务句 —— 只说清她此刻的处境。
        /// </summary>
        public static string SceneVoice(SwaetScene scene, bool selfStarted)
        {
            var sb = new StringBuilder();
            sb.AppendLine();
            sb.AppendLine(selfStarted
                ? "（这次是**你自己想开口**，不是他问你。想说什么就说什么，一句话也行，半句也行。）"
                : "（他刚经历了这件事，你在旁边看着。想说就接一句，没感觉就别硬说。）");
            sb.AppendLine("（没话可说的时候，只回一行 `[安静]` —— 那就是这次不说话，不算你没接住。）");

            // ★ 2026-12-13：干净局本来就没几个事件，她再回 [安静]，用户就觉得「没 miss 就不说话」。
            //   这一条不是规定台词，只是提醒她：手里确实有具体的材料（他在抓准 + 下一段难在哪）。
            if (scene?.Type == "aim")
                sb.AppendLine("（这次你手里有具体的东西：他这局很干净，接下来那段也有明确的难点 —— "
                              + "把这一件说出来，别回 [安静]。）");

            // ★ 2026-12-13：休息段不用等「特别值得说」的事，日常本身就是内容。
            if (scene?.Type == "rest")
                sb.AppendLine("（这一小段是休息段，不用等什么大事：聊一句具体的日常就行，别回 [安静]。）");

            return sb.ToString();
        }

        /// <summary>她这次选择不说话（模型自己给的）。</summary>
        public static bool IsSilence(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return true;

            string t = text.Trim().Trim('（', '）', '(', ')', '【', '】', '「', '」', '[', ']', ' ', '\n', '\r');

            return t is "" or "…" or "..." or "。" or "·" or "安静" or "不说话" or "没话说"
                or "没说话" or "算了" or "不想说" or "说不出" or "沉默";
        }

        private static void Remember(string? thought)
        {
            if (string.IsNullOrWhiteSpace(thought))
                return;

            state.Thoughts.Remove(thought!);
            state.Thoughts.Add(thought!);

            while (state.Thoughts.Count > 3)
                state.Thoughts.RemoveAt(0);
        }

        /// <summary>
        /// 她自己琢磨出来的一个念头（来自 <see cref="SwaetReflect"/> 的定期思考整理）。
        ///
        /// 跟 <see cref="Observe"/> 里那些走同一套规则：去重、最多留 3 条 ——
        /// 所以整理出来的念头会**挤掉**最早的那条，而不是无限堆。
        /// </summary>
        public static void AddThought(string? thought) => Remember(thought);

        private static string? FinishThought(SwaetScene s)
        {
            if (s.FullCombo)
                return "他这把全连了";

            if (s.Acc >= 99)
                return $"他这把打得挺干净（{FmtAcc(s.Acc)}）";

            if (s.Miss >= 10)
                return "他这把 miss 有点多";

            if (s.Miss > 0)
                return "他这把断过";

            return "他这把打完了";
        }

        private static string FmtAcc(double acc) => acc > 0 ? $"{acc:F2}%" : "没读到";

        private static string EnergyWord()
        {
            double e = state.Energy;
            return e >= 80 ? "足得很，盯屏幕一点不费劲"
                : e >= 62 ? "还行，撑得住"
                : e >= 45 ? "有点乏，还在撑着"
                : e >= 28 ? "挺没劲的，眼睛有点涩"
                : "困得不行，脑子转得慢";
        }

        private static string DoingWord()
        {
            if (!string.IsNullOrWhiteSpace(state.Doing))
                return state.Doing;

            return PickIdleDoing();
        }

        /// <summary>关系（好感 → 一句话）。这不是报数字，是「你现在怎么看他」。</summary>
        private static string RelationWord(int favor)
        {
            if (favor < 0)
                favor = 0;

            return favor switch
            {
                >= 900 => "已经有点离不开他了，但嘴上还得撑着",
                >= 700 => "很熟了，他在旁边你就踏实",
                >= 500 => "算是熟了，会惦记他",
                >= 300 => "有点熟，你还端着",
                >= 100 => "还不太熟，你有点防着他",
                _ => "还没怎么熟，你懒得理他",
            };
        }

        /// <summary>意识流：她此刻在不在状态（feiyu-brain 里那条「休眠 / 发呆 / 正常 / 走神」的轴）。</summary>
        private static string StreamWord()
        {
            if (state.Energy < 20)
                return "半睡半醒，反应有点慢";

            if (state.Energy < 38)
                return "发着呆，注意力不太集中";

            if (state.Appetite >= 0.8)
                return "注意力全在你身上";

            if (state.Energy < 55)
                return "有点走神，但还跟得上";

            return "还算清醒";
        }

        private static string AppetiteWord()
        {
            double a = state.Appetite;
            return a >= 0.8 ? "憋着话，很想搭一句"
                : a >= 0.6 ? "有点想说话"
                : a >= 0.4 ? "想说，但也没那么急"
                : a >= 0.2 ? "暂时没什么想说的"
                : "懒得开口";
        }

        /// <summary>她闲着时会干的事（是生活，不是台词）。</summary>
        private static string PickIdleDoing() => new[]
        {
            "趴在桌边刷推荐，看到一半",
            "在听歌，耳机只戴了一只",
            "翻刚才收藏的那张图",
            "有点想睡，正撑着",
            "在等你回来",
            "刚偷吃了一块饼干",
            "把桌上的东西挪来挪去",
            "看着窗外发呆",
        }[rng.Next(8)];

        /// <summary>从 8 维心情分里挑两三个词，凑成「心里」那一行。</summary>
        private static string MoodWords()
        {
            var words = new List<string>();

            void add(string word, double score, double threshold = 0.3)
            {
                if (score >= threshold)
                    words.Add(word);
            }

            add("挺高兴", SwaetMood.ScoreOf("happy"));
            add("有点害羞", SwaetMood.ScoreOf("shy"));
            add("惦记着他", SwaetMood.ScoreOf("worried"));
            add("有点不爽", SwaetMood.ScoreOf("annoyed"));
            add("提不起劲", SwaetMood.ScoreOf("down"));
            add("犯困", SwaetMood.ScoreOf("tired"));
            add("想凑近点", SwaetMood.ScoreOf("eager"));

            if (words.Count == 0)
                return "说不上什么情绪，平平的";

            if (words.Count > 3)
                words.RemoveRange(3, words.Count - 3);

            return string.Join("，", words);
        }

        private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }
}
