using System;
using System.Globalization;

namespace SwaetPet
{
    /// <summary>
    /// 同一局结算只评一次。
    ///
    /// ⚠️ 2026-10-24 20:30 真机实证：从结算界面按返回时，osu! 会短暂恢复**被挂起的同一个
    /// Player**（日志 <c>exit from SoloResultsScreen</c> → <c>resume to SoloPlayer#277</c>），
    /// 插件把它当成新的一局 attach；Player 随后退出，又生成了一份 finish 快照。
    /// 第二份快照的「最高连击」还是打图过程中的当前连击（162，而不是结算的 695），
    /// 但总分 / 准度 / miss / 评级和第一份完全一样 —— 所以同一局被评了两遍。
    ///
    /// 指纹**故意不包含连击**：第二份的连击一定是过程值，包含它反而挡不住。
    /// 只在一分半内挡重复，避免误伤"同一张图真的又打了一次"。
    /// </summary>
    public static class SwaetFinishGuard
    {
        /// <summary>重复结算的判定窗口（毫秒）。</summary>
        public const int WindowMs = 90_000;

        /// <summary>
        /// 一局结算的指纹：歌 + 难度 + 键位 + 总分 + 准度 + miss + 评级。
        /// 不是 finish / 没有歌名就返回空串（不参与去重）。
        /// </summary>
        public static string Key(SwaetScene scene)
        {
            if (scene == null || scene.Type != "finish" || string.IsNullOrWhiteSpace(scene.Song))
                return "";

            return string.Join("\u001f",
                scene.Song.Trim(),
                scene.Difficulty.Trim(),
                scene.Mode.Trim(),
                scene.Score.ToString(CultureInfo.InvariantCulture),
                scene.Acc.ToString("F2", CultureInfo.InvariantCulture),
                scene.Miss.ToString(CultureInfo.InvariantCulture),
                scene.Rank.Trim());
        }

        /// <summary>同一个指纹、且在窗口内 → 这条是重复的，不说。</summary>
        public static bool ShouldSkip(string key, string lastKey, long lastAt, long now)
        {
            if (string.IsNullOrEmpty(key) || key != lastKey)
                return false;

            long elapsed = now - lastAt;
            return elapsed >= 0 && elapsed < WindowMs;
        }
    }
}
