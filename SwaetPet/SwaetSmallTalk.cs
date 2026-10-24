using System;
using System.Collections.Generic;
using System.Text;

namespace SwaetPet
{
    /// <summary>
    /// **闲聊话题的"情境权重" + 话题种子** —— 用户 2026-10-04 第 2、4 条：
    /// ②「不管是打图还是选图时都要提升对话的**多样性**，她主动提起的内容不应只有图的内容，
    ///    可以提出类似"今天吃了什么、心情怎么样、发生了什么事"等日常内容，以及网上的热门内容等
    ///    （**不能仅限于这几个话题，要让她实时想**）」；
    /// ④「根据**当前正在做的事情的权重**决定接下来说的话，比如：打图的时候其他类型的话可以稍微少一些，
    ///    选图时可以稍微多一些日常对话等等」。
    ///
    /// 做法：先按"现在在干什么"给三类话题定权重（局面 / 日常 / 关于他自己），
    /// 再按权重抽一个**方向**（不是写死的台词），最后写死规矩：
    /// **自己现想一个新话题**、别复读、别编新闻。
    ///
    /// ⚠️ 诚实说明：我们没有联网检索，"网上的热门内容"只能**泛泛地聊**
    ///   （比如"最近有什么好玩的"），**不许编具体的新闻/赛事/人名** —— 那会变成造假。
    /// </summary>
    public static class SwaetSmallTalk
    {
        /// <summary>三类话题：这局/这张图 · 日常生活 · 关于他自己。</summary>
        public readonly record struct Weights(double Game, double Daily, double Him) { }

        /// <summary>
        /// 现在在干什么 → 话题权重（用户第 4 条）。
        /// 打图时几乎只聊局面；选歌时图和日常各半；闲着时日常为主。
        /// </summary>
        public static Weights WeightsFor(string? sceneType) => sceneType switch
        {
            "start" or "finish" or "miss" or "break" or "accdrop" or "lowhp" or "combo" => new Weights(0.90, 0.05, 0.05),
            "select" or "look" => new Weights(0.40, 0.35, 0.25),
            _ => new Weights(0.15, 0.50, 0.35),
        };

        /// <summary>日常向的方向（不是台词，是"可以往哪儿想"）。</summary>
        private static readonly string[] daily_directions =
        {
            "他今天吃了什么 / 有没有好好吃饭", "现在几点、他是不是该睡了", "他今天忙不忙、累不累",
            "天气 / 季节（下雨、降温、天黑了）", "他今天有没有遇到什么开心或烦人的事",
            "他最近有没有想做的事 / 想去的地方", "他平时除了音游还玩什么、听什么",
            "他今天心情看起来怎么样", "最近的周末打算怎么过", "他手边是不是又有别的事在忙",
            "他是不是又熬夜了", "他有没有在等什么人 / 什么事",
        };

        /// <summary>关于他的方向。</summary>
        private static readonly string[] him_directions =
        {
            "他上次说过的那件事，问问后来怎么样了", "他练的那个东西有没有进展",
            "他之前提过的目标，现在到哪一步了", "他刚才那句话是不是还有别的意思",
            "他看上去是不是有点心事", "他今天说话的语气和平时不太一样",
        };

        /// <summary>局面方向（外面那圈是"闲聊"，这个是"就事论事"）。</summary>
        private static readonly string[] game_directions =
        {
            "这张图他打起来的手感", "他现在停在这个界面多久了", "他刚才那一下是不是急了",
            "这张图的长度 / 密度值不值得现在打", "他现在的手指状态 / 热身够不够",
        };

        /// <summary>
        /// 拼一段"这次主动开口可以聊什么"的建议（进 prompt 的 Material 里）。
        /// <paramref name="roll"/> 是 0~1 的随机数（测试里可以固定）。
        /// </summary>
        public static string Build(string? sceneType, double roll)
        {
            var w = WeightsFor(sceneType);
            string kind = Pick(w, roll, out string direction, out string label);

            var sb = new StringBuilder();
            sb.Append("\n【这次开口可以聊什么（**别每次都说同一类**）】\n");
            sb.Append($"现在最适合聊的是**{label}**").Append(direction.Length > 0 ? $"（可以往「{direction}」这个方向想）" : "").Append("。\n");
            sb.Append("⚠️ 上面只是个**方向**，不是台词：用你自己的话**现想一件具体的事**；")
              .Append("**不许**每次都用同一个开头、也不许把这句话照抄；")
              .Append("想不出新的就问他一句、或者什么都不说也行（沉默比复读强）。\n");
            sb.Append("⚠️ 你**没有联网**：不许编具体的新闻 / 赛事 / 人名 / 别人的八卦；")
              .Append("要提外面的事只能**泛泛地聊**（「最近有什么好玩的吗」这种）。");

            return sb.ToString();
        }

        private static string Pick(Weights w, double roll, out string direction, out string label)
        {
            roll = Math.Clamp(roll, 0, 0.999);

            if (roll < w.Game)
            {
                direction = game_directions[Index(roll / Math.Max(w.Game, 1e-6), game_directions.Length)];
                label = "眼前这局 / 这张图";
                return "game";
            }

            if (roll < w.Game + w.Daily)
            {
                double r = (roll - w.Game) / Math.Max(w.Daily, 1e-6);
                direction = daily_directions[Index(r, daily_directions.Length)];
                label = "他的日常生活";
                return "daily";
            }

            double r2 = (roll - w.Game - w.Daily) / Math.Max(w.Him, 1e-6);
            direction = him_directions[Index(r2, him_directions.Length)];
            label = "关于他自己（他之前说过的事）";
            return "him";
        }

        private static int Index(double r, int count)
        {
            int i = (int)Math.Floor(Math.Clamp(r, 0, 0.999) * count);
            return Math.Clamp(i, 0, count - 1);
        }
    }
}
