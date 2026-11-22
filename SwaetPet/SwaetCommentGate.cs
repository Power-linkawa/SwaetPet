using System;
using System.Collections.Generic;

namespace SwaetPet
{
    /// <summary>
    /// 「她的评价和眼前这一局**对不上**」闸门。
    ///
    /// 用户 2026-10-03 图二实锤：成绩单上 `准度 98.01% / 最大连击 2995 / miss 5`，
    /// 她说的却是「**miss 0** 是干净，可 **218 连** 对你这水平太短了，准度该往 98 以上压」——
    /// 三个数全不对。数字从哪来的？**旧场景记录**（她以前某局的「218 连」「miss 0」）。
    ///
    /// 这类错误**数字闸门抓不住**：
    ///   • `0`、`218` 这种量级太小/在历史里出现过 → 被当成"允许值"；
    ///   • 更根本的是**语义上的自相矛盾**：miss 明明是 5，她偏说"一个 miss 都没有"。
    ///
    /// 所以这里做**语义核对**（不看数字大小，只看"claim 和事实冲不冲突"）：
    ///   • 这一局 miss > 0，她却说「miss 0 / 没 miss / 一个 miss 都没有」→ 拦；
    ///   • 这一局不是全连，她却说「FC / 全连 / 一个都没断」→ 拦；
    ///   • 这一局连击很低（刚开局/刚断），她却报一个明显的**大**连击 → 拦；
    ///   • 这一局准度没满，她却说「满准 / 准度满分」→ 拦。
    /// </summary>
    public static class SwaetCommentGate
    {
        private static readonly string[] no_miss_claims =
        {
            "miss 0", "miss0", "0 miss", "零 miss", "没 miss", "没有 miss", "一个 miss 都没",
            "一个 miss 也没有", "没掉 miss", "无 miss",
        };

        private static readonly string[] fc_claims =
        {
            "fc", "全连", "一个都没断", "一下没断", "一个也没断", "全接住了", "满连",
        };

        private static readonly string[] perfect_acc_claims = { "满准", "准度满分", "满 acc", "满分准度", "全 perfect" };

        /// <summary>
        /// 找出她这句里与**这一局的真实数据**冲突的说法（返回原样短语，便于日志/重说提醒）。
        /// </summary>
        public static List<string> FindContradictions(string? reply, double acc, int miss, int combo, bool fullCombo,
                                                     bool finished)
        {
            var hits = new List<string>();

            if (string.IsNullOrEmpty(reply))
                return hits;

            string text = reply!;

            // ① 说有 miss 的一局"没有 miss"
            if (miss > 0)
            {
                foreach (string claim in no_miss_claims)
                {
                    if (text.Contains(claim, StringComparison.OrdinalIgnoreCase))
                    {
                        hits.Add($"{claim}（其实这局 miss {miss} 个）");
                        break;
                    }
                }
            }

            // ② 不是全连却说全连
            if (!fullCombo && finished)
            {
                foreach (string claim in fc_claims)
                {
                    if (text.Contains(claim, StringComparison.OrdinalIgnoreCase))
                    {
                        hits.Add($"{claim}（其实最大连击只有 {combo}，没全连）");
                        break;
                    }
                }
            }

            // ③ 准度没满却说满准
            if (acc > 0 && acc < 99.99)
            {
                foreach (string claim in perfect_acc_claims)
                {
                    if (text.Contains(claim, StringComparison.OrdinalIgnoreCase))
                    {
                        hits.Add($"{claim}（其实准度是 {acc:F2}%）");
                        break;
                    }
                }
            }

            return hits;
        }

        /// <summary>重生成时追加在她那句话后面的提醒。</summary>
        public static string BuildWarning(List<string> hits, double acc, int miss, int combo)
        {
            return $"\n\n（⚠️ 你上一句说的和**这一局的真实成绩**对不上：{string.Join("；", hits)}。\n"
                   + $"这一局的真实数据是：**acc {acc:F2}%、{miss} miss、{combo} 连** —— "
                   + "**照这个说**，别拿以前那些局的数（上面没给的连/miss 一律不许出现）；"
                   + "也**不许**把没做到的说成做到了（没 FC 就别提 FC）。1~2 句、不超过 80 字。）";
        }

        /// <summary>
        /// 评论里最爱偷懒的几句「万能句」（用户 2026-10-24 第 2 条：
        /// 「评价过于单一（『你的水平不该』『稳住』等）」）。
        /// 命中就换一个角度重说；重说还犯 → 这条评论不说。
        /// </summary>
        private static readonly string[] boilerplate =
        {
            "以你的水平", "以你水平", "按你的水平", "按你水平", "你这水平", "你的水平",
            "这图对你", "不算难", "低于你", "超纲", "理所应当",
            "稳住", "别慌", "该打", "说不过去", "脸红",
            // ★ 2026-11-21（用户：重复对话）：选图评论老爱说「选了这么久 / 还在犹豫」——
            //   每张图都来一句，听起来像复读机。命中就换角度。
            "选了这么久", "选图磨", "选了半天", "磨蹭", "犹豫要不要", "还没选好", "还没进图", "还在选图",
            // ★ 2026-11-07 真机截图：这段四段式已经成了新的万能模板 ——
            //   「中间这段挺密的，你手还跟得上，acc 没掉，就是那 1 miss 有点可惜」。
            "你手还跟得上", "手还跟得上", "acc 没掉",
        };

        public static string? FindBoilerplate(string? reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return null;

            foreach (string w in boilerplate)
            {
                if (reply!.Contains(w, StringComparison.Ordinal))
                    return w;
            }

            return null;
        }

        public static string AngleWarning(string phrase)
            => $"\n\n（⚠️ 你这一句又用了「{phrase}」这种**万能句 / 模板**——他听腻了。\n"
               + "换一个**具体的点**说，但**先别按成绩、acc、段落逐项检查**："
               + "只说一件你**真的看见**的事，而且这件事必须和你们**此刻正在聊的话头**接得上。\n"
               + "如果这一刻没有值得说的，就用一句很短的话接住他，别硬评这一局。"
               + "1~2 句、不超过 50 字。）";
    }
}
