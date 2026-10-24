using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using osu.Game;

namespace SwaetPet
{
    /// <summary>
    /// 「推荐一张图打」要有**真东西可推荐**。
    ///
    /// 用户 2026-10-03 反馈：「上下文和**搜索**依旧不够强力 —— 我让她给我推荐一张图打时，
    /// 她直接按照**当前选的谱难度**来推荐了，不像真人的回复」。
    ///
    /// 根因很清楚：以前她手上只有「现在选中的这一张」的信息，压根**没有别的图可推荐** ——
    /// 于是只能绕着当前这张说。修法：真的去她的谱库里捞候选。
    ///
    /// 数据来源（2026-10-03 用 `SwaetTest.exe api member …` 侦察确认）：
    ///   • <see cref="OsuGame.BeatmapManager"/>（`OsuGameBase.BeatmapManager`，公开属性）
    ///   • <see cref="osu.Game.Beatmaps.BeatmapManager.GetAllUsableBeatmapSets"/> → 他本地**全部**谱面集
    ///   • 每个难度的 <c>BeatmapInfo.StarRating</c> / <c>DifficultyName</c> / <c>LastPlayed</c>
    ///
    /// 挑选规则（都可解释，不是拍脑袋）：
    ///   1. 只挑 **mania**、星数算得出来、**排除他现在选中的这张**；
    ///   2. 键数和他现在玩的一致（4K 的人别给他推 7K）；
    ///   3. 难度**和现在这张接近**（±0.8 星）—— 「差不多难度」是推荐的常见诉求，
    ///      而且星数是 lazer 自己的刻度，这里只用来**筛候选**，不会当成 rework 难度报给她；
    ///   4. 「他打过 / 没打过」都留一点（打过 = 熟悉，没打过 = 新鲜），列表里如实标出来。
    ///
    /// ⚠️ 她的回答**只能从这份列表里挑**（闸门会核对），不许推荐列表以外的图、不许编数据。
    /// </summary>
    public static class MapLibrary
    {
        /// <summary>一个候选（抽成纯数据，方便离线单测）。</summary>
        public readonly record struct Candidate(string Name, string Key, double Star, int Keys, DateTimeOffset? LastPlayed,
                                                string Tags = "")
        {
            public bool Played => LastPlayed != null;
        }

        /// <summary>难度接近的范围（星）。</summary>
        private const double star_band = 0.8;

        /// <summary>一次给她几个候选（太多她会挑花眼，也浪费 token）。</summary>
        private const int candidate_count = 6;

