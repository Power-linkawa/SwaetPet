using System;
using System.IO;
using System.Text;

namespace SwaetPet
{
    /// <summary>
    /// **所有人共用的说话规范**（用户 2026-12-05）：
    /// 「让我在游戏中通过与她对话来规范她的说话方式和规则，把内容加载到发布包里，公用」。
    ///
    /// 做法：<c>Defaults/voice.md</c> 编进 DLL（发布包里人人都有），运行时读出来拼进 system。
    /// 她自己在游戏里学的规矩仍然在 config.json 里（个人）；这里只放**决定口气**、
    /// 可以公开的条目（语气 / 长短 / 称呼 / 口癖 / 别用哪些说法）。
    ///
    /// 导出用仓库根目录的 <c>导出共同规范.ps1</c>：从 config.json 里挑出 style 类规矩写回 md。
    /// </summary>
    public static class SwaetVoice
    {
        private const string resource = "SwaetPet.Defaults.voice.md";

        private static string? cached;

        public static string BuildBlock()
        {
            if (cached != null)
                return cached;

            try
            {
                using var stream = typeof(SwaetVoice).Assembly.GetManifestResourceStream(resource);

                if (stream == null)
                {
                    cached = "";
                    return cached;
                }

                using var reader = new StreamReader(stream, Encoding.UTF8);
                cached = Filter(reader.ReadToEnd());
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "读取共用说话规范失败");
                cached = "";
            }

            return cached;
        }

        /// <summary>只留 "- " 开头的条目；注释 / 空行 / 其它格式都丢掉。</summary>
        private static string Filter(string raw)
        {
            var sb = new StringBuilder();

            foreach (string line in raw.Replace("\r\n", "\n").Split('\n'))
            {
                string t = line.Trim();

                if (t.Length == 0
                    || t.StartsWith("#", StringComparison.Ordinal)
                    || t.StartsWith(">", StringComparison.Ordinal))
                    continue;

                if (!t.StartsWith("- ", StringComparison.Ordinal))
                    continue;

                sb.AppendLine(t);
            }

            return sb.ToString().TrimEnd();
        }

        /// <summary>测试 / 日志用：这次带了几条。</summary>
        public static int Count => BuildBlock().Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
    }
}
