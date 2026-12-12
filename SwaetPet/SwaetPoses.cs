using System;
using System.Collections.Generic;

namespace SwaetPet
{
    /// <summary>
    /// 一套**站姿**（不是装扮）。用户 2026-12-12 第 1 条：
    /// 「立绘只做站姿的，可以做叉腰、叉腿等姿势，调整表情符合姿势」；
    /// 第 2 轮又明确：不要程序变形，要用生图把身体画协调；
    /// 某些表情不符合这个姿势的情绪时，直接切回常态站姿，**这个姿势的表情可以不用画**。
    ///
    /// 约定：
    ///   • 每个姿势只画自己适合的表情；不支持的走 <see cref="Supports"/> → 回默认 hip。
    ///   • 同一姿势内，表情是用「只换五官」合成到同一副身体上的，切表情时身体不动。
    ///   • 2048×2048 RGBA、透明底；白边 / 手肘内侧白洞在 <c>工具/立绘抠图.py</c>、
    ///     <c>工具/清理白洞.py</c> 里清掉。
    ///   • 只做站姿：不做坐姿 / 躺姿 / 趴桌。
    /// </summary>
    public sealed class SwaetPose
    {
        public string Id { get; }

        /// <summary>两字中文名（日志 / 设置用）。</summary>
        public string Name { get; }

        /// <summary>给模型的一句话（她知道自己现在是什么站姿）。</summary>
        public string Description { get; }

        public SwaetPose(string id, string name, string description)
        {
            Id = id;
            Name = name;
            Description = description;
        }
    }

    public static class SwaetPoses
    {
        /// <summary>默认：一手叉腰、一手垂在身侧（原来的 11 张原图）。</summary>
        public const string Hip = "hip";

        /// <summary>得意叉腰：双手叉腰、身体微前倾、一条腿承重、另一条腿脚尖点地。</summary>
        public const string Proud = "proud";

        /// <summary>装乖背手：双手背在身后、身体前倾、歪头、膝盖并拢、脚尖内扣。</summary>
        public const string Coy = "coy";

        private static readonly SwaetPose[] all =
        {
            new(Hip, "叉腰", "一只手叉着腰，另一只手垂在身侧，站得很直"),
            new(Proud, "得意", "双手叉腰、身体微微前倾、下巴抬着，一条腿站直、另一条腿脚尖点地"),
            new(Coy, "装乖", "双手背在身后、身体前倾、头歪着，膝盖并拢、一只脚尖向内扣"),
        };

        /// <summary>每个姿势**画了**哪些状态。没画的不要硬套，切回默认。</summary>
        private static readonly Dictionary<string, HashSet<string>> states = new()
        {
            [Hip] = new HashSet<string>(StringComparer.Ordinal)
            {
                "stand", "talk", "shy", "angry", "sad", "laugh", "shock",
                "sleep", "watching", "grabbed",
            },
            [Proud] = new HashSet<string>(StringComparer.Ordinal)
            {
                "stand", "talk", "angry", "laugh", "shock",
            },
            [Coy] = new HashSet<string>(StringComparer.Ordinal)
            {
                "stand", "talk", "shy", "laugh",
            },
        };

        public static IReadOnlyList<SwaetPose> All => all;

        public static SwaetPose Get(string? id)
        {
            foreach (var pose in all)
            {
                if (pose.Id == id)
                    return pose;
            }

            return all[0];
        }

        public static bool IsKnown(string? id)
        {
            foreach (var pose in all)
            {
                if (pose.Id == id)
                    return true;
            }

            return false;
        }

        /// <summary>这个姿势有没有这张表情图（只认画过的状态）。</summary>
        public static bool Supports(string? poseId, string state)
        {
            string normalized = Normalize(state);

            return states.TryGetValue(poseId ?? Hip, out var set) && set.Contains(normalized);
        }

        /// <summary>逻辑状态 → 嵌入资源名；没画的状态退回默认姿势，避免整只身体跳一下。</summary>
        public static string Resolve(string? poseId, string state)
        {
            string normalized = Normalize(state);
            string pose = IsKnown(poseId) ? poseId! : Hip;

            if (pose != Hip && Supports(pose, normalized))
                return "pl" + pose + "_" + normalized;

            return HipResolve(normalized);
        }

