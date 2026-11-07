using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SwaetPet
{
    /// <summary>
    /// **上下文选择器**（2026-11-07 实验）。
    ///
    /// 之前 `BuildMemoryBlock` 是把当前话题、地图上下文、感官、活动、摘要、长期记忆、
    /// 心情、边界、账号、回忆、开头清单**全部按顺序拼起来**。记忆一多，system 就膨胀，
    /// 而且低优先级的内容会挤掉真正该先接的那一句。
    ///
    /// 这里给每个块标：
    ///   • Priority：越重要越先留；
    ///   • Optional：预算不够时可以被丢掉；
    ///   • Name：日志里能看出这次丢了什么。
    ///
    /// 保留原有顺序（读起来仍是“先接眼前，再想旧事”），只对**超预算**做选择。
    /// 这是一个纯函数，方便单测；不额外调接口。
    /// </summary>
    public static class SwaetContextAssembler
    {
        public sealed class Part
        {
            public string Name = "";
            public string Text = "";
            public int Priority;
            public bool Optional;
        }

        public static string Assemble(IReadOnlyList<Part> parts, int budgetChars, out List<string> dropped)
        {
            dropped = new List<string>();

            var active = parts.Where(p => p != null && !string.IsNullOrWhiteSpace(p.Text)).ToList();

            if (active.Count == 0)
                return "";

            int total = TotalLength(active);

            if (budgetChars <= 0 || total <= budgetChars)
                return Join(active);

            // 先丢最低优先级的可选块；同优先级先丢长的，尽快回到预算内。
            foreach (var p in active.Where(p => p.Optional)
                                    .OrderBy(p => p.Priority)
                                    .ThenByDescending(p => p.Text.Length)
                                    .ToList())
            {
                if (total <= budgetChars)
                    break;

                active.Remove(p);
                dropped.Add(p.Name);
                total -= p.Text.Length + 2;
            }

            // 还超：把最低优先级的可选块截断到句末；截不出完整句就整块丢。
            while (total > budgetChars)
            {
                var p = active.Where(x => x.Optional && x.Priority < 85)
                              .OrderBy(x => x.Priority)
                              .FirstOrDefault();

                if (p == null)
                    break;

                int over = total - budgetChars;
                int keep = p.Text.Length - over - 8;

                if (keep < 60)
                {
                    active.Remove(p);
                    dropped.Add(p.Name);
                    total -= p.Text.Length + 2;
                    continue;
                }

                string truncated = Truncate(p.Text, keep);
                total += truncated.Length - p.Text.Length;
                p.Text = truncated;
            }

            return Join(active);
        }

        private static int TotalLength(IReadOnlyList<Part> parts)
            => parts.Sum(p => p.Text.Length) + Math.Max(0, parts.Count - 1) * 2;

        private static string Join(IReadOnlyList<Part> parts)
        {
            var sb = new StringBuilder();

            foreach (var p in parts)
            {
                if (sb.Length > 0)
                    sb.Append("\n\n");

                sb.Append(p.Text.Trim());
            }

            return sb.ToString();
        }

        private static string Truncate(string text, int keep)
        {
            int cut = -1;

            for (int i = 0; i < text.Length && i < keep; i++)
            {
                if (text[i] is '。' or '！' or '？' or '!' or '?' or '\n')
                    cut = i + 1;
            }

            if (cut >= 40)
                return text[..cut].TrimEnd();

            return text[..Math.Max(0, keep)].TrimEnd() + "…";
        }
    }
}
