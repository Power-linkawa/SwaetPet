using System;
using System.Collections.Generic;
using System.Text;

namespace SwaetPet
{
    public enum DialogueIntent
    {
        Casual,
        Comfort,
        Banter,
        Correction,
        Data,
        Request,
        Greeting,
        Goodnight,
        Complaint,
        Bragging,
        Confused,
    }

    /// <summary>
    /// **这一句是什么场合**（2026-11-07）。
    ///
    /// 为什么需要它：她的 system 里已经写了几十条“像真人”的规矩，
    /// 但模型每轮拿到的都是同一份人设 + 同一批按好感度分的示例 ——
    /// 它不知道现在该“先接情绪”还是“先答数据”，只能靠猜。
    ///
    /// 这里用**规则**先判一个轻量场景（不额外调接口）：
    ///   • 他是倾诉、开玩笑、纠正、问数据，还是随口聊天；
    ///   • 他大概想要什么：被听见 / 答案 / 陪着；
    ///   • 这一句该多长，什么不该做。
    ///
    /// 场景卡 + <see cref="SwaetExampleBank"/> 的情境示例一起进 system，
    /// 比继续往人设里堆规则更直接。
    /// </summary>
    public sealed class SwaetDialogueState
    {
        public DialogueIntent Intent = DialogueIntent.Casual;
        public string Emotion = "平静";
        public string Want = "陪伴";
        public bool Short;

        /// <summary>他问的是不是**整图五项报告**（难度 / 段位 / 档位）。</summary>
        public bool FullReport;

        /// <summary>
        /// 闲聊回复的目标字数上限（0 = 不按这个收，数据/请求仍然要让长度闸门管）。
        /// 他发得越短，这个数越小；避免「hello」也回一段完整小作文。
        /// </summary>
        public int MirrorMax;

        /// <summary>给示例库检索用的标签（intent / emotion / want / short / no-advice…）。</summary>
        public List<string> Tags = new();

        /// <summary>一句话场景卡，直接拼进 system。</summary>
        public string Card = "";

        public string IntentTag => Intent.ToString().ToLowerInvariant();

        public static SwaetDialogueState From(string? text, bool inGameplay = false)
        {
            var s = new SwaetDialogueState();
            string t = (text ?? "").Trim();

            if (t.Length == 0)
            {
                s.Intent = DialogueIntent.Casual;
                s.Card = "他没说话。别主动找话题，等他。";
                s.Tags.Add("casual");
                return s;
            }

            // 顺序有讲究：先认“纠正”，再认“晚安 / 打招呼”，
            // 否则「你记错了，晚安」会被当成普通道别。
            if (HasAny(t, "你记错", "你记反", "不是这个意思", "不是这样", "不是啊", "你说错", "你搞错",
                       "我说的是", "你又来", "别瞎说", "我没说过"))
                s.Intent = DialogueIntent.Correction;
            else if (HasAny(t, "晚安", "我睡了", "去睡了", "困死了", "先睡了", "睡觉了"))
                s.Intent = DialogueIntent.Goodnight;
            else if (IsGreeting(t))
                s.Intent = DialogueIntent.Greeting;
            else if (IsComfort(t))
                s.Intent = DialogueIntent.Comfort;
            else if (IsConfused(t))
                s.Intent = DialogueIntent.Confused;
            else if (IsBanter(t))
                s.Intent = DialogueIntent.Banter;
            else if (IsBragging(t))
                s.Intent = DialogueIntent.Bragging;
            else if (IsDataQuestion(t))
                s.Intent = DialogueIntent.Data;
            else if (IsRequest(t))
                s.Intent = DialogueIntent.Request;
            else if (IsComplaint(t))
                s.Intent = DialogueIntent.Complaint;
            else
                s.Intent = DialogueIntent.Casual;

            s.FullReport = s.Intent == DialogueIntent.Data && SwaetRemarkGate.AsksForFullReport(t);

            s.MirrorMax = s.Intent switch
            {
                DialogueIntent.Data or DialogueIntent.Request => 0,
                // ★ 2026-11-21（用户：聊天弱）：日常上限从 14/18 放到 20/30。
                //   以前「嗯」之后的回复会被 FitShort 硬切在 24 字左右，人味还没铺开就没了。
                DialogueIntent.Greeting or DialogueIntent.Goodnight
                    or DialogueIntent.Correction or DialogueIntent.Banter => 20,
                DialogueIntent.Comfort or DialogueIntent.Complaint => 30,
                DialogueIntent.Confused => 34,
                _ => 30,
            };

            if (s.MirrorMax > 0 && t.Length > 24)
                s.MirrorMax += 8;

            s.Emotion = EmotionOf(t);
            s.Want = WantOf(s.Intent);
            s.Short = t.Length <= 4
                      || s.Intent is DialogueIntent.Greeting or DialogueIntent.Goodnight
                          or DialogueIntent.Correction or DialogueIntent.Banter;

            s.Tags.Add(s.IntentTag);
            s.Tags.Add(EmotionTag(s.Emotion));
            s.Tags.Add(WantTag(s.Want));

            if (s.Short)
                s.Tags.Add("short");

            if (s.Intent is DialogueIntent.Comfort or DialogueIntent.Casual or DialogueIntent.Confused)
            {
                s.Tags.Add("no-advice");
                s.Tags.Add("no-game");
            }

            if (s.Intent == DialogueIntent.Comfort)
                s.Tags.Add("listen");

            if (s.Intent == DialogueIntent.Data)
                s.Tags.Add("answer-first");

            if (inGameplay)
                s.Tags.Add("in-game");

            s.Card = BuildCard(s);
            return s;
        }

