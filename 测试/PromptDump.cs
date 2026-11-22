using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using osu.Framework.Platform;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// 把「她这一轮**真的会收到**的提示词」原文导出来。
    ///
    /// 为什么要这个工具：提示词是 C# 拼出来的（<see cref="Persona.BuildSystem"/> +
    /// <see cref="SwaetBrain.BuildMemoryBlock"/> + 各闸门的追加块），手抄一定走样。
    /// 这里**直接调用插件自己的那几个方法**、喂**真实的 config.json / memory.json**，
    /// 所以导出的就是接口收到的那段字（除了下面标了「示例」的占位段）。
    ///
    /// ⚠️ 只读：先把两个 json 复制到临时目录再加载，**绝不碰游戏正在用的文件**。
    ///
    /// 用法：<c>SwaetTest.exe prompt [输出路径.md]</c>
    /// </summary>
    internal static class PromptDump
    {
        private const string live_dir = @"F:\osu-lazer\swaet";

        public static int Run(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            string outPath = args.Length > 1
                ? args[1]
                : Path.Combine(Directory.GetCurrentDirectory(), "她的提示词.md");

            // ---- 1. 复制一份真实配置/记忆，在副本上加载 ----
            string root = Path.Combine(Path.GetTempPath(), "swaet_prompt_" + Guid.NewGuid().ToString("N").Substring(0, 6));
            string copyDir = Path.Combine(root, "swaet");
            Directory.CreateDirectory(copyDir);

            foreach (string f in new[] { "config.json", "memory.json" })
            {
                string src = Path.Combine(live_dir, f);

                if (File.Exists(src))
                    File.Copy(src, Path.Combine(copyDir, f), true);
            }

            var config = SwaetConfig.Load(new NativeStorage(root));
            var memory = SwaetMemory.Load(root);

            if (config == null || memory == null)
            {
                Console.WriteLine("读不到配置/记忆");
                return 1;
            }

            // ---- 2. 用插件自己的代码拼原文 ----
            //   当前这句话取记忆里他最后一句（和真机"他刚说完"最接近），
            //   上下文账本要知道"他这一句"才能判断是不是他又自己提起了某件事。
            string currentSample = memory.History.LastOrDefault(m => m.IsUser && !m.IsScene)?.Content ?? "";
            // ★ 2026-11-22：让她状态里的「你跟他」对得上真实好感度（导出的是她真收到的那段）
            SwaetMind.SetFavor(config.Favor);
            string memBlock = SwaetBrain.BuildMemoryBlock(memory, currentSample);
            string casual = Persona.BuildSystem(config.Favor, config.ExtraPersona, memBlock, answerMode: false);
            string answering = Persona.BuildSystem(config.Favor, config.ExtraPersona, memBlock, answerMode: true);

            var history = memory.SnapshotForRequest(24);

            // ---- 3. 写报告 ----
            var sb = new StringBuilder();

            sb.AppendLine("# swaet 的提示词（真机原文）");
            sb.AppendLine();
            sb.AppendLine($"> 导出时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine("> 来源：`F:\\osu-lazer\\swaet\\config.json` + `memory.json`（复制到临时目录后加载，只读不改）");
            sb.AppendLine("> 拼装：直接调用插件自己的 `Persona.BuildSystem()` / `SwaetBrain.BuildMemoryBlock()`，不是手抄");
            sb.AppendLine("> 用法：`SwaetTest.exe prompt [输出.md]`");
            sb.AppendLine();

            sb.AppendLine("## 0. 这次用的参数");
            sb.AppendLine();
            sb.AppendLine("| 项 | 值 |");
            sb.AppendLine("|---|---|");
            sb.AppendLine($"| 好感度 / 阶段 | {config.Favor}/1000 · 「{Persona.TierName(config.Favor)}」 |");
            sb.AppendLine($"| 模型 | {config.EffectiveModel} |");
            sb.AppendLine($"| 思考强度 | {config.ThinkingLevel}（thinking.type={config.ThinkingApiMode}，max_tokens={config.EffectiveMaxTokens}） |");
            sb.AppendLine($"| 温度 | 评论 {config.Temperature:F2} / 聊天 {config.ChatTemperature:F2} |");
            sb.AppendLine($"| 好感度倍率 | ×{config.FavorMultiplier} |");
            sb.AppendLine($"| 主人补充人格 | {(string.IsNullOrWhiteSpace(config.ExtraPersona) ? "（空）" : "有，见第 1 节末尾")} |");
            sb.AppendLine($"| 记忆 | 对话 {memory.History.Count} 条 · 长期记忆 {memory.LongTerm.Count} 条 · 笔记 {memory.Notes.Count} 条 · 本次真发出去的历史 {history.Count} 条 |");
            sb.AppendLine($"| 实时感官 / 聊天看图 | {(config.LiveSenses ? "开" : "关")} / {(config.LookInChat ? "开" : "关")} |");
            sb.AppendLine("| 任务识别 / 回复长度 / 连贯 | 开（规则 + LLM 兜底）/ 按信息量动态 / 开 |");
            sb.AppendLine("| 上下文账本 | 开（他还没答的问题 / 他说的状态 / 纠正 / 别再念叨 / 指代） |");
            sb.AppendLine("| 滚动摘要 / 情绪 / 评论角度 / 哨兵 | 开 |");
            sb.AppendLine($"| 系统提示长度 | 闲聊版 {casual.Length} 字 / 答题版 {answering.Length} 字 |");

            // 体检：记忆块里被原样写了两遍的行（ImportantBlock 会引用长期记忆，NotesBlock 又整段列一遍）
            var blockLines = memBlock.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 10).ToList();
            var dups = blockLines.GroupBy(l => l).Where(g => g.Count() > 1).Select(g => g.Key).ToList();

            sb.AppendLine($"| 记忆块里的重复 | {dups.Count} 行 ≈ {dups.Sum(l => l.Length)} 字被原样写了两遍 |");

            foreach (string d in dups.Take(2))
                sb.AppendLine($"| ↳ 例 | {d} |");

            sb.AppendLine();

            sb.AppendLine("## 1. system：她是谁（每轮都原样发）");
            sb.AppendLine();
            sb.AppendLine("这是**评论 / 闲聊**时发的那一份：");
            sb.AppendLine();
            sb.AppendLine("```text");
            sb.AppendLine(casual.TrimEnd());
            sb.AppendLine("```");
            sb.AppendLine();

            sb.AppendLine("## 2. 他问「游戏里的事」时换掉的那几行");
            sb.AppendLine();
            sb.AppendLine("同一个方法、`answerMode = true`（`SwaetRemarkGate.AsksAboutGame(他的原话)` 为真时）：");
            sb.AppendLine("**去掉语气样例、改成「先答清楚」**。下面是两份的差集（其余每一行都一模一样）。");
            sb.AppendLine();

            var casualLines = casual.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            var answerLines = answering.Split('\n').Select(l => l.TrimEnd('\r')).ToList();

            sb.AppendLine("**只在「答题版」里有：**");
            sb.AppendLine();
            sb.AppendLine("```text");

            foreach (string l in answerLines.Except(casualLines).Where(l => l.Trim().Length > 0))
                sb.AppendLine(l);

            sb.AppendLine("```");
            sb.AppendLine();
            sb.AppendLine("**只在「闲聊版」里有（被他问到正事时会消失）：**");
            sb.AppendLine();
            sb.AppendLine("```text");

            foreach (string l in casualLines.Except(answerLines).Where(l => l.Trim().Length > 0))
                sb.AppendLine(l);

            sb.AppendLine("```");
            sb.AppendLine();

            sb.AppendLine("## 2.5 每轮临时追加：她此刻看见 / 听见的（实时感官）");
            sb.AppendLine();
            sb.AppendLine("> ⚠️ 这一段**只在真机里出现**（插件每 100ms 采样界面 / 音乐 / 判定音），导出的这份没有游戏可采，");
            sb.AppendLine("> 所以下面是用**一份示例快照**调 `SwaetSenses.Describe()` 得到的原文 —— 格式和真机一模一样。");
            sb.AppendLine();
            sb.AppendLine("```text");

            var senseSample = new SenseSnapshot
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

            sb.AppendLine(SwaetSenses.Describe(senseSample));
            sb.AppendLine("```");
            sb.AppendLine();
            sb.AppendLine("几种真实变体（同一份模板，缺什么就不说什么 —— 读不到音频时**整段声音都不出现**，绝不编）：");
            sb.AppendLine();
            sb.AppendLine("```text");

            var senseSelect = senseSample;
            senseSelect.ScreenLabel = "选歌界面";
            senseSelect.InGameplay = false;
            senseSelect.PlaySeconds = 0;
            senseSelect.Hits = senseSelect.Misses = senseSelect.Breaks = 0;
            senseSelect.MusicPlaying = false;
            sb.AppendLine(SwaetSenses.Describe(senseSelect));
            sb.AppendLine();
            sb.AppendLine("（静音时「声音」那一行会变成：游戏是**静音**的 —— 你其实什么声音都听不见。）");
            sb.AppendLine("```");
            sb.AppendLine();
            sb.AppendLine("### 他让她看屏幕时，除了这段话还会追加：");
            sb.AppendLine();
            sb.AppendLine("```text");
            sb.AppendLine(SwaetSenses.LookNote().TrimEnd());
            sb.AppendLine("```");
            sb.AppendLine();

            sb.AppendLine("## 2.6 每轮临时追加：任务 / 长度 / 连贯");
            sb.AppendLine();
            sb.AppendLine("> ⚠️ 这三块也只有真机才有（要看他刚说了什么）。下面是**用插件自己的方法**造出来的原文。");
            sb.AppendLine();
            sb.AppendLine("### 2.6.1 任务识别：他刚提了要求，她答应了");
            sb.AppendLine();

            SwaetRequest.Reset();
            SwaetRequest.Handle(new PlayerRequest { Kind = RequestKind.NoScold, Raw = "别骂我", Seconds = 1800 },
                                Compliance.Obey, false);

            sb.AppendLine("```text");
            sb.AppendLine(SwaetRequest.BuildPromptBlock().TrimEnd());
            sb.AppendLine("```");
            sb.AppendLine();
            SwaetRequest.Reset();

            sb.AppendLine("### 2.6.2 回复长度：他这句信息量不同，目标字数就不同");
            sb.AppendLine();
            sb.AppendLine("```text");
            sb.AppendLine(SwaetLength.BuildPromptBlock(0, 5, 18).TrimEnd());
            sb.AppendLine();
            sb.AppendLine(SwaetLength.BuildPromptBlock(5, 45, 110).TrimEnd());
            sb.AppendLine("```");
            sb.AppendLine();

            sb.AppendLine("### 2.6.3 上下文连贯：她刚才说过 / 做过什么（附「别再这样开头」清单）");
            sb.AppendLine();

            var demoMem = new SwaetMemory();
            demoMem.History.Add(new ChatMessage("user", "我今天被老板骂了", weight: 3.0));
            demoMem.History.Add(new ChatMessage("assistant", "你先别想了，跟我说说骂的哪句", weight: 3.0));
            SwaetContinuity.Reset();
            SwaetContinuity.Note("看了你的屏幕");

            sb.AppendLine("```text");
            sb.AppendLine(SwaetContinuity.BuildBlock(demoMem).TrimEnd());
            sb.AppendLine("```");
            sb.AppendLine();

            sb.AppendLine("### 2.6.4 推荐任务：他点了条件（rf10 的切图）");
            sb.AppendLine();

            var mapReq = new MapRequest(true, ManiaDan.RcNumericOf("Reform 10"), "Reform 10", "chordstream", 4, "推荐rf10的切图");

            sb.AppendLine("**有候选时：**");
            sb.AppendLine();
            sb.AppendLine("```text");
            sb.AppendLine(MapLibrary.Describe(new List<MapLibrary.Candidate>
            {
                new("Artist - Song A (Mapper) [Hard]", "k1", 6.50, 4, null, "chordstream tech"),
                new("Artist - Song B (Mapper) [Insane]", "k2", 6.80, 4, DateTimeOffset.Now.AddDays(-3), "stream"),
            }, true, mapReq).TrimEnd());
            sb.AppendLine("```");
            sb.AppendLine();
            sb.AppendLine("**谱库里没有对得上的（如实说没有，不许拿 3.x 星充数）：**");
            sb.AppendLine();
            sb.AppendLine("```text");
            sb.AppendLine(MapLibrary.Describe(new List<MapLibrary.Candidate>(), true, mapReq).TrimEnd());
            sb.AppendLine("```");
            sb.AppendLine();
            sb.AppendLine("### 2.6.5 上下文账本：他还没答什么 / 他说过什么状态 / 他纠正过什么 / 别再念叨");
            sb.AppendLine();
            sb.AppendLine("> 这一块**每一轮都从记忆里重新推导**（不额外花接口、不写盘）；推导不出来就整段不出现。");
            sb.AppendLine("> 下面用一段示例对话调 `SwaetContext.Build()`，格式和真机一致。");
            sb.AppendLine();

            long ctxNow = DateTimeOffset.Now.ToUnixTimeMilliseconds();
            var ctxMem = new SwaetMemory();

            ctxMem.History.Add(new ChatMessage("user", "我昨天熬到三点才睡", weight: 3.0) { AtMs = ctxNow - 8 * 60_000 });
            ctxMem.History.Add(new ChatMessage("assistant", "那今天别硬撑，先歇会儿", weight: 3.0) { AtMs = ctxNow - 7 * 60_000 });
            ctxMem.History.Add(new ChatMessage("user", "我还没吃呢", weight: 3.0) { AtMs = ctxNow - 5 * 60_000 });
            ctxMem.History.Add(new ChatMessage("assistant", "先去扒两口，图我替你记着", weight: 3.0) { AtMs = ctxNow - 5 * 60_000 });
            ctxMem.History.Add(new ChatMessage("user", "不急着吃，你别催了", weight: 3.0) { AtMs = ctxNow - 2 * 60_000 });
            ctxMem.History.Add(new ChatMessage("assistant", "行，不催了", weight: 3.0) { AtMs = ctxNow - 2 * 60_000 });
            ctxMem.History.Add(new ChatMessage("user", "我让你推荐rf10的图，你给我推荐rf3的", weight: 4.0) { AtMs = ctxNow - 60_000 });

            // 「别催了」靠上下文才知道催的是吃饭
            SwaetRequest.Reset();
            SwaetContext.Reset();
            SwaetRequest.ContextTopic = SwaetContext.TopicOf(ctxMem);

            var ctxReq = SwaetRequest.Parse("不急着吃，你别催了");

            if (ctxReq != null)
                SwaetRequest.Handle(ctxReq, Compliance.Obey, false);

            SwaetContext.SetLastRecommendation(new[] { "Artist A - Song A [Hard]", "Artist B - Song B [Insane]" });

            sb.AppendLine("```text");
            sb.AppendLine(SwaetContext.Build(ctxMem, "刚才那个第二个吧").TrimEnd());
            sb.AppendLine("```");
            sb.AppendLine();
            sb.AppendLine("此刻生效的要求块（注意：只禁「吃饭」这一类，不是把所有问句都禁掉）：");
            sb.AppendLine();
            sb.AppendLine("```text");
            sb.AppendLine(SwaetRequest.BuildPromptBlock().TrimEnd());
            sb.AppendLine("```");
            sb.AppendLine();

            SwaetRequest.Reset();
            SwaetContext.Reset();

            sb.AppendLine("### 2.6.6 滚动摘要：更早的对话（不是原话）");
            sb.AppendLine();
            sb.AppendLine("> 每攒够八条旧聊天，异步把「旧摘要 + 这一批」重写成一段；最近十二条永远保留原话。");
            sb.AppendLine();

            var summaryDemo = new SwaetMemory
            {
                RollingSummary = "他前阵子一直在忙学校的事，说好晚上一起打两张图；上周他被老板骂过，情绪低落了两天，后来自己缓过来了。",
                SummaryUntilMs = DateTimeOffset.Now.AddHours(-6).ToUnixTimeMilliseconds(),
            };

            sb.AppendLine("```text");
            sb.AppendLine(SwaetSummary.Block(summaryDemo).TrimEnd());
            sb.AppendLine("```");
            sb.AppendLine();

            sb.AppendLine("### 2.6.7 评论角度 / 当前情绪 / 哨兵（每条评论只挑一个角度）");
            sb.AppendLine();

            var commentDemo = new SwaetScene
            {
                Type = "break", Song = "A - B", Section = "中段", DensityNow = 9,
                Acc = 97.2, AccTrend = "在往下掉", Miss = 3, Combo = 120,
            };

            string angle = SwaetCommentDirector.Choose(commentDemo, 0.2);
            sb.AppendLine("```text");
            sb.AppendLine(SwaetCommentDirector.Hint(angle, commentDemo).TrimEnd());
            sb.AppendLine("```");
            sb.AppendLine();

            SwaetEmotionState.Reset();
            SwaetEmotionState.ApplyUserText("你真的好烦啊！！");
            var weights = SwaetEmotionState.Weights();

            sb.AppendLine("他说「你真的好烦啊！！」之后（情绪 + 表情权重）：");
            sb.AppendLine();
            sb.AppendLine("```text");
            sb.AppendLine(SwaetEmotionState.Describe().TrimEnd());
            sb.AppendLine("表情权重：" + string.Join("、", weights.Select(kv => $"{kv.Key}={kv.Value:F2}")));
            sb.AppendLine("```");
            sb.AppendLine();
            SwaetEmotionState.Reset();

            sb.AppendLine("哨兵（纯判断，正常时什么都不做）：");
            sb.AppendLine();
            sb.AppendLine("```text");
            var sentinelDemo = new SwaetSentinel.Snapshot
            {
                InSongSelect = true, HasMap = true, HasDifficulty = false,
            };
            sb.AppendLine("选歌有图没难度 → " + string.Join("、", SwaetSentinel.Evaluate(sentinelDemo)));
            sb.AppendLine("```");
            sb.AppendLine();

            sb.AppendLine("## 3. messages：这次真的会跟着发出去的历史");
            sb.AppendLine();
            sb.AppendLine($"共 {history.Count} 条。`scene` = 打图事件记录，`chat` = 真聊天。");
            sb.AppendLine("（她念过数据的旧回答**原位换成占位句**：不删轮次，免得下一句接不上；数字一个都不留。"
                          + "隔了半小时以上的时间断层会在那一条前面标上 `〔月-日 时:分〕`。）");
            sb.AppendLine();
            sb.AppendLine("```text");

            foreach (var m in history)
            {
                string role = m.IsUser ? "他" : "swaet";
                string when = m.AtMs > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(m.AtMs).ToLocalTime().ToString("MM-dd HH:mm")
                    : (string.IsNullOrWhiteSpace(m.When) ? "?" : m.When);

                sb.AppendLine($"[{role} · {when} · {m.Kind} · w={m.Weight:F1}] {m.Content.Replace("\n", " ")}");
            }

            if (history.Count == 0)
                sb.AppendLine("（空）");

            sb.AppendLine("```");
            sb.AppendLine();

            sb.AppendLine("## 4. user：这一轮的那句话");
            sb.AppendLine();
            sb.AppendLine("### 4.1 他自己打字（聊天）");
            sb.AppendLine();
            sb.AppendLine("```text");
            sb.AppendLine(Persona.BuildChatUser("（这里换成他真正打的那句话）").TrimEnd());
            sb.AppendLine("```");
            sb.AppendLine();
            sb.AppendLine("### 4.2 打图评论（示例：刚打完一局）");
            sb.AppendLine();
            sb.AppendLine("> ⚠️ 这一段用的是你 **00:33 那局的真实成绩**（637 连 / 96.17% / 13 miss / S），");
            sb.AppendLine("> 换成别的局只是数字不同；格式、措辞、结尾那句指令都是原文。");
            sb.AppendLine();
            sb.AppendLine("```text");

            var finish = new SwaetScene
            {
                Type = "finish",
                Song = "crafter2011 - halloween day",
                Difficulty = "pumpkin pie",
                Mode = "mania",
                Stars = 4.70,
                Mods = "4K",
                Acc = 96.17,
                MaxCombo = 637,
                Miss = 13,
                Rank = "S",
                OnResults = true,
                Score = 0,
            };

            sb.AppendLine(Persona.BuildScene(finish).TrimEnd());
            sb.AppendLine("```");
            sb.AppendLine();

            sb.AppendLine("### 4.3 读图（她看一眼你的屏幕后开口）");
            sb.AppendLine();
            sb.AppendLine("```text");

            var look = new SwaetScene { Type = "look", Song = "（歌名）", LookFocus = "曲绘" };
            sb.AppendLine(Persona.BuildScene(look).TrimEnd());
            sb.AppendLine("```");
            sb.AppendLine();

            sb.AppendLine("## 5. 一次性说明：还没算进上面的部分");
            sb.AppendLine();
            sb.AppendLine("真机里 `system` 后面还会**临时**再拼几段（每次内容都不一样，所以在这里导不出来）：");
            sb.AppendLine();
            sb.AppendLine("- **当场的谱面 / 难度 / 键型**：`SwaetBrain` 1108–1243 行，`Watcher.DescribeCurrentContext()` + `PlayerLevel.DescribeForChat()` + `MapLibrary.Describe()`；");
            sb.AppendLine("- **话题锁**（正在聊他自己的事时禁止转去聊数据）：`SwaetTopic.BuildPromptBlock()`；");
            sb.AppendLine("- **联网检索结果**（他让搜、或她自己发 `[[search: …]]` 之后）：`SwaetWeb.Format()`；");
            sb.AppendLine("- **直播间规矩**（有弹幕记忆时才出现）：见第 1 节里【直播间】那一段。");
            sb.AppendLine();
            sb.AppendLine("输出格式（`[[favor:±N]]` / `[[emotion:…]]` / `[[remember:…]]`）**就在第 1 节里**，不是另加的。");
            sb.AppendLine();

            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(true));

            Console.WriteLine($"已导出：{outPath}");
            Console.WriteLine($"  系统提示 {casual.Length} 字（闲聊版）/ {answering.Length} 字（答题版）");
            Console.WriteLine($"  历史 {history.Count} 条；好感度 {config.Favor}（{Persona.TierName(config.Favor)}）");

            return 0;
        }
    }
}
