using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Reflection;
using System.Threading.Tasks;
using osu.Framework.Platform;
using SwaetPet;
using SwaetTest;

class TestMain
{
    static int pass, fail;

    static void Check(string name, bool ok, string detail = "")
    {
        Console.WriteLine($"{(ok ? "  [OK]  " : "  [FAIL]")} {name}{(detail.Length > 0 ? "  -> " + detail : "")}");
        if (ok) pass++; else fail++;
    }

    /// <summary>
    /// 测试用的**假 mod**（形状和真 mod 一样：`Acronym` 属性 + `SpeedChange` 绑定值）——
    /// <see cref="SwaetMods.Read"/> 就是靠反射读这两样，所以这样就能验 mod 口径。
    /// </summary>
    class FakeMod : osu.Game.Rulesets.Mods.Mod
    {
        private readonly string acronym;

        public FakeMod(string acronym, double? speedChange = null)
        {
            this.acronym = acronym;

            if (speedChange != null)
                SpeedChange = new osu.Framework.Bindables.BindableDouble(speedChange.Value);
        }

        public override string Acronym => acronym;

        public override string Name => acronym;

        public override osu.Framework.Localisation.LocalisableString Description => "test";

        public osu.Framework.Bindables.BindableDouble? SpeedChange { get; }
    }

    /// <summary>DT 的 rework 难度必须比 NM 高（说明 rate 真的进了算法）。</summary>
    static bool DtHigherThanNm()
    {
        var notes = new List<SunnyDiff.Note>();

        for (int i = 0; i < 800; i++)
            notes.Add(new SunnyDiff.Note(i % 4, i * 60, -1));

        var nm = SunnyDiff.Calculate(notes, 4, 8, 1.0);
        var dt = SunnyDiff.Calculate(notes, 4, 8, 1.5);

        return nm != null && dt != null && dt.Value.Star > nm.Value.Star + 1e-6;
    }

    /// <summary>从可执行文件所在目录往上找 <c>sunny_ref</c>（照抄 SunnyCheck 的写法）。</summary>
    static string findRefDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);

        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "sunny_ref");

            if (Directory.Exists(candidate))
                return candidate;

            dir = dir.Parent;
        }

        return Path.Combine(AppContext.BaseDirectory, "sunny_ref");
    }

    /// <summary>
    /// **加 mod 的口径**对照：拿原版 JS（`_sunny_rate.mjs` → `_sunny_rate_ref.json`）当基准，
    /// 逐个谱面 × 6 种 mod 组合（NM / DT / HT / HR / EZ / HRDT）比 star。
    ///
    /// 这是用户 2026-10-03 第 3 条（"加了 mod 要按加完 mod 的数据算"）最硬的证据：
    /// 我们只把 `speedRate` 和**换算后的 OD** 喂给算法，和计数器喂的是同一组输入。
    /// </summary>
    static (double MaxError, int Count, string Detail) CompareSunnyRates()
    {
        string refFile = Path.Combine(findRefDir(), "_sunny_rate_ref.json");
        string chartDir = Path.Combine(findRefDir(), "charts");

        if (!File.Exists(refFile) || !Directory.Exists(chartDir))
            return (0, 0, "");

        double max = 0;
        int count = 0;
        string worst = "";

        var cases = new (string Name, double Rate, string OdFlag)[]
        {
            ("nm", 1.0, null), ("dt", 1.5, null), ("ht", 0.75, null),
            ("hr", 1.0, "HR"), ("ez", 1.0, "EZ"), ("hrdt", 1.5, "HR"),
        };

        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(refFile));

        foreach (var chart in doc.RootElement.EnumerateObject())
        {
            string path = Path.Combine(chartDir, chart.Name);

            if (!File.Exists(path))
                continue;

            var parser = new OsuTextParser(File.ReadAllText(path));
            parser.Process();
            var parsed = parser.GetParsedData();

            if (parsed.ColumnCount <= 0)
                continue;

            var notes = new List<SunnyDiff.Note>(parsed.Columns.Count);

            for (int i = 0; i < parsed.Columns.Count; i++)
            {
                bool isLn = (parsed.NoteTypes[i] & 128) != 0;
                notes.Add(new SunnyDiff.Note(parsed.Columns[i], parsed.NoteStarts[i], isLn ? parsed.NoteEnds[i] : -1));
            }

            foreach (var c in cases)
            {
                if (!chart.Value.TryGetProperty(c.Name, out var expect) || !expect.TryGetProperty("star", out var starEl))
                    continue;

                double expected = starEl.GetDouble();
                double od = SwaetMods.OdWithFlag(parsed.Od, c.OdFlag);
                var got = SunnyDiff.Calculate(notes, parsed.ColumnCount, od, c.Rate);

                if (got == null)
                    continue;

                double err = Math.Abs(got.Value.Star - expected);
                count++;

                if (err > max)
                {
                    max = err;
                    worst = $"{chart.Name}/{c.Name}: 我们 {got.Value.Star:F9} vs JS {expected:F9}";
                }
            }
        }

        return (max, count, worst);
    }

    /// <summary>
    /// **加 mod 的另外三条路**对照（用户 2026-10-03：「rework 也要算上 DT 或其他 mod 情况下
    /// LN 的数据；如果有其他数据没有按照加 mod 数据算，也要修理」）。
    ///
    /// 基准是原版 JS（`_mods_ref.mjs` → `_mods_ref.json`）：
    ///   • LN 窗口 `calculateLN(text, speedRate, odFlag, null, …)` → star / typePercentages
    ///   • Azusa `runAzusaEstimatorFromText(text, {speedRate, odFlag, forceSunnyReferenceHo:false})`
    ///   • Daniel `runDanielEstimatorFromText(text, {speedRate, odFlag})`
    /// 每个谱面 × 5 种 mod 组合（NM / DT / HT / HR / HRDT）。
    /// </summary>
    static (double MaxError, int Count, string Detail) CompareModdedModels()
    {
        string refFile = Path.Combine(findRefDir(), "_mods_ref.json");

        if (!File.Exists(refFile))
            return (0, 0, "");

        double max = 0;
        int count = 0;
        string worst = "";

        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(refFile));

        foreach (var chart in doc.RootElement.EnumerateArray())
        {
            string dir = chart.GetProperty("dir").GetString() ?? "charts";
            string name = chart.GetProperty("name").GetString() ?? "";
            string path = Path.Combine(findRefDir(), dir, name);

            if (!File.Exists(path))
                continue;

            string text = File.ReadAllText(path);

            foreach (var c in chart.GetProperty("cases").EnumerateObject())
            {
                double rate = c.Name switch { "dt" => 1.5, "ht" => 0.75, "hrdt" => 1.5, _ => 1.0 };
                string? odFlag = c.Name is "hr" or "hrdt" ? "HR" : null;

                void Track(double ours, double? expected, string what)
                {
                    if (expected == null || double.IsNaN(expected.Value))
                        return;

                    double err = Math.Abs(ours - expected.Value);
                    count++;

                    if (err > max)
                    {
                        max = err;
                        worst = $"{name}/{c.Name}/{what}: 我们 {ours:F9} vs JS {expected.Value:F9}";
                    }
                }

                // ---- LN 窗口 ----
                var lnRef = c.Value.GetProperty("ln");

                if (lnRef.TryGetProperty("error", out _))
                {
                    // JS 报错 → 我们这边也必须是 null
                    count++;
                    if (SunnyLnDiff.Calculate(text, true, rate, odFlag) != null)
                    {
                        max = Math.Max(max, 1);
                        worst = $"{name}/{c.Name}/LN: JS 报错，我们却算出了结果";
                    }
                }
                else
                {
                    bool refNoLn = lnRef.TryGetProperty("noLn", out var noLnEl) && noLnEl.GetBoolean();
                    var ln = SunnyLnDiff.Calculate(text, true, rate, odFlag);

                    if (ln == null)
                    {
                        count++;
                        max = Math.Max(max, 1);
                        worst = $"{name}/{c.Name}/LN: JS 有结果，我们是 null";
                    }
                    else if (refNoLn)
                    {
                        count++;
                        if (!ln.Value.NoLn)
                        {
                            max = Math.Max(max, 1);
                            worst = $"{name}/{c.Name}/LN: JS 是 NoLN，我们不是";
                        }
                    }
                    else
                    {
                        if (lnRef.TryGetProperty("star", out var starEl) && starEl.ValueKind == System.Text.Json.JsonValueKind.Number)
                            Track(ln.Value.LnStar, starEl.GetDouble(), "LN star");

                        if (lnRef.TryGetProperty("lnPartsRatio", out var partsEl) && partsEl.ValueKind == System.Text.Json.JsonValueKind.Number)
                            Track(ln.Value.LnPartsRatio, partsEl.GetDouble(), "LN parts");

                        // 键型占比（typePercentageData：All/RC/Mix/HB/LN 的**计数**）
                        if (lnRef.TryGetProperty("types", out var typesEl) && typesEl.ValueKind == System.Text.Json.JsonValueKind.Array
                            && ln.Value.TypePercentages.Count == typesEl.GetArrayLength())
                        {
                            int idx = 0;

                            foreach (var pair in typesEl.EnumerateArray())
                            {
                                if (pair.ValueKind == System.Text.Json.JsonValueKind.Array && pair.GetArrayLength() >= 2
                                    && pair[1].ValueKind == System.Text.Json.JsonValueKind.Number)
                                {
                                    double expected = pair[1].GetDouble();
                                    double ours = ln.Value.TypePercentages[idx].Value;
                                    Track(ours, expected, $"LN types[{idx}]");
                                }

                                idx++;
                            }
                        }
                    }
                }

                // ---- Azusa / Daniel ----
                void CompareModel(string key, double? ours)
                {
                    var modelRef = c.Value.GetProperty(key);

                    if (modelRef.TryGetProperty("error", out _))
                        return;

                    double? expected = modelRef.TryGetProperty("numeric", out var numEl)
                                       && numEl.ValueKind == System.Text.Json.JsonValueKind.Number
                        ? numEl.GetDouble() : null;

                    count++;

                    if (expected == null && ours != null)
                    {
                        max = Math.Max(max, 1);
                        worst = $"{name}/{c.Name}/{key}: JS 没有数值，我们给了 {ours.Value:F6}";
                    }
                    else if (expected != null && ours == null)
                    {
                        max = Math.Max(max, 1);
                        worst = $"{name}/{c.Name}/{key}: JS {expected.Value:F6}，我们是 null";
                    }
                    else if (expected != null)
                    {
                        Track(ours!.Value, expected, key);
                    }
                }

                CompareModel("azusa", AzusaDiff.Calculate(text, rate, odFlag)?.Numeric);
                CompareModel("daniel", AzusaDiff.CalculateDaniel(text, rate, odFlag)?.Numeric);
            }
        }

        return (max, count, worst);
    }

    static async Task Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        if (args.Length > 0 && args[0] == "sunny")
        {
            Environment.Exit(SunnyCheck.Run(args));
        }

        if (args.Length > 0 && args[0] == "ln")
        {
            Environment.Exit(SwaetTest.LnCheck.Run(args));
        }

        if (args.Length > 0 && args[0] == "azusa")
        {
            Environment.Exit(SwaetTest.AzusaCheck.Run(args));
        }

        if (args.Length > 0 && args[0] == "map")
        {
            SwaetTest.MapCheck.DumpAll();
            return;
        }

        if (args.Length > 0 && args[0] == "pattern")
        {
            Environment.Exit(SwaetTest.PatternCheck.Run(args));
        }

        if (args.Length > 0 && args[0] == "api")
        {
            SwaetTest.ApiDump.Run(args);
            return;
        }

        if (args.Length > 0 && args[0] == "frame")
        {
            SwaetTest.FrameTest.Run();
            return;
        }

        // 直播弹幕：SwaetTest.exe live [房间号] [秒数]
        if (args.Length > 0 && args[0] == "live")
        {
            Environment.Exit(SwaetTest.LiveCheck.Run(args));
        }

        // 思考强度：SwaetTest.exe think [模型]
        if (args.Length > 0 && args[0] == "think")
        {
            Environment.Exit(await SwaetTest.ThinkCheck.Run(args));
        }

        // 导出她这一轮真的会收到的提示词：SwaetTest.exe prompt [输出.md]
        if (args.Length > 0 && args[0] == "prompt")
        {
            Environment.Exit(SwaetTest.PromptDump.Run(args));
        }

        // 排错：按天话题日记里都记了什么、这一轮带不带：SwaetTest.exe diary ["问题"]
        if (args.Length > 0 && args[0] == "diary")
        {
            Environment.Exit(await SwaetTest.DiaryDump.Run(args));
        }

        // 真模型探针：打图评价 / 被摸（用真机记忆的只读副本）：SwaetTest.exe comment finish|pet [次数]
        if (args.Length > 0 && args[0] == "comment")
        {
            Environment.Exit(await SwaetTest.CommentProbe.Run(args));
        }

        // 成长系统探针：SwaetTest.exe growth [--dry]
        if (args.Length > 0 && args[0] == "rules")
        {
            Environment.Exit(await SwaetTest.RulesProbe.Run());
        }

        if (args.Length > 0 && args[0] == "growth")
        {
            Environment.Exit(await SwaetTest.GrowthProbe.Run(args));
        }

        // 用脚本和她真聊一轮：SwaetTest.exe sim [剧本.txt] [模型]
        if (args.Length > 0 && args[0] == "sim")
        {
            Environment.Exit(await SwaetTest.SimChat.Run(args));
        }

        if (args.Length > 0 && args[0] == "human")
        {
            Environment.Exit(await SwaetTest.HumanChat.Run(args));
        }

        // 真机联调：她自己的工具循环（真实模型 + 真实搜索）
        if (args.Length > 0 && args[0] == "agent")
        {
            Environment.Exit(await SwaetTest.AgentLive.Run(args));
        }

        if (args.Length > 1 && args[0] == "res")
        {
            ResCheck.Run(args[1]);
            return;
        }

        if (args.Length > 0 && args[0] == "quality")
        {
            Environment.Exit(await SwaetTest.QualityTest.Run(args));
        }

        if (args.Length > 0 && args[0] == "chat")
        {
            Environment.Exit(await SwaetTest.ChatTest.Run(args));
        }

        if (args.Length > 0 && args[0] == "model")
        {
            Environment.Exit(await SwaetTest.ModelTest.Run(args));
        }

        if (args.Length > 1 && args[0] == "norm")
        {
            for (int i = 1; i < args.Length; i++)
                Console.WriteLine(SwaetTts.NormalizeForSpeech(args[i]));

            return;
        }

        if (args.Length > 1 && args[0] == "cmd")
        {
            for (int i = 1; i < args.Length; i++)
            {
                string text = args[i];
                var (kind, seconds) = SwaetBrain.ParseCommand(text, false);
                var request = SwaetRequest.Parse(text);

                string cmd = kind == SwaetBrain.CommandKind.None
                    ? "—"
                    : $"{kind}" + (seconds > 0 ? $" {seconds:F0}s" : "");

                string req = request == null
                    ? "—"
                    : $"{request.Kind}" + (request.Seconds > 0 ? $" {request.Seconds:F0}s" : "");

                Console.WriteLine($"「{text}」 → 指令 {cmd} / 要求 {req}");
            }

            return;
        }

        if (args.Length > 3 && args[0] == "voice")
        {
            byte[] input = File.ReadAllBytes(args[1]);
            int breath = int.TryParse(args[3], out int breathValue) ? breathValue : 0;

            // 和 SwaetTts.Speak 里的顺序一致：先剪首尾静音，再暖声 + 气声 + 峰值归一。
            byte[] output = SwaetVoiceFx.Soften(SwaetVoiceFx.Trim(input), breath);

            File.WriteAllBytes(args[2], output);
            Console.WriteLine($"voice: {args[1]} -> {args[2]}（气声 {breath}）{input.Length} -> {output.Length} 字节");
            return;
        }

        if (args.Length > 1 && args[0] == "audio")
        {
            Environment.Exit(SwaetTest.AudioTest.Run(args[1]));
            return;
        }

        Console.WriteLine("================ swaet 插件逻辑测试 ================");
        Console.WriteLine();

        // ---------- 1. 配置存取（真实 Storage 实现）----------
        Console.WriteLine("[1] 配置 JSON 存取");
        string dir = Path.Combine(Path.GetTempPath(), "swaet_cfg_test_" + Guid.NewGuid().ToString("N")[..6]);
        var storage = new NativeStorage(dir);

        var cfg = SwaetConfig.Load(storage);
        Check("首次加载生成默认配置", cfg != null && cfg.Enabled);
        Check("配置文件已落盘", File.Exists(Path.Combine(dir, "swaet", "config.json")));

        cfg.ApiKey = "测试KEY";
        cfg.PetScale = 0.66;
        cfg.Favor = 321;
        cfg.Save(storage);

        var cfg2 = SwaetConfig.Load(storage);
        Check("重新读取保持数值", cfg2.ApiKey == "测试KEY" && Math.Abs(cfg2.PetScale - 0.66) < 1e-6 && cfg2.Favor == 321,
              $"key={cfg2.ApiKey} scale={cfg2.PetScale} favor={cfg2.Favor}");
        Check("连击里程碑解析", string.Join(",", cfg2.ParseComboMilestones()) == "50,100,200,300,500",
              string.Join(",", cfg2.ParseComboMilestones()));

        // ---------- 2. 标记解析 ----------
        Console.WriteLine();
        Console.WriteLine("[2] AI 回复标记解析");
        var r1 = DeepSeekClient.Parse("这才 50 连就飘了？（叉腰）\n[[emotion:laugh]]\n[[favor:+5]]");
        Check("剥掉标记只留正文", r1.Text == "这才 50 连就飘了？（叉腰）", r1.Text);
        Check("解析情绪", r1.Emotion == "laugh", r1.Emotion ?? "null");
        Check("解析好感度", r1.FavorDelta == 5, r1.FavorDelta.ToString());

        var r2 = DeepSeekClient.Parse("哼，笨蛋。[[favor:-999]]");
        Check("好感度被夹在 -20", r2.FavorDelta == -20, r2.FavorDelta.ToString());

        var r3 = DeepSeekClient.Parse("（歪头）你在干嘛呢");
        Check("没有标记时正文完整", r3.Text == "（歪头）你在干嘛呢" && r3.Emotion == null && r3.FavorDelta == 0);

        // ---------- 3. 提示词 ----------
        Console.WriteLine();
        Console.WriteLine("[3] 提示词生成");
        string sys = Persona.BuildSystem(200, "说话带点东北口音");
        Check("系统提示含人格与好感阶段", sys.Contains("swaet") && sys.Contains("熟悉") && sys.Contains("东北口音"));
        Check("系统提示含标记说明", sys.Contains("[[favor:"));

        var scene = new SwaetScene
        {
            Type = "combo", Song = "xi - Freedom Dive", Difficulty = "Four Dimensions",
            Mapper = "Nakagawa-Kanon", Stars = 6.4, Bpm = 222, Length = "3:58",
            Mode = "mania", Mods = "4K", Combo = 200, Acc = 98.7, Miss = 2, Milestone = 200
        };
        string usr = Persona.BuildScene(scene);
        Check("场景提示含曲目/难度/连击", usr.Contains("Freedom Dive") && usr.Contains("6.40") && usr.Contains("200"),
              usr[..Math.Min(90, usr.Length)] + "…");

        // ⚠️ 回归：准度读不到时**不许编一个数字给她**。
        //    以前 SwaetScene.Acc 默认 100，选歌/读图/闲聊都带着「100.00%」进对话历史，
        //    她就拿这个不存在的准度编（用户抓到的胡话「纯手打分一挤就是98.9」）。
        var noAcc = new SwaetScene
        {
            Type = "combo", Song = "xi - Freedom Dive", Stars = 6.4, Bpm = 222,
            Mode = "mania", Mods = "4K", Combo = 200, Acc = 0, Milestone = 200
        };
        string noAccUsr = Persona.BuildScene(noAcc);
        Check("准度读不到时提示里不提准度", !noAccUsr.Contains("准度") && noAccUsr.Contains("连击到 200 了"),
              noAccUsr[..Math.Min(90, noAccUsr.Length)] + "…");

        var selectScene = new SwaetScene
        {
            Type = "select", Song = "BlackY - Mirrorwall", Difficulty = "LNpai's MAXIMUM",
            Stars = 4.40, Bpm = 158, Mode = "mania", Mods = "4K"
        };
        string selectRecord = Persona.BuildSceneRecord(selectScene);
        Check("选歌记录里没有假准度 100.00%", !selectRecord.Contains("100.00") && !selectRecord.Contains("%"),
              selectRecord);
        Check("默认 Acc 是 0（= 没有这项数据）", Math.Abs(new SwaetScene().Acc) < 1e-9,
              new SwaetScene().Acc.ToString("F2"));

        // ★ 2026-12-12：一个键都没落下时，acc=100 / combo=0 是假数据，不许写进 prompt
        var beforeFirstNote = Persona.BuildScene(new SwaetScene
        {
            Type = "section", Song = "xi - Freedom Dive", Stars = 6.4, Bpm = 222, Mode = "mania", Mods = "4K",
            Section = "开头", Acc = 100, Combo = 0, HasJudged = false, AccTrend = "还算稳"
        });
        Check("还没落键时：段落提示不评价 acc / 连击（开局 100% 是假数据）",
              !beforeFirstNote.Contains("acc", StringComparison.Ordinal)
              && !beforeFirstNote.Contains("连击", StringComparison.Ordinal),
              beforeFirstNote);

        var afterFirstNote = Persona.BuildScene(new SwaetScene
        {
            Type = "section", Song = "xi - Freedom Dive", Stars = 6.4, Bpm = 222, Mode = "mania", Mods = "4K",
            Section = "中段", Acc = 98.4, Combo = 120, HasJudged = true, AccTrend = "还算稳"
        });
        Check("落键之后：段落提示才带 acc 趋势",
              afterFirstNote.Contains("acc", StringComparison.Ordinal)
              && afterFirstNote.Contains("还算稳", StringComparison.Ordinal),
              afterFirstNote);

        var patternScene = Persona.BuildScene(new SwaetScene
        {
            Type = "pattern", Song = "xi - Freedom Dive", Stars = 6.4, Bpm = 222, Mode = "mania", Mods = "4K",
            SegmentLine = "第 2/8 段（1:12 起）：强切 Handstream，手型容易卡。",
            HasJudged = false
        });
        Check("键型段落下：prompt 带「这段是什么键型 + 一句判断」，且不评价未落键的成绩",
              patternScene.Contains("强切", StringComparison.Ordinal)
              && patternScene.Contains("手型容易卡", StringComparison.Ordinal)
              && patternScene.Contains("别评价 acc", StringComparison.Ordinal),
              patternScene);

        var selectWithBoard = Persona.BuildScene(new SwaetScene
        {
            Type = "select", Song = "BlackY - Mirrorwall", Stars = 4.40, Bpm = 158, Mode = "mania", Mods = "4K",
            Note = "榜上最好的一条：某人的 99.2%"
        });
        Check("选歌界面：榜单降为背景，prompt 明确不许主动评价",
              selectWithBoard.Contains("不要主动提", StringComparison.Ordinal)
              && selectWithBoard.Contains("背景", StringComparison.Ordinal),
              selectWithBoard);

        Console.WriteLine();
        Console.WriteLine("  —— 开局场景提示示例 ——");
        Console.WriteLine("  " + Persona.BuildScene(new SwaetScene
        {
            Type = "start", Song = "xi - Freedom Dive", Difficulty = "Four Dimensions",
            Stars = 6.4, Mapper = "Nakagawa-Kanon", Bpm = 222, Mode = "mania", Mods = "4K"
        }));

        // ---------- 4. 真实 AI 调用 ----------
        Console.WriteLine();
        Console.WriteLine("[4] 真实 AI 接口调用");
        string key = ReadKeyFromOcPy();
        if (string.IsNullOrWhiteSpace(key))
        {
            // CI 上没有本机的 oc.py；本地缺 Key 仍然要报出来。
            if (Environment.GetEnvironmentVariable("CI") == "true")
                Console.WriteLine("  [SKIP] CI 上没有本机 oc.py，跳过真实接口调用");
            else
                Check("从 oc.py 读取 API Key", false, "没读到");
        }
        else
        {
            bool placeholder = key.Contains("KEY") || key.StartsWith("sk-xxx") || key.Length < 20;
            Check("从 oc.py 读取 API Key", true, placeholder ? "读到的是占位符，跳过真实调用" : key[..6] + "…（长度 " + key.Length + "）");

            if (placeholder)
            {
                Console.WriteLine("  [SKIP] oc.py 里是占位符 Key，跳过真实 AI 调用（HTTP 链路已由 401 响应验证）");
            }
            else
            {
                cfg2.ApiKey = key;
                var client = new DeepSeekClient(cfg2);

                var sw = System.Diagnostics.Stopwatch.StartNew();
                var reply = await client.AskAsync(sys, usr, CancellationToken.None);
                sw.Stop();

                if (reply == null)
                {
                    Check("接口返回内容", false, "返回 null（看上面的错误信息）");
                }
                else
                {
                    Check("接口返回内容", !string.IsNullOrWhiteSpace(reply.Text), $"{sw.ElapsedMilliseconds} ms");
                    Console.WriteLine();
                    Console.WriteLine("  ★ 她的回复：" + reply.Text);
                    Console.WriteLine($"    （情绪={reply.Emotion ?? "无"}  好感度变动={reply.FavorDelta:+#;-#;0}）");
                }
            }
        }

        // ---------- 谱面读取的两个坑（真机踩到的，回归测试）----------
        Console.WriteLine();
        Console.WriteLine("[N] 打图场景的数据正确性");

        var unwrap = typeof(GameplayWatcher).GetMethod("unwrapBindable", BindingFlags.Static | BindingFlags.NonPublic);
        Check("找得到 unwrapBindable", unwrap != null);

        if (unwrap != null)
        {
            // ⚠️ 真机日志：Player.Beatmap 是 LeasedBindable<WorkingBeatmap>，
            //    而旧实现只认名字以 "Bindable" 开头的类型 —— 于是谱面信息永远是「未知谱面」。
            var source = new osu.Framework.Bindables.Bindable<string>("hello");
            object leased = source.BeginLease(true);

            Check("LeasedBindable 的类型名确实不以 Bindable 开头（旧逻辑就是不认它）",
                  !leased.GetType().Name.StartsWith("Bindable", StringComparison.Ordinal),
                  leased.GetType().Name);

            object? plain = unwrap.Invoke(null, new object[] { new osu.Framework.Bindables.Bindable<string>("abc") });
            Check("普通 Bindable 能解包", plain as string == "abc", plain?.ToString() ?? "null");

            object? unwrapped = unwrap.Invoke(null, new object[] { leased });
            Check("LeasedBindable 也能解包（这次的修复）", unwrapped as string == "hello", unwrapped?.ToString() ?? "null");

            object? notBindable = unwrap.Invoke(null, new object[] { "直接就是值" });
            Check("不是 Bindable 就原样返回", notBindable as string == "直接就是值");
        }

        var normalise = typeof(GameplayWatcher).GetMethod("normaliseAcc", BindingFlags.Static | BindingFlags.NonPublic);
        Check("找得到 normaliseAcc", normalise != null);

        if (normalise != null)
        {
            // ⚠️ 真机 bug：ScoreProcessor.Accuracy 是 0~1，直接当百分比用会告诉她「acc 0.97%」
            double a1 = (double)normalise.Invoke(null, new object[] { 0.9792 })!;
            Check("0.9792 → 97.92%", Math.Abs(a1 - 97.92) < 0.01, a1.ToString("F2"));

            double a2 = (double)normalise.Invoke(null, new object[] { 97.92 })!;
            Check("已经是百分比的 97.92 保持不变", Math.Abs(a2 - 97.92) < 0.01, a2.ToString("F2"));

            double a3 = (double)normalise.Invoke(null, new object[] { 1.0 })!;
            Check("满分 1.0 → 100%", Math.Abs(a3 - 100) < 0.01, a3.ToString("F2"));
        }

        // 记忆：打图记录要被优先丢弃，真实聊天要留住
        Console.WriteLine();
        Console.WriteLine("[M] 记忆修剪：优先丢打图记录");

        var mem = new SwaetMemory();
        SwaetMemory.MaxMessages = 8;

        mem.AddPlayer("主人在跟她聊天：今天好累");
        mem.AddSwaet("那早点睡啦，笨蛋。");
        for (int i = 0; i < 10; i++)
        {
            mem.AddScene($"[连击 {100 + i}] {200 + i}x 97.{i}%");
            mem.AddSwaetScene($"第 {i} 句打图吐槽。");
        }

        // 上限 = MaxMessages + CompressionThreshold（多留一批给"压缩进长期记忆"用，见 SwaetMemory.trim）
        Check("总量被压到上限内", mem.History.Count <= SwaetMemory.MaxMessages + SwaetMemory.CompressionThreshold,
              $"{mem.History.Count} / 上限 {SwaetMemory.MaxMessages + SwaetMemory.CompressionThreshold}");
        Check("真实聊天还在（没被一局图挤掉）",
              mem.History.Exists(m => m.Content.Contains("今天好累")),
              $"剩 {mem.History.Count} 条，其中聊天 {mem.History.FindAll(m => !m.IsScene).Count} 条");
        Check("剩下的都是打图记录（聊天被优先保留）",
              mem.History.FindAll(m => !m.IsScene).Count >= 2);

        Check("连续两条 assistant 不会被粘成一条",
              !mem.History.Exists(m => m.Content.Contains("第 0 句打图吐槽。\n")));

        // ---------- 标记容错（模型常只打一层方括号）----------
        Console.WriteLine();
        Console.WriteLine("[B] 单层方括号的标记也要认");

        var oneLayer = DeepSeekClient.Parse("两百连了，acc 还挺稳的。[emotion:laugh]\n[favor:+4]");
        Check("单层 [emotion:x] 能解析出情绪", oneLayer.Emotion == "laugh", oneLayer.Emotion ?? "null");
        Check("单层 [favor:+N] 能解析出好感度", oneLayer.FavorDelta == 4, $"{oneLayer.FavorDelta:+#;-#;0}");
        Check("单层标记不会留在正文里", !oneLayer.Text.Contains("emotion") && !oneLayer.Text.Contains("favor"), oneLayer.Text);
        Console.WriteLine("  ★ 正文：" + oneLayer.Text);

        var twoLayer = DeepSeekClient.Parse("哼，别得意。\n[[emotion:angry]]\n[[nota:随便什么]]");
        Check("双层标记照样能用", twoLayer.Emotion == "angry", twoLayer.Emotion ?? "null");
        Check("双层未知标记也会被清掉", !twoLayer.Text.Contains("nota"), twoLayer.Text);

        // ---------- 接口截断（max_tokens 用尽）----------
        Console.WriteLine();
        Console.WriteLine("[T] 接口把回复截断时的处理");

        var cut = DeepSeekClient.Parse("两百连了，acc 还挺稳。这段多押要小心，别掉链子，后面还有个很长的段落等着你，然后就没有");
        Check("没有句号结尾的长文本不做句末截断（那是 trimRambling 的活）", cut.Text.Length > 0);

        var half = DeepSeekClient.Parse("98.11 还有 S，mi");
        Check("半句话也照样返回（短文本不动）", half.Text == "98.11 还有 S，mi", half.Text);

        // ---------- 表情兜底（移植自 oc.py 的 detect_emotion_from_text）----------
        Console.WriteLine();
        Console.WriteLine("[E] 从她说的话里猜表情");

        Check("「哈哈」→ laugh", SwaetEmotion.DetectFromText("哈哈，你这手速我笑了。") == "laugh");
        Check("「诶？」→ shock", SwaetEmotion.DetectFromText("诶？这也能过？") == "shock");
        Check("「哼」→ angry", SwaetEmotion.DetectFromText("哼，别得意。") == "angry");
        Check("「难过」→ sad", SwaetEmotion.DetectFromText("我有点难过了。") == "sad");
        Check("一句话命中多个时按 oc.py 的优先级（laugh 最优先）",
              SwaetEmotion.DetectFromText("哈哈，气死我了。") == "laugh");
        Check("平平的话不给表情", SwaetEmotion.DetectFromText("两百连了，acc 还挺稳。") == null);
        Check("空文本安全", SwaetEmotion.DetectFromText(null) == null && SwaetEmotion.DetectFromText("") == null);
        Check("只支持 oc.py 那四种", SwaetEmotion.IsSupported("laugh") && !SwaetEmotion.IsSupported("happy"));

        // ⚠️ 关键词不能撞键型术语：实测「碎切法」里的「切」让她莫名生气过
        Check("键型术语不触发情绪", SwaetEmotion.DetectFromText("看你那个连推不断的零碎切法走不走得完") == null,
              SwaetEmotion.DetectFromText("看你那个连推不断的零碎切法走不走得完") ?? "null");
        Check("「切分」也不触发", SwaetEmotion.DetectFromText("这段切分音挺碎的") == null);
        Check("「中切」也不触发", SwaetEmotion.DetectFromText("这图是 jumpstream 中切。") == null);

        // 最后一道兜底：好感度增减
        Check("好感度 +4 → laugh", SwaetEmotion.FromFavorDelta(4) == "laugh");
        Check("好感度 +2 → 没情绪", SwaetEmotion.FromFavorDelta(2) == null);
        Check("好感度 -2 → angry", SwaetEmotion.FromFavorDelta(-2) == "angry");
        Check("好感度 -7 → sad", SwaetEmotion.FromFavorDelta(-7) == "sad");
        Check("好感度 0 → 没情绪", SwaetEmotion.FromFavorDelta(0) == null);

        // ---------- 回复长度兜底 ----------
        Console.WriteLine();
        Console.WriteLine("[R] 啰嗦回复的句末截断");

        var rambling = DeepSeekClient.Parse(
            "刚说歇会儿你又开图，（探着身子看过来）一共七秒才播一次人，四百来那个速度你手别抽筋配你的运气啊。" +
            "别说了，快删前面我没说啥，正经点，这堆需要一起按两个的你顶得住吗，三分钟的怎么又是这么牛的速。你说这叫什么事啊，我又没让你开这么难的图。\n[[favor:+3]]");

        Check("太长的回复被截到第一句", rambling.Text.Length <= 60, $"{rambling.Text.Length} 字");
        Check("截在句末（结尾是标点）", rambling.Text.EndsWith("。") || rambling.Text.EndsWith("！") || rambling.Text.EndsWith("？"),
              rambling.Text[^Math.Min(12, rambling.Text.Length)..]);
        Check("标记仍然解析出来", rambling.FavorDelta == 3, $"favor={rambling.FavorDelta:+#;-#;0}");
        Console.WriteLine("  ★ 截断结果：" + rambling.Text);

        var normal = DeepSeekClient.Parse("两百连了，acc 还挺稳的。\n[[favor:+2]]");
        Check("正常长度不动它", normal.Text == "两百连了，acc 还挺稳的。", normal.Text);

        // ---------- 11. 措辞 / 档位台词 / 指令 ----------
        Console.WriteLine();
        Console.WriteLine("[11] 措辞 · 好感档位台词 · 指令");

        var breakScene = new SwaetScene
        {
            Type = "break", Song = "yax03 - stresstest", Stars = 6.45, Bpm = 180,
            Mode = "mania", Mods = "4K", ValueBefore = 258, Combo = 0, Acc = 97.67
        };
        string breakPrompt = Persona.BuildScene(breakScene);
        Check("断连不再说「从 X 断到 Y」", !breakPrompt.Contains("断到了") && !breakPrompt.Contains("从 258"),
              breakPrompt[..Math.Min(80, breakPrompt.Length)] + "…");
        Check("断连记录也不再写箭头", !Persona.BuildSceneRecord(breakScene).Contains("→"),
              Persona.BuildSceneRecord(breakScene));

        var refuseScene = new SwaetScene { Type = "headpat_refuse" };
        string refusePrompt = Persona.BuildScene(refuseScene);
        Check("摸头被拒时不再把好感度门槛告诉她",
              !refusePrompt.Contains("500") && !refusePrompt.Contains("好感度还不够"),
              refusePrompt[..Math.Min(90, refusePrompt.Length)] + "…");
        Check("摸头被拒时明确要求别提好感度", refusePrompt.Contains("不许提好感度"));
        Check("系统提示也禁止报好感度", Persona.BuildSystem(300, "", "").Contains("不许向主人报好感度"));

        // ★ 2026-11-21（用户：抚摸时反复提选图 / 重复对话）
        string petPrompt = Persona.BuildScene(new SwaetScene { Type = "pet", Part = "头", Count = 7 });
        string headpatPrompt = Persona.BuildScene(new SwaetScene { Type = "headpat", Count = 7 });
        string petRefusePrompt = Persona.BuildScene(new SwaetScene { Type = "pet_refuse", Part = "脚" });

        Check("抚摸提示：不再把「第几次」和「他这一阵的状态」写给她，并禁止提选图",
              !petPrompt.Contains("已经被他这样碰了")
              && !petPrompt.Contains("他这一阵的状态")
              && petPrompt.Contains("不要提他在选图")
              && !headpatPrompt.Contains("今天已经被摸了")
              && petRefusePrompt.Contains("不要提他在选图 / 界面 / 谱面"),
              petPrompt[..Math.Min(80, petPrompt.Length)] + "…");

        Check("抚摸出口闸门：选图 / 界面 / 第几次会被拦，正常触碰不误伤",
              SwaetPetGate.FindScreenTalk("图上还没进呢，手就先跑我这儿来了", null) != null
              && SwaetPetGate.FindScreenTalk("还在选图呢……先别摸", null) == "选图"
              && SwaetPetGate.FindScreenTalk("手又蹭上来了，别闹", null) == null
              && SwaetPetGate.FindCountTalk("今天第七回了都") != null
              && SwaetPetGate.FindCountTalk("别蹭了，痒") == null,
              SwaetPetGate.FindScreenTalk("还在选图呢……先别摸", null) ?? "没拦");

        Check("抚摸出口闸门：他本人在聊选图时放行",
              SwaetPetGate.FindScreenTalk("还在选图呢……先别摸", "我还在选图") == null);

        Check("抚摸场景不喂「此刻画面 / 本局数据 / 活动记录」（源码级）",
              File.ReadAllText(Path.Combine(findSourceDir(), "SwaetBrain.cs"))
                  .Contains("noScreen: interactiveScene")
              && File.ReadAllText(Path.Combine(findSourceDir(), "SwaetBrain.cs"))
                  .Contains("SwaetPetGate.FindScreenTalk"));

        // v0.5.42：立绘换回站姿原图（v0.5.40 基础立绘），其它装扮保持取消
        var noon = new DateTime(2026, 11, 15, 12, 0, 0);
        var lateNight = new DateTime(2026, 11, 15, 23, 30, 0);
        Check("装扮：只保留原始立绘",
              SwaetOutfits.All.Count == 1
              && SwaetOutfits.All[0].Id == SwaetOutfits.Default
              && SwaetOutfits.Pick(200, SwaetOutfits.Auto, noon) == SwaetOutfits.Default
              && SwaetOutfits.Pick(1000, SwaetOutfits.Night, lateNight) == SwaetOutfits.Default);
        Check("装扮：所有状态都映射到原始立绘",
              SwaetOutfits.ResolveTexture(SwaetOutfits.Night, "stand") == "plstand"
              && SwaetOutfits.ResolveTexture(SwaetOutfits.Cardigan, "stand") == "plstand"
              && SwaetOutfits.ResolveTexture(SwaetOutfits.Default, "talk") == "plstand_talk"
              && SwaetOutfits.ResolveTexture(SwaetOutfits.Default, "sleep") == "plsleep"
              && SwaetOutfits.ResolveTexture(SwaetOutfits.Default, "shy") == "plshy");

        var embedded = typeof(SwaetTextures).Assembly.GetManifestResourceNames();
        var expectedAssets = new[]
        {
            "plstand", "plstand_talk", "plsleep", "plwatching", "plgrabbed",
            "plshy", "plsad", "plangry", "pllaugh", "plshock", "plblink_face",
        }.Select(n => $"SwaetPet.Assets.{n}.png").ToArray();
        Check("立绘：11 张原始图都嵌进了 DLL",
              expectedAssets.All(a => embedded.Contains(a)),
              $"缺失 {expectedAssets.Count(a => !embedded.Contains(a))} 张");
        Check("立绘：其它装扮资源已经移除",
              !embedded.Any(a => a.Contains("plnight_") || a.Contains("plsailor_")
                                 || a.Contains("plcardigan_") || a.Contains("plcasual_")
                                 || a.Contains("plsleepy")));

        // 身体部位抚摸：命中区 + 台词组合不固定
        Check("抚摸：部位命中判定",
              SwaetPetting.HitTest(0.50, 0.15)?.Id == "head"
              && SwaetPetting.HitTest(0.50, 0.48)?.Id == "waist"
              && SwaetPetting.HitTest(0.50, 0.70)?.Id == "leg"
              && SwaetPetting.HitTest(0.02, 0.02) == null);
        var petLines = new System.Collections.Generic.HashSet<string>();
        var headZone = SwaetPetting.Get("head")!;
        for (int i = 0; i < 60; i++)
            petLines.Add(SwaetPetting.Line(headZone, true, 800, noon, SwaetOutfits.Default));
        Check("抚摸：同一部位不是固定一句台词", petLines.Count >= 12, $"不同台词 {petLines.Count} 条");

        // 十档日常台词（oc.py 的 IDLE_POOL）
        Check("十档日常台词都在", SwaetLines.Tiers.Count == 10, SwaetLines.Tiers.Count.ToString());
        Check("讨厌档说的是讨厌的话", SwaetLines.IdlePool(0).Any(l => l.Contains("烦")),
              string.Join("／", SwaetLines.IdlePool(0)));
        Check("「离不开你」档说的是黏人的话",
              SwaetLines.IdlePool(1000).Any(l => l.Contains("别走") || l.Contains("等你")),
              string.Join("／", SwaetLines.IdlePool(1000)));
        Check("升档台词：hate 没有、cling 有",
              SwaetLines.TierUp("hate") == null && SwaetLines.TierUp("cling") != null);
        Check("系统提示里不再塞这一档的现成台词（只给关系分寸，让她现想）",
              !Persona.BuildSystem(1000, "", "").Contains("你这一档平时说话的语气")
              && Persona.BuildSystem(1000, "", "").Contains("不许套现成台词"));

        // 指令解析（「安静10分钟」「可以说话了」，以及不能被误判的聊天句）
        var quietCmd = SwaetBrain.ParseCommand("安静10分钟", false);
        Check("「安静10分钟」→ 安静 600 秒",
              quietCmd.Kind == SwaetBrain.CommandKind.Quiet && Math.Abs(quietCmd.Seconds - 600) < 1,
              $"{quietCmd.Kind} {quietCmd.Seconds}");
        Check("「别说话了」→ 安静（默认 10 分钟）",
              SwaetBrain.ParseCommand("别说话了", false) is { Kind: SwaetBrain.CommandKind.Quiet, Seconds: 600 });
        Check("「半小时别说话」→ 1800 秒",
              Math.Abs(SwaetBrain.ParseCommand("半小时别说话", false).Seconds - 1800) < 1);
        Check("「安静五分钟」→ 300 秒（中文数字不能默认成 10 分钟）",
              Math.Abs(SwaetBrain.ParseCommand("安静五分钟", false).Seconds - 300) < 1,
              $"{SwaetBrain.ParseCommand("安静五分钟", false).Seconds}");
        Check("「可以说话了」在安静中 → 解除",
              SwaetBrain.ParseCommand("可以说话了", true).Kind == SwaetBrain.CommandKind.Resume);
        Check("没在安静时说「可以说话了」不算指令",
              SwaetBrain.ParseCommand("可以说话了", false).Kind == SwaetBrain.CommandKind.None);
        Check("「别安静了」优先判成解除（不是又安静一次）",
              SwaetBrain.ParseCommand("别安静了", true).Kind == SwaetBrain.CommandKind.Resume);
        Check("聊天句不会被误判成指令",
              SwaetBrain.ParseCommand("你今天怎么这么安静啊，是不是不高兴了", true).Kind == SwaetBrain.CommandKind.None &&
              SwaetBrain.ParseCommand("这张图多少星", false).Kind == SwaetBrain.CommandKind.None);
        Check("「你今天好安静」不算指令（安静要带祈使后缀）",
              SwaetBrain.ParseCommand("你今天好安静", false).Kind == SwaetBrain.CommandKind.None);
        Check("「安静点」算指令",
              SwaetBrain.ParseCommand("安静点", false).Kind == SwaetBrain.CommandKind.Quiet);
        Check("「怎么这么安静」不算指令",
              SwaetBrain.ParseCommand("怎么这么安静", false).Kind == SwaetBrain.CommandKind.None);

        // ★ 2026-11-22（用户：「在游戏中可以用言语来规范她的行为吗？」）：
        //   他真会这么打字：带空格、带条件（打图的时候）。以前这两种都失效。
        Check("「安静 10 分钟」带空格也算（以前整条失效）",
              SwaetBrain.ParseCommand("安静 10 分钟", false) is { Kind: SwaetBrain.CommandKind.Quiet, Seconds: 600 },
              $"{SwaetBrain.ParseCommand("安静 10 分钟", false).Kind}");

        Check("「打图的时候别说话」只停打图评论（不是整个人安静）",
              SwaetBrain.ParseCommand("打图的时候别说话", false).Kind == SwaetBrain.CommandKind.None
              && SwaetRequest.Parse("打图的时候别说话") is { Kind: RequestKind.NoGameTalk },
              SwaetRequest.Parse("打图的时候别说话")?.Kind.ToString() ?? "null");

        Check("「以后打图别说话」按 12 小时算，不是 10 分钟",
              SwaetRequest.Parse("以后打图别说话") is { Kind: RequestKind.NoGameTalk, Seconds: 43200 },
              SwaetRequest.Parse("以后打图别说话")?.Seconds.ToString() ?? "null");

        Check("「以后别骂我」也按 12 小时算",
              SwaetRequest.Parse("以后别骂我") is { Kind: RequestKind.NoScold, Seconds: 43200 });

        Check("「以后别说话了」安静也按 12 小时算（不是 10 分钟就自己开口）",
              SwaetBrain.ParseCommand("以后别说话了", false) is { Kind: SwaetBrain.CommandKind.Quiet, Seconds: 43200 },
              $"{SwaetBrain.ParseCommand("以后别说话了", false).Seconds}");

        Check("「别在打图的时候说话」同样只停评论",
              SwaetRequest.Parse("别在打图的时候说话") is { Kind: RequestKind.NoGameTalk });

        Check("「打图真好玩」这种感慨不会被当成要求",
              SwaetRequest.Parse("打图真好玩") == null);

        // 安静期的状态机
        try
        {
            var qcfg = new SwaetConfig();
            var brain = new SwaetBrain(qcfg, _ => { });
            Check("默认没在安静", !brain.IsQuiet && brain.QuietMinutesLeft == 0);
            brain.QuietFor(600);
            Check("安静 10 分钟后 IsQuiet=true", brain.IsQuiet, brain.QuietMinutesLeft.ToString());
            Check("剩余时间约 10 分钟", brain.QuietMinutesLeft is >= 9 and <= 10, brain.QuietMinutesLeft.ToString());
            Check("安静期里她自己不开口、但主人搭话照应",
                  !brain.ShouldSpeak(interactive: false) && brain.ShouldSpeak(interactive: true));
            brain.ResumeTalking();
            Check("解除后不再安静", !brain.IsQuiet && qcfg.QuietUntilUnix == 0);
            Check("解除后又能主动开口", brain.ShouldSpeak(interactive: false));
        }
        catch (Exception e)
        {
            Check("安静状态机可用", false, e.GetType().Name + ": " + e.Message);
        }

        // 社区 / 谱师标签 → 键型判断（只补不推翻）
        var tagProfile = new PatternProfile
        {
            Mode = "mania", KeyCount = 4, Notes = 1200, DurationSeconds = 130,
            AvgNps = 12, PeakNps = 20, ChordRatio = 0.30, JackRatio = 0.02, LnRatio = 0.0,
        };
        tagProfile.ApplyCommunityTags("jumpstream streams", null);
        Check("社区标签 jumpstream → 补进术语表",
              tagProfile.Tags.Any(t => t.StartsWith("jumpstream")), string.Join("、", tagProfile.Tags));
        Check("社区标签原文也记住了",
              tagProfile.CommunityTags.Contains("jumpstream"), string.Join(" ", tagProfile.CommunityTags));
        Check("聊天能看到社区标签原文",
              tagProfile.Describe(includeTerms: true).Contains("社区/谱师贴的标签"));
        Check("主动评论的大白话里不会出现英文标签（不让她说黑话）",
              !tagProfile.Describe().Contains("jumpstream"), "ok");

        var weakProfile = new PatternProfile
        {
            Mode = "mania", KeyCount = 4, Notes = 1200, DurationSeconds = 130,
            AvgNps = 5, PeakNps = 7, ChordRatio = 0.0, LnRatio = 0.0,
        };
        weakProfile.ApplyCommunityTags("ln stamina", null);
        Check("本地数字不支持时忽略社区标签（只补不推翻）",
              !weakProfile.Tags.Any(t => t.StartsWith("LN")), string.Join("、", weakProfile.Tags));

        // 段位对照表（数据来自 ManiaMapAnalyser 的区间表 + rcDifficultyFormat.js，见 ManiaDan.cs 注释）
        // ⚠️ 断言的是**它自己文件里的值**：4k-rc-ext.js 里 Reform 4 low = [4.130, 4.290]
        // 🔴 注意：Classify 的输入是 **rework 难度**，不是 osu! 星级（两者完全不对等）
        Check("rework 难度查档位：4.20 → Reform 4 low",
              ManiaDan.Classify(false, 4.20) == "Reform 4 low", ManiaDan.Classify(false, 4.20));
        Check("rework 难度查档位：面图 5.10 → LN 6 那一档",
              ManiaDan.Classify(true, 5.10).StartsWith("LN 6"), ManiaDan.Classify(true, 5.10));
        Check("数值 → 档位名（照搬 numericToRcLabel）：3.0 → Reform 3 mid",
              ManiaDan.NumericToRcLabel(3.0) == "Reform 3 mid", ManiaDan.NumericToRcLabel(3.0));
        Check("数值 → 档位名：11.2 → Alpha mid/high（按它的中心点最近匹配）",
              ManiaDan.NumericToRcLabel(11.2) == "Alpha mid/high", ManiaDan.NumericToRcLabel(11.2));
        Check("档位名 → 数值（照搬 rcLabelToNumeric）：Reform 3 low → 2.6",
              Math.Abs(ManiaDan.LabelToNumeric("Reform 3 low", false) - 2.6) < 1e-9,
              ManiaDan.LabelToNumeric("Reform 3 low", false).ToString());
        Check("玩家填的档位 → 数值：alpha → 11",
              Math.Abs(ManiaDan.LabelToNumeric("alpha", false) - 11.0) < 1e-9,
              ManiaDan.LabelToNumeric("alpha", false).ToString());
        Check("LN 档位 → 数值：LN 7 low → 6.6",
              Math.Abs(ManiaDan.LabelToNumeric("LN 7 low", true) - 6.6) < 1e-9,
              ManiaDan.LabelToNumeric("LN 7 low", true).ToString());
        Check("未设置段位 → 不给任何分寸提示",
              ManiaDan.ToneHint("Reform 6 mid", false, "未设置") == "");
        Check("谱面比玩家高 1 dan 以上 → 宽松",
              ManiaDan.ToneHint("Reform 5 mid", false, "3").Contains("偏难"));
        Check("谱面比玩家低 1 dan 以上 → 严格",
              ManiaDan.ToneHint("Reform 2 low", false, "5").Contains("不算难"));
        Check("水平相符 → 不提示",
              ManiaDan.ToneHint("Reform 3 mid", false, "3") == "");
        Check("面图走 LN 档位比较：LN 9 mid 对 5 级 → 宽松",
              ManiaDan.ToneHint("LN 9 mid", true, "5").Contains("偏难"));
        Check("分寸提示写死了「别向他提段位」（不许让玩家看出来）",
              ManiaDan.ToneHint("Reform 8 high", false, "3").Contains("别自己换算档位"));

        // Sunny 移植件 vs 原版 JS（参考值来自 测试\sunny_ref\sunny_reference.json）
        if (SunnyCheck.Available)
        {
            var (sunnyMaxStar, sunnyMaxLn, sunnyCount, _) = SunnyCheck.Compare(verbose: false);
            Check($"Sunny 难度移植与它原版 JS 一致（{sunnyCount} 张合成谱）",
                  sunnyCount >= 10 && sunnyMaxStar < 1e-9 && sunnyMaxLn < 1e-9,
                  $"star 最大误差 {sunnyMaxStar:E2}，lnRatio 最大误差 {sunnyMaxLn:E2}");
        }

        // LN 窗口移植件 + .osu 解析器 vs 原版 JS（参考值来自 测试\sunny_ref\ref_dump.json）
        if (LnCheck.Available)
        {
            var (lnMaxStar, lnMaxParts, lnMaxParsed, lnCount, _) = LnCheck.Compare(verbose: false);
            Check($"LN 窗口移植与它原版 JS 一致（{lnCount} 张，含真机那张图）",
                  lnCount >= 10 && lnMaxStar < 1e-9 && lnMaxParts < 1e-9 && lnMaxParsed < 1e-9,
                  $"LN 星最大误差 {lnMaxStar:E2}，LN 段占比最大误差 {lnMaxParts:E2}，解析器最大误差 {lnMaxParsed:E2}");
        }

        // Azusa / Daniel 移植件 vs 原版 JS（就是真机卡片上那行档位的来源）
        if (AzusaCheck.Available)
        {
            var (azMaxNum, azMaxStar, danMaxStar, azCount, _) = AzusaCheck.Compare(verbose: false);
            // ⚠️ Daniel 的 star 判据只能到 1e-6：参考 JSON 被 dump_ref.mjs 的 clean() 截到 6 位小数
            //    （Daniel 的 star 是没取整的原始 double，天生带 ~5e-7 的圆整半径）。
            Check($"Azusa/Daniel 移植与它原版 JS 一致（{azCount} 张）",
                  azCount >= 10 && azMaxNum < 1e-9 && azMaxStar < 1e-9 && danMaxStar < 1e-6,
                  $"Azusa 数值最大误差 {azMaxNum:E2}，Azusa star 最大误差 {azMaxStar:E2}，Daniel star 最大误差 {danMaxStar:E2}");
        }

        // 键型分析移植件 vs 原版 JS（就是面板卡片那一大块键型的来源）
        if (PatternCheck.Available)
        {
            var (patMismatch, patCount, patDetail) = PatternCheck.Compare(verbose: false);
            Check($"键型分析移植与它原版 JS 一致（{patCount} 张）",
                  patCount >= 20 && patMismatch == 0,
                  $"不一致 {patMismatch} 处" + (patMismatch > 0 ? "：" + patDetail : ""));
        }

        // 整条难度报告的端到端对照：用**用户真机那张图**，逐项对卡片
        if (MapCheck.Available)
        {
            var (rep, repErr) = MapCheck.RunReal();
            Check("难度报告：真机那张图能算出来", rep != null, repErr);

            if (rep != null)
            {
                Check("难度报告：rework 难度 = 原版 Sunny（3.859089）",
                      Math.Abs(rep.SunnyStar - 3.859089) < 1e-6, rep.SunnyStar.ToString("F6"));
                Check("难度报告：长条占比 = 卡片 LN%（7.9168%）",
                      Math.Abs(rep.SunnyLnRatio - 0.079168) < 1e-5, rep.SunnyLnRatio.ToString("F6"));
                Check("难度报告：米档位来自 Azusa，和卡片一致（Reform 4 low）",
                      rep.RcLabel == "Reform 4 low" && rep.RcSource == "Azusa", rep.RcLabel + " / " + rep.RcSource);
                Check("难度报告：Azusa 数值 = 卡片小字 3.52",
                      rep.Numeric != null && Math.Abs(rep.Numeric.Value - 3.52) < 1e-9, rep.Numeric?.ToString("F2") ?? "null");
                Check("难度报告：面档位来自 LN 窗口（< LN 5 mid）",
                      rep.LnLabel == "< LN 5 mid", rep.LnLabel ?? "null");
                Check("难度报告：LN 窗口星数 2.805175",
                      rep.LnStar != null && Math.Abs(rep.LnStar.Value - 2.805175) < 1e-6, rep.LnStar?.ToString("F6") ?? "null");
                Check("难度报告：段落占比 RC 83.8% / HB 9.5% / Mix 6.7%（卡片左下 RC 胶囊）",
                      rep.TypePercentages.Count == 3
                      && Math.Abs(rep.TypePercentages[0].Value - 83.7926) < 0.01
                      && rep.TypePercentages[0].Key == "RC", string.Join("、", rep.TypePercentages.Select(k => $"{k.Key} {k.Value:F2}%")));
                Check("难度报告：谱面分类标签是 RC（照抄 modeTagFromLnRatio）", rep.ModeTag == "RC", rep.ModeTag);
                Check("难度报告：难度行四项齐全，且写死了图名",
                      MapDifficulty.DescribeForChat(rep).Contains("rework 难度 3.859")
                      && MapDifficulty.DescribeForChat(rep).Contains("Reform 4 low")
                      && MapDifficulty.DescribeForChat(rep).Contains("< LN 5 mid")
                      && MapDifficulty.DescribeForChat(rep).Contains("键型：Rice")
                      && MapDifficulty.DescribeForChat(rep).Contains("Bad Apple"), MapDifficulty.DescribeForChat(rep));
                Check("难度报告：真机那张图走的是 .osu 原文（不是退化路径）", rep.TextAvailable, rep.LogLine);
                Check("难度报告：报告带着「这是哪张图」的指纹（聊天取用前要核对）",
                      rep.Key == "real-chart-key", rep.Key);
                Check("难度报告：键型明细和面板卡片同源（具体类型都在）",
                      rep.PatternDetail.Contains("Minitrills") && rep.PatternDetail.Contains("Jumpstream")
                      && rep.PatternDetail.Contains("Chordjacks") && rep.PatternDetail.Contains("主类别"),
                      rep.PatternDetail);
                Check("难度行里带上了键型明细（问具体键型时能逐项答）",
                      MapDifficulty.DescribeForChat(rep).Contains("键型明细") && MapDifficulty.DescribeForChat(rep).Contains("Jumpstream"),
                      "ok");
            }

            // 退化路径必须"看得见"：读不到 .osu 原文时只能退回区间表 ——
            // ⚠️ 真机上就静默退化过一次（`GetStream` 的参数用错），日志里只有一个"来源 区间表"，
            //    查了半天。所以这里钉住：退化必须在报告和日志里留痕。
            var fallbackNotes = new List<SunnyDiff.Note>();

            for (int i = 0; i < 240; i++)
                fallbackNotes.Add(new SunnyDiff.Note(i % 4, i * 90, -1));

            var degraded = MapDifficulty.Compute(null, "Test - Map [Hard]", 4, 8, fallbackNotes, "");

            Check("读不到 .osu 原文时：明确标记退化、不许静默",
                  degraded != null && !degraded.TextAvailable && degraded.RcSource == "区间表"
                  && degraded.LogLine.Contains("没读到 .osu 原文"), degraded?.LogLine ?? "null");
        }

        // ---------- 2026-11-07：分段读谱 + 重启后侧边栏记录 ----------
        Console.WriteLine();
        Console.WriteLine("[S] 分段读谱：逐段 rework + 键型标签");

        var segNotes = new List<SunnyDiff.Note>();

        // 0–20s：4K 单键散点（8 NPS）
        for (int i = 0; i < 20 * 8; i++)
            segNotes.Add(new SunnyDiff.Note(i % 4, 2_000 + i * 125, -1));

        // 20–40s：双押（8 NPS，但每行 2 个键）
        for (int i = 0; i < 20 * 4; i++)
        {
            double t = 22_000 + i * 250;
            segNotes.Add(new SunnyDiff.Note(0, t, -1));
            segNotes.Add(new SunnyDiff.Note(3, t, -1));
        }

        // 40–52s：长条成片
        for (int i = 0; i < 24; i++)
            segNotes.Add(new SunnyDiff.Note(i % 4, 42_000 + i * 500, 42_000 + i * 500 + 420));

        // 52–70s：同列纵连
        for (int i = 0; i < 36; i++)
            segNotes.Add(new SunnyDiff.Note(i % 2, 54_000 + i * 100, -1));

        segNotes = segNotes.OrderBy(n => n.Start).ThenBy(n => n.Column).ToList();
        var segMapStar = SunnyDiff.Calculate(segNotes, 4, 8, 1.0)?.Star ?? 6;

        var segResult = ChartSegments.Analyze(segNotes, 4, 8, 1.0, segMapStar);
        Check("分段：合成谱能切出多段", segResult != null && segResult.Segments.Count >= 3,
              segResult == null ? "null" : $"{segResult.Segments.Count} 段");
        Check("分段：每段都有独立 rework 星数",
              segResult != null && segResult.Segments.All(s => s.Star > 0),
              segResult == null ? "null" : string.Join(" / ", segResult.Segments.Select(s => s.Star.ToString("F2"))));
        Check("分段：至少出现两种键型",
              segResult != null && segResult.Segments.Select(s => s.Pattern).Distinct().Count() >= 2,
              segResult == null ? "null" : string.Join(" / ", segResult.Segments.Select(s => s.Pattern)));
        Check("分段：每段都有六类键型 / 细分类 / 一句「难在哪」",
              segResult != null && segResult.Segments.All(s =>
                  PatternNames.Families.Contains(s.Family) && s.Sub.Length > 0 && s.Evaluation.Length > 0),
              segResult == null ? "null" : string.Join(" / ", segResult.Segments.Select(s => $"{s.Family}:{s.Sub}")));
        Check("分段：键型落下时能给出「第几段 + 键型 + 一句判断」的材料",
              segResult != null
              && segResult.DescribeArrival(segResult.Segments[0].StartMs + 1000).Contains("段", StringComparison.Ordinal)
              && segResult.DescribeArrival(segResult.Segments[0].StartMs + 1000).Contains(segResult.Segments[0].Pattern, StringComparison.Ordinal)
              && segResult.DescribeArrival(segResult.Segments[0].StartMs + 1000).Contains("，", StringComparison.Ordinal),
              segResult?.DescribeArrival(segResult.Segments[0].StartMs + 1000) ?? "null");
        Check("分段：双押 / 叠段能标成社区说法（轻切 / 中切 / 叠 / 切叠）",
              segResult != null && segResult.Segments.Any(s =>
                  s.Pattern.Contains("轻切", StringComparison.Ordinal)
                  || s.Pattern.Contains("中切", StringComparison.Ordinal)
                  || s.Pattern.Contains("切叠", StringComparison.Ordinal)
                  || s.Pattern.Contains("叠", StringComparison.Ordinal)),
              segResult == null ? "null" : string.Join(" / ", segResult.Segments.Select(s => s.Pattern)));
        Check("分段：当前段数据能带社区术语和段星数（但普通手感不带）",
              segResult != null
              && !segResult.DescribeAt(segResult.Segments[0].StartMs + 1000).Contains("段星", StringComparison.Ordinal)
              && segResult.DescribeAt(segResult.Segments[0].StartMs + 1000, includeData: true).Contains("段星", StringComparison.Ordinal),
              segResult?.DescribeAt(segResult.Segments[0].StartMs + 1000, includeData: true) ?? "null");
        Check("分段：背景描述不带星数/百分比（他不问就不背）",
              segResult != null
              && !segResult.DescribeBackground().Contains("rework", StringComparison.OrdinalIgnoreCase)
              && !segResult.DescribeBackground().Contains("%", StringComparison.Ordinal),
              segResult?.DescribeBackground() ?? "null");
        Check("分段：问「哪段最难」时能报段号和时间",
              (segResult?.Answer("这张图哪段最难") ?? "").Contains("第")
              && (segResult?.Answer("这张图哪段最难") ?? "").Contains("最吃力"),
              segResult?.Answer("这张图哪段最难") ?? "null");
        Check("分段：详细表里带段号、时间和 rework",
              segResult != null && segResult.DescribeDetailed().Contains("第1段")
              && segResult.DescribeDetailed().Contains("rework")
              && segResult.DescribeDetailed().Contains("整图"),
              segResult?.DescribeDetailed() ?? "null");

        // 真机参考图：xi - XaleidoscopiX [Re:7sRef]（4K 8.06★，用户 2026-11-07 给的图二）
        string xiPath = Path.Combine(findRefDir(), "real", "xi_Re7sRef.osu");

        if (File.Exists(xiPath))
        {
            var xiText = File.ReadAllText(xiPath);
            var xiParser = new OsuTextParser(xiText);
            xiParser.Process();
            var xiParsed = xiParser.GetParsedData();
            var xiNotes = new List<SunnyDiff.Note>();

            for (int i = 0; i < xiParsed.Columns.Count; i++)
            {
                bool ln = (xiParsed.NoteTypes[i] & 128) != 0;
                xiNotes.Add(new SunnyDiff.Note(xiParsed.Columns[i], xiParsed.NoteStarts[i],
                                                ln ? xiParsed.NoteEnds[i] : -1));
            }

            var xiSunny = SunnyDiff.Calculate(xiNotes, xiParsed.ColumnCount, xiParsed.Od, 1.0);
            var xiSeg = ChartSegments.Analyze(xiNotes, xiParsed.ColumnCount, xiParsed.Od, 1.0, xiSunny?.Star ?? 0);

            Check("参考图 xi [Re:7sRef]：4K / 4770 个音符 / Sunny 7.19",
                  xiParsed.ColumnCount == 4 && xiNotes.Count == 4770 && xiSunny != null
                  && Math.Abs(xiSunny.Value.Star - 7.190) < 0.01,
                  $"{xiParsed.ColumnCount}K / {xiNotes.Count} notes / {xiSunny?.Star:F3}★");
            Check("参考图 xi [Re:7sRef]：能切成 4~10 段，覆盖整张图",
                  xiSeg != null && xiSeg.Segments.Count >= 4 && xiSeg.Segments.Count <= 10
                  && xiSeg.Segments[0].StartSeconds < 10
                  && xiSeg.Segments[^1].EndSeconds > 240,
                  xiSeg == null ? "null" : $"{xiSeg.Segments.Count} 段，{ChartSegments.Clock(xiSeg.Segments[0].StartSeconds)}–{ChartSegments.Clock(xiSeg.Segments[^1].EndSeconds)}");
            Check("参考图 xi [Re:7sRef]：段星数有高低差（不是整图一个平均值）",
                  xiSeg != null && xiSeg.Segments.Max(s => s.Star) - xiSeg.Segments.Min(s => s.Star) > 0.8,
                  xiSeg == null ? "null" : $"最高 {xiSeg.Segments.Max(s => s.Star):F2} / 最低 {xiSeg.Segments.Min(s => s.Star):F2}");
            Check("参考图 xi [Re:7sRef]：长条段和切段都识别得出来（面 / HB + 中切 / 轻切）",
                  xiSeg != null
                  && xiSeg.Segments.Any(s => s.Family is "面" or "HB"
                                             || s.Pattern.Contains("面", StringComparison.Ordinal))
                  && xiSeg.Segments.Any(s => s.Pattern.Contains("中切", StringComparison.Ordinal)
                                             || s.Pattern.Contains("轻切", StringComparison.Ordinal)),
                  xiSeg == null ? "null" : string.Join(" / ", xiSeg.Segments.Select(s => s.Pattern)));
            Check("参考图 xi [Re:7sRef]：分段走向是自然语言",
                  xiSeg != null && xiSeg.Shape.Length > 0 && xiSeg.Shape.Contains("开头", StringComparison.Ordinal),
                  xiSeg?.Shape ?? "null");
        }
        else
        {
            Console.WriteLine("  [SKIP] 参考图 xi [Re:7sRef] 不在测试目录（只跑上面的合成谱）");
        }

        // 报告字段：分段信息挂到 MapDifficultyReport 上，聊天能拿到
        var segReport = new MapDifficultyReport
        {
            MapName = "xi - XaleidoscopiS [Re:7sRef]",
            SunnyStar = segMapStar,
            RcLabel = "Reform 8 mid",
            SunnyLnRatio = 0.36,
            PatternTags = "LN + 双押",
            Segments = segResult,
        };

        Check("报告：分段背景进了聊天上下文，且保留「不主动背数字」的规矩",
              segResult != null
              && MapDifficulty.DescribeForChat(segReport).Contains("分段手感")
              && MapDifficulty.DescribeForChat(segReport).Contains("背时间、星数、百分比"),
              "MapDifficulty.DescribeForChat");
        Check("报告：详细分段只在问分段时给",
              segResult != null
              && MapDifficulty.DescribeSegmentsForData(segReport).Contains("第1段")
              && !MapDifficulty.DescribeForChat(segReport).Contains("第1段 0:", StringComparison.Ordinal),
              "MapDifficulty.DescribeSegmentsForData");

        // 2026-11-07 真机：同一份分段数据，问「刚刚那坨」说看不见，问「分段 rework」又能报。
        // 修法：紧凑备查表随谱面上下文常驻，不再等特定问法；并写死「来自本地分析，不是屏幕」。
        string segIndex = MapDifficulty.DescribeSegmentsForPrompt(segReport);
        Check("分段备查：随谱面上下文常驻，且写死「不是屏幕」",
              segIndex.Contains("分段备查", StringComparison.Ordinal)
              && segIndex.Contains("第1段", StringComparison.Ordinal)
              && segIndex.Contains("不是屏幕", StringComparison.Ordinal)
              // ★ 2026-12-13：问键型时她照念 rework 数据 → 常驻备查表里**不带数字**，
              //   数字只在明确问难度时走 DescribeDetailed。
              && !segIndex.Contains("rework", StringComparison.OrdinalIgnoreCase),
              segIndex.Split('\n')[0]);
        Check("报告：问分段时由代码兜底回答，不抢整图难度",
              segResult != null
              && (MapDifficulty.AnswerDataQuestion(segReport, segReport.MapName, "这张图哪段最难") ?? "").Contains("最吃力"),
              MapDifficulty.AnswerDataQuestion(segReport, segReport.MapName, "这张图哪段最难") ?? "null");

        // 2026-11-07 真机截图：她说「这段我只能看出 6K，具体怎么排得等它落下来」——
        // 「配置 / 各个部分 / 排法」这些说法没被认成在问分段，地图上下文根本没进请求。
        Check("分段意图：认得「这段什么配置」",
              SwaetRemarkGate.AsksAboutSegments("这段什么配置"));
        Check("分段意图：认得「开头什么配置 / 刚刚过去那段什么配置」",
              SwaetRemarkGate.AsksAboutSegments("开头什么配置")
              && SwaetRemarkGate.AsksAboutSegments("刚刚过去那段什么配置"));
        Check("分段意图：认得「刚刚那坨什么配置 / drop / 高潮段」",
              SwaetRemarkGate.AsksAboutSegments("刚刚那坨是啥配置")
              && SwaetRemarkGate.AsksAboutSegments("drop 什么配置")
              && SwaetRemarkGate.AsksAboutSegments("高潮段什么配置"));
        Check("分段意图：认得「这段是什么键型」",
              SwaetRemarkGate.AsksAboutSegments("这段是什么键型"));
        Check("分段意图：认得「这段什么难度」",
              SwaetRemarkGate.AsksAboutSegments("这段什么难度"));
        Check("分段意图：认得「你分析一下各个部分什么配置」",
              SwaetRemarkGate.AsksAboutSegments("你分析一下各个部分什么配置"));
        Check("分段意图：认得「这图各个部分怎么排」",
              SwaetRemarkGate.AsksAboutSegments("这图各个部分怎么排"));
        Check("分段意图：不把「你电脑什么配置」当谱面问题",
              !SwaetRemarkGate.AsksAboutSegments("你电脑什么配置"));
        Check("分段意图：不把「前半段打得我手酸」当提问",
              !SwaetRemarkGate.AsksAboutSegments("前半段打得我手酸"));
        Check("分段问句不被误判成「整图五项报告」",
              !SwaetRemarkGate.AsksForFullReport("你分析一下这图各个部分是什么键型和难度"));
        Check("整图难度问句仍然要整份报告",
              SwaetRemarkGate.AsksForFullReport("这张图难度多少"));
        Check("分段问句不会被当成「随口评价」拦掉",
              !SwaetRemarkGate.IsBareRemark("这段什么配置"));
        string segVague = MapDifficulty.AnswerDataQuestion(segReport, segReport.MapName, "这段什么配置") ?? "";
        Check("报告：「这段什么配置」不再念整张分段表",
              segVague.Length > 0
              && !segVague.Contains("rework", StringComparison.OrdinalIgnoreCase)
              && !segVague.Contains("【", StringComparison.Ordinal)
              && !segVague.Contains("NPS", StringComparison.Ordinal)
              && segVague.Length < 240,
              segVague);

        string segNow = segResult == null
            ? ""
            : MapDifficulty.AnswerDataQuestion(segReport, segReport.MapName, "刚刚那段什么配置",
                                               default(PlayerLevel.Self),
                                               segResult.Segments[1].StartMs + 1000) ?? "";
        Check("报告：「刚刚那段什么配置」只答当前段，不念表",
              segNow.Contains("这段", StringComparison.Ordinal)
              && !segNow.Contains("rework", StringComparison.OrdinalIgnoreCase)
              && !segNow.Contains("【", StringComparison.Ordinal)
              && !segNow.Contains("段星", StringComparison.Ordinal)
              && segNow.Length < 120,
              segNow);

        string segBlob = segResult == null
            ? ""
            : MapDifficulty.AnswerDataQuestion(segReport, segReport.MapName, "刚刚那坨是啥配置",
                                               default(PlayerLevel.Self),
                                               segResult.Segments[1].StartMs + 1000) ?? "";
        Check("报告：「刚刚那坨什么配置」也能查到当前段（不再说看不见）",
              segBlob.Contains("这段", StringComparison.Ordinal)
              && !segBlob.Contains("凑近屏幕", StringComparison.Ordinal)
              && !segBlob.Contains("【", StringComparison.Ordinal),
              segBlob);

        string segDrop = segResult == null
            ? ""
            : MapDifficulty.AnswerDataQuestion(segReport, segReport.MapName, "高潮段什么配置") ?? "";
        Check("报告：「高潮段 / drop」按最炸的那段答",
              segDrop.Contains("最炸的那段", StringComparison.Ordinal) && segDrop.Contains("第", StringComparison.Ordinal),
              segDrop);

        string segAll = segResult == null
            ? ""
            : MapDifficulty.AnswerDataQuestion(segReport, segReport.MapName, "你的分段 rework 呢") ?? "";
        Check("报告：「分段 rework」逐段给键型 + 段星，不再只说半截",
              segAll.Contains("第1段", StringComparison.Ordinal)
              && segAll.Contains("约", StringComparison.Ordinal)
              && !segAll.Contains("【", StringComparison.Ordinal),
              segAll);

        string leakTable = "（凑近屏幕）这张图我按键型变化分成了 8 段：\n"
                           + "【分段数据（只有他问到分段/哪段难/第几段时才准引用；平时聊天不许背）】\n"
                           + "第1段 0:00–0:17｜开场常规｜中切 + 技｜rework 5.737（整图 6.122，低 0.38）｜NPS 21.6｜LN 21%｜双押 85%｜纵连 0%\n"
                           + "（段星数是每一段单独跑 rework 得到的，不等于整图星数。）";
        Check("泄漏闸门：认得出分段表", SwaetLeakGate.IsLeak(leakTable),
              SwaetLeakGate.Find(leakTable) ?? "null");
        Check("泄漏闸门：认得出新的「分段备查」表", SwaetLeakGate.IsLeak(segIndex),
              SwaetLeakGate.Find(segIndex) ?? "null");
        Check("泄漏闸门：分段表整段清掉（宁可走代码兜底，也不念表）",
              SwaetLeakGate.Clean(leakTable).Length == 0,
              SwaetLeakGate.Clean(leakTable));
        Check("泄漏闸门：只清内部标题、保留人话",
              SwaetLeakGate.Clean("【分段数据（测试）】\n刚刚这段是双押加碎拍。") == "刚刚这段是双押加碎拍。");
        Check("泄漏闸门：正常的一句「这段是双押」不误伤",
              !SwaetLeakGate.IsLeak("（凑近屏幕）刚刚这段是双押加碎拍，跟着节奏走，不难，就是密。"));
        Check("聊天提示：要求把分段手感接到主人的日常/打图感受上",
              Persona.BuildChatUser("这图哪段难").Contains("分段手感", StringComparison.Ordinal)
              && Persona.BuildChatUser("这图哪段难").Contains("揉在一起", StringComparison.Ordinal),
              "Persona.BuildChatUser");

        // 用户要求：重启后侧边栏不能少消息 —— 显示记录和短期记忆分开存
        Console.WriteLine();
        Console.WriteLine("[H] 重启后侧边栏记录：Transcript 独立于 History");

        string transcriptDir = Path.Combine(Path.GetTempPath(), "swaet-transcript-" + Guid.NewGuid().ToString("N"));
        int savedMaxMessagesForTranscript = SwaetMemory.MaxMessages;

        try
        {
            SwaetMemory.MaxMessages = 6;
            var transcriptMem = SwaetMemory.Load(transcriptDir);

            for (int i = 0; i < 20; i++)
                transcriptMem.AddPlayer($"第 {i} 句聊天");

            transcriptMem.AddSwaet("她回的最后一句");
            transcriptMem.Save();

            var reloaded = SwaetMemory.Load(transcriptDir);

            Check("Transcript 比 History 长（显示不被短期记忆上限切掉）",
                  reloaded.Transcript.Count > reloaded.History.Count,
                  $"Transcript={reloaded.Transcript.Count} / History={reloaded.History.Count}");
            Check("重启后第一句聊天还在（Transcript 落盘）",
                  reloaded.Transcript.Exists(m => m.Content.Contains("第 0 句聊天")),
                  $"共 {reloaded.Transcript.Count} 条");
            Check("重启后她最后一句还在",
                  reloaded.Transcript.Exists(m => m.Content.Contains("她回的最后一句")));
        }
        finally
        {
            SwaetMemory.MaxMessages = savedMaxMessagesForTranscript;
            try { Directory.Delete(transcriptDir, true); } catch { }
        }

        // 用户要求：鼠标移到展开的侧边栏上，不能选中下面的东西
        string sidebarInputSource = File.ReadAllText(Path.Combine(findSourceDir(), "SwaetSidebar.cs"));
        Check("侧边栏展开时有整屏输入盾（点击不会漏到下面，但不吃 MouseMove 以免光标消失）",
              sidebarInputSource.Contains("class InputShield", StringComparison.Ordinal)
              && (sidebarInputSource.Contains("inputShield.Show()", StringComparison.Ordinal)
                  || sidebarInputSource.Contains("((Drawable)inputShield).Show()", StringComparison.Ordinal))
              && sidebarInputSource.Contains("OnMouseDown(MouseDownEvent e)", StringComparison.Ordinal)
              && sidebarInputSource.Contains("OnHover(HoverEvent e)", StringComparison.Ordinal)
              && !sidebarInputSource.Contains("OnMouseMove(MouseMoveEvent e) => true", StringComparison.Ordinal),
              "SwaetSidebar.cs");
        Check("侧边栏显示用 Transcript（不是会被裁剪的 History）",
              sidebarInputSource.Contains("Transcript", StringComparison.Ordinal)
              && sidebarInputSource.Contains("memory?.Transcript", StringComparison.Ordinal),
              "SwaetSidebar.cs");

        Check("侧边栏收起时面板子控件不参与输入（自由立绘 / 气泡还能拖）",
              sidebarInputSource.Contains("ReceivePositionalInputAtSubTree", StringComparison.Ordinal)
              && sidebarInputSource.Contains("AlwaysPresent = true", StringComparison.Ordinal),
              "SwaetSidebar.cs");

        // 用户要求：问难度时如实报 rework 数据，不许修饰
        string diffAsk = Persona.BuildChatUser("这张图难度多少？什么段位？");
        Check("聊天提示里写死了「难度要原样报、不许美化」",
              diffAsk.Contains("原样报") && diffAsk.Contains("不许美化") && diffAsk.Contains("不许猜"));
        Check("聊天提示里区分了 rework 难度与官方星数",
              diffAsk.Contains("rework") && diffAsk.Contains("官方星数"));
        // 用户 2026-10-02 反馈：只报了 rework 难度 + 米档位，LN 和键型一句没提
        Check("聊天提示里点名了「面档位（LN）」和「键型」不许漏",
              diffAsk.Contains("面档位（LN）") && diffAsk.Contains("键型") && diffAsk.Contains("一个都不许漏"));

        // 用户反馈（2026-10-02）：「她对于问难度的判定太宽松了 —— 我随便评价几句『这图挺难的』
        // 她也会跳出 rework 的数据」→ 提示词分开写死「提问」和「感慨」，另加代码层闸门。
        Check("聊天提示里把「感慨」和「提问」分开写死了",
              diffAsk.Contains("只是在评价/感慨") && diffAsk.Contains("一个数据词都不许出现"));

        Check("问句判定：『这图挺难的』算感慨（不该念数据）", SwaetRemarkGate.IsBareRemark("这图挺难的"));
        Check("问句判定：『这图难度挺高的』也算感慨", SwaetRemarkGate.IsBareRemark("这图难度挺高的"));
        Check("问句判定：『这图难度多少？』不是感慨", !SwaetRemarkGate.IsBareRemark("这图难度多少？"));
        Check("问句判定：『这图什么段位』不是感慨", !SwaetRemarkGate.IsBareRemark("这图什么段位"));
        Check("问句判定：『这图能打吗』不是感慨", !SwaetRemarkGate.IsBareRemark("这图能打吗"));
        Check("念数据判定：带了档位/占比就是念数据",
              SwaetRemarkGate.DumpsData("米档位是 Reform 5 mid，长条占 65%")
              && SwaetRemarkGate.DumpsData("rework 难度 6.633"));
        Check("念数据判定：正常接话不算念数据",
              !SwaetRemarkGate.DumpsData("是啊，这图确实挺磨人的，稳住打。"));
        Check("感慨闸门的提醒里点名了「只是在评价」",
              SwaetRemarkGate.BuildWarning().Contains("只是在评价"));

        // 读图评论：插件轮换"这次重点看哪一类"（用户反馈：老是评价曲绘）
        string lookPrompt = Persona.BuildScene(new SwaetScene
        {
            Type = "look", Song = "x - y", Difficulty = "z",
            LookFocus = "界面本身（停在哪个界面、面板上那排键型条形）",
        });

        Check("读图提示里会点名这一类（但改成「先接话头、接不上才顺带说」——不再每次都聊曲绘）",
              lookPrompt.Contains("界面本身") && lookPrompt.Contains("先接住话头")
              && lookPrompt.Contains("曲绘**不比别的更重要**"));

        // 数字闸门：她不许编数据里没有的数字（用户截图：20984 经验 / 31609 / 5174）
        var gateAllowed = SwaetNumberGate.CollectAllowed(
            "谱面信息：星数 5.16，难度名 Determination，BPM 158，4K。rework 难度 7.310；"
            + "米档位「Reform 11 mid」；长条占比 65.0%。他打到第 60 秒，连击 5174，准度 96.77%。");

        var caught = SwaetNumberGate.FindSuspicious("你这把我 20984 经验能摸到 31609", gateAllowed);
        Check("数字闸门：编造的大数字会被抓出来",
              caught.Count == 2, string.Join("、", caught));
        Check("数字闸门：上下文里有的数字放行（5.16 / 7.310 / 5174 / 96.77）",
              SwaetNumberGate.FindSuspicious("5.16 星，rework 7.310，你 5174 连、96.77%", gateAllowed).Count == 0);
        Check("数字闸门：四舍五入也算对（96.77 → 97%）",
              SwaetNumberGate.FindSuspicious("准度 97% 呢", gateAllowed).Count == 0);
        Check("数字闸门：小数字一律放行（说两句 / 第 3 次）",
              SwaetNumberGate.FindSuspicious("我说两句，第 3 次了", gateAllowed).Count == 0);
        // 用户截图那个漏洞：7.9057 是编的，但 < 21 曾被当小数字放过去 ✗ → 现在小数一律要核对
        Check("数字闸门：编出来的小数会被抓（7.9057）",
              SwaetNumberGate.FindSuspicious("rework 难度 7.9057，面档 30 级", gateAllowed).Count == 2,
              string.Join("、", SwaetNumberGate.FindSuspicious("rework 难度 7.9057，面档 30 级", gateAllowed)));
        Check("数字闸门：数据里真有的小数放行（7.310）",
              SwaetNumberGate.FindSuspicious("rework 7.310 呢", gateAllowed).Count == 0);
        Check("数字闸门：历史里说过的数字也放行（把它当允许集合传进去）",
              SwaetNumberGate.FindSuspicious("就是那个 3000", SwaetNumberGate.CollectAllowed("榜上说 3000")).Count == 0,
              "ok");
        Check("数字闸门：时间拆开的数也算对（2:14 → 14）",
              SwaetNumberGate.FindSuspicious("才 14 秒？", SwaetNumberGate.CollectAllowed("时长 2:14")).Count == 0, "ok");
        Check("数字闸门：重生成提醒里点名了编造的数字",
              SwaetNumberGate.BuildWarning(new List<string> { "20984" }).Contains("20984"));

        // 术语闸门：数据里没有的键型词一个都不许说（用户强调「一定不要胡编乱造内容」）
        const string patternAllowed = "键型：Chordstream「Jumpstream 50.1%、Handstream 6.1%」、"
                                      + "Density「JS Density 32.5%」、Wildcard「Jacky WC 55.8%」";

        Check("术语闸门：数据里没有的键型词会被抓（jumptrill）",
              SwaetPatternGate.FindForeign("这图全是 jumptrill，手都废了", patternAllowed).Contains("Jumptrill"),
              string.Join("、", SwaetPatternGate.FindForeign("这图全是 jumptrill，手都废了", patternAllowed)));

        Check("术语闸门：数据里有的键型词放行（jumpstream / handstream / jacky wc）",
              SwaetPatternGate.FindForeign("jumpstream 和 handstream 多，还有 jacky wc", patternAllowed).Count == 0,
              string.Join("、", SwaetPatternGate.FindForeign("jumpstream 和 handstream 多，还有 jacky wc", patternAllowed)));

        Check("术语闸门：中文说法不误伤（纵连 / 双押 / 长条）",
              SwaetPatternGate.FindForeign("纵连挺多，双押也不少，长条偶尔有", patternAllowed).Count == 0);

        Check("术语闸门：数据里没有 trill 时她不许说 trill",
              SwaetPatternGate.FindForeign("这段 trill 很密", patternAllowed).Contains("Trill"));

        Check("术语闸门：数据里有 trills 时 trill 放行",
              SwaetPatternGate.FindForeign("这段 trill 很密", "Stream「Minitrills 16.7%、Trills 3.6%」").Count == 0);

        Check("术语闸门：重生成提醒里点名了乱说的键型",
              SwaetPatternGate.BuildWarning(new List<string> { "Jumptrill" }).Contains("Jumptrill"));

        var fake = new MapDifficultyReport
        {
            MapName = "xi - Freedom Dive [Four Dimensions]",
            Columns = 4,
            SunnyStar = 7.31,
            SunnyLnRatio = 0.65,
            RcLabel = "Beta mid/high",
            RcSource = "Azusa",
            Numeric = 10.9,
            LnLabel = "LN 12 mid",
            LnStar = 12.2,
            LnPartsRatio = 0.62,
            ModeTag = "Mix",
            PatternTags = "Rice（米） + chordstream（胶囊）",
        };

        fake.TypePercentages.Add(new KeyValuePair<string, double>("RC", 55.0));
        fake.TypePercentages.Add(new KeyValuePair<string, double>("LN", 45.0));

        string diffLine = MapDifficulty.DescribeForChat(fake);
        Check("难度行把要报的五项都写全了（rework + 米档位 + 面档位 + 长条占比 + 键型 + 原样报）",
              diffLine.Contains("rework 难度 7.310") && diffLine.Contains("Beta mid/high")
              && diffLine.Contains("LN 12") && diffLine.Contains("长条占比 65.0%")
              && diffLine.Contains("键型：Rice") && diffLine.Contains("原样报"), diffLine);
        Check("难度行里写死了图名（防止她拿上一张图的数据来答）",
              diffLine.Contains("Freedom Dive") && diffLine.Contains("别拿别的图的数"), diffLine.Split('的')[0]);
        Check("难度行里带上了段落占比（RC/LN 各占多少）",
              diffLine.Contains("RC 55.0%") && diffLine.Contains("LN 45.0%"), diffLine);
        Check("难度行里带上 Azusa 估的那个数值（卡片右上小字）",
              diffLine.Contains("Azusa 估 10.90"), diffLine);
        Check("档位口径对不上时，她必须如实带一句提醒",
              MapDifficulty.DescribeForChat(new MapDifficultyReport
              {
                  RcLabel = "Reform 3 mid/high", RcSource = "区间表",
                  RcNote = "面板这一支用的是另一套模型（Companella），档位会差半档到一档",
              }).Contains("另一套模型"));

        // ---- 他自报的水平（用户反馈：「问她设置里填的水平她不懂」「没有以玩家填写的数据评价打图」）----
        var selfAlpha = new PlayerLevel.Self("alpha", "10");
        var lvEasy = new MapDifficultyReport { RcLabel = "Reform 3 mid/high", RcSource = "Azusa", Numeric = 3.4, Columns = 4 };
        var lvSame = new MapDifficultyReport { RcLabel = "Alpha mid", RcSource = "Azusa", Numeric = 10.9, Columns = 4 };

        var cmpEasy = PlayerLevel.CompareTo(lvEasy, selfAlpha);
        Check("水平比较：远低于他 → 偏简单",
              cmpEasy.Ok && cmpEasy.Verdict.Contains("偏简单") && cmpEasy.Diff < -1,
              $"{cmpEasy.Verdict} / 差 {cmpEasy.Diff:F2}");

        var cmpSame = PlayerLevel.CompareTo(lvSame, selfAlpha);
        Check("水平比较：和他平时差不多",
              cmpSame.Ok && cmpSame.Verdict.Contains("差不多"), $"{cmpSame.Verdict} / 差 {cmpSame.Diff:F2}");

        Check("水平比较：他没填 → 比不了（不许硬猜档位）",
              !PlayerLevel.CompareTo(lvEasy, new PlayerLevel.Self("未设置", "未设置")).Ok);

        string lvChat = PlayerLevel.DescribeForChat(lvEasy, selfAlpha);
        Check("聊天上下文带上了他填的水平（米/面都写出来 + 这张图对他偏简单）",
              lvChat.Contains("alpha") && lvChat.Contains("10") && lvChat.Contains("偏简单"), lvChat);
        Check("聊天上下文写死了「不许编造他别的水平数据」",
              lvChat.Contains("不许") && lvChat.Contains("编"), lvChat);

        string lvComment = PlayerLevel.DescribeForComment(lvEasy, selfAlpha, 96.77, 2, 709, true);
        Check("打图评价：按他水平判断这局成绩，且写死「只许用这一行的数据」",
              lvComment.Contains("偏简单") && lvComment.Contains("比他平时差") && lvComment.Contains("只许用这一行"),
              lvComment);

        // 用户 2026-10-03：「她对用户打图的评价应该取决于当前图的 rework 难度，而不是星数」
        Check("打图评价：难度基准是这张图的 rework 难度（不是官方星数）",
              lvComment.Contains("难度基准") && lvComment.Contains("rework 难度")
              && lvComment.Contains("不许") && lvComment.Contains("官方星数"), lvComment);

        string lvNoLevel = PlayerLevel.DescribeForComment(lvEasy, new PlayerLevel.Self("未设置", "未设置"), 96, 0, 100, true);
        Check("打图评价：他没填水平时照样给 rework 难度基准（但绝不比较档位）",
              lvNoLevel.Contains("rework 难度") && lvNoLevel.Contains("别比较")
              && !lvNoLevel.Contains("偏简单") && !lvNoLevel.Contains("和他水平相当"), lvNoLevel);

        Check("打图评价：难度还没算出来时不给任何难度数字（只留规矩）",
              PlayerLevel.DescribeForComment(null, selfAlpha, 96, 0, 100, true).Contains("还没算出来")
              && !PlayerLevel.DescribeForComment(null, selfAlpha, 96, 0, 100, true).Contains("rework 难度 "));

        Check("评论提示里会带上「水平」那一段",
              Persona.BuildScene(new SwaetScene { Type = "finish", Song = "x - y", Difficulty = "z", LevelNote = lvComment })
                    .Contains("偏简单"));
        Check("难度行和它表里的档位一致（6.633 → Reform 10 mid/high，真机同值）",
              ManiaDan.Classify(false, 6.633) == "Reform 10 mid/high", ManiaDan.Classify(false, 6.633));
        // 用户真机那例：4.115 → Reform 3 high；而 LN 表最低是 4.832，所以面档位要按它自己的写法给 "< LN 5 mid"
        Check("4.115 → Reform 3 high（它表里的值）",
              ManiaDan.Classify(false, 4.115) == "Reform 3 high", ManiaDan.Classify(false, 4.115));
        Check("低于 LN 表最低档时用它自己的写法：< LN 5 mid",
              ManiaDan.Classify(true, 4.115) == "< LN 5 mid", ManiaDan.Classify(true, 4.115));
        Check("超出表范围的两端都用它的写法（< / >）",
              ManiaDan.Classify(false, 0.5).StartsWith("<")
              && ManiaDan.Classify(false, 99).StartsWith(">"),
              ManiaDan.Classify(false, 0.5) + " / " + ManiaDan.Classify(false, 99));

        // 用户 2026-10-02 反馈②：一开游戏她就评论「200 连 98.70 的 acc，还挂着两个 miss」——
        // 那是启动自检拿**假的成绩场景**（调试曲目 - SelfTest）走了一遍评论链路。
        // 这条守在源码层：插件里不许再出现那首假曲子。
        string sourceDir = findSourceDir();
        string pluginSource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "SwaetPlugin.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "SwaetPlugin.cs"))
            : "";

        Check("启动自检不再造假的打图场景（源码里不许再有「调试曲目」）",
              pluginSource.Length > 0 && !pluginSource.Contains("调试曲目"), sourceDir);
        Check("启动自检跑一次就自动关掉（不再每次开机冒话）",
              pluginSource.Contains("DebugVoiceTest = false"));

        // 真机踩过的坑：WorkingBeatmap.GetStream 要的是**文件仓库路径**，不是 BeatmapInfo.Path。
        // 这条守着 BeatmapText.cs 必须走 lazer 那套 GetPathForFile（见该类注释）。
        string beatmapTextSource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "BeatmapText.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "BeatmapText.cs"))
            : "";

        Check("读 .osu 原文用的是 lazer 的 GetPathForFile → GetStream（真机踩过静默退化）",
              beatmapTextSource.Contains("GetPathForFile"), sourceDir);

        // 用户反馈（2026-10-02）：「选歌界面对图的评价要难触发一些，停留久一些再触发，
        // 防止大量切图导致胡乱评价」—— 守在源码层：必须有停留门槛，
        // 而且**不许**再用那个会让过期时间点存活下来的 `Math.Min(nextTalkAt, candidate)`。
        string idleSource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "SwaetIdle.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "SwaetIdle.cs"))
            : "";

        Check("选歌评价有「稳定停留」门槛（防狂切图乱评价）",
              idleSource.Contains("select_dwell_ms") && idleSource.Contains("now - selectedAt < select_dwell_ms"));
        Check("换图时重置下次开口时间（不再让过期时间点存活）",
              idleSource.Contains("nextTalkAt = candidate;")
              && !idleSource.Contains("nextTalkAt = Math.Min(nextTalkAt, candidate);"));
        Check("读图重点由插件轮换（四类权重一样）",
              idleSource.Contains("look_focus") && idleSource.Contains("scene.LookFocus ="));

        // ==================== 表情（情绪调动）====================
        // 用户 2026-10-03 截图：他打出 3832 全连，她嘴里说着「（别过脸，耳朵有点红）……真的很厉害啦」，
        // 脸上却是**大笑**（pllaugh）—— 那时候应该是**害羞**（plshy）。
        const string realFinishLine = "（别过脸，耳朵有点红）咳……真的很厉害啦，3832 连一下没断。行了吧，满意了没。";

        Check("表情：真机那句「别过脸 + 耳朵有点红 + 真的很厉害啦」判成**害羞**（不是大笑）",
              SwaetEmotion.DetectFromText(realFinishLine) == "shy",
              SwaetEmotion.DetectFromText(realFinishLine) ?? "null");
        Check("表情：真的在笑才判 laugh（「夸他厉害」不再算笑）",
              SwaetEmotion.DetectFromText("哈哈哈，你这笨蛋，活该。") == "laugh"
              && SwaetEmotion.DetectFromText("这图挺厉害的。") == null,
              SwaetEmotion.DetectFromText("这图挺厉害的。") ?? "null");
        Check("表情：生气 / 难过 / 惊讶 各自还对得上",
              SwaetEmotion.DetectFromText("（叉腰）哼，谁问你了，烦不烦。") == "angry"
              && SwaetEmotion.DetectFromText("……唉，这图又没过，好委屈。") == "sad"
              && SwaetEmotion.DetectFromText("诶？这居然是 7K 的图。") == "shock",
              $"angry={SwaetEmotion.DetectFromText("（叉腰）哼，谁问你了，烦不烦。")} "
              + $"sad={SwaetEmotion.DetectFromText("……唉，这图又没过，好委屈。")} "
              + $"shock={SwaetEmotion.DetectFromText("诶？这居然是 7K 的图。")}");
        Check("表情：shy 被认成支持的表情（立绘 plshy 本来就有）",
              SwaetEmotion.IsSupported("shy") && SwaetEmotion.IsSupported("laugh"));
        Check("表情兜底：关系近（≥480）时被夸 → 害羞；关系远 → 大笑",
              SwaetEmotion.FromFavorDelta(5, 589) == "shy" && SwaetEmotion.FromFavorDelta(5, 100) == "laugh"
              && SwaetEmotion.FromFavorDelta(-3, 589) == "angry");
        Check("提示词里给了 [[emotion:shy]] 并且写死「夸他的时候别用 laugh」",
              Persona.BuildSystem(560, "", "").Contains("emotion:shy")
              && Persona.BuildSystem(560, "", "").Contains("不要**用 laugh"), "Persona 的表情表");

        // ==================== 真机实锤 2026-10-02 15:12→15:21：旧数据污染 ====================
        // 主人选着《Fractured Angel》问「这张什么难度」，她答的是《Hitsugi to Futago ~ Epsilon ~》——
        // 那条数据是她 15:12 自己编的（memory.json 里躺着），之后每问一次就原样复述一遍。
        // 下面几条守着「以后不许再发生」。
        string realAllowed = "这张图的难度：rework 难度 6.851，米档位「Alpha mid/high」，长条占比 19.5%，面档位「< LN 5 mid」";
        string poisoned = "（凑近屏幕）Hitsugi to Futago ~ Epsilon ~ 这张，米档位 Epsilon mid/high，长条占比 0.0%，键型是 Rice。";

        var tierForeign = SwaetTierGate.FindForeign(poisoned, realAllowed);
        Check("档位闸门：数据里没有的档位名（真机那条 Epsilon mid/high）会被抓出来",
              tierForeign.Count > 0
              && string.Join("|", tierForeign).ToLowerInvariant().Replace(" ", "").Contains("epsilonmid/high"),
              string.Join("、", tierForeign));
        Check("档位闸门：本图的档位名照抄不拦",
              SwaetTierGate.FindForeign("米档位 Alpha mid/high，面档位 < LN 5 mid，rework 难度 6.851。", realAllowed).Count == 0);
        Check("档位闸门：少写小档（Alpha mid）不算编",
              SwaetTierGate.FindForeign("米档位 Alpha mid", realAllowed).Count == 0);
        Check("档位闸门：数据里只给了「Epsilon」，她自己补小档就是编",
              SwaetTierGate.FindForeign("米档位 Epsilon mid/high", "主人说过：这张是 Epsilon").Count > 0);
        Check("档位闸门：主人自己提过的档位放行（别把她问懵）",
              SwaetTierGate.FindForeign("米档位 Epsilon mid", "主人说过：这张是 Epsilon mid").Count == 0);
        Check("档位闸门：重说提醒里点名「现在这张图」和「历史里别的图作废」",
              SwaetTierGate.BuildWarning(tierForeign, "DJ Raisei - Fractured Angel [x]").Contains("Fractured Angel")
              && SwaetTierGate.BuildWarning(tierForeign, "y").Contains("别的图"));

        Check("问数据判定：「这图挺难的」是感慨，不是提问",
              !SwaetRemarkGate.AsksForData("这图挺难的"));
        Check("问数据判定：「这图难度挺高的」也算感慨（用户特意举的例子）",
              !SwaetRemarkGate.AsksForData("这图难度挺高的"));
        Check("问数据判定：「这张图难度多少 / 什么段位」才算在问",
              SwaetRemarkGate.AsksForData("这张图难度多少") && SwaetRemarkGate.AsksForData("这图什么段位"));

        // 「他在问数据，她却一个数都没给」（真机 2026-10-03：问难度她反问「你要我说哪张？」）
        Check("点名叫数据：「这张图难度多少 / 什么键型」算；「这图我打得了吗」这种判断题不算",
              SwaetRemarkGate.AsksForDifficulty("这张图难度多少")
              && SwaetRemarkGate.AsksForDifficulty("这图什么键型")
              && !SwaetRemarkGate.AsksForDifficulty("这图我打得了吗"));
        Check("「报没报数据」判定：报了数的算报、反问/打岔的不算",
              SwaetRemarkGate.RecitesData("rework 难度 6.851，米档位 Alpha mid/high。")
              && SwaetRemarkGate.RecitesData("4.40 星，BPM 158。")
              && !SwaetRemarkGate.RecitesData("等下，你要我说哪张？")
              && !SwaetRemarkGate.RecitesData("挺难的啊。（别过脸）"));
        Check("「没给数据」的重说提醒点名最新那张图、并禁止反问",
              SwaetRemarkGate.BuildAnswerWarning("Fractured Angel").Contains("Fractured Angel")
              && SwaetRemarkGate.BuildAnswerWarning("x").Contains("不许反问"));

        // 「这张图多少星」→ 只报官方星数（离线实测 2026-10-03：她拿 rework 报告顶了星数，还是答非所问）
        var starReport = new MapDifficultyReport
        {
            MapName = "x - y [z]", SunnyStar = 6.633, SunnyLnRatio = 0.65,
            RcLabel = "Reform 10 mid/high", OfficialStar = 4.40,
        };

        Check("问「多少星」：判定 + 兜底都只报**官方星数**（不许拿 rework 报告顶）",
              SwaetRemarkGate.AsksForStar("这张图多少星") && SwaetRemarkGate.AsksForStar("几星啊")
              && !SwaetRemarkGate.AsksForStar("这张图难度多少")
              && (MapDifficulty.AnswerDataQuestion(starReport, "x", "这张图多少星", selfAlpha) ?? "").Contains("4.40")
              && (MapDifficulty.AnswerDataQuestion(starReport, "x", "这张图多少星", selfAlpha) ?? "").Contains("官方星数"),
              MapDifficulty.AnswerDataQuestion(starReport, "x", "这张图多少星", selfAlpha) ?? "null");

        // 漏项（用户为这个投诉过两次：「没有说出 ln 的难度和具体的键型」）
        Check("整份报告问句判定：问难度/段位要五项，只问「多少星」不逼她念五项",
              SwaetRemarkGate.AsksForFullReport("这张图难度多少？什么段位？键型呢？")
              && SwaetRemarkGate.AsksForFullReport("这图什么段位")
              && !SwaetRemarkGate.AsksForFullReport("这张图多少星？"));

        Check("整份报告问句判定：比较高低 / 问是不是，不逼她念五项（截图里的报告腔）",
              !SwaetRemarkGate.AsksForFullReport("那是不是比rework难度高？")
              && !SwaetRemarkGate.AsksForFullReport("这图比 rework 难度高吗"));

        var fullReport = new MapDifficultyReport
        {
            MapName = "x - y [z]", SunnyStar = 6.633, SunnyLnRatio = 0.65,
            RcLabel = "Reform 10 mid/high", LnLabel = "LN 10 high",
            PatternTags = "LN（面） + tech（技）",
        };

        var missingAll = MapDifficulty.MissingItems("rework 难度 6.633，米档「Reform 10 mid/high」，面档（LN）是「LN 10 high」。", fullReport);
        Check("漏项判定：漏了长条占比和键型 → 正好点名这两项",
              missingAll.Count == 2 && missingAll[0].Contains("长条占比") && missingAll[1].Contains("键型"),
              string.Join("、", missingAll));

        var missingNone = MapDifficulty.MissingItems(
            "rework 难度 6.633，米档位 Reform 10 mid/high，面档位 LN 10 high，长条占 65%，键型是 LN 加 tech。", fullReport);
        Check("漏项判定：五项都报了 → 一项都不算漏", missingNone.Count == 0, string.Join("、", missingNone));

        var missingAbbrev = MapDifficulty.MissingItems("rework 6.633，米档 Reform 10，面档 LN 10，长条 65%，键型 LN。", fullReport);
        Check("漏项判定：档位小档写简略（Reform 10 / LN 10）不算漏 —— 只有「键型」那一项算漏",
              missingAbbrev.Count == 1 && missingAbbrev[0].Contains("键型") && missingAbbrev[0].Contains("tech"),
              string.Join("、", missingAbbrev));
        Check("漏项判定：纯 LN 图（标签全是判不准的口径词）→ 不算漏（别让她反复重说）",
              MapDifficulty.MissingItems("rework 6.633，米档 Reform 10，面档 LN 10，长条 65%，键型 LN。",
                                        new MapDifficultyReport { SunnyStar = 6.633, SunnyLnRatio = 0.65, RcLabel = "Reform 10 mid/high", LnLabel = "LN 10 high", PatternTags = "LN（面）" }).Count == 0);
        Check("漏项提醒写死「一项都不许漏」并列出漏的项",
              SwaetRemarkGate.BuildMissingWarning(missingAll).Contains("一项都不许漏")
              && SwaetRemarkGate.BuildMissingWarning(missingAll).Contains("长条占比"));

        // ---- 判断题：「我能不能打」 —— 用户 2026-10-03 截图：她无脑念了一遍 rework 数据 ----
        Check("判断题判定：「我能不能打 / 打得了吗 / 打得过吗 / 这图我能打」都算判断题",
              SwaetRemarkGate.AsksJudgement("这张图我能不能打？")
              && SwaetRemarkGate.AsksJudgement("这图我打得了吗")
              && SwaetRemarkGate.AsksJudgement("这张图打得过吗")
              && SwaetRemarkGate.AsksJudgement("这图我能打"));
        // 用户 2026-10-03 第二次反馈：「问她『这图能不能打』『这图能不能行』时太容易直接贴脸 rework 数据」
        Check("判断题判定：「这图能不能行 / 行不行 / 会不会太难 / 值不值得打」也算（以前漏了）",
              SwaetRemarkGate.AsksJudgement("这图能不能行")
              && SwaetRemarkGate.AsksJudgement("这图行不行啊")
              && SwaetRemarkGate.AsksJudgement("这张图会不会太难了")
              && SwaetRemarkGate.AsksJudgement("值不值得打这张")
              && SwaetRemarkGate.AsksJudgement("这图适合我吗"));
        Check("判断题判定：真正的数据问句**不**算判断题（别把报数那题也拦了）",
              !SwaetRemarkGate.AsksJudgement("这张图难度多少？什么段位？键型呢？")
              && !SwaetRemarkGate.AsksJudgement("这张图多少星")
              && !SwaetRemarkGate.AsksJudgement("jumpstream 占多少"));

        // ---- 推荐一张图（用户 2026-10-03：「她直接按照当前选的谱难度来推荐了，不像真人的回复」）----
        Check("推荐问句判定：「推荐一张 / 打什么好 / 有什么图 / 换一张」都算",
              SwaetRemarkGate.AsksRecommendation("给我推荐一张图打吧")
              && SwaetRemarkGate.AsksRecommendation("我打什么好啊")
              && SwaetRemarkGate.AsksRecommendation("有什么图能打吗")
              && SwaetRemarkGate.AsksRecommendation("换一张吧")
              && !SwaetRemarkGate.AsksRecommendation("这张图什么难度"));

        var pool = new List<MapLibrary.Candidate>
        {
            new("Camellia - Ghost (x) [4K Insane]", "k1", 4.20, 4, DateTimeOffset.Now.AddDays(-3)),
            new("DJ Genki - Einherjar Joker (Angki) [Ragnarok]", "k2", 6.70, 4, null),
            new("Camellia - Ghost (x) [4K Hard]", "k3", 3.10, 4, null),
            new("Someone - Far Away [7K]", "k4", 4.30, 7, null),
        };

        var picked = MapLibrary.Pick(pool, 4.40, 3);
        Check("推荐候选：只挑键数对得上的（4K 的人别给他推 7K）——Pick 之前的过滤在 FromGame 里，这里核对不重复/数量",
              picked.Count == 3 && picked.Distinct().Count() == 3,
              string.Join("、", picked.ConvertAll(c => c.Name)));

        var near4k = MapLibrary.Pick(pool.Where(c => c.Keys == 4).ToList(), 4.40, 3);
        Check("推荐候选：难度接近的优先（±0.8 星内），且「他打过的」保留在列表里",
              near4k.Count == 3 && near4k.Exists(c => c.Name.Contains("Ghost (x) [4K Insane]")),
              string.Join("、", near4k.ConvertAll(c => $"{c.Name}/{c.Star:F2}")));
        Check("推荐闸门：她报出候选里的某一张 → 放行；只顾着说当前这张 → 抓住",
              MapLibrary.MentionsAny("（凑近屏幕）要不试试 DJ Genki - Einherjar Joker 那张？6.7 星你打过。", near4k)
              && !MapLibrary.MentionsAny("（凑近屏幕）就现在这张挺好呀，难度也合适。", near4k));
        Check("推荐兜底：代码点名一张候选（带星数/键数/打过没有）",
              (MapLibrary.AnswerRecommendation(near4k, true) ?? "").Contains("星")
              && (MapLibrary.AnswerRecommendation(near4k, true) ?? "").Contains("试试"));
        Check("推荐上下文：写死「只能从列表里挑、不许拿现在这张敷衍」",
              MapLibrary.Describe(near4k, true).Contains("只能从这里面挑")
              && MapLibrary.Describe(near4k, true).Contains("不许")
              && MapLibrary.Describe(new List<MapLibrary.Candidate>(), false).Contains("读不到他的谱库"));
        Check("推荐的重说提醒把候选名单列出来", MapLibrary.BuildMissedWarning(near4k).Contains("候选只有这些"));

        var judgeReport2 = new MapDifficultyReport
        {
            MapName = "BlackY - Mirrorwall [LNpai's MAXIMUM]", SunnyStar = 6.633, SunnyLnRatio = 0.65,
            RcLabel = "Reform 10 mid/high", LnLabel = "LN 10 high", PatternTags = "LN（面） + tech（技）",
        };

        string judgeLine = PlayerLevel.AnswerJudgement(judgeReport2, selfAlpha) ?? "";
        Check("代码答判断题：给判断 + 依据（rework 难度 + 他填的水平），且**不念五项报告**",
              judgeLine.Contains("打") && judgeLine.Contains("6.633")
              && (judgeLine.Contains("alpha") || judgeLine.Contains("面"))   // 面（LN）优先，用的是他填的面段位
              && MapDifficulty.MissingItems(judgeLine, judgeReport2).Count >= 3, judgeLine);
        Check("代码答判断题：他真的没填水平时，如实说不敢替他决定",
              (PlayerLevel.AnswerJudgement(judgeReport2, new PlayerLevel.Self("未设置", "未设置")) ?? "").Contains("不敢"));
        Check("代码答判断题：难度没算出来时也不瞎猜",
              (PlayerLevel.AnswerJudgement(null, selfAlpha) ?? "").Contains("还没算出难度"));

        string judged = MapDifficulty.AnswerDataQuestion(judgeReport2, "x", "这图我能不能打", selfAlpha) ?? "";
        Check("答砸了以后的兜底：判断题走判断、不走数据报告",
              judged.Contains("打") && !judged.Contains("长条占比"), judged);
        Check("答砸了以后的兜底：问数据那题仍然走五项报告",
              (MapDifficulty.AnswerDataQuestion(judgeReport2, "x", "这张图难度多少", selfAlpha) ?? "").Contains("长条占比"));
        // 用户 2026-10-03：「太容易直接贴脸 rework 数据了导致答非所问」——没问数据时兜底也不许贴报告
        Check("答砸了以后的兜底：他没问难度数据时**不许**贴五项报告",
              MapDifficulty.AnswerDataQuestion(judgeReport2, "x", "这图怎么样啊", selfAlpha) == null
              && MapDifficulty.AnswerDataQuestion(judgeReport2, "x", "这首歌叫什么名字", selfAlpha) == null);
        Check("判断题的重说提醒写死「最多提一个数、不许念五项」",
              SwaetRemarkGate.BuildJudgementWarning("x").Contains("最多提一个数")
              && SwaetRemarkGate.BuildJudgementWarning("x").Contains("不许"));

        // ---- 具体键型：必须给数（用户早就要求过「某些确切数据要答得出来」）----
        var patReport = new MapDifficultyReport
        {
            MapName = "BlackY - Mirrorwall [LNpai's MAXIMUM]", SunnyStar = 6.633, SunnyLnRatio = 0.65,
            RcLabel = "Reform 10 mid/high", LnLabel = "LN 10 high", PatternTags = "LN（面） + tech（技）",
            PatternDetail = "主类别「Minitrills Tech」；Stream「Minitrills 16.0%、Rolls 2.3%、Trills 10.4%」；"
                            + "Chordstream「Jumpstream 53.5%、Jumptrill 13.6%」",
        };

        Check("具体键型问句判定：「这图有 trill 吗 / jumpstream 占多少」算，问别的（时长）不算",
              MapDifficulty.AsksAboutPattern("这图有 trill 吗？", patReport)
              && MapDifficulty.AsksAboutPattern("jumpstream 占多少？", patReport)
              && !MapDifficulty.AsksAboutPattern("这图多长、BPM 多少", patReport));
        Check("代码答具体键型：从（和卡片同源的）明细里抄那一项的百分比",
              (MapDifficulty.SpeakPattern(patReport, "这图有 trill 吗") ?? "").Contains("Trills 10.4%"),
              MapDifficulty.SpeakPattern(patReport, "这图有 trill 吗") ?? "null");
        Check("答砸了以后的兜底：问具体键型走明细那一项（不是整份报告）",
              (MapDifficulty.AnswerDataQuestion(patReport, "x", "jumpstream 占多少", selfAlpha) ?? "").Contains("Jumpstream 53.5%"));

        // ---- 「他问难度、可这张图我这边真没数据」→ 必须如实说不知道（用户 2026-10-03）----
        Check("「如实说没有」判定：说了就放行，含糊过去不算",
              SwaetRemarkGate.SaysNoData("这张图我这边还没算出来，等算完我再说")
              && SwaetRemarkGate.SaysNoData("不知道诶，我这边没数据")
              && !SwaetRemarkGate.SaysNoData("大概七八段的图吧"));
        Check("没算出数据却没说 → 重说提醒写死「不许拿别的图顶、不许自己估」",
              SwaetRemarkGate.BuildNoDataWarning("Fractured Angel").Contains("Fractured Angel")
              && SwaetRemarkGate.BuildNoDataWarning("x").Contains("不许自己估"));

        // ---- 「她搬了别的图的名字」（真机 2026-10-02 15:46→15:48：`Murumo's Hard` 换了三张图还在复述）----
        string currentCtx = "【主人现在选中的这张图】谱面信息：星数 3.36，难度名「EXPERT」，谱师 ML-ysg，BPM 200，键位 4K。"
                            + "（这张图的难度：rework 难度 4.036，米档位「Reform 3 high」）";

        string[] oldAnswers =
        {
            "（凑近屏幕）Murumo's Hard 才 3.35 星，BPM 195 呢，榜上全是 99.99%，你还挑。",
            "（凑近屏幕）这张 3.35 星，Murumo's Hard。键型是 HB 加 chordjack，双押多，节奏碎。",
        };

        var staleNames = SwaetStaleNameGate.StaleWords(oldAnswers, currentCtx);
        Check("旧图名闸门：她以前说过、这次没给过的英文词会被认出来（Murumo）",
              staleNames.Exists(w => w.Equals("Murumo", StringComparison.OrdinalIgnoreCase)),
              string.Join("、", staleNames));
        Check("旧图名闸门：这次上下文里给过的词**不算**旧的（EXPERT / rework / Reform 都不在内）",
              !staleNames.Exists(w => w.Equals("EXPERT", StringComparison.OrdinalIgnoreCase))
              && !staleNames.Exists(w => w.Equals("rework", StringComparison.OrdinalIgnoreCase))
              && !staleNames.Exists(w => w.Equals("Reform", StringComparison.OrdinalIgnoreCase)));
        Check("旧图名闸门：她这次又搬旧图名 → 抓出来",
              SwaetStaleNameGate.FindStale("（凑近屏幕）这张 3.35 星，Murumo's Hard。键型是 HB 加 chordjack。", staleNames).Count > 0);
        Check("旧图名闸门：用的是这次给的图名 → 放行",
              SwaetStaleNameGate.FindStale("（凑近屏幕）Don't Fight The Music 这张，rework 难度 4.036，米档 Reform 3 high。", staleNames).Count == 0);
        Check("旧图名闸门：提到别的图的旧回答会被剔出这次的请求",
              SwaetStaleNameGate.ShouldDrop(oldAnswers[1], staleNames)
              && !SwaetStaleNameGate.ShouldDrop("（别过脸）歇会儿吧，我又没催你。", staleNames));
        Check("旧图名闸门的重说提醒点名现在这张图、并写死只许用这次的图名",
              SwaetStaleNameGate.BuildWarning(new List<string> { "Murumo" }, "Chroma - Don't Fight The Music [EXPERT]")
                  .Contains("Don't Fight The Music")
              && SwaetStaleNameGate.BuildWarning(new List<string> { "Murumo" }, "x").Contains("只许用这一次"));

        // ---- 不合时宜的感情台词（用户 2026-10-03：「和她讨论图的难度时她时不时蹦出一句『才没有更喜欢你』」）----
        Check("跑题闸门：认出「才没有更喜欢你」这类与问题无关的感情台词",
              SwaetOffTopicGate.FindRelationshipNoise("（脸红）……我、我才没有更喜欢你呢！").Count > 0
              && SwaetOffTopicGate.FindRelationshipNoise("（凑近屏幕）rework 难度 4.036，米档 Reform 3 high。").Count == 0);
        Check("跑题闸门：只有他问的是**游戏里的事**才拦（日常闲聊不拦）",
              SwaetRemarkGate.AsksAboutGame("这张图什么难度")
              && SwaetRemarkGate.AsksAboutGame("这图我能不能打")
              && SwaetRemarkGate.AsksAboutGame("这首歌名叫什么")
              && !SwaetRemarkGate.AsksAboutGame("今天好累啊")
              && !SwaetRemarkGate.AsksAboutGame("你在干嘛"));

        // ---- 账号问题（2026-11-07 真机：问 pp，她回「只读得到屏幕 / 账号摸不着」）----
        Check("账号问题：认出「我的玩家数据 / 我的 osumania 的 pp 多少」",
              SwaetRemarkGate.AsksAboutProfile("我的玩家数据，我的osumania的pp多少")
              && SwaetRemarkGate.AsksAboutProfile("我的总pp你看不到？")
              && SwaetRemarkGate.AsksAboutProfile("你现在去看我的账号画像")
              && SwaetRemarkGate.AsksAboutProfile("我全球排名多少")
              && SwaetRemarkGate.AsksAboutProfile("我多少pp，排名多少")
              && SwaetRemarkGate.AsksAboutProfile("我排名多少"));
        Check("账号问题：不把「这张 pp 图 / pp 谱面」当成账号",
              !SwaetRemarkGate.AsksAboutProfile("这张pp图怎么样")
              && !SwaetRemarkGate.AsksAboutProfile("pp谱面的星数")
              && !SwaetRemarkGate.AsksAboutProfile("这张图什么难度"));
        Check("账号兜底：认出「看不到 / 摸不着 / 只读得到屏幕」并接管",
              SwaetProfileAnswer.IsRefusal("这个我是真看不到，账号那页又不归我这儿。")
              && SwaetProfileAnswer.ShouldReplace("这个我是真看不到，账号那页又不归我这儿。",
                                                  "我的总pp你看不到？", "pp 11,014")
              && !SwaetProfileAnswer.ShouldReplace("你 pp 11,014，全球排名 #4,924。",
                                                   "我的总pp多少", "pp 11,014"));
        Check("账号兜底：问 pp 直接给本地画像里的 pp，不拿谱面数字顶",
              SwaetProfileAnswer.Build("昵称 Power-link（osu!mania），pp 11,014，全球排名 #4,924，acc 97.09%，时长 429.1 小时",
                                       "我的总pp你看不到？").Contains("pp 11,014")
              && !SwaetProfileAnswer.Build("昵称 Power-link（osu!mania），pp 11,014，全球排名 #4,924",
                                           "我的总pp你看不到？").Contains("rework"));
        // ---- 2026-11-08：谱面列表推荐难度 / 好友 / 4K variant ----
        const string profileWithRecommended =
            "昵称 Power-link（osu!mania），pp 11,014，推荐难度 8.07★，全球排名 #4,927，国内排名 #966，"
            + "4K pp 8,000 / 全球 #12,345 / 国内 #678，好友 123 个，acc 97.09%";

        Check("推荐难度：不再被当成「推荐一张图」",
              RecommendIntent.Classify("我的谱面推荐难度是多少") == RecommendTarget.None
              && RecommendIntent.Classify("我说谱面列表的推荐难度") == RecommendTarget.None);

        Check("推荐难度：不再要求当前图的整份五项报告",
              !SwaetRemarkGate.AsksForFullReport("我的谱面推荐难度是多少")
              && !SwaetRemarkGate.AsksForDifficulty("我的谱面推荐难度是多少"));

        Check("推荐难度 / 好友 / 4K 都归到账号问题",
              SwaetRemarkGate.AsksAboutProfile("我的谱面推荐难度是多少")
              && SwaetRemarkGate.AsksAboutProfile("我列表有多少个好友")
              && SwaetRemarkGate.AsksAboutProfile("4k模式呢"));

        Check("账号兜底：推荐难度直接报星数",
              SwaetProfileAnswer.Build(profileWithRecommended, "我的谱面推荐难度是多少").Contains("8.07★"));

        Check("账号兜底：好友数直接报个数",
              SwaetProfileAnswer.Build(profileWithRecommended, "我列表有多少个好友").Contains("123"));

        Check("账号兜底：4K 单独报 4K 排名",
              SwaetProfileAnswer.Build(profileWithRecommended, "4k模式呢").Contains("4K 全球排名 #12,345"));

        Check("账号兜底：一次问三项时三项都要报",
              SwaetProfileAnswer.Build(profileWithRecommended,
                  "我的谱面列表推荐难度是多少？顺便我有多少好友、4k排名多少") is { } compound
              && compound.Contains("8.07★") && compound.Contains("123") && compound.Contains("4K 全球排名 #12,345"));

        Check("跑题闸门的重说提醒写死「先答问题、不许提关系感情」",
              SwaetOffTopicGate.BuildWarning(new List<string> { "喜欢你" }, "x").Contains("先把他问的说清楚")
              && SwaetOffTopicGate.BuildWarning(new List<string> { "喜欢你" }, "x").Contains("不许"));

        // ---- 提示词分模式：他问正事时**不喂样例台词**（那句「才没有更喜欢你」就是样例）----
        string sysAnswer = Persona.BuildSystem(560, "", "", answerMode: true);
        string sysCasual = Persona.BuildSystem(560, "", "", answerMode: false);

        Check("问正事时的 system prompt：不喂这一档的样例台词",
              !sysAnswer.Contains("你这一档平时说话的语气")
              && sysAnswer.Contains("他正在问你**游戏里的事**"), sysAnswer.Split('\n')[2]);
        Check("问正事时的 system prompt：写死「不许提关系/感情/害羞/撒娇」",
              sysAnswer.Contains("不许**在回答里提关系、感情、害羞、撒娇") || sysAnswer.Contains("感情、害羞、撒娇"),
              sysAnswer.Split('\n')[3]);
        Check("日常闲聊时的 system prompt：不再塞现成台词，改由【当前关系】给分寸",
              !sysCasual.Contains("你这一档平时说话的语气")
              && sysCasual.Contains("不许套现成台词")
              && sysCasual.Contains("你这一档说话的分寸"));
        Check("闲聊 prompt 里没有「主人：… / 她：…」的成对示例（否则会被整句照抄）",
              !sysCasual.Contains("主人：") && !sysCasual.Contains("她："));

        string sysNow = Persona.BuildSystem(1000, "", "");
        int nowAt = sysNow.IndexOf("【现在】", StringComparison.Ordinal);
        string nowLine = nowAt >= 0 ? sysNow.Substring(nowAt, Math.Min(60, sysNow.Length - nowAt)) : "";

        Check("system 带「现在几点」（她半夜不会再说「这么早就睡」）",
              nowAt >= 0 && nowLine.Contains("点"), nowLine.Split('\n')[0]);
        Check("「现在」用中文写，不把阿拉伯数字塞进 system（免得数字闸门放行）",
              nowLine.Length > 0 && !nowLine.Any(char.IsDigit), nowLine.Split('\n')[0]);

        Check("闲聊 system 有「像真人聊天」这一节（先接话 / 别每句拐回游戏 / 少写括号动作）",
              sysCasual.Contains("【像真人聊天") && sysCasual.Contains("不要每句都提游戏")
              && sysCasual.Contains("括号动作是调味"));
        Check("人设：按用户对话模板写死「先反应、短句、站队、具体关心」，但不给现成句子",
              sysCasual.Contains("【照这种对话的感觉说", StringComparison.Ordinal)
              && sysCasual.Contains("先给一个当下反应", StringComparison.Ordinal)
              && sysCasual.Contains("先站他这边", StringComparison.Ordinal)
              && sysCasual.Contains("不总结、不升华", StringComparison.Ordinal)
              && !sysCasual.Contains("这么能保", StringComparison.Ordinal)
              && !sysCasual.Contains("这人脑子有病", StringComparison.Ordinal)
              && !sysCasual.Contains("要我抱抱你吗", StringComparison.Ordinal),
              "Persona 对话感觉卡");
        Check("闲聊 system 教她按情绪接网络口语，但不给「关键词 → 固定回答」对照表",
              sysCasual.Contains("听得懂他随口甩的网络话")
              && sysCasual.Contains("别背固定接法")
              && sysCasual.Contains("黑 / 黑我")
              && !sysCasual.Contains("他「草」→你")
              && !sysCasual.Contains("别当数字"));
        Check("闲聊 system 写死：他说「我女朋友」时先对这个人有反应（不许跳过）",
              sysCasual.Contains("我女朋友") && sysCasual.Contains("别跳过这个人"));
        Check("闲聊 system 写死：没有「正在打 / 这一局」的上下文时，不许假设他在打图",
              sysCasual.Contains("就是他现在没打图") && sysCasual.Contains("别当管家"));
        Check("闲聊 system 写死：上一句问过的问题不原样再问一遍",
              sysCasual.Contains("上一句问过的问题"));
        Check("闲聊 system 写死：她没上过班 / 没坐过地铁，别编自己的现实经历",
              sysCasual.Contains("没上过班、没坐过地铁"));
        Check("闲聊 system 写死：别为了夸他改事实（凉了别说成热的）",
              sysCasual.Contains("别为了夸他 / 安慰他改事实"));
        Check("闲聊 system 写死：他刚下班/刚回来时先问累不累、吃没吃，别问开不开图",
              sysCasual.Contains("先问累不累、吃没吃"));
        Check("闲聊 system 写死：他说要睡/晚安时先道别，别把上一句拖回来",
              sysCasual.Contains("先好好道别"));
        Check("闲聊 system 写死：说喜欢他别只说他打图的样子",
              sysCasual.Contains("别只说他打图的样子"));

        // ---- 2026-11-21：不再喂成对示例（用户：「不要识别到关键词就触发定式回答」）----
        Check("闲聊版没有成对示例（只给分寸，让她按记忆现说）",
              !sysCasual.Contains("你平时怎么接话") && !sysCasual.Contains("主人："),
              sysCasual.Split('\n').Length + " 行");
        Check("问正事版也没有游戏示例，只留「先答清楚」的规则",
              !sysAnswer.Contains("再陪我一会儿") && !sysAnswer.Contains("他问正事时你怎么接")
              && sysAnswer.Contains("先把他的问题答清楚"));
        Check("两档语气仍由【当前关系】区分（冷/热描述不同，不靠示例）",
              Persona.BuildSystem(20, "", "").Contains("关系非常差")
              && Persona.BuildSystem(1000, "", "").Contains("彻底离不开主人")
              && !Persona.BuildSystem(20, "", "").Contains("彻底离不开主人"));

        // ---- 2026-12-05：情绪 / 好感要落到「这一句怎么说」（用户：没看出区别）----
        SwaetEmotionState.Reset();
        string sysCalm = Persona.BuildSystem(560, "", "");
        Check("平静时不留情绪口气", !sysCalm.Contains("这一句的口气"), sysCalm.Length + " 字");

        SwaetEmotionState.ApplyEvent("headpat");
        string sysShy = Persona.BuildSystem(560, "", "");
        Check("害羞写进 system 末尾的口气指令（结巴 / 改口）",
              sysShy.Contains("这一句的口气") && sysShy.Contains("结巴"));

        SwaetEmotionState.ApplyEvent("lowhp");
        string sysShock = Persona.BuildSystem(560, "", "");
        Check("换情绪口气跟着换（惊讶 → 先短反应）",
              sysShock.Contains("先给一个短反应") && !sysShock.Contains("结巴"));

        SwaetEmotionState.Reset();
        Check("好感档位写进收尾分寸（讨厌 ≠ 离不开）",
              Persona.BuildSystem(20, "", "").Contains("不许主动关心")
              && Persona.BuildSystem(1000, "", "").Contains("完全不掩饰黏人")
              && !Persona.BuildSystem(20, "", "").Contains("完全不掩饰黏人"));

        // ⚠️ 这条最重要：示例里**不许有阿拉伯数字 / 键型词 / 档位名 / 机制词** ——
        //    数字闸门、键型闸门、档位闸门的「允许集合」都是从 system 里取的，示例写进去就等于永久放行。
        var allExamples = new List<string>();

        foreach (int f in new[] { 0, 100, 200, 300, 400, 500, 600, 700, 800, 900, 1000 })
        foreach (var (ask, reply) in SwaetLines.ExampleExchanges(f))
            allExamples.Add(ask + "｜" + reply);

        foreach (var (ask, reply) in SwaetLines.AnswerExchanges())
            allExamples.Add(ask + "｜" + reply);

        foreach (var (sceneText, line) in SwaetLines.GameplayExchanges())
            allExamples.Add(sceneText + "｜" + line);

        Check("打图评论示例：按模板给短反应（断连 / 难段 / 连击 / acc / FC / 状态）",
              SwaetLines.GameplayExchanges().Count >= 6
              && SwaetLines.GameplayExchanges().Any(e => e.Line.Contains("唔……断了，可惜", StringComparison.Ordinal))
              && SwaetLines.GameplayExchanges().Any(e => e.Line.Contains("要我抱抱你吗", StringComparison.Ordinal)),
              string.Join(" | ", SwaetLines.GameplayExchanges().Select(e => e.Line)));

        string sysComment = Persona.BuildSystem(560, "", "", commentMode: true);
        Check("打图评论版 system：只给评论分寸，不喂固定短句",
              sysComment.Contains("你在旁边看他打图", StringComparison.Ordinal)
              && sysComment.Contains("不要报整份数据", StringComparison.Ordinal)
              && !sysComment.Contains("场面：刚断连", StringComparison.Ordinal)
              && !sysComment.Contains("你平时怎么接话", StringComparison.Ordinal),
              $"打图评论 system {sysComment.Length} 字");

        string[] banned = { "长条", "双押", "纵连", "散点", "米档", "面档", "rework", "规则", "权重", "阈值", "话题锁", "算法", "参数", "记忆块", "插件", "代码" };

        Check("示例里一个阿拉伯数字都没有（否则数字闸门会永久放行那些数）",
              allExamples.All(x => !x.Any(char.IsDigit)), allExamples.Count + " 条示例");
        Check("示例里没有键型词 / 档位名 / 机制词（否则对应闸门的允许集合被污染）",
              allExamples.All(x => !banned.Any(x.Contains)));
        Check("十档里每一档都能取到示例（不会某档拿到空列表）",
              new[] { 0, 100, 200, 300, 400, 500, 600, 700, 800, 900, 1000 }
                  .All(f => SwaetLines.ExampleExchanges(f).Count >= 3));

        // ---- 2026-11-07：场合判断 + 情境示例 ----
        Console.WriteLine();
        Console.WriteLine("[D] 场合判断 + 情境示例");

        var stComfort = SwaetDialogueState.From("今天被老板骂了");
        Check("场合：倾诉 → comfort / 低 / 被听见",
              stComfort.Intent == DialogueIntent.Comfort
              && stComfort.Emotion == "低"
              && stComfort.Want == "被听见"
              && stComfort.Tags.Contains("listen")
              && stComfort.Card.Contains("先站他这边", StringComparison.Ordinal),
              stComfort.LogLine() + "｜" + stComfort.Card);

        var stBanter = SwaetDialogueState.From("草");
        Check("场合：吐槽 → banter", stBanter.Intent == DialogueIntent.Banter, stBanter.LogLine());

        var stGossip = SwaetDialogueState.From("妈的，今天看见一个人在街上随机找人问：美元还是神秘礼物？");
        Check("场合：离谱见闻 → banter（先接梗再追问，不当成问事）",
              stGossip.Intent == DialogueIntent.Banter
              && stGossip.Card.Contains("先接住这个梗", StringComparison.Ordinal),
              stGossip.LogLine() + "｜" + stGossip.Card);

        var stApology = SwaetDialogueState.From("我是不是该和他道歉啊");
        Check("场合：问要不要道歉 → comfort（先站他这边，不劝大度）",
              stApology.Intent == DialogueIntent.Comfort
              && stApology.Card.Contains("别劝大度", StringComparison.Ordinal),
              stApology.LogLine() + "｜" + stApology.Card);

        var stFix = SwaetDialogueState.From("你记错了");
        Check("场合：纠正 → correction", stFix.Intent == DialogueIntent.Correction, stFix.LogLine());

        var stScreenshot = SwaetDialogueState.From("不是啊，pp图的概念是 rework 星数比实际星数低");
        Check("场合：截图里的「不是啊」→ 纠正，不套答题版",
              stScreenshot.Intent == DialogueIntent.Correction
              && !Persona.BuildSystem(560, "", "", answerMode: true, state: stScreenshot)
                         .Contains("他正在问你**游戏里的事**", StringComparison.Ordinal),
              stScreenshot.LogLine());

        var stData = SwaetDialogueState.From("这张图难吗");
        Check("场合：问图 → data", stData.Intent == DialogueIntent.Data, stData.LogLine());

        var stFull = SwaetDialogueState.From("这图什么难度");
        Check("场合：整图难度 → full report",
              stFull.Intent == DialogueIntent.Data && stFull.FullReport,
              stFull.LogLine() + "｜" + stFull.Card);

        string sysFull = Persona.BuildSystem(560, "", "", state: stFull);
        Check("整图难度：写死该报的项报全，但不给会漏项的示例",
              sysFull.Contains("该报的项按上下文报全", StringComparison.Ordinal)
              && !sysFull.Contains("他问整图难度时你怎么接", StringComparison.Ordinal)
              && !sysFull.Contains("有点顶，主要在后半段", StringComparison.Ordinal),
              "Persona.BuildSystem(fullReport)");

        var stNight = SwaetDialogueState.From("晚安");
        Check("场合：道别 → goodnight", stNight.Intent == DialogueIntent.Goodnight, stNight.LogLine());

        var stCasual = SwaetDialogueState.From("今天吃什么");
        Check("场合：日常 → casual", stCasual.Intent == DialogueIntent.Casual, stCasual.LogLine());

        var stConfused = SwaetDialogueState.From("这句话什么意思");
        var stQuestion = SwaetDialogueState.From("?");
        Check("场合：没听懂 / 追问上一句 → confused，不是吐槽",
              stConfused.Intent == DialogueIntent.Confused
              && stQuestion.Intent == DialogueIntent.Confused
              && stConfused.Card.Contains("上一句"), stConfused.LogLine());

        var stHello = SwaetDialogueState.From("hello");
        Check("场合：短招呼 → 回复上限跟着变短",
              stHello.Intent == DialogueIntent.Casual
              && stHello.MirrorMax > 0
              && stHello.MirrorMax <= 34,
              stHello.LogLine() + $" mirror={stHello.MirrorMax}");

        string helloTrimmed = SwaetLength.FitShort("在呢。刚才那句我记着了，我尽量说得自然些，别像个念稿的。", 18, 1.35);
        Check("说话：短招呼不会被回成小作文", helloTrimmed == "在呢。", helloTrimmed);

        Check("说话：自我解释 / 念稿腔会被清掉",
              SwaetVoiceGate.Clean("在呢。刚才那句我记着了，我尽量说得自然些，别像个念稿的。") == "在呢。",
              SwaetVoiceGate.Clean("在呢。刚才那句我记着了，我尽量说得自然些，别像个念稿的。"));

        Check("说话：助手腔会换成短口语",
              SwaetVoiceGate.Clean("我理解你，你可以试试先休息。") == "懂，要不先休息。",
              SwaetVoiceGate.Clean("我理解你，你可以试试先休息。"));

        Check("说话形状：一轮只做一件事 + 长度跟他走写进了 system",
              Persona.BuildSystem(560, "", "").Contains("一轮只做一件事", StringComparison.Ordinal)
              && Persona.BuildSystem(560, "", "").Contains("长度跟他走", StringComparison.Ordinal));

        Check("说人话：说事实，不教比喻（2026-11-21 用户第 3 条）",
              Persona.BuildSystem(560, "", "").Contains("手慢了就说手慢了", StringComparison.Ordinal)
              && Persona.BuildSystem(560, "", "").Contains("别用「手散了 / 白攒了 / 跟节拍 / 挺顺的」", StringComparison.Ordinal));

        // ---- 2026-11-07：省 token，但不砍问正事的能力 ----
        Console.WriteLine();
        Console.WriteLine("[T] token 优化：闲聊短版 / 正事全版 / 记忆与历史上限");

        string sysCasualNow = Persona.BuildSystem(560, "", "");
        Check("省 token：闲聊版不带完整报数据长文",
              !sysCasualNow.Contains("说人话（尤其是聊图", StringComparison.Ordinal)
              && sysCasualNow.Contains("说人话（闲聊版", StringComparison.Ordinal),
              $"闲聊 system {sysCasualNow.Length} 字");

        string sysAnswerNow = Persona.BuildSystem(560, "", "", answerMode: true);
        Check("省 token：问正事仍带完整报数据长文",
              sysAnswerNow.Contains("说人话（尤其是聊图", StringComparison.Ordinal)
              && sysAnswerNow.Contains("不许自造名词短语", StringComparison.Ordinal),
              $"答题 system {sysAnswerNow.Length} 字");

        var tokenMem = new SwaetMemory();

        for (int i = 0; i < 20; i++)
            tokenMem.LongTerm.Add("长期记忆条目" + i);

        string imp = tokenMem.ImportantBlock(maxLongTerm: 10);
        int longTermLines = imp.Split('\n').Count(l => l.StartsWith("- ", StringComparison.Ordinal));

        Check("省 token：长期记忆最多取十条", longTermLines <= 10, $"长期记忆行 {longTermLines}");

        var capMem = new SwaetMemory();

        for (int i = 0; i < 15; i++)
        {
            capMem.AddPlayer("问" + i);
            capMem.AddSwaet("答" + i);
        }

        var capped = capMem.SnapshotForRequest(10);

        Check("省 token：历史只发最近十条，而且从主人开始",
              capped.Count <= 10 && (capped.Count == 0 || capped[0].IsUser),
              $"历史 {capped.Count} 条");

        // ---- 2026-11-07：上下文选择器 + 输出评审 ----
        Console.WriteLine();
        Console.WriteLine("[C] 上下文选择器 + 输出评审");

        var ctxParts = new List<SwaetContextAssembler.Part>
        {
            new() { Name = "当前话题", Text = new string('甲', 100), Priority = 100 },
            new() { Name = "旧事", Text = new string('乙', 300), Priority = 10, Optional = true },
        };

        string pickedContext = SwaetContextAssembler.Assemble(ctxParts, 150, out var droppedParts);

        Check("选择器：预算不够时保留当前话题、丢掉低优先级旧事",
              pickedContext.Contains('甲') && !pickedContext.Contains('乙') && droppedParts.Contains("旧事"),
              $"留下 {pickedContext.Length} 字，丢掉 {string.Join("、", droppedParts)}");

        var ctxParts2 = new List<SwaetContextAssembler.Part>
        {
            new() { Name = "当前话题", Text = "甲", Priority = 100 },
            new() { Name = "旧事", Text = "乙", Priority = 10, Optional = true },
        };

        string kept = SwaetContextAssembler.Assemble(ctxParts2, 150, out var droppedParts2);

        Check("选择器：预算够时两块都保留",
              kept.Contains('甲') && kept.Contains('乙') && droppedParts2.Count == 0,
              kept);

        // ★ 2026-11-21（用户：聊天弱）：闲聊最该保留的两块，预算再紧也不能丢
        var recallParts = new List<SwaetContextAssembler.Part>
        {
            new() { Name = "她刚才说过的话", Text = new string('话', 120), Priority = 88, Optional = false },
            new() { Name = "最近开头", Text = new string('开', 80), Priority = 87, Optional = false },
            new() { Name = "活动记录", Text = new string('活', 400), Priority = 70, Optional = true },
        };

        string keptRecall = SwaetContextAssembler.Assemble(recallParts, 150, out var droppedRecall);

        Check("上下文：预算再紧，她刚说过的话 / 最近开头也不丢（接话优先）",
              keptRecall.Contains('话') && keptRecall.Contains('开')
              && !keptRecall.Contains('活') && droppedRecall.Contains("活动记录"),
              $"留下 {keptRecall.Length} 字，丢掉 {string.Join("、", droppedRecall)}");

        var goodReview = SwaetCritic.Review("在呢。");
        Check("评审：正常句可以进记忆",
              goodReview.MemoryWorthy && !goodReview.Changed,
              goodReview.Text);

        var metaReview = SwaetCritic.Review("在呢。刚才那句我记着了，我尽量说得自然些，别像个念稿的。");
        Check("评审：自我解释被清掉，清完仍可进记忆",
              metaReview.Changed && metaReview.Text == "在呢。" && metaReview.MemoryWorthy,
              metaReview.Text);

        var leakReview = SwaetCritic.Review("【分段数据（测试）】\n第1段 0:00–0:17｜开场｜中切｜rework 5.7｜NPS 21");
        Check("评审：内部数据不进记忆",
              !leakReview.MemoryWorthy && leakReview.Text.Length == 0,
              $"worthy={leakReview.MemoryWorthy} text={leakReview.Text}");

        var aiReview = SwaetCritic.Review("作为 AI 我没有身体，不能陪你打图。");
        Check("评审：自我机制说明不进记忆",
              !aiReview.MemoryWorthy && aiReview.Issue.Contains("自我机制", StringComparison.Ordinal),
              aiReview.Issue);

        Check("管线已接进正式路径",
              File.ReadAllText(Path.Combine(sourceDir, "SwaetBrain.cs")).Contains("SwaetContextAssembler.Assemble")
              && File.ReadAllText(Path.Combine(sourceDir, "SwaetBrain.cs")).Contains("SwaetCritic.Review"),
              "SwaetBrain.cs");
        Check("打图评论真的走「打图评论版」system（不会拿恋爱示例去评图）",
              File.ReadAllText(Path.Combine(sourceDir, "SwaetBrain.cs"))
                  .Contains("commentMode: gameplayComment", StringComparison.Ordinal)
              && File.ReadAllText(Path.Combine(sourceDir, "SwaetBrain.cs"))
                  .Contains("scene.Type is \"start\" or \"finish\"", StringComparison.Ordinal),
              "SwaetBrain.cs");

        var comfortPick = SwaetExampleBank.Pick(stComfort);
        Check("情境示例：倾诉会挑到 comfort 标签",
              comfortPick.Count > 0 && comfortPick.Any(e => e.Tags.Contains("comfort")),
              string.Join(" / ", comfortPick.Select(e => e.User)));

        var dataPick = SwaetExampleBank.Pick(stData);
        Check("情境示例：问图会挑到 data 标签",
              dataPick.Count > 0 && dataPick.Any(e => e.Tags.Contains("data")),
              string.Join(" / ", dataPick.Select(e => e.User)));

        var stReq = SwaetDialogueState.From("帮我推荐一张");
        var reqPick = SwaetExampleBank.Pick(stReq);
        Check("情境示例：让她做事会挑到 request 标签",
              stReq.Intent == DialogueIntent.Request
              && reqPick.Count > 0 && reqPick.Any(e => e.Tags.Contains("request")),
              stReq.LogLine() + "｜" + string.Join(" / ", reqPick.Select(e => e.User)));

        string bankText = string.Join("\n", SwaetExampleBank.All.Select(e => e.User + "｜" + e.Reply));
        Check("情境示例：有用户模板里的朋友冲突 / 离谱见闻接法",
              bankText.Contains("这人脑子有病", StringComparison.Ordinal)
              && bankText.Contains("你没必要道歉", StringComparison.Ordinal)
              && bankText.Contains("妈的社会实验来了", StringComparison.Ordinal),
              "SwaetExampleBank");
        Check("情境示例：没有阿拉伯数字（否则闸门允许集合被污染）",
              !bankText.Any(char.IsDigit));
        Check("情境示例：没有键型 / 档位 / 机制词",
              !banned.Any(bankText.Contains));

        string sysComfort = Persona.BuildSystem(560, "", "", state: stComfort);
        Check("场合卡进 system，但不再附成对示例",
              sysComfort.Contains("这一句的场合", StringComparison.Ordinal)
              && sysComfort.Contains("先接住", StringComparison.Ordinal)
              && !sysComfort.Contains("骂你什么了", StringComparison.Ordinal)
              && !sysComfort.Contains("再陪我一会儿", StringComparison.Ordinal),
              "Persona.BuildSystem(state)");

        // ---- 2026-11-07：隐藏场景变量（玩家在干什么 / 是否正在聊） ----
        Console.WriteLine();
        Console.WriteLine("[S] 隐藏场景变量 + 自动开口闸门");

        long situationNow = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        var situationMem = new SwaetMemory();
        situationMem.History.Add(new ChatMessage("user", "这图啥难度") { AtMs = situationNow - 10_000 });
        situationMem.History.Add(new ChatMessage("assistant", "有点顶，主要在后半段。") { AtMs = situationNow - 8_000 });
        situationMem.History.Add(new ChatMessage("user", "不是，pp图是 rework 星数比实际星数低") { AtMs = situationNow - 3_000 });

        var sit = SwaetSituation.Capture(situationMem, true, "打图中", situationNow, 72);

        Check("场景变量：打图中 + 他刚说过话 = 正在聊",
              sit.Activity == PlayerActivity.Playing && sit.ConversationActive && sit.SecondsSinceUser < 5,
              sit.LogLine());

        Check("场景变量：这一轮没聊完 → 自动评论先压住",
              sit.ShouldHoldAutoComment("section", interactive: false, out string sitWhy)
              && sitWhy.Contains("还在跟你说话", StringComparison.Ordinal),
              sitWhy);

        Check("场景变量：安静 45 秒后恢复自动评论",
              !SwaetSituation.Capture(situationMem, true, "打图中", situationNow + 60_000, 132).ConversationActive);

        Check("场景变量：聊天时提示「先接他这句话」",
              sit.DescribeForPrompt(proactive: false).Contains("先接他这句话", StringComparison.Ordinal),
              sit.DescribeForPrompt(proactive: false).Split('\n').Last());

        Check("场景变量：主动开口时提示「不适合插嘴」",
              sit.DescribeForPrompt(proactive: true).Contains("不适合主动插嘴", StringComparison.Ordinal),
              sit.DescribeForPrompt(proactive: true).Split('\n').Last());

        Check("场景变量：选歌界面识别得出来",
              SwaetSituation.Capture(null, false, "选歌界面", situationNow).Activity == PlayerActivity.SongSelect);

        Check("场景变量接进评论 / 主动搭话（源码级）",
              File.ReadAllText(Path.Combine(sourceDir, "SwaetBrain.cs")).Contains("SwaetSituation.ShouldHoldAutoComment")
              && File.ReadAllText(Path.Combine(sourceDir, "SwaetIdle.cs")).Contains("SwaetSituation.ConversationActive()"),
              "SwaetBrain.cs / SwaetIdle.cs");

        string sidebarSource = File.ReadAllText(Path.Combine(sourceDir, "SwaetSidebar.cs"));

        Check("自动评论的显示样式与正常对话一致（不再半透明 / 专属标记）",
              !sidebarSource.Contains("她 · 打图", StringComparison.Ordinal)
              && !sidebarSource.Contains("new Color4(255, 239, 247, 6)", StringComparison.Ordinal),
              "SwaetSidebar.cs");

        Check("舞台说明：开头的（凑近屏幕）会被清掉",
              SwaetVoiceGate.Clean("（凑近屏幕）官方星数 7.44 星") == "官方星数 7.44 星",
              SwaetVoiceGate.Clean("（凑近屏幕）官方星数 7.44 星"));

        // 2026-11-07 用户：最近几个版本她的性格被洗掉了。
        // 旧出口闸门把「别过脸 / 小声 / 撇嘴」也当舞台说明删，傲娇全没了。
        Check("人设：情绪动作（别过脸 / 小声 / 撇嘴）不会被出口闸门洗掉",
              SwaetVoiceGate.Find("（别过脸）……谁要你夸了。") == null
              && SwaetVoiceGate.Clean("（别过脸）……谁要你夸了。") == "（别过脸）……谁要你夸了。"
              && SwaetVoiceGate.Clean("（小声）再说一遍。") == "（小声）再说一遍。");
        Check("人设：亲近档示例恢复「嘴硬但没躲」的动作，而不是普通朋友腔",
              SwaetLines.ExampleExchanges(1000).Any(e => e.Char.Contains("（别过脸）"))
              && SwaetLines.ExampleExchanges(1000).Any(e => e.Char.Contains("讨厌")),
              string.Join(" | ", SwaetLines.ExampleExchanges(1000).Select(e => e.Char)));
        Check("人设：system 里有「性格底线（不是客服）」且写死会嘴硬 / 会委屈",
              Persona.BuildSystem(1000, "", "").Contains("【性格底线（不是客服）】")
              && Persona.BuildSystem(1000, "", "").Contains("会嘴硬")
              && Persona.BuildSystem(1000, "", "").Contains("不是无条件道歉"));

        Check("ONLINE 胶囊会随桌宠总开关 / API Key 变，不是写死的绿字",
              sidebarSource.Contains("onlinePill.SetState(\"OFFLINE\"")
              && sidebarSource.Contains("onlinePill.SetState(\"未连接\"")
              && sidebarSource.Contains("!config.Enabled")
              && File.ReadAllText(Path.Combine(sourceDir, "SwaetSidebarTheme.cs")).Contains("public void SetState"));

        Check("人设：解释词 / 成语时写死不许编出处、作者、影视作品",
              Persona.BuildSystem(1000, "", "").Contains("不许编出处")
              && Persona.BuildSystem(1000, "", "").Contains("上一句"),
              "Persona.cs");

        Check("客服 / 总结腔会被认出来，正常接话不会误伤",
              SwaetVoiceGate.AssistantTone("建议你先休息，注意休息，别太累了。") != null
              && SwaetVoiceGate.AssistantTone("我理解你的感受，你可以试着放松一点。") != null
              && SwaetVoiceGate.AssistantTone("累就先躺着，我在边上。") == null
              && SwaetVoiceGate.AssistantTone("又断了？手别急。") == null);

        Check("她没查却说「我查了 / 搜不到」会被认出来，聊天当场补搜",
              SwaetWeb.ClaimsSearch("我查了一下，网上说这图很难")
              && SwaetWeb.LooksLikeSearchRefusal("我搜不到这个名字")
              && !SwaetWeb.LooksLikeSearchRefusal("这图长条挺多的")
              && File.ReadAllText(Path.Combine(sourceDir, "SwaetBrain.cs")).Contains("补搜"));

        Check("万能评论模板：四段式会被认出来",
              SwaetCommentGate.FindBoilerplate("中间这段挺密的，你手还跟得上，acc 没掉，就是那 1 miss 有点可惜") != null,
              SwaetCommentGate.FindBoilerplate("中间这段挺密的，你手还跟得上，acc 没掉，就是那 1 miss 有点可惜"));

        // ---- 2026-11-07：游戏内对话改行为 ----
        Console.WriteLine();
        Console.WriteLine("[B] 游戏内行为设定");

        SwaetBehavior.ResetForTests();
        Check("行为：以后回答短一点 → 短回复开关",
              SwaetBehavior.TryHandle("以后回答短一点", out string bShort)
              && SwaetBehavior.ShortReplies
              && bShort.Contains("短", StringComparison.Ordinal),
              bShort);

        Check("行为：打图时别念数据 → 数据分寸 + 打图条件",
              SwaetBehavior.TryHandle("打图的时候别念数据", out string bData)
              && SwaetBehavior.PromptBlock().Contains("打图的时候", StringComparison.Ordinal)
              && SwaetBehavior.PromptBlock().Contains("别主动念数据", StringComparison.Ordinal),
              bData);

        Check("行为：以后叫我阿辰 → 持久称呼",
              SwaetBehavior.TryHandle("以后叫我阿辰", out string bName)
              && SwaetBehavior.PromptBlock().Contains("阿辰", StringComparison.Ordinal),
              bName);

        Check("行为：以后别用「轻切」→ 禁用词",
              SwaetBehavior.TryHandle("以后别用‘轻切’", out string bWord)
              && SwaetBehavior.PromptBlock().Contains("轻切", StringComparison.Ordinal),
              bWord);

        Check("行为：查询设定能列出当前规矩",
              SwaetBehavior.TryHandle("你都记了什么设定", out string bList)
              && bList.Contains("阿辰", StringComparison.Ordinal)
              && bList.Contains("短", StringComparison.Ordinal),
              bList);

        Check("行为：刚才那条不算 → 撤销最后一条",
              SwaetBehavior.TryHandle("刚才那条不算", out string bUndo)
              && !SwaetBehavior.PromptBlock().Contains("轻切", StringComparison.Ordinal),
              bUndo);

        Check("行为：以后别熬夜不是改她，别误判",
              !SwaetBehavior.TryHandle("以后别熬夜", out _));

        Check("行为：这局别主动说话不抢现有临时请求",
              !SwaetBehavior.TryHandle("这局别主动说话", out _));

        Check("行为：以后别主动说话 → 主动开口开关",
              SwaetBehavior.TryHandle("以后别主动说话", out _)
              && SwaetBehavior.BlocksProactive);

        string behaviorPath = Path.Combine(Path.GetTempPath(), "swaet-behavior-" + Guid.NewGuid().ToString("N") + ".json");
        SwaetBehavior.SaveTo(behaviorPath);
        SwaetBehavior.ResetForTests();
        SwaetBehavior.LoadFrom(behaviorPath);

        Check("行为：设定落盘后能读回",
              SwaetBehavior.BlocksProactive
              && SwaetBehavior.PromptBlock().Contains("别主动开口", StringComparison.Ordinal),
              behaviorPath);

        SwaetBehavior.ResetForTests();

        try
        {
            File.Delete(behaviorPath);
        }
        catch
        {
            // 测试临时文件，删不掉也不影响
        }

        // ---- 2026-11-07：对话反馈闭环 ----
        Console.WriteLine();
        Console.WriteLine("[F] 对话反馈：好例子进示例库 / 坏例子进清单");

        string feedbackDir = Path.Combine(Path.GetTempPath(), "swaet-feedback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(feedbackDir);

        string feedbackJson = Path.Combine(feedbackDir, "feedback.json");
        string feedbackBad = Path.Combine(feedbackDir, "feedback_bad.md");

        SwaetFeedback.ResetForTests();
        SwaetFeedback.Load(feedbackJson, feedbackBad);

        var fbMem = new SwaetMemory();
        fbMem.AddPlayer("今天被老板骂了");
        fbMem.AddSwaet("啊……骂你什么了？");

        Check("反馈：夸上一句 → 好例子进示例库",
              SwaetFeedback.TryHandle("刚才那句不错", fbMem, out string fbGood)
              && SwaetFeedback.GoodCount == 1
              && SwaetExampleBank.Learned.Count == 1
              && SwaetExampleBank.Pick(SwaetDialogueState.From("今天被老板骂了"))
                                      .Any(e => e.Reply.Contains("骂你什么了", StringComparison.Ordinal)),
              fbGood);

        Check("反馈：问数量能直接答",
              SwaetFeedback.TryHandle("你收到多少反馈", fbMem, out string fbQuery)
              && fbQuery.Contains("好的", StringComparison.Ordinal)
              && fbQuery.Contains("要改的", StringComparison.Ordinal),
              fbQuery);

        fbMem.AddPlayer("这图难吗");
        fbMem.AddSwaet("这张图 rework 6.2，NPS 18。");

        Check("反馈：不像人话 → 坏例子落成清单",
              SwaetFeedback.TryHandle("刚才那句不像人话", fbMem, out string fbBad)
              && SwaetFeedback.BadCount == 1
              && File.Exists(feedbackBad)
              && File.ReadAllText(feedbackBad).Contains("rework", StringComparison.Ordinal),
              fbBad);

        Check("反馈：坏例子不会进示例库",
              SwaetExampleBank.Learned.Count == 1,
              $"learned={SwaetExampleBank.Learned.Count}");

        SwaetFeedback.Save();
        SwaetFeedback.ResetForTests();

        Check("反馈：重置后清空运行时示例",
              SwaetFeedback.GoodCount == 0 && SwaetExampleBank.Learned.Count == 0);

        SwaetFeedback.Load(feedbackJson, feedbackBad);

        Check("反馈：落盘后好例子能读回",
              SwaetFeedback.GoodCount == 1
              && SwaetExampleBank.Learned.Count == 1
              && SwaetFeedback.BadCount == 1,
              $"{SwaetFeedback.GoodCount}/{SwaetFeedback.BadCount}");

        SwaetFeedback.ResetForTests();

        try
        {
            Directory.Delete(feedbackDir, recursive: true);
        }
        catch
        {
            // 测试临时目录，删不掉也不影响
        }

        // ---- 账号画像不能被上下文预算丢掉（2026-11-07 真机：pp 明明有，她却说看不到）----
        var accountMem = new SwaetMemory
        {
            Profile = "昵称 Power-link（osu!mania），pp 11,014，全球排名 #4,924，国内排名 #964，acc 97.09%，时长 429.1 小时",
            ProfileUpdatedAt = DateTimeOffset.Now.ToUnixTimeMilliseconds(),
        };

        // 故意塞满低优先级内容，逼预算超掉；账号块必须仍然出现。
        for (int i = 0; i < 30; i++)
            accountMem.Notes.Add($"第{i}条旧笔记：他以前提过一些不重要的小事，用来把上下文预算撑爆。");

        string accountBlock = SwaetBrain.BuildMemoryBlock(accountMem);
        Check("账号画像单独成块、不可丢：预算爆了也要带上 pp",
              accountBlock.Contains("pp 11,014")
              && accountBlock.Contains("【主人账号（本地 osu! 登录账号读到的，不是屏幕"),
              accountBlock.Contains("pp 11,014") ? "ok" : "丢了");
        Check("账号画像不再跟「账号/笔记」一起被当成可丢块",
              accountMem.ProfileBlock().Contains("pp 11,014")
              && !accountMem.NotesBlock(includeProfile: false).Contains("pp 11,014"));

        // ---- 长期记忆只列一遍（以前重复 20 行 / 1229 字，占 system 的 14%）----
        var dupMem = new SwaetMemory();
        dupMem.LongTerm.Add("主人喜欢在深夜打长条图");
        dupMem.LongTerm.Add("主人讨厌被催睡觉");
        dupMem.History.Add(new ChatMessage("user", "今天有点累"));
        dupMem.Notes.Add("主人最近在练一张图");

        string dupBlock = SwaetBrain.BuildMemoryBlock(dupMem);
        Check("长期记忆在 system 里**只列一遍**（① 和【长期记忆】不再各列一次）",
              dupMem.LongTerm.All(l => dupBlock.Split(l).Length - 1 == 1),
              $"出现过 {dupBlock.Split("主人喜欢在深夜打长条图").Length - 1} 次");
        Check("跳过重复以后，笔记块照常还在（只是长期记忆那份不重复）",
              dupBlock.Contains("主人最近在练一张图") && dupBlock.Contains("① 你长期记得的事"));
        Check("NotesBlock 自己默认仍列长期记忆（其它调用方行为不变）",
              dupMem.NotesBlock().Contains("主人喜欢在深夜打长条图"));

        // ---- 当前话题优先（用户 2026-10-24 第 2 条：「让当前聊天的话题回复权重大一些」）----
        long topicNowMs = DateTimeOffset.Now.ToUnixTimeMilliseconds();

        var topicMem = new SwaetMemory();
        topicMem.LongTerm.Add("主人喜欢深夜打图");
        topicMem.History.Add(new ChatMessage("user", "我在想学校的事", weight: 4.0) { AtMs = topicNowMs - 300000 });
        topicMem.History.Add(new ChatMessage("assistant", "那你打算怎么办？", weight: 3.0) { AtMs = topicNowMs - 240000 });
        topicMem.History.Add(new ChatMessage("user", "我在想要不要请假", weight: 4.0) { AtMs = topicNowMs - 60000 });
        topicMem.AddScene("[打完] 某张图 4.7★");

        string curTopic = topicMem.CurrentTopicBlock();
        string topicBlock = SwaetBrain.BuildMemoryBlock(topicMem);

        Check("记忆块**最前面**就是【你们此刻正在聊的话题】（排在长期记忆之前）",
              topicBlock.Contains("此刻正在聊的话题")
              && topicBlock.IndexOf("此刻正在聊的话题") < topicBlock.IndexOf("① 你长期记得的事"),
              topicBlock.Substring(0, Math.Min(26, topicBlock.Length)));
        Check("当前话题只取**真聊天**：打图事件不进，末尾那条还没被回答的话也不重复列",
              curTopic.Contains("我在想学校的事") && curTopic.Contains("那你打算怎么办")
              && !curTopic.Contains("我在想要不要请假") && !curTopic.Contains("打完"),
              curTopic.Split('\n')[1]);
        Check("当前话题块写死「不许另起话题」+「话题和游戏无关时别提连击/准度」",
              curTopic.Contains("不许另起话题") && curTopic.Contains("连击")
              && curTopic.Contains("永远优先"));

        // 真机导出时抓到的坑：打了一晚上图之后，历史尾巴上只剩几小时前的聊天，
        // 那段被当成"此刻正在聊"摆到了【最高优先级】（里面是「帮我查一下 osu!lazer 最新版本」）。
        var staleMem = new SwaetMemory();
        staleMem.History.Add(new ChatMessage("user", "帮我看看明天南宁什么天气", weight: 4.0) { AtMs = topicNowMs - 3L * 3600 * 1000 });
        staleMem.History.Add(new ChatMessage("assistant", "好，我看看。", weight: 3.0) { AtMs = topicNowMs - 3L * 3600 * 1000 + 60000 });

        Check("几小时前的旧对话**不算**「此刻正在聊的话题」（打图途中不该被叫去接旧话题）",
              staleMem.CurrentTopicBlock().Length == 0
              && !SwaetBrain.BuildMemoryBlock(staleMem).Contains("【你们此刻正在聊的话题（"),
              $"msgs={staleMem.CurrentTopicMessages().Count} len={staleMem.CurrentTopicBlock().Length}");

        var recMem = new SwaetMemory();
        recMem.History.Add(new ChatMessage("user", "推荐我打什么键型", weight: 4.0) { AtMs = topicNowMs - 19L * 24 * 3600 * 1000 });
        recMem.History.Add(new ChatMessage("user", "明天不去学校", weight: 4.0) { AtMs = topicNowMs - 60000 });

        string recBlock = recMem.ImportantBlock(6);
        Check("同等权重下「刚刚说过的」排在 19 天前的重话前面（近因加成）",
              recBlock.IndexOf("明天不去学校") < recBlock.IndexOf("推荐我打什么键型"),
              recBlock.Split('\n').FirstOrDefault(l => l.StartsWith("- ")) ?? recBlock);

        var skipMem = new SwaetMemory();
        skipMem.History.Add(new ChatMessage("user", "我在想学校的事", weight: 4.0) { AtMs = topicNowMs - 300000 });
        skipMem.History.Add(new ChatMessage("assistant", "嗯？", weight: 3.0) { AtMs = topicNowMs - 200000 });
        skipMem.History.Add(new ChatMessage("user", "我在想要不要请假", weight: 4.0) { AtMs = topicNowMs - 60000 });

        string skipBlock = SwaetBrain.BuildMemoryBlock(skipMem);
        Check("当前话题里逐字列过的话，不会在「先依据这些」那块再列一遍",
              skipBlock.Split("我在想学校的事").Length - 1 == 1,
              $"出现 {skipBlock.Split("我在想学校的事").Length - 1} 次");

        // ---- 滚动摘要（用户 2026-10-24 第 1 条）----
        var summaryMem = new SwaetMemory();

        for (int i = 0; i < 30; i++)
        {
            string text = i % 2 == 0 ? $"第{i}句：我今天在忙学校的事" : $"第{i}句：那你别太累了";
            summaryMem.History.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", text, weight: 3.0)
            {
                AtMs = topicNowMs - (30 - i) * 60000L,
            });
        }

        Check("滚动摘要：旧聊天攒够、而且最近 12 条不动时才触发",
              SwaetSummary.ShouldUpdate(summaryMem)
              && SwaetSummary.PickBatch(summaryMem).Count == SwaetSummary.MaxBatch
              && SwaetSummary.PickBatch(summaryMem)[0].Content.Contains("第0句"),
              $"batch={SwaetSummary.PickBatch(summaryMem).Count}");

        string summaryUser = SwaetSummary.BuildUser(summaryMem, SwaetSummary.PickBatch(summaryMem));
        Check("摘要请求同时带「旧摘要」和「这一批对话」，并写死不许编",
              summaryUser.Contains("已有的更早摘要") && summaryUser.Contains("这一批新对话")
              && summaryUser.Contains("主人：") && SwaetSummary.SystemPrompt.Contains("不许编"),
              summaryUser.Split('\n')[0]);

        var summaryBatch = SwaetSummary.PickBatch(summaryMem);
        int summaryLen = SwaetSummary.Apply(summaryMem, "摘要：他最近在忙学校的事，说好晚上一起打图。", summaryBatch);

        Check("摘要写回记忆，并覆盖到这一批的最后一条",
              summaryLen > 0 && summaryMem.RollingSummary.Contains("学校的事")
              && summaryMem.SummaryUntilMs == summaryBatch[^1].AtMs
              && !SwaetSummary.ShouldUpdate(summaryMem),
              $"len={summaryLen} until={summaryMem.SummaryUntilMs}");

        string summaryBlock = SwaetSummary.Block(summaryMem);
        Check("摘要块进 system 时标明「更早以前 / 不是原话」",
              summaryBlock.Contains("更早以前") && summaryBlock.Contains("不是原话")
              && summaryBlock.Contains("学校的事"), summaryBlock);

        Check("摘要清洗：去掉「摘要：」和行首符号，太长会截断",
              SwaetSummary.Clean("摘要：\n- 他最近在忙\n- 晚上打图") == "他最近在忙 晚上打图"
              && SwaetSummary.Clean(new string('啊', 2000)).Length <= SwaetSummary.MaxChars + 1,
              SwaetSummary.Clean("摘要：\n- 他最近在忙\n- 晚上打图"));

        // ★ 真机 17:54/17:56/17:58 三次重启都把同一批对话重新摘要了一遍：
        //   Load() 只拷了 History/Notes/LongTerm/Profile，**没拷 RollingSummary/SummaryUntilMs**。
        string memDir = Path.Combine(Path.GetTempPath(), "swaet_mem_load_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(Path.Combine(memDir, "swaet"));
        File.WriteAllText(Path.Combine(memDir, "swaet", "memory.json"),
                          "{\"History\":[],\"Notes\":[],\"LongTerm\":[],\"RollingSummary\":\"旧摘要还在\","
                          + "\"SummaryUntilMs\":123456,\"summaryVersion\":1,\"mood\":{\"happy\":0.7},\"moodAtMs\":0}",
                          System.Text.Encoding.UTF8);

        var loadedMem = SwaetMemory.Load(memDir);
        Check("读档会带回滚动摘要 / 摘要游标 / 心情（否则每次重启都从头摘要一遍）",
              loadedMem.RollingSummary == "旧摘要还在" && loadedMem.SummaryUntilMs == 123456
              && Math.Abs(SwaetMood.ScoreOf("happy") - 0.7) < 0.01,
              $"summary={loadedMem.RollingSummary} until={loadedMem.SummaryUntilMs} happy={SwaetMood.ScoreOf("happy"):F2}");

        try { Directory.Delete(memDir, true); } catch { }
        SwaetMood.Reset();

        // ---- 按天话题日记（2026-11-20 用户：「上周和她聊的话题无法被记得了」）----
        // 真机：11-20 22:32 他问「你还记得之前和你聊的那个哲学问题吗」，她答「我这边真没这个印象」；
        // 而 11-14 23:57 那句「按唯物主义…意识…」还在 memory.json 里。
        var diaryMem = new SwaetMemory();
        var diaryDay = DateTime.Today.AddDays(-6);
        long diaryAt = new DateTimeOffset(diaryDay.AddHours(23).AddMinutes(57)).ToUnixTimeMilliseconds();

        var diaryLine = new ChatMessage("assistant", "按唯物主义这个说法，物质条件重新凑齐，意识就会跟着出现。",
                                        diaryDay.ToString("MM-dd") + " 23:57", "chat")
        {
            AtMs = diaryAt,
        };

        Check("话题日记：真聊天按天记下来（她自己说的话也记）",
              SwaetTopicDiary.Remember(diaryMem, diaryLine)
              && diaryMem.DayLog.Count == 1
              && SwaetTopicDiary.LinesOf(diaryMem, diaryDay).Count == 1
              && SwaetTopicDiary.LinesOf(diaryMem, diaryDay)[0].StartsWith("你：", StringComparison.Ordinal)
              && SwaetTopicDiary.LinesOf(diaryMem, diaryDay)[0].Contains("唯物主义"),
              string.Join(" | ", SwaetTopicDiary.LinesOf(diaryMem, diaryDay)));

        var diaryScene = new ChatMessage("user", "[miss 15] KOAN Sound - Vibrant 5.05★", "", "scene")
        {
            AtMs = diaryAt + 60000,
        };
        var diaryDump = new ChatMessage("assistant", "连击 218 / acc 97.2% / miss 0", "", "chat")
        {
            AtMs = diaryAt + 120000,
        };

        Check("话题日记：打图场景和她念过的数据不进日记（免得「上周聊过什么」全是成绩）",
              !SwaetTopicDiary.Remember(diaryMem, diaryScene)
              && !SwaetTopicDiary.Remember(diaryMem, diaryDump)
              && SwaetTopicDiary.LinesOf(diaryMem, diaryDay).Count == 1,
              $"条数={SwaetTopicDiary.LinesOf(diaryMem, diaryDay).Count}");

        var diaryBackfill = new SwaetMemory();
        diaryBackfill.History.Add(new ChatMessage("user", "你还记得之前和你聊的那个哲学问题吗", "", "chat")
        {
            AtMs = diaryAt - 3600000,
        });
        diaryBackfill.History.Add(new ChatMessage("assistant", "哲学问题？我这边真没这个印象。", "", "chat")
        {
            AtMs = diaryAt - 3500000,
        });

        Check("话题日记：读档时从短期历史回填（11-14 那批只剩在 History 里）",
              SwaetTopicDiary.Backfill(diaryBackfill) == 2 && diaryBackfill.DayLog.Count == 1,
              $"回填 {diaryBackfill.DayLog.Count} 天");

        Check("话题日记：认得出「他在问以前」的话",
              SwaetTopicDiary.LooksLikeRecallQuestion("你还记得之前和你聊的那个哲学问题吗")
              && SwaetTopicDiary.LooksLikeRecallQuestion("上周我们都聊了什么")
              && SwaetTopicDiary.LooksLikeRecallQuestion("上次那个话题还没说完")
              && !SwaetTopicDiary.LooksLikeRecallQuestion("今天天气怎么样")
              && !SwaetTopicDiary.LooksLikeRecallQuestion("这张图多少星"));

        var (lastWeekFrom, lastWeekTo) = SwaetTopicDiary.Range("上周聊了什么", new DateTime(2026, 11, 20));
        Check("话题日记：「上周」= 上周一到周日（2026-11-20 是周五 → 11-09～11-15）",
              lastWeekFrom == new DateTime(2026, 11, 9) && lastWeekTo == new DateTime(2026, 11, 15),
              $"{lastWeekFrom:MM-dd}～{lastWeekTo:MM-dd}");

        string diaryBlock = SwaetTopicDiary.BuildBlock(diaryMem, "你还记得之前聊的哲学问题吗", true);
        Check("话题日记：问以前时把当天的话题（含她自己说的唯物主义）整块列进 system",
              diaryBlock.Contains("以前聊过的事") && diaryBlock.Contains("唯物主义")
              && diaryBlock.Contains("不许再说"),
              diaryBlock);

        Check("话题日记：没问以前时只带最近两天，不翻旧账",
              SwaetTopicDiary.BuildBlock(diaryMem, "今天天气怎么样", false).Length == 0);

        string diarySystem = SwaetBrain.BuildMemoryBlock(diaryMem, "你还记得之前和你聊的那个哲学问题吗");
        Check("BuildMemoryBlock：问以前时必须带上话题日记",
              diarySystem.Contains("以前聊过的事") && diarySystem.Contains("唯物主义"),
              diarySystem.Length > 120 ? diarySystem[..120] : diarySystem);

        Check("摘要口径 v1：要求保留「聊过的话题」和日期（旧口径只留偏好，话题被丢光）",
              SwaetSummary.SystemPrompt.Contains("聊过的话题")
              && SwaetSummary.SystemPrompt.Contains("日期")
              && SwaetSummary.CurrentVersion >= 1);

        // 旧口径的摘要在读档时要清空 + 游标归零，否则 11-14 那批会被「已覆盖」永久跳过。
        string verDir = Path.Combine(Path.GetTempPath(), "swaet_mem_ver_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(Path.Combine(verDir, "swaet"));
        File.WriteAllText(Path.Combine(verDir, "swaet", "memory.json"),
                          "{\"History\":[],\"Notes\":[],\"LongTerm\":[],\"RollingSummary\":\"主人叫 Ekiro，玩音游\","
                          + "\"SummaryUntilMs\":1795185099879}",
                          System.Text.Encoding.UTF8);

        var verMem = SwaetMemory.Load(verDir);
        Check("旧口径摘要（没有话题）读档时清空、游标归零，按新口径重滚",
              verMem.RollingSummary == "" && verMem.SummaryUntilMs == 0,
              $"summary={verMem.RollingSummary} until={verMem.SummaryUntilMs}");

        try { Directory.Delete(verDir, true); } catch { }
        SwaetMood.Reset();

        // ---- 思考强度：聊天 / 打图评价共用一档（用户 2026-10-24 第 1 条）----
        string thinkPanelSource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "SwaetSettingsSidebar.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "SwaetSettingsSidebar.cs"))
            : "";
        string thinkClientSource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "DeepSeekClient.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "DeepSeekClient.cs"))
            : "";

        Check("面板写明「思考强度（聊天与评价统一）」+「两条路共用」",
              thinkPanelSource.Contains("思考强度（聊天与评价统一）") && thinkPanelSource.Contains("两条路共用"), sourceDir);
        Check("请求日志会标出是哪条路（聊天 / 打图评价 / 重说 / 压缩记忆），以后能核对两边同档",
              thinkClientSource.Contains("origin") && thinkClientSource.Contains("请求接口")
              && File.ReadAllText(Path.Combine(sourceDir, "SwaetBrain.cs")).Contains("origin: \"打图评价\"")
              && File.ReadAllText(Path.Combine(sourceDir, "SwaetBrain.cs")).Contains("origin: \"聊天\""),
              sourceDir);
        Check("思考档位只有**一份**配置（聊天和评价不可能各走一套）",
              !typeof(SwaetConfig).GetProperties().Any(p => p.Name.Contains("Thinking") && p.Name != "ThinkingLevel"
                                                            && p.Name != "ThinkingApiMode" && p.Name != "ThinkingOn"
                                                            && p.Name != "ThinkingSupported" && p.Name != "DisableThinking"));

        string unknown = MapDifficulty.UnknownForChat("DJ Raisei - Fractured Angel (Game Ver.) [remity_'s Scattered Serenity]", false);
        Check("没算出难度时：上下文写死「如实说不知道、不许拿别的图的数顶」",
              unknown.Contains("如实说不知道") && unknown.Contains("不许") && unknown.Contains("Fractured Angel"), unknown);

        var speakReport = new MapDifficultyReport
        {
            MapName = "x - y [z]", SunnyStar = 6.851, SunnyLnRatio = 0.195,
            RcLabel = "Alpha mid/high", Numeric = 10.9, LnLabel = "< LN 5 mid", PatternTags = "HB（面米混合）",
        };

        string speak = MapDifficulty.SpeakForChat(speakReport);
        Check("代码如实报的那句带齐五项（rework + 米 + 面 + 长条占比 + 键型）",
              speak.Contains("rework 难度 6.851") && speak.Contains("Alpha mid/high")
              && speak.Contains("< LN 5 mid") && speak.Contains("长条占比 19.5%") && speak.Contains("键型 HB"), speak);
        Check("代码如实报的那句是「能说出口的句子」，不是给她看的指令",
              !speak.Contains("不许") && !speak.Contains("照抄"), speak);

        Check("他在问数据而她答砸了 → 代码用真数据兜底",
              MapDifficulty.AnswerDataQuestion(speakReport, "x - y [z]", "这张图难度多少") == speak);
        Check("他在问数据但没算出难度 → 如实说没算出来（不瞎猜）",
              (MapDifficulty.AnswerDataQuestion(null, "x - y [z]", "这张图什么段位") ?? "").Contains("没算出来"));
        Check("他只是感慨 → 代码不插嘴（留给原来的兜底台词）",
              MapDifficulty.AnswerDataQuestion(speakReport, "x - y [z]", "这图挺难的") == null);

        Check("记忆卫生：念难度数据的旧回答被认出来（含「档位/占比/键型」或裸档位名）",
              SwaetMemory.IsDataDump(poisoned)
              && SwaetMemory.IsDataDump("（凑近屏幕）Hitsugi to Futago ~ Epsilon ~，你提的我都记得。")
              && !SwaetMemory.IsDataDump("（别过脸）耐力不好还盯着那张图打，歇会儿吧。"));

        var memGate = new SwaetMemory();
        memGate.History.Add(new ChatMessage("user", "这张什么难度"));
        memGate.History.Add(new ChatMessage("assistant", "（凑近屏幕）米档位 Epsilon mid/high，长条占比 0.0%。"));
        memGate.History.Add(new ChatMessage("user", "我耐力不好"));
        memGate.History.Add(new ChatMessage("assistant", "（别过脸）歇会儿吧，我又没催你。"));
        memGate.History.Add(new ChatMessage("user", "这张什么难度"));

        var snap = memGate.SnapshotForRequest();
        Check("记忆卫生：请求快照里没有任何「念数据的旧回答」",
              snap.Count == 4 && !snap.Exists(m => m.Role == "assistant" && m.Content.Contains("Epsilon")),
              string.Join(" | ", snap.ConvertAll(m => m.Role + ":" + m.Content)));
        Check("念数据的旧回答**原位换成占位句**（不删轮次，下一句才接得上「刚才那张」）",
              snap.Exists(m => m.Role == "assistant" && m.Content.Contains("报过那张图的数据")),
              string.Join(" | ", snap.ConvertAll(m => m.Content)));
        Check("记忆卫生：「别重复」清单里也没有旧数据（否则等于给她看范文）",
              !memGate.RecentLinesBlock().Contains("Epsilon") && memGate.RecentLinesBlock().Contains("歇会儿吧"),
              memGate.RecentLinesBlock());

        memGate.PurgeDataDumps();
        Check("记忆卫生：读档时顺手把已经被污染的记忆文件清干净（主人的话不动）",
              memGate.History.Count == 4 && !memGate.History.Exists(m => m.Content.Contains("Epsilon mid/high")),
              memGate.History.Count.ToString());

        // ---- 源码层：这几条都是"取用前核对指纹"，靠行为测不到（要真机对象），所以钉源码 ----
        string watcherSource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "GameplayWatcher.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "GameplayWatcher.cs"))
            : "";
        string brainSource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "SwaetBrain.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "SwaetBrain.cs"))
            : "";
        string memorySource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "SwaetMemory.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "SwaetMemory.cs"))
            : "";
        string levelSource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "PlayerLevel.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "PlayerLevel.cs"))
            : "";

        Check("BuildMemoryBlock 会带上滚动摘要，并每帧检查要不要更新（源码级）",
              brainSource.Contains("SwaetSummary.Block(memory)")
              && brainSource.Contains("MaybeUpdateRollingSummary")
              && SwaetSummary.ShouldUpdate(summaryMem) == false,
              "SwaetBrain.cs / SwaetSummary.cs");

        // 2026-11-20：摘要以前是「可选、优先级 65」，一天日志里被预算丢了 81 次。
        Check("摘要和话题日记在上下文里的优先级是写死的（摘要必带、问以前时日记必带）",
              brainSource.Contains("add(\"滚动摘要\", summary, 89, false)")
              && brainSource.Contains("SwaetTopicDiary.BuildBlock(memory, currentText, recallQuestion)")
              && brainSource.Contains("recallQuestion ? 97 : 74"),
              "SwaetBrain.cs");

        Check("打图计时用 GameplayClockContainer.CurrentTime，不再用进程级的 player.Time",
              watcherSource.Contains("GameplayClockContainer")
              && watcherSource.Contains("CurrentTime")
              && !watcherSource.Contains("player?.Time.Current")
              && !watcherSource.Contains("score?.Time.Current"), "GameplayWatcher.cs");
        Check("SoloPlayer 被认成打图中；打图 / 进图加载中 SwaetIdle 不主动闲聊",
              idleSource.Contains("plugin.Watcher?.InGameplay")
              && idleSource.Contains("osu.Game.Screens.Play.")
              && idleSource.Contains("inPlayerLoader")
              && idleSource.Contains("inGameplay || inResults || inPlayerLoader"), "SwaetIdle.cs");
        Check("图内问题不再走自动联网（开头什么配置 / 刚刚过去那段什么配置）",
              brainSource.Contains("mapTalkNow")
              && brainSource.Contains("!mapTalkNow")
              && brainSource.Contains("AsksAboutSegments(text)"), "SwaetBrain.cs");

        Check("选歌换图时连难度报告一起清掉（不能只清文本）",
              idleSource.Contains("report = null;") && idleSource.Contains("r.Key != key"), "SwaetIdle.cs");
        Check("打图那条路取报告前也核对指纹", watcherSource.Contains("r.Key != key"), "GameplayWatcher.cs");
        Check("聊天上下文：没算出难度时明确告诉她「说不知道」",
              brainSource.Contains("MapDifficulty.UnknownForChat"), "SwaetBrain.cs");
        Check("聊天路径接上了档位闸门 + 代码如实报的兜底",
              brainSource.Contains("SwaetTierGate.FindForeign") && brainSource.Contains("SwaetTierGate.BuildWarning")
              && brainSource.Contains("MapDifficulty.AnswerDataQuestion"), "SwaetBrain.cs");
        Check("闸门链里也有「他在问数据，她却一个数都没给」这条",
              brainSource.Contains("SwaetRemarkGate.AsksForDifficulty")
              && brainSource.Contains("SwaetRemarkGate.RecitesData")
              && brainSource.Contains("SwaetRemarkGate.BuildAnswerWarning"), "SwaetBrain.cs");
        Check("闸门链里也有「问难度却漏项」这条（五项一项都不许漏）",
              brainSource.Contains("MapDifficulty.MissingItems")
              && brainSource.Contains("SwaetRemarkGate.BuildMissingWarning"), "SwaetBrain.cs");
        Check("闸门链里也有「问能不能打却念报告」这条（判断题不许念五项）",
              brainSource.Contains("SwaetRemarkGate.AsksJudgement")
              && brainSource.Contains("dumpedOnJudgement")
              && brainSource.Contains("SwaetRemarkGate.BuildJudgementWarning"), "SwaetBrain.cs");
        Check("聊天提示里写死了判断题的规矩（最多提一个数、不许念五项报告）",
              diffAsk.Contains("能不能打") && diffAsk.Contains("最多提一个数"), "Persona.BuildChatUser");
        Check("闸门链里也有「问具体键型却没给数」和「没数据却没说不知道」这两条",
              brainSource.Contains("MapDifficulty.AsksAboutPattern")
              && brainSource.Contains("SwaetRemarkGate.SaysNoData")
              && brainSource.Contains("SwaetRemarkGate.BuildNoDataWarning"), "SwaetBrain.cs");
        Check("闸门链里也有「问正事却冒感情台词」这条，并且 system prompt 分了模式",
              brainSource.Contains("SwaetOffTopicGate.FindRelationshipNoise")
              && brainSource.Contains("SwaetOffTopicGate.BuildWarning")
              && brainSource.Contains("answerMode: structuredAnswer || asksProfile"), "SwaetBrain.cs");
        Check("聊天路径：问账号时先认出来、不塞谱面上下文，并单独附账号块",
              brainSource.Contains("SwaetRemarkGate.AsksAboutProfile(text)")
              && brainSource.Contains("includeMapContext = structuredAnswer && !asksProfile")
              && brainSource.Contains("ProfileBlock()")
              && brainSource.Contains("不是这张图"), "SwaetBrain.cs");
        Check("聊天按信息量给输出额度，评论按谱面长度给条数",
              brainSource.Contains("SwaetTokenBudget.Chat(")
              && brainSource.Contains("maxTokens: chatMaxTokens")
              && brainSource.Contains("SwaetCommentBudget.ForMap(")
              && brainSource.Contains("!isFinishScene && commentCap > 0"), "SwaetBrain.cs / 两个预算类");
        Check("聊天历史按场景取 16 / 24，评论历史 16",
              brainSource.Contains("SwaetTokenBudget.History(")
              && brainSource.Contains("SnapshotForRequest(16)"), "SwaetBrain.cs");
        Check("闸门链里也有「没问数据却贴整份报告」和「让他推荐却没点名候选」这两条",
              brainSource.Contains("reportDumped") && brainSource.Contains("SwaetRemarkGate.BuildFocusWarning")
              && brainSource.Contains("recommendMissed") && brainSource.Contains("MapLibrary.BuildMissedWarning"),
              "SwaetBrain.cs");
        Check("推荐真的去他自己的谱库捞（BeatmapManager 是 protected → 反射读 + GetAllUsableBeatmapSets）",
              sourceDir.Length > 0
              && File.ReadAllText(Path.Combine(sourceDir, "MapLibrary.cs")).Contains("GetAllUsableBeatmapSets")
              && File.ReadAllText(Path.Combine(sourceDir, "MapLibrary.cs")).Contains("ReadMember(game, \"BeatmapManager\")")
              && GameplayWatcher.ReadMember(null, "x") == null,
              "MapLibrary.cs");
        Check("表情三段兜底里，好感度那段带上了当前好感（这样才知道该害羞还是该笑）",
              brainSource.Contains("FromFavorDelta(reply.FavorDelta"), "SwaetBrain.cs");

        // 自测钩子（开发者自己跑验证用：改 config + 重启，日志里就有完整证据，不用人打字）
        Check("自测钩子：启动后自动问一句（dry-run，只写日志、不写记忆、不出声）",
              pluginSource.Contains("DebugAskAtStartup") && pluginSource.Contains("dryRun: true")
              && pluginSource.Contains("[自检] 已安排启动后自动问一句"));
        Check("自测钩子：选歌界面也能自动问一句（跑一次自动关）",
              idleSource.Contains("maybeDebugAsk") && idleSource.Contains("DebugAskOnSelect"));
        Check("自测钩子：dry-run 不会把回答写进记忆、也不念语音",
              brainSource.Contains("dryRun") && brainSource.Contains("[自检] 她的回答"));
        Check("读档时清掉念数据的旧回答（顺手修好污染的 memory.json）",
              memorySource.Contains("PurgeDataDumps()"), "SwaetMemory.cs");
        Check("打图评价的提示词里写死了「不许拿官方星数当难度基准」",
              levelSource.Contains("官方星数") && levelSource.Contains("难度基准"), "PlayerLevel.cs");

        // ==================== v0.4.33：用户六条反馈 ====================

        // ① 开局那一刻不该报"这一局"（真机图一：她说「准度满分一个 miss 都没有，结果连击是 0，
        //    你是不是开头就松手了？」——那局才刚开始）
        var startReport = new MapDifficultyReport
        {
            SunnyStar = 4.5, SunnyLnRatio = 0.2, RcLabel = "Reform 4 mid", LnLabel = "LN 6 mid",
        };

        string atStart = PlayerLevel.DescribeForComment(startReport, selfAlpha, 100, 0, 0, false);
        string midRun = PlayerLevel.DescribeForComment(startReport, selfAlpha, 97.5, 2, 300, false);

        Check("开局那一刻不许报「他这局：准度 100% / 连击 0」（真机图一的怪评论）",
              !atStart.Contains("准度 100.00%") && !atStart.Contains("连击 0"),
              atStart.Contains("他这局目前") ? "还带着「他这局目前」" : "ok（只给了难度基准）");
        Check("真打起来了（有连击）就照常给「这局」判定，但不再重复抄 acc/连/miss",
              midRun.Contains("他这局目前") && midRun.Contains("判断")
              && !midRun.Contains("300 连") && !midRun.Contains("acc 97.50"),
              "len=" + midRun.Length);

        // ② 她的评价必须和眼前这一局对得上（真机图二：成绩单 98.01% / 2995 连 / miss 5，
        //    她说「miss 0 是干净，可 218 连…」）
        const string wrongComment = "（戳了戳屏幕上的连击数）miss 0 是干净，可 218 连对你这水平太短了。准度该往 98 以上压的。";
        var contradict = SwaetCommentGate.FindContradictions(wrongComment, 98.01, 5, 2995, false, true);

        Check("评价和这一局对不上：说有 miss 的一局「miss 0」→ 抓住",
              contradict.Exists(h => h.Contains("miss 0")), string.Join("；", contradict));
        Check("评价和这一局对不上：没全连却说 FC → 抓住",
              SwaetCommentGate.FindContradictions("这局全连打得漂亮。", 98.0, 0, 2995, false, true).Count > 0);
        Check("评价和这一局对不上：准度没满却说满准 → 抓住",
              SwaetCommentGate.FindContradictions("满准，一个都没掉。", 98.01, 0, 2995, true, true).Count > 0);
        Check("说得对的评价 → 不拦",
              SwaetCommentGate.FindContradictions("miss 5 有点可惜，2995 连也不错，准度 98 还能再压一点。",
                                                  98.01, 5, 2995, false, true).Count == 0);
        Check("对不上的重说提醒会报出真实成绩",
              SwaetCommentGate.BuildWarning(contradict, 98.01, 5, 2995).Contains("acc 98.01%")
              && SwaetCommentGate.BuildWarning(contradict, 98.01, 5, 2995).Contains("5 miss"));

        // ★ 2026-11-21（用户第 1、2 条）：打图评价不许催收、不许把成绩单念一遍
        Check("禁句：打图评价里「该收 / 能收 / 收歌」会被抓住",
              SwaetToneGate.FindForbidden("这张你本来就该收，acc 再高一点就完美了") == "该收"
              && SwaetToneGate.FindForbidden("这图你能收的") == "能收"
              && SwaetToneGate.FindForbidden("等你收歌") == "收歌"
              && SwaetToneGate.FindForbidden("这张图后半段挺磨人") == null);

        Check("念成绩：一句里报两类以上数据会被抓住（真机 13:00 那句是 3 类）",
              SwaetToneGate.CountMetrics("0 miss，还 FC，acc 再高一点就完美了") >= 3
              && SwaetToneGate.CountMetrics("590 连还没断，acc 也没掉") >= 2
              && SwaetToneGate.CountMetrics("后半段那串长条真磨人") == 0);

        Check("重说提醒写死了「最多一个数」/「不许评价该不该收」",
              SwaetToneGate.ReciteWarning().Contains("最多提一个数字")
              && SwaetToneGate.ForbiddenWarning("该收").Contains("不许评价他该不该收"));

        // ★ 2026-11-21：她自己的旧话（13:00 / 13:06 那两句）还在 History 里，
        //   原样喂回去等于自己教自己继续说「该收 / 念成绩」。
        Check("旧话清洗：带禁句 / 念成绩的她自己的话会被洗成中性说法",
              !SwaetToneGate.Sanitize("0 miss，还 FC，这张你本来就该收，acc 再高一点就完美了").Contains("该收")
              && !SwaetToneGate.Sanitize("断了一下，acc 还在 98.98，你这把本来能收的。").Contains("能收")
              && SwaetToneGate.Sanitize("断了一下，acc 还在 98.98，你这把本来能收的。").Contains("打得挺好")
              && SwaetToneGate.Sanitize("后半段那串长条真磨人") == "后半段那串长条真磨人");

        long cleanNow = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        var badMem = new SwaetMemory();
        badMem.History.Add(new ChatMessage("user", "打完了") { AtMs = cleanNow - 60_000 });
        badMem.History.Add(new ChatMessage("assistant", "0 miss，还 FC，这张你本来就该收，acc 再高一点就完美了")
        {
            AtMs = cleanNow - 30_000,
        });

        string badSnapshot = string.Join("\n", badMem.SnapshotForRequest(10).Select(m => m.Content));

        Check("她的旧回答进 messages 前会洗掉「该收 / 念成绩」",
              !badSnapshot.Contains("该收") && badSnapshot.Contains("别照着学"),
              badSnapshot);

        Check("【当前话题】也会洗掉「该收」，不让她照着自己上一句学",
              !badMem.CurrentTopicBlock().Contains("该收"),
              badMem.CurrentTopicBlock());

        string playerLevelSource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "PlayerLevel.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "PlayerLevel.cs"))
            : "";

        Check("PlayerLevel 不再教她说「这张你该收」（旧提示词把长期记忆的禁令顶掉了）",
              playerLevelSource.Length > 0
              && !playerLevelSource.Contains("这张你该收")
              && playerLevelSource.Contains("不许说「你该收"));

        Check("打图评价的 scene 提示写死「数字是给你判断的，别照着念」",
              Persona.BuildScene(new SwaetScene
              {
                  Type = "finish", Song = "x", MaxCombo = 300, Acc = 97.5, Miss = 2, HasJudged = true,
              }).Contains("别照着念"));

        // ★ 2026-11-21（用户第 1~3、5 条）：思考更久但说得更少、说事实、人格别丢
        Check("比喻 / 解说词闸门：用户点名的四句都会被抓住",
              SwaetToneGate.FindCliche("前面连得挺顺的") == "连得挺顺"
              && SwaetToneGate.FindCliche("这段别急着跟节拍") != null
              && SwaetToneGate.FindCliche("手开始散了") != null
              && SwaetToneGate.FindCliche("白攒了") != null,
              SwaetToneGate.FindCliche("这段别急着跟节拍") ?? "没抓到");

        Check("比喻闸门不误伤说事实的句子",
              SwaetToneGate.FindCliche("后半段那串长条真磨人") == null
              && SwaetToneGate.FindCliche("刚才那两下你没接上，手慢了") == null
              && SwaetToneGate.FindCliche("这一段连着双押，他按早了") == null,
              SwaetToneGate.FindCliche("刚才那两下你没接上，手慢了") ?? "干净");

        // ★ 2026-11-21（用户：评价别乱形容）：真机出现过的形容 / 教练腔也要抓
        Check("比喻闸门：挤成一团 / 熬人 / 松劲 / 白忙活 都会被拦",
              SwaetToneGate.FindCliche("这一段双押挤成一团") == "挤成一团"
              && SwaetToneGate.FindCliche("这图中段那块本来就熬人") == "熬人"
              && SwaetToneGate.FindCliche("别在这儿松劲") != null
              && SwaetToneGate.FindCliche("白忙活了") != null);

        Check("选图评论的「选了这么久 / 还在犹豫」万能句会被换角度",
              SwaetCommentGate.FindBoilerplate("选了这么久，是不是在犹豫要不要打") != null
              && SwaetCommentGate.FindBoilerplate("还没选好图呢") != null);

        // ★ 2026-11-22（用户：「去除触发式的、定式回答」）：评论不再写死「评价两样 / 不超过 N 字」，
        //   改成「你在旁边看着」+ 她自己的判断；这里改成守住新口径。
        Check("打图评论 system：说的是「你在旁边看着」，不再规定评价模板",
              sysComment.Contains("你在旁边看着")
              && sysComment.Contains("是什么就说什么")
              && sysComment.Contains("不许用比喻和解说词")
              && !sysComment.Contains("一个主要信息 + 你的态度"),
              sysComment.Length + " 字");

        Check("场景提示不再规定字数：由她自己决定说多少，没话就 [安静]",
              !Persona.BuildScene(new SwaetScene { Type = "finish", Song = "x", MaxCombo = 300, Acc = 97.5 })
                     .Contains("不超过")
              && !Persona.BuildScene(new SwaetScene { Type = "break", Song = "x", Combo = 100, ValueBefore = 200 })
                     .Contains("不超过")
              && Persona.BuildScene(new SwaetScene { Type = "break", Song = "x", Combo = 100, ValueBefore = 200 })
                     .Contains("[安静]"));

        Check("判断类评论开思考（结算 / 开局 / 段落 / 准度回升），事件类仍不开",
              brainSource.Contains("bool judgementComment = scene.Type is \"start\" or \"finish\" or \"section\" or \"accrise\"")
              && brainSource.Contains("bool commentThinking = judgementComment")
              && brainSource.Contains("thinking: commentThinking"),
              "源码级");

        string sysCling = Persona.BuildSystem(1000, "", "");

        // ==================== 她自己的状态（0.6.0 人格内核）====================
        // ★ 2026-11-22（用户：「去除游戏中触发式的、定式回答」）：
        //   打图事件不再直接等于一句话 —— 先变成她的经历，再说 / 不说她自己判。
        Console.WriteLine();
        Console.WriteLine("[她此刻] 人格内核：精力 / 念头 / 要不要开口");

        SwaetMind.Reset();
        SwaetMind.Roll = () => 0.0;

        Check("她有自己的精力曲线：凌晨最困、上午最精神、下午会犯困",
              SwaetMind.EnergyTarget(3) < SwaetMind.EnergyTarget(10)
              && SwaetMind.EnergyTarget(14) < SwaetMind.EnergyTarget(16)
              && SwaetMind.EnergyTarget(23) < SwaetMind.EnergyTarget(20),
              $"{SwaetMind.EnergyTarget(3):F0}/{SwaetMind.EnergyTarget(10):F0}/{SwaetMind.EnergyTarget(14):F0}");

        Check("结算比一个普通连击更值得她开口，被摸头永远算「他来找我」",
              SwaetMind.Salience("finish") > SwaetMind.Salience("combo")
              && SwaetMind.Salience("break") > SwaetMind.Salience("miss")
              && SwaetMind.Salience("pet") >= 1.0);

        var finishProbe = new SwaetScene
        {
            Type = "finish", Song = "x", Acc = 98.2, MaxCombo = 500, Miss = 0, FullCombo = true,
        };
        SwaetMind.Observe(finishProbe);

        Check("经历会留下念头（她记得刚才这局全连了）",
              SwaetMind.State.Thoughts.Any(t => t.Contains("全连")),
              string.Join(" / ", SwaetMind.State.Thoughts));

        Check("被摸头不受她懒不懒的影响（他主动找她，不算主动开口）",
              SwaetMind.WantsToSpeak(new SwaetScene { Type = "pet", Part = "头" }, out _));

        SwaetMind.Roll = () => 0.999;
        Check("掷到高位时她可以选择不开口（不是每条事件都必须交一句）",
              !SwaetMind.WantsToSpeak(new SwaetScene { Type = "combo", Milestone = 100, Combo = 100 }, out string whyNot),
              whyNot);

        Check("她可以自己决定这次不出声：模型回 [安静] 不算失败",
              SwaetMind.IsSilence("[安静]")
              && SwaetMind.IsSilence("（没说话）")
              && SwaetMind.IsSilence("…")
              && !SwaetMind.IsSilence("嗯，知道了"));

        SwaetMind.Roll = () => 0.0;
        SwaetMind.NoteSpoke();
        Check("开口之后「想说话的劲」会落下去", SwaetMind.State.Appetite < 0.3,
              SwaetMind.State.Appetite.ToString("F2"));

        // ★ 2026-11-22 真机日志：一局里 break / miss 连着来，每次事件都加劲，几秒就顶满 1.0，
        //   然后每个事件都「想开口」。这里守住两条：加劲限频、同类事说完压一压。
        SwaetMind.Reset();
        SwaetMind.Roll = () => 0.0;
        var finishA = new SwaetScene { Type = "finish", Song = "x", Acc = 98, MaxCombo = 300 };
        SwaetMind.Observe(finishA);
        double afterFirst = SwaetMind.State.Appetite;
        SwaetMind.Observe(new SwaetScene { Type = "finish", Song = "x", Acc = 98, MaxCombo = 500 });

        Check("连着两次结算不会把「想说话的劲」加两遍（8 秒最多加一次）",
              SwaetMind.State.Appetite - afterFirst < 0.02,
              $"{afterFirst:F2} → {SwaetMind.State.Appetite:F2}");

        var missScene = new SwaetScene { Type = "miss", Miss = 3, Acc = 97 };
        var breakForMind = new SwaetScene { Type = "break", ValueBefore = 200, Combo = 0, Acc = 97 };
        double missBefore = SwaetMind.WantScore(missScene);
        SwaetMind.NoteSpoke("miss");
        double missAgain = SwaetMind.WantScore(missScene);
        double breakNow = SwaetMind.WantScore(breakForMind);

        Check("同一类事刚说过就压一压（刚说完 miss，再说 miss 的劲明显低于说断连）",
              missAgain < missBefore * 0.6 && missAgain < breakNow * 0.6,
              $"miss {missBefore:F2} → {missAgain:F2}，断连 {breakNow:F2}");

        string wakeBlock = SwaetMind.BuildWakeBlock();
        Check("system 里有「她此刻」：精力 / 手上 / 心里 / 念头，而且不报数字",
              wakeBlock.Contains("精力") && wakeBlock.Contains("手上") && wakeBlock.Contains("心里")
              && wakeBlock.Contains("脑子里")
              && !System.Text.RegularExpressions.Regex.IsMatch(wakeBlock, @"\d"),
              wakeBlock.Replace("\n", " ").Substring(0, Math.Min(70, wakeBlock.Length)));

        var mindSnap = SwaetMind.Snapshot();
        SwaetMind.Reset();
        SwaetMind.Restore(mindSnap);
        Check("她的状态能活过重启（精力 / 念头 / 上次开口时间）",
              Math.Abs(SwaetMind.State.Energy - mindSnap.Energy) < 1e-6
              && SwaetMind.State.Thoughts.Count == mindSnap.Thoughts.Count
              && SwaetMind.State.LastSpokeAtMs == mindSnap.LastSpokeAtMs);

        // PAD（愉悦 / 唤醒 / 掌控）：8 维心情分压成三根连续的轴
        SwaetMood.Reset();
        SwaetMood.Bump("happy", 1.0);
        var padHappy = SwaetMind.Pad();

        SwaetMood.Reset();
        SwaetMood.Bump("annoyed", 1.0);
        var padAngry = SwaetMind.Pad();
        SwaetMood.Reset();

        Check("心情压成三轴（PAD）：高兴 → 愉悦高；生气 → 唤醒高、愉悦低",
              padHappy.Pleasure > padAngry.Pleasure
              && padAngry.Arousal > padHappy.Arousal
              && padHappy.Pleasure <= 1.0 && padAngry.Pleasure >= -1.0,
              $"happy(P={padHappy.Pleasure:F2},A={padHappy.Arousal:F2}) "
              + $"angry(P={padAngry.Pleasure:F2},A={padAngry.Arousal:F2})");

        Check("system 里确实拼进了「她此刻」（不只是写在类里）",
              brainSource.Contains("add(\"她此刻\", SwaetMind.BuildWakeBlock(")
              && SwaetMind.BuildWakeBlock().Contains("你跟他"));

        SwaetMind.SetFavor(1000);
        Check("关系会跟着好感度变（1000 = 离不开，0 = 懒得理）",
              SwaetMind.BuildWakeBlock().Contains("离不开")
              && SwaetMind.BuildWakeBlock(0).Contains("懒得理"));

        // ==================== 成长系统 ====================
        // ★ 2026-11-22（用户：「可是我需要成长系统」）：参考大肥鱼 growth / feiyu-brain 的人设演化。
        Console.WriteLine();
        Console.WriteLine("[成长] 回顾 / 写日记 / 改自己 / 回滚");

        SwaetGrowth.Reset();
        SwaetGrowth.Adopt(new GrowthState(), ready: false);

        Check("还没读到成长档时，system 里不加成长块（不硬编）",
              SwaetGrowth.BuildPromptBlock().Length == 0 && !SwaetGrowth.Ready);

        var grown = SwaetGrowth.Parse(
            "[[self: 我最近发现，他打图卡住的时候其实不想听安慰，只想有人在。]]\n" +
            "[[like: 喜欢看他打自己熟的图，因为他会开始讲哪里稳]]\n" +
            "[[dislike: 讨厌被当成查成绩的工具]]\n" +
            "[[trait: 嘴硬 +0.05]]\n" +
            "[[trait: 黏人 +0.02]]\n" +
            "[[diary: 今天他打完那张六星，尾杀又断了，我没提成绩，只问他手酸不酸。]]\n" +
            "[[tell: 我想明白一件事，你不用每次都跟我解释你为什么累。]]\n" +
            "乱七八糟的废话不该被记下来");

        Check("成长解析：自我认识 / 喜好 / 性子 / 日记 / 想说的话 都认得出",
              grown.Self.Contains("只想有人在")
              && grown.Likes.Count == 1 && grown.Dislikes.Count == 1
              && grown.Traits.Count == 2 && grown.Diary.Contains("尾杀")
              && grown.Tell.Contains("不用每次都跟我解释")
              && !grown.Self.Contains("废话"));

        Check("性子解析：「嘴硬 +0.05」→ 名字 + 增量，增量被夹在 ±0.06",
              SwaetGrowth.ParseTrait("嘴硬 +0.05", out string tName, out double tDelta)
              && tName == "嘴硬" && Math.Abs(tDelta - 0.05) < 1e-9
              && SwaetGrowth.ParseTrait("黏人 +0.5", out _, out double big) && Math.Abs(big - 0.06) < 1e-9
              && !SwaetGrowth.ParseTrait("没有数字", out _, out _));

        var before = new GrowthState
        {
            SelfImage = "旧的自我认识",
            Likes = { "旧喜欢" },
            Traits = { ["嘴硬"] = 0.5 },
            Diary = { "2026-11-20｜旧日记" },
        };

        SwaetGrowth.Adopt(before, ready: true);
        SwaetGrowth.Apply(grown, new DateTime(2026, 11, 22, 12, 0, 0));

        Check("成长生效：自我认识替换、喜好追加、日记按日期写进去、留了一步快照",
              SwaetGrowth.State.SelfImage.Contains("只想有人在")
              && SwaetGrowth.State.Likes.Contains("旧喜欢")
              && SwaetGrowth.State.Likes.Contains("喜欢看他打自己熟的图，因为他会开始讲哪里稳")
              && SwaetGrowth.State.Diary[^1].StartsWith("2026-11-22｜")
              && SwaetGrowth.State.Diary.Count == 2
              && SwaetGrowth.State.History.Count == 1
              && SwaetGrowth.State.ReviewCount == 1
              && SwaetGrowth.State.PendingTell.Contains("不用每次都跟我解释"));

        Check("没人提的性子会淡（嘴硬 0.5 → 0.485，再被 +0.05 顶回来）",
              Math.Abs(SwaetGrowth.State.Traits["嘴硬"] - Math.Clamp(0.5 * 0.97 + 0.05, 0, 1)) < 1e-9,
              SwaetGrowth.State.Traits["嘴硬"].ToString("F4"));

        string growthBlock = SwaetGrowth.BuildPromptBlock();

        Check("成长写进 system：她自己写的认识 / 喜好 / 性子，而且不报数字",
              growthBlock.Contains("你眼里的自己") && growthBlock.Contains("你喜欢的")
              && growthBlock.Contains("你的性子") && growthBlock.Contains("嘴硬")
              && !System.Text.RegularExpressions.Regex.IsMatch(growthBlock, @"\d"),
              growthBlock.Replace("\n", " ").Substring(0, Math.Min(70, growthBlock.Length)));

        Check("性子权重 → 话：0.8 很 / 0.6 挺 / 0.3 有点",
              SwaetGrowth.TraitWord("嘴硬", 0.9) == "很嘴硬"
              && SwaetGrowth.TraitWord("黏人", 0.6) == "挺黏人"
              && SwaetGrowth.TraitWord("好胜", 0.3) == "有点好胜");

        bool rolledBack = SwaetGrowth.Rollback();

        Check("回滚：自我认识 / 喜好 / 性子 / 日记都退回上一步，快照用掉",
              rolledBack
              && SwaetGrowth.State.SelfImage == "旧的自我认识"
              && SwaetGrowth.State.Likes.Count == 1 && SwaetGrowth.State.Likes[0] == "旧喜欢"
              && Math.Abs(SwaetGrowth.State.Traits["嘴硬"] - 0.5) < 1e-9
              && SwaetGrowth.State.Diary.Count == 1
              && SwaetGrowth.State.History.Count == 0
              && SwaetGrowth.State.ReviewCount == 0);

        Check("没东西可回滚时返回 false（不会把成长档弄坏）",
              !SwaetGrowth.Rollback() && SwaetGrowth.State.Diary.Count == 1);

        // ★ 2026-11-22：回滚也要把「下次什么时候再梳」退回去，不然回滚完还要再等几天
        SwaetGrowth.Adopt(new GrowthState { LastReviewAtMs = 1000, ReviewCount = 2 }, ready: true);
        SwaetGrowth.Apply(SwaetGrowth.Parse("[[self: 新写的一段]]"), new DateTime(2026, 11, 22, 14, 0, 0));
        long afterApply = SwaetGrowth.State.LastReviewAtMs;
        SwaetGrowth.Rollback();

        Check("回滚把梳理时间 / 次数一起退回去",
              afterApply > 1000
              && SwaetGrowth.State.LastReviewAtMs == 1000
              && SwaetGrowth.State.ReviewCount == 2,
              $"{afterApply} → {SwaetGrowth.State.LastReviewAtMs}");

        var weak = new GrowthState { Traits = { ["怕安静"] = 0.10 } };
        SwaetGrowth.Adopt(weak, ready: true);
        SwaetGrowth.Apply(SwaetGrowth.Parse("[[trait: 好胜 +0.03]]"), new DateTime(2026, 11, 22, 13, 0, 0));

        Check("掉到很低的性子会蜕掉（0.10 没人提 → 消失），新的留下来",
              !SwaetGrowth.State.Traits.ContainsKey("怕安静")
              && SwaetGrowth.State.Traits.ContainsKey("好胜"));

        SwaetGrowth.Reset();

        var materialMemory = new SwaetMemory();
        materialMemory.History.Add(new ChatMessage
        {
            Role = "assistant", Content = "这段双押一串一串的，miss 全堆在这儿了", Kind = "scene",
        });
        materialMemory.History.Add(new ChatMessage
        {
            Role = "user", Content = "刚打完一张六星，尾杀又被搞死了", Kind = "chat",
        });

        string material = SwaetGrowth.BuildMaterial(materialMemory, new SwaetConfig());

        Check("成长素材里既有聊天、也有打图经历（回顾不能只看聊天）",
              material.Contains("他跟她最近说的话") && material.Contains("最近陪他打图时发生的事")
              && material.Contains("双押一串一串") && material.Contains("尾杀又被搞死"),
              $"{material.Length} 字");

        SwaetMind.UseDefaultRoll();

        Check("说她像 AI / 说商汤话的句子会被出口清掉（情绪价值 / 底层逻辑 / 我理解你）",
              SwaetVoiceGate.Find("这个情绪价值很高") != null
              && SwaetVoiceGate.Find("底层逻辑是这样的") != null
              && SwaetVoiceGate.Find("嗯，知道了") == null
              && SwaetCritic.Review("作为 AI 我没有身体").Issue.Contains("自我机制"));

        Check("人格设定还在：十档关系 + 性格底线 + 她自己的脾气",
              sysCling.Contains("离不开你")
              && sysCling.Contains("【性格底线（不是客服）】")
              && sysCling.Contains("【她这个人的脾气")
              && sysCling.Contains("不服输")
              && Persona.BuildSystem(0, "", "").Contains("讨厌")
              && Persona.BuildSystem(0, "", "").Contains("不许关心他"));

        Check("好感度仍在驱动抚摸：头 500 / 腰 700 / 脚 850，摸头 500",
              SwaetPetting.Get("head")!.FavorRequired == 500
              && SwaetPetting.Get("waist")!.FavorRequired == 700
              && SwaetPetting.Get("foot")!.FavorRequired == 850
              && SwaetHeadPat.FavorRequired == 500);

        Check("好感度增益没丢：摸头 +15、摸身体按部位加，且夹在 0~1000",
              pluginSource.Contains("Config.Favor + SwaetHeadPat.FavorGain")
              && pluginSource.Contains("Config.Favor + zone.FavorGain")
              && pluginSource.Contains("Math.Clamp(Config.Favor + zone.FavorGain, 0, 1000)"));

        // ★ 2026-11-21（用户：自由立绘的透明框挡住游戏点击）：鼠标判定缩到身体
        var alphaRect = new byte[10, 10];

        for (int y = 2; y < 8; y++)
        {
            for (int x = 3; x < 7; x++)
                alphaRect[x, y] = 255;
        }

        var hitMask = SwaetHitMask.FromAlpha(10, 10, 10, 10, (x, y) => alphaRect[x, y]);

        Check("命中网格：只有人物像素的格子算碰到她（透明区不算）",
              hitMask.Hit(0.05, 0.05) == false
              && hitMask.Hit(0.50, 0.50)
              && hitMask.Hit(0.35, 0.30)
              && hitMask.Hit(0.65, 0.75)
              && hitMask.Hit(0.95, 0.50) == false,
              $"solid={hitMask.SolidCount}");

        Check("命中网格：0~1 之外一律不算（不会让整块屏幕被吃住）",
              hitMask.Hit(-0.1, 0.5) == false
              && hitMask.Hit(1.1, 0.5) == false
              && hitMask.Hit(0.5, double.NaN) == false);

        string petSource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "PetOverlay.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "PetOverlay.cs"))
            : "";
        string texSource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "SwaetTextures.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "SwaetTextures.cs"))
            : "";

        Check("自由立绘的鼠标判定用身体网格（Contains + HitPet），不再用整张透明图",
              petSource.Contains("public override bool Contains")
              && petSource.Contains("private bool HitPet(")
              && petSource.Contains("mask.Hit(u, v)")
              && !petSource.Contains("onPet = PetShouldShow && petSprite.ReceivePositionalInputAt"),
              petSource.Length > 0 ? "PetOverlay.cs" : "没找到源码");

        Check("命中网格从 PNG 的 alpha 算（BOX 缩到 96×96，按贴图名缓存）",
              texSource.Contains("SwaetHitMask")
              && texSource.Contains("KnownResamplers.Box")
              && texSource.Contains("masks.TryGetValue"));


        // ★ 2026-11-21（用户第 3、4 条）：不再关键词 → 定式；所有回答都要带记忆
        Check("被摸身体改走 AI（带记忆和上一句），固定台词只留接口失败兜底",
              pluginSource.Contains("Brain.Comment(new SwaetScene")
              && pluginSource.Contains("pet_refuse")
              && pluginSource.Contains("没有 Brain（极旧调用 / 初始化失败）才用组合台词兜底"));

        Check("被摸的 scene prompt 要求先接住他刚说的话（没话头就只反应触碰），并禁止提选图",
              Persona.BuildScene(new SwaetScene { Type = "pet", Part = "肩膀" })
                    .Contains("先接住他刚才对你说的话")
              && Persona.BuildScene(new SwaetScene { Type = "pet", Part = "肩膀" })
                    .Contains("不要提他在选图")
              && !Persona.BuildScene(new SwaetScene { Type = "pet", Part = "肩膀" })
                    .Contains("他这一阵的状态"));

        Check("账号拒答时先让她带着画像重说，不再直接甩代码答案",
              brainSource.Contains("SwaetProfileAnswer.RetryHint")
              && !brainSource.Contains("[账号] 她在拒答 / 打岔 → 直接用本地画像回答"));

        Check("假进度被抓时先让她自己重说（不再固定罐头）",
              brainSource.Contains("SwaetPromiseGate.ApologyHint")
              && brainSource.Contains("SwaetPromiseGate.HonestHint"));

        Check("问正事版不再教她一句「我这边没有」打发人（先翻记忆再如实说）",
              Persona.BuildSystem(560, "", "", answerMode: true).Contains("先翻一遍你记得的旧事")
              && !Persona.BuildSystem(560, "", "", answerMode: true)
                          .Contains("就说「我这边没有 / 记不清了」"));

        Check("记忆块也不再教她一句「我这边没有」",
              !SwaetMemory.GroundingBlock().Contains("「我这边没有这个」")
              && SwaetMemory.GroundingBlock().Contains("先翻一遍"));

        // ③ 加 mod 要按加完 mod 的数据算（用户第 3 条）—— 口径照抄计数器
        Check("mod 口径：HR → 6.462 + 0.715×OD、EZ → -20.761 + 2.566×OD（照抄它 JS 那三行）",
              Math.Abs(SwaetMods.OdWithFlag(8, "HR") - (6.462 + 0.715 * 8)) < 1e-9
              && Math.Abs(SwaetMods.OdWithFlag(8, "EZ") - (-20.761 + 2.566 * 8)) < 1e-9
              && Math.Abs(SwaetMods.OdWithFlag(8, "8.5") - 8.5) < 1e-9
              && Math.Abs(SwaetMods.OdWithFlag(8, null) - 8) < 1e-9);
        Check("mod 口径：AP / CN 被认成「自动播放/电影模式」",
              SwaetMods.Read(new[] { new FakeMod("AP") }).Automated
              && SwaetMods.Read(new[] { new FakeMod("CN") }).Automated
              && !SwaetMods.Read(new[] { new FakeMod("DT") }).Automated);
        Check("mod 口径：DT → rate 1.5；HT → 0.75；NM → 1",
              Math.Abs(SwaetMods.Read(new[] { new FakeMod("DT") }).SpeedRate - 1.5) < 1e-9
              && Math.Abs(SwaetMods.Read(new[] { new FakeMod("HT") }).SpeedRate - 0.75) < 1e-9
              && Math.Abs(SwaetMods.Read(Array.Empty<FakeMod>()).SpeedRate - 1.0) < 1e-9);
        Check("mod 口径：lazer 的 speed_change 优先（1.2× 就按 1.2）",
              Math.Abs(SwaetMods.Read(new[] { new FakeMod("DT", speedChange: 1.2) }).SpeedRate - 1.2) < 1e-9);
        Check("mod 口径：rework 难度真的会随 rate 变（DT 比 NM 高）", DtHigherThanNm());

        var (rateMax, rateCount, rateDetail) = CompareSunnyRates();
        Check($"mod 口径（rate + HR/EZ OD）与原版 JS 逐位一致（{rateCount} 张 × 6 种组合）",
              rateCount >= 60 && rateMax < 1e-9,
              rateCount == 0 ? "找不到 _sunny_rate_ref.json（先跑 node 测试\\sunny_ref\\_sunny_rate.mjs）"
                             : $"最大误差 {rateMax:E2}" + (rateDetail.Length > 0 ? "：" + rateDetail : ""));

        // ★ 用户 2026-10-03：「rework 也要算上 DT 或其他 mod 情况下 LN 的数据」——
        //   LN 窗口 / Azusa / Daniel 三条路都要按 mod 算，和原版 JS 逐位对照。
        var (modMax, modCount, modDetail) = CompareModdedModels();
        Check($"带 mod 的另外三条路（LN 窗口 / Azusa / Daniel）与原版 JS 逐位一致（{modCount} 项）",
              modCount >= 100 && modMax < 1e-9,
              modCount == 0 ? "找不到 _mods_ref.json（先跑 node 测试\\sunny_ref\\_mods_ref.mjs）"
                            : $"最大误差 {modMax:E2}" + (modDetail.Length > 0 ? "：" + modDetail : ""));
        Check("打图那条路：检测到 AP/CN/回放就整局不评论、不加好感（源码级）",
              watcherSource.Contains("automatedPlay") && watcherSource.Contains("detectAutomatedPlay")
              && watcherSource.Contains("ReplayPlayer"), "GameplayWatcher.cs");

        // ④ 读图不该把自己的立绘算进画面（用户第 4 条）
        Check("读图：截图前先把自己藏起来（PetOverlay.SetCaptureHidden）",
              idleSource.Contains("SetCaptureHidden(true)") && idleSource.Contains("SetCaptureHidden(false)"), "SwaetIdle.cs");
        Check("读图提示词也写死了「画面上你自己也在，绝对不许评价她」",
              Persona.BuildScene(new SwaetScene { Type = "look", Song = "x - y", LookFocus = "曲绘" })
                     .Contains("那是**你自己**"));

        // ⑤ 加权短期记忆 + 压缩进长期记忆（用户第 5 条）
        Check("记忆加权：她的回答和主人的话同权重（成对保留），都高于打图记录",
              SwaetMemory.WeightOf("user", "我耐力不好", "chat")
              >= SwaetMemory.WeightOf("assistant", "行，不打了就不打了。", "chat")
              && SwaetMemory.WeightOf("assistant", "行，不打了就不打了。", "chat")
                 > SwaetMemory.WeightOf("assistant", "第 3 句打图吐槽。", "scene"));
        Check("记忆加权：关系/长期相关的内容自动加重",
              SwaetMemory.WeightOf("user", "关系进入「好奇」阶段", "chat") > SwaetMemory.WeightOf("user", "这张图多少星", "chat"));

        int oldMaxMessages = SwaetMemory.MaxMessages;
        SwaetMemory.MaxMessages = 4;
        var trimMem = new SwaetMemory();

        for (int i = 0; i < 10; i++)
        {
            trimMem.AddPlayer($"第{i}句");
            trimMem.AddSwaet($"回{i}句");
        }

        int keptReplies = trimMem.History.Count(m => !m.IsUser && !m.IsScene);
        SwaetMemory.MaxMessages = oldMaxMessages;

        Check("短期记忆满了以后，她的回答不会被主人独白挤光（对话成对保留）",
              keptReplies >= 4, $"留下 {keptReplies} 条她的回答 / 共 {trimMem.History.Count} 条");

        var compMem = new SwaetMemory();

        for (int i = 0; i < 10; i++)
        {
            compMem.AddPlayer($"第{i}句");
            compMem.AddSwaet($"回{i}句");
        }

        var compBatch = compMem.PickCompressionBatch(6);
        bool compHasUser = compBatch.Any(m => m.IsUser && !m.IsScene);
        bool compHasReply = compBatch.Any(m => !m.IsUser && !m.IsScene);

        Check("压缩批次不会只挑她的回答（不然主人独白留一堆、回答全被压走）",
              compHasUser && compHasReply,
              $"批里主人 {compBatch.Count(m => m.IsUser && !m.IsScene)} 条 / 回答 {compBatch.Count(m => !m.IsUser && !m.IsScene)} 条");

        // ★ 用户 2026-10-03：「按字数加权是否有些生硬，应该按照包含的信息的**价值**来加权」
        Check("记忆加权：按**信息价值**算，不是按字数（一长串应声 反而 < 一句承诺）",
              SwaetMemory.WeightOf("user", new string('好', 70), "chat")
              < SwaetMemory.WeightOf("user", "我答应你不告诉别人", "chat")
              && SwaetMemory.WeightOf("user", "我答应你不告诉别人", "chat")
                 > SwaetMemory.WeightOf("user", "这张图多少星", "chat")
              && SwaetMemory.WeightOf("user", "这张图多少星", "chat")
                 > SwaetMemory.WeightOf("user", "嗯", "chat"),
              $"70字应声={SwaetMemory.WeightOf("user", new string('好', 70), "chat"):F1} "
              + $"承诺={SwaetMemory.WeightOf("user", "我答应你不告诉别人", "chat"):F1} "
              + $"问星数={SwaetMemory.WeightOf("user", "这张图多少星", "chat"):F1} "
              + $"「嗯」={SwaetMemory.WeightOf("user", "嗯", "chat"):F1}");

        Check("信息价值分：承诺 2.5 / 事实 2.0 / 关系 2.0 / 请求 1.0 / 情绪 1.0，命中越多越高",
              SwaetMemory.value_score("我答应你，练 4K 的目标也记一下") > SwaetMemory.value_score("我最近在练 4K")
              && SwaetMemory.value_score("我最近在练 4K") > SwaetMemory.value_score("这张图多少星")
              && Math.Abs(SwaetMemory.value_score("这张图多少星")) < 1e-9
              && SwaetMemory.value_score("嗯") < 0
              && SwaetMemory.value_score("帮我推荐一张图") > 0,
              $"承诺+事实+数字={SwaetMemory.value_score("我答应你，练 4K 的目标也记一下"):F1} "
              + $"我最近在练 4K={SwaetMemory.value_score("我最近在练 4K"):F1} "
              + $"问星数={SwaetMemory.value_score("这张图多少星"):F1} "
              + $"「嗯」={SwaetMemory.value_score("嗯"):F1}");
        Check("记忆加权：打图事件记录（scene）**不**按内容量加分（它是代码生成的短句）",
              Math.Abs(SwaetMemory.WeightOf("assistant", "第 3 句打图吐槽。", "scene") - 0.5) < 1e-9
              && Math.Abs(SwaetMemory.WeightOf("user", "[连击 300] 300 连 98.1%", "scene") - 1.0) < 1e-9);

        var impMem = new SwaetMemory();
        impMem.AddPlayer("嗯");
        impMem.AddPlayer("我最近在练 4K 的 stamina 图，想先把耐力拉到能连续打三分钟不掉连");
        impMem.LongTerm.Add("主人习惯晚上打图");
        string impBlock = impMem.ImportantBlock(4);
        Check("「回答先依据这些」块：长期记忆在前、他说的重话在后，并写死取舍规则（不打数字权重）",
              impBlock.Contains("主人习惯晚上打图")
              && impBlock.Contains("说过")
              && impBlock.Contains("以靠前的为准")
              && !impBlock.Contains("权重 4")
              && impBlock.Contains("当时随口说的"),
              impBlock.Split('\n')[0]);

        int savedMax = SwaetMemory.MaxMessages;
        SwaetMemory.MaxMessages = 20;

        var wmem = new SwaetMemory();

        for (int i = 0; i < 12; i++)
            wmem.AddScene($"[连击 {100 + i}] 200 连 97.9%");

        wmem.AddPlayer("我最近在练 4K 的 stamina 图");
        wmem.AddSwaet("哦，那你多练。");

        for (int i = 0; i < 16; i++)
            wmem.AddScene($"[连击 {200 + i}] 300 连 98.1%");

        // 新规则：只有打图场景、没有足够“真聊天”时，不触发长期记忆压缩（省接口）。
        for (int i = 0; i < 4; i++)
            wmem.AddPlayer($"第{i}次真聊天：今天也在练 stamina");
        for (int i = 0; i < 4; i++)
            wmem.AddSwaet($"第{i}次回他：那就慢慢来。");

        Check("短期记忆超上限：先丢的是**权重最低**的打图记录（他说的那句话还留着）",
              wmem.History.Count <= SwaetMemory.MaxMessages + SwaetMemory.CompressionThreshold
              && wmem.History.Exists(m => m.Content.Contains("练 4K 的 stamina")),
              $"剩 {wmem.History.Count} 条（上限 {SwaetMemory.MaxMessages + SwaetMemory.CompressionThreshold}）");

        Check("短期攒够了就该压缩（达到阈值）", wmem.NeedsCompression, $"History={wmem.History.Count} 阈值={SwaetMemory.MaxMessages + SwaetMemory.CompressionThreshold}");

        var sceneOnlyMem = new SwaetMemory();

        for (int i = 0; i < 30; i++)
            sceneOnlyMem.AddScene($"[连击 {i}] 打图事件");

        Check("只有打图事件、没有足够真聊天 → 不触发压缩（不再为场景记录反复烧接口）",
              !sceneOnlyMem.NeedsCompression, $"场景 {sceneOnlyMem.History.Count} 条");

        var batch = wmem.PickCompressionBatch(3);
        Check("压缩批次挑的是权重最低那几条（最近 6 条不参与）",
              batch.Count == 3 && batch.TrueForAll(m => m.Weight <= 1.0)
              && !wmem.History.GetRange(Math.Max(0, wmem.History.Count - 6), Math.Min(6, wmem.History.Count)).Exists(m => batch.Contains(m)),
              string.Join(" | ", batch.ConvertAll(m => m.Content)));

        Check("压缩请求写明「只留长期有用的、丢掉某局成绩」并要求 1~3 行",
              SwaetMemory.BuildCompressionUser(batch, new List<string> { "他习惯晚上打图" }).Contains("丢掉")
              && SwaetMemory.BuildCompressionUser(batch, new List<string>()).Contains("1~3 行"));
        var parsedLines = SwaetMemory.ParseLongTerm("- 他喜欢 4K stamina 图\n- （无）\n随便一句");
        Check("压缩结果解析：只认「- 」开头的行，`- （无）」当没有",
              parsedLines.Count == 1 && parsedLines[0].Contains("stamina"),
              string.Join(" | ", parsedLines));

        wmem.ApplyCompression(batch, new List<string> { "他喜欢 4K stamina 图" });
        Check("压缩后：要点进了长期记忆、那一批从短期里移除、长期记忆会出现在 system 里",
              wmem.LongTerm.Count >= 1 && wmem.NotesBlock().Contains("长期记忆")
              && !wmem.History.Exists(m => batch.Contains(m)),
              wmem.NotesBlock().Split('\n')[0]);

        SwaetMemory.MaxMessages = savedMax;

        // ⑦ 真机 2026-10-03 抓到的那两处（开局误报连击 / 加了 DT 数字不变）
        Check("开局：一个键都没判定就退出的那种，不评（源码级）",
              watcherSource.Contains("一个键都没判定就退出"), "GameplayWatcher.cs");
        Check("结算评论用结算界面的权威成绩，不再拿过程数据当最终成绩（源码级）",
              watcherSource.Contains("refreshFromResultsScore")
              && watcherSource.Contains("ReadMember(resultsScreen, \"Score\")")
              && watcherSource.Contains("Miss = miss > 0 ? miss : countMisses()")
              && watcherSource.Contains("Math.Max(maxComboSeen, score.Combo.Value)"), "GameplayWatcher.cs");

        var statsDict = new Dictionary<string, int> { ["Perfect"] = 100, ["Miss"] = 4, ["ComboBreak"] = 1 };
        Check("结算成绩解析：Miss 只数判定结果里的 Miss 类（4），物件总数会全加（105）",
              GameplayWatcher.countMissesIn(statsDict) == 4 && GameplayWatcher.sumAll(statsDict) == 105,
              $"miss={GameplayWatcher.countMissesIn(statsDict)} 总数={GameplayWatcher.sumAll(statsDict)}");

        // ★ 真机 2026-10-04 抓到的**误判**：558 音符的图（IgnoreHit=476）被当成 1034 个物件 → 全连被判成没全连
        var fcStats = new Dictionary<string, int>
        {
            ["Perfect"] = 388, ["Great"] = 161, ["Good"] = 9, ["Ok"] = 0, ["Meh"] = 0,
            ["Miss"] = 0, ["IgnoreHit"] = 476, ["ComboBreak"] = 0, ["SmallTickHit"] = 0,
        };
        Check("全连判定只数真判定（Perfect/Great/Good/Ok/Meh/Miss）：558 音符的全连不能被 IgnoreHit 顶成 1034",
              GameplayWatcher.sumJudgements(fcStats) == 558 && GameplayWatcher.sumAll(fcStats) == 1034,
              $"真判定合计={GameplayWatcher.sumJudgements(fcStats)}，全加={GameplayWatcher.sumAll(fcStats)}（含 IgnoreHit）");
        Check("全连规则：miss 0 且最大连击 = 真判定合计 → 是 FC（这就是 18:04 那局的真相）",
              558 == GameplayWatcher.sumJudgements(fcStats) && GameplayWatcher.countMissesIn(fcStats) == 0);
        Check("结算的全连判定用的是 sumJudgements（不再是全加）（源码级）",
              watcherSource.Contains("sumJudgements(ReadMember(info, \"MaximumStatistics\"))"), "GameplayWatcher.cs");

        Check("选歌 mod 从 OsuGameBase.SelectedMods 读（SongSelect 上那个不存在的 Mods 不再读）（源码级）",
              idleSource.Contains("ReadMember(game, \"SelectedMods\")")
              && idleSource.Contains("modSelectOverlay")
              && !idleSource.Contains("ReadMember(screen, \"Mods\")"), "SwaetIdle.cs");
        Check("换了 mod 会让缓存下来的难度报告作废重算（源码级）",
              idleSource.Contains("lastModsSig") && idleSource.Contains("patternModsSig")
              && idleSource.Contains("modsSignature"), "SwaetIdle.cs");
        Check("mod 口径会打进日志（真机排查「DT 到底有没有生效」靠这行）",
              SwaetMods.Note(new[] { new FakeMod("DT") }).Contains("DT")
              && SwaetMods.Note(new[] { new FakeMod("DT") }).Contains("1.5")
              && SwaetMods.Note(Array.Empty<FakeMod>()).Length == 0,
              SwaetMods.Note(new[] { new FakeMod("DT") }));

        // ⑧ 真机 2026-10-03 图一 + 「记忆很弱」：miss 多算 / 压缩又被 Save() 削平 / 追问刚说过的话
        var statDict = new Dictionary<string, int>
        {
            ["Perfect"] = 743, ["Great"] = 270, ["Good"] = 12,
            ["Ok"] = 3, ["Meh"] = 2, ["Miss"] = 5, ["IgnoreMiss"] = 3,
        };
        Check("结算 miss 只数真正的 Miss（成绩单 MISS 5 + IgnoreMiss 3 → 必须报 5，不是 8）",
              GameplayWatcher.countMissesIn(statDict) == 5,
              $"算出来 {GameplayWatcher.countMissesIn(statDict)}（真机图一就是这里多算了 3）");
        Check("结算判定明细能摊平成一行（日志排查用）",
              GameplayWatcher.describeStats(statDict).Contains("Miss=5")
              && GameplayWatcher.describeStats(statDict).Contains("Perfect=743"),
              GameplayWatcher.describeStats(statDict));

        int savedMax2 = SwaetMemory.MaxMessages;
        SwaetMemory.MaxMessages = 6;

        var capList = new List<ChatMessage>();

        for (int i = 0; i < 20; i++)
            capList.Add(new ChatMessage("user", $"第 {i} 句", "", "chat", 1.0));

        SwaetMemory.TrimOldestToCap(capList);
        Check("落盘裁剪用 HardCap（MaxMessages+8）而不是 MaxMessages（否则压缩又是死代码）",
              SwaetMemory.HardCap == 14 && capList.Count == 14 && capList[0].Content == "第 6 句",
              $"HardCap={SwaetMemory.HardCap}，剩 {capList.Count} 条，最旧一条={capList[0].Content}");

        var recallMem = new SwaetMemory();
        recallMem.AddPlayer("你刚才说的那个米档位是什么来着");
        recallMem.AddSwaet("rework 难度 5.309，米档 Reform 6 mid/low。");
        string recallBlock = recallMem.RecallBlock(3);
        Check("「她刚才说过的话」逐字进 system，并写死不许说不记得 / 不许换话题",
              recallBlock.Contains("米档 Reform 6 mid/low") && recallBlock.Contains("不许说不记得")
              && recallBlock.Contains("你刚才说过的话"),
              recallBlock.Split('\n')[0]);

        SwaetMemory.MaxMessages = savedMax2;

        Check("看图不许猜歌名（歌名以选歌栏给的那个为准）（源码级）",
              Persona.BuildScene(new SwaetScene { Type = "look", Song = "A - B", LookFocus = "曲绘" }).Contains("不许猜歌名"),
              "Persona.BuildScene(look)");

        // ★ 用户 2026-10-03：「有些对话的跳出过于公式……不是定时的在某处跳出某条固定的对话，由此可以避免割裂」
        string lookText = Persona.BuildScene(new SwaetScene
        {
            Type = "look", Song = "A - B", LookFocus = "曲绘",
            Material = "【你手里备着的东西（是材料，不是台词）】\n难度 5.3\n⚠️ 别主动报数据，先接住话头。",
        });
        Check("主动开口不再写「这一次只看这一类」（改成先接话头 + 备着的材料当参考）",
              !lookText.Contains("只看这一类") && lookText.Contains("先接住话头")
              && lookText.Contains("你手里备着的东西"),
              lookText.Split('\n')[0]);
        Check("选歌 / 闲聊的主动开口也带上「备着的材料」",
              Persona.BuildScene(new SwaetScene { Type = "select", Song = "A - B", Material = "XX-材料-XX" }).Contains("XX-材料-XX")
              && Persona.BuildScene(new SwaetScene { Type = "idle", Material = "YY-材料-YY" }).Contains("YY-材料-YY"));
        Check("主动开口要有「理由」才算（新图 / 数据变了 / 他很久没动静）（源码级）",
              idleSource.Contains("hasReasonToSpeak") && idleSource.Contains("hasReasonForIdle")
              && idleSource.Contains("不是定时的在某处跳出"), "SwaetIdle.cs");
        Check("材料块写死了「别主动报数据 / 先接话头 / 只挑一个点」",
              idleSource.Contains("别主动报数据") && idleSource.Contains("只挑一个点"), "SwaetIdle.cs");

        // ★ 用户 2026-10-03 补充：「她从游戏中获得的所有信息都不该**公式地**在某处跳出
        //   （除了问 rework 难度和结尾评价）」+「尽量在数据出现较大变化、不符合预期时才评论」
        Check("开局不再有固定开场白（源码级：不再 buildScene(\"start\")）",
              !watcherSource.Contains("buildScene(\"start\")"), "GameplayWatcher.cs");
        Check("连击到点不再播报（源码级：combo 里程碑那支已去掉）",
              !watcherSource.Contains("buildScene(\"combo\""), "GameplayWatcher.cs");
        Check("miss 只在「本来打得好」时才说一句（源码级：miss > lastMiss && runWasGood）",
              watcherSource.Contains("miss > lastMiss && runWasGood"), "GameplayWatcher.cs");
        Check("结算评价仍然保留（唯一的例外之一）",
              watcherSource.Contains("buildScene(\"finish\")"), "GameplayWatcher.cs");

        // ★ 真机 2026-10-24 20:30：从结算界面按返回，osu! 短暂恢复刚才那个 Player，
        //   插件把它当成新一局；Player 随后退出，同一个结算被评了两遍。
        var firstFinish = new SwaetScene
        {
            Type = "finish",
            Song = "Various Artists - Jumpstream Complexes Vol. 2A",
            Difficulty = "Nyan-Nyan Naughty Night [Hylotl]",
            Mode = "mania",
            Score = 810366,
            Acc = 95.24,
            Miss = 30,
            Rank = "S",
            MaxCombo = 695,
            OnResults = true,
        };
        var repeatedFinish = new SwaetScene
        {
            Type = "finish",
            Song = firstFinish.Song,
            Difficulty = firstFinish.Difficulty,
            Mode = firstFinish.Mode,
            Score = firstFinish.Score,
            Acc = firstFinish.Acc,
            Miss = firstFinish.Miss,
            Rank = firstFinish.Rank,
            MaxCombo = 162, // 第二份是打图过程里的当前连击，不是结算的 695
        };
        var anotherFinish = new SwaetScene
        {
            Type = "finish",
            Song = firstFinish.Song,
            Difficulty = firstFinish.Difficulty,
            Mode = firstFinish.Mode,
            Score = 811000,
            Acc = 95.30,
            Miss = 29,
            Rank = "S",
            MaxCombo = 700,
        };

        Check("同一局结算的重复快照指纹相同（连击是过程值 162 也认得出来）",
              SwaetFinishGuard.Key(firstFinish) == SwaetFinishGuard.Key(repeatedFinish),
              SwaetFinishGuard.Key(firstFinish));
        Check("90 秒内第二次收到同一局结算 → 直接挡掉",
              SwaetFinishGuard.ShouldSkip(SwaetFinishGuard.Key(repeatedFinish),
                                           SwaetFinishGuard.Key(firstFinish),
                                           1_000_000, 1_030_000));
        Check("超过窗口 / 成绩不同 / 非结算场景 → 不挡",
              !SwaetFinishGuard.ShouldSkip(SwaetFinishGuard.Key(repeatedFinish),
                                            SwaetFinishGuard.Key(firstFinish),
                                            1_000_000, 1_100_000)
              && !SwaetFinishGuard.ShouldSkip(SwaetFinishGuard.Key(anotherFinish),
                                               SwaetFinishGuard.Key(firstFinish),
                                               1_000_000, 1_030_000)
              && SwaetFinishGuard.Key(new SwaetScene { Type = "select", Song = firstFinish.Song }).Length == 0);

        Check("结算退回已结算的 Player 不再 attach、关掉结算清掉待发快照（源码级）",
              watcherSource.Contains("ReferenceEquals(p, finishedPlayer)")
              && watcherSource.Contains("结算退回的是刚才那一局")
              && watcherSource.Contains("finishedPlayer = player")
              && watcherSource.Contains("pendingFinish = null")
              && watcherSource.Contains("leftResults"), "GameplayWatcher.cs");
        Check("Brain 对同一局结算还有一层指纹去重（源码级）",
              brainSource.Contains("SwaetFinishGuard.ShouldSkip")
              && brainSource.Contains("收到重复快照"), "SwaetBrain.cs");

        // ★ 用户 2026-10-24：「优化后台进程，让当处于后台时不消耗 tokens」。
        Check("后台判断：前台窗口进程 == 自己才算前台；取不到进程号不当后台",
              SwaetPresence.IsSameProcess((uint)Environment.ProcessId, Environment.ProcessId)
              && !SwaetPresence.IsSameProcess((uint)Environment.ProcessId + 1, Environment.ProcessId)
              && !SwaetPresence.IsSameProcess(0, Environment.ProcessId));

        var backoff = new SwaetBackoff(60_000, 30 * 60_000);
        Check("退避：一开始可用", backoff.Ready(1_000));
        long firstWait = backoff.Fail(1_000);
        Check("压缩失败第一次等 60 秒（不是下一帧就重发）",
              firstWait == 60_000 && !backoff.Ready(60_999) && backoff.Ready(61_000),
              $"wait={firstWait} next={backoff.NextAt}");
        long secondWait = backoff.Fail(61_000);
        Check("连续失败翻倍：60 → 120 秒",
              secondWait == 120_000 && !backoff.Ready(180_999) && backoff.Ready(181_000),
              $"wait={secondWait} next={backoff.NextAt}");

        long lastWait = 0;
        for (int i = 0; i < 10; i++)
            lastWait = backoff.Fail(181_000);

        Check("连续失败封顶 30 分钟（不会无限翻倍）", lastWait == 30 * 60_000, $"wait={lastWait}");

        backoff.Success(2_000_000);
        Check("成功后失败次数归零，并至少隔 60 秒再跑",
              backoff.Failures == 0 && !backoff.Ready(2_059_999) && backoff.Ready(2_060_000));

        Check("后台不烧 token：自动评论 / 读图 / 摘要 / 压缩都看前台状态（源码级）",
              brainSource.Contains("SwaetPresence.AutoPaused")
              && brainSource.Contains("backgroundBlockLogged")
              && idleSource.Contains("SwaetPresence.Note()")
              && idleSource.Contains("nextTalkAt += paused")
              && idleSource.Contains("SwaetPresence.AutoPaused"),
              "SwaetBrain.cs + SwaetIdle.cs");
        Check("压缩失败后不每帧重发（源码级）",
              brainSource.Contains("compressionBackoff.Ready")
              && brainSource.Contains("compressionBackoff.Fail")
              && brainSource.Contains("compressionBackoff.Success"), "SwaetBrain.cs");

        // ★ 用户 2026-10-03：「断连（>30/掉>10）、准度掉（>5）、miss 应该**根据图的数据和玩家的水平**
        //   综合决定」—— 这三道门槛现在每局按「这张图对他难不难」算（严格 / 正常 / 宽松）。
        var sensEasy = PlayerLevel.FromDiff(-5, true, "测");
        var sensEven = PlayerLevel.FromDiff(0, true, "测");
        var sensHard = PlayerLevel.FromDiff(4, true, "测");
        var sensUnknown = PlayerLevel.FromDiff(0, false, "");

        Check("评论敏感度按「图 vs 他的水平」分三档：简单更严、偏难更宽",
              sensEasy.MinCombo < sensEven.MinCombo && sensEven.MinCombo < sensHard.MinCombo
              && sensEasy.MinBreak < sensEven.MinBreak && sensEven.MinBreak < sensHard.MinBreak
              && sensEasy.MinAccDrop < sensEven.MinAccDrop && sensEven.MinAccDrop < sensHard.MinAccDrop,
              $"简单(连≥{sensEasy.MinCombo}/掉≥{sensEasy.MinBreak}/准≥{sensEasy.MinAccDrop}) "
              + $"正常({sensEven.MinCombo}/{sensEven.MinBreak}/{sensEven.MinAccDrop}) "
              + $"偏难({sensHard.MinCombo}/{sensHard.MinBreak}/{sensHard.MinAccDrop})");

        Check("比不了（没填水平 / 难度没算出来）就退回正常档，不装懂",
              sensUnknown.MinCombo == sensEven.MinCombo && sensUnknown.MinBreak == sensEven.MinBreak
              && Math.Abs(sensUnknown.MinAccDrop - sensEven.MinAccDrop) < 1e-9,
              sensUnknown.Why);

        // ★ 2026-12-12：热身 / 游玩密度 —— 刚坐下打第一把时，就算图低于他的水平也不许压他
        SwaetWarmup.Reset();
        SwaetWarmup.BeginPlay(3.0, 4, 120);
        SwaetWarmup.EndPlay(60, 3.0, 500, 96.5, judged: true);
        string warmGuard = SwaetWarmup.LevelGuard();
        string warmPrompt = SwaetWarmup.DescribeForPrompt();
        var lowReport = new MapDifficultyReport { SunnyStar = 3.0, RcLabel = "Reform 3 mid", MapName = "测试" };
        var strongSelf = new PlayerLevel.Self("Reform 5 mid", "LN 7 mid");
        string levelWarm = PlayerLevel.DescribeForComment(lowReport, strongSelf, 96.0, 0, 50, true);
        Check("热身：第一把 / 1 分钟 → 判定「还没热身」，评价材料里写死不许拿水平压他",
              !SwaetWarmup.WarmedUp
              && warmGuard.Contains("不许", StringComparison.Ordinal)
              && warmGuard.Contains("热身", StringComparison.Ordinal)
              && warmPrompt.Contains("第 1 把", StringComparison.Ordinal)
              && levelWarm.Contains("还没热身", StringComparison.Ordinal),
              warmGuard);

        SwaetWarmup.BeginPlay(3.0, 4, 120);
        SwaetWarmup.EndPlay(200, 3.0, 1200, 97.2, judged: true);
        SwaetWarmup.BeginPlay(3.0, 4, 160);
        SwaetWarmup.EndPlay(180, 3.0, 1500, 97.8, judged: true);
        string levelWarmDone = PlayerLevel.DescribeForComment(lowReport, strongSelf, 97.0, 0, 80, true);
        Check("热身：打到第 3 把 / 7 分多钟 → 判定已经热身，不再挂「别压他」的提示",
              SwaetWarmup.WarmedUp
              && SwaetWarmup.LevelGuard().Length == 0
              && !levelWarmDone.Contains("还没热身", StringComparison.Ordinal),
              SwaetWarmup.DescribeForPrompt());
        SwaetWarmup.Reset();

        Check("打图评论真的用了这份敏感度、不再是写死的 30/10/5（源码级）",
              watcherSource.Contains("sensitivityNow()") && watcherSource.Contains("sens.MinBreak")
              && watcherSource.Contains("sens.MinAccDrop") && !watcherSource.Contains("lastCombo - combo > 10"),
              "GameplayWatcher.cs");

        // ★ 用户 2026-10-03：「reform dan 过段标准是 acc 96%，ln dan 过段 acc 要求 97%，很严格，
        //   所以应该分更多档来定」—— 准度门槛以**过段线**为锚，并且档位从 3 档扩到 7 档。
        Check("过段准度线的两个端点：米 96%、面 97%（中间按米面比例插值，见下一条）",
              Math.Abs(PlayerLevel.RcPassAcc - 96.0) < 1e-9 && Math.Abs(PlayerLevel.LnPassAcc - 97.0) < 1e-9
              && Math.Abs(PlayerLevel.PassAccFor(null) - 96.5) < 1e-9
              && Math.Abs(PlayerLevel.PassAccFor(new MapDifficultyReport { SunnyLnRatio = 1.0 }) - 97.0) < 1e-9
              && Math.Abs(PlayerLevel.PassAccFor(new MapDifficultyReport { SunnyLnRatio = 0.0 }) - 96.0) < 1e-9);

        var tiers = new List<string>();
        bool monotonic = true;
        double prevCombo = -1, prevDrop = -1, prevAccDrop = -1, prevAccBefore = -1;

        for (int d = -3; d <= 3; d++)
        {
            var s = PlayerLevel.FromDiff(d, true, "测", PlayerLevel.RcPassAcc);
            tiers.Add($"{d:+0;-0;0}级:连≥{s.MinCombo}/掉≥{s.MinBreak}/准掉≥{s.MinAccDrop:F1}/准度线{s.MinAccBefore:F1}");

            // 连击/掉连/准度掉 随"图越难"放宽（变大）；准度线反过来（图越难，线越低）
            if (s.MinCombo <= prevCombo || s.MinBreak <= prevDrop || s.MinAccDrop <= prevAccDrop)
                monotonic = false;

            if (d > -3 && s.MinAccBefore >= prevAccBefore)
                monotonic = false;

            prevCombo = s.MinCombo;
            prevDrop = s.MinBreak;
            prevAccDrop = s.MinAccDrop;
            prevAccBefore = s.MinAccBefore;
        }

        Check("敏感度分 **7 档**（−3 ~ +3），而且随「图越难」单调放宽",
              monotonic && tiers.Count == 7
              && PlayerLevel.FromDiff(-3, true, "测").MinCombo == 12
              && PlayerLevel.FromDiff(3, true, "测").MinCombo == 180,
              string.Join(" | ", tiers));

        Check("准度门槛锚在过段线上：严格档 = 过段线+4.0、宽松档 = 过段线+1.0",
              Math.Abs(PlayerLevel.FromDiff(-3, true, "测", 96.0).MinAccBefore - 100.0) < 1e-9
              && Math.Abs(PlayerLevel.FromDiff(3, true, "测", 97.0).MinAccBefore - 98.0) < 1e-9
              && Math.Abs(PlayerLevel.FromDiff(0, true, "测", 97.0).MinAccBefore - 99.5) < 1e-9,
              $"LN 图正常档：过段线 {97.0} → {PlayerLevel.FromDiff(0, true, "测", 97.0).MinAccBefore:F1}");

        // ★ 用户 2026-10-03：「刚和她说完心情不好她马上开始谈图的数据，一个话题没结束就说下一个话题；
        //   解决方案：谈起一个话题时**暂停她对游戏数据的评价**，直到话题结束且短时间没有新话题」。
        SwaetTopic.Reset();
        SwaetTopic.HoldMs = 180_000;
        SwaetTopic.OnUserText("我今天心情不太好");
        bool lockedAfterMood = SwaetTopic.Locked;
        string topicPrompt = SwaetTopic.BuildPromptBlock();
        SwaetTopic.OnUserText("嗯");
        bool stillLocked = SwaetTopic.Locked;
        SwaetTopic.OnUserText("这张图什么难度");
        bool unlockedAfterGame = !SwaetTopic.Locked;

        Check("聊主人的事时锁住游戏数据评价（提示词写死「不许转去聊游戏数据」），他转回游戏才解锁",
              lockedAfterMood && stillLocked && unlockedAfterGame
              && topicPrompt.Contains("不许转去聊游戏数据") && topicPrompt.Contains("不许另起一个话题"),
              topicPrompt.Split('\n')[0]);

        SwaetTopic.Reset();
        SwaetTopic.HoldMs = 100;
        SwaetTopic.OnUserText("我有点累");
        bool lockedShort = SwaetTopic.Locked;
        System.Threading.Thread.Sleep(150);
        Check("一段时间没再说话 → 话题自动结束（不会一直锁着不放）",
              lockedShort && !SwaetTopic.Locked);

        SwaetTopic.Reset();
        SwaetTopic.OnUserText("刚打完一局，这图多少星");
        Check("纯游戏话题不会误锁（不会把他问数据当成心事）", !SwaetTopic.Locked);

        SwaetTopic.Reset();
        SwaetTopic.OnUserText("今天中午吃了碗牛肉面");
        bool foodLocked = SwaetTopic.Locked;
        SwaetTopic.Reset();
        SwaetTopic.OnUserText("下午开会开了两个小时");
        bool meetingLocked = SwaetTopic.Locked;
        SwaetTopic.Reset();
        SwaetTopic.OnUserText("我回来了");
        bool homeLocked = SwaetTopic.Locked;
        SwaetTopic.Reset();
        SwaetTopic.OnUserText("我心情不好");
        string moodBlock = SwaetTopic.BuildPromptBlock();

        Check("生活琐事（吃了什么 / 开会）也算他的话题 → 不让她拐回游戏",
              foodLocked && meetingLocked, $"吃饭={foodLocked}，开会={meetingLocked}");
        Check("「我回来了」不锁话题（免得他马上开图时，游戏评论被压三分钟）", !homeLocked);
        Check("个人话题锁定期间，连「还打不打图 / 游戏停没停」也不许问",
              moodBlock.Contains("不许问「还打不打图 / 开不开图 / 游戏停没停」"));

        Check("话题锁挡在 Comment 这个唯一入口上（源码级）",
              brainSource.Contains("SwaetTopic.Locked") && brainSource.Contains("releaseHeldScene")
              && brainSource.Contains("正在聊主人的事"), "SwaetBrain.cs");
        Check("聊天时把话题规矩拼进 system（源码级）",
              brainSource.Contains("SwaetTopic.OnUserText(text)") && brainSource.Contains("SwaetTopic.BuildPromptBlock()"),
              "SwaetBrain.cs");

        SwaetTopic.Reset();
        SwaetTopic.HoldMs = 180_000;
        Check("日志里会记下主人的原话（否则「她说忘了」根本没法复盘）（源码级）",
              brainSource.Contains("[聊天] 主人说"), "SwaetBrain.cs");

        // ⑨ 账号画像里的千分位数字被误判成"编的"（真机 2026-10-03 11:19 抓到）
        var profileAllowed = SwaetNumberGate.CollectAllowed(
            "昵称 Power-link（osu!mania），pp 10,700，全球排名 #5,230，国内排名 #1,030，总分 6,003,694,446");
        Check("画像里的千分位：她说「10700」「5230」都不算编（以前 10,700 被解析成 10.7 → 误判）",
              SwaetNumberGate.FindSuspicious("你 pp 都 10700 了，排名 5230", profileAllowed).Count == 0
              && SwaetNumberGate.FindSuspicious("你 pp 都 99999 了", profileAllowed).Count == 1,
              $"10700/5230 → {SwaetNumberGate.FindSuspicious("你 pp 都 10700 了，排名 5230", profileAllowed).Count} 个可疑；"
              + $"99999 → {SwaetNumberGate.FindSuspicious("你 pp 都 99999 了", profileAllowed).Count} 个可疑");
        Check("千分位还原没把小数写法弄坏（1,5 仍按小数点读）",
              SwaetNumberGate.FindSuspicious("准度 1.5", SwaetNumberGate.CollectAllowed("准度 1,5")).Count == 0);

        // ⑪ 长期记忆去重（真机 2026-10-04 抓到：20 条里有 6 条是同一件事的不同版本）
        Check("长期记忆判重：同一个意思的不同版本算「同一件事」，不同的事不算",
              SwaetMemory.SameFact("主人音游累计时长约414小时，pp约10,700且排名上升，准度仍是短板",
                                   "主人音游累计时长约415小时，pp约10,700且排名上升，但准度仍是短板")
              && !SwaetMemory.SameFact("主人音游累计时长约415小时，准度是短板",
                                       "主人常无视我的搭话，我会戳他求回应"));

        // 阈值是拿真机 memory.json 量出来的（0.53）：这三个案例就是当时量到的 0.588 / 0.541 / 0.447
        Check("判重阈值 0.53 的实测标定：0.588 / 0.541 那两对要并、0.447 那对（多一层信息）不能并",
              SwaetMemory.SameFact("主人除打音游外还开发音游相关插件（如自动下图、自动操作选项），常长时间闷头敲代码不理我。",
                                   "主人除了打音游，还在开发音游相关插件（如自动下图、自动操作选项），常因此长时间不理我。")
              && SwaetMemory.SameFact("打图时绝不能说“你能收/该收了/平时该收”及其任何变体，也不做鼓励、催促或走势评价；只如实报断连、掉分，认可已打出的段落，不劝换图、不预言收歌；他把打高分和能收分得很清，低难度图也一样。",
                                      "打图时我绝不能对主人说“你能收/该收了/平时该收/本来该收”及其任何变体，也不做鼓励、催促、走势评价或事后点评；只如实报断连掉分、认可已打出的段落，不劝换图、不预言收歌。")
              && !SwaetMemory.SameFact("主人常无视我的搭话，我会主动凑近屏幕、戳他求回应。",
                                       "主人常无视我的搭话，我独自等他时会觉得没意思，会主动戳他求回应。"));

        var dedupMem = new SwaetMemory();
        dedupMem.LongTerm.Add("主人音游累计时长约414小时，pp约10,700且排名上升，准度仍是短板");
        dedupMem.ApplyCompression(new List<ChatMessage>(),
                                  new[] { "主人音游累计时长约415小时，pp约10,700且排名上升，准度仍是短板" });
        Check("压缩写进长期记忆时：同义的新版本替换旧版本（不会两条并列）",
              dedupMem.LongTerm.Count == 1 && dedupMem.LongTerm[0].Contains("415"),
              $"LongTerm={dedupMem.LongTerm.Count} 条：{string.Join(" | ", dedupMem.LongTerm)}");
        Check("压缩请求里写死了「同一件事只输出合并后的最新一句」",
              SwaetMemory.BuildCompressionUser(new List<ChatMessage>(), new List<string> { "旧的一条" })
                        .Contains("只输出合并后的最新那一句"));

        var dd = new SwaetMemory();
        dd.LongTerm.Add("主人音游累计时长约414小时，pp约10,700且排名上升，准度仍是短板");
        dd.LongTerm.Add("主人常无视我的搭话，我会戳他求回应。");
        dd.LongTerm.Add("主人音游累计时长约415小时，pp约10,700且排名上升，但准度仍是短板");
        dd.DedupeLongTerm();
        Check("读档时会把长期记忆里的重复版本清掉（只留最新那条）",
              dd.LongTerm.Count == 2 && dd.LongTerm[0].Contains("常无视") && dd.LongTerm[1].Contains("415"),
              $"剩 {dd.LongTerm.Count} 条：{string.Join(" | ", dd.LongTerm)}");

        // ⑩ 结算场景文本：最高连击不能取"当前连击"，也不能同一个数拼两遍
        string finishText = Persona.BuildScene(new SwaetScene
        {
            Type = "finish", Song = "A - B", Acc = 98.95, Miss = 0,
            Combo = 488, MaxCombo = 1035, Rank = "S", OnResults = true,
        });
        Check("结算场景文本：最高连取 MaxCombo（不是当前连 488），同一个数也不重复拼两遍",
              finishText.Contains("最高连 1035") && !finishText.Contains("488")
              && !finishText.Contains("最大连")
              && System.Text.RegularExpressions.Regex.Matches(finishText, "1035").Count == 1,
              finishText);

        // ★ 用户 2026-10-04：「准度门槛可以根据 **rework 之后图的米面比例**来定夺」——
        //   不再是"LN 图 97 / 米图 96"的一刀切，而是按长条占比在 96~97 之间插值。
        Check("过段线按米面比例插值：纯米 96.0 / 各半 96.5 / 纯面 97.0",
              Math.Abs(PlayerLevel.PassAccFor(new MapDifficultyReport { SunnyLnRatio = 0.0 }) - 96.0) < 1e-9
              && Math.Abs(PlayerLevel.PassAccFor(new MapDifficultyReport { SunnyLnRatio = 0.5 }) - 96.5) < 1e-9
              && Math.Abs(PlayerLevel.PassAccFor(new MapDifficultyReport { SunnyLnRatio = 1.0 }) - 97.0) < 1e-9
              && Math.Abs(PlayerLevel.PassAccFor(new MapDifficultyReport { SunnyLnRatio = 0.3 }) - 96.3) < 1e-9
              && Math.Abs(PlayerLevel.PassAccFor(null) - 96.5) < 1e-9,
              $"0%→{PlayerLevel.PassAccFor(new MapDifficultyReport { SunnyLnRatio = 0.0 }):F2} "
              + $"30%→{PlayerLevel.PassAccFor(new MapDifficultyReport { SunnyLnRatio = 0.3 }):F2} "
              + $"100%→{PlayerLevel.PassAccFor(new MapDifficultyReport { SunnyLnRatio = 1.0 }):F2}");

        Check("米面比例也会影响门槛本身（面多 → 过段线高 → 门槛跟着高）",
              PlayerLevel.FromDiff(0, true, "测", PlayerLevel.PassAccFor(new MapDifficultyReport { SunnyLnRatio = 1.0 })).MinAccBefore
              > PlayerLevel.FromDiff(0, true, "测", PlayerLevel.PassAccFor(new MapDifficultyReport { SunnyLnRatio = 0.0 })).MinAccBefore);

        // ★ 用户 2026-10-04：「这些算法，包括之前的算法（话题锁等）**不能出现在她的对话中**」
        Check("机制闸门：她嘴里出现「话题锁/权重/门槛/算法」这类词会被抓",
              SwaetMetaGate.FindMeta("我按门槛和权重算的，话题锁还开着呢").Count >= 3
              && SwaetMetaGate.FindMeta("我的算法参数都记在长期记忆里").Count >= 3
              && SwaetMetaGate.FindMeta("这图长条多，你准度还行").Count == 0
              && SwaetMetaGate.FindMeta("我还记得你说过的话").Count == 0,
              string.Join("、", SwaetMetaGate.FindMeta("我按门槛和权重算的，话题锁还开着呢")));

        Check("机制闸门的重说提醒写死了「一个字都不许出现在你嘴里」",
              SwaetMetaGate.BuildWarning(new List<string> { "权重" }).Contains("一个字都不许出现在你嘴里")
              && SwaetMetaGate.BuildWarning(new List<string> { "权重" }).Contains("不许解释原理"));

        Check("机制闸门接在闸门链上、而且重说后还会再查一次（源码级）",
              brainSource.Contains("SwaetMetaGate.FindMeta(reply?.Text)")
              && brainSource.Contains("SwaetMetaGate.FindMeta(retry?.Text)")
              && brainSource.Contains("SwaetMetaGate.BuildWarning(meta)"), "SwaetBrain.cs");

        Check("人设里也写死了「不许提自己的机制」（源码级）",
              File.ReadAllText(Path.Combine(sourceDir, "Persona.cs")).Contains("也不许提自己的机制"),
              "Persona.cs");

        // ★ 用户 2026-10-04 第 3 条：心情变量（可同时多个）实时变化、影响话与表情
        SwaetMood.Reset();
        SwaetMood.ApplyUserText("今天心情不太好，有点想哭");
        string moodBad = SwaetMood.Describe();
        string? moodEmotion = SwaetMood.EmotionHint();
        SwaetMood.Reset();
        SwaetMood.ApplyUserText("谢谢你，你真好");
        string moodGood = SwaetMood.Describe();

        Check("心情变量：他说难受 → 担心/低落（而且话风指引里写死不许报数字），他说谢谢 → 开心 + 害羞",
              moodBad.Contains("担心") && moodBad.Contains("低落") && moodBad.Contains("不许")
              && moodEmotion is "sad" or "shy"
              && moodGood.Contains("开心") && moodGood.Contains("害羞"),
              $"难受→「{moodBad.Split('\n')[0]}」表情 {moodEmotion}；谢谢→「{moodGood.Split('\n')[0]}」");

        SwaetMood.Reset();
        SwaetMood.ApplyEvent("headpat");
        bool shyAfterPat = SwaetMood.EmotionHint() == "shy";
        SwaetMood.Reset();
        SwaetMood.ApplyEvent("finish", acc: 99.8, fullCombo: true);
        bool happyAfterFc = SwaetMood.ScoreOf("happy") > 0.3;
        Check("心情变量：摸头 → 害羞表情；满连收尾 → 开心", shyAfterPat && happyAfterFc,
              $"摸头 shy={SwaetMood.ScoreOf("shy"):F2}；满连 happy={SwaetMood.ScoreOf("happy"):F2}");

        SwaetMood.Reset();
        SwaetMood.Bump("happy", 0.9);
        double moodBefore = SwaetMood.ScoreOf("happy");
        SwaetMood.DebugAdvance(SwaetMood.HalfLifeMs);
        SwaetMood.Decay();
        double moodAfter = SwaetMood.ScoreOf("happy");
        Check("心情会按时效回落（半衰期 4 分钟 → 剩一半左右）",
              moodAfter > moodBefore * 0.4 && moodAfter < moodBefore * 0.6,
              $"{moodBefore:F2} → {moodAfter:F2}");

        // ★ 2026-12-12：侧边栏「好感」改成当前心情；每个心情名必须**两个字**
        var moodNameList = new List<string>();
        foreach (string kind in SwaetMood.Kinds)
        {
            foreach (double value in new[] { 0.1, 0.5, 0.9 })
                moodNameList.Add(SwaetMood.NameOf(kind, value));
        }

        SwaetMood.Reset();
        SwaetMood.Bump("annoyed", 0.8);
        SwaetMood.Bump("down", 0.45);
        string dominant = SwaetMood.Label();
        bool refuseHit = SwaetMood.WouldRefuse(0.05, out _);
        bool refuseMiss = !SwaetMood.WouldRefuse(0.9, out _);
        Check("心情：每个心情名都是两个字，主导心情也只显示两个字（侧边栏胶囊）",
              moodNameList.All(n => n.Length == 2) && dominant.Length == 2,
              string.Join("、", moodNameList.Distinct()) + " → 当前 " + dominant);
        Check("心情：极差心情才会破罐破摔拒绝评价（12% 低概率，掷高就不拒）",
              refuseHit && refuseMiss,
              $"掷 0.05={refuseHit} / 掷 0.9={refuseMiss}（恼火 {SwaetMood.ScoreOf("annoyed"):F2}，低落 {SwaetMood.ScoreOf("down"):F2}）");
        Check("心情：评价尺度会随心情变严 / 变宽（进 prompt 的一句话）",
              SwaetMood.Strictness() > 0.2 && SwaetMood.EvaluationScaleBlock().Contains("更挑"),
              $"strict={SwaetMood.Strictness():F2}");
        SwaetMood.Reset();

        // ★ 用户 2026-10-24 第 3 条：情绪按内容 + 强度产生，持续时间按情绪不同
        SwaetEmotionState.Reset();
        SwaetEmotionState.ApplyUserText("你真的好烦啊！！");
        string angryKind = SwaetEmotionState.Kind;
        double angryRemain = SwaetEmotionState.RemainingSeconds;
        double angryIntensity = SwaetEmotionState.Intensity;

        SwaetEmotionState.Reset();
        SwaetEmotionState.ApplyUserText("我有点难过");
        double sadRemain = SwaetEmotionState.RemainingSeconds;

        SwaetEmotionState.Reset();
        SwaetEmotionState.ApplyUserText("卧槽？");
        double shockRemain = SwaetEmotionState.RemainingSeconds;

        Check("情绪：他说「好烦啊！！」→ 生气，且强度/时长都跟着上去",
              angryKind == "angry" && angryIntensity >= 0.6 && angryRemain > 60,
              $"{angryKind} i={angryIntensity:F2} {angryRemain:F0}s");

        Check("不同情绪持续不同时间：难过 > 生气 > 惊讶",
              sadRemain > angryRemain && angryRemain > shockRemain,
              $"sad={sadRemain:F0}s angry={angryRemain:F0}s shock={shockRemain:F0}s");

        SwaetEmotionState.Reset();
        SwaetEmotionState.ApplyUserText("你特别可爱！！");
        string shyPick = SwaetEmotionState.Pick(0.5) ?? "null";
        var shyWeights = SwaetEmotionState.Weights();

        SwaetEmotionState.Reset();
        SwaetEmotionState.ApplyUserText("滚开！");
        var angryWeights = SwaetEmotionState.Weights();

        Check("表情权重：害羞时 shy 最高、生气时 angry 最高（不是永远同一个表情）",
              shyPick == "shy"
              && shyWeights["shy"] > shyWeights["laugh"]
              && angryWeights["angry"] > angryWeights["laugh"],
              $"shy={shyWeights["shy"]:F2} laugh={shyWeights["laugh"]:F2} angry={angryWeights["angry"]:F2}");

        SwaetEmotionState.Reset();
        SwaetEmotionState.ApplyUserText("你特别可爱！！");
        SwaetEmotionState.ApplyUserText("烦");
        Check("强情绪不会被一句弱情绪立刻顶掉（避免表情乱跳）",
              SwaetEmotionState.Kind == "shy",
              SwaetEmotionState.Kind);
        SwaetEmotionState.Reset();

        Check("情绪接在聊天 / 评论 / 表情三段兜底上（源码级）",
              brainSource.Contains("SwaetEmotionState.ApplyUserText(text)")
              && brainSource.Contains("SwaetEmotionState.ApplyEvent(")
              && brainSource.Contains("SwaetEmotionState.Pick()")
              && brainSource.Contains("SwaetEmotionState.Describe()"),
              "SwaetBrain.cs");

        // ★ 用户 2026-10-24 第 2 条：评论角度轮换 + 段落/日常材料
        var sectionScene = new SwaetScene
        {
            Type = "break", Song = "A - B", Section = "中段", DensityNow = 9,
            Acc = 97.2, AccTrend = "在往下掉", Miss = 3, Combo = 120,
        };

        Check("评论导演：断连时不只有「你的水平不该」，能挑到段落 / 准度 / 安慰 / 日常等角度",
              SwaetCommentDirector.Choose(sectionScene, 0.0).Contains("断在")
              && SwaetCommentDirector.Choose(sectionScene, 0.99).Contains("日常"),
              SwaetCommentDirector.Choose(sectionScene, 0.0) + " / " + SwaetCommentDirector.Choose(sectionScene, 0.99));

        Check("评论闸门：认出「以你的水平 / 稳住」这类万能句，并给换角度提醒",
              SwaetCommentGate.FindBoilerplate("以你的水平这图不该打成这样") == "以你的水平"
              && SwaetCommentGate.FindBoilerplate("以你水平这图不该打成这样") == "以你水平"
              && SwaetCommentGate.FindBoilerplate("稳住，别慌") != null
              && SwaetCommentGate.AngleWarning("稳住").Contains("换一个**具体的点**"),
              SwaetCommentGate.FindBoilerplate("稳住，别慌") ?? "null");

        string natural = SwaetSpeech.Naturalize("（凑近屏幕）S 评级，准度 98.50%，最高连击 1035，miss 5 个，谱面这段，血量只剩 12%。");
        Check("口癖归一：准度→acc、谱面→图、S 评级→S 级、最高连击→最高连、miss 5 个→5 miss",
              natural == "（凑近屏幕）S 级，acc 98.50%，最高连 1035，5 miss，图这段，血只剩 12%。",
              natural);
        Check("口癖归一：连击 2784 → 2784 连、成绩单 → 结算页、断连 → 断",
              SwaetSpeech.Naturalize("连击 2784，成绩单上写着断连了") == "2784 连，结算页上写着断了",
              SwaetSpeech.Naturalize("连击 2784，成绩单上写着断连了"));

        string focus = SwaetCommentDirector.Build(sectionScene);
        Check("评论导演的输出是「只挑一个角度」+ 这一条用得上的材料",
              focus.Contains("这一句从哪个角度说") && focus.Contains("最多提一个数字")
              && focus.Contains("中段"),
              focus.Split('\n')[0]);

        string sectionUser = Persona.BuildScene(new SwaetScene
        {
            Type = "section", Song = "A - B", Section = "中段", DensityNow = 9,
            Acc = 97.2, AccTrend = "还算稳", PatternNow = "（这段的情况：现在很密，双押多）",
        });
        Check("段落评论：材料里带上「走到哪一段 / 这一段密不密」，而不是整首数据",
              sectionUser.Contains("中段") && (sectionUser.Contains("有点密") || sectionUser.Contains("很密")),
              sectionUser.Substring(0, Math.Min(80, sectionUser.Length)));

        string dailyUser = Persona.BuildScene(new SwaetScene
        {
            Type = "daily", Song = "A - B", DailyNote = "（现在是下午，他还没吃饭）",
        });
        Check("打图途中日常：明确写「别评价成绩」",
              dailyUser.Contains("没出什么大事") && dailyUser.Contains("别评价成绩"), dailyUser);

        // ★ 用户 2026-10-24 第 4 条：哨兵判断（纯函数）
        SwaetSentinel.Reset();
        var sentinelBusy = new SwaetSentinel.Snapshot { Busy = true, BusyMs = 120_000 };

        var sentinelSelect = new SwaetSentinel.Snapshot
        {
            InSongSelect = true, HasMap = true, HasDifficulty = false,
        };

        var sentinelGame = new SwaetSentinel.Snapshot
        {
            InGameplay = true, LastPollAgeMs = 12_000,
        };

        Check("哨兵：卡在「正在想」超过一分半 → 放掉 Busy",
              SwaetSentinel.Evaluate(sentinelBusy).Contains(SwaetSentinel.Repair.ResetBusy));
        Check("哨兵：选歌有图却没难度 → 补算；打图采样卡住 → 重采",
              SwaetSentinel.Evaluate(sentinelSelect).Contains(SwaetSentinel.Repair.RecomputeDifficulty)
              && SwaetSentinel.Evaluate(sentinelGame).Contains(SwaetSentinel.Repair.ResetWatcher));
        Check("哨兵：状态正常时不乱动",
              SwaetSentinel.Evaluate(new SwaetSentinel.Snapshot
              {
                  InGameplay = true, LastPollAgeMs = 1000, OverlayWanted = true, OverlayVisible = true,
              }).Count == 0);

        Check("评论/情绪/哨兵/摘要都接进了主路（源码级）",
              brainSource.Contains("SwaetCommentDirector.Build(scene)")
              && brainSource.Contains("SwaetContext.DailyNote(memory)")
              && idleSource.Contains("SwaetSentinel.Tick(plugin)")
              && idleSource.Contains("MaybeUpdateRollingSummary"),
              "SwaetBrain.cs / SwaetIdle.cs");

        Check("心情进 system、也跟着记忆落盘读档（源码级）",
              brainSource.Contains("SwaetMood.Describe()") && brainSource.Contains("SwaetMood.ApplyUserText(text)")
              && brainSource.Contains("SwaetMood.ApplyEvent(")
              && memorySource.Contains("MoodScores = SwaetMood.Snapshot()")
              && memorySource.Contains("SwaetMood.Restore("), "SwaetBrain.cs / SwaetMemory.cs");

        // ★ 第 2、4 条：话题多样性 + 按"现在在干什么"定权重
        var wGame = SwaetSmallTalk.WeightsFor("finish");
        var wSelect = SwaetSmallTalk.WeightsFor("select");
        var wIdle = SwaetSmallTalk.WeightsFor("idle");
        string seedIdle = SwaetSmallTalk.Build("idle", 0.6);
        string seedPlay = SwaetSmallTalk.Build("finish", 0.05);

        Check("话题权重按情境走：打图几乎只聊局面、选歌图和日常各半、闲着日常为主",
              wGame.Game > 0.8 && wSelect.Daily > 0.3 && wIdle.Daily > wIdle.Game && wSelect.Daily > wGame.Daily,
              $"打图 {wGame.Game:F2}/{wGame.Daily:F2}｜选歌 {wSelect.Game:F2}/{wSelect.Daily:F2}｜闲着 {wIdle.Game:F2}/{wIdle.Daily:F2}");

        Check("话题种子给的是「方向」而不是台词，并写死「自己想 / 别复读 / 没联网不许编新闻」",
              seedIdle.Contains("别每次都说同一类") && seedIdle.Contains("现想")
              && seedIdle.Contains("没有联网") && seedIdle.Contains("不许编")
              && seedPlay.Contains("眼前这局"),
              seedIdle.Split('\n')[1]);

        Check("选歌/闲聊/读图三条主动开口都把话题种子拼进去了（源码级）",
              idleSource.Contains("SwaetSmallTalk.Build(sceneType") && idleSource.Contains("buildMaterial(\"select\")")
              && idleSource.Contains("buildMaterial(\"idle\")") && idleSource.Contains("buildMaterial(\"look\")"),
              "SwaetIdle.cs");

        // ★ 第 1 条：有时效性 + 严格依据记忆
        long nowMs = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        var t1 = new ChatMessage("user", "刚说的话") { AtMs = nowMs - 30_000 };
        var t2 = new ChatMessage("user", "五分钟前") { AtMs = nowMs - 5 * 60_000 };
        var t3 = new ChatMessage("user", "两小时前") { AtMs = nowMs - 2 * 3600_000 };
        var t4 = new ChatMessage("user", "30 小时前") { AtMs = nowMs - 30 * 3600_000 };
        var t5 = new ChatMessage("user", "50 小时前") { AtMs = nowMs - 50 * 3600_000 };

        Check("记忆带时效标注：刚刚 / N 分钟前 / N 小时前 / 昨天 / N 天前",
              SwaetMemory.RelativeLabel(t1) == "刚刚" && SwaetMemory.RelativeLabel(t2) == "5 分钟前"
              && SwaetMemory.RelativeLabel(t3) == "2 小时前" && SwaetMemory.RelativeLabel(t4) == "昨天"
              && SwaetMemory.RelativeLabel(t5) == "2 天前",
              $"{SwaetMemory.RelativeLabel(t1)}｜{SwaetMemory.RelativeLabel(t2)}｜{SwaetMemory.RelativeLabel(t3)}｜"
              + $"{SwaetMemory.RelativeLabel(t4)}｜{SwaetMemory.RelativeLabel(t5)}");

        string grounding = SwaetMemory.GroundingBlock();
        Check("「你只知道这些」写死：不许编、不许装记得、要用时间标注分清新旧",
              grounding.Contains("你只知道这些") && grounding.Contains("一个字都不许编")
              && grounding.Contains("没有联网") && grounding.Contains("时间标注"),
              grounding.Split('\n')[0]);

        Check("记忆块里真的带上了相对时间（源码级）", memorySource.Contains("RelativeLabel(m)"), "SwaetMemory.cs");

        // ★ v0.5：聊天记录在主侧边栏的「记录」视图里
        string chatBoxSource = File.ReadAllText(Path.Combine(sourceDir, "SwaetSidebar.cs"));
        Check("主侧边栏有「记录」按钮 + 历史视图（记录她说过的每一句）",
              chatBoxSource.Contains("OsuIcon.Clock") && chatBoxSource.Contains("historyView")
              && chatBoxSource.Contains("buildHistory") && chatBoxSource.Contains("SwaetMemory.RelativeLabel("),
              "SwaetSidebar.cs");

        // ★ 用户 2026-10-04：「把真正的联网搜索接上」
        Check("他说「搜一下 X」→ 抠出查询词；普通聊天不会被当成搜索",
              SwaetWeb.QueryFromUserText("帮我查一下 osu! 世界第一是谁") == "osu! 世界第一是谁"
              && SwaetWeb.QueryFromUserText("搜一下 hikariii 插件") == "hikariii 插件"
              && SwaetWeb.QueryFromUserText("这图挺难的") == null,
              $"查→{SwaetWeb.QueryFromUserText("帮我查一下 osu! 世界第一是谁")}");

        const string ddgHtml =
            "<div class=\"result\"><a rel=\"nofollow\" class=\"result__a\" " +
            "href=\"//duckduckgo.com/l/?uddg=https%3A%2F%2Fexample.com%2Fa&amp;rut=1\">第一条 &amp; 标题</a></div>" +
            "<a class=\"result__snippet\" href=\"#\">这是<b>摘要</b>一。</a>" +
            "<div class=\"result\"><a class=\"result__a\" href=\"https://example.org/b\">第二条</a></div>" +
            "<div class=\"result__snippet\">摘要二</div>";

        var ddgHits = SwaetWeb.ParseDuckDuckGo(ddgHtml);

        // ★ 默认后端：Bing（实测这台机器上 DuckDuckGo 全超时、Bing 200/1 秒）
        const string bingHtml =
            "<ol id=\"b_results\"><li class=\"b_algo\" data-id iid=SERP.1><link rel=\"stylesheet\" href=\"/rp/x.css\"/>" +
            "<h2><a href=\"https://osu.ppy.sh/\">welcome‬ | ‭osu!‬</a></h2>" +
            "<p>3 天之前&ensp;&#0183;&ensp;With Ouendan/EBA, Taiko and original gameplay modes.</p></li>" +
            "<li class=\"b_algo\"><h2><a href=\"https://osu.ppy.sh/home/download\">download   |  osu!</a></h2>" +
            "<p>Download osu! for Windows.</p></li></ol>";

        var bingHits = SwaetWeb.ParseBing(bingHtml);
        Check("Bing 结果页能解析出标题 / 摘要 / 链接（方向控制符与实体都清掉）",
              bingHits.Count == 2
              && bingHits[0].Url == "https://osu.ppy.sh/"
              && bingHits[0].Title.Contains("osu!")
              && !bingHits[0].Title.Contains("\u202a")
              && bingHits[0].Snippet.Contains("Ouendan")
              && bingHits[1].Url.EndsWith("/download", StringComparison.Ordinal),
              bingHits.Count == 0 ? "没解析出来" : $"{bingHits.Count} 条：{bingHits[0].Title}｜{bingHits[1].Title}");

        Check("默认搜索后端是 DeepSeek 官方（可改 bing / duckduckgo / custom）",
              new SwaetConfig().WebSearchProvider == "deepseek");

        // ★ 用户 2026-10-04：「她不能根据我的话**来检索网上适合的信息**来回答吗」→ 自动判断 + 自己拼查询词
        var autoWeather = SwaetWeb.AutoQuery("帮我看看明天南宁什么天气");
        var autoNews = SwaetWeb.AutoQuery("网上最近有什么好玩的事情");
        var autoWho = SwaetWeb.AutoQuery("osu! 世界第一现在是谁");
        var autoGame = SwaetWeb.AutoQuery("这张图什么难度");
        var autoRecommend = SwaetWeb.AutoQuery("给我推荐一张图打吧");
        var autoPersonal = SwaetWeb.AutoQuery("我今天心情不太好");
        var autoPlain = SwaetWeb.AutoQuery("嗯，知道了");
        var autoNo = SwaetWeb.AutoQuery("没有呢");
        var autoStill = SwaetWeb.AutoQuery("还没过第二段？");
        var autoOpening = SwaetWeb.AutoQuery("开头什么配置");
        var autoStyle = SwaetWeb.AutoQuery("别急着抢是什么说法，ai味");

        Check("自动联网判定：天气 / 网上最近 / 谁 都会去查，而且**自己拼好查询词**",
              autoWeather.Need && autoWeather.Query == "南宁 明天 天气预报"
              && autoNews.Need && autoWho.Need && autoWho.Query == "osu! 世界第一",
              $"天气→「{autoWeather.Query}」（命中「{autoWeather.Why}」）｜谁→「{autoWho.Query}」");

        // ⚠️ 实测依据（2026-10-04）：问句直接丢给 Bing 会被带跑 —
        //    「明天南宁什么天气 天气预报」前三条是**鲁迅《明天》**；
        //    「南宁 明天 天气预报」前三条全是真天气站（带「12 小时之前」）。
        Check("查询词会压成关键词式（疑问词换空格），天气类的形状是「地名 [明天] 天气预报」",
              SwaetWeb.AutoQuery("请问一下，明天南宁的天气怎么样呢").Query == "南宁 明天 天气预报"
              && SwaetWeb.AutoQuery("南宁天气预报").Query == "南宁 天气预报"
              && SwaetWeb.AutoQuery("最近 osu! 有什么比赛").Query.Contains("比赛"),
              SwaetWeb.AutoQuery("请问一下，明天南宁的天气怎么样呢").Query);

        Check("自动联网判定（反例）：问这张图 / 推荐图 / 心情 / 闲聊 / 「你在干嘛」「最近好累」—— 一律不搜",
              !autoGame.Need && !autoRecommend.Need && !autoPersonal.Need && !autoPlain.Need
              && !SwaetWeb.AutoQuery("你在干嘛").Need
              && !SwaetWeb.AutoQuery("今天好累").Need
              && !SwaetWeb.AutoQuery("最近好累").Need
              && !SwaetWeb.AutoQuery("你觉得我厉害吗").Need
              && !SwaetWeb.NeedsWeb("你在干嘛"),
              $"图={autoGame.Need} 推荐={autoRecommend.Need} 心情={autoPersonal.Need} 闲聊={autoPlain.Need}");
        Check("自动联网判定（反例）：纯应答 / 图内进度 / 开头配置 / 说话方式吐槽 —— 不搜",
              !autoNo.Need && !autoStill.Need && !autoOpening.Need && !autoStyle.Need,
              $"没有呢={autoNo.Need} 还没过第二段={autoStill.Need} 开头配置={autoOpening.Need} AI味={autoStyle.Need}");

        // ★ 2026-11-28（用户：「看最近的几条记录，可以发现搜索地方不当」）：
        //   真机拿主人原话搜过「我的号不是我打的是谁打的 别说这种话」和「的，蠢」。
        Check("搜索闸门：拿主人原话 / 情绪词当查询词 → 不是能搜的东西",
              !SwaetWeb.LooksLikeSearchableQuery("我的号不是我打的是谁打的 别说这种话")
              && !SwaetWeb.LooksLikeSearchableQuery("的，蠢")
              && !SwaetWeb.LooksLikeSearchableQuery("为什么老是搜索")
              && SwaetWeb.LooksLikeSearchableQuery("Junk - Sparkle of Moment"));

        Check("真机那两句不会再触发自动搜索",
              !SwaetWeb.AutoQuery("我的号不是我打的是谁打的，别说这种话").Need
              && !SwaetWeb.AutoQuery("你为啥要搜？").Need
              && !SwaetWeb.AutoQuery("没有呢").Need);

        Check("正常外部查询不受影响（天气 / 世界第一 / 作品名）",
              SwaetWeb.AutoQuery("今天南宁天气怎么样").Need
              && SwaetWeb.AutoQuery("osu! 世界第一现在是谁").Need
              && SwaetWeb.LooksLikeSearchableQuery("osu! 世界第一")
              && SwaetWeb.LooksLikeSearchableQuery("Blue Archive 主题曲"));

        Check("查询词会剥掉口语（帮我 / 请问 / 吗呢吧）",
              SwaetWeb.CleanQuery("请问一下，明天南宁的天气怎么样呢") == "明天南宁的天气怎么样"
              && SwaetWeb.CleanQuery("帮我看看 osu! 世界第一是谁吗") == "osu! 世界第一是谁",
              SwaetWeb.CleanQuery("请问一下，明天南宁的天气怎么样呢"));

        // ★ 2026-11-14：搜索「明明有搜索能力却不执行」的一半原因是查询词只剩代词。
        var songOrigin = SwaetWeb.QueryFromUserText("帮我搜索一下这张出自哪里", "Team.ねこかん 片霧烈火 - Salvage");
        var songAuto = SwaetWeb.AutoQuery("这首歌出自哪里", "Team.ねこかん 片霧烈火 - Salvage");
        var retryQuery = SwaetWeb.BuildFollowUpQuery("不是，是Moriko_", "帮我看看Moriko_的玩家数据",
                                                    "我搜不到，osu 官网用户页也不认这个名字。");

        Check("「这首歌出自哪里」会先把指代换成当前曲目/谱面，再补「出处」限定词",
              songOrigin != null && songOrigin.Contains("Salvage") && songOrigin.Contains("出处")
              && songAuto.Need && songAuto.Query.Contains("Salvage") && songAuto.Query.Contains("出处")
              && !SwaetWeb.AutoQuery("这首歌出自哪里").Need,
              $"显式='{songOrigin}' 自动='{songAuto.Query}'");

        Check("重搜只拿他上一句里的实体，不再把她上一轮的「搜不到」拼进查询词",
              retryQuery != null && retryQuery.Contains("Moriko_")
              && !retryQuery.Contains("搜不到") && !retryQuery.Contains("名字")
              && retryQuery.Contains("osu"),
              retryQuery ?? "null");

        Check("「谱面库里找同曲风」不联网，并且识别成“本地能力边界”",
              SwaetWeb.LooksLikeLocalMapStyleRequest("那你找一首同样是这个曲风的我谱面库里有的给我")
              && !SwaetWeb.LooksLikeLocalMapStyleRequest("推荐一首歌")
              && !SwaetWeb.AutoQuery("那你找一首同样是这个曲风的我谱面库里有的给我").Need);

        Check("没有真实结果时，「在翻 / 快好了 / 最后两首」会被换成实话",
              SwaetPromiseGate.Find("快了，就差最后几首对一下") != null
              && SwaetPromiseGate.Find("还没，翻得有点乱") != null
              && SwaetPromiseGate.Find("害我翻半天") != null
              && SwaetPromiseGate.Find("我查到了，是 mrekk") == null
              && SwaetPromiseGate.Honest(true).Contains("标签")
              && SwaetPromiseGate.Honest(true).Contains("没法在后台"));

        Check("被抓包后嘴硬（翻没翻你心里没数）会被换成认错",
              SwaetWeb.LooksLikeDeceptionAccusation("你翻个屁，你根本就没有能力这样做")
              && SwaetWeb.LooksLikeDeceptionAccusation("都是假的")
              && SwaetPromiseGate.IsDefensive("翻没翻你心里没数？")
              && SwaetPromiseGate.Apology(true).Contains("没有后台任务")
              && SwaetPromiseGate.Apology(true).Contains("标签"));

        Check("追问上一句（这句话什么意思 / ？）不会被拿去联网，免得搜回一个成语硬套",
              !SwaetWeb.AutoQuery("这句话什么意思").Need
              && !SwaetWeb.AutoQuery("?").Need
              && !SwaetWeb.NeedsWeb("这句话什么意思")
              && !SwaetWeb.NeedsWeb("没听懂")
              && !SwaetWeb.AutoQuery("你记得我刚才说了什么吗").Need
              && !SwaetWeb.NeedsWeb("你记得我刚才说了什么吗")
              && !SwaetWeb.AutoQuery("现在放的什么歌").Need
              && SwaetWeb.AutoQuery("画地为牢什么意思").Need == false,
              $"这句话={SwaetWeb.AutoQuery("这句话什么意思").Need} 问号={SwaetWeb.AutoQuery("?").Need}");

        Check("正在打图 / 账号模式的现场话不再被当成联网问题",
              !SwaetWeb.AutoQuery("哪里断了？").Need
              && !SwaetWeb.AutoQuery("4k模式呢").Need
              && SwaetWeb.AutoQuery("这首歌出自哪里", "Salvage").Need,
              $"断了={SwaetWeb.AutoQuery("哪里断了？").Need} 4k={SwaetWeb.AutoQuery("4k模式呢").Need}");

        Check("自动切歌：顺序 / 列表在结尾或 loop 回开头时触发，单曲循环不触发",
              SwaetMusicAdvance.ShouldAdvance(SwaetPlayMode.Sequential, 99_800, 100_000, 99_700, 2000)
              && SwaetMusicAdvance.ShouldAdvance(SwaetPlayMode.RepeatAll, 80, 100_000, 99_900, 2000)
              && !SwaetMusicAdvance.ShouldAdvance(SwaetPlayMode.RepeatOne, 99_900, 100_000, 99_800, 2000)
              && !SwaetMusicAdvance.ShouldAdvance(SwaetPlayMode.Sequential, 50_000, 100_000, 49_900, 2000)
              && !SwaetMusicAdvance.ShouldAdvance(SwaetPlayMode.Sequential, 50_000, 100_000, 99_900, 2000)
              && !SwaetMusicAdvance.ShouldAdvance(SwaetPlayMode.Sequential, 99_800, 100_000, 99_700, 500));

        string musicPlayerSource = File.ReadAllText(Path.Combine(sourceDir, "SwaetMusicPlayer.cs"));
        string sidebarTickSource = File.ReadAllText(Path.Combine(sourceDir, "SwaetSidebar.cs"));

        Check("自动切歌不依赖播放器面板展开（面板收起也由侧边栏每帧 tick）",
              musicPlayerSource.Contains("public void TickAutoAdvance()")
              && musicPlayerSource.Contains("if (!IsLoaded)")
              && sidebarTickSource.Contains("musicPlayer?.TickAutoAdvance()"),
              "SwaetMusicPlayer.cs / SwaetSidebar.cs");

        SwaetWeb.ResetCache();
        string? cacheBefore = SwaetWeb.Cached("南宁 天气预报");
        SwaetWeb.Remember("南宁 天气预报", "结果块");
        string? cacheHit = SwaetWeb.Cached("南宁 天气预报");
        string? cacheOther = SwaetWeb.Cached("别的问题");

        Check("同一个查询 3 分钟内走缓存（不重复发请求）",
              cacheBefore == null && cacheHit == "结果块" && cacheOther == null,
              $"命中前={cacheBefore ?? "null"}｜命中={cacheHit ?? "null"}｜别的={cacheOther ?? "null"}");

        Check("她自己的工具循环接在聊天里、并且有开关（源码级）",
              brainSource.Contains("SwaetAgent.RunAsync(")
              && brainSource.Contains("config.AgentMaxToolRounds")
              && brainSource.Contains("fallbackQuery")
              && brainSource.Contains("SwaetToolbox")
              && brainSource.Contains("SwaetWeb.NeedsWeb(text, searchSubject)"),
              "SwaetBrain.cs / SwaetAgent.cs");

        // ★ 用户 2026-10-04：「不能用其他搜索引擎吗，比如自带 AI 搜索的引擎」
        string webSource = File.ReadAllText(Path.Combine(sourceDir, "SwaetWeb.cs"));
        var tavily = SwaetWeb.ParseTavily(
            "{\"answer\":\"南宁明天多云，22~29℃。\",\"results\":[{\"title\":\"南宁天气\",\"url\":\"https://t.cn/a\",\"content\":\"明天多云\"}]}");
        var bocha = SwaetWeb.ParseBocha(
            "{\"data\":{\"summary\":\"南宁明天多云转晴。\",\"webPages\":{\"value\":[{\"name\":\"天气网\",\"url\":\"https://b.cn\",\"snippet\":\"多云\"}]}}}");
        var serper = SwaetWeb.ParseSerper(
            "{\"answerBox\":{\"answer\":\"答案是 42\"},\"organic\":[{\"title\":\"T\",\"link\":\"https://s.cn\",\"snippet\":\"S\"}]}");
        var exa = SwaetWeb.ParseExa(
            "{\"results\":[{\"title\":\"E\",\"url\":\"https://e.cn\",\"text\":\"正文\",\"summary\":\"归纳\"}]}");

        Check("AI 搜索引擎的返回能解析出「归纳答案 + 来源」（Tavily / 博查 / Serper / Exa）",
              tavily.Item2.Contains("多云") && tavily.Item1.Count == 1 && tavily.Item1[0].Url == "https://t.cn/a"
              && bocha.Item2.Contains("多云转晴") && bocha.Item1[0].Title == "天气网"
              && serper.Item2 == "答案是 42" && serper.Item1[0].Url == "https://s.cn"
              && exa.Item1.Count == 1 && exa.Item1[0].Snippet == "正文",
              $"Tavily 答案「{tavily.Item2}」｜博查「{bocha.Item2}」｜Serper「{serper.Item2}」");

        string aiBlock = SwaetWeb.Format("南宁 明天 天气预报", tavily.Item1, "tavily", null, tavily.Item2);
        Check("带 AI 答案时，给她的块里明确写「搜索引擎已经归纳好的答案（不许加它没有的细节）」",
              aiBlock.Contains("搜索引擎已经归纳好的答案") && aiBlock.Contains("加它没有的细节")
              && aiBlock.Contains("南宁明天多云") && aiBlock.Contains("只能用上面这些"),
              aiBlock.Split('\n')[1]);

        // ★ 2026-10-25：DeepSeek 官方 Search API（V4.1 Flash 自带搜索；论坛/玩家问答）
        var deepseekHits = SwaetWeb.ParseDeepSeek(
            "{\"results\":[{\"title\":\"玩家评价：这图怎么练\",\"url\":\"https://osu.ppy.sh/forum/1\",\"summary\":\"有人说先练切，再练叠，别一上来就推分。\",\"authority\":3}]}");
        Check("DeepSeek Search 解析：title / url / summary（玩家问答）",
              deepseekHits.Item1.Count == 1 && deepseekHits.Item1[0].Url.Contains("osu.ppy.sh")
              && deepseekHits.Item1[0].Snippet.Contains("先练切"),
              deepseekHits.Item1.Count == 0 ? "没解析出来" : deepseekHits.Item1[0].Snippet);

        string dsBlock = SwaetWeb.Format("osu 玩家怎么练切", deepseekHits.Item1, "deepseek");
        Check("DeepSeek 搜索块：玩家讨论要标明「网上有人提到」，不许当官方数据",
              dsBlock.Contains("DeepSeek") && dsBlock.Contains("玩家问答")
              && dsBlock.Contains("网上有人提到") && dsBlock.Contains("不许"));

        var officialConfig = new SwaetConfig
        {
            ApiBaseUrl = "https://api.deepseek.com/chat/completions",
            Model = "deepseek-chat",
        };
        officialConfig.NormalizeModel();

        var searchDefault = new SwaetConfig { WebSearchProvider = "bing" };
        searchDefault.NormalizeWebSearch();

        var searchWithKey = new SwaetConfig { WebSearchProvider = "bing", WebSearchApiKey = "x" };
        searchWithKey.NormalizeWebSearch();

        Check("官方 DeepSeek 强制用最新 flash：老模型名会迁移，第三方 / 自定义不覆盖",
              officialConfig.Model == "deepseek-flash" && officialConfig.EffectiveModel == "deepseek-flash"
              && new SwaetConfig { ApiBaseUrl = "https://example.com/v1", Model = "my-model" }.EffectiveModel == "my-model"
              && new SwaetConfig { ApiBaseUrl = "https://api.deepseek.com/chat/completions", CustomModel = "my-custom" }.EffectiveModel == "my-custom");

        var proConfig = new SwaetConfig
        {
            ApiBaseUrl = "https://api.deepseek.com/chat/completions",
            Model = "deepseek-v4-pro",
        };
        proConfig.NormalizeModel();
        Check("官方两个选项都是最新分支：flash 自动升级，v4-pro 保留用户选择",
              SwaetModels.Current.Length == 2
              && SwaetModels.Current.Contains("deepseek-flash") && SwaetModels.Current.Contains("deepseek-v4-pro")
              && proConfig.Model == "deepseek-v4-pro" && proConfig.EffectiveModel == "deepseek-v4-pro");

        Check("追搜：只发「帮我搜一下」不再把「一下」当查询词，并会接上一轮",
              SwaetWeb.QueryFromUserText("那你帮我搜一下") == null
              && SwaetWeb.IsFollowUpSearch("那你帮我搜一下")
              && SwaetWeb.IsFollowUpSearch("那你去找一下信息喂")
              && (SwaetWeb.BuildFollowUpQuery("那你帮我搜一下", "哪个明星",
                      "我这边没有名字，就只看到韩国那边一位男星的讣闻。") ?? "").Contains("韩国")
              && !(SwaetWeb.BuildFollowUpQuery("那你帮我搜一下", "哪个明星",
                      "我这边没有名字，就只看到韩国那边一位男星的讣闻。") ?? "").Contains("一下"),
              $"q='{SwaetWeb.QueryFromUserText("那你帮我搜一下")}' "
              + $"follow1={SwaetWeb.IsFollowUpSearch("那你帮我搜一下")} "
              + $"follow2={SwaetWeb.IsFollowUpSearch("那你去找一下信息喂")} "
              + $"built='{SwaetWeb.BuildFollowUpQuery("那你帮我搜一下", "哪个明星", "我这边没有名字，就只看到韩国那边一位男星的讣闻。")}'");

        Check("新闻查询带日期 + 新闻热点，不再搜「今天发生了 大事」",
              SwaetWeb.BuildNewsQuery("今天发生了什么大事").Contains("新闻")
              && SwaetWeb.BuildNewsQuery("今天发生了什么大事").Contains(DateTime.Now.ToString("yyyy年M月d日"))
              && SwaetWeb.BuildNewsQuery("今天发生了什么大事").Contains("site:news.sina.com.cn")
              && SwaetWeb.AutoQuery("今天发生了什么大事").Need
              && SwaetWeb.AutoQuery("今天发生了什么大事").Query.Contains("新闻"));

        Check("DeepSeek 结果里的万年历/教材噪声会被过滤（不让模型拿它编新闻）",
              SwaetWeb.ParseDeepSeek(
                  "{\"results\":[{\"title\":\"2026年万年历 黄历查询\",\"url\":\"https://calendar.example/\"},"
                  + "{\"title\":\"语文教材\",\"url\":\"https://book.example/\"}]}").Item1.Count == 0);

        Check("短追问会结合上一轮（哪个明星 → 韩国男星讣闻），不是只搜「明星」",
              SwaetWeb.ContextualizeQuery("哪个明星", "明星",
                  "今天发生了什么大事",
                  "我这边没有名字，就只看到韩国那边一位男星的讣闻。").Contains("韩国"));

        Check("老搜索后端 bing 会迁到 DeepSeek；填了搜索 Key 的 bing 保留",
              searchDefault.WebSearchProvider == "deepseek" && searchWithKey.WebSearchProvider == "bing");

        var autoCommunity = SwaetWeb.AutoQuery("这张图玩家怎么评价");
        Check("玩家问答/社区讨论会联网（即使带「图」字），并补上 osu 语境",
              autoCommunity.Need && autoCommunity.Query.Contains("玩家")
              && autoCommunity.Query.Contains("osu!", StringComparison.OrdinalIgnoreCase),
              autoCommunity.Query);

        Check("AI 搜索后端要 Key：设置里能填、并按各家规矩发（源码级）",
              File.ReadAllText(Path.Combine(sourceDir, "SwaetSettingsSidebar.cs")).Contains("\"tavily\"")
              && webSource.Contains("api.tavily.com") && webSource.Contains("api.bochaai.com")
              && webSource.Contains("google.serper.dev") && webSource.Contains("api.exa.ai")
              && webSource.Contains("api.deepseek.com/v1/tools/search") && webSource.Contains("ParseDeepSeek")
              && webSource.Contains("X-API-KEY") && webSource.Contains("x-api-key"));

        Check("AI 搜索后端没配 Key / 报错时**自动退回免 Key 的 Bing**（源码级）",
              webSource.Contains("自动退回 Bing") && webSource.Contains("SearchOnceAsync(config, \"bing\""));
        Check("DuckDuckGo 结果页能容错解析出 标题 / 摘要 / 真链接（跳转链接会还原）",
              ddgHits.Count >= 2 && ddgHits[0].Title.Contains("第一条") && ddgHits[0].Snippet.Contains("摘要")
              && ddgHits[0].Url.StartsWith("https://example.com/", StringComparison.Ordinal)
              && ddgHits[1].Title == "第二条",
              ddgHits.Count == 0 ? "没解析出来" : $"{ddgHits.Count} 条：{ddgHits[0].Title} / {ddgHits[0].Url}");

        Check("自定义 JSON（SearXNG 那套 results/title/content/url）也能解析",
              SwaetWeb.ParseCustomJson("{\"results\":[{\"title\":\"T\",\"content\":\"C\",\"url\":\"https://x\"}]}").Count == 1
              && SwaetWeb.ParseCustomJson("{\"items\":[{\"name\":\"N\",\"snippet\":\"S\"}]}").Count == 1);

        string blockHits = SwaetWeb.Format("测试查询", ddgHits, "duckduckgo");
        string blockNone = SwaetWeb.Format("测试查询", new List<SwaetWeb.Hit>(), "duckduckgo", "超时");
        Check("检索结果块：有结果时写死「只能用上面这些、不许补细节」，没查到时写死「不许编」",
              blockHits.Contains("只能用上面这些") && blockHits.Contains("不许") && blockHits.Contains("测试查询")
              && blockNone.Contains("不许") && blockNone.Contains("编") && blockNone.Contains("超时"),
              blockNone.Split('\n')[1]);

        var markerReply = DeepSeekClient.Parse("这件事我不太清楚。\n[[search: osu lazer 2026 版本号]]");
        Check("她的 [[search: …]] 标记能被解析出来、而且不会留在正文里",
              markerReply.Search == "osu lazer 2026 版本号" && !markerReply.Text.Contains("search"),
              $"查出：{markerReply.Search}｜正文：{markerReply.Text}");

        var infoReply = DeepSeekClient.Parse("等我查一下。\n[[info: 谱面 6星 4K 叠]]");
        Check("她的 [[info: …]] 标记能被解析出来、而且不会留在正文里",
              infoReply.Info == "谱面 6星 4K 叠" && !infoReply.Text.Contains("info"),
              $"查资料：{infoReply.Info}｜正文：{infoReply.Text}");

        Check("人设里列出 osu 资料检索入口（账号 / 好友 / 聊天 / 谱面）",
              Persona.BuildSystem(560, "", "").Contains("[[info: 账号]]", StringComparison.Ordinal)
              && Persona.BuildSystem(560, "", "").Contains("[[info: 好友 名字]]", StringComparison.Ordinal)
              && Persona.BuildSystem(560, "", "").Contains("[[info: 聊天 名字]]", StringComparison.Ordinal)
              && Persona.BuildSystem(560, "", "").Contains("[[info: 谱面 6星 4K 叠]]", StringComparison.Ordinal));

        Check("个人信息 / osu 聊天 / 谱面列表都有识别器",
              SwaetRemarkGate.AsksAboutPersonalInfo("我的个人信息和入坑时间")
              && SwaetRemarkGate.AsksAboutOsuChat("最近私聊有什么消息")
              && SwaetRemarkGate.AsksAboutBeatmapList("我本地谱面列表有多少张"));

        Check("顺手修好：[[emotion:shy]] 现在也认（以前只认 sad/angry/laugh/shock）",
              DeepSeekClient.Parse("……才没有呢。[[emotion:shy]]").Emotion == "shy");

        Check("「假装查过」会被抓：说了「我查了一下 / 网上说」但这一轮没联网",
              SwaetWeb.ClaimsSearch("我查了一下，网上说这插件会被封") && SwaetWeb.ClaimsSearch("网上说 lazer 要更新了")
              && !SwaetWeb.ClaimsSearch("这图长条挺多的")
              && SwaetWeb.BuildClaimWarning().Contains("并没有真的联网"));

        Check("工具循环真的会执行搜索 / 本地查询 / 网页（源码级）",
              brainSource.Contains("SwaetAgent.RunAsync(")
              && brainSource.Contains("fallbackQuery")
              && brainSource.Contains("fakeSearch")
              && File.ReadAllText(Path.Combine(sourceDir, "SwaetToolbox.cs"))
                  .Contains("SwaetWeb.ResearchAsync(config, query, question, token)")
              && File.ReadAllText(Path.Combine(sourceDir, "SwaetWeb.cs"))
                  .Contains("public static string Format("), "SwaetBrain.cs / SwaetToolbox.cs");

        Check("配置里有搜索开关/后端/地址/Key/条数（源码级）",
              File.ReadAllText(Path.Combine(sourceDir, "SwaetConfig.cs")).Contains("WebSearchEnabled")
              && File.ReadAllText(Path.Combine(sourceDir, "SwaetConfig.cs")).Contains("WebSearchProvider")
              && File.ReadAllText(Path.Combine(sourceDir, "SwaetConfig.cs")).Contains("WebSearchMaxResults"));

        Check("设置面板里有「联网搜索」一节（源码级）",
              File.ReadAllText(Path.Combine(sourceDir, "SwaetSettingsSidebar.cs")).Contains("联网搜索")
              && File.ReadAllText(Path.Combine(sourceDir, "SwaetSettingsSidebar.cs")).Contains("WebSearchProvider"));

        Check("人设里写死了「不知道外面的事就 [[search: …]]，没查之前不许编」",
              File.ReadAllText(Path.Combine(sourceDir, "Persona.cs")).Contains("[[search: 查询词]]"));

        // ⑥ 每一条的源码级守门（防止以后改回去）
        Check("六条的实现都在源码里（开局不报本局 / 对不上闸门 / mod / 藏立绘 / 加权 / 压缩）",
              levelSource.Contains("bool hasRun") && brainSource.Contains("SwaetCommentGate.FindContradictions")
              && watcherSource.Contains("SwaetMods.Read") && idleSource.Contains("SetCaptureHidden")
              && memorySource.Contains("WeightOf") && brainSource.Contains("MaybeCompressMemory"),
              "逐项核对");

        Console.WriteLine();
        // ================== 直播弹幕（用户 2026-10-23 第 1 条）==================
        string liveSource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "SwaetLive.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "SwaetLive.cs"))
            : "";
        string overlaySource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "PetOverlay.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "PetOverlay.cs"))
            : "";
        string panelSource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "SwaetSettingsSidebar.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "SwaetSettingsSidebar.cs"))
            : "";

        var liveMem = new SwaetMemory();
        liveMem.AddLive("〔直播间观众〕小明：主播好可爱");

        Check("直播评论写进短期记忆 = 一条 scene 记录（权重 1.0，刷屏顶不掉真实聊天）",
              liveMem.History.Count == 1 && liveMem.History[0].Kind == "scene" && liveMem.History[0].Weight <= 1.5,
              $"kind={liveMem.History[0].Kind} weight={liveMem.History[0].Weight:0.0}");

        Check("她分得清「直播间观众」和主人（记忆标记 + system 里写死说明）",
              liveMem.HasLiveComments() && brainSource.Contains("〔直播间观众〕") && brainSource.Contains("不是主人说的"),
              "SwaetMemory.cs / SwaetBrain.cs");

        Check("配置里有直播开关 / 房间号 / 汇入间隔 / 每次条数",
              new SwaetConfig().LiveChatEnabled
              && new SwaetConfig().LiveFlushSeconds == 180
              && new SwaetConfig().LiveMaxPerFlush == 8
              && new SwaetConfig().LiveRoomId == 0,
              "SwaetConfig.cs");

        Check("直播链路齐全：捡直播姬日志房间号 + 官方 token + 弹幕长连接 + 到点汇入",
              liveSource.Contains("bililive_debug.log") && liveSource.Contains("getConf")
              && liveSource.Contains("DANMU_MSG") && liveSource.Contains("ZLibStream")
              && liveSource.Contains("AddLive") && liveSource.Contains("〔直播间观众〕"),
              "SwaetLive.cs");

        Check("每帧的 tick 里接了直播（她不可见 / 在打图时也照收，只是不开口）",
              idleSource.Contains("SwaetLive.Instance.Tick"), "SwaetIdle.cs");

        Check("设置面板里有「直播弹幕」一节", panelSource.Contains("直播弹幕") && panelSource.Contains("LiveChatEnabled"), "SwaetSettingsSidebar.cs");

        // ================== 显示守护（用户 2026-10-23 第 2 条：时不时她会自动消失）==================
        Check("截图藏起来后按「该不该显示」恢复（不再用 wantedByGame 硬置 alpha=0，那会让她再也醒不过来）",
              !overlaySource.Contains("wantedByGame ? 1 : 0")
              && overlaySource.Contains("WantedVisible ? targetAlpha : 0"),
              "PetOverlay.cs");

        Check("显示守护：该显示却透明时自动补回来，而且由每帧跑的 idle 兜底",
              overlaySource.Contains("HealIfInvisible") && idleSource.Contains("HealIfInvisible"),
              "PetOverlay.cs / SwaetIdle.cs");

        // ================== 思考强度（用户 2026-10-23：「给我提供她的思考强度选项」）==================
        string clientSource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "DeepSeekClient.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "DeepSeekClient.cs"))
            : "";

        var tOff = new SwaetConfig { ThinkingLevel = "关闭" };
        var tLight = new SwaetConfig { ThinkingLevel = "自适应" };
        var tNormal = new SwaetConfig { ThinkingLevel = "标准", MaxTokens = 300 };
        var tDeep = new SwaetConfig { ThinkingLevel = "深入", MaxTokens = 300 };

        Check("思考强度四档 → 接口的 thinking.type（关闭 / 自适应 / 标准 / 深入）",
              tOff.ThinkingApiMode == "disabled" && !tOff.ThinkingOn
              && tLight.ThinkingApiMode == "adaptive" && tLight.ThinkingOn
              && tNormal.ThinkingApiMode == "enabled" && tNormal.ThinkingOn
              && tDeep.ThinkingApiMode == "enabled",
              $"{tOff.ThinkingApiMode} / {tLight.ThinkingApiMode} / {tNormal.ThinkingApiMode} / {tDeep.ThinkingApiMode}");

        Check("思考档位自动补足 max_tokens（真机实测：300 会被思维链挤成空正文）",
              tOff.EffectiveMaxTokens == tOff.MaxTokens
              && tLight.EffectiveMaxTokens >= 500
              && tNormal.EffectiveMaxTokens >= 600
              && tDeep.EffectiveMaxTokens >= 900
              && tDeep.EffectiveMaxTokens > tNormal.EffectiveMaxTokens,
              $"关闭={tOff.EffectiveMaxTokens} 自适应={tLight.EffectiveMaxTokens} " +
              $"标准={tNormal.EffectiveMaxTokens} 深入={tDeep.EffectiveMaxTokens}");

        var migrated = new SwaetConfig { ThinkingLevel = "", DisableThinking = false };
        migrated.NormalizeThinking();
        Check("老存档迁移：没有档位时按原来的「关闭思考模式」勾选框换算",
              migrated.ThinkingLevel == "标准", migrated.ThinkingLevel);

        Check("设置面板里是「思考强度」下拉（四个中文档位），旧勾选框已撤掉",
              panelSource.Contains("思考强度") && panelSource.Contains("\"关闭\", \"自适应\", \"标准\", \"深入\"")
              && !panelSource.Contains("关闭思考模式"),
              "SwaetSettingsSidebar.cs");

        Check("只有 DeepSeek 官方才发 thinking 字段（第三方 OpenAI 兼容端点发了会 400）",
              new SwaetConfig { ApiBaseUrl = "https://api.deepseek.com/chat/completions" }.ThinkingSupported
              && !new SwaetConfig { ApiBaseUrl = "https://example.com/v1/chat/completions" }.ThinkingSupported
              && clientSource.Contains("ThinkingSupported")
              && clientSource.Contains("ThinkingApiMode")
              && clientSource.Contains("EffectiveMaxTokens"),
              "SwaetConfig.cs / DeepSeekClient.cs");

        Check("接口支持每轮覆盖 max_tokens / thinking，不再所有请求都 500 + 自适应",
              clientSource.Contains("int? maxTokens")
              && clientSource.Contains("bool? thinking")
              && clientSource.Contains("effectiveMaxTokens")
              && clientSource.Contains("thinkingMode"), "DeepSeekClient.cs");

        // ================== 实时感官（用户 2026-10-24：「让她能实时获取和玩家看见听见一样的信息」）==================
        string sensesSource = sourceDir.Length > 0 && File.Exists(Path.Combine(sourceDir, "SwaetSenses.cs"))
            ? File.ReadAllText(Path.Combine(sourceDir, "SwaetSenses.cs"))
            : "";

        Check("界面识别：选歌 / 打图 / 结算 / 主菜单都认得出，不认识的就说「别的界面」",
              SwaetSenses.LabelOf("osu.Game.Screens.Select.SongSelect") == "选歌界面"
              && SwaetSenses.LabelOf("osu.Game.Screens.Select.SoloSongSelect") == "选歌界面"
              && SwaetSenses.LabelOf("osu.Game.Screens.Play.Player") == "打图中"
              && SwaetSenses.LabelOf("osu.Game.Screens.Play.SoloPlayer") == "打图中"
              && SwaetSenses.LabelOf("osu.Game.Screens.Ranking.SoloResultsScreen") == "结算界面"
              && SwaetSenses.LabelOf("osu.Game.Screens.Menu.MainMenu") == "主菜单"
              && SwaetSenses.LabelOf("Something.Unknown.Screen") == "别的界面",
              "SwaetSenses.LabelOf");

        var sensePlaying = new SenseSnapshot
        {
            ScreenLabel = "打图中",
            ScreenSeconds = 74,
            InGameplay = true,
            PlaySeconds = 72,
            AudioKnown = true,
            MusicPlaying = true,
            MusicSeconds = 72,
            MusicLength = 151,
            Hits = 18,
            Misses = 1,
            Breaks = 0,
            SoundWindowSeconds = SwaetSenses.SoundWindowSeconds,
        };

        string senseBlock = SwaetSenses.Describe(sensePlaying);

        Check("「此刻」块：界面 + 进度 + 音乐 + 刚才听到的判定音",
              senseBlock.Contains("你此刻看见 / 听见的")
              && senseBlock.Contains("打这张图") && senseBlock.Contains("1:12")
              && senseBlock.Contains("音乐正在放着") && senseBlock.Contains("18 下命中")
              && senseBlock.Contains("1 下空响"),
              senseBlock.Split('\n')[1]);

        Check("「此刻」块写死了三条规矩：以这里为准 / 别主动报点 / 没有的不许编",
              senseBlock.Contains("以这里为准") && senseBlock.Contains("别主动念这些") && senseBlock.Contains("不许编"));

        var senseMuted = sensePlaying;
        senseMuted.MusicMuted = true;

        Check("静音时如实说「你其实什么声音都听不见」（不能假装听见了）",
              SwaetSenses.Describe(senseMuted).Contains("静音")
              && !SwaetSenses.Describe(senseMuted).Contains("音乐正在放着"));

        var senseSelect = sensePlaying;
        senseSelect.ScreenLabel = "选歌界面";
        senseSelect.InGameplay = false;
        senseSelect.PlaySeconds = 0;
        senseSelect.Hits = senseSelect.Misses = senseSelect.Breaks = 0;
        senseSelect.MusicPlaying = false;

        Check("没在打图时：说界面 + 待了多久，不说打图进度、不瞎报判定音",
              SwaetSenses.Describe(senseSelect).Contains("选歌界面")
              && SwaetSenses.Describe(senseSelect).Contains("没有音乐")
              && !SwaetSenses.Describe(senseSelect).Contains("下命中"));

        Check("什么都没采到时不输出（不拿旧数据当「此刻」）",
              SwaetSenses.Describe(default(SenseSnapshot)).Length == 0);

        Check("时间格式：1:12 / 1:02:03",
              SwaetSenses.Duration(72) == "1:12" && SwaetSenses.Duration(3723) == "1:02:03",
              $"{SwaetSenses.Duration(72)} / {SwaetSenses.Duration(3723)}");

        Check("「他让她看屏幕」的判定：看看/截图/画面 → 截；普通聊天不截",
              SwaetSenses.AskedToLook("你看看我现在这样") && SwaetSenses.AskedToLook("帮我截个图")
              && SwaetSenses.AskedToLook("屏幕上是什么") && !SwaetSenses.AskedToLook("这张图挺难的")
              && !SwaetSenses.AskedToLook("今天有点累"));

        string lookNote = SwaetSenses.LookNote();

        Check("看图的说明：强调「刚刚拍的」+ 截图上的数字不是数据（且说明里不含数字）",
              lookNote.Contains("刚刚") && lookNote.Contains("不是数据")
              && !System.Text.RegularExpressions.Regex.IsMatch(lookNote, @"\d"));

        var lookReply = DeepSeekClient.Parse("等等，我看看。\n[[look]]\n[[favor:+2]]");

        Check("她打 [[look]]：解析成「想看」并且标记从正文里剥掉",
              lookReply.WantLook && lookReply.FavorDelta == 2
              && !lookReply.Text.Contains("look") && lookReply.Text.Contains("我看看"),
              lookReply.Text);

        Check("两个新开关默认开着（实时感官 / 聊天时看一眼）",
              new SwaetConfig().LiveSenses && new SwaetConfig().LookInChat);

        Check("感官每帧采样（在「她可不可见」之前）+ 聊天按需截图 + 真机日志",
              idleSource.Contains("SwaetSenses.Update(game, plugin.Watcher, config.LiveSenses)")
              && idleSource.Contains("CaptureForChatAsync")
              && sensesSource.Contains("Environment.TickCount64") && sensesSource.Contains("stale_after_ms"),
              "SwaetIdle.cs / SwaetSenses.cs");

        int topicPos = brainSource.IndexOf("add(\"当前话题\", currentTopic", StringComparison.Ordinal);
        int situationPos = brainSource.IndexOf("add(\"此刻场景\"", StringComparison.Ordinal);
        int sensesPos = brainSource.IndexOf("add(\"实时感官\", senses", StringComparison.Ordinal);
        int activityPos = brainSource.IndexOf("add(\"活动记录\", activity", StringComparison.Ordinal);

        Check("场景/实时块排在「当前话题」之后、「活动记录」与长期记忆之前（先接话，再接眼前，再才是旧事）",
              topicPos >= 0 && situationPos > topicPos && sensesPos > situationPos && activityPos > sensesPos
              && brainSource.Contains("SwaetSenses.Describe()"),
              $"话题={topicPos} 场景={situationPos} 感官={sensesPos} 活动={activityPos}");

        Check("分段备查接进聊天常驻路径（不再等特定问法）",
              brainSource.Contains("DescribeSegmentsForPrompt", StringComparison.Ordinal)
              && brainSource.Contains("keepSegmentIndex", StringComparison.Ordinal)
              && brainSource.Contains("DescribeSegmentsForData", StringComparison.Ordinal),
              "SwaetBrain.cs");

        // 真机才采得到「此刻」，这里用测试钩子喂一份快照，验它**真的**被拼进了记忆块。
        var senseTestField = typeof(SwaetSenses).GetField("TestSnapshot", BindingFlags.Static | BindingFlags.NonPublic);
        senseTestField!.SetValue(null, (SenseSnapshot?)senseSelect);

        var sensesMem = new SwaetMemory();
        sensesMem.LongTerm.Add("主人喜欢深夜打图");
        sensesMem.History.Add(new ChatMessage("user", "我在想学校的事", weight: 4.0)
        {
            AtMs = DateTimeOffset.Now.ToUnixTimeMilliseconds() - 60000,
        });
        sensesMem.History.Add(new ChatMessage("assistant", "怎么了？", weight: 3.0)
        {
            AtMs = DateTimeOffset.Now.ToUnixTimeMilliseconds() - 30000,
        });

        string sensesMemBlock = SwaetBrain.BuildMemoryBlock(sensesMem);
        senseTestField.SetValue(null, null);

        Check("BuildMemoryBlock 里真的拼进了「此刻」块，且顺序是 当前话题 → 此刻 → ① 长期记忆",
              sensesMemBlock.Contains("【你此刻看见 / 听见的（实时，不是记忆）】")
              && sensesMemBlock.IndexOf("此刻正在聊的话题") < sensesMemBlock.IndexOf("你此刻看见")
              && sensesMemBlock.IndexOf("你此刻看见") < sensesMemBlock.IndexOf("① 你长期记得的事"),
              sensesMemBlock.Split('\n')[0]);

        Check("聊天两条路都接了截图：他让她看（带图请求）+ 她自己 [[look]]（重说）",
              brainSource.Contains("CaptureForChatAsync") && brainSource.Contains("WantLook")
              && brainSource.Contains("聊天·看图") && brainSource.Contains("聊天·她要看")
              && clientSource.Contains("lookPattern"));

        Check("设置面板有「实时感官」「聊天时允许她看一眼屏幕」",
              panelSource.Contains("实时感官（看见界面 / 听见音乐和判定音）")
              && panelSource.Contains("聊天时允许她看一眼屏幕（截图）"),
              "SwaetSettingsSidebar.cs");

        // ================== 任务识别 / 回复长度 / 上下文连贯（用户 2026-10-24 第 1~3 条）==================
        SwaetRequest.Reset();
        SwaetContinuity.Reset();

        var rqQuiet = SwaetRequest.Parse("你等下别说话");
        Check("识别「你等下别说话」→ 别说话（默认 10 分钟）",
              rqQuiet != null && rqQuiet.Kind == RequestKind.BeQuiet && rqQuiet.Seconds >= 60,
              $"{rqQuiet?.Kind} / {rqQuiet?.Seconds} 秒");

        Check("安静时长认中文数字：五分钟=300、十分钟=600、半小时=1800、一小时=3600",
              Math.Abs(SwaetRequest.quietSeconds("安静五分钟") - 300) < 1
              && Math.Abs(SwaetRequest.quietSeconds("安静十分钟") - 600) < 1
              && Math.Abs(SwaetRequest.quietSeconds("安静半小时") - 1800) < 1
              && Math.Abs(SwaetRequest.quietSeconds("安静一小时") - 3600) < 1,
              $"{SwaetRequest.quietSeconds("安静五分钟")}/{SwaetRequest.quietSeconds("安静十分钟")}");

        string sampleProfile = "昵称 Power-link（osu!mania），pp 11,014，推荐难度 8.07★，好友 22 个，"
                               + "4K pp 11,014 / 全球 #3,828 / 国内 #717，7K pp 1,548 / 全球 #15,185 / 国内 #2,488";
        Check("账号画像能取出推荐难度 / 主键数（给推荐兜底用）",
              Math.Abs((SwaetProfileAnswer.RecommendedStar(sampleProfile) ?? 0) - 8.07) < 0.001
              && SwaetProfileAnswer.PreferredKeys(sampleProfile) == 4,
              $"{SwaetProfileAnswer.RecommendedStar(sampleProfile)} / {SwaetProfileAnswer.PreferredKeys(sampleProfile)}K");

        var rqScold = SwaetRequest.Parse("你别骂我");
        Check("识别「你别骂我」→ 别凶我", rqScold?.Kind == RequestKind.NoScold, rqScold?.Kind.ToString());

        Check("识别「正经点」→ 别撒娇；「别问了」→ 别追问；「说短点」→ 说短点",
              SwaetRequest.Parse("正经点")?.Kind == RequestKind.NoPlayful
              && SwaetRequest.Parse("别问了")?.Kind == RequestKind.NoAsk
              && SwaetRequest.Parse("说短点")?.Kind == RequestKind.SpeakLess);

        var rqCall = SwaetRequest.Parse("叫我少东家");
        Check("识别「叫我少东家」→ 换称呼", rqCall?.Kind == RequestKind.CallMe && rqCall.Target == "少东家",
              $"{rqCall?.Kind} / {rqCall?.Target}");

        Check("识别「夸我 / 骂我 / 安慰我 / 看看」这几种一次性的事",
              SwaetRequest.Parse("夸我")?.Kind == RequestKind.Praise
              && SwaetRequest.Parse("骂我")?.Kind == RequestKind.Scold
              && SwaetRequest.Parse("安慰我")?.Kind == RequestKind.Comfort
              && SwaetRequest.Parse("看看我现在这样")?.Kind == RequestKind.Look);

        Check("不把普通聊天误认成要求（吐槽 / 感慨 / 表白）",
              SwaetRequest.Parse("你怎么这么安静") == null
              && SwaetRequest.Parse("今天好累") == null
              && SwaetRequest.Parse("这图好难") == null
              && SwaetRequest.Parse("我喜欢你") == null);

        Check("「看起来像要求」的判定：以后别用那种语气 → 是；今天好累 → 不是",
              SwaetRequest.LooksLikeRequest("你以后别用那种语气")
              && SwaetRequest.LooksLikeRequest("你能不能说话小声点")
              && !SwaetRequest.LooksLikeRequest("今天好累"));

        Check("同样「别骂我」：他越急（马上 / 赶紧）她越少闹别扭",
              SwaetRequest.Decide(new PlayerRequest { Kind = RequestKind.NoScold, Urgency = 2 },
                                  400, 0.6, 0, 0, 0, 0, 0)
              != SwaetRequest.Decide(new PlayerRequest { Kind = RequestKind.NoScold, Urgency = 0 },
                                     400, 0.6, 0, 0, 0, 0, 0));

        var rqNoScold = new PlayerRequest { Kind = RequestKind.NoScold };

        Check("关系远 + 正在气头上 → 「别骂我」她会**拒绝**",
              SwaetRequest.Decide(rqNoScold, 100, 0.8, 0, 0, 0, 0, 0) == Compliance.Refuse);

        Check("关系近 + 平常心情 → 「别骂我」她会答应",
              SwaetRequest.Decide(rqNoScold, 900, 0, 0, 0, 0, 0, 0) == Compliance.Obey);

        // ★ 2026-11-22（用户：「用户可以通过言语规范她『什么词该说/不该说』『什么时候该做什么』，
        //   且可以永久持续，另外她可以自行决定是否遵守」）
        var ruleCfg = new SwaetConfig { Favor = 1000 };
        SwaetRules.Initialize(ruleCfg);

        Check("规矩解析：带引号的禁词",
              SwaetRules.TryParse("以后别说「绝绝子」", out var ruleWord)
              && ruleWord!.Kind == SwaetRules.KindWord && ruleWord.Words == "绝绝子",
              ruleWord?.Words ?? "null");

        Check("规矩解析：不带引号的禁词",
              SwaetRules.TryParse("以后别再说菜了", out var ruleWord2) && ruleWord2!.Words == "菜",
              ruleWord2?.Words ?? "null");

        Check("规矩解析：打图时别说话 → 只停打图",
              SwaetRules.TryParse("以后打图的时候别说话", out var ruleSil)
              && ruleSil!.Kind == SwaetRules.KindSilence && ruleSil.Situation == "打图");

        Check("规矩解析：以后别说话 → 任何时候都别主动开口",
              SwaetRules.TryParse("以后别说话", out var ruleSil2) && ruleSil2!.Situation == "任何");

        Check("规矩解析：没写「以后」的「别说话了」还是短时指令，不是永久规矩",
              !SwaetRules.TryParse("别说话了", out _));

        Check("规矩解析：普通聊天不会被当成规矩",
              !SwaetRules.TryParse("你今天好安静", out _) && !SwaetRules.TryParse("这图好难", out _)
              && !SwaetRules.TryParse("以后再说吧", out _) && !SwaetRules.TryParse("以后我请你吃饭", out _)
              // ★ 真机踩到：这句里有「以后」和「多」，被旧逻辑当成永久规矩
              && !SwaetRules.TryParse("我的意思是，你以后看见叠图可以多关注一下它的bpm，玩家都会关注叠图的bpm", out _));

        Check("规矩解析：句首没有要求词的聊天不会入库（多/少只在句首算）",
              !SwaetRules.TryParse("以后看见叠图可以多关注一下bpm", out _));

        Check("规矩解析：「记住我不吃香菜」算行为规矩",
              SwaetRules.TryParse("记住我不吃香菜", out var ruleRemember)
              && ruleRemember!.Kind == SwaetRules.KindBehavior);

        Check("规矩解析：「以后要早点睡」算行为规矩",
              SwaetRules.TryParse("以后要早点睡", out var ruleSleep)
              && ruleSleep!.Kind == SwaetRules.KindBehavior);

        // ★ 2026-12-05（用户：想通过对话规范她的说话方式，并随发布包共用）
        Check("规矩解析：以后说话短一点 → 说话方式（行为规矩）",
              SwaetRules.TryParse("以后说话短一点", out var ruleStyle)
              && ruleStyle!.Kind == SwaetRules.KindBehavior);

        Check("规矩解析：以后别用比喻 → 说话方式，不是禁「比喻」两个字",
              SwaetRules.TryParse("以后别用比喻", out var ruleStyle2)
              && ruleStyle2!.Kind == SwaetRules.KindBehavior && string.IsNullOrEmpty(ruleStyle2.Words));

        Check("规矩解析：以后叫我姐姐 → 称呼类规矩",
              SwaetRules.TryParse("以后叫我姐姐", out var ruleStyle3)
              && ruleStyle3!.Kind == SwaetRules.KindBehavior);

        Check("共用说话规范：Defaults/voice.md 编进 DLL",
              typeof(SwaetVoice).Assembly.GetManifestResourceNames()
                                  .Contains("SwaetPet.Defaults.voice.md"));

        Check("规矩：好感满 → 她答应",
              SwaetRules.TryHandle("以后别说「绝绝子」", ruleCfg, out _)
              && SwaetRules.All.Count == 1 && SwaetRules.All[0].Active);

        Check("规矩：踩了禁词会被抓",
              SwaetRules.Violation("这也太绝绝子了") != null && SwaetRules.Violation("这张图好难") == null);

        Check("规矩：永久规矩写进了 config（重启还在）",
              ruleCfg.Rules.Count == 1 && ruleCfg.Rules[0].Words == "绝绝子");

        Check("规矩：进提示词，但只出现人话（不出现枚举/字段名）",
              SwaetRules.BuildPromptBlock().Contains("绝绝子")
              && !SwaetRules.BuildPromptBlock().Contains("KindWord")
              && !SwaetRules.BuildPromptBlock().Contains("Active"));

        var ruleNote = SwaetRules.TakeNote();
        Check("规矩：刚定完的那条只提醒一次",
              ruleNote.Length > 0 && SwaetRules.TakeNote().Length == 0);

        SwaetRules.TryHandle("以后打图的时候别说话", ruleCfg, out _);
        Check("规矩：答应了「打图别说话」→ 打图评论被挡",
              SwaetRules.SilencesGameplayComments);

        Check("规矩：气头上她可以拒绝",
              SwaetRules.Decide(new SwaetRule { Kind = SwaetRules.KindSilence }, 0, 1.0, 0) == Compliance.Refuse);

        SwaetRules.TryHandle("取消规矩", ruleCfg, out _);
        Check("规矩：说「取消规矩」全部清掉（config 也清）",
              SwaetRules.All.Count == 0 && ruleCfg.Rules.Count == 0);

        var ruleReload = new SwaetConfig { Favor = 1000 };
        ruleReload.Rules.Add(new SwaetRule
        {
            Text = "以后别说「X」", Kind = SwaetRules.KindWord, Words = "X", Active = true,
        });
        SwaetRules.Initialize(ruleReload);
        Check("规矩：重启（重新 Initialize）后从 config 读回来",
              SwaetRules.All.Count == 1 && SwaetRules.Violation("他们说 X 很强") != null);

        var dirtyRules = new SwaetConfig();
        dirtyRules.Rules.Add(new SwaetRule
        {
            Text = "我的意思是，你以后看见叠图可以多关注一下它的bpm", Kind = SwaetRules.KindBehavior, Active = true,
        });
        SwaetRules.Initialize(dirtyRules);
        Check("规矩：旧版本误判的行为规矩在加载时被清掉", SwaetRules.All.Count == 0,
              SwaetRules.All.Count.ToString());

        Check("有点不高兴但不是气炸 → 嘟囔着答应（不情愿也照做）",
              SwaetRequest.Decide(new PlayerRequest { Kind = RequestKind.BeQuiet }, 300, 0.5, 0, 0, 0, 0, 0)
              == Compliance.Grumble);

        SwaetRequest.Reset();
        var handled = SwaetRequest.Handle(new PlayerRequest { Kind = RequestKind.NoScold, Raw = "别骂我", Seconds = 600 },
                                          Compliance.Obey, false);
        Check("答应后记进「待办」，并给这一轮一句话",
              handled.Contains("别凶他") && SwaetRequest.Has(RequestKind.NoScold));

        string requestBlock = SwaetRequest.BuildPromptBlock();
        Check("“待办”块写清了「别凶他 / 别损他」，而且不出现阿拉伯数字",
              requestBlock.Contains("别凶他") && !System.Text.RegularExpressions.Regex.IsMatch(requestBlock, @"\d"),
              requestBlock.Split('\n')[0]);

        Check("她答应「别骂我」之后再说「笨蛋」→ 代码层能抓到",
              SwaetRequest.Violation("你这个笨蛋") != null);

        Check("没违反就不抓（「知道啦，我不凶你」）",
              SwaetRequest.Violation("知道啦，我不凶你") == null);

        SwaetRequest.Reset();
        Check("清空后不再抓（状态不会串场）", SwaetRequest.Violation("你这个笨蛋") == null);

        // ---- 上下文：换话题不是闭嘴 / 「别催了」要看刚才在催什么（用户 2026-10-24）----
        Check("「先别说这个了」是**换话题**，不是叫她闭嘴",
              SwaetRequest.Parse("先别说这个了，陪我说点别的") == null
              && SwaetBrain.ParseCommand("先别说这个了", false).Kind == SwaetBrain.CommandKind.None
              && SwaetRequest.Parse("你等下别说话")?.Kind == RequestKind.BeQuiet
              && SwaetBrain.ParseCommand("你等下别说话", false).Kind == SwaetBrain.CommandKind.Quiet,
              SwaetBrain.ParseCommand("先别说这个了", false).Kind.ToString());

        SwaetRequest.Reset();
        SwaetRequest.ContextTopic = "吃饭";
        var rqNag = SwaetRequest.Parse("不急着吃，你别催了");

        Check("「别催了」结合上下文 → 只禁「吃饭」这一类，不把所有问句都禁掉",
              rqNag?.Kind == RequestKind.NoAsk && rqNag.Note.Contains("吃饭"),
              $"{rqNag?.Kind} / {rqNag?.Note}");

        if (rqNag != null)
            SwaetRequest.Handle(rqNag, Compliance.Obey, false);

        Check("所以「饭呢？」会被抓，「这图难吗？」不会被抓（以前一律禁问，太粗）",
              SwaetRequest.Violation("饭呢？") != null
              && SwaetRequest.Violation("这图难吗？") == null);

        Check("他自己又在问吃饭 → 允许她接这句（不能连正常回答都拦）",
              SwaetRequest.Violation("饭呢？", "我吃点啥好？") == null);

        SwaetRequest.Reset();
        var rqAsk = SwaetRequest.Parse("别问了");

        if (rqAsk != null)
            SwaetRequest.Handle(rqAsk, Compliance.Obey, false);

        Check("「别问了」没有具体对象 → 仍然禁所有问句（老行为不变）",
              SwaetRequest.Violation("这图难吗？") != null);

        var rqPressure = SwaetRequest.Parse("你别老是压力我");
        Check("识别「你别老是压力我」→ Custom（不是 NoScold；评论里的点评才管得住）",
              rqPressure?.Kind == RequestKind.Custom && rqPressure.Note.Contains("压力"),
              $"{rqPressure?.Kind} / {rqPressure?.Note}");
        Check("但「我特别有压力」不是要求（‘特别’的‘别’不许误判）",
              SwaetRequest.Parse("我特别有压力") == null);

        // 用户 2026-10-24 真机：他说「你别老是压力我」，她答应了，六分钟后的打图评论还在
        // 「这图对你真不算难 / 以你的水平打成这样」——Custom 以前只在 prompt 里，没有代码兜底。
        SwaetRequest.Reset();
        SwaetRequest.Handle(new PlayerRequest
        {
            Kind = RequestKind.Custom,
            Note = "别老是给他压力，别催别施压",
            Raw = "你别老是压力我",
            Seconds = 1800,
        }, Compliance.Obey, false);

        Check("他刚说「别老是压力我」→ 评论里再评他打得怎么样会被抓",
              SwaetRequest.Violation("这图对你真不算难，手别那么僵嘛") != null,
              SwaetRequest.Violation("这图对你真不算难") ?? "null");
        Check("但他主动问「我这把怎么样」→ 可以评价（不算给他压力）",
              SwaetRequest.Violation("这图对你真不算难", "我这把打得怎么样") == null);

        SwaetRequest.Reset();

        Check("信息量：一个「嗯」很低，一段心事很高",
              SwaetLength.Score("嗯") <= 1
              && SwaetLength.Score("我今天被老板骂了，心里挺难受的，不知道该怎么办") >= 5,
              $"{SwaetLength.Score("嗯")} / {SwaetLength.Score("我今天被老板骂了，心里挺难受的，不知道该怎么办")}");

        var (lmin, lmax) = SwaetLength.Target(0);
        Check("极短输入 → 目标区间很短（一句话，但够铺一个反应）", lmin <= 10 && lmax <= 30, $"{lmin}~{lmax}");

        Check("输出配额：闲聊按信息量给，短句远小于数据问答；思考类给足余量",
              SwaetTokenBudget.Chat(0, 26, false, false, false) == 200
              && SwaetTokenBudget.Chat(6, 110, false, false, false) == 460
              && SwaetTokenBudget.Chat(0, 26, true, false, false) == 900
              && SwaetTokenBudget.Chat(0, 26, false, true, false) == 600
              && SwaetTokenBudget.Chat(6, 110, false, false, true) == 100,
              $"短={SwaetTokenBudget.Chat(0, 26, false, false, false)} "
              + $"长={SwaetTokenBudget.Chat(6, 110, false, false, false)} "
              + $"数据={SwaetTokenBudget.Chat(0, 26, true, false, false)} "
              + $"账号={SwaetTokenBudget.Chat(0, 26, false, true, false)}");
        Check("评论配额：结算 600（要开思考），判断类 400，事件类 200",
              SwaetTokenBudget.Comment("finish") == 600
              && SwaetTokenBudget.Comment("section") == 400
              && SwaetTokenBudget.Comment("start") == 400
              && SwaetTokenBudget.Comment("break") == 200
              && SwaetTokenBudget.Comment("miss") == 200);
        Check("聊天历史：日常 20 条，问数据 / 账号 24 条（不搞一刀切 12）",
              SwaetTokenBudget.History(false) == 20 && SwaetTokenBudget.History(true) == 24);

        // ★ 2026-11-21（用户：按逗号切段、并行合成以加快速度）
        var ttsShort = SwaetTts.SplitForSpeech("嗯，好。", 3);
        var ttsTwo = SwaetTts.SplitForSpeech("今天这张图有点难，你别急着硬打，先把手热开。", 3);
        var ttsMany = SwaetTts.SplitForSpeech("第一段话比较长，第二段也不短，第三段继续，第四段收尾。", 3);
        var ttsNone = SwaetTts.SplitForSpeech("这一句虽然很长很长很长但是没有可以切开的标点符号所以只能整句念出来", 3);

        Check("语音切段：短句不切、两句切三段、多句最多切三段",
              ttsShort.Count == 1
              && ttsTwo.Count == 3
              && ttsMany.Count == 3
              && ttsNone.Count == 1,
              $"{ttsShort.Count}/{ttsTwo.Count}/{ttsMany.Count}/{ttsNone.Count}");

        static byte[] makeWav(int samples)
        {
            var bytes = new byte[44 + samples * 2];
            Encoding.ASCII.GetBytes("RIFF").CopyTo(bytes, 0);
            Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(bytes, 8);
            bytes[16] = 16;
            bytes[20] = 1;
            bytes[22] = 1;
            bytes[24] = 0x80;
            bytes[25] = 0xBB;   // 48000
            bytes[34] = 16;
            Encoding.ASCII.GetBytes("data").CopyTo(bytes, 36);
            bytes[40] = (byte)(samples * 2);
            bytes[41] = (byte)((samples * 2) >> 8);
            return bytes;
        }

        var wavA = makeWav(100);
        var wavB = makeWav(200);
        var merged = SwaetTts.MergeWav(new List<byte[]> { wavA, wavB });

        Check("语音拼接：两段 wav 的 PCM 拼成一条，长度/大小头正确",
              merged != null
              && merged!.Length == 44 + 300 * 2
              && BitConverter.ToInt32(merged, 40) == 600,
              merged == null ? "null" : merged.Length.ToString());

        Check("语音拼接：坏数据不会被硬拼（返回 null，交给整句回退）",
              SwaetTts.MergeWav(new List<byte[]> { new byte[] { 1, 2, 3, 4 }, new byte[] { 5, 6, 7, 8 } }) == null);

        var bogusHeader = makeWav(100);
        BitConverter.GetBytes(0x7FFFFFFF).CopyTo(bogusHeader, 40);
        var fixedHeader = SwaetVoiceFx.Normalize(bogusHeader);
        var softenedBogus = SwaetVoiceFx.Soften(bogusHeader);

        Check("语音 wav 头修正：0x7FFFFFFF 的 data 长度改成真实长度（暖声开/关都一样）",
              fixedHeader.Length == bogusHeader.Length
              && BitConverter.ToInt32(fixedHeader, 40) == 200
              && BitConverter.ToInt32(fixedHeader, 4) == fixedHeader.Length - 8
              && BitConverter.ToInt32(softenedBogus, 40) == 200,
              $"{BitConverter.ToInt32(fixedHeader, 40)} / {BitConverter.ToInt32(softenedBogus, 40)}");

        // ★ 2026-11-21（用户：「并行生成语音的间隔不合理」）：剪首尾静音 + 固定间隔拼接
        static byte[] makePaddedToneWav(int rate, double freq, int padMs, int toneMs, double amp = 0.3)
        {
            int padFrames = rate * padMs / 1000;
            int toneFrames = rate * toneMs / 1000;
            int frames = padFrames * 2 + toneFrames;
            int dataBytes = frames * 2;
            var bytes = new byte[44 + dataBytes];
            Encoding.ASCII.GetBytes("RIFF").CopyTo(bytes, 0);
            BitConverter.GetBytes(bytes.Length - 8).CopyTo(bytes, 4);
            Encoding.ASCII.GetBytes("WAVE").CopyTo(bytes, 8);
            Encoding.ASCII.GetBytes("fmt ").CopyTo(bytes, 12);
            BitConverter.GetBytes(16).CopyTo(bytes, 16);
            BitConverter.GetBytes((short)1).CopyTo(bytes, 20);
            BitConverter.GetBytes((short)1).CopyTo(bytes, 22);
            BitConverter.GetBytes(rate).CopyTo(bytes, 24);
            BitConverter.GetBytes(rate * 2).CopyTo(bytes, 28);
            BitConverter.GetBytes((short)2).CopyTo(bytes, 32);
            BitConverter.GetBytes((short)16).CopyTo(bytes, 34);
            Encoding.ASCII.GetBytes("data").CopyTo(bytes, 36);
            BitConverter.GetBytes(dataBytes).CopyTo(bytes, 40);

            for (int i = 0; i < frames; i++)
            {
                double v = i >= padFrames && i < padFrames + toneFrames
                    ? amp * Math.Sin(2 * Math.PI * freq * (i - padFrames) / rate)
                    : 0;
                short s = (short)Math.Round(v * short.MaxValue);
                BitConverter.GetBytes(s).CopyTo(bytes, 44 + i * 2);
            }

            return bytes;
        }

        var paddedTone = makePaddedToneWav(24000, 440, 400, 300);
        var trimmedTone = SwaetVoiceFx.Trim(paddedTone, keepMs: 50);
        double paddedDuration = (paddedTone.Length - 44) / 2.0 / 24000;
        double trimmedDuration = (trimmedTone.Length - 44) / 2.0 / 24000;

        Check("语音剪静音：400ms 的头尾静音剪到只剩 50ms（不是把声音剪掉）",
              Math.Abs(paddedDuration - 1.1) < 0.02
              && trimmedDuration > 0.36
              && trimmedDuration < 0.48,
              $"{paddedDuration:F2}s -> {trimmedDuration:F2}s");

        // ★ 2026-11-21 真机踩到：PCM 里的 -32768 让 Math.Abs(short) 抛 OverflowException，
        //   剪静音整段失败（日志「语音剪静音失败」），首尾静音原样留着。
        var extreme = makePaddedToneWav(24000, 440, 300, 200);
        BitConverter.GetBytes((short)-32768).CopyTo(extreme, 44 + 7200 * 2);
        var trimmedExtreme = SwaetVoiceFx.Trim(extreme, keepMs: 50);

        Check("语音剪静音：PCM 里有 -32768（short 最小值）也不会溢出，照常剪",
              trimmedExtreme.Length < extreme.Length
              && trimmedExtreme.Length > 44
              && BitConverter.ToInt32(trimmedExtreme, 40) == trimmedExtreme.Length - 44,
              $"{extreme.Length} -> {trimmedExtreme.Length}");

        var shortTone = makeSineWav(24000, 440, 200);
        var gapMerged = SwaetVoiceFx.MergeWithGap(new List<byte[]> { shortTone, shortTone }, gapMs: 150);
        double gapDuration = gapMerged == null ? 0 : (gapMerged.Length - 44) / 2.0 / 24000;

        Check("语音拼接：两段 200ms 中间固定留 150ms，不再把首尾静音叠起来",
              gapMerged != null && Math.Abs(gapDuration - 0.55) < 0.02
              && BitConverter.ToInt32(gapMerged, 40) == gapMerged!.Length - 44,
              $"{gapDuration:F2}s");

        var wrongRate = makeSineWav(48000, 440, 100);
        Check("语音拼接：采样率不一致就返回 null（不硬拼）",
              SwaetVoiceFx.MergeWithGap(new List<byte[]> { shortTone, wrongRate }, gapMs: 150) == null);

        var allSilent = makeSineWav(24000, 440, 100, amp: 0);
        Check("语音剪静音：全静音原样返回（不会返回空音频）",
              ReferenceEquals(SwaetVoiceFx.Trim(allSilent), allSilent));

        // ★ 2026-11-21（用户：「语调有些尖，且不够柔弱」）：暖声 EQ
        static byte[] makeSineWav(int rate, double freq, int ms, double amp = 0.3, int channels = 1)
        {
            int frames = rate * ms / 1000;
            int dataBytes = frames * channels * 2;
            var bytes = new byte[44 + dataBytes];
            Encoding.ASCII.GetBytes("RIFF").CopyTo(bytes, 0);
            BitConverter.GetBytes(bytes.Length - 8).CopyTo(bytes, 4);
            Encoding.ASCII.GetBytes("WAVE").CopyTo(bytes, 8);
            Encoding.ASCII.GetBytes("fmt ").CopyTo(bytes, 12);
            BitConverter.GetBytes(16).CopyTo(bytes, 16);
            BitConverter.GetBytes((short)1).CopyTo(bytes, 20);
            BitConverter.GetBytes((short)channels).CopyTo(bytes, 22);
            BitConverter.GetBytes(rate).CopyTo(bytes, 24);
            BitConverter.GetBytes(rate * channels * 2).CopyTo(bytes, 28);
            BitConverter.GetBytes((short)(channels * 2)).CopyTo(bytes, 32);
            BitConverter.GetBytes((short)16).CopyTo(bytes, 34);
            Encoding.ASCII.GetBytes("data").CopyTo(bytes, 36);
            BitConverter.GetBytes(dataBytes).CopyTo(bytes, 40);

            for (int i = 0; i < frames; i++)
            {
                short v = (short)Math.Round(amp * Math.Sin(2 * Math.PI * freq * i / rate) * short.MaxValue);

                for (int c = 0; c < channels; c++)
                    BitConverter.GetBytes(v).CopyTo(bytes, 44 + (i * channels + c) * 2);
            }

            return bytes;
        }

        /// <summary>按频率投影量出一个正弦分量的幅度（窗口取整数个周期时很准）。</summary>
        static double toneAmp(byte[] wav, double freq, int rate, int channel = 0, int channels = 1)
        {
            double re = 0, im = 0;
            int n = 0;

            for (int i = 0; 44 + (i * channels + channel) * 2 + 1 < wav.Length; i++, n++)
            {
                double s = BitConverter.ToInt16(wav, 44 + (i * channels + channel) * 2) / 32768.0;
                double ph = 2 * Math.PI * freq * i / rate;
                re += s * Math.Cos(ph);
                im += s * Math.Sin(ph);
            }

            return n == 0 ? 0 : 2 * Math.Sqrt(re * re + im * im) / n;
        }

        /// <summary>每个声道可以放不同频率的正弦叠加（测试串音 / 双声道）。</summary>
        static byte[] makeTonesWav(int rate, int ms, double[][] channelFreqs, double[][] channelAmps)
        {
            int frames = rate * ms / 1000;
            int channels = channelFreqs.Length;
            int dataBytes = frames * channels * 2;
            var bytes = new byte[44 + dataBytes];
            Encoding.ASCII.GetBytes("RIFF").CopyTo(bytes, 0);
            BitConverter.GetBytes(bytes.Length - 8).CopyTo(bytes, 4);
            Encoding.ASCII.GetBytes("WAVE").CopyTo(bytes, 8);
            Encoding.ASCII.GetBytes("fmt ").CopyTo(bytes, 12);
            BitConverter.GetBytes(16).CopyTo(bytes, 16);
            BitConverter.GetBytes((short)1).CopyTo(bytes, 20);
            BitConverter.GetBytes((short)channels).CopyTo(bytes, 22);
            BitConverter.GetBytes(rate).CopyTo(bytes, 24);
            BitConverter.GetBytes(rate * channels * 2).CopyTo(bytes, 28);
            BitConverter.GetBytes((short)(channels * 2)).CopyTo(bytes, 32);
            BitConverter.GetBytes((short)16).CopyTo(bytes, 34);
            Encoding.ASCII.GetBytes("data").CopyTo(bytes, 36);
            BitConverter.GetBytes(dataBytes).CopyTo(bytes, 40);

            for (int i = 0; i < frames; i++)
            {
                for (int c = 0; c < channels; c++)
                {
                    double v = 0;

                    for (int k = 0; k < channelFreqs[c].Length; k++)
                        v += channelAmps[c][k] * Math.Sin(2 * Math.PI * channelFreqs[c][k] * i / rate);

                    BitConverter.GetBytes((short)Math.Round(Math.Clamp(v, -1, 1) * 32767))
                                 .CopyTo(bytes, 44 + (i * channels + c) * 2);
                }
            }

            return bytes;
        }

        // ★ 2026-11-22（用户：「声音有点失真」）：暖声之后整条按峰值归一，所以不能再用「同一个纯音
        //   处理前后 RMS 之比」来量 EQ —— 归一化会把纯音的增益差抹平。改成一条信号里同时放 150Hz 和
        //   3.2kHz，比两个分量之间的相对比例：归一化对两者是同一个系数，比例只反映 EQ。
        var eqMix = makeTonesWav(24000, 300,
                                 new[] { new[] { 150.0, 3200.0 } },
                                 new[] { new[] { 0.1, 0.1 } });
        var eqMixAfter = SwaetVoiceFx.Soften(eqMix);
        double mixRatioBefore = toneAmp(eqMix, 3200, 24000) / toneAmp(eqMix, 150, 24000);
        double mixRatioAfter = toneAmp(eqMixAfter, 3200, 24000) / toneAmp(eqMixAfter, 150, 24000);

        Check("语音暖声：3.2kHz 被削、150Hz 被补（同一条信号里的相对比例，约 -4dB）",
              Math.Abs(mixRatioBefore - 1) < 0.02
              && mixRatioAfter / mixRatioBefore > 0.55
              && mixRatioAfter / mixRatioBefore < 0.72
              && eqMixAfter.Length == eqMix.Length
              && eqMixAfter[0] == (byte)'R' && eqMixAfter[8] == (byte)'W',
              $"{mixRatioBefore:F2} -> {mixRatioAfter:F2}");

        // ★ 2026-11-22：老代码「先 clamp 到 ±1 再整条缩」，满幅 150Hz 被低架推到 1.19 就直接削平，
        //   波形上出现死平段，三次谐波冒出来。现在先量真实峰值再缩，一个点都不削。
        var hotTone = makeSineWav(24000, 150, 300, 0.99);
        var hotAfter = SwaetVoiceFx.Soften(hotTone);
        double hotPeak = 0;

        for (int i = 44; i + 1 < hotAfter.Length; i += 2)
            hotPeak = Math.Max(hotPeak, Math.Abs(BitConverter.ToInt16(hotAfter, i)) / 32768.0);

        double hotH3 = toneAmp(hotAfter, 450, 24000) / Math.Max(toneAmp(hotAfter, 150, 24000), 1e-9);

        Check("语音暖声：满幅输入也不会削顶（峰值归一，三次谐波 < -40dB）",
              hotPeak > 0.93 && hotPeak <= 0.965 && hotH3 < 0.01,
              $"peak={hotPeak:F3} h3={20 * Math.Log10(hotH3 + 1e-9):F1}dB");

        // 双声道：左边只放 3.2kHz、右边只放 150Hz —— 处理完左应比右小，且互相不渗透。
        var stereoMix = makeTonesWav(24000, 200,
                                     new[] { new[] { 3200.0 }, new[] { 150.0 } },
                                     new[] { new[] { 0.2 }, new[] { 0.2 } });
        var stereoAfter = SwaetVoiceFx.Soften(stereoMix);
        double leftHigh = toneAmp(stereoAfter, 3200, 24000, 0, 2);
        double rightLow = toneAmp(stereoAfter, 150, 24000, 1, 2);
        double leftLeak = toneAmp(stereoAfter, 150, 24000, 0, 2);
        double rightLeak = toneAmp(stereoAfter, 3200, 24000, 1, 2);

        Check("语音暖声：双声道各自处理、不串声道",
              stereoAfter.Length == stereoMix.Length
              && leftHigh < rightLow * 0.8
              && leftLeak < leftHigh * 0.05
              && rightLeak < rightLow * 0.05,
              $"L3.2k={leftHigh:F3} R150={rightLow:F3} leak={leftLeak:F4}/{rightLeak:F4}");

        var notWav = new byte[] { 1, 2, 3, 4, 5 };
        Check("语音暖声：不是 wav 就原样返回（绝不弄丢语音）",
              ReferenceEquals(SwaetVoiceFx.Soften(notWav), notWav));

        // ★ 2026-11-22（用户：「更多一点夹起嗓子的感觉，且更多一点气音」）：
        //   「夹」靠音高（1.08 → 基频 +9%），「气」靠本地混包络噪声 —— 接口的 instruction / [asmr]
        //   实测改不动音色。这两项都要能单独量出来。
        Check("气声滑杆映射：0 → 不混、55 → 0.055、100 = 上限、越界夹住",
              SwaetVoiceFx.BreathMix(0) == 0
              && Math.Abs(SwaetVoiceFx.BreathMix(55) - 0.055) < 1e-9
              && Math.Abs(SwaetVoiceFx.BreathMix(100) - SwaetVoiceFx.MaxBreathMix) < 1e-9
              && Math.Abs(SwaetVoiceFx.BreathMix(150) - SwaetVoiceFx.MaxBreathMix) < 1e-9,
              $"{SwaetVoiceFx.BreathMix(55):F3}");

        var voiceCfg = new SwaetConfig();
        Check("默认音高 1.03（比原声高一点，不发尖）、气声 55",
              Math.Abs(voiceCfg.TtsPitch - 1.03) < 1e-9 && voiceCfg.TtsBreath == 55,
              $"{voiceCfg.TtsPitch} / {voiceCfg.TtsBreath}");

        Check("默认不按逗号切段（切段会让标点处句调重置、听起来是「断」）",
              !voiceCfg.TtsSplitByComma);

        // ★ 2026-11-22（用户：「跳过说话中括号的部分，不 tts」「停顿不合理」）
        Check("念稿跳过括号里的动作（气泡/记忆里仍保留原文）",
              SwaetTts.CleanForSpeech("（凑近屏幕）这张图有点难。（小声）别硬挣。") == "这张图有点难。别硬挣。",
              SwaetTts.CleanForSpeech("（凑近屏幕）这张图有点难。（小声）别硬挣。"));

        Check("念稿跳过方括号 / 书名号风格补充",
              SwaetTts.CleanForSpeech("[asmr]【补充】你好") == "你好");

        Check("念稿：没闭合的括号不会把半截动作念出来",
              SwaetTts.CleanForSpeech("先别硬挣（小声") == "先别硬挣");

        Check("念稿：osu! 里的感叹号不再当句末（中英文混读的停顿来源）",
              SwaetTts.NormalizeForSpeech("这张 osu!lazer 的图").Contains("osu lazer")
              && !SwaetTts.NormalizeForSpeech("这张 osu!lazer 的图").Contains("!"),
              SwaetTts.NormalizeForSpeech("这张 osu!lazer 的图"));

        Check("念稿：半角标点统一成全角（中文里按英文节奏断也是停顿来源）",
              SwaetTts.NormalizeForSpeech("好, 那就走?").Contains("好，")
              && SwaetTts.NormalizeForSpeech("好, 那就走?").Contains("？"));

        Check("语气指令：没有强情绪时**不发** instruction（重音交还给模型）",
              SwaetTts.BuildInstruction(voiceCfg, null) == ""
              && SwaetTts.BuildInstruction(voiceCfg, "shy").Contains("害羞")
              && !SwaetTts.BuildInstruction(voiceCfg, "shy").Contains("气音"));

        Check("语气指令：害羞不再写成「吞吐 / 软一点」（会把 TTS 拖成慢速耳语）",
              SwaetTts.BuildInstruction(voiceCfg, "shy").Contains("语速正常")
              && !SwaetTts.BuildInstruction(voiceCfg, "shy").Contains("吞吐")
              && !SwaetTts.BuildInstruction(voiceCfg, "shy").Contains("软一点"));

        Check("语气指令：不同情绪给出不同指令（TTS 真的跟情绪走）",
              SwaetTts.BuildInstruction(voiceCfg, "angry") != SwaetTts.BuildInstruction(voiceCfg, "shy")
              && SwaetTts.BuildInstruction(voiceCfg, "sad").Contains("语速正常"),
              $"{SwaetTts.BuildInstruction(voiceCfg, "shy")} / {SwaetTts.BuildInstruction(voiceCfg, "sad")}");

        Check("念稿：抚摸台词的省略号不再拖成长停顿",
              !SwaetTts.NormalizeForSpeech("（小声）……再摸一会儿……也不是不行").Contains("…")
              && SwaetTts.NormalizeForSpeech("……都这么晚了。") == "都这么晚了。",
              SwaetTts.NormalizeForSpeech("（小声）……再摸一会儿……也不是不行"));

        Check("抚摸场景自带情绪（TTS 不必等模型回来再猜）",
              SwaetPetting.Get("head")!.Emotion == "shy"
              && new SwaetScene { Type = "pet", Part = "头", Emotion = SwaetPetting.Get("head")!.Emotion }.Emotion == "shy");

        voiceCfg.TtsInstruction = "声音再甜一点。";
        Check("语气指令：写了基础语气 → 拼在表情语气前面",
              SwaetTts.BuildInstruction(voiceCfg, "shy").StartsWith("声音再甜一点。")
              && SwaetTts.BuildInstruction(voiceCfg, "shy").Contains("害羞"));

        // 气声真的混进去了：150Hz 的「人声」在处理后，2.2~5.5kHz 从几乎没有变成有噪声。
        static double bandAmp(byte[] wav, int rate, double f0, double f1, int steps = 24)
        {
            double sum = 0;

            for (int i = 0; i < steps; i++)
            {
                double f = steps == 1 ? f0 : f0 + (f1 - f0) * i / (steps - 1);
                sum += Math.Pow(toneAmp(wav, f, rate), 2);
            }

            return Math.Sqrt(sum / steps);
        }

        var voiceTone = makeSineWav(24000, 150, 500, 0.5);
        var dryVoice = SwaetVoiceFx.Soften(voiceTone, 0);
        var breathyVoice = SwaetVoiceFx.Soften(voiceTone, 100);
        double dryAir = bandAmp(dryVoice, 24000, 2200, 5500);
        double breathAir = bandAmp(breathyVoice, 24000, 2200, 5500);

        Check("语音气声：100 时 2.2~5.5kHz 的噪声能量明显高于 0",
              breathAir > dryAir * 5 && breathAir > 0.0003,
              $"{dryAir:F5} -> {breathAir:F5}");

        // 气声滑杆只是叠噪声，不能把「夹」的音高改掉（150Hz 那根线还在）。
        double dryF0 = toneAmp(dryVoice, 150, 24000);
        double breathyF0 = toneAmp(breathyVoice, 150, 24000);

        Check("语音气声：人声基频不变（气声不改变音高）",
              breathyF0 > dryF0 * 0.85 && breathyF0 < dryF0 * 1.05,
              $"{dryF0:F3} -> {breathyF0:F3}");

        // ★ 2026-11-22：接口的 volume 是「限幅之后」的增益，实测 55 就开始削顶（13 个采样点），
        //   80 是 660 个、100 是 3167 个。所以合成音量必须留在 ≤50 的干净区。
        Check("语音合成音量留在不削顶的区间（接口 volume ≤ 50）",
              SwaetTts.SynthVolume > 0 && SwaetTts.SynthVolume <= 50,
              SwaetTts.SynthVolume.ToString());
        Check("打图评论条数按谱面长度：2 分钟 2 条、6:36 六条、超长封顶 8 条",
              SwaetCommentBudget.ForMap(120) == 2
              && SwaetCommentBudget.ForMap(396) == 6
              && SwaetCommentBudget.ForMap(1200) == 8
              && SwaetCommentBudget.ForMap(0) == 0,
              $"{SwaetCommentBudget.ForMap(120)} / {SwaetCommentBudget.ForMap(396)} / {SwaetCommentBudget.ForMap(1200)}");

        string lenBlock = SwaetLength.BuildPromptBlock(0, lmin, lmax);
        Check("长度提示用中文数字，不往 system 里塞阿拉伯数字",
              !System.Text.RegularExpressions.Regex.IsMatch(lenBlock, @"\d") && lenBlock.Contains("字"),
              lenBlock.Split('\n')[0]);

        Check("信息量很低却回一大段 → 要求重说",
              SwaetLength.Check(new string('啊', 80), 0) != null);

        Check("中文数字：18 → 十八；110 → 一百一十",
              SwaetLength.Cn(18) == "十八" && SwaetLength.Cn(110) == "一百一十",
              $"{SwaetLength.Cn(18)} / {SwaetLength.Cn(110)}");

        SwaetContinuity.Reset();
        var contMem = new SwaetMemory();
        contMem.History.Add(new ChatMessage("user", "你今天怎么这么闲", weight: 3.0));
        contMem.History.Add(new ChatMessage("assistant", "今天也要加油哦，笨蛋", weight: 3.0));

        Check("重复她刚说过的开头 → 会被抓",
              SwaetContinuity.Check("今天也要加油哦，别偷懒", contMem) != null);

        Check("换了句式和开头 → 不误判",
              SwaetContinuity.Check("你先管好你自己吧", contMem) == null);

        SwaetContinuity.Note("看了你的屏幕");
        Check("她做过的事会进「刚才」块（所以她接得上「你不是刚看过」）",
              SwaetContinuity.BuildBlock(contMem).Contains("看了你的屏幕"));

        Check("聊天里接了任务识别 / 长度 / 连贯（源码级）",
              brainSource.Contains("SwaetRequest.Parse(text)")
              && brainSource.Contains("SwaetLength.Score(text")
              && brainSource.Contains("SwaetContinuity.Check")
              && brainSource.Contains("聊天·人味重说"),
              "SwaetBrain.cs");

        Check("打图评论也会遵守他的要求 / 带上刚才（源码级）",
              brainSource.Contains("SwaetRequest.BlocksComments")
              && brainSource.Contains("SwaetRequest.BuildPromptBlock()")
              && brainSource.Contains("SwaetContinuity.BuildBlock(memory)"),
              "SwaetBrain.cs");

        SwaetRequest.Reset();
        SwaetRequest.Handle(new PlayerRequest { Kind = RequestKind.NoPlayful, Raw = "正经点", Seconds = 600 },
                            Compliance.Obey, false);
        Check("「正经点」之后，括号动作由代码直接去掉（不用再花一次接口）",
              SwaetRequest.Soften("（叉腰）哼，才不要") == "哼，才不要",
              SwaetRequest.Soften("（叉腰）哼，才不要"));

        SwaetRequest.Reset();
        string fitNoSentence = SwaetLength.FitShort("（动作）" + new string('啊', 40), 18);
        string fitMidWord = SwaetLength.FitShort("（笑）随便我？那我可就不客气了——过来，头借我靠一下。", 18);

        Check("短回复收尾：去掉括号动作；没有句末标点时宁可整句保留，不切出半截",
              SwaetLength.FitShort("（歪头）在呢。", 18) == "在呢。"
              && fitNoSentence.EndsWith("啊")
              && !fitNoSentence.EndsWith("…")
              && fitMidWord.EndsWith("靠一下。")
              && !fitMidWord.Contains("靠一…"),
              fitMidWord);

        // ---- 上下文账本（用户 2026-10-24：「上下文能力还是不够强，加强上下文结合能力」）----
        SwaetContext.Reset();
        long ctxNow = DateTimeOffset.Now.ToUnixTimeMilliseconds();

        var ctxMem = new SwaetMemory();
        ctxMem.History.Add(new ChatMessage("user", "你怎么又拿错档位了", weight: 3.0) { AtMs = ctxNow - 11 * 60_000 });
        ctxMem.History.Add(new ChatMessage("user", "我昨天熬到三点才睡", weight: 3.0) { AtMs = ctxNow - 10 * 60_000 });
        ctxMem.History.Add(new ChatMessage("assistant", "那今天别硬撑，先歇会儿", weight: 3.0) { AtMs = ctxNow - 9 * 60_000 });
        ctxMem.History.Add(new ChatMessage("user", "我还没吃呢", weight: 3.0) { AtMs = ctxNow - 5 * 60_000 });
        ctxMem.History.Add(new ChatMessage("assistant", "先去扒两口，图我替你记着", weight: 3.0) { AtMs = ctxNow - 5 * 60_000 });
        ctxMem.History.Add(new ChatMessage("assistant", "饭吃了没？", weight: 3.0) { AtMs = ctxNow - 4 * 60_000 });

        string ctxBlock = SwaetContext.Build(ctxMem, "刚才那个第二个吧");

        Check("账本：他亲口说的状态只认原话（「还没吃」→ 饭还没吃）",
              ctxBlock.Contains("饭还没吃") && ctxBlock.Contains("我还没吃呢"), ctxBlock);
        Check("账本：她问了他、他还没答 → 写死「别当他已经答了」",
              ctxBlock.Contains("饭吃了没") && ctxBlock.Contains("还没回答"), ctxBlock);
        Check("账本：同一件关心的事已经提过两遍 → 明确写「这一句别再提」",
              ctxBlock.Contains("已经提过两遍"), ctxBlock);
        Check("账本：他纠正过她的事会记住",
              ctxBlock.Contains("纠正过你") && ctxBlock.Contains("你怎么又拿错档位"), ctxBlock);
        Check("账本里不出现阿拉伯数字（否则数字闸门会把这些数当成她可以说的）",
              !System.Text.RegularExpressions.Regex.IsMatch(ctxBlock, @"\d"), ctxBlock);

        ctxMem.History.Add(new ChatMessage("user", "吃了", weight: 3.0) { AtMs = ctxNow - 60_000 });
        string ctxAfter = SwaetContext.Build(ctxMem, "吃了");

        Check("他答过之后：账本不再说「还没回答」，状态翻成「已经吃过了」",
              !ctxAfter.Contains("还没回答") && ctxAfter.Contains("已经吃过了"), ctxAfter);

        // 真机 17:18：她把自己的主动评论说成"我说你别硬撑，你没接话"
        var claimMem = new SwaetMemory();
        claimMem.History.Add(new ChatMessage("user", "不能浪费时间", weight: 3.0) { AtMs = ctxNow - 90_000 });
        claimMem.History.Add(new ChatMessage("assistant", "睡觉怎么算浪费时间……你困成这样还打，才是真浪费啊。", weight: 3.0) { AtMs = ctxNow - 60_000 });
        claimMem.History.Add(new ChatMessage("user", "我什么时候说到睡觉了", weight: 3.0) { AtMs = ctxNow - 30_000 });

        Check("「我说你别硬撑」没有原话 → 判为角色归属错了（她把自己的话当成两人对话）",
              SwaetContext.ClaimIssue("就刚才啊，我说你别硬撑，你没接话", claimMem, "我什么时候说到睡觉了") != null,
              SwaetContext.ClaimIssue("就刚才啊，我说你别硬撑", claimMem, "我什么时候说到睡觉了") ?? "null");
        Check("「你说过要早点睡」没有原话 → 也抓",
              SwaetContext.ClaimIssue("你说过要早点睡的", claimMem) != null);

        claimMem.History.Add(new ChatMessage("user", "我昨天熬到三点才睡", weight: 3.0) { AtMs = ctxNow - 10_000 });
        Check("他真说过的话 → 不误判",
              SwaetContext.ClaimIssue("你说过熬到三点", claimMem) == null);

        var sceneMem = new SwaetMemory();
        sceneMem.History.Add(new ChatMessage("user", "不能浪费时间", weight: 3.0) { AtMs = ctxNow - 90_000 });
        sceneMem.History.Add(new ChatMessage("user", "[场景 idle] （他是自己一个人，没在跟你说话。）", weight: 1.0, kind: "scene") { AtMs = ctxNow - 80_000 });
        sceneMem.History.Add(new ChatMessage("assistant", "（打了个哈欠）别一直坐着。", weight: 0.5, kind: "scene") { AtMs = ctxNow - 70_000 });
        sceneMem.History.Add(new ChatMessage("assistant", "睡觉怎么算浪费时间……", weight: 3.0) { AtMs = ctxNow - 60_000 });

        var sceneSnap = sceneMem.SnapshotForRequest();
        Check("messages 只留真聊天：场景记录（她自己打图评论）不进去，免得被当成他说的",
              sceneSnap.Count == 2 && !sceneSnap.Exists(m => m.IsScene),
              string.Join(" | ", sceneSnap.ConvertAll(m => m.Role + ":" + m.Content)));

        string activity = sceneMem.ActivityBlock();
        Check("每句评论/行为都进活动记录：场上事件 + 她自己的话，标明不是主人说的",
              activity.Contains("场上：") && activity.Contains("你说：")
              && activity.Contains("[场景 idle]") && activity.Contains("别一直坐着")
              && activity.Contains("不是主人说的"));

        string memoryBlock = SwaetBrain.BuildMemoryBlock(sceneMem);
        Check("活动记录 + 「每次开口先对记忆」都进 system（不会被当成 messages 的 user）",
              memoryBlock.Contains("你最近的活动记录") && memoryBlock.Contains("每次开口前，先对一遍记忆"));

        var activityNum = new SwaetMemory();
        activityNum.AddSwaetScene("刚才 342 连断了");
        Check("活动记录保留原话，但数字闸门会把整块剥掉（旧成绩不当允许值）",
              activityNum.ActivityBlock().Contains("342")
              && !SwaetMemory.StripActivityBlock(activityNum.ActivityBlock()).Contains("342"));

        Check("评论尝试先登记、兜底/指令/走神台词也进短期记忆（源码级）",
              brainSource.Contains("Memory?.AddScene(Persona.BuildSceneRecord(scene))")
              && brainSource.Contains("AddSwaetScene(fallback)")
              && brainSource.Contains("AddSwaetScene(line)")
              && brainSource.Contains("刚才走神了")
              && brainSource.Contains("searchBlock == null"), "SwaetBrain.cs");


        SwaetRequest.Reset();
        string? nagRepeat = SwaetContext.RepeatIssue("现在能去吃饭了吧？", ctxMem, "嗯");

        Check("同一件关心的事问过两遍 → 第三句被判「念叨」（评论会直接不说）",
              nagRepeat != null, nagRepeat ?? "null");

        var sceneNagMem = new SwaetMemory();
        sceneNagMem.History.Add(new ChatMessage("assistant", "五点多啦，还没吃呢吧？", kind: "scene", weight: 0.5) { AtMs = ctxNow - 8 * 60_000 });
        sceneNagMem.History.Add(new ChatMessage("assistant", "先去扒两口，别饿着打。", weight: 3.0) { AtMs = ctxNow - 5 * 60_000 });

        Check("评论里催过的饭也要算进「念叨」（以前只数真聊天，评论连催三次不算）",
              SwaetContext.RepeatIssue("晚饭你到底吃没吃啊", sceneNagMem, null) != null,
              SwaetContext.RepeatIssue("晚饭你到底吃没吃啊", sceneNagMem, null) ?? "null");
        Check("他自己提起吃饭时不算念叨（她可以接）",
              SwaetContext.RepeatIssue("现在能去吃饭了吧？", ctxMem, "我饿了") == null);
        bool foodMention = SwaetContext.MentionsTopic("路上买了个煎饼", "吃饭");
        string? foodRepeat = SwaetContext.RepeatIssue("凉了就凑合咽吧，回头给你弄口热的。", ctxMem, "还行，就是有点凉");

        Check("他聊的是煎饼凉热 → 也算在说吃的，不能判成她催饭",
              foodMention && foodRepeat == null,
              $"煎饼={foodMention}，念叨={foodRepeat ?? "null"}");

        SwaetRequest.Reset();
        SwaetRequest.ContextTopic = "吃饭";

        var rqNagCtx = SwaetRequest.Parse("别催了");

        if (rqNagCtx != null)
            SwaetRequest.Handle(rqNagCtx, Compliance.Obey, false);

        Check("他主动问「饭呢」→ 她答一嘴不算违反「别催」",
              SwaetContext.RepeatIssue("饭在你手里啊", ctxMem, "饭呢") == null);
        Check("同一句话出现在评论里（他这句不是问饭）→ 还是会被拦",
              SwaetContext.RepeatIssue("饭在你手里啊", ctxMem, null) != null);

        SwaetRequest.Reset();

        SwaetContext.SetLastRecommendation(new[] { "Artist A - Song A [Hard]", "Artist B - Song B [Insane]" });
        string refBlock = SwaetContext.Build(ctxMem, "刚才第二个吧");

        Check("他说「刚才第二个」→ 账本按顺序摆回她推荐过的图，不让她重新乱推荐",
              refBlock.Contains("Artist A") && refBlock.Contains("第二个") && refBlock.Contains("刚才那张"),
              refBlock);
        SwaetContext.Reset();

        var timeMem = new SwaetMemory();
        timeMem.History.Add(new ChatMessage("user", "很久以前的话", weight: 3.0) { AtMs = ctxNow - 3L * 24 * 3600 * 1000 });
        timeMem.History.Add(new ChatMessage("assistant", "很久以前答的", weight: 3.0) { AtMs = ctxNow - 3L * 24 * 3600 * 1000 + 1000 });
        timeMem.History.Add(new ChatMessage("user", "刚才说的话", weight: 3.0) { AtMs = ctxNow - 2 * 60_000 });
        timeMem.History.Add(new ChatMessage("assistant", "嗯", weight: 3.0) { AtMs = ctxNow - 60_000 });

        var timeSnap = timeMem.SnapshotForRequest();
        Check("隔了很久的历史会在那一条前面标时间（不会把三天前的话当成刚刚说的）",
              timeSnap.Count == 4 && timeSnap[0].Content.StartsWith("〔", StringComparison.Ordinal)
              && timeSnap[2].Content.Contains("刚才说的话")
              && !timeSnap[3].Content.StartsWith("〔", StringComparison.Ordinal),
              string.Join(" | ", timeSnap.ConvertAll(m => m.Content)));

        Check("聊天把「他这一句」交给上下文账本；评论里同一件事说太多遍就这次不开口（源码级）",
              brainSource.Contains("BuildMemoryBlock(memory, text, includeActivity")
              && brainSource.Contains("SwaetContext.RepeatIssue")
              && brainSource.Contains("[上下文] 这次不说了"),
              "SwaetBrain.cs");

        // ---- 推荐任务：rf10 的切图（用户 2026-10-24 实锤：她给了 3.70 星）----
        var mapReq = SwaetRequest.ParseMapRequest("帮我推荐一张rf10的切图来打");

        Check("推荐任务：认出「rf10 + 切图」并换算成星数粗筛（Reform 10 ≈ 6.5★）",
              mapReq.Want && mapReq.LevelLabel == "Reform 10" && mapReq.Pattern == "chordstream"
              && mapReq.LevelStar > 6 && mapReq.LevelStar < 7,
              $"{mapReq.LevelLabel} / {mapReq.Pattern} / {mapReq.LevelStar:F2}★");

        var mapReq2 = SwaetRequest.ParseMapRequest("推荐一张7K的LN10图");
        Check("推荐任务：7K + LN10（面图用 LN 表换算）",
              mapReq2.Want && mapReq2.Keys == 7 && mapReq2.Pattern == "LN" && mapReq2.LevelLabel == "LN 10"
              && mapReq2.LevelStar > 5,
              $"{mapReq2.Keys}K / {mapReq2.LevelLabel} / {mapReq2.LevelStar:F2}★");

        Check("不是推荐请求就别乱解析（「这图多少星」）",
              !SwaetRequest.ParseMapRequest("这图多少星").Want);

        // ---- 推荐领域分流（用户 2026-11-06：推荐 nanahira 的歌，她拿 2.67 星图硬答）----
        Check("推荐分流：歌 / 音乐不会被当成谱面推荐",
              RecommendIntent.Classify("推荐一个nanahira的歌呗") == RecommendTarget.Music
              && RecommendIntent.Classify("推荐一首适合打图的歌") == RecommendTarget.Music
              && !SwaetRequest.ParseMapRequest("推荐一个nanahira的歌呗").Want
              && !SwaetRemarkGate.AsksRecommendation("推荐一个nanahira的歌呗"),
              "RecommendIntent / SwaetRequest");

        Check("推荐分流：谱面 / 其他推荐仍然分得开",
              RecommendIntent.Classify("推荐一张rf10的切图") == RecommendTarget.Map
              && RecommendIntent.Classify("我打什么好啊") == RecommendTarget.Map
              && RecommendIntent.Classify("推荐个游戏") == RecommendTarget.Other
              && RecommendIntent.Classify("这图多少星") == RecommendTarget.None,
              "RecommendIntent");

        var musicSearch = SwaetWeb.AutoQuery("推荐一个nanahira的歌呗");
        Check("音乐推荐会拼「nanahira 歌曲」去搜，而不是拿「推荐」本身搜",
              musicSearch.Need && musicSearch.Query.Contains("nanahira")
              && !musicSearch.Query.Contains("推荐"),
              $"{musicSearch.Need} / {musicSearch.Query} / {musicSearch.Why}");

        string musicUser = Persona.BuildChatUser("推荐一个nanahira的歌呗", recommend: false, gameData: false);
        Check("音乐 / 其它请求的 user prompt 不再套谱面候选模板",
              !musicUser.Contains("候选列表") && !musicUser.Contains("推荐一张图打")
              && musicUser.Contains("不要套固定句式"),
              "Persona.BuildChatUser");

        var genericSearch = SwaetWeb.AutoQuery("有没有好看的电影");
        var recentMovie = SwaetWeb.AutoQuery("最近有什么新电影");
        Check("没有明确外部标记的泛问题不再被代码强制搜索；带「最近」的外部问句仍会查",
              !genericSearch.Need && recentMovie.Need,
              $"泛问={genericSearch.Need} 最近电影={recentMovie.Need} / {recentMovie.Query}");

        Check("私人问题（喜欢我吗）不会被兜底搜索截走",
              !SwaetWeb.AutoQuery("你喜欢我吗").Need,
              SwaetWeb.AutoQuery("你喜欢我吗").Why);

        string sidebarCopySource = File.ReadAllText(Path.Combine(sourceDir, "SwaetSidebar.cs"));
        Check("对话正文是真·拖拽选择：划过哪几个字就选哪几个字，Ctrl+C 复制选中片段",
              sidebarCopySource.Contains("SwaetSelectableText")
              && sidebarCopySource.Contains("OnDragStart")
              && sidebarCopySource.Contains("copySelection")
              && sidebarCopySource.Contains("rawText.Substring")
              && sidebarCopySource.Contains("clipboard.SetText")
              && !sidebarCopySource.Contains("SwaetTextButton(\"复制\"")
              && !sidebarCopySource.Contains("SwaetChatBubble : ClickableContainer"),
              "SwaetSidebar.cs");

        var selectableType = typeof(SwaetSidebar).GetNestedType("SwaetSelectableText", BindingFlags.NonPublic);
        var wrapMethod = selectableType?.GetMethod("wrapText", BindingFlags.NonPublic | BindingFlags.Static);
        bool wrapOk = false;
        string wrapDetail = "找不到 wrapText";

        if (wrapMethod != null)
        {
            string sample = "第一行故意写长一点让它自动换行；\n第二行有英文 abcdef 和标点。";
            var wrappedLines = (System.Collections.IEnumerable)wrapMethod.Invoke(null, new object[] { sample, 90f, 13.5f });
            var seen = new List<int>();
            bool startsOk = true;

            foreach (var line in wrappedLines)
            {
                var chars = (System.Collections.IEnumerable)line.GetType().GetField("Characters").GetValue(line);
                var firstIndex = -1;
                var startOriginal = (int)line.GetType().GetField("StartOriginal").GetValue(line);

                foreach (var ch in chars)
                {
                    int index = (int)ch.GetType().GetField("OriginalIndex").GetValue(ch);

                    if (firstIndex < 0)
                        firstIndex = index;

                    seen.Add(index);
                }

                if (firstIndex >= 0 && startOriginal != firstIndex)
                    startsOk = false;
            }

            var expected = Enumerable.Range(0, sample.Length).Where(i => sample[i] != '\n').ToList();
            wrapOk = startsOk && seen.SequenceEqual(expected);
            wrapDetail = $"行数 {seen.Count}，原文 {expected.Count} 字，StartOriginal {(startsOk ? "对得上" : "错位")}";
        }

        Check("自动换行只插换行、不丢原文；每行 StartOriginal 指回原文下标（复制片段靠它）",
              wrapOk,
              wrapDetail);

        // ---- 数据时效（用户 2026-11-06：打图时她答的是过早的数据）----
        string timingWatcherSource = File.ReadAllText(Path.Combine(sourceDir, "GameplayWatcher.cs"));
        string timingMemorySource = File.ReadAllText(Path.Combine(sourceDir, "SwaetMemory.cs"));
        string timingSceneSource = File.ReadAllText(Path.Combine(sourceDir, "Persona.cs"));

        Check("打图快照带采集时间 / 局号，能判断是不是同一局",
              timingSceneSource.Contains("CapturedAtMs") && timingSceneSource.Contains("PlayToken")
              && timingWatcherSource.Contains("PlayStartedAtMs") && timingWatcherSource.Contains("CurrentPlayToken"),
              "Persona.cs / GameplayWatcher.cs");

        Check("评论发请求前刷新快照，回复回来超过 15 秒 / 换图就丢弃",
              timingWatcherSource.Contains("RefreshScene") && timingWatcherSource.Contains("SceneStillCurrent")
              && timingWatcherSource.Contains("15_000") && brainSource.Contains("RefreshScene(scene)")
              && brainSource.Contains("SceneStillCurrent(scene)"),
              "GameplayWatcher.cs / SwaetBrain.cs");

        Check("打图聊天只带本局活动记录，并额外带一行当前实时数据",
              brainSource.Contains("ActivityBlock(sinceMs: playStarted)")
              && brainSource.Contains("DescribeLiveForPrompt")
              && brainSource.Contains("liveStats") && timingMemorySource.Contains("long sinceMs"),
              "SwaetBrain.cs / SwaetMemory.cs");

        long cutoff = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        var timingMemory = new SwaetMemory();
        timingMemory.History.Add(new ChatMessage("assistant", "上一局的 218 连", "", "scene", 1)
        {
            AtMs = cutoff - 10_000,
        });
        timingMemory.History.Add(new ChatMessage("assistant", "本局的 45 连", "", "scene", 1)
        {
            AtMs = cutoff + 1,
        });
        string currentActivity = timingMemory.ActivityBlock(sinceMs: cutoff);
        Check("活动记录按「本局开始时间」过滤，上一局的数字不会进当前上下文",
              currentActivity.Contains("本局的 45 连") && !currentActivity.Contains("上一局的 218 连"),
              currentActivity.Replace("\n", " | "));

        var suitReq = SwaetRequest.ParseMapRequest("推荐一张适合我水平的切图");
        Check("推荐任务：认出「适合我水平」→ 要结合自报水平，不是只看现在这张星数",
              suitReq.Want && suitReq.SuitSelf && suitReq.Pattern == "chordstream",
              $"{suitReq.SuitSelf} / {suitReq.Pattern}");

        Check("推荐上下文：写死「适合我水平」时别只看当前星数",
              MapLibrary.Describe(new List<MapLibrary.Candidate>
              {
                  new("A - B [Hard]", "k", 5.2, 4, null),
              }, true, suitReq).Contains("适合我水平"),
              MapLibrary.Describe(new List<MapLibrary.Candidate>
              {
                  new("A - B [Hard]", "k", 5.2, 4, null),
              }, true, suitReq).Substring(0, 40));

        var levelCands = new List<MapLibrary.Candidate>
        {
            new("A", "k1", 3.70, 4, null),
            new("B", "k2", 6.50, 4, null),
            new("C", "k3", 6.00, 4, null),
        };

        var levelFiltered = MapLibrary.FilterByLevel(levelCands, 6.52);
        Check("按档位筛候选：3.70 星的图会被剔掉（不再拿它充 rf10）",
              levelFiltered.Count == 2 && levelFiltered.TrueForAll(c => c.Star > 5.5),
              string.Join("、", levelFiltered.ConvertAll(c => c.Star.ToString("F2"))));

        string noCand = MapLibrary.Describe(new List<MapLibrary.Candidate>(), true, mapReq);
        Check("没有候选时如实说「没找到 Reform 10」，并写死不许拿 3.x 星硬说对上",
              noCand.Contains("Reform 10") && noCand.Contains("3.x 星") && noCand.Contains("不许"),
              noCand.Substring(0, Math.Min(60, noCand.Length)));

        Check("标签筛键型：chordstream / ln 认得出",
              MapLibrary.PatternMatches("chordstream ln", "chordstream")
              && MapLibrary.PatternMatches("chordstream ln", "LN")
              && !MapLibrary.PatternMatches("chordstream", "LN"));

        // ================== v0.5 侧边栏 UI ==================
        string v05Sidebar = File.ReadAllText(Path.Combine(sourceDir, "SwaetSidebar.cs"));
        string v05Settings = File.ReadAllText(Path.Combine(sourceDir, "SwaetSettingsSidebar.cs"));
        string v05Ruleset = File.ReadAllText(Path.Combine(sourceDir, "SwaetRuleset.cs"));
        string v05Plugin = File.ReadAllText(Path.Combine(sourceDir, "SwaetPlugin.cs"));
        string v05Config = File.ReadAllText(Path.Combine(sourceDir, "SwaetConfig.cs"));
        string v05PetOverlay = File.ReadAllText(Path.Combine(sourceDir, "PetOverlay.cs"));

        Check("v0.5 不再向 osu! 原生设置注册 swaet 功能页（CreateSettings 返回 null）",
              new SwaetRuleset().CreateSettings() == null
              && v05Ruleset.Contains("CreateSettings() => null"),
              "SwaetRuleset.cs");

        Check("原生按键设置只保留一个动作：打开侧边栏",
              new SwaetRuleset().GetDefaultKeyBindings().Count() == 1
              && new SwaetRuleset().GetDefaultKeyBindings().All(b => b.Action is SwaetAction.ToggleSettings)
              && !new SwaetRuleset().GetDefaultKeyBindings().Any(b => b.Action is SwaetAction.CycleOutfit),
              "SwaetRuleset.cs");

        Check("主侧边栏有粉色三角装饰、固定吸附左/右半屏、贴边标签、OutQuint 滑入动画",
              v05Sidebar.Contains("SwaetTriangleField") && v05Sidebar.Contains("SidebarDockedRight")
              && (v05Sidebar.Contains("Easing.OutQuint") || v05Sidebar.Contains("(Easing)"))
              && v05Sidebar.Contains("config.SidebarDockedRight")
              && v05Sidebar.Contains("tab_width") && v05Sidebar.Contains("tab_edge_overshoot"),
              "SwaetSidebar.cs");

        Check("侧边栏不再可自由拖动 / 缩放（旧的 PanelDragArea / ResizeGrip 已删除）",
              !v05Sidebar.Contains("PanelDragArea") && !v05Sidebar.Contains("ResizeGrip")
              && !v05Sidebar.Contains("SidebarCustomPosition") && !v05Sidebar.Contains("SidebarWidth"),
              "SwaetSidebar.cs");

        Check("主侧边栏宽度/高度用的是相对轴，不会再把 470 当成 470 倍撑出屏幕",
              (v05Sidebar.Contains("header.Width = 1") || v05Sidebar.Contains("header).Width = 1"))
              && (v05Sidebar.Contains("body.Width =") || v05Sidebar.Contains("body).Width ="))
              && !v05Sidebar.Contains("body.Width = 470")
              && v05Sidebar.Contains("设置UI诊断") == false,
              "SwaetSidebar.cs");

        Check("二级设置侧边栏有 7 个分类、粉色 OverlayColourProvider、独立输入层",
              v05Settings.Contains("SwaetSettingsCategory.Pet")
              && v05Settings.Contains("SwaetSettingsCategory.Chat")
              && v05Settings.Contains("SwaetSettingsCategory.Appearance")
              && v05Settings.Contains("SwaetSettingsCategory.Voice")
              && v05Settings.Contains("SwaetSettingsCategory.Ai")
              && v05Settings.Contains("SwaetSettingsCategory.Character")
              && v05Settings.Contains("SwaetSettingsCategory.Hotkeys")
              && v05Settings.Contains("CreateChildDependencies")
              && v05Settings.Contains("OverlayColourProvider(OverlayColourScheme.Pink)"),
              "SwaetSettingsSidebar.cs");

        Check("侧边栏和原生设置互斥：原生打开就 forceClose，侧边栏打开会先 Hide 原生",
              v05Sidebar.Contains("forceClose")
              && v05Sidebar.Contains("nativeSettings).Hide()"),
              "SwaetSidebar.cs");

        Check("顶部爱心命中区覆盖整个模式按钮，点边缘也只开侧边栏、不切模式",
              v05Ruleset.Contains("ReceivePositionalInputAt")
              && v05Ruleset.Contains("ToolbarRulesetTabButton")
              && v05Ruleset.Contains("SwaetPlugin.Instance.Sidebar?.Toggle()")
              && !v05Ruleset.Contains("SwaetPlugin.Instance.ToggleSettings()"),
              "SwaetRuleset.cs");

        Check("v0.5 聊天回复进主侧边栏，侧边栏打开时自由气泡收起",
              v05PetOverlay.Contains("SetSidebarOpen")
              && v05PetOverlay.Contains("Sidebar?.OnSwaetSaid")
              && v05PetOverlay.Contains("bubble.HideNow()")
              && !v05PetOverlay.Contains("settingsPageOpen")
              && !v05PetOverlay.Contains("SwaetPlugin.Instance.Chat?"),
              "PetOverlay.cs");

        Check("旧底部输入框文件已删除，避免两套对话入口",
              !File.Exists(Path.Combine(sourceDir, "SwaetChatBox.cs"))
              && !v05Plugin.Contains("SwaetChatBox"),
              "SwaetChatBox.cs");

        Check("v0.5 侧边栏只能吸附左 / 右半屏，旧自由位置字段仅兼容不读",
              v05Config.Contains("SidebarDockedRight")
              && v05Config.Contains("固定占据")
              && !v05Config.Contains("SidebarCustomPosition"),
              "SwaetConfig.cs");

        Check("侧边栏打开收起自由立绘 / 气泡，关闭后恢复；气泡台词进侧边栏历史",
              v05Sidebar.Contains("SetSidebarOpen(open: true)")
              && v05Sidebar.Contains("SetSidebarOpen(open: false)")
              && v05PetOverlay.Contains("SetSidebarOpen")
              && v05PetOverlay.Contains("freeVisible = petVisible && !sidebarOpen")
              && v05PetOverlay.Contains("bubble.HideNow()")
              && v05Sidebar.Contains("!m.IsUser || !m.IsScene")
              && !v05Sidebar.Contains(".Where(m => !m.IsScene)"),
              "PetOverlay.cs / SwaetSidebar.cs");

        Check("自由气泡没有旧「预览常驻」旁路，不能和侧边栏同时出现",
              !v05PetOverlay.Contains("ShowPreview")
              && !v05PetOverlay.Contains("settingsPreview")
              && File.ReadAllText(Path.Combine(sourceDir, "SpeechBubble.cs")).Contains("HideNow()"),
              "PetOverlay.cs / SpeechBubble.cs");

        Check("快捷键默认值不再生成编辑器变体，避免每次启动补回一条 Variant=2147483647",
              new SwaetRuleset().GetDefaultKeyBindings(int.MaxValue).Count() == 0
              && v05Ruleset.Contains("if (variant != 0)")
              && v05Ruleset.Contains("yield break"),
              "SwaetRuleset.cs");

        Check("侧边栏快捷键显示成 Ctrl+Shift+J，而不是 1,3,92",
              v05Settings.Contains("prettyCombination") && v05Settings.Contains("\"Ctrl\"")
              && v05Settings.Contains("OrderBy(modifierOrder)"),
              "SwaetSettingsSidebar.cs");

        Check("设置页有搜索框，能按名称 / 关键词过滤并点击跳转",
              v05Settings.Contains("buildSearchHost") && v05Settings.Contains("applySearch")
              && v05Settings.Contains("SearchResultRow") && v05Settings.Contains("jumpTo")
              && v05Settings.Contains("searchBox.Current.BindValueChanged"),
              "SwaetSettingsSidebar.cs");

        Check("没有提示文字的设置项不再生成右侧问号",
              File.ReadAllText(Path.Combine(sourceDir, "SwaetSettingsControls.cs")).Contains("hintOf")
              && File.ReadAllText(Path.Combine(sourceDir, "SwaetSettingsControls.cs")).Contains("HintText = hintOf")
              && !File.ReadAllText(Path.Combine(sourceDir, "SwaetSettingsControls.cs")).Contains("HintText = hint,"),
              "SwaetSettingsControls.cs");

        Check("主面板 / 设置面板都加了圆角",
              (v05Sidebar.Contains("SwaetTheme.Corner") || v05Sidebar.Contains("CornerExponent"))
              && v05Sidebar.Contains("CornerRadius")
              && v05Settings.Contains("corner: SwaetTheme.Corner"),
              "SwaetSidebar.cs / SwaetSettingsSidebar.cs");

        Check("ESC 和点击侧边栏外部都能收起（全局键盘 + 外部鼠标事件/轮询）",
              v05Sidebar.Contains("IHandleGlobalKeyboardInput") && v05Sidebar.Contains("HandleNonPositionalInput")
              && v05Sidebar.Contains("pollDismissGestures")
              && (v05Sidebar.Contains("Key.Escape") || v05Sidebar.Contains("(Key)50"))
              && v05Sidebar.Contains("点击侧边栏外部"),
              "SwaetSidebar.cs");

        Check("侧边栏头像同步自由立绘的表情，并支持全身抚摸",
              v05PetOverlay.Contains("PortraitChanged") && v05PetOverlay.Contains("CurrentTextureName")
              && v05Sidebar.Contains("applyPortrait") && v05Sidebar.Contains("pollAvatarStroke")
              && v05Sidebar.Contains("SwaetPetting.HitTest") && v05Sidebar.Contains("PetBodyPart")
              && v05Sidebar.Contains("config.PetFlipHorizontal"),
              "PetOverlay.cs / SwaetSidebar.cs");

        // ⚠️ 真机 bug：侧边栏展开时 PetOverlay.Alpha=0，框架判定 IsPresent=false，
        //    整个 Update 不跑 → 500ms 延后的表情永远不落地，头像停在旧脸上。
        //    表情计时必须挪到侧边栏也会调用的 TickPortraitState()，并在展开时先 tick 再取脸。
        Check("侧边栏展开时仍会推进表情计时（不被自由立绘的 Alpha=0 冻住）",
              v05PetOverlay.Contains("public void TickPortraitState()")
              && v05PetOverlay.Contains("TickPortraitState();")
              && v05Sidebar.Contains("portraitOverlay?.TickPortraitState()")
              && v05Sidebar.Contains("portraitOverlay.TickPortraitState();"),
              "PetOverlay.cs / SwaetSidebar.cs");

        string petOverlaySource = File.ReadAllText(Path.Combine(sourceDir, "PetOverlay.cs"));

        Check("立绘：换表情是叠层淡入，身体保持不透明，不是硬切",
              petOverlaySource.Contains("transitionSprite")
              && petOverlaySource.Contains("spriteTransitionSerial")
              && petOverlaySource.Contains("transitionSprite.FadeTo(1, 110")
              && !petOverlaySource.Contains("petSprite.FadeTo(0"),
              "PetOverlay.cs");

        Check("立绘：常态有呼吸 / 浮动 / 摇摆，并且会眨眼",
              petOverlaySource.Contains("updateIdleMotion()")
              && petOverlaySource.Contains("updateBlink()")
              && petOverlaySource.Contains("MathF.Sin(idleSeconds * 1.7f)")
              && petOverlaySource.Contains("blinkFace.FadeTo(1, 45")
              && File.Exists(Path.Combine(sourceDir, "Assets", "plblink_face.png")),
              "PetOverlay.cs / Assets/plblink_face.png");

        Check("吸附位置改成明确的左 / 右按钮，不再被 FormDropdown 初始值偷偷改成左侧",
              v05Settings.Contains("buildDockRow") && v05Settings.Contains("setDock")
              && v05Settings.Contains("refreshDockButtons") && !v05Settings.Contains("dockSettingReady"),
              "SwaetSettingsSidebar.cs");

        Check("设置内容做过精简：移除了重复 / 低频项",
              !v05Settings.Contains("聊天温度")
              && !v05Settings.Contains("每局最多评论几次")
              && !v05Settings.Contains("重置气泡位置")
              && !v05Settings.Contains("连击里程碑"),
              "SwaetSettingsSidebar.cs");

        var moodResult = SwaetTest.MoodTests.Run();
        pass += moodResult.Pass;
        fail += moodResult.Fail;

        var reflectResult = SwaetTest.ReflectTests.Run();
        pass += reflectResult.Pass;
        fail += reflectResult.Fail;

        var poseResult = SwaetTest.PoseTests.Run();
        pass += poseResult.Pass;
        fail += poseResult.Fail;

        var panelResult = SwaetTest.PanelTests.Run();
        pass += panelResult.Pass;
        fail += panelResult.Fail;

        var segmentResult = SwaetTest.SegmentTests.Run();
        pass += segmentResult.Pass;
        fail += segmentResult.Fail;

        await RunAgentTests();

        Console.WriteLine($"================ 通过 {pass} 项，失败 {fail} 项 ================");
        try { Directory.Delete(dir, true); } catch { }
        Environment.Exit(fail == 0 ? 0 : 1);
    }

    // ==================== 她自己的工具循环（2026-11-14） ====================

    static SwaetReply agentSay(string text) => new() { Text = text, Raw = text };

    static SwaetReply agentUse(params SwaetToolCall[] calls)
    {
        var reply = new SwaetReply();
        reply.Tools.AddRange(calls);
        reply.Raw = string.Join("\n", calls.Select(c => c.Kind switch
        {
            "search" => $"[[search: {c.Arg}]]",
            "fetch" => $"[[fetch: {c.Arg}]]",
            "info" => $"[[info: {c.Arg}]]",
            "look" => "[[look]]",
            _ => "",
        }));

        return reply;
    }

    static async Task RunAgentTests()
    {
        Console.WriteLine();
        Console.WriteLine("[Agent] 她自己的工具循环");

        var parsed = DeepSeekClient.Parse(
            "先查一下。\n[[search: osu 世界第一]]\n[[fetch: https://example.com/a]]\n[[info: 账号]]\n[[look]]");

        Check("一次解析多条工具（search + fetch + info + look）",
              parsed.Tools.Count == 4
              && parsed.Tools[0].Kind == "search" && parsed.Tools[0].Arg == "osu 世界第一"
              && parsed.Tools[1].Kind == "fetch" && parsed.Tools[1].Arg == "https://example.com/a"
              && parsed.Tools[2].Kind == "info" && parsed.Tools[2].Arg == "账号"
              && parsed.Tools[3].Kind == "look",
              string.Join(",", parsed.Tools.Select(t => t.Kind + ":" + t.Arg)));

        Check("工具标记不会留在正文里",
              parsed.Text == "先查一下。" && !parsed.Text.Contains("[[", StringComparison.Ordinal),
              parsed.Text);

        int modelCalls = 0;
        var executed = new List<string>();

        var turn = await SwaetAgent.RunAsync(
            "sys", new List<ChatMessage>(), "主人说：查一下这个",
            (s, m, ct, mt, th) =>
            {
                modelCalls++;

                return Task.FromResult<SwaetReply?>(modelCalls == 1
                    ? agentUse(new SwaetToolCall("search", "osu 世界第一"), new SwaetToolCall("info", "账号"))
                    : agentSay("查到了，世界第一是……"));
            },
            (call, ct) =>
            {
                executed.Add(call.Kind + ":" + call.Arg);
                return Task.FromResult("结果：" + call.Arg);
            },
            CancellationToken.None);

        Check("她自己要的查询真的被执行了",
              executed.SequenceEqual(new[] { "search:osu 世界第一", "info:账号" }),
              string.Join(" / ", executed));

        Check("查完由她自己组织答案（共 2 次模型调用）",
              turn.Reply != null && turn.Reply.Text.Contains("世界第一", StringComparison.Ordinal)
              && turn.Rounds == 2 && turn.UsedSearch && turn.UsedLocal,
              $"rounds={turn.Rounds} usedSearch={turn.UsedSearch} usedLocal={turn.UsedLocal}");

        Check("工具结果会留作闸门允许集合（她照检索结果报数不算编）",
              turn.Evidence.ToString().Contains("结果：osu 世界第一", StringComparison.Ordinal)
              && turn.Evidence.ToString().Contains("结果：账号", StringComparison.Ordinal),
              turn.Evidence.Length.ToString() + " 字");

        int duplicateRuns = 0;

        await SwaetAgent.RunAsync(
            "sys", new List<ChatMessage>(), "u",
            (s, m, ct, mt, th) => Task.FromResult<SwaetReply?>(duplicateRuns == 0
                ? agentUse(new SwaetToolCall("search", "同一个查询"), new SwaetToolCall("search", "同一个查询"))
                : agentSay("好了。")),
            (call, ct) =>
            {
                duplicateRuns++;
                return Task.FromResult("结果");
            },
            CancellationToken.None);

        Check("同一轮里重复的查询只执行一次", duplicateRuns == 1, duplicateRuns.ToString());

        int maxRuns = 0;
        int maxCalls = 0;

        var maxTurn = await SwaetAgent.RunAsync(
            "sys", new List<ChatMessage>(), "u",
            (s, m, ct, mt, th) =>
            {
                maxCalls++;
                return Task.FromResult<SwaetReply?>(agentUse(new SwaetToolCall("search", "q" + maxCalls)));
            },
            (call, ct) =>
            {
                maxRuns++;
                return Task.FromResult("结果");
            },
            CancellationToken.None, maxRounds: 2);

        Check("最多只查 N 轮，最后一轮强制收尾",
              maxRuns == 2 && maxTurn.Rounds == 3 && maxTurn.Reply != null
              && maxTurn.Reply.Text.Length > 0,
              $"runs={maxRuns} rounds={maxTurn.Rounds} text={maxTurn.Reply?.Text}");

        int nudgeCalls = 0;

        var nudged = await SwaetAgent.RunAsync(
            "sys", new List<ChatMessage>(), "u",
            (s, m, ct, mt, th) =>
            {
                nudgeCalls++;

                return Task.FromResult<SwaetReply?>(nudgeCalls switch
                {
                    1 => agentSay("我不知道。"),
                    2 => agentUse(new SwaetToolCall("search", "该查的")),
                    _ => agentSay("查到了。"),
                });
            },
            (call, ct) => Task.FromResult("结果"),
            CancellationToken.None, fallbackQuery: "该查的");

        Check("她没查就想答时，先提醒一次再让她自己查",
              nudged.Rounds == 3 && nudged.UsedSearch && nudged.Searches.Count == 1 && !nudged.ForcedSearch,
              $"rounds={nudged.Rounds} used={nudged.UsedSearch} forced={nudged.ForcedSearch}");

        int forcedCalls = 0;
        int forcedTools = 0;

        var forced = await SwaetAgent.RunAsync(
            "sys", new List<ChatMessage>(), "u",
            (s, m, ct, mt, th) =>
            {
                forcedCalls++;
                return Task.FromResult<SwaetReply?>(agentSay("懒得查。"));
            },
            (call, ct) =>
            {
                forcedTools++;
                return Task.FromResult("真实检索结果");
            },
            CancellationToken.None, fallbackQuery: "该查的");

        Check("提醒后她还不查，才兜底替她查一次（答案仍由她写）",
              forced.ForcedSearch && forced.UsedSearch && forcedTools == 1 && forcedCalls == 3,
              $"forced={forced.ForcedSearch} tools={forcedTools} calls={forcedCalls}");

        string html = "<html><head><style>x{color:red}</style><script>alert(1)</script></head>"
                      + "<body><h1>标题</h1><p>正文&nbsp;内容</p></body></html>";
        string readable = SwaetWeb.ExtractReadable(html);

        Check("网页正文提取（去掉脚本 / 样式，保留标题和正文）",
              readable.Contains("标题", StringComparison.Ordinal)
              && readable.Contains("正文", StringComparison.Ordinal)
              && !readable.Contains("alert", StringComparison.Ordinal)
              && !readable.Contains("color:red", StringComparison.Ordinal),
              readable);

        string sys = Persona.BuildSystem(200, "");

        Check("提示词允许一次给多条工具、不再要求「只输出一行」",
              sys.Contains("一次可以写多条", StringComparison.Ordinal)
              && sys.Contains("[[fetch:", StringComparison.Ordinal)
              && !sys.Contains("只输出一行 [[search", StringComparison.Ordinal),
              "Persona.BuildSystem");

        Check("提示词带当前年月日（自主搜索不会把今年搜成去年）",
              sys.Contains($"【搜索日期】{DateTime.Now:yyyy-MM-dd}", StringComparison.Ordinal)
              && sys.Contains("【现在】", StringComparison.Ordinal)
              && sys.Contains("别拿去年当今年", StringComparison.Ordinal),
              $"今天 {DateTime.Now:yyyy-MM-dd}");

        Console.WriteLine();
        Console.WriteLine("[研究] 多角度搜索 / 网页链接 / 接话");

        var angles = SwaetWeb.QueryAngles("ReeK - UTOPIA;OVERTURE 出处", "HARDCORE UTOPIA VI 专辑里有没有这首歌");

        Check("一次没搜到时会换角度（专辑曲目 / site:genius.com / 歌词页）",
              angles.Count >= 2
              && angles.Any(a => a.Contains("tracklist", StringComparison.OrdinalIgnoreCase))
              && angles.Any(a => a.Contains("site:genius.com", StringComparison.OrdinalIgnoreCase)),
              string.Join(" | ", angles));

        SwaetWeb.ResetSources();
        SwaetWeb.NoteSources(new[]
        {
            new SwaetWeb.Hit("UTOPIA;OVERTURE - Genius", "歌词页", "https://genius.com/ReeK-utopia-overture-lyrics"),
            new SwaetWeb.Hit("HARDCORE UTOPIA VI", "曲目表", "https://example.com/hcu6"),
        });

        Check("记下查到的网页，能直接回答「网址发出来」",
              SwaetWeb.IsLinkRequest("网址发出来呗")
              && SwaetWeb.IsLinkRequest("哪个网页")
              && !SwaetWeb.IsLinkRequest("这图挺难的")
              && SwaetWeb.BuildSourcesBlock().Contains("genius.com", StringComparison.Ordinal)
              && SwaetWeb.BuildLinksNote(2).Contains("https://", StringComparison.Ordinal),
              SwaetWeb.BuildSourcesBlock().Replace("\n", " / "));

        SwaetContinuity.Reset();

        var ackMem = new SwaetMemory();
        ackMem.AddPlayer("HARDCORE UTOPIA VI 里到底有没有这首？");
        ackMem.AddSwaet("我分两步：先查 HARDCORE UTOPIA VI 的曲目表，再上 Genius 找这首歌的页面。");
        ackMem.AddPlayer("嗯");

        string ackBlock = SwaetContinuity.BuildBlock(ackMem);

        Check("他只回「嗯」时，把她上一条的完整方案带回上下文",
              ackBlock.Contains("他在接你上一条", StringComparison.Ordinal)
              && ackBlock.Contains("曲目表", StringComparison.Ordinal)
              && SwaetContinuity.IsShortAck("嗯")
              && SwaetContinuity.IsShortAck("好的。")
              && !SwaetContinuity.IsShortAck("今天好累"),
              ackBlock.Replace("\n", " / "));

        Check("她只回一个「嗯」会被打回重说",
              SwaetContinuity.Check("嗯。", ackMem) != null,
              SwaetContinuity.Check("嗯。", ackMem) ?? "null");

        Check("被打回时提示的是「接着上一条」而不是「别重复」",
              SwaetContinuity.ReminderBlock("只回了一个「嗯 / 好」，没接上你上一条")
                  .Contains("接着你上一条", StringComparison.Ordinal),
              SwaetContinuity.ReminderBlock("只回了一个「嗯 / 好」，没接上你上一条"));

        Check("接话时长度提示改成「接着说下去」",
              SwaetLength.BuildPromptBlock(0, 5, 18, continuePrevious: true).Contains("接着你上一条", StringComparison.Ordinal)
              && !SwaetLength.BuildPromptBlock(0, 5, 18).Contains("接着你上一条", StringComparison.Ordinal),
              SwaetLength.BuildPromptBlock(0, 5, 18, continuePrevious: true));

        Check("「alpha / technic」这类图内追问算数据问题（不会掉进「走神了」）",
              SwaetRemarkGate.AsksAboutMapFacts("这图应该有alpha了吧")
              && SwaetRemarkGate.AsksAboutMapFacts("technic")
              && !SwaetRemarkGate.AsksAboutMapFacts("这张图挺难的"),
              "alpha / technic");

        Check("说「搜了圈 / 翻不到」也算查过 / 放弃（会被逼着换角度重查）",
              SwaetWeb.ClaimsSearch("我搜了圈，没人排过这个榜")
              && SwaetWeb.LooksLikeSearchRefusal("我翻不到那张专辑的曲目")
              && SwaetWeb.LooksLikeSearchRefusal("这张图没收录"),
              "搜了圈 / 翻不到 / 没收录");

        Check("问「来源是哪里」不会被当成要链接（不会拿 URL 抢答）",
              !SwaetWeb.IsLinkRequest("这首歌来源是哪里")
              && SwaetWeb.IsLinkRequest("把网址发出来"),
              "来源 vs 网址");

        Check("换角度会优先拿原话里的专辑名去搜",
              SwaetWeb.QueryAngles("ReeK UTOPIA;OVERTURE 专辑", "HARDCORE UTOPIA VI 里有没有这首")
                  .Any(a => a.Equals("HARDCORE UTOPIA VI tracklist", StringComparison.OrdinalIgnoreCase)),
              string.Join(" | ", SwaetWeb.QueryAngles("ReeK UTOPIA;OVERTURE 专辑", "HARDCORE UTOPIA VI 里有没有这首")));

        SwaetWeb.ResetSources();

        Check("没查过网页时不会硬编链接",
              SwaetWeb.BuildLinksNote(3).Length == 0 && SwaetWeb.BuildSourcesBlock().Length == 0,
              "空");
    }

    /// <summary>从可执行文件所在目录往上找插件源码目录（<c>SwaetPet\SwaetPet.csproj</c> 那一层）。</summary>
    static string findSourceDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);

        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "SwaetPet");

            if (File.Exists(Path.Combine(candidate, "SwaetPet.csproj")))
                return candidate;

            dir = dir.Parent;
        }

        return "";
    }

    /// <summary>从桌面版 oc.py 里读出 API Key（只用于本地测试，不写入任何文件）。</summary>
    static string ReadKeyFromOcPy()
    {
        foreach (string candidate in new[] { @"D:\pl桌宠\本地\oc.py", @"D:\pl桌宠\新建文件夹\oc.py" })
        {
            if (!File.Exists(candidate))
                continue;

            foreach (string line in File.ReadAllLines(candidate))
            {
                string t = line.Trim();
                if (!t.StartsWith("DEEPSEEK_API_KEY"))
                    continue;

                int i = t.IndexOf('"');
                int j = t.LastIndexOf('"');
                if (i >= 0 && j > i)
                    return t.Substring(i + 1, j - i - 1);
            }
        }

        return "";
    }
}
