using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SwaetPet
{
    /// <summary>
    /// **说话出口的“AI 味”清理**（2026-11-07）。
    ///
    /// 真机最刺眼的一句：
    ///   `在呢。刚才那句我记着了，我尽量说得自然些，别像个念稿的。`
    /// 这不是内容问题，是模型把 system 里的“像真人”说明当成了台词。
    ///
    /// 这里只做**低风险**的两件事：
    ///   • 整句删掉“我尽量说得自然 / 像个念稿的 / 不解释了 / 别往心里去”这种自我解释；
    ///   • 把“我理解你 / 你可以试试 / 总的来说”换成更短的口语。
    ///
    /// ⚠️ 不碰事实、不碰数字、不碰她真正想说的内容；删空了就给一个“嗯。”兜底。
    /// </summary>
    public static class SwaetVoiceGate
    {
        private static readonly string[] meta_marks =
        {
            "念稿", "像 AI", "像AI", "像个 AI", "像个AI",
            "我尽量说得自然", "说得自然些", "我在改", "我改",
            "不解释了", "别往心里去", "听起来怪", "听起来别扭",
        };

        private static readonly string[] assistant_marks =
        {
            "我理解你", "你可以试试", "总的来说", "希望对你有帮助",
        };

        private static readonly Regex sentence_split = new(@"(?<=[。！？!?])", RegexOptions.Compiled);

        /// <summary>开头的小括号动作，例如「（凑近屏幕）官方星数…」。</summary>
        private static readonly Regex leading_action = new(@"^\s*[（(]([^）)]{1,16})[）)]\s*", RegexOptions.Compiled);

        /// <summary>
        /// **只删「对着屏幕 / 面板 / 数据」的舞台说明**。
        ///
        /// 2026-11-07 用户反馈：「她对话中的人设被改掉了，最近几个版本没有性格」。
        /// 旧版这个表把「别过脸 / 小声 / 撇嘴 / 笑 / 皱眉」也当成要删的动作，
        /// 于是 `（别过脸）谁要你夸了` 被洗成 `谁要你夸了`，傲娇和害羞全没了。
        ///
        /// 现在只认屏幕 / 面板 / 数据相关的动作；情绪动作保留。
        /// </summary>
        private static readonly string[] screen_action_words =
        {
            "屏幕", "面板", "画面", "显示器", "数据", "表格",
            "看了一遍", "看了一眼", "念了一遍", "扫了一遍",
        };

        public static string? Find(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            foreach (string mark in meta_marks)
            {
                if (text!.Contains(mark, StringComparison.OrdinalIgnoreCase))
                    return mark;
            }

            foreach (string mark in assistant_marks)
            {
                if (text!.Contains(mark, StringComparison.Ordinal))
                    return mark;
            }

            // ★ 2026-11-07：模型会把「（凑近屏幕）」当口头禅挂在数据回答前面。
            //   用户要的是「直接说」，不是每句先演一下。
            var action = leading_action.Match(text!);

            if (action.Success && IsAction(action.Groups[1].Value))
                return "开头动作";

            if (text!.Contains("⚠", StringComparison.Ordinal) || text.Contains("🔴", StringComparison.Ordinal))
                return "提示符号";

            return null;
        }

        private static bool IsAction(string inner)
        {
            foreach (string word in screen_action_words)
            {
                if (inner.Contains(word, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        public static string Clean(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text ?? "";

            string t = text!;

            // 去掉开头 1~2 个舞台说明；只在真的像动作时删（见 IsAction）。
            for (int i = 0; i < 2; i++)
            {
                var action = leading_action.Match(t);

                if (!action.Success || !IsAction(action.Groups[1].Value))
                    break;

                t = leading_action.Replace(t, "", 1);
            }

            t = t.Replace("⚠️", "", StringComparison.Ordinal)
                 .Replace("⚠", "", StringComparison.Ordinal)
                 .Replace("🔴", "", StringComparison.Ordinal)
                 .Trim();

            foreach (string mark in assistant_marks)
            {
                t = mark switch
                {
                    "我理解你" => t.Replace(mark, "懂", StringComparison.Ordinal),
                    "你可以试试" => t.Replace(mark, "要不", StringComparison.Ordinal),
                    "总的来说" => t.Replace(mark, "反正", StringComparison.Ordinal),
                    _ => t.Replace(mark, "", StringComparison.Ordinal),
                };
            }

            var kept = new List<string>();

            foreach (string part in sentence_split.Split(t))
            {
                string s = part.Trim();

                if (s.Length == 0)
                    continue;

                if (meta_marks.Any(m => s.Contains(m, StringComparison.OrdinalIgnoreCase)))
                    continue;

                kept.Add(s);
            }

            string joined = string.Concat(kept).Trim();

            return joined.Length > 0 ? joined : "嗯。";
        }
    }
}
