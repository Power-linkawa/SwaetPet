using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SwaetPet
{
    /// <summary>
    /// **打图评论导演**（用户 2026-10-24 第 2 条）：
    /// 「目前看见的评论触发只有断连时的评价，而且评价过于单一（‘你的水平不该’‘稳住’等），
    ///   让她加上更多方面的评论内容，比如准度和段落密度和歌曲段落等……另外打图时可以加入对日常的讨论。
    ///   总之实现让玩家意识不到她接下来说的话，又应景的效果」。
    ///
    /// 为什么以前只有断连：断连是**数值跳变最大**的事件，其他事件要么门槛太高、要么提示词里
    /// 只有"看连击/miss"，模型自然只会说那两句。
    ///
    /// 这里做两件事：
    ///   ① **挑角度**：每一条评论只从 2~3 个候选角度里挑一个（成绩 / 准度 / 段落密度 / 歌曲进度 /
    ///      键型 / 他的状态 / 你的日常 / 你陪他的感受），最近说过的角度**降权**，避免连着说同一件事；
    ///   ② **给材料**：把这一条真正用得上的材料写清楚，并写死「别把材料全念一遍、最多提一个数字」。
    /// 随机性由 <see cref="Random.Shared"/> 提供；测试用 <see cref="Choose"/> 传固定 roll。
    /// </summary>
    public static class SwaetCommentDirector
    {
        /// <summary>最近说过的角度（用于降权；最多记 8 条）。</summary>
        private static readonly List<string> recent = new();

        /// <summary>同一角度在最近这么多条里出现过，就暂时别选。</summary>
        private const int avoid_window = 3;

        /// <summary>按场景挑角度并生成提示，写进 <see cref="SwaetScene.Focus"/>。</summary>
        public static string Build(SwaetScene scene)
        {
            string angle = Pick(scene);
            return Hint(angle, scene);
        }

        /// <summary>测试用：清空"最近说过"。</summary>
        public static void Reset() => recent.Clear();

        /// <summary>按场景挑一个角度（带随机；同角度最近出现过就降权）。</summary>
        public static string Pick(SwaetScene scene)
        {
            var pool = PoolFor(scene);

            if (pool.Count == 0)
                return "";

            // 最近说过的先剔掉；全被剔掉（候选太少）就只剔最近一条。
            var fresh = pool.Where(p => !recent.TakeLast(avoid_window).Contains(p.Angle)).ToList();

            if (fresh.Count == 0)
                fresh = pool.Where(p => p.Angle != recent.LastOrDefault()).ToList();

            if (fresh.Count == 0)
                fresh = pool;

            double total = fresh.Sum(p => p.Weight);
            double roll = Random.Shared.NextDouble() * total;

            foreach (var (angle, weight) in fresh)
            {
                roll -= weight;

                if (roll <= 0)
                {
                    note(angle);
                    return angle;
                }
            }

            string last = fresh[^1].Angle;
            note(last);
            return last;
        }

        /// <summary>测试用：不随机，按 roll（0~1）落在哪一段来选。</summary>
        public static string Choose(SwaetScene scene, double roll)
        {
            var pool = PoolFor(scene);

            if (pool.Count == 0)
                return "";

            double total = pool.Sum(p => p.Weight);
            double target = Math.Clamp(roll, 0, 0.9999) * total;

            foreach (var (angle, weight) in pool)
            {
                target -= weight;

                if (target <= 0)
                    return angle;
            }

            return pool[^1].Angle;
        }

        /// <summary>把角度翻成"这一句只挑这个角度说"的提示。</summary>
        public static string Hint(string angle, SwaetScene scene)
        {
            if (string.IsNullOrEmpty(angle))
                return "";

            var sb = new StringBuilder();
            sb.AppendLine("【这一句从哪个角度说（**只挑一个**，别把材料全念一遍）】");
            sb.AppendLine("- " + angle);

            if (scene.FocusMaterial.Length > 0)
                sb.AppendLine("- 手里能用的材料：" + scene.FocusMaterial);
            else
            {
                string material = MaterialOf(scene);

                if (material.Length > 0)
                    sb.AppendLine("- 手里能用的材料：" + material);
            }

            // ★ 2026-12-13：干净局本来就没什么事件，这一条不是「要不要说」而是「说这段的什么」。
            if (scene.Type == "aim")
            {
                sb.Append("⚠️ 这一条不用再判断「值不值得开口」—— 你确实看见了他在抓准。")
                  .Append("把**这一段 / 接下来这段**的键型名和一句判断说清楚（用上面给你的那两行），")
                  .Append("先说是哪一段，再说吃手型 / 耐力 / 换手；**不要解释键型是什么**，")
                  .Append("也不要报整份成绩。最多提一个数（miss 或 acc），1~2 句。");
                return sb.ToString();
            }

            // ★ 2026-12-13：休息段不是「要不要说」，是「说点日常」；密度也比平时高。
            if (scene.Type == "rest")
            {
                sb.Append("⚠️ 这一小段是休息段，不用再判断值不值得开口。")
                  .Append("聊一件具体的日常（喝水 / 手 / 眼睛 / 天色 / 刚才那把），")
                  .Append("别评价成绩、别报键型 / 数据；说一件具体的事，别泛泛说「休息一下」。1~2 句。");
                return sb.ToString();
            }

            sb.Append("⚠️ 先说一句判断：**这一刻真的值得开口吗？**"
                      + "先在脑子里把这一局过一遍（成绩 / 段落 / 他的状态 / 这首歌），再**只挑一件**最值得说的；"
                      + "如果只是把成绩 / acc / 段落再报一遍，就别说。"
                      + "只说你**真的注意到**的一件事，用你自己的话，别照着材料念；**最多提一个数字**；"
                      + "**少解释**：不要讲原因、不要科普、不要总结；"
                      + "**每句带一个具体锚点**：哪一段 / 哪个数字 / 他刚说的哪句话；"
                      + "**说事实，不用比喻、不当教练**（不要「连得挺顺」「跟节拍」「手散了」「白攒了」这种）；"
                      + "别按上面的角度逐项检查，也别用「这段挺密的 + 你手还跟得上 + acc 没掉 + 有点可惜」这种模板；"
                      + "这个角度没材料就换一个你手里真有的，都没有就不说。");

            return sb.ToString();
        }

        /// <summary>按场景字段凑一行材料（只给这一条用得上的，不把整份数据倒出来）。</summary>
        private static string MaterialOf(SwaetScene scene)
        {
            var parts = new List<string>();

            if (scene.Acc > 0)
                parts.Add($"acc {scene.Acc:F2}%");

            if (scene.AccTrend.Length > 0)
                parts.Add("acc" + scene.AccTrend);

            if (scene.Section.Length > 0)
                parts.Add("打到 " + scene.Section);

            if (scene.DensityNow > 0)
                parts.Add($"这段大概 {scene.DensityNow:F0} 键/秒");

            if (scene.Miss > 0)
                parts.Add($"已经 {scene.Miss} miss");

            if (scene.Combo > 0)
                parts.Add($"现在 {scene.Combo:F0} 连");

            if (scene.SegmentLine.Length > 0)
                parts.Add(scene.SegmentLine);

            if (scene.UpcomingLine.Length > 0)
                parts.Add(scene.UpcomingLine);

            if (scene.DailyNote.Length > 0)
                parts.Add(scene.DailyNote);

            return string.Join("；", parts);
        }

        private static void note(string angle)
        {
            recent.Add(angle);

            if (recent.Count > 8)
                recent.RemoveAt(0);
        }

        /// <summary>每个事件能说的角度 + 权重（权重只是"更适合先说"，不是硬顺序）。</summary>
        private static List<(string Angle, double Weight)> PoolFor(SwaetScene scene)
        {
            var pool = new List<(string, double)>();

            switch (scene.Type)
            {
                case "finish":
                    pool.Add(("这局最值得说的一件具体的事（acc / 最高连 / 结算等级 / FC 里挑一个）", 1.0));
                    pool.Add(("这首歌 / 这张图本身（节奏、长度、尾杀、好不好听）", 0.8));
                    pool.Add(("他这一局最难的段落是怎么扛过去的", 0.8));
                    pool.Add(("他现在的状态（累不累、手热没热、要不要歇）", 0.7));
                    pool.Add(("你陪他打完这一局的感受（不许报数据）", 0.5));
                    break;

                case "break":
                    pool.Add(("断在什么地方 / 那一段密不密（用这一段的情况，不是整首）", 1.0));
                    pool.Add(("先看 acc 还稳不稳，再决定说什么", 0.9));
                    pool.Add(("安慰他一句（别讲大道理、别复盘）", 0.8));
                    pool.Add(("嘴硬 / 激将一句（关系近才用，别真伤人）", 0.5));
                    pool.Add(("把话岔到日常（喝水 / 吃饭 / 天色 / 手冷）", 0.45));
                    break;

                case "miss":
                    pool.Add(("这局 miss 和 acc 的关系（只说一个数）", 0.9));
                    pool.Add(("这一段是不是本来就密 / 长条多", 0.9));
                    pool.Add(("安慰他，别让他越打越急", 0.8));
                    pool.Add(("把话岔到日常（喝口水 / 手放松）", 0.45));
                    break;

                case "accdrop":
                    pool.Add(("acc 掉了多少、还回不回得来（只说趋势）", 1.0));
                    pool.Add(("是不是这一段变密了 / 长条变多了", 0.9));
                    pool.Add(("让他歇一下，别硬撑", 0.7));
                    pool.Add(("把话岔到日常（喝水 / 坐姿 / 天色）", 0.4));
                    break;

                case "section":
                    pool.Add(("这一段的密度 / 长条多不多（用「这段的情况」那一行）", 1.0));
                    pool.Add(("歌走到哪了、后面还有多长（别把整张图的数据念一遍）", 0.8));
                    pool.Add(("他的手速 / 体力跟不跟得上这一段", 0.8));
                    pool.Add(("顺口聊一句日常（别抢比赛评）", 0.45));
                    break;

                case "pattern":
                    pool.Add(("这一段具体的键型 / 手感（用「这一段」那行，别背段号）", 1.0));
                    pool.Add(("这种键型最吃哪一样：手速 / 体力 / 读谱 / 准度", 0.9));
                    pool.Add(("和前面那段比，这一段哪里更容易乱", 0.8));
                    pool.Add(("顺口聊一句日常（别抢比赛评）", 0.4));
                    break;

                // ★ 2026-12-13：干净局（miss 很少 / acc 很高）也要有角度 ——
                //   以前只在断连 / miss 时才有话说，没 miss 的局她几乎整局沉默。
                case "aim":
                    pool.Add(("他这局在抓准：说一句你看出来的、和「准」有关的具体的事", 1.0));
                    pool.Add(("接下来这段吃玩家什么（手型 / 耐力 / 换手，用那半句；别解释键型）", 1.0));
                    pool.Add(("抓准的局最容易在哪一下破功（用给你的键型材料，别说空话）", 0.8));
                    pool.Add(("顺口聊一句日常（别抢比赛评）", 0.3));
                    break;

                case "rest":
                    // 休息段偏日常：喝水 / 手 / 眼睛 / 天色 / 刚才那把；不聊键型和成绩。
                    pool.Add(("一件具体的日常：喝水 / 手 / 眼睛 / 天色", 1.0));
                    pool.Add(("问他一句和打图无关的小事（别查户口）", 0.8));
                    pool.Add(("你陪他打到这儿的感受（具体一点，别泛泛）", 0.7));
                    pool.Add(("顺口提一句刚才那一段（不报数据、不评成绩）", 0.3));
                    break;

                case "accrise":
                    pool.Add(("acc 刚回到哪、他稳回来了（夸一句，别分析）", 1.0));
                    pool.Add(("刚才那一段是不是特别难，现在扛过去了", 0.7));
                    pool.Add(("就安静看着，说一句很短的话", 0.5));
                    break;

                case "lowhp":
                    pool.Add(("先提醒血，别让他死", 1.0));
                    pool.Add(("这一段太密了，先稳住", 0.8));
                    pool.Add(("安慰 / 激将一句", 0.5));
                    break;

                case "daily":
                    pool.Add(("纯日常：吃饭 / 喝水 / 天色 / 累不累 / 今天过得怎样", 1.0));
                    pool.Add(("顺带提一句你在旁边陪着他的感觉", 0.6));
                    pool.Add(("问他一个和打图无关的小问题（别查户口）", 0.5));
                    break;

                case "select":
                    pool.Add(("这张图本身的一个具体点（难度 / 长条多不多 / 长度 / 曲风）", 1.0));
                    pool.Add(("这张图适不适合他现在打（热没热开 / 状态）", 0.8));
                    pool.Add(("他平时打不打得动这张图", 0.6));
                    // ★ 2026-12-12 用户：选歌界面上「自己一串排行榜」没意义 → 大幅弱化，只留一点背景
                    pool.Add(("榜单只是背景：他没问就别提，更别一条条评价", 0.15));
                    pool.Add(("顺口聊一句日常（别抢选图）", 0.4));
                    break;

                case "idle":
                    pool.Add(("日常：他在干什么 / 天色 / 吃饭 / 累不累", 1.0));
                    pool.Add(("你刚才自己在干什么 / 你现在的感觉", 0.6));
                    pool.Add(("一个和打图无关的小问题", 0.5));
                    break;

                default:
                    pool.Add(("一个具体的小点，别报整份数据", 1.0));
                    break;
            }

            return pool;
        }
    }
}
