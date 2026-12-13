using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// 把**内部上下文**挡在台词外面。
    ///
    /// 2026-11-07 真机截图：她直接把
    /// `【分段数据（只有他问到…）】第1段 0:00–0:17｜…｜rework 5.737…`
    /// 整段念了出来。那不是她在"选择念表"，是 `ChartSegments.Answer` 的兜底分支
    /// 把 `<see cref="ChartSegments.Result.DescribeDetailed"/>` 当成了回答。
    ///
    /// 两道防线：
    ///   1. `Answer` 不再返回详细表（根治）；
    ///   2. 这里做最后一道出口检查 —— 模型偶尔也会照抄上下文，发现表头 / 表行就整段丢掉，
    ///      让聊天走代码短回答、评论干脆不说。
    ///
    /// ⚠️ 只认**内部标记**，不碰正常的「第3段是双押」这种话。
    /// </summary>
    public static class SwaetLeakGate
    {
        private static readonly string[] header_marks =
        {
            "【分段数据",
            "【分段备查",
            "【分段键型备查",
            "【他问的是**键型",
            "【这张图的分段手感",
            "【主人现在正在打的图",
            "【这张图的键型",
        };

        private static readonly string[] tail_marks =
        {
            "段星数是每一段",
            "只用来比较段与段",
            "只有他问到分段",
            "他问「各个部分",
            "平时聊天不许背",
        };

        /// <summary>详细分段表的一行：第1段 0:00–0:17｜...｜rework ...｜NPS ...</summary>
        private static readonly Regex table_row = new(
            @"^\s*第\s*\d+\s*段\s+\d{1,3}:\d{2}\s*[–\-—]\s*\d{1,3}:\d{2}\s*[｜|].*(rework|NPS|LN|双押|纵连)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>这句话里有没有内部数据？返回命中的类别（给日志用），没有就是 null。</summary>
        public static string? Find(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            foreach (string raw in text!.Split('\n'))
            {
                string line = raw.Trim();

                if (line.Length == 0)
                    continue;

                if (header_marks.Any(m => line.StartsWith(m, StringComparison.Ordinal)))
                    return "内部标题";

                if (tail_marks.Any(m => line.Contains(m, StringComparison.Ordinal)))
                    return "内部说明";

                if (table_row.IsMatch(line))
                    return "分段表";
            }

            return null;
        }

        public static bool IsLeak(string? text) => Find(text) != null;

        /// <summary>
        /// 清掉内部行。**只要出现分段表行，就整段返回空**：
        /// 这种回复的本质就是"把表念出来"，留半句「分成了 8 段：」只会更怪；
        /// 返回空后聊天会走代码兜底，评论会走人格兜底。
        /// </summary>
        public static string Clean(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text ?? "";

            var kept = new List<string>();
            bool removedTable = false;

            foreach (string raw in text!.Split('\n'))
            {
                string line = raw.Trim();

                if (line.Length == 0)
                {
                    kept.Add("");
                    continue;
                }

                if (header_marks.Any(m => line.StartsWith(m, StringComparison.Ordinal)))
                    continue;

                if (tail_marks.Any(m => line.Contains(m, StringComparison.Ordinal)))
                    continue;

                if (table_row.IsMatch(line))
                {
                    removedTable = true;
                    continue;
                }

                kept.Add(raw.TrimEnd());
            }

            if (removedTable)
                return "";

            string joined = string.Join("\n", kept);
            joined = Regex.Replace(joined, @"\n{3,}", "\n\n").Trim();

            return joined;
        }
    }
}