        public string LogLine() => $"{IntentTag}/{Emotion}/{Want}" + (Short ? "/short" : "");

        private static string BuildCard(SwaetDialogueState s)
        {
            string body = s.Intent switch
            {
                DialogueIntent.Comfort =>
                    "他是在倾诉，不是求建议。先站他这边，第一句可以直接骂对方 / 心疼他；别问打图、别分析对错、别劝大度、别列建议。回一两句就够。",
                DialogueIntent.Banter =>
                    "他在开玩笑 / 吐槽，不是在问事。先接住这个梗，可以跟着爆一句粗或追问细节；别一本正经解释，也别扯回打图。",
                DialogueIntent.Correction =>
                    "他在纠正你。先认，再改；别狡辩、别反问、别解释一大堆。一句就够。",
                DialogueIntent.Confused =>
                    "他没听懂 / 在追问你上一句。用更简单的话解释你上一句里的意思，"
                    + "别引入新词，别编出处 / 作者 / 影视作品，也别扯到当前图 / 歌；一两句就够。",
                DialogueIntent.Data when s.FullReport =>
                    "他在问整图的难度 / 段位。先按上下文把该报的项报全，别漏；用一两句话说清，别背表、别列报告腔。",
                DialogueIntent.Data =>
                    "他在问游戏里的数据。先把答案说清楚，再最多加一句和这件事有关的情绪；别列报告、别背表。",
                DialogueIntent.Request =>
                    "他在让你做事。先答应 / 拒绝清楚，再补一句；别装没听见、别绕。",
                DialogueIntent.Greeting =>
                    "他只是在打招呼。接住就好，一句；**别提前面聊过的歌 / 图 / 搜索 / 任何旧话题**，"
                    + "也别追问、别扯游戏。",
                DialogueIntent.Goodnight =>
                    "他要睡了。先道别，别把刚才的话题拖回来。一句。",
                DialogueIntent.Bragging =>
                    "他在分享好消息。先替他高兴，**用你自己的话具体夸一句他做到的那件事**（别套现成短语），别泼冷水、别转去讲数据。",
                DialogueIntent.Complaint =>
                    "他在抱怨这局 / 这张图。先接住情绪，可以跟着骂这图一句，别急着教他怎么打。一两句。",
                _ =>
                    "他在随口聊天。先接他这一句，可以只回半句；别每句都拐回游戏，也别每句都追问。",
            };

            return "【这一句的场合（先看这个，再看人设）】\n" + body;
        }

        private static string EmotionOf(string t)
        {
            if (HasAny(t, "烦死", "气死", "气炸", "傻逼", "有病", "滚", "服了", "无语"))
                return "烦";

            if (HasAny(t, "难受", "想哭", "委屈", "崩了", "撑不住", "压力", "被骂", "老板骂", "老师骂", "骂我",
                       "心情不好", "倒霉", "累", "道歉"))
                return "低";

            if (HasAny(t, "紧张", "慌", "害怕", "焦虑", "睡不着"))
                return "慌";

            if (HasAny(t, "困", "熬夜", "失眠", "想睡"))
                return "困";

            if (HasAny(t, "哈哈", "开心", "好耶", "爽", "过了", "全连", "新纪录", "牛"))
                return "开心";

            return "平静";
        }

