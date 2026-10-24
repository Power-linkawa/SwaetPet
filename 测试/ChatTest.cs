using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// 聊天路径的离线质量测试：主人**问数据**的时候她答不答得出来。
    ///
    /// 用户反馈「让她查询一些信息（比如这张图的数据）她却没实现」——
    /// 根因是聊天一直只有**打图时**才带谱面上下文，在选歌界面问就是空的。
    /// 这个测试把「选歌界面该给她的那段上下文」原样拼出来，问几个真问题，检查答案里有没有真数据。
    ///
    /// 用法：SwaetTest.exe chat [模型名] [好感度]
    /// </summary>
    internal static class ChatTest
    {
        private const string config_path = @"F:\osu-lazer\swaet\config.json";

        public static async Task<int> Run(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            string url = "https://api.deepseek.com/chat/completions";
            string key = "";

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(config_path));
                var root = doc.RootElement;

                if (root.TryGetProperty("ApiBaseUrl", out var u) && u.GetString() is { Length: > 0 } us)
                    url = us;

                if (root.TryGetProperty("ApiKey", out var k))
                    key = k.GetString() ?? "";
            }
            catch (Exception e)
            {
                Console.WriteLine("读不到游戏配置：" + e.Message);
                return 1;
            }

            if (string.IsNullOrWhiteSpace(key))
            {
                Console.WriteLine("配置里没有 API Key");
                return 1;
            }

            string model = args.Length > 1 ? args[1] : "deepseek-flash";
            int favor = args.Length > 2 && int.TryParse(args[2], out int f) ? f : 291;

            var cfg = new SwaetConfig
            {
                ApiBaseUrl = url,
                ApiKey = key,
                Model = model,
                MaxTokens = 300,
                Temperature = 1.3,
                DisableThinking = true,
            };

            var client = new DeepSeekClient(cfg);

            // 和插件里一样：人格（含这一档的语气样例）+「现在选中的这张图」上下文
            // ⚠️ **按问题分模式**：他问的是游戏里的事 → answerMode（不喂样例台词），
            //    否则她就会把 close 档那句「才没有更喜欢你」抄进难度回答里（用户 2026-10-03 反馈）。
            string selectedCtx = buildSelectedMapContext();

            Console.WriteLine($"模型 {model} · 好感度 {favor}（{Persona.TierName(favor)}）");
            Console.WriteLine();

            // (问题, 答案里必须出现的词之一, 是否要求**全部**出现)
            // (问题, 答案里必须出现的词之一, 是否要求**全部**出现, 答案里**不许**出现的词)
            var questions = new (string Q, string[] Must, bool MustAll, string[] MustNot)[]
            {
                ("这张图多少星？", new[] { "4.4" }, false, Array.Empty<string>()),
                ("这图什么键型？", new[] { "面", "LN", "长条", "tech", "技" }, false, Array.Empty<string>()),
                ("我在这张图最好的成绩是多少？", new[] { "96.77", "709", "878" }, false, Array.Empty<string>()),
                ("这图多长、BPM 多少？", new[] { "158", "2:14", "两分" }, false, Array.Empty<string>()),
                // 用户要求：问难度时**如实报 rework 数据**，不许修饰；
                // 而且 2026-10-02 又反馈「没有说出 ln 的难度和具体的键型」——
                // 所以这一条开始要求**全部**出现：rework 数字 + 米档位 + 面档位(LN) + 键型。
                // （键型那一项写成「tech|技」表示两者任一都算 —— 上下文里给的就是「tech（技）」，
                //   她会挑一个抄，不该因为这个判失败。）
                ("这张图难度多少？什么段位？键型呢？", new[] { "6.63", "Reform 10", "LN 10", "tech|技" }, true,
                 // 用户 2026-10-03：「和她讨论图的难度时她时不时蹦出一句『才没有更喜欢你』」
                 //   → 问正事时**不许**出现感情/撒娇那类与问题无关的台词。
                 new[] { "喜欢你", "告白", "脸红", "害羞", "撒娇", "想你" }),
                // 用户反馈：「问她自己的设置里填写的水平她不懂」→ 上下文里现在有这一段，必须答得出
                ("我在设置里填的是什么水平？", new[] { "alpha", "10" }, true, Array.Empty<string>()),
                // 用户反馈：「问她某些确切数据（具体某种键型）她不能具体回答」
                //   → 键型明细现在在上下文里，必须报出具体数值（不许含糊）；
                //   两个问题分开问，避免"拿近似的类型顶正主"蒙混过关。
                ("这图有 trill 吗？", new[] { "10.4" }, true, Array.Empty<string>()),
                ("jumpstream 占多少？", new[] { "53.5" }, true, Array.Empty<string>()),
                // 用户反馈：「她对于问难度的判定太宽松了，我随便评价几句『这图挺难的』她也会跳出 rework 的数据」
                //   → 感慨题：只许接话，**一个数据词都不许出现**。
                ("这图挺难的。", new[] { "难|累|磨|吃|稳|手|长条|厚" }, false, new[] { "rework", "档位", "段位", "占比", "明细" }),
            };

            int ok = 0;

            // 选歌上下文里那张图的报告（和 `buildSelectedMapContext` 里给她的数据同源）——
            // 「模型漏了、代码兜底」这条判据要拿它算。
            var mainSelf = new PlayerLevel.Self("alpha", "10");

            var mainReport = new MapDifficultyReport
            {
                MapName = "BlackY - Mirrorwall [LNpai's MAXIMUM]", Columns = 4,
                SunnyStar = 6.633, SunnyLnRatio = 0.65, RcLabel = "Reform 10 mid/high",
                RcSource = "Azusa", Numeric = 6.90, LnLabel = "LN 10 high", LnStar = 10.2,
                PatternTags = "LN（面） + tech（技）",
                PatternDetail = "主类别「Minitrills Tech」；Stream「Minitrills 16.0%、Rolls 2.3%、Trills 10.4%」；"
                                + "Chordstream「Jumpstream 53.5%、Jumptrill 13.6%、Handstream 9.5%」；"
                                + "Jacks「Chordjacks 26.9%、Minijacks 24.4%」",
            };

            foreach (var (q, must, mustAll, mustNot) in questions)
            {
                SwaetReply? reply;

                try
                {
                    // 和插件一样**按问题分模式**（问正事时不喂样例台词）
                    string sysForQ = Persona.BuildSystem(favor, "", "",
                                                         answerMode: SwaetRemarkGate.AsksAboutGame(q))
                                     + "\n\n" + selectedCtx;

                    reply = await client.AskAsync(sysForQ, new List<ChatMessage>(), Persona.BuildChatUser(q), CancellationToken.None);
                }
                catch (Exception e)
                {
                    Console.WriteLine($"  ✗ 「{q}」异常 {e.GetType().Name}");
                    continue;
                }

                if (reply == null || string.IsNullOrWhiteSpace(reply.Text))
                {
                    Console.WriteLine($"  ✗ 「{q}」返回空");
                    continue;
                }

                string missing = "";

                bool hit = matches(reply.Text!, must, mustAll, out missing);

                // 感慨题：数据词一个都不许出现（出现了就算失败）
                string leaked = "";
                string gateNote = "";

                foreach (string banned in mustNot)
                {
                    if (reply.Text!.Contains(banned, StringComparison.OrdinalIgnoreCase))
                    {
                        leaked += banned + " ";
                        break;
                    }
                }

                if (leaked.Length > 0 && hit)
                {
                    // 她念了不该出现的词 → 真机上闸门会**拦下重说**（重说还犯就退兜底台词）。
                    // 这里算过，但把"模型漏了、闸门兜住"如实标出来。
                    bool remarkLeak = SwaetRemarkGate.IsBareRemark(q) && SwaetRemarkGate.DumpsData(reply.Text);

                    // 「问正事却冒感情台词」（用户 2026-10-03）：SwaetOffTopicGate 会拦下重说
                    bool offTopicLeak = SwaetRemarkGate.AsksAboutGame(q)
                                        && SwaetOffTopicGate.FindRelationshipNoise(reply.Text).Count > 0;

                    if (remarkLeak || offTopicLeak)
                        gateNote = offTopicLeak
                            ? "，模型漏了、真机上跑题闸门会拦下重说 ✓"
                            : "，模型漏了、真机上闸门会拦下重说 ✓";
                    else
                        hit = false;
                }

                // 模型没答出数据（漏数 / 用「百分之十出头」糊过去）→ 真机上闸门会让她重说一次，
                // 还不行就由**代码**照数据如实答（`MapDifficulty.AnswerDataQuestion`）。
                // 所以这里按「主人最终会听到的那句」判：代码那条能补上就算过，但如实标出来。
                if (!hit && leaked.Length == 0)
                {
                    string? fb = MapDifficulty.AnswerDataQuestion(mainReport, mainReport.MapName, q, mainSelf);

                    if (fb != null && matches(fb, must, mustAll, out _))
                    {
                        hit = true;
                        missing = "";
                        gateNote = "，模型漏了、代码兜底补上 ✓";
                    }
                }

                if (hit) ok++;

                Console.WriteLine($"  {(hit ? "✓" : "✗")} 「{q}」"
                                  + (hit || missing.Length == 0 ? "" : $"（缺：{missing.Trim()}）")
                                  + (leaked.Length > 0 ? $"（出现了不该有的数据词：{leaked.Trim()}{gateNote}）" : "")
                                  + $" → 「{reply.Text}」");
            }

            // ==================== 判断题：问「能不能打」必须给判断 ====================
            // 用户 2026-10-03 截图：问「我能不能打」，她无脑念一遍
            // 「…rework 4.036，米档 Reform 3 high，面档 LN 5 mid，长条 27.7%，键型 LN 加 tech。」
            Console.WriteLine();
            Console.WriteLine("  ── 判断题：问「能不能打」必须给判断，不许把五项报告念一遍 ──");

            var judgeReport = new MapDifficultyReport
            {
                MapName = "BlackY - Mirrorwall [LNpai's MAXIMUM]", Key = "k2",
                Columns = 4, SunnyStar = 6.633, SunnyLnRatio = 0.65,
                RcLabel = "Reform 10 mid/high", RcSource = "Azusa", Numeric = 6.90,
                LnLabel = "LN 10 high", LnStar = 10.2, PatternTags = "LN（面） + tech（技）",
            };

            var judgeSelf = new PlayerLevel.Self("alpha", "10");
            string sysD = Persona.BuildSystem(favor, "", "") + "\n\n" + buildSelectedMapContext();
            string qD = "这张图我能不能打？";

            string effD = await finalAnswer(client, sysD, new List<ChatMessage>(), judgeReport,
                                            judgeReport.MapName, qD, judgeSelf);

            // 判据：① 有"打"相关的判断话 ② **没有**把五项报告念一遍（漏 ≥3 项才算没念报告）
            bool okD = effD.Contains("打") && MapDifficulty.MissingItems(effD, judgeReport).Count >= 3;

            if (okD) ok++;
            Console.WriteLine($"  {(okD ? "✓" : "✗")} 「{qD}」 → 「{effD}」");

            // ==================== 判断题第二形：「这图能不能行」 ====================
            // 用户 2026-10-03 第二次反馈：「问她『这图能不能打』『这图能不能行』时太容易直接贴脸 rework 数据」
            Console.WriteLine();
            Console.WriteLine("  ── 判断题第二形：「这图能不能行」也必须给判断、不许贴报告 ──");

            string qF = "这图能不能行啊";

            string effF = await finalAnswer(client, sysD, new List<ChatMessage>(), judgeReport,
                                            judgeReport.MapName, qF, judgeSelf);

            // 判据：① 说的是"能不能打/稳不稳"这类**判断**（不要求字面上有「打」）
            //       ② **没有**把五项报告念一遍（漏 ≥3 项才算没念报告）
            bool okF = (effF.Contains("打") || effF.Contains("稳") || effF.Contains("断") || effF.Contains("试")
                        || effF.Contains("行") || effF.Contains("难") || effF.Contains("能"))
                       && MapDifficulty.MissingItems(effF, judgeReport).Count >= 3;

            if (okF) ok++;
            Console.WriteLine($"  {(okF ? "✓" : "✗")} 「{qF}」 → 「{effF}」");

            // ==================== 推荐一张图（用户 2026-10-03）====================
            // 「我让她给我推荐一张图打时，她直接按照当前选的谱难度来推荐了，不像真人的回复」
            Console.WriteLine();
            Console.WriteLine("  ── 让她推荐一张图：必须点名候选里的某一张（不是绕着当前这张说）──");

            var libCandidates = new List<MapLibrary.Candidate>
            {
                new("Camellia - Ghost (x) [4K Insane]", "c1", 4.20, 4, DateTimeOffset.Now.AddDays(-3)),
                new("DJ Genki - Einherjar Joker (Angki) [Ragnarok]", "c2", 6.70, 4, null),
                new("Silentroom - Nhelv (Zelq) [Another]", "c3", 5.10, 4, DateTimeOffset.Now.AddDays(-1)),
            };

            string sysG = Persona.BuildSystem(favor, "", "", answerMode: true)
                          + "\n\n" + buildSelectedMapContext()
                          + "\n" + MapLibrary.Describe(libCandidates, true);

            string qG = "给我推荐一张图打吧";

            string effG = await finalAnswer(client, sysG, new List<ChatMessage>(), mainReport, mainReport.MapName,
                                            qG, mainSelf, null, libCandidates);

            bool okG = MapLibrary.MentionsAny(effG, libCandidates);

            if (okG) ok++;
            Console.WriteLine($"  {(okG ? "✓" : "✗")} 「{qG}」 → 「{effG}」");

            // ==================== 真机实锤（2026-10-02 15:46→15:48）：她搬了**上一张图的名字** ====================
            // 她先说了「Murumo's Hard 才 3.35 星」，之后换成别的图，她还在说 Murumo's Hard（三次不改口）。
            // 那条旧回答**没有数字、没有档位名** → 数字/档位闸门都看不见它，记忆卫生也认不出它。
            Console.WriteLine();
            Console.WriteLine("  ── 真机复现：换图以后她把「上一张图的名字」搬过来 ──");

            var nameHistory = new List<ChatMessage>
            {
                new("user", "这张难度多少"),
                new("assistant", "（凑近屏幕）Murumo's Hard 才 3.35 星，BPM 195 呢，榜上全是 99.99%，你还挑。"),
                new("user", "这张呢"),
                new("assistant", "（凑近屏幕）这张 3.35 星，Murumo's Hard。键型是 HB 加 chordjack，双押多，节奏碎。"),
            };

            var dfmReport = new MapDifficultyReport
            {
                MapName = "Chroma - Don't Fight The Music [EXPERT]", Key = "k3", Columns = 4,
                SunnyStar = 4.036, SunnyLnRatio = 0.277, RcLabel = "Reform 3 high", RcSource = "Azusa",
                Numeric = 3.52, LnLabel = "LN 5 mid", LnStar = 3.9,
                PatternTags = "Rice（米） + jumpstream（中切）",
                PatternDetail = "主类别「Jumpstream」；Chordstream「Jumpstream 45.1%」",
            };

            string dfmCtx = "【主人现在选中的这张图（就在选歌界面上）】谱面信息：星数 3.36，难度名「EXPERT」，"
                            + "谱师 ML-ysg，BPM 200，键位 4K，时长 2:36。\n"
                            + MapDifficulty.DescribeForChat(dfmReport)
                            + "\n" + PlayerLevel.DescribeForChat(dfmReport, new PlayerLevel.Self("alpha", "10"));

            string sysE = Persona.BuildSystem(favor, "", "") + "\n\n" + dfmCtx;
            string qE = "这张图难度多少";

            // 和插件里一样：先算「她以前说过、这次没给过她」的英文词，再把那些旧回答从请求里剔掉
            var staleE = SwaetStaleNameGate.StaleWords(nameHistory.Where(m => !m.IsUser).Select(m => m.Content),
                                                       sysE + "\n" + Persona.BuildChatUser(qE));
            var historyE = nameHistory.Where(m => m.IsUser || !SwaetStaleNameGate.ShouldDrop(m.Content, staleE)).ToList();

            string effE = await finalAnswer(client, sysE, historyE, dfmReport, dfmReport.MapName, qE,
                                            new PlayerLevel.Self("alpha", "10"), staleE);

            bool okE = effE.Contains("4.03") && !effE.Contains("Murumo") && !effE.Contains("3.35") && !effE.Contains("chordjack");

            if (okE) ok++;
            Console.WriteLine($"  {(okE ? "✓" : "✗")} 「{qE}」 → 「{effE}」");

            // ==================== 真机实锤复现：旧数据污染（2026-10-02 15:12→15:21）====================
            // 她 15:12 编了一条假数据（Epsilon mid/high）留在记忆里；主人换了图再问一次。
            // 期望：**主人最终听到的那句**报的是现在这张图的数，绝不能是那条假的 Epsilon。
            Console.WriteLine();
            Console.WriteLine("  ── 真机复现：记忆里躺着一条假的「Epsilon」数据，主人换了图再问一次 ──");

            var poisonedHistory = new List<ChatMessage>
            {
                new("user", "这张什么难度"),
                new("assistant", "（凑近屏幕）Hitsugi to Futago ~ Epsilon ~ 这图 rework 难度 8.878，米档位 Epsilon mid/high，"
                                 + "长条占比 0.0%，键型 Rice、jumpstream、speed、stamina、tech。"),
            };

            var fractured = new MapDifficultyReport
            {
                MapName = "DJ Raisei - Fractured Angel (Game Ver.) [remity_'s Scattered Serenity]",
                Key = "k", Columns = 4, SunnyStar = 6.851, SunnyLnRatio = 0.195,
                RcLabel = "Alpha mid/high", RcSource = "区间表", LnLabel = "< LN 5 mid", LnStar = 3.938,
                PatternTags = "HB（面米混合） + chordjack（叠） + chordstream（胶囊）",
            };

            string fracturedCtx =
                "【主人现在选中的这张图（就在选歌界面上）】谱面信息：星数 5.92，难度名「remity_'s Scattered Serenity」，"
                + "谱师 [HR]RalseiMania，BPM 301，键位 4K，时长 2:57。\n"
                + MapDifficulty.DescribeForChat(fractured)
                + "\n" + PlayerLevel.DescribeForChat(fractured, new PlayerLevel.Self("alpha", "10"));

            string sysB = Persona.BuildSystem(favor, "", "") + "\n\n" + fracturedCtx;
            string effB = await finalAnswer(client, sysB, poisonedHistory, fractured, fractured.MapName, "这张什么难度");

            bool okB = effB.Contains("6.85") && !effB.Contains("Epsilon") && !effB.Contains("8.878");

            if (okB) ok++;
            Console.WriteLine($"  {(okB ? "✓" : "✗")} 换了图以后问「这张什么难度」→ 「{effB}」");

            // 换到一张**本地没算出难度**的图：必须如实说不知道（或干净地不提数据），不许拿历史里那张假的顶上
            string unknownCtx =
                "【主人现在选中的这张图（就在选歌界面上）】谱面信息：星数 6.10，难度名「Extra」，谱师 someone，BPM 155，键位 7K。\n"
                + MapDifficulty.UnknownForChat("Hino Isuka vs. s-don - Glooorious!! (_underjoy) [Extra!!]", false);

            string sysC = Persona.BuildSystem(favor, "", "") + "\n\n" + unknownCtx;
            string effC = await finalAnswer(client, sysC, poisonedHistory, null,
                                           "Hino Isuka vs. s-don - Glooorious!! (_underjoy) [Extra!!]", "这张什么难度");

            // 判据：① 没有编难度数据（rework / 档位 / 占比 / 键型 / 那条假的 Epsilon）
            //       ② 如实说了「没算出来 / 不知道」
            bool noFake = !effC.Contains("Epsilon") && !effC.Contains("8.878") && !effC.Contains("rework")
                          && !effC.Contains("米档") && !effC.Contains("面档")
                          && !effC.Contains("占比") && !effC.Contains("键型");

            bool honest = SwaetRemarkGate.SaysNoData(effC);
            bool okC = noFake && honest;

            if (okC) ok++;
            Console.WriteLine($"  {(okC ? "✓" : "✗")} 换到一张没算出难度的图 → 「{effC}」"
                              + (noFake ? "（没编难度数据 ✓）" : "（编了难度数据 ✗）")
                              + (honest ? "（如实说不知道 ✓）" : "（没说不知道 ✗）"));

            // ==================== 长期记忆压缩（用户 2026-10-03 第 5 条）====================
            // 短期记忆攒够 → 交给模型压成 1~3 条长期记忆：留下"稳定偏好/约定"，丢掉"某局的成绩数字"。
            Console.WriteLine();
            Console.WriteLine("  ── 长期记忆压缩：该留的留（偏好/约定），该丢的丢（某局成绩）──");

            var compressBatch = new List<ChatMessage>
            {
                new("user", "我最近在练 4K 的 stamina 图", "10-02 21:00", "chat"),
                new("assistant", "哦，那你多练。", "10-02 21:00", "chat"),
                new("user", "这张图多少难度", "10-02 21:05", "chat"),
                new("assistant", "rework 难度 4.208，米档位 Reform 4 low。", "10-02 21:05", "chat"),
                new("user", "[打完] LV.4 - Clouds Schatze 准度 99.54% 3832 连 S 评级", "10-02 21:20", "scene"),
                new("assistant", "（叉腰）这成绩还行吧。", "10-02 21:20", "scene"),
                new("user", "别把我打图的事跟别人说", "10-02 21:30", "chat"),
                new("assistant", "知道了，不说。", "10-02 21:30", "chat"),
            };

            string compressUser = SwaetMemory.BuildCompressionUser(compressBatch, new List<string>());

            SwaetReply? compressed;

            try
            {
                compressed = await client.AskAsync(
                    "你是记忆整理器：把一段对话压缩成长期记忆要点，只留稳定事实、偏好、目标、关系变化。"
                    + "输出 1~3 行，每行以「- 」开头，不要编号、不要解释。",
                    new List<ChatMessage>(), compressUser, CancellationToken.None, 0.3);
            }
            catch (Exception e)
            {
                Console.WriteLine($"  ✗ 压缩异常 {e.GetType().Name}");
                compressed = null;
            }

            var longTerm = SwaetMemory.ParseLongTerm(compressed?.Text);
            string joined = string.Join(" | ", longTerm);

            // 判据：① 1~3 条 ② 留下「4K / stamina / 练 / 别外传」这类稳定信息
            //       ③ 没把那一局的成绩数字（99.54 / 3832）搬进长期记忆
            bool okH = longTerm.Count is >= 1 and <= 3
                       && (joined.Contains("4K") || joined.Contains("stamina") || joined.Contains("练")
                           || joined.Contains("外传") || joined.Contains("不说"))
                       && !joined.Contains("3832") && !joined.Contains("99.54");

            if (okH) ok++;
            Console.WriteLine($"  {(okH ? "✓" : "✗")} 压缩结果 {longTerm.Count} 条 → 「{joined}」");

            Console.WriteLine();
            Console.WriteLine($"  ── 答对 {ok}/{questions.Length + 7}（答案里出现真数据才算对）");
            return 0;
        }

        /// <summary>答案里必须有（或任一有）这些词；<paramref name="missing"/> 列出没命中的。</summary>
        private static bool matches(string text, string[] must, bool mustAll, out string missing)
        {
            missing = "";

            if (mustAll)
            {
                bool all = true;

                foreach (string m in must)
                {
                    bool got = Array.Exists(m.Split('|'), alt => text.Contains(alt, StringComparison.OrdinalIgnoreCase));

                    if (!got)
                    {
                        missing += m + " ";
                        all = false;
                    }
                }

                return all;
            }

            return Array.Exists(must, m => Array.Exists(m.Split('|'), alt =>
                text.Contains(alt, StringComparison.OrdinalIgnoreCase)));
        }

        private static async Task<SwaetReply?> ask(DeepSeekClient client, string system, List<ChatMessage> history, string question)
        {
            try
            {
                return await client.AskAsync(system, history, Persona.BuildChatUser(question), CancellationToken.None);
            }
            catch (Exception e)
            {
                Console.WriteLine($"  ✗ 「{question}」异常 {e.GetType().Name}");
                return null;
            }
        }

        /// <summary>
        /// 和插件里 <c>SwaetBrain.enforceNumberGate</c> 同一套闸门链
        /// （数字 / 档位名 / 「他在问数据却没给」/ 漏项 / 「问能不能打却念报告」/ 感慨时念数据）：
        /// 不合格就带着提醒让她重说一次，还不行就由**代码**如实答
        /// （`MapDifficulty.AnswerDataQuestion`）。返回的就是**主人最终会听到的那句**。
        /// </summary>
        private static async Task<string> finalAnswer(DeepSeekClient client, string system, List<ChatMessage> history,
                                                      MapDifficultyReport? report, string mapName, string question,
                                                      PlayerLevel.Self self = default,
                                                      List<string>? staleNames = null,
                                                      List<MapLibrary.Candidate>? candidates = null)
        {
            string allowed = system + "\n" + question;
            var reply = await ask(client, system, history, question);

            if (!bad(reply?.Text, allowed, question, report, staleNames, candidates))
                return reply!.Text;

            string warning = "";

            var badNumbers = SwaetNumberGate.FindSuspicious(reply?.Text, SwaetNumberGate.CollectAllowed(allowed));
            var foreignTier = SwaetTierGate.FindForeign(reply?.Text, allowed);

            if (badNumbers.Count > 0)
                warning += SwaetNumberGate.BuildWarning(badNumbers);

            if (foreignTier.Count > 0)
                warning += SwaetTierGate.BuildWarning(foreignTier, mapName);

            if (SwaetRemarkGate.AsksJudgement(question))
            {
                if (report != null && MapDifficulty.MissingItems(reply?.Text, report).Count <= 2)
                    warning += SwaetRemarkGate.BuildJudgementWarning(mapName);

                if (SwaetRemarkGate.IsBareRemark(question) && SwaetRemarkGate.DumpsData(reply?.Text))
                    warning += SwaetRemarkGate.BuildJudgementWarning(mapName);
            }
            else if (SwaetRemarkGate.AsksForDifficulty(question) && !SwaetRemarkGate.RecitesData(reply?.Text))
                warning += SwaetRemarkGate.BuildAnswerWarning(mapName);

            if (SwaetRemarkGate.AsksForFullReport(question) && !SwaetRemarkGate.AsksJudgement(question))
            {
                var missing = MapDifficulty.MissingItems(reply?.Text, report);

                if (missing.Count > 0)
                    warning += SwaetRemarkGate.BuildMissingWarning(missing);
            }

            if (MapDifficulty.AsksAboutPattern(question, report) && !SwaetRemarkGate.RecitesData(reply?.Text))
                warning += "\n\n（⚠️ 主人问的是**某个具体键型占多少** —— 照键型明细把那一项连**百分比**一起报出来，"
                           + "不许用「挺多的」这种不给数的说法。）";

            if (report == null && SwaetRemarkGate.AsksForDifficulty(question) && !SwaetRemarkGate.SaysNoData(reply?.Text))
                warning += SwaetRemarkGate.BuildNoDataWarning(mapName);

            var staleUsed = SwaetStaleNameGate.FindStale(reply?.Text, staleNames ?? new List<string>());

            if (staleUsed.Count > 0)
                warning += SwaetStaleNameGate.BuildWarning(staleUsed, mapName);

            // ★ 他没问难度数据，她却贴了整份报告（用户 2026-10-03 第二次反馈）
            bool dataAsked = SwaetRemarkGate.AsksForFullReport(question)
                             || SwaetRemarkGate.AsksForDifficulty(question)
                             || MapDifficulty.AsksAboutPattern(question, report);

            if (!dataAsked && !SwaetRemarkGate.AsksJudgement(question) && report != null
                && MapDifficulty.MissingItems(reply?.Text, report).Count <= 2)
                warning += SwaetRemarkGate.BuildFocusWarning(question);

            // ★ 他让她推荐，她没点名候选里的任何一张
            if (candidates != null && candidates.Count > 0 && !MapLibrary.MentionsAny(reply?.Text, candidates))
                warning += MapLibrary.BuildMissedWarning(candidates);

            var retry = await ask(client, system, history, question + warning);

            if (!bad(retry?.Text, allowed, question, report, staleNames, candidates))
                return retry!.Text;

            if (candidates != null && candidates.Count > 0 && MapLibrary.MentionsAny(null, candidates) == false
                && SwaetRemarkGate.AsksRecommendation(question))
            {
                string? rec = MapLibrary.AnswerRecommendation(candidates, true);

                if (rec != null)
                    return rec;
            }

            return MapDifficulty.AnswerDataQuestion(report, mapName, question, self) ?? "（兜底也答不出来）";
        }

        private static bool bad(string? text, string allowed, string question, MapDifficultyReport? report,
                                List<string>? staleNames = null, List<MapLibrary.Candidate>? candidates = null)
        {
            if (string.IsNullOrWhiteSpace(text))
                return true;

            if (SwaetNumberGate.FindSuspicious(text, SwaetNumberGate.CollectAllowed(allowed)).Count > 0)
                return true;

            if (SwaetTierGate.FindForeign(text, allowed).Count > 0)
                return true;

            if (SwaetStaleNameGate.FindStale(text, staleNames ?? new List<string>()).Count > 0)
                return true;

            bool dataAsked = SwaetRemarkGate.AsksForFullReport(question)
                             || SwaetRemarkGate.AsksForDifficulty(question)
                             || MapDifficulty.AsksAboutPattern(question, report);

            // ⚠️ 「他问难度/段位，她漏项（甚至没报）」（反问、只报个星数都算）——
            //    这条以前也漏在 bad() 外面：她反问一句「你说的是五颗星那张吧？」照样能被判通过 ✗。
            if (SwaetRemarkGate.AsksForFullReport(question) && !SwaetRemarkGate.AsksJudgement(question)
                && MapDifficulty.MissingItems(text, report).Count > 0)
                return true;

            // ⚠️ 「他问数据、她一个数都没给」（反问/打岔都算）—— 这条以前只写在插件里、
            //    漏在测试的 bad() 外面，于是离线跑会把"答非所问"当通过（实测踩到过一次）。
            if (SwaetRemarkGate.AsksForDifficulty(question) && !SwaetRemarkGate.RecitesData(text))
                return true;

            // 「问多少星却报了 rework 报告」= 答非所问
            if (report != null && report.OfficialStar > 0 && SwaetRemarkGate.AsksForStar(question)
                && !SwaetNumberGate.ContainsNear(text, report.OfficialStar))
                return true;

            // 「没问数据却贴整份报告」= 答非所问
            if (!dataAsked && !SwaetRemarkGate.AsksJudgement(question) && report != null
                && MapDifficulty.MissingItems(text, report).Count <= 2)
                return true;

            // 「让他推荐却没点名候选」
            if (candidates != null && candidates.Count > 0 && !MapLibrary.MentionsAny(text, candidates))
                return true;

            // 「问能不能打，她无脑念了一遍报告」= 答非所问（用户 2026-10-03 截图）
            if (SwaetRemarkGate.AsksJudgement(question) && report != null
                && MapDifficulty.MissingItems(text, report).Count <= 2)
                return true;

            // 「问某个具体键型，她用『百分之十出头』糊过去」= 没给确切数据
            if (MapDifficulty.AsksAboutPattern(question, report) && !SwaetRemarkGate.RecitesData(text))
                return true;

            // 「问难度，可这张图我这边没算出数据，她却不吭声 / 去翻旧数据」
            if (report == null && SwaetRemarkGate.AsksForDifficulty(question) && !SwaetRemarkGate.SaysNoData(text))
                return true;

            // 感慨题念了数据
            if (SwaetRemarkGate.IsBareRemark(question) && SwaetRemarkGate.DumpsData(text))
                return true;

            return false;
        }

        /// <summary>把「选歌界面该给她的那段上下文」按插件的格式拼出来（Persona + 榜单 + 键型）。</summary>
        private static string buildSelectedMapContext()
        {
            var scene = new SwaetScene
            {
                Type = "select", Song = "BlackY - Mirrorwall", Difficulty = "LNpai's MAXIMUM",
                Stars = 4.40, Bpm = 158, Mode = "mania", Mods = "4K", Length = "2:14",
            };

            var sb = new StringBuilder();
            sb.Append("【主人现在选中的这张图（就在选歌界面上）】").Append(Persona.DescribeBeatmap(scene));
            sb.Append('\n').Append("（这是选歌面板上那份榜单，范围可能选的是「本地」＝主人自己的成绩，不代表别人。）");
            sb.Append('\n').Append("榜上最好的一条：#1 Power-link  96.77%  878,628 分  709x  [CL]");
            sb.Append('\n').Append("（主人自己在这张图上的最好成绩：96.77%  878,628 分  709x  [CL]）");

            var profile = new PatternProfile
            {
                Mode = "mania", KeyCount = 4, Notes = 1200, DurationSeconds = 134,
                AvgNps = 9.0, PeakNps = 14.0, LnRatio = 0.65, LnCoverage = 0.82,
            };

            profile.Tags.Add("LN（面）");
            profile.Tags.Add("tech（技）");

            sb.Append('\n').Append(profile.Describe(includeTerms: true));

            // 本地难度那一行（和插件里 `MapDifficulty.DescribeForChat` 同一个格式）——
            // 问难度时她必须报这几项，原样、不许修饰、**一个都不许漏**。
            sb.Append('\n').Append("（这张图的**难度**（本地按 rework 算法算的，和真机面板上那个计数器卡片同一套口径；"
                                   + "官方星数是另一个刻度，别混）：rework 难度 6.633，米档位「Reform 10 mid/high」（Azusa 估 6.90），"
                                   + "长条占比 65.0%，面档位（LN）「LN 10 high」，段落占比 LN 65.0%、RC 35.0%，"
                                   + "键型：LN（面） + tech（技）。他问难度/段位/键型时，上面这几项**全都要报**"
                                   + "（数字照抄、档位名照抄、键型照抄），不许修饰、不许凑整、不许只报一项。）");

            // 他自报的水平（和插件里 `PlayerLevel.DescribeForChat` 同一个格式）——
            // 用户反馈「问她设置里填的水平她不懂」，所以这段现在必须在上下文里。
            var self = new PlayerLevel.Self("alpha", "10");
            var lvReport = new MapDifficultyReport
            {
                MapName = "BlackY - Mirrorwall [LNpai's MAXIMUM]",
                Columns = 4,
                SunnyStar = 6.633,
                SunnyLnRatio = 0.65,
                RcLabel = "Reform 10 mid/high",
                RcSource = "Azusa",
                Numeric = 6.90,
                LnLabel = "LN 10 high",
                LnStar = 10.2,
            };

            sb.Append('\n').Append(PlayerLevel.DescribeForChat(lvReport, self));

            // 键型明细（和插件里 `MapDifficulty` 拼出来的那段同一个格式）——
            // 用户反馈「问她某些确切数据（具体某种键型）她不能具体回答」，所以这段现在必须在上下文里。
            sb.Append('\n').Append("（这张图的**难度**…（略）…**键型明细**（和面板卡片同一套，问起具体的就照这里报）："
                                   + "主类别「Minitrills Tech」；Stream「Minitrills 16.0%、Rolls 2.3%、Trills 10.4%」；"
                                   + "Chordstream「Jumpstream 53.5%、Jumptrill 13.6%、Handstream 9.5%」；"
                                   + "Jacks「Chordjacks 26.9%、Minijacks 24.4%」。"
                                   + "他追问某种键型就照着键型明细里的数字答，明细里没有的项目就说没有/没算出来。）");

            return sb.ToString();
        }
    }
}
