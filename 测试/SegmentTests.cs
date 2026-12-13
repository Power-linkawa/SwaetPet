using System;
using System.IO;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// 分段键型 / 抓准局（2026-12-13 用户要求）：
    ///   • 问「这段什么键型」只答这一段，不许把整份 rework 数据倒出来；
    ///   • miss 很少的干净局要能主动评价，而且看的是**接下来这段的区域键型**，
    ///     不是「双押 / 三押 / 纵连」这种没指向的词。
    /// </summary>
    internal static class SegmentTests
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

        private static ChartSegments.Result BuildResult()
        {
            var result = new ChartSegments.Result
            {
                MapStar = 5.2,
                Shape = "前面松，后面越来越顶",
            };

            result.Segments.Add(new ChartSegments.Segment
            {
                Index = 1, StartMs = 0, EndMs = 20_000, Role = "开场常规",
                Pattern = "轻切 Jumpstream", PatternPlain = "双押夹在单点里的切",
                Family = "切", Sub = "轻切", English = "Jumpstream",
                Evaluation = "双押夹在单点里，手要提前抬", Demand = "换手要快",
                Feel = "双押夹在单点里，手要提前抬",
                Star = 4.7, DeltaFromMap = -0.5, Nps = 7.8, LnRatio = 0.05, ChordRatio = 0.42,
            });

            result.Segments.Add(new ChartSegments.Segment
            {
                Index = 2, StartMs = 20_000, EndMs = 45_000, Role = "中段偏难",
                Pattern = "强切 Handstream", PatternPlain = "三押连成一片的切",
                Family = "切", Sub = "强切", English = "Handstream",
                Evaluation = "三押连着来，一只手要同时管两列", Demand = "手型容易卡",
                Feel = "三押连着来，一只手要同时管两列",
                Star = 5.6, DeltaFromMap = 0.4, Nps = 9.4, LnRatio = 0.08, ChordRatio = 0.71,
            });

            result.Segments.Add(new ChartSegments.Segment
            {
                Index = 3, StartMs = 45_000, EndMs = 70_000, Role = "收尾高压",
                Pattern = "纵连 Longjacks", PatternPlain = "同一列连着敲",
                Family = "叠", Sub = "纵连", English = "Longjacks",
                Evaluation = "同列连着敲，手指会僵", Demand = "手指耐力吃紧",
                Feel = "同列连着敲，手指会僵",
                Star = 6.1, DeltaFromMap = 0.9, Nps = 10.2, LnRatio = 0.02, ChordRatio = 0.55,
            });

            return result;
        }

        private static string? FindSourceDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);

            for (int i = 0; i < 8 && dir != null; i++)
            {
                string probe = Path.Combine(dir.FullName, "SwaetPet", "SwaetBrain.cs");

                if (File.Exists(probe))
                    return Path.Combine(dir.FullName, "SwaetPet");

                dir = dir.Parent;
            }

            return null;
        }

        public static (int Pass, int Fail) Run()
        {
            pass = 0;
            fail = 0;

            Console.WriteLine();
            Console.WriteLine("[分段] 这段什么键型 / 干净局抓准");

            var result = BuildResult();

            // 1) 常驻的「分段备查」必须是纯键型 —— 带数字她就会照念。
            string prompt = result.DescribeForPrompt();

            Check("分段备查：只给键型，不给 rework / 段星 / NPS / 百分比",
                  prompt.Contains("轻切 Jumpstream") && prompt.Contains("强切 Handstream")
                  && !prompt.Contains("rework", StringComparison.OrdinalIgnoreCase)
                  && !prompt.Contains("NPS", StringComparison.OrdinalIgnoreCase)
                  && !prompt.Contains('%'),
                  prompt.Replace("\n", " / "));

            // 2) 他明确问难度时，数字仍然要拿得出来。
            string detailed = result.DescribeDetailed();

            Check("明确问难度时：详细表仍有段星 / NPS / 占比",
                  detailed.Contains("rework") && detailed.Contains("NPS") && detailed.Contains('%')
                  && detailed.Contains("5.600"),
                  detailed.Split('\n')[1]);

            // 2.5) 真正进聊天上下文的那段材料：问键型时不许带数字。
            var report = new MapDifficultyReport
            {
                MapName = "测试曲", Columns = 4, OfficialStar = 5.2,
                SunnyStar = 5.2, RcLabel = "Reform 5", PatternTags = "切",
                Segments = result,
            };

            string material = MapDifficulty.DescribeSegmentsForData(report, includeNumbers: false,
                                                                     nowMs: 10_000, userText: "这段什么键型");

            Check("聊天材料：问键型只给这一段，且没有 rework / 段星 / NPS",
                  material.Contains("现在这段") && material.Contains("轻切 Jumpstream")
                  && material.Contains("回答形状")
                  && !material.Contains("rework", StringComparison.OrdinalIgnoreCase)
                  && !material.Contains("NPS", StringComparison.OrdinalIgnoreCase),
                  material.Replace("\n", " / "));

            string? fallback = MapDifficulty.AnswerDataQuestion(report, report.MapName, "这段什么键型",
                                                                default(PlayerLevel.Self), 10_000);

            Check("代码兜底：问键型时也答这一段，不会退成整份报告",
                  fallback != null && fallback.Contains("现在这段")
                  && !fallback.Contains("rework", StringComparison.OrdinalIgnoreCase)
                  && !fallback.Contains("NPS", StringComparison.OrdinalIgnoreCase)
                  && !fallback.Contains('%'),
                  fallback ?? "(null)");

            // 3) 「这段什么键型」只答这一段，不能把整张表念出来。
            string? answer = result.Answer("这段什么键型", 10_000);

            Check("问「这段什么键型」：只答当前段，不带数字",
                  answer != null && answer.Contains("轻切 Jumpstream")
                  && !answer.Contains("强切")
                  && !answer.Contains("rework", StringComparison.OrdinalIgnoreCase)
                  && !answer.Contains('%') && !answer.Contains("星"),
                  answer ?? "(null)");

            // 4) 问「各个部分」才逐段说；同样不报数字。
            string? all = result.Answer("各个部分都是什么键型", 10_000);

            Check("问「各个部分」：逐段给键型，不报数字",
                  all != null && all.Contains("第1段") && all.Contains("第3段")
                  && !all.Contains("rework", StringComparison.OrdinalIgnoreCase)
                  && !all.Contains('%'),
                  all ?? "(null)");

            // 5) 区域材料：现在这段 / 接下来这段。
            Check("现在这段：给的是区域 + 键型 + 一句判断（不解释键型）",
                  result.DescribeNow(12_000).Contains("现在这段")
                  && result.DescribeNow(12_000).Contains("换手要快")
                  && !result.DescribeNow(12_000).Contains("双押夹在单点里"),
                  result.DescribeNow(12_000));

            Check("接下来这段：预读下一段的键型（不是泛泛的双押）",
                  result.DescribeUpcoming(12_000).Contains("接下来这段")
                  && result.DescribeUpcoming(12_000).Contains("强切 Handstream")
                  && result.DescribeUpcoming(12_000).Contains("手型容易卡")
                  && !result.DescribeUpcoming(12_000).Contains("一只手要同时管两列"),
                  result.DescribeUpcoming(12_000));

            Check("接下来这段：离太远就先不给（避免整局都在预告）",
                  result.DescribeUpcoming(0, withinSeconds: 5).Length == 0,
                  result.DescribeUpcoming(0, 5));

            Check("Next：当前段之后是第 2 段 / 最后一段之后没有",
                  result.Next(12_000)?.Index == 2 && result.Next(60_000) == null,
                  $"12s→{result.Next(12_000)?.Index}, 60s→{(result.Next(60_000) == null ? "null" : "有")}");

            // 6) 问句路由：问键型 ≠ 问难度。
            Check("问句路由：这段什么键型 / 什么配置 → 只答键型",
                  SwaetRemarkGate.AsksPatternOnly("这段什么键型")
                  && SwaetRemarkGate.AsksPatternOnly("刚刚那块什么配置")
                  && SwaetRemarkGate.AsksPatternOnly("各个部分都是什么键型"),
                  "AsksPatternOnly");

            Check("问句路由：这段什么难度 / 多少星 / rework → 要数字",
                  !SwaetRemarkGate.AsksPatternOnly("这段什么难度")
                  && !SwaetRemarkGate.AsksPatternOnly("这段多少星")
                  && !SwaetRemarkGate.AsksPatternOnly("分段 rework 呢"),
                  "AsksPatternOnly");

            // 评论里只准说「吃手型 / 耐力」，不准再把键型拆开解释（用户 2026-12-13）。
            string hsDemand = PatternNames.DemandOf(new PatternNames.Info("切", "强切", "Handstream",
                                                                          "三押连成一片的切",
                                                                          "三押连着来，一只手要同时管两列"));
            string ljDemand = PatternNames.DemandOf(new PatternNames.Info("叠", "纵连", "Longjacks",
                                                                          "同一列连着敲",
                                                                          "同列连着敲，手指会僵"));

            Check("键型判断：只说吃手型 / 耐力，不解释键型是什么",
                  hsDemand.Contains("手型") && ljDemand.Contains("耐力")
                  && !hsDemand.Contains("三押") && !hsDemand.Contains("一只手")
                  && !ljDemand.Contains("同列连着敲"),
                  $"{hsDemand} / {ljDemand}");

            string wholeMapPattern = MapDifficulty.SpeakPatternSummary(new MapDifficultyReport
            {
                MapName = "测试曲", PatternTags = "LN（面） + tech（技）", PatternDetail = "Jumpstream 53.5%",
            });

            Check("整图键型：代码兜底也只报键型，不报难度",
                  wholeMapPattern.Contains("LN（面） + tech（技）")
                  && !wholeMapPattern.Contains("rework", StringComparison.OrdinalIgnoreCase)
                  && !wholeMapPattern.Contains('%'),
                  wholeMapPattern);

            Check("闸门：问键型时念 rework / 段星 / 百分比要能被认出来",
                  SwaetRemarkGate.DumpsNumbers("这段 rework 5.737")
                  && SwaetRemarkGate.DumpsNumbers("段星 5.6，NPS 9.4")
                  && SwaetRemarkGate.DumpsNumbers("占比 71%")
                  && !SwaetRemarkGate.DumpsNumbers("这段是强切，三押连着来，一只手要同时管两列"),
                  "DumpsNumbers");

            // 7) 抓准局：权重、角度、场景文案都要真的接上。
            Check("抓准：权重比普通换段高（干净局值得开口）",
                  SwaetMind.Salience("aim") > SwaetMind.Salience("pattern"),
                  $"aim={SwaetMind.Salience("aim"):F2} / pattern={SwaetMind.Salience("pattern"):F2}");

            string angle = SwaetCommentDirector.Choose(new SwaetScene { Type = "aim" }, 0.02);

            Check("抓准：评论角度里有「抓准 / 接下来这段」",
                  angle.Contains("抓准") || angle.Contains("接下来这段"),
                  angle);

            string scene = Persona.BuildScene(new SwaetScene
            {
                Type = "aim", Song = "测试曲", Difficulty = "Insane", Stars = 5.2,
                Combo = 320, Acc = 99.12, Miss = 0, HasJudged = true,
                SegmentLine = "现在这段：强切 Handstream，手型容易卡",
                UpcomingLine = "接下来这段：纵连 Longjacks，手指耐力吃紧",
            });

            Check("抓准：场景里明确「这局在抓准」+ 接下来这段的键型",
                  scene.Contains("抓准") && scene.Contains("接下来这段")
                  && scene.Contains("纵连 Longjacks")
                  && !scene.Contains("rework", StringComparison.OrdinalIgnoreCase)
                  && !scene.Contains("段星", StringComparison.Ordinal),
                  scene.Replace("\n", " / "));

            // 7.5) 休息段：难度远低于整图的段 → 直接标「休息段」，不硬报键型。
            var restResult = new ChartSegments.Result { MapStar = 5.2, Shape = "中段有一段能喘口气" };
            restResult.Segments.Add(new ChartSegments.Segment
            {
                Index = 1, StartMs = 0, EndMs = 20_000, Role = "开场常规",
                Pattern = "轻切 Jumpstream", Demand = "换手要快",
                Star = 5.0, Nps = 9.0,
            });
            restResult.Segments.Add(new ChartSegments.Segment
            {
                Index = 2, StartMs = 20_000, EndMs = 42_000, Role = "中段缓",
                Pattern = "散点", Demand = "手速吃紧", IsRest = true,
                Star = 1.8, Nps = 2.5,
            });

            Check("休息段：标出来后直接叫「休息段」，不硬报键型",
                  restResult.HasRest && restResult.IsRestAt(30_000)
                  && restResult.DescribeNow(30_000).Contains("休息段")
                  && !restResult.DescribeNow(30_000).Contains("散点"),
                  restResult.DescribeNow(30_000));

            Check("休息段：问「这段什么键型」也只答休息段，不报数字",
                  restResult.Answer("这段什么键型", 30_000) is { } restAnswer
                  && restAnswer.Contains("休息段")
                  && !restAnswer.Contains("rework", StringComparison.OrdinalIgnoreCase)
                  && !restAnswer.Contains('%'),
                  restResult.Answer("这段什么键型", 30_000) ?? "(null)");

            Check("休息段：权重高于普通段落，评论角度偏日常",
                  SwaetMind.Salience("rest") > SwaetMind.Salience("section")
                  && (SwaetCommentDirector.Choose(new SwaetScene { Type = "rest" }, 0.02).Contains("日常")
                      || SwaetCommentDirector.Choose(new SwaetScene { Type = "rest" }, 0.02).Contains("喝水")),
                  SwaetCommentDirector.Choose(new SwaetScene { Type = "rest" }, 0.02));

            string restScene = Persona.BuildScene(new SwaetScene
            {
                Type = "rest", Song = "测试曲", Stars = 5.2, Combo = 210, Acc = 98.4, HasJudged = true,
            });

            Check("休息段：场景让她聊日常，而不是评成绩 / 报键型",
                  restScene.Contains("休息段") && restScene.Contains("日常")
                  && restScene.Contains("别评价成绩"),
                  restScene.Replace("\n", " / "));

            // 7.6) 说话不带括号 / 少解释。
            Check("说话：括号动作一律清掉，不念出来",
                  SwaetVoiceGate.Find("（别过脸）谁要你夸了。") == "括号"
                  && SwaetVoiceGate.Clean("（别过脸）谁要你夸了。") == "谁要你夸了。"
                  && SwaetVoiceGate.StripBrackets("（笑）你好") == "你好"
                  && SwaetVoiceGate.StripBrackets("BlackY - Mirrorwall (TV Size)") == "BlackY - Mirrorwall (TV Size)",
                  SwaetVoiceGate.Clean("（别过脸）谁要你夸了。"));

            Check("说话：解释腔会被抓出来，不再科普",
                  SwaetToneGate.FindExplanation("也就是说，这段是强切。") != null
                  && SwaetToneGate.FindExplanation("这段强切 Handstream，手型容易卡。") == null,
                  SwaetToneGate.FindExplanation("也就是说，这段是强切。") ?? "null");

            // 8) 接线：干净局真的会触发 aim，并且聊天路由真的避开数字。
            string? src = FindSourceDir();

            if (src == null)
            {
                Check("抓准：源码级接线（找不到源码目录）", false);
            }
            else
            {
                string watcher = File.ReadAllText(Path.Combine(src, "GameplayWatcher.cs"));
                string brain = File.ReadAllText(Path.Combine(src, "SwaetBrain.cs"));
                string map = File.ReadAllText(Path.Combine(src, "MapDifficulty.cs"));

                Check("抓准：干净局（miss ≤ 1 / acc ≥ 96）会走 aim 场景",
                      watcher.Contains("bool cleanRun")
                      && watcher.Contains("miss <= 1 && acc >= 96.0")
                      && watcher.Contains("buildScene(cleanRun ? \"aim\" : \"pattern\"")
                      && watcher.Contains("buildScene(\"aim\""),
                      "GameplayWatcher.poll");

                Check("聊天：问键型时把难度数字从上下文里拿掉",
                      brain.Contains("includeDifficulty: !asksPatternOnly")
                      && brain.Contains("includeNumbers: !asksPatternOnly")
                      && brain.Contains("SwaetRemarkGate.DumpsNumbers(reply?.Text)"),
                      "SwaetBrain.Chat");

                Check("聊天：问整图键型也不带难度（不要求命中「分段」）",
                      brain.Contains("bool asksPatternOnly = SwaetRemarkGate.AsksPatternOnly(text);")
                      && !brain.Contains("asksSegments && SwaetRemarkGate.AsksPatternOnly"),
                      "SwaetBrain.Chat");

                Check("场景：refresh / buildScene 共用同一份键型材料",
                      watcher.Contains("private void applyPatternMaterial")
                      && watcher.Split("applyPatternMaterial(scene)").Length - 1 >= 2,
                      "GameplayWatcher.applyPatternMaterial");

                Check("休息段：局内真的会触发，且密度高于普通日常",
                      watcher.Contains("bool restNow")
                      && watcher.Contains("buildScene(\"rest\"")
                      && watcher.Contains("lastRestComment > 18_000"),
                      "GameplayWatcher.poll");

                Check("聊天：分段材料分「键型 / 数字」两种口径",
                      map.Contains("DescribeSegmentsForData(MapDifficultyReport r, bool includeNumbers")
                      && map.Contains("ChartSegments.AsksCurrentSegment(userText)"),
                      "MapDifficulty.DescribeSegmentsForData");

                string idle = File.ReadAllText(Path.Combine(src, "SwaetIdle.cs"));
                string segments = File.ReadAllText(Path.Combine(src, "ChartSegments.cs"));
                string client = File.ReadAllText(Path.Combine(src, "DeepSeekClient.cs"));
                string mind = File.ReadAllText(Path.Combine(src, "SwaetMind.cs"));

                Check("选歌：问键型时不再把整行难度数据摆给她",
                      idle.Contains("DescribeSelectedMap(bool includeDifficulty")
                      && brain.Contains("DescribeSelectedMap(includeDifficulty: !asksPatternOnly"),
                      "SwaetIdle.DescribeSelectedMap");

                Check("休息段：6 秒的短 break 也开始认，不用等 15 秒",
                      segments.Contains("DurationSeconds < 6")
                      && segments.Contains("ratio <= 0.55")
                      && segments.Contains("DurationSeconds >= 10"),
                      "ChartSegments.markRestSegments");

                Check("说话：不再因为今天说了 40 句就砍半；概率下限也提高了",
                      mind.Contains("SpokeToday >= 100")
                      && !mind.Contains("SpokeToday >= 40")
                      && mind.Contains("0.10 + want * 0.95"),
                      "SwaetMind.WantsToSpeak");

                Check("说话：服务端 5xx（如 522）会重试一次，不直接吞掉评论",
                      client.Contains("first.Status >= 500")
                      && client.Contains("Task.Delay(1000")
                      && client.Contains("重试一次"),
                      "DeepSeekClient.AskAsync");
            }

            return (pass, fail);
        }
    }
}