        private static string WantOf(DialogueIntent intent) => intent switch
        {
            DialogueIntent.Comfort => "被听见",
            DialogueIntent.Data or DialogueIntent.Request => "答案",
            DialogueIntent.Correction => "你改",
            DialogueIntent.Confused => "解释",
            DialogueIntent.Banter => "陪着贫",
            DialogueIntent.Greeting or DialogueIntent.Goodnight => "打个招呼",
            DialogueIntent.Bragging => "被夸一句",
            DialogueIntent.Complaint => "被听见",
            _ => "陪伴",
        };

        private static string EmotionTag(string emotion) => emotion switch
        {
            "低" => "low",
            "烦" => "angry",
            "慌" => "anxious",
            "困" => "tired",
            "开心" => "happy",
            _ => "neutral",
        };

        private static string WantTag(string want) => want switch
        {
            "被听见" => "listen",
            "答案" => "answer",
            "你改" => "fix",
            "解释" => "explain",
            "陪着贫" => "company",
            "打个招呼" => "greet",
            "被夸一句" => "praise",
            _ => "company",
        };

        private static bool IsGreeting(string t) =>
            t is "早" or "早安" or "早上好" or "晚上好" or "中午好" or "在吗" or "在不在" or "我回来了"
            || t.StartsWith("早，", StringComparison.Ordinal)
            || t.StartsWith("早 ", StringComparison.Ordinal);

        private static bool IsComfort(string t) =>
            HasAny(t, "难受", "想哭", "委屈", "撑不住", "压力", "被骂", "老板骂", "老师骂", "骂我",
                   "心情不好", "倒霉", "好累", "累死", "烦", "崩了", "失眠", "焦虑", "害怕", "紧张",
                   "道歉", "被欺负", "欺负我", "针对我");

        private static bool IsConfused(string t) =>
            t is "?" or "？" or "??" or "？？" or "没听懂" or "听不懂" or "啥" or "啊？"
            || HasAny(t, "这句话", "那句", "什么意思", "啥意思", "你刚才说", "你刚说",
                      "上一句", "什么鬼", "啥玩意", "没听懂", "听不懂");

        private static bool IsBanter(string t) =>
            t is "草" or "？" or "?" or "乐" or "笑死" or "绷不住" or "服了" or "6" or "666"
            || t.StartsWith("草", StringComparison.Ordinal)
            || t.StartsWith("哈哈", StringComparison.Ordinal)
            || t.StartsWith("笑死", StringComparison.Ordinal)
            || t.StartsWith("妈的", StringComparison.Ordinal)
            || t.StartsWith("卧槽", StringComparison.Ordinal)
            || HasAny(t, "看见一个人", "遇到一个人", "听说", "离谱", "逆天", "社会实验");

        private static bool IsBragging(string t) =>
            HasAny(t, "我过了", "终于过了", "我全连", "全连了", "新纪录", "破纪录", "收了", "fc了");

        private static bool IsDataQuestion(string t) =>
            SwaetRemarkGate.AsksForFullReport(t)
            || SwaetRemarkGate.AsksForDifficulty(t)
            || SwaetRemarkGate.AsksAboutSegments(t)
            || SwaetRemarkGate.AsksForStar(t)
            || SwaetRemarkGate.AsksJudgement(t)
            || t.Contains("难吗", StringComparison.Ordinal)
            || t.Contains("难不难", StringComparison.Ordinal)
            || t.Contains("难打吗", StringComparison.Ordinal)
            || t.Contains("多难", StringComparison.Ordinal);

        private static bool IsRequest(string t) =>
            HasAny(t, "帮我", "给我", "推荐", "搜一下", "查一下", "找一张", "换一张", "教我");

        private static bool IsComplaint(string t) =>
            HasAny(t, "又断", "好烦", "手感好差", "打不动", "卡", "延迟", "手冷", "这图好", "怎么又");

        private static bool HasAny(string t, params string[] words)
        {
            foreach (string w in words)
            {
                if (t.Contains(w, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }
    }
}