        /// <summary>
        /// 从他自己的谱库里挑候选；读不到谱库就返回空表（调用方会如实说"读不到"）。
        /// </summary>
        public static List<Candidate> FromGame(OsuGame? game, string excludeKey, double starCenter, int keys,
                                               double levelStar = 0, string pattern = "")
        {
            var all = new List<Candidate>();

            try
            {
                // ⚠️ `OsuGameBase.BeatmapManager` 是 **protected**（侦察确认），编译期拿不到 → 反射读
                var manager = GameplayWatcher.ReadMember(game, "BeatmapManager")
                              as osu.Game.Beatmaps.BeatmapManager;

                if (manager == null)
                {
                    SwaetLog.Warn("[推荐] 拿不到 BeatmapManager（这次不推荐了）");
                    return all;
                }

                foreach (var set in manager.GetAllUsableBeatmapSets())
                {
                    if (set?.Beatmaps == null)
                        continue;

                    foreach (var info in set.Beatmaps)
                    {
                        try
                        {
                            if (info == null)
                                continue;

                            if (!string.Equals(info.Ruleset?.ShortName, "mania", StringComparison.OrdinalIgnoreCase))
                                continue;

                            if (info.StarRating <= 0)
                                continue;

                            if (MapDifficulty.KeyOf(info) is { Length: > 0 } key && key == excludeKey)
                                continue;

                            int mapKeys = (int)Math.Round(info.Difficulty?.CircleSize ?? 0);

                            if (keys > 0 && mapKeys > 0 && mapKeys != keys)
                                continue;

                            all.Add(new Candidate(MapDifficulty.NameOf(info), MapDifficulty.KeyOf(info),
                                                  info.StarRating, mapKeys, info.LastPlayed,
                                                  info.Metadata?.Tags ?? ""));
                        }
                        catch
                        {
                            // 单个难度读不出来就跳过，不影响整批
                        }
                    }
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[推荐] 读谱库失败（这次不推荐了）");
                return new List<Candidate>();
            }

            // ★ 用户 2026-10-24：他点名了**档位**（rf10 / 面10 / 10段）→ 必须按档位筛，
            //   不能再用"当前选中的星数"当中心（那是上一版被他抓到的错误：
            //   他要 rf10，她拿 3.70 星那张的邻近图充数）。
            if (levelStar > 0)
            {
                var byLevel = FilterByLevel(all, levelStar);

                SwaetLog.Log($"[推荐] 他要的档位换算成星数粗筛：中心 {levelStar:F2}★ → " +
                             $"{byLevel.Count} 个候选（全库 {all.Count} 个 mania）");

                if (byLevel.Count == 0)
                    return byLevel;

                all = byLevel;
                starCenter = 0;   // 已经按档位筛过了，别再按当前图缩小
            }

            if (pattern.Length > 0)
            {
                var byPattern = all.FindAll(c => PatternMatches(c.Tags, pattern));

                if (byPattern.Count > 0)
                {
                    SwaetLog.Log($"[推荐] 按标签筛「{pattern}」：{all.Count} → {byPattern.Count} 个");
                    all = byPattern;
                }
                else
                {
                    SwaetLog.Log($"[推荐] 标签里看不出「{pattern}」→ 先按星数给候选（会提醒她别硬说键型）");
                }
            }

            return Pick(all, starCenter, candidate_count);
        }

        /// <summary>
        /// 按档位换算出来的星数中心粗筛（1.0 星内；不够就放到 1.5 星，再没有就返回空）。
        /// ⚠️ 星数和 rework 档位不是同一把尺子 —— 这里只用来**筛候选**，绝不能拿星数当档位报。
        /// </summary>
        public static List<Candidate> FilterByLevel(IEnumerable<Candidate> all, double levelStar)
        {
            var list = all?.ToList() ?? new List<Candidate>();

            foreach (double band in new[] { 1.0, 1.5 })
            {
                var hit = list.Where(c => Math.Abs(c.Star - levelStar) <= band).ToList();

                if (hit.Count > 0)
                    return hit;
            }

            return new List<Candidate>();
        }

        /// <summary>候选的标签里有没有他要的键型（标签是谱师写的，粗糙但比瞎猜强）。</summary>
        public static bool PatternMatches(string? tags, string pattern)
        {
            string t = (tags ?? "").ToLowerInvariant();

            return pattern switch
            {
                "chordstream" => t.Contains("chord", StringComparison.Ordinal)
                                 || t.Contains("stream", StringComparison.Ordinal)
                                 || t.Contains("jack", StringComparison.Ordinal),
                "LN" => t.Contains("ln", StringComparison.Ordinal) || t.Contains("long note", StringComparison.Ordinal),
                "jack" => t.Contains("jack", StringComparison.Ordinal) || t.Contains("纵连", StringComparison.Ordinal),
                "jump" => t.Contains("jump", StringComparison.Ordinal) || t.Contains("双押", StringComparison.Ordinal),
                "tech" => t.Contains("tech", StringComparison.Ordinal),
                _ => true,
            };
        }

        /// <summary>
        /// 现在选中的这张的「lazer 星数 + 键数」（只用来**筛候选**，不会当成 rework 难度报给她）。
        /// </summary>
        public static (double Star, int Keys) CurrentSelection(OsuGame? game)
        {
            try
            {
                object? beatmap = GameplayWatcher.unwrapBindable(GameplayWatcher.ReadMember(game, "Beatmap"));

                if (beatmap is osu.Game.Beatmaps.WorkingBeatmap w && w.BeatmapInfo is { } info)
                {
                    int keys = (int)Math.Round(w.Beatmap?.Difficulty?.CircleSize
                                                ?? info.Difficulty?.CircleSize ?? 0);

                    return (info.StarRating, keys);
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[推荐] 读当前选中的图失败（这次按全库推荐）");
            }

            return (0, 0);
        }

        /// <summary>
        /// 从候选里挑：先按「星数和现在这张接近」过滤，再一半「他打过」一半「没打过」，
        /// 随机取（每次推荐不一样，才像真人）。
        /// </summary>
        public static List<Candidate> Pick(IEnumerable<Candidate> all, double starCenter, int count)
        {
            var list = all?.ToList() ?? new List<Candidate>();
            var rng = new Random();

            var near = starCenter > 0
                ? list.Where(c => Math.Abs(c.Star - starCenter) <= star_band).ToList()
                : list.ToList();

            // 差不多难度的不够，就把范围放宽（宁可给得杂一点，也别给不出）
            if (near.Count < count)
                near = list.ToList();

            var played = near.Where(c => c.Played).OrderByDescending(c => c.LastPlayed).ToList();
            var fresh = near.Where(c => !c.Played).ToList();

            var picked = new List<Candidate>();

            // 一半"他打过的"（熟悉、有成绩）一半"没打过的"（新鲜）
            int wantPlayed = Math.Min(played.Count, Math.Max(1, count / 2));

            picked.AddRange(played.Take(Math.Min(wantPlayed, played.Count)));
            picked.AddRange(fresh.OrderBy(_ => rng.Next()).Take(count - picked.Count));

            if (picked.Count < count)
                picked.AddRange(played.Skip(picked.Count).Take(count - picked.Count));

            // 去重 + 打乱顺序（别每次都按同一个顺序摆）
            return picked.Distinct().OrderBy(_ => rng.Next()).Take(count).ToList();
        }

        /// <summary>
        /// 拼成给她的上下文。读不到谱库时返回**如实说明**的那一句（她会照实说，而不是硬推荐）。
        /// </summary>
        public static string Describe(List<Candidate> candidates, bool libraryReadable, MapRequest req = default)
        {
            string asked = AskText(req);

            if (candidates.Count == 0)
            {
                return libraryReadable
                    ? $"【他让你推荐一张图打{asked}，可**我这边没找到对得上的候选**】"
                      + $"→ 就如实说「你谱库里我没找到{asked}的图」，**不许**拿低星的图（比如 3.x 星）"
                      + "硬说成 rf10、**不许**说「正好对上」、**不许**编一张图。"
                    : "【他让你推荐一张图打，可**我这边读不到他的谱库**】"
                      + "→ 如实说「我这边读不到你的谱库，你自己挑一张吧」，**不许**编歌名、"
                      + "也**不许**拿现在选中的这张当推荐。";
            }

            var sb = new StringBuilder();
            sb.Append($"【他让你**推荐一张图打**{asked} —— 下面是他自己谱库里的候选（只能从这里面挑）】\n");

            if (req.LevelStar > 0)
            {
                sb.Append($"⚠️ 他要的是 **{req.LevelLabel}**（按插件档位表换算，星数粗筛中心约 {req.LevelStar:F1}★）；"
                          + "下面每张的星数**只是粗筛**，**不是** rework 档位 —— "
                          + "**绝对不许**把 3.x 星说成「rf10」，也不许说「正好对上」；对不上就照实说。\n");
            }

            if (req.SuitSelf)
            {
                sb.AppendLine("⚠️ 他这次要的是「**适合我水平**」：别只看现在选中的这张星数；"
                              + "结合他自报的水平（上下文里有米/面段位）说为什么这张适合他；"
                              + "列表里如果没有真合适的，照实说「这些可能都偏简单 / 偏难」，**不许硬推**。");
            }

            foreach (var c in candidates)
            {
                sb.Append($"- {c.Name}");
                sb.Append($"（{c.Star:F2} 星");

                if (c.Keys > 0)
                    sb.Append($"，{c.Keys}K");

                sb.Append(c.Played
                    ? $"，他打过，最近 {c.LastPlayed!.Value.LocalDateTime:MM-dd}"
                    : "，他没打过");

                string tags = shortTags(c.Tags);

                if (tags.Length > 0)
                    sb.Append($"，标签 {tags}");

                sb.Append("）\n");
            }

            sb.Append("⚠️ 推荐规则：**只报上面列表里的某一张**，说出**它的名字**（Artist - Title [难度名]）"
                      + "和**为什么**（用列表里给的东西：难度星数 / 键数 / 他打过没有 / 没打过可以尝鲜）；"
                      + "**不许**推荐列表外的图，**不许**编数据，"
                      + "**不许**拿「就现在选的这张挺好」敷衍他（列表里已经排除了它）。");

            return sb.ToString();
        }

        /// <summary>她这句里**有没有报出候选里的某一张**（闸门用）。</summary>
        public static bool MentionsAny(string? reply, List<Candidate> candidates)
        {
            if (string.IsNullOrWhiteSpace(reply) || candidates == null || candidates.Count == 0)
                return false;

            foreach (var c in candidates)
            {
                // 用「歌名 + 难度名」这种能认出来的片段比：整名太长，模型可能会略掉谱师或括号
                string title = TitleOf(c.Name);

                if (title.Length >= 3 && reply!.Contains(title, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>从 `Artist - Title (Mapper) [难度]` 里取 Title 部分（去掉谱师括号）。</summary>
        private static string TitleOf(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "";

            string t = name;

            int bracket = t.IndexOf('[');

            if (bracket > 0)
                t = t.Substring(0, bracket);

            int dash = t.IndexOf(" - ", StringComparison.Ordinal);

            if (dash > 0)
                t = t.Substring(dash + 3);

            // ⚠️ 谱师那一段在括号里（`Einherjar Joker (Angki)`）—— 她复述时经常只唱歌名，
            //    留着括号会把「她说的是哪张」判错（实测踩到）。
            t = System.Text.RegularExpressions.Regex.Replace(t, @"[（(][^）)]*[）)]", " ");

            return t.Trim();
        }

        /// <summary>他从这句话里点了什么条件（拼进 prompt 的一句话）。</summary>
        private static string AskText(MapRequest req)
        {
            if (!req.Want)
                return "";

            var parts = new List<string>();

            if (!string.IsNullOrWhiteSpace(req.LevelLabel))
                parts.Add(req.LevelLabel!);

            if (req.SuitSelf)
                parts.Add("适合他水平");

            if (!string.IsNullOrWhiteSpace(req.Pattern))
                parts.Add(patternCn(req.Pattern));

            if (req.Keys > 0)
                parts.Add($"{req.Keys}K");

            return parts.Count > 0 ? "（" + string.Join(" · ", parts) + "）" : "";
        }

        private static string patternCn(string p) => p switch
        {
            "chordstream" => "切段/切分",
            "LN" => "长条(LN)",
            "jack" => "纵连",
            "jump" => "双押/跳",
            "tech" => "技巧",
            _ => p,
        };

        /// <summary>标签太长会把 prompt 撑爆 —— 只取前三个词。</summary>
        private static string shortTags(string? tags)
        {
            if (string.IsNullOrWhiteSpace(tags))
                return "";

            var parts = tags!.Split(new[] { ' ', ',', '，', ';', '；' }, StringSplitOptions.RemoveEmptyEntries);
            return string.Join("、", parts.Take(3));
        }

        /// <summary>她答砸了（没推荐列表里的任何一张）时，**代码**给的确定性回答。</summary>
        public static string? AnswerRecommendation(List<Candidate> candidates, bool libraryReadable, MapRequest req = default)
        {
            string asked = AskText(req);

            if (candidates.Count == 0)
            {
                return libraryReadable
                    ? $"（凑近屏幕）你谱库里我这边没找到{asked}的图……你自己挑一张吧，我不瞎指。"
                    : "（凑近屏幕）我这边读不到你的谱库诶……你自己翻吧，我不编。";
            }

            var c = candidates[0];

            string why = c.Played
                ? $"你 {c.LastPlayed!.Value.LocalDateTime:MM-dd} 打过"
                : "你还没打过，正好换换口味";

            return $"（凑近屏幕）要不试试 {c.Name}？{c.Star:F2} 星"
                   + (c.Keys > 0 ? $"，{c.Keys}K" : "")
                   + $"，{why}。";
        }

        /// <summary>「他让你推荐，你却没说列表里的任何一张」时的重说提醒。</summary>
        public static string BuildMissedWarning(List<Candidate> candidates)
        {
            var names = string.Join("、", candidates.ConvertAll(c => $"「{c.Name}」"));

            return "\n\n（⚠️ 他让你**推荐一张图打**，可你上一句**没有说出候选里的任何一张**"
                   + $"（候选只有这些：{names}）。\n"
                   + "**重说一句**：**点名列表里的某一张**（Artist - Title [难度名]），"
                   + "再说一句**为什么**（难度星数 / 键数 / 他打过没有）；"
                   + "**不许**推荐列表外的图、**不许**拿现在选中的这张敷衍、**不许**编数据。"
                   + "1~2 句、不超过 80 字。）";
        }
    }
}
