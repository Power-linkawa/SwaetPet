using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SwaetPet
{
    /// <summary>
    /// 身体部位 + 摸摸判定区。
    ///
    /// 坐标是立绘贴图内的归一化坐标（0~1，左上角原点）。
    /// 立绘是 2048 正方形、角色只占中间约 1/4 宽，所以 x 基本落在 0.35~0.65。
    /// </summary>
    public sealed class SwaetPetZone
    {
        public string Id { get; }
        public string Name { get; }
        public int FavorRequired { get; }
        public int FavorGain { get; }

        /// <summary>要蹭够“立绘高度 × 这个比例”才判定一次。</summary>
        public double ThresholdRatio { get; }

        /// <summary>判定后切换的表情。</summary>
        public string Emotion { get; }

        public SwaetPetZone(string id, string name, int favorRequired, int favorGain,
                            double thresholdRatio, string emotion)
        {
            Id = id;
            Name = name;
            FavorRequired = favorRequired;
            FavorGain = favorGain;
            ThresholdRatio = thresholdRatio;
            Emotion = emotion;
        }
    }

    /// <summary>
    /// 身体部位识别 + 被摸时的台词。
    ///
    /// 用户要求（2026-11-15）：
    ///   • 各个身体部位被摸时都有对话；
    ///   • **不要固定对话** → 这里用“开头 + 部位反应 + 收尾”的组合，再按好感/时间/装扮过滤，
    ///     同一部位有几百种组合，并且会避开最近说过的几句；
    ///   • 抚摸触发阈值调高，防止鼠标划过就误触（阈值 + 反向次数 + 最短时长 + 冷却，见 PetOverlay）。
    /// </summary>
    public static class SwaetPetting
    {
        // ------------------------------------------------------------------
        // 判定区
        // ------------------------------------------------------------------

        private static readonly SwaetPetZone[] zones =
        {
            // 顺序 = 优先级：小的、敏感的部位先判，避免被大区域吃掉。
            new("cheek", "脸", 560, 8, 0.34, "shy"),
            new("hand", "手", 620, 6, 0.26, "shy"),
            new("head", "头", 500, 15, 0.72, "shy"),
            new("shoulder", "肩膀", 520, 5, 0.37, "shy"),
            new("arm", "手臂", 500, 4, 0.34, "shy"),
            new("waist", "腰", 700, 10, 0.48, "shy"),
            new("thigh", "大腿", 780, 12, 0.40, "shy"),
            new("foot", "脚", 850, 8, 0.28, "shy"),
            new("leg", "小腿", 650, 6, 0.37, "shy"),
        };

        public static IReadOnlyList<SwaetPetZone> Zones => zones;

        public static SwaetPetZone? Get(string? id)
            => zones.FirstOrDefault(z => z.Id == id);

        /// <summary>按中文部位名找（记忆里的 <see cref="SwaetScene.Part"/> 存的是「肩膀」这种）。</summary>
        public static SwaetPetZone? FindByName(string? name)
            => zones.FirstOrDefault(z => z.Name == name);

        /// <summary>
        /// 归一化坐标 → 部位。没有命中返回 null。
        ///
        /// ⚠️ 判定区按 2048 贴图的归一化坐标写；每个**站姿**的身体比例不同，
        /// 所以 hip / proud / coy 各有一套坐标。改图后必须重新对一遍。
        /// </summary>
        public static SwaetPetZone? HitTest(double u, double v, string? poseId = null)
        {
            if (u < 0 || u > 1 || v < 0 || v > 1)
                return null;

            return poseId switch
            {
                SwaetPoses.Proud => HitProud(u, v),
                SwaetPoses.Coy => HitCoy(u, v),
                _ => HitHip(u, v),
            };
        }

        private static SwaetPetZone? HitHip(double u, double v)
        {
            // 脸：两颊（在头部之前判）
            if ((Ellipse(u, v, 0.445, 0.225, 0.075, 0.070)
                 || Ellipse(u, v, 0.555, 0.225, 0.075, 0.070))
                && v > 0.16)
                return Get("cheek");

            // 手：左右各一块（在腰/腿之前判）
            if (Ellipse(u, v, 0.385, 0.475, 0.065, 0.055)
                || Ellipse(u, v, 0.615, 0.485, 0.065, 0.055))
                return Get("hand");

            // 头：整颗脑袋（含头发）
            if (Ellipse(u, v, 0.500, 0.165, 0.150, 0.140))
                return Get("head");

            // 肩膀
            if (u >= 0.365 && u <= 0.635 && v >= 0.265 && v < 0.325)
                return Get("shoulder");

            // 手臂
            if (((u >= 0.335 && u < 0.415) || (u > 0.585 && u <= 0.665))
                && v >= 0.305 && v < 0.455)
                return Get("arm");

            // 腰
            if (u >= 0.405 && u <= 0.595 && v >= 0.455 && v < 0.535)
                return Get("waist");

            // 大腿
            if (u >= 0.395 && u <= 0.605 && v >= 0.555 && v < 0.660)
                return Get("thigh");

            // 脚（在腿之前判）
            if (u >= 0.395 && u <= 0.605 && v >= 0.855 && v <= 0.955)
                return Get("foot");

            // 小腿
            if (u >= 0.395 && u <= 0.605 && v >= 0.660 && v < 0.865)
                return Get("leg");

            return null;
        }

        /// <summary>
        /// 得意叉腰：双手在腰侧、腿略分开。坐标来自 `plproud_stand.png` 的 alpha 边界。
        /// </summary>
        private static SwaetPetZone? HitProud(double u, double v)
        {
            if ((Ellipse(u, v, 0.455, 0.185, 0.050, 0.045)
                 || Ellipse(u, v, 0.545, 0.185, 0.050, 0.045))
                && v > 0.13)
                return Get("cheek");

            // 手：叉在腰侧的两只小手（在腰之前判）
            if (Ellipse(u, v, 0.420, 0.450, 0.038, 0.045)
                || Ellipse(u, v, 0.582, 0.455, 0.038, 0.045))
                return Get("hand");

            if (Ellipse(u, v, 0.500, 0.150, 0.105, 0.105))
                return Get("head");

            if (u >= 0.360 && u <= 0.640 && v >= 0.250 && v < 0.315)
                return Get("shoulder");

            if (((u >= 0.315 && u < 0.405) || (u > 0.595 && u <= 0.685))
                && v >= 0.300 && v < 0.440)
                return Get("arm");

            if (u >= 0.385 && u <= 0.615 && v >= 0.365 && v < 0.445)
                return Get("waist");

            if (Band(u, 0.380, 0.495) || Band(u, 0.510, 0.625))
            {
                if (v >= 0.470 && v < 0.585)
                    return Get("thigh");
            }

            if (v >= 0.845 && v <= 0.935)
            {
                if (Band(u, 0.355, 0.455) || Band(u, 0.545, 0.650))
                    return Get("foot");
            }

            if (v >= 0.585 && v < 0.850)
            {
                if (Band(u, 0.365, 0.465) || Band(u, 0.535, 0.640))
                    return Get("leg");
            }

            return null;
        }

        /// <summary>
        /// 装乖背手：双手在身后看不见，所以手部不判；身体窄、腿并着。
        /// 坐标来自 `plcoy_stand.png`。
        /// </summary>
        private static SwaetPetZone? HitCoy(double u, double v)
        {
            if ((Ellipse(u, v, 0.462, 0.190, 0.048, 0.043)
                 || Ellipse(u, v, 0.538, 0.190, 0.048, 0.043))
                && v > 0.13)
                return Get("cheek");

            // 手在背后，前面看不到 —— 不判，避免摸到空气
            if (Ellipse(u, v, 0.500, 0.150, 0.100, 0.100))
                return Get("head");

            if (u >= 0.405 && u <= 0.595 && v >= 0.245 && v < 0.315)
                return Get("shoulder");

            // 只剩袖子在身侧露出一点点
            if (((u >= 0.385 && u < 0.430) || (u > 0.570 && u <= 0.615))
                && v >= 0.300 && v < 0.430)
                return Get("arm");

            if (u >= 0.410 && u <= 0.590 && v >= 0.330 && v < 0.425)
                return Get("waist");

            if (u >= 0.425 && u <= 0.575 && v >= 0.425 && v < 0.525)
                return Get("thigh");

            if (v >= 0.845 && v <= 0.935)
            {
                if (Band(u, 0.435, 0.500) || Band(u, 0.500, 0.565))
                    return Get("foot");
            }

            if (u >= 0.430 && u <= 0.570 && v >= 0.525 && v < 0.850)
                return Get("leg");

            return null;
        }

        private static bool Band(double value, double min, double max) => value >= min && value <= max;


        private static bool Ellipse(double u, double v, double cx, double cy, double rx, double ry)
        {
            double dx = (u - cx) / rx;
            double dy = (v - cy) / ry;
            return dx * dx + dy * dy <= 1.0;
        }

        // ------------------------------------------------------------------
        // 台词素材
        // ------------------------------------------------------------------

        private static readonly string[] openers =
        {
            "唔……", "喂……", "（小声）", "（脸一红）", "笨蛋……",
            "别、别突然……", "（缩了一下）", "你手好暖……", "（愣了一下）",
        };

        private static readonly string[] tails =
        {
            "……就一下。", "……别得寸进尺。", "……我没有不喜欢。", "……不许告诉别人。",
            "……你再这样我要生气了。", "……哼。", "……轻一点。", "……这样可以吗。",
        };

        private static readonly Dictionary<string, string[]> happy = new()
        {
            ["head"] = new[]
            {
                "摸头就摸头，别把我头发揉乱了啦", "（眯起眼睛）……你那手法还挺熟练的",
                "哼，今天心情好，才让你多摸两下", "（悄悄把头往你手心蹭了蹭）",
                "摸头会变笨的……不过是你摸的话，算了", "（小声）……再摸一会儿也不是不行",
                "喂，你该不会对谁都这么摸吧", "（耳朵有点热）……别停",
                "你是不是把我当小猫了", "（闭眼享受）……唔，还行吧",
            },
            ["cheek"] = new[]
            {
                "别捏我脸啦，会变形的", "（鼓起腮帮子）……你手指好凉",
                "脸、脸有什么好摸的", "（被捏了一下）唔……你故意的吧",
                "再捏我就咬你了哦", "（脸红）……别碰那里啦",
                "你是不是觉得我脸很软", "（小声）……只准碰一下",
            },
            ["shoulder"] = new[]
            {
                "肩膀……你按得还挺舒服的", "（缩了缩肩）有点痒啦",
                "别从后面突然碰我", "唔……那里酸酸的",
                "（放松下来）……就一会儿", "你手劲别那么大",
            },
            ["arm"] = new[]
            {
                "手臂有什么好摸的", "（把胳膊往回收）……痒",
                "喂，别顺着往上摸", "（小声）……你手好暖",
                "我、我可没允许你摸这么仔细", "（轻轻拍开）……差不多得了",
            },
            ["hand"] = new[]
            {
                "手……手也牵得太自然了吧", "（手指缩了一下）……你干嘛",
                "别抠我手心啦，痒", "（小声）……你的手比我大好多",
                "牵着就牵着，别乱动", "（脸有点热）……这样很像那个吧",
            },
            ["waist"] = new[]
            {
                "腰、腰不行！", "（猛地一缩）你手往哪放呢", "别搂那么紧啦……",
                "（声音变小）……那里怕痒", "喂，被人看到怎么办", "（僵住）……你、你先松开",
            },
            ["thigh"] = new[]
            {
                "大腿……你、你胆子不小啊", "（一下子并拢腿）别碰那里", "喂！那里很敏感的……",
                "（脸红到耳根）……你故意的吧", "再摸我真的要生气了", "（小声）……只能一下",
            },
            ["leg"] = new[]
            {
                "小腿有什么好摸的", "（脚趾蜷了一下）……痒", "别顺着往上啊",
                "（低头看你）……你在干嘛", "喂，我腿很细也不用这样确认吧", "（轻轻踢了你一下）",
            },
            ["foot"] = new[]
            {
                "脚、脚不行！", "（把脚缩回去）……别闹", "喂！那里脏啦",
                "（笑得有点抖）别挠……哈哈……", "你、你变态吧", "（脸红）……快放开",
            },
        };

        private static readonly Dictionary<string, string[]> refuse = new()
        {
            ["head"] = new[] { "（躲开）别碰我头。", "手拿开，我跟你不熟。", "谁准你摸我头了。", "哼，想讨好我？没门。" },
            ["cheek"] = new[] { "别捏我脸。", "（拍开）你干嘛。", "谁让你碰了。", "手拿开啦。" },
            ["shoulder"] = new[] { "别碰我肩膀。", "（躲开）离我远点。", "我们还没熟到那份上。", "手拿开。" },
            ["arm"] = new[] { "别拉我。", "（甩开）你干嘛。", "谁准你碰了。", "松开。" },
            ["hand"] = new[] { "别碰我手。", "（抽回手）……你干嘛。", "谁要跟你牵手了。", "松开啦。" },
            ["waist"] = new[] { "腰不行。", "（猛地退开）你手往哪放。", "再碰一下试试。", "离我远点。" },
            ["thigh"] = new[] { "你、你往哪摸！", "（退开）变态。", "再碰我就喊了。", "手拿开！" },
            ["leg"] = new[] { "别碰我腿。", "（踢开）走开。", "谁准你摸了。", "离远点。" },
            ["foot"] = new[] { "脚也不行！", "（缩回脚）别碰。", "你变态吧。", "走开啦。" },
        };

        private static readonly Dictionary<string, Queue<string>> recent = new();
        private static readonly Random rng = new();

        private static string PickNoRepeat(string part, string[] pool)
        {
            if (!recent.TryGetValue(part, out var q))
                recent[part] = q = new Queue<string>();

            string pick = pool[rng.Next(pool.Length)];

            for (int i = 0; i < 4 && q.Contains(pick); i++)
                pick = pool[rng.Next(pool.Length)];

            q.Enqueue(pick);

            while (q.Count > 4)
                q.Dequeue();

            return pick;
        }

        /// <summary>
        /// 生成一句被摸的反应。accepted = 好感够、她愿意。
        /// </summary>
        public static string Line(SwaetPetZone zone, bool accepted, int favor, DateTime now, string? outfitId)
        {
            string core = accepted
                ? PickNoRepeat(zone.Id, happy.TryGetValue(zone.Id, out var h) ? h : happy["head"])
                : PickNoRepeat(zone.Id + "_no", refuse.TryGetValue(zone.Id, out var r) ? r : refuse["head"]);

            if (!accepted)
                return core;

            var sb = new StringBuilder();

            if (rng.Next(100) < 55)
                sb.Append(openers[rng.Next(openers.Length)]);

            sb.Append(core);

            if (rng.Next(100) < 42)
                sb.Append(tails[rng.Next(tails.Length)]);

            // 偶尔加一点“此刻”的上下文，避免每句都像通用台词。
            if (rng.Next(100) < 18)
            {
                string? context = null;

                if (SwaetOutfits.IsNight(now) && outfitId == SwaetOutfits.Night
                    && zone.Id is "waist" or "thigh" or "leg")
                {
                    context = "……睡衣都被你弄皱了。";
                }
                else if (outfitId == SwaetOutfits.Sailor && zone.Id is "waist" or "thigh")
                {
                    context = "……制服会乱的啦。";
                }
                else if (now.Hour >= 23 || now.Hour < 5)
                {
                    context = "……都这么晚了。";
                }

                if (context != null)
                    sb.Append(context);
            }

            string line = sb.ToString().Trim();

            // 长度兜底：太长就退回 core，避免气泡爆掉。
            return line.Length <= 52 ? line : core;
        }
    }
}
