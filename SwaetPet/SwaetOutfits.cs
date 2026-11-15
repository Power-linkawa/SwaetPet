using System;
using System.Collections.Generic;

namespace SwaetPet
{
    /// <summary>
    /// 一套立绘装扮。v0.5.41 起只保留原始立绘，其它装扮已取消。
    /// </summary>
    public sealed class SwaetOutfit
    {
        public string Id { get; }
        public string Name { get; }
        public int FavorRequired { get; }
        public string Prefix { get; }
        public string IdleState { get; }

        public SwaetOutfit(string id, string name, int favorRequired, string prefix, string idleState)
        {
            Id = id;
            Name = name;
            FavorRequired = favorRequired;
            Prefix = prefix;
            IdleState = idleState;
        }
    }

    /// <summary>
    /// 立绘规则（v0.5.42）：只保留原始站姿立绘——就是站直、双手叉腰那一套，
    /// 与 v0.5.40 的基础立绘（v0.5.38 之前一直用的原图）逐字节一致。
    /// 旧装扮 id 仍保留为常量，只为兼容旧配置文件；不会再被选中。
    /// </summary>
    public static class SwaetOutfits
    {
        public const string Auto = "auto";
        public const string Default = "default";
        public const string Night = "night";
        public const string Sailor = "sailor";
        public const string Cardigan = "cardigan";
        public const string Casual = "casual";

        private static readonly SwaetOutfit[] all =
        {
            new(Default, "原始", 0, "pl", "stand"),
        };

        public static IReadOnlyList<SwaetOutfit> All => all;

        public static SwaetOutfit Get(string? id) => all[0];

        public static bool IsUnlocked(string? id, int favor) => true;

        /// <summary>现在是不是“晚上”（保留给抚摸台词的深夜语气使用）。</summary>
        public static bool IsNight(DateTime now)
            => now.Hour >= 22 || now.Hour < 6;

        /// <summary>永远返回原始立绘。</summary>
        public static string Pick(int favor, string? overrideId, DateTime now) => Default;

        /// <summary>旧快捷键循环的兼容入口：不再换装。</summary>
        public static string Next(string? current, int favor) => Default;

        public static string DisplayName(string? id) => "原始";

        /// <summary>
        /// 把逻辑状态（stand/talk/shy/...）解析成嵌入资源名。
        /// </summary>
        public static string ResolveTexture(string? outfitId, string state)
        {
            string normalized = state switch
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
    }
}
