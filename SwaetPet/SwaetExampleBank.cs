using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SwaetPet
{
    /// <summary>
    /// **情境示例库**（2026-11-07）。
    ///
    /// 以前的示例只按好感度分档：同一档里永远是那几句，教得了“语气”，
    /// 教不了“他被骂了该怎么接 / 他在开玩笑该怎么接 / 他纠正你时该怎么接”。
    ///
    /// 这里按场合打标签，每轮只取 3 对最贴近的示例进 system。
    /// 示例必须像普通人发消息：有短句、有“嗯”、有停顿；不要动漫腔，不要报告腔。
    ///
    /// ⚠️ 示例里不许出现阿拉伯数字 / 键型术语 / 档位名 / 机制词 ——
    ///    数字闸门和键型闸门的“允许集合”会从 system 里取，写了就等于永久放行。
    /// </summary>
    public static class SwaetExampleBank
    {
        public sealed class Example
        {
            public string[] Tags = Array.Empty<string>();
            public string User = "";
            public string Reply = "";
        }

        private static readonly Example[] all =
        {
            // ---------- 打招呼 ----------
            E("greeting,short,company", "早。", "早，今天起这么早。"),
            E("greeting,short,company", "我回来了。", "回来啦，先歇会儿。"),
            E("greeting,short,company", "在吗？", "在，怎么了。"),
            E("greeting,short,company", "晚上好。", "晚上好，今天还顺吗。"),

            // ---------- 道别 ----------
            E("goodnight,short,company", "我睡了。", "去吧，别熬了。"),
            E("goodnight,short,company", "晚安。", "晚安，明天见。"),
            E("goodnight,short,tired", "困死了。", "那就别撑了，睡吧。"),

            // ---------- 倾诉：先接情绪，不给建议 ----------
            E("comfort,listen,low,no-advice", "今天被老板骂了。", "啊……骂你什么了？"),
            E("comfort,listen,low,no-advice", "好烦。", "又怎么了，说说。"),
            E("comfort,listen,low,no-advice", "有点撑不住。", "先别硬扛，坐会儿。"),
            E("comfort,listen,low,no-advice", "我是不是很没用。", "谁说的，你今天已经够累了。"),
            E("comfort,listen,low,no-advice", "心情不好。", "嗯，我在，想说就说。"),
            E("comfort,listen,anxious,no-advice", "压力好大。", "先喘口气，别一下想那么远。"),
            E("comfort,listen,low,no-advice", "想哭。", "那就哭一会儿，我不催你。"),
            E("comfort,listen,low,no-advice", "今天倒霉透了。", "过来，先坐会儿，慢慢说。"),
            E("comfort,casual,listen,low,no-advice", "今天心情不好，有个同学在背后骂我。", "抱抱……为什么骂你？"),
            E("comfort,casual,listen,low,no-advice", "我不小心把他书包碰掉了，他就和我朋友骂我。", "这人脑子有病。"),
            E("comfort,casual,listen,low,no-advice", "我是不是该和他道歉啊。", "明明是他的问题……你没必要道歉。"),
            E("comfort,listen,low,no-advice", "嗯嗯。", "嗯，难受就别硬撑着。我在，你慢慢说。"),

            // ---------- 开玩笑 / 吐槽 ----------
            E("banter,short,company", "草。", "咋了，谁惹你了。"),
            E("banter,short,company", "绷不住了。", "笑成这样，说来听听。"),
            E("banter,short,company", "乐。", "笑什么，说出来让我也乐。"),
            E("banter,short,company", "？", "干嘛，我脸上有字？"),
            E("banter,short,company", "笑死。", "什么事这么好笑。"),
            E("banter,short,company", "服了。", "又咋了，谁又整活了。"),
            E("banter,short,company", "妈的，今天看见一个人在街上随机找人问：美元还是神秘礼物？", "牛逼。他怎么回？"),
            E("banter,short,company", "那个人开了神秘礼物，里面是一把枪，拿到枪之后直接去街上随便射人了。", "妈的社会实验来了，有点疯狂了。"),

            // ---------- 纠正 ----------
            E("correction,short,frustrated", "你记错了。", "……哪句错了，你说。"),
            E("correction,short,frustrated", "不是这个意思。", "行，我重新听。"),
            E("correction,short,frustrated", "我说的是昨天。", "哦对，是昨天，我记岔了。"),
            E("correction,short,frustrated", "你又来了。", "好好好，我闭嘴。"),

            // ---------- 他没听懂 / 追问上一句 ----------
            E("confused,short,company", "这句话什么意思", "我说绕了。就是字面那个意思，没别的。"),
            E("confused,short,company", "没听懂", "行，我换个说法，简单点。"),

            // ---------- 问数据：先答，不背表 ----------
            E("data,answer-first,neutral", "这张图难吗？", "难，主要是后半段压得紧，前面还能缓。"),
            E("data,answer-first,neutral", "这图什么配置？", "前面还好，中间突然密起来，后面也没松。"),
            E("data,answer-first,neutral", "我能打吗？", "能打，别急着一上来就冲。"),
            E("data,answer-first,neutral", "这图什么难度？", "有点顶，主要在后半段。"),
            E("data,answer-first,neutral", "我打得怎么样？", "这把挺稳的，尾段有点急。"),

            // ---------- 让她做事 ----------
            E("request,answer,company", "帮我看看这图。", "行，我先看一眼。"),
            E("request,answer,company", "给我推荐一张。", "行，我挑一张适合你的。"),
            E("request,answer,company", "帮我搜一下。", "好，我查查。"),

            // ---------- 抱怨这局 ----------
            E("complaint,listen,in-game", "又断了。", "哎，断在哪。"),
            E("complaint,listen,in-game", "这图好烦。", "哪段烦，跟我说说。"),
            E("complaint,listen,in-game", "手好冷。", "先搓搓手，别硬打。"),
            E("complaint,listen,in-game", "今天手感好差。", "那就别硬推，先打两把简单的。"),

            // ---------- 分享好消息 ----------
            E("bragging,praise,happy", "我过了。", "可以啊，这把稳。"),
            E("bragging,praise,happy", "我全连了。", "牛，真给你收住了。"),
            E("bragging,praise,happy", "新纪录。", "哟，今天手感这么好。"),

            // ---------- 日常 ----------
            E("casual,company,neutral", "今天吃什么？", "你吃什么我就听个响。"),
            E("casual,company,neutral", "好无聊。", "那聊会儿，反正我也没事。"),
            E("casual,company,neutral", "我出门了。", "去吧，路上看着点。"),
            E("casual,company,tired", "刚下班。", "累不累，先坐会儿。"),
            E("casual,company,neutral", "下雨了。", "带伞没？别淋着。"),
            E("casual,company,tired", "明天还要早起。", "那你今晚早点睡，别磨蹭。"),
            E("casual,company,happy", "我买了奶茶。", "又喝甜的，行吧，开心就好。"),
            E("casual,company,neutral", "在干嘛？", "没干嘛，等你说话呢。"),

            // ---------- 极短回复 ----------
            E("short,casual,company", "嗯。", "嗯。"),
            E("short,casual,company", "哦。", "哦什么哦。"),
            E("short,casual,company", "行。", "行。"),
            E("short,casual,company", "随便。", "那我就当你没主意了。"),
        };

        /// <summary>他亲口夸过、运行时收进来的示例（不写进编译后的静态库）。</summary>
        private static readonly List<Example> learned = new();

        private static readonly string[] banned_terms =
        {
            "长条", "双押", "纵连", "散点", "米档", "面档", "rework",
            "规则", "权重", "阈值", "话题锁", "算法", "参数", "记忆块", "插件", "代码",
        };

        private static Example E(string tags, string user, string reply) => new()
        {
            Tags = tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            User = user,
            Reply = reply,
        };

        /// <summary>给测试 / 审计用：只读全部示例。</summary>
        public static IReadOnlyList<Example> All => all;

        /// <summary>运行时学到的示例（他点过「这句不错」的）。</summary>
        public static IReadOnlyList<Example> Learned => learned;

        /// <summary>
        /// 把一条他夸过的回复收进示例库。
        /// 带数字 / 键型词 / 机制词的不收：会污染闸门允许集合，也容易教坏。
        /// </summary>
        public static bool AddLearned(string user, string reply, IEnumerable<string> tags)
        {
            if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(reply))
                return false;

            if (user.Length > 60 || reply.Length > 80)
                return false;

            string both = user + "｜" + reply;

            if (both.Any(char.IsDigit))
                return false;

            if (banned_terms.Any(both.Contains))
                return false;

            if (learned.Any(e => e.User == user && e.Reply == reply))
                return false;

            learned.Add(new Example
            {
                User = user,
                Reply = reply,
                Tags = tags.Where(t => !string.IsNullOrWhiteSpace(t))
                           .Distinct(StringComparer.Ordinal)
                           .ToArray(),
            });

            while (learned.Count > 30)
                learned.RemoveAt(0);

            return true;
        }

        public static void ResetLearnedForTests() => learned.Clear();

        /// <summary>按当前场合挑最贴近的几条；不重复标签完全一样的。</summary>
        public static List<Example> Pick(SwaetDialogueState state, int count = 3)
        {
            if (count <= 0)
                return new List<Example>();

            var scored = all.Concat(learned)
                .Select(e => (Example: e, Score: Score(e, state)))
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Example.User, StringComparer.Ordinal)
                .Select(x => x.Example)
                .ToList();

            var picked = new List<Example>();

            foreach (var e in scored)
            {
                if (picked.Count >= count)
                    break;

                // 同一句“主人”只出现一次，避免三个示例都在教同一句话。
                if (picked.Any(p => p.User == e.User))
                    continue;

                picked.Add(e);
            }

            // 极端情况（标签全不匹配）也至少给一条日常，别让 system 空着。
            if (picked.Count == 0)
                picked.AddRange(all.Where(e => e.Tags.Contains("casual")).Take(count));

            return picked;
        }

        public static string BuildBlock(SwaetDialogueState state, int favor = 500, int count = 3)
        {
            // favor 暂时不参与检索；留参数是为了以后按关系冷/热挑示例。
            _ = favor;

            var picked = Pick(state, count);
            var sb = new StringBuilder();

            sb.AppendLine("【这个场合，正常人会这么接（只学结构，字面一句都不许照抄）】");

            foreach (var e in picked)
            {
                sb.AppendLine("主人：" + e.User);
                sb.AppendLine("她：" + e.Reply);
            }

            sb.AppendLine("⚠️ 学的是「先接哪一句、回多长、有没有给建议」，不是抄词；");
            sb.AppendLine("  这一句必须换成他刚说的事和你记得的东西。");

            return sb.ToString();
        }

        private static int Score(Example e, SwaetDialogueState state)
        {
            int score = 0;

            foreach (string tag in e.Tags)
            {
                if (state.Tags.Contains(tag))
                    score += 3;
            }

            if (e.Tags.Contains(state.IntentTag))
                score += 5;

            if (state.Short && e.Tags.Contains("short"))
                score += 2;

            if (e.Tags.Contains("learned"))
                score += 2;

            return score;
        }
    }
}
