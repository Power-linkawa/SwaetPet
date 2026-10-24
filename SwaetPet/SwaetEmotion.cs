using System.Collections.Generic;

namespace SwaetPet
{
    /// <summary>
    /// 从「她说的话」里猜表情 —— 移植自 oc.py 的 <c>detect_emotion_from_text</c>。
    ///
    /// 为什么需要它：模型经常忘记输出 <c>[[emotion:x]]</c> 标记，
    /// 而 oc.py 会在**没有标记时**按她这句话里的关键词兜一个表情出来，
    /// 所以她在桌面版里表情切换得很自然。
    /// 我们现在补上这个兜底（标记优先，兜底只在没标记时用）。
    /// </summary>
    public static class SwaetEmotion
    {
        /// <summary>表情立绘持续时间（毫秒）—— 和 oc.py 的 EMOTION_DURATION 一致。</summary>
        public const double DurationMs = 4500;

        /// <summary>
        /// 说完一句话之后隔多久才切表情（毫秒）—— 和 oc.py 的 TALK_BEFORE_EMOTION 一致。
        /// 先让她开口，再给表情，看起来才像「说到一半表情变了」。
        /// </summary>
        public const double BeforeEmotionMs = 500;

        /// <summary>
        /// 关键词表（照抄 oc.py，再补几个 osu! 场景会说的）。
        ///
        /// ⚠️ 选词要避开**键型术语**：oc.py 的原表里有「切」，
        ///    而我们的键型词里有「切分 / 碎切 / 切法 / 中切」—— 实测她评论键型时被误判成生气。
        ///    同理「欠」「安心」这种也太容易撞上别的话，别用。
        /// </summary>
        private static readonly Dictionary<string, string[]> keywords = new()
        {
            // ★ shy 放在**最前面**：脸红/别过脸这种信号只要出现，就压过别的情绪 ——
            //   她是傲娇，被夸的时候嘴里说「真的很厉害啦」、脸上是红的（用户 2026-10-03 截图）。
            //   以前没有 shy 这一档，那句「（别过脸，耳朵有点红）……」被判成了 laugh（大笑）✗。
            ["shy"] = new[]
            {
                "脸红", "耳朵红", "耳朵有点红", "脸有点红", "别过脸", "别过头", "扭过头",
                "低下头", "低头", "小声", "害羞", "不好意思", "羞", "结巴",
                "才没有", "我才没有", "才、才", "谁、谁", "别乱说", "少胡说", "都怪你",
            },
            ["sad"] = new[]
            {
                "哭", "呜", "伤心", "难过", "失落", "委屈", "寂寞", "孤独", "呜呜", "心疼",
                "低落", "沮丧", "悲伤", "可惜", "叹气", "有点累", "算了", "……唉", "舍不得",
            },
            ["angry"] = new[]
            {
                "生气", "愤怒", "可恶", "烦死", "讨厌死", "气死", "咬牙切齿", "欠揍", "打死",
                "哼", "哼！", "烦人", "烦不烦", "过分", "别得意", "少来", "谁要", "才不是", "谁理你", "气人",
            },
            // ⚠️ 这里**只放"真的在笑"的词**：以前把「厉害 / 绝了 / 太强 / 漂亮 / 稳了」也算 laugh，
            //    结果她夸主人一句就被判成大笑（用户 2026-10-03 截图：3832 全连她该害羞，却在笑）。
            //    夸人/称赞属于「得意或害羞」，不该由 laugh 兜。
            ["laugh"] = new[]
            {
                "哈哈", "嘻嘻", "呵呵", "开心", "高兴", "笑", "噗", "嘿嘿", "笑死", "233",
                "活该", "可爱", "好玩", "乐了",
            },
            ["shock"] = new[]
            {
                "诶？", "咦？", "啊？", "哇", "震惊", "居然", "竟然", "不会吧", "天哪",
                "什么鬼", "卧槽", "吓", "不是吧", "真的假的", "真的？", "这也行", "这么多", "这么狠",
            },
        };

        /// <summary>
        /// 按她的原话猜表情；猜不出返回 null。
        ///
        /// ⚠️ 遍历顺序：**shy → laugh → shock → angry → sad**
        /// （oc.py 原本是 laugh 优先；我们加了 shy 并把它放最前 —— 傲娇的"嘴硬 + 脸红"
        ///   必须判成害羞，否则被夸的时候她会一直大笑）。
        /// </summary>
        public static string? DetectFromText(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            foreach (string emotion in new[] { "shy", "laugh", "shock", "angry", "sad" })
            {
                foreach (string keyword in keywords[emotion])
                {
                    if (text.Contains(keyword, System.StringComparison.Ordinal))
                        return emotion;
                }
            }

            return null;
        }

        /// <summary>是不是我们支持的几种表情之一。</summary>
        public static bool IsSupported(string? emotion) =>
            emotion is "sad" or "angry" or "laugh" or "shock" or "shy";

        /// <summary>
        /// 最后一道兜底：**按她给出的好感度增减猜心情**。
        ///
        /// 为什么需要：只有「标记」+「关键词」两道时，实测一整局可能一次表情都不切
        /// （模型忘了打标记、话里又正好没有关键词）。而好感度增减她**每次都会给**，
        /// 那张分档表本来就定义了心情（+6~+9 真诚夸奖、-3~-5 嫌你烦…）。
        /// ⚠️ 只在前面两道都没结论时才用。
        ///    阈值取「+4 / -2」而不是「+6 / -3」：实测一整局她能给的都在 +2~+5，
        ///    按 +6 卡的话表情基本不会出现，等于没做这个功能。
        ///
        /// ⚠️ 用户 2026-10-03 截图之后改了最后一条：**关系近（≥480）时被夸要害羞**，
        ///    不是大笑 —— 人设里写的就是「被夸会脸红结巴」（见 <see cref="Persona.StageDescription"/>）。
        /// </summary>
        public static string? FromFavorDelta(int delta, int favor = 0)
        {
            if (delta >= 4)
                return favor >= 480 ? "shy" : "laugh";

            if (delta <= -7)
                return "sad";

            if (delta <= -2)
                return "angry";

            return null;
        }
    }
}
