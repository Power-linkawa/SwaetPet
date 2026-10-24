using System;
using System.Collections.Generic;

namespace SwaetPet
{
    /// <summary>
    /// 从桌面版 <c>D:\pl桌宠\本地\oc.py</c> 移植的「摸摸头」台词池。
    ///
    /// 原版逻辑（oc.py）：
    ///   • <c>HEADPAT_FAVOR_REQUIRE = 500</c> —— 好感度不够时只能被冷淡拒绝，白摸；
    ///   • 够 500 之后：好感 +15、切到害羞立绘、从 <c>HEADPAT_POOL</c> 里按好感阶段抽一句；
    ///   • 拒绝语单独一套 <c>HEADPAT_REFUSE_LINES</c>（且只覆盖 hate/cold/curio/care 四档）。
    ///
    /// 分档键和 <see cref="Persona.TierOf"/> 一致：hate / cold / fam / curio / care /
    /// close / like / love / pass / cling。
    /// </summary>
    public static class SwaetHeadPat
    {
        /// <summary>摸头需要的好感度（和 oc.py 一致）。</summary>
        public const int FavorRequired = 500;

        /// <summary>摸一次加多少好感（和 oc.py 一致）。</summary>
        public const int FavorGain = 15;

        /// <summary>害羞立绘持续多久（毫秒）。</summary>
        public const double ShyDurationMs = 2200;

        /// <summary>好感度不够时的拒绝语（oc.py 只写了这四档，其余回落到 cold）。</summary>
        private static readonly Dictionary<string, string[]> refuse = new()
        {
            ["hate"] = new[] { "喂！谁准你碰我头了！", "（拍开你的手）滚开啦！", "别碰我，恶心。", "再摸一下试试？" },
            ["cold"] = new[] { "（躲开）不要碰我。", "哼，我跟你不熟。", "手拿开。", "别以为这样就能讨好我。" },
            ["curio"] = new[] { "唔……你、你别摸啦。", "（往后仰）这样很奇怪啊。", "哼，我可没允许你摸。", "再摸我就生气了哦。" },
            ["care"] = new[] { "唔……现在还不行啦。", "（脸红）你、你别乱摸。", "哼，我可没有默认你可以摸我头。", "再等一等吧……" },
        };

        /// <summary>够好感度之后的反应（按阶段，和 oc.py 的 HEADPAT_POOL 一致）。</summary>
        private static readonly Dictionary<string, string[]> pool = new()
        {
            ["hate"] = new[] { "喂！谁让你摸我头了！", "（躲开）不要碰我！", "哼，你是想找死吗。", "手拿开，我跟你不熟。", "（瞪你一眼）再摸一下试试。", "别碰我，恶心死了。" },
            ["cold"] = new[] { "喂！谁让你摸我头了！", "（躲开）不要碰我。", "哼，你是想找死吗。", "手拿开，我跟你不熟。", "（瞪你一眼）再摸一下试试。", "别以为这样就能讨好我。" },
            ["fam"] = new[] { "唔……才、才不是喜欢被摸头呢！", "哼，看在你诚意的份上，勉强原谅你。", "（小声）……再来一次也不是不行。", "别得寸进尺啊笨蛋！", "摸头会变笨的，你不知道吗！", "（偷偷蹭了一下你的手）……什么都没有！" },
            ["curio"] = new[] { "唔……你、你别摸啦。", "（脑袋往后仰）这样很奇怪啊。", "哼，我才不是那种随便被摸头就会开心的人。", "（小声）……手感怎么样啊。", "再摸一下下……也、也不是不行。", "喂，我、我头发很好摸吗？" },
            ["care"] = new[] { "（脸红）你、你手法挺熟练的嘛……", "喂，你别以为我默认了啊。", "（悄悄把头靠过去）……就一下。", "唔……你手好暖啊。", "（小声）……下次也可以。", "哼，只有你能这样而已。" },
            ["close"] = new[] { "唔……好吧，就这一次。", "（眯起眼睛）……嗯……还、还不错。", "哼，看在你平时对我还行的份上。", "（靠在你手上）……再一会儿。", "（小声）……其实不讨厌。", "（轻轻蹭了蹭）……唔。" },
            ["like"] = new[] { "（眯起眼睛蹭了蹭你的手）……唔。", "（小声）……再摸一会儿也可以。", "（脸红红的）……你这个笨蛋。", "唔……你摸头的时候，我、我心跳好快。", "（靠在你手上）……别拿开嘛。", "嗯……好舒服啊，再来一次。" },
            ["love"] = new[] { "（眯着眼）……今天也辛苦了，主人。", "（轻轻靠在你手心）……就这样待一会儿。", "唔……你摸头的时候，我什么都不想思考了。", "（小声）……只有对你才这样哦。", "（脸红）……别、别太用力啦。", "（轻声）……喜欢你……才不是呢！" },
            ["pass"] = new[] { "（闭着眼享受）……唔，你的手好暖。", "（笑得很甜）……最喜欢这样了。", "（靠在你手上）……不要停。", "唔……这样一直下去就好了。", "（轻声）……我真的好喜欢你。", "（脸红）……摸头什么的，最喜欢了。" },
            ["cling"] = new[] { "（抱住你的手）……不许走。", "（把脸埋进你手心）……就一会儿。", "（小声）……今天也留下来陪我好不好。", "唔……你不在的时候，我会想你的。", "（脸红红的）……真的、真的喜欢。", "（轻轻蹭了蹭）……主人。" },
        };

        private static readonly Random rng = new();

        /// <summary>好感度不够时的拒绝语。</summary>
        public static string RefuseLine(int favor)
        {
            string tier = Persona.TierOf(favor);

            if (!refuse.TryGetValue(tier, out var lines))
                lines = refuse["cold"];

            return lines[rng.Next(lines.Length)];
        }

        /// <summary>够好感度之后的反应。</summary>
        public static string HappyLine(int favor)
        {
            string tier = Persona.TierOf(favor);

            if (!pool.TryGetValue(tier, out var lines))
                lines = pool["fam"];

            return lines[rng.Next(lines.Length)];
        }
    }
}