        /// <summary>把 "plstand" / "stand" / "talk" 统一成短状态名。</summary>
        public static string Normalize(string state)
        {
            return state switch
            {
                "plstand" => "stand",
                "plstand_talk" => "talk",
                "plshy" => "shy",
                "plangry" => "angry",
                "plsad" => "sad",
                "pllaugh" => "laugh",
                "plshock" => "shock",
                "plsleep" => "sleep",
                "plwatching" => "watching",
                "plgrabbed" => "grabbed",
                _ => state,
            };
        }

        private static string HipResolve(string normalized)
        {
            return normalized switch
            {
                "talk" => "plstand_talk",
                "sleep" => "plsleep",
                "sleepy" => "plsleep",
                "stand" => "plstand",
                "watching" => "plwatching",
                "grabbed" => "plgrabbed",
                _ => "pl" + normalized,
            };
        }

        /// <summary>
        /// 某个表情最适合哪个姿势；返回 null = 保持当前姿势。
        /// 这是「表情不符合姿势就切回常态」的落点：
        ///   • 害羞 / 偷笑 → 装乖背手；
        ///   • 生气 / 惊讶 / 大笑 → 得意叉腰；
        ///   • 难过 / 睡觉 / 被抓 / 扒边 → 默认叉腰。
        /// </summary>
        public static string? PickForEmotion(string? emotion)
        {
            return emotion switch
            {
                "shy" => Coy,
                "angry" => Proud,
                "shock" => Proud,
                "laugh" => Proud,
                "sad" => Hip,
                "sleep" => Hip,
                "grabbed" => Hip,
                "watching" => Hip,
                _ => null,
            };
        }

        /// <summary>
        /// 闲着的时候该不该换个站姿：让身体也跟着心情走。
        /// 返回空串 = 这次不换。
        /// </summary>
        public static string PickForMood(double happy, double shy, double annoyed, double down, double tired, double worried, double eager)
        {
            // 装乖：害羞 / 亲近，但别在明显生气时装乖
            if (shy >= 0.45 || (eager >= 0.55 && happy < 0.5))
                return Coy;

            // 得意：不悦 / 开心 / 亲近到有点飘
            if (annoyed >= 0.45 || happy >= 0.55 || eager >= 0.55)
                return Proud;

            // 低落 / 累 / 担心：收回默认的站直
            if (down >= 0.40 || tired >= 0.45 || worried >= 0.45)
                return Hip;

            return "";
        }

        /// <summary>
        /// 心情没有明显偏向、或偏向的正好是当前姿势时，按「叉腰 → 得意 → 装乖」轮换。
        ///
        /// 用户 2026-12-12：「让她的三个姿势都能出现，现在只有一个姿势」——
        /// 只看心情的话，心情长期停在害羞 / 平静就会一直卡在同一个姿势；
        /// 这里给一个确定的轮换顺序，保证三套身体都会轮到（不是随机到同一套）。
        /// </summary>
        public static string NextInCycle(string? current)
        {
            int index = 0;

            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Id == current)
                {
                    index = i;
                    break;
                }
            }

            return all[(index + 1) % all.Length].Id;
        }

        /// <summary>
        /// 闲着时最终选哪套：心情有偏向就用心情那套（但不能和「当前」「上一套」重复），
        /// 否则按轮换走；轮换撞到上一套时再跳一格，避免在两套之间来回弹。
        ///
        /// 这样即使心情长期卡在害羞（每次都返回装乖），也会出现
        /// 装乖 → 得意 → 装乖 → 叉腰 → 得意 …，三套都能轮到。
        /// </summary>
        public static string PickForIdle(string? current, string? previous, string? moodPick)
        {
            if (IsKnown(moodPick) && moodPick != current && moodPick != previous)
                return moodPick!;

            string next = NextInCycle(current);

            if (next == previous)
                next = NextInCycle(next);

            return next;
        }
    }
}
