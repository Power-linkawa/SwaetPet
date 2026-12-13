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
            // ★ 2026-11-22（用户：「像 QQ 里聊天的 AI 一样有人味……不说虚的、带 AI 色彩的词」）：
            //   这里是**「虚」的商汤话**（不是自我机制那类 —— 那类由 SwaetCritic 判，别在这儿先洗掉）。
            "情绪价值", "底层逻辑", "赋能", "颗粒度", "闭环",
            "这很正常", "我明白你的意思", "你的感受是合理的",
            "有哪些可以帮到你", "有什么可以帮你", "还有什么可以帮",
            // ★ 2026-12-13（用户：「说话别那么多解释」）：明显的科普 / 解释腔。
            "也就是说", "换句话说", "指的是", "意思是", "相当于", "简单来说",
            "原因是", "这是因为", "解释一下", "科普一下",
        };

        private static readonly Regex sentence_split = new(@"(?<=[。！？!?])", RegexOptions.Compiled);

        /// <summary>开头的小括号动作，例如「（凑近屏幕）官方星数…」。</summary>
        private static readonly Regex leading_action = new(@"^\s*[（(]([^）)]{1,16})[）)]\s*", RegexOptions.Compiled);

        /// <summary>
        /// 成对的括号补充 / 动作，例如「（小声）」「（强切）」。
        /// 用户 2026-12-13：「让她说话别带括号」——出口统一清掉。
        ///
        /// ⚠️ 只认**全角括号**，以及**里面有中文的半角括号**；英文歌名里的 `(TV Size)` 要保住。
        /// </summary>
        private static readonly Regex bracket_span = new(@"[（][^（）]{0,120}[）]", RegexOptions.Compiled);

        /// <summary>半角括号但里面有中文：`(小声)` / `(笑)` —— 这也是动作旁白，要清。</summary>
        private static readonly Regex ascii_cn_bracket = new(@"\([^()]*[\u4e00-\u9fff][^()]*\)", RegexOptions.Compiled);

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

            // ★ 2026-12-13：说话一律不许带括号（动作 / 补充说明都不行）。
            //   半角括号只拦「里面有中文」的，英文歌名 `(TV Size)` 不算。
            if (text!.Contains('（') || text.Contains('）') || ascii_cn_bracket.IsMatch(text))
                return "括号";

            // ★ 2026-11-07：模型会把「（凑近屏幕）」当口头禅挂在数据回答前面。
            //   用户要的是「直接说」，不是每句先演一下。
            var action = leading_action.Match(text!);

            if (action.Success && IsAction(action.Groups[1].Value))
                return "开头动作";

            if (text!.Contains("⚠", StringComparison.Ordinal) || text.Contains("🔴", StringComparison.Ordinal))
                return "提示符号";

            return null;
        }

        /// <summary>客服 / 总结腔的强标记（命中一个就够，别等两个）。</summary>
        private static readonly string[] assistant_tone_marks =
        {
            "建议你", "我建议", "首先", "其次", "总的来说", "总而言之",
            "希望对你有帮助", "你可以尝试", "你可以试试", "我理解你的感受",
            "注意休息", "多喝热水", "保持积极", "会好起来的", "别灰心",
        };

        /// <summary>
        /// 这句是不是**客服 / 总结腔**（不是内容错，是说话不像人）。
        /// 只在聊天出口用；返回原因，正常返回 null。
        /// </summary>
        public static string? AssistantTone(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            string t = text!.Trim();

            foreach (string mark in assistant_tone_marks)
            {
                if (t.Contains(mark, StringComparison.Ordinal))
                    return mark;
            }

            // 「其实你 / 说到底 / 说白了」开头，后面再接一段分析，也很像客服。
            if (Regex.IsMatch(t, @"^(其实你|说到底|说白了|归根结底)"))
                return "总结腔开头";

            return null;
        }

        /// <summary>让她把「客服腔」改回熟人发消息的提醒。</summary>
        public static string HumanizeReminder =>
            "\n\n（⚠️ 刚才那句像客服 / 总结 / 科普。别用「建议你 / 我理解 / 总的来说 / 希望 / 注意休息」这些词；"
            + "少解释，不要讲原因、不要科普键型或机制。"
            + "像发微信一样：先给一个**具体反应**（可以只有半句），再说你真正想说的；"
            + "不要列建议、不要总结、不要升华。）";

        private static bool IsAction(string inner)
        {
            foreach (string word in screen_action_words)
            {
                if (inner.Contains(word, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 去掉成对括号里的内容；没配对的括号也直接删掉，保证气泡里一个括号都没有。
        /// 这是**显示层兜底**（<see cref="PetOverlay.Say"/> 也会调），不负责改写内容。
        /// </summary>
        public static string StripBrackets(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text ?? "";

            string t = bracket_span.Replace(text!, "");
            t = ascii_cn_bracket.Replace(t, "");
            t = t.Replace("（", "", StringComparison.Ordinal)
                 .Replace("）", "", StringComparison.Ordinal);
            t = Regex.Replace(t, @"[ \t]{2,}", " ").Trim();

            return t;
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

            // ★ 2026-12-13：所有括号都清掉（含情绪动作 / 补充说明），用户要求说话别带括号。
            t = StripBrackets(t);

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
