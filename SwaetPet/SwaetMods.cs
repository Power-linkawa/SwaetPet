using System;
using System.Collections.Generic;
using System.Linq;

namespace SwaetPet
{
    /// <summary>
    /// **这一局带了什么 mod** —— 以及它对难度算法意味着什么。
    ///
    /// 用户 2026-10-03 第 3 条：「如果加了 mod 打图，**rework 和正常评论要基于加完 mod 的地图数据**进行」。
    ///
    /// 口径**照抄计数器**（`js/app/modData.js` + `js/rework/sunnyAlgorithm.js`，2026-10-03 读的原版 JS）：
    /// ```js
    /// speedRate = lazer 的 settings.speed_change（>0 就用它）
    ///           ?? DT/NC → 1.5 ?? HT/DC → 0.75 ?? 1.0
    /// odFlag    = DA 的 settings.overall_difficulty ?? "HR" ?? "EZ" ?? null
    ///
    /// od = odFlag == null ? 谱面 OD
    ///    : odFlag == "HR" ? 6.462  + 0.715 * 谱面 OD      // ← lazer 的 HR 映射，**不是** od*1.4
    ///    : odFlag == "EZ" ? -20.761 + 2.566 * 谱面 OD
    ///    : parseFloat(odFlag)                              // DA 直接指定
    /// timeScale = 1 / speedRate
    /// ```
    ///
    /// ⚠️ 我们的 Sunny / LN 窗口移植件只吃「音符表 + OD + speedRate」，
    ///    所以这里只把 **rate + 换算后的 OD** 交给它们 —— 和计数器同一套输入。
    /// </summary>
    public readonly record struct ModContext(double SpeedRate, string? OdFlag, string Acronyms, bool Automated)
    {
        /// <summary>带了会影响计算的 mod（rate / OD）。</summary>
        public bool AffectsDifficulty =>
            HasMods || Math.Abs(SpeedRate - 1.0) > 1e-6 || !string.IsNullOrEmpty(OdFlag);

        /// <summary>带了任何 mod（除了 CL 这种不影响难度的）。</summary>
        public bool HasMods => Acronyms.Length > 0;

        /// <summary>给人看的一行，比如 `DT 1.5×` / `HR` / `NM`。</summary>
        public string Describe()
        {
            var parts = new List<string>();

            if (Acronyms.Length > 0)
                parts.Add(Acronyms);

            if (Math.Abs(SpeedRate - 1.0) > 1e-6)
                parts.Add($"×{SpeedRate:F2}");

            return parts.Count == 0 ? "NM" : string.Join(" ", parts);
        }
    }

    public static class SwaetMods
    {
        /// <summary>不影响难度计算的 mod（带不带都一样）。</summary>
        private static readonly string[] ignore_for_difficulty = { "CL", "SV2", "NF", "SD", "PF", "AT", "AP", "CN", "RX", "SO", "NR", "MG", "MU", "NS", "TL", "FL" };

        /// <summary>自动播放 / 电影模式（不是真打）。</summary>
        private static readonly string[] automated_mods = { "AP", "CN" };

        /// <summary>
        /// 从这一局的 mod 列表里读出（rate, odFlag, 缩写, 是不是自动播放）。
        ///
        /// mod 对象上的设置在 lazer 里是 <c>Bindable</c>（`ModDoubleTime.SpeedChange`、
        /// `ModDifficultyAdjust.OverallDifficulty`），所以这里用反射读属性 + 再读它的 `.Value`。
        /// </summary>
        public static ModContext Read(IEnumerable<osu.Game.Rulesets.Mods.Mod>? mods)
        {
            double speedRate = 1.0;
            double? daOd = null;
            var acronyms = new List<string>();
            bool automated = false;

            try
            {
                if (mods != null)
                {
                    foreach (var mod in mods)
                    {
                        string acronym = (GameplayWatcher.ReadMember(mod, "Acronym") as string ?? "").ToUpperInvariant();

                        if (acronym.Length == 0 || acronym == "NM")
                            continue;

                        if (!acronyms.Contains(acronym))
                            acronyms.Add(acronym);

                        if (automated_mods.Contains(acronym))
                            automated = true;

                        // lazer 的 rate mod：settings.speed_change
                        double? sc = readNumber(mod, "SpeedChange") ?? readNumber(mod, "speed_change");

                        if (sc != null && sc.Value > 0)
                            speedRate = sc.Value;

                        // DA 指定的 OD
                        double? od = readNumber(mod, "OverallDifficulty") ?? readNumber(mod, "overall_difficulty");

                        if (od != null)
                            daOd = od;
                    }
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[mod] 读 mod 设置失败（按无 mod 处理）");
            }

            // 照抄计数器：没有 speed_change 时按缩写推
            if (Math.Abs(speedRate - 1.0) < 1e-6)
            {
                if (acronyms.Contains("NC") || acronyms.Contains("DT"))
                    speedRate = 1.5;
                else if (acronyms.Contains("HT") || acronyms.Contains("DC"))
                    speedRate = 0.75;
            }

            string? odFlag = daOd != null ? daOd.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
                           : acronyms.Contains("HR") ? "HR"
                           : acronyms.Contains("EZ") ? "EZ"
                           : null;

            // CL 这种不影响难度的别算进"带 mod"里（日志/文案要看得出区别）
            var meaningful = acronyms.Where(a => !ignore_for_difficulty.Contains(a)).ToList();

            return new ModContext(speedRate, odFlag, string.Join("", acronyms), automated);
        }

        /// <summary>
        /// 日志里带一行 mod 口径（真机排查「DT 到底有没有生效」就靠它）。
        ///
        /// 用户 2026-10-03 图二实锤过一次：选歌面板的 mod 读错了地方（`SongSelect` 根本没有 `Mods` 成员），
        /// 结果「测试 DT 的 rework 数字并没有变化」——日志里没有这一行，肉眼完全看不出来。
        /// </summary>
        public static string Note(IEnumerable<osu.Game.Rulesets.Mods.Mod>? mods)
        {
            var ctx = Read(mods);

            return ctx.HasMods ? $" · mods={ctx.Acronyms} speedRate={ctx.SpeedRate:0.###}" : "";
        }

        /// <summary>把谱面 OD 按 odFlag 换算成算法要吃的 OD（照抄 JS 那三行）。</summary>
        public static double OdWithFlag(double mapOd, string? odFlag)
        {
            if (string.IsNullOrEmpty(odFlag))
                return mapOd;

            if (odFlag == "HR")
                return 6.462 + 0.715 * mapOd;

            if (odFlag == "EZ")
                return -20.761 + 2.566 * mapOd;

            return double.TryParse(odFlag, System.Globalization.NumberStyles.Float,
                                   System.Globalization.CultureInfo.InvariantCulture, out double custom)
                ? custom
                : mapOd;
        }

        private static double? readNumber(object target, string name)
        {
            object? raw = GameplayWatcher.ReadMember(target, name);

            if (raw == null)
                return null;

            if (raw is double d)
                return d;

            if (raw is float f)
                return f;

            if (raw is int i)
                return i;

            // Bindable<double> / Bindable<double?>
            object? value = GameplayWatcher.ReadMember(raw, "Value");

            return value switch
            {
                double v => v,
                float v => v,
                int v => v,
                _ => null,
            };
        }
    }
}
