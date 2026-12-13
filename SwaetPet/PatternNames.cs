using System;
using System.Collections.Generic;

namespace SwaetPet
{
    /// <summary>
    /// 键型名 → 桌宠能说的话（2026-12-12 用户要求）。
    ///
    /// 术语来源分两层：
    ///   • **英文名 / 分支名**：照抄 ManiaMapAnalyser（= ManiaLiveDan 里同一套 patterns）的
    ///     specific type，见 <c>PatternDiff</c>；不自己发明。
    ///   • **中文名**：按 mania 社区习惯收的口语叫法（切 / 叠 / 面 / 交互 / 对拍 / 楼梯…），
    ///     同一种键型在不同地区叫法不统一的地方，用图里给的那个写法。
    ///
    /// 每个键型带一句 <see cref="Info.Demand"/>（这段吃手型 / 耐力 / 换手 / 读谱）。
    /// 评论只用这一句当「怎么样」；<see cref="Info.Eval"/> 是键型解释，只留给数据表，
    /// 不许念给玩家听（用户 2026-12-13：「说键型怎么还要解释」）。
    /// </summary>
    public static class PatternNames
    {
        /// <summary>一个键型的中文名、英文名、大白话和手感句。</summary>
        /// <remarks>
        /// <c>Eval</c> 是「这个键型是什么」的解释（给数据表用）；
        /// <c>Demand</c> 是**玩家层面的判断**（手型 / 耐力 / 换手 / 读谱），评论里只准用 Demand，
        /// 不然听起来像在给玩家科普键型（用户 2026-12-13：「说键型怎么还要解释」）。
        /// </remarks>
        public readonly record struct Info(string Family, string Sub, string English, string Plain, string Eval,
                                           string Demand = "");

        /// <summary>大类（用户口径）：切 / 叠 / 技 / 乱 / HB / 面 / 综合。</summary>
        public static readonly string[] Families = { "切", "叠", "技", "乱", "HB", "面", "综合" };

        private static readonly Dictionary<string, Info> specific = new(StringComparer.OrdinalIgnoreCase)
        {
            // ---- Stream 家族 ----
            ["Rolls"] = new("切", "对拍", "Rolls", "左右手来回滚的单点", "左右手来回滚，容易越打越快"),
            ["Trills"] = new("切", "交互", "Trills", "两只手交替的单点", "两只手交替，节奏一乱就抢拍"),
            ["Minitrills"] = new("切", "交互", "Minitrills", "短促的交替", "短交替一截一截来，起手要快"),

            // ---- Chordstream 家族 ----
            ["Handstream"] = new("切", "强切", "Handstream", "三押连成一片的切", "三押连着来，一只手要同时管两列"),
            ["Split Trill"] = new("切", "分切", "Split Trill", "两只手分开交替的双押", "两只手分开交替，别把节奏并到一边"),
            ["Jumptrill"] = new("切", "对切", "Jumptrill", "双押左右对拍", "双押左右对拍，手型要一直翻"),
            ["Jumpstream"] = new("切", "轻切", "Jumpstream", "双押夹在单点里的切", "双押夹在单点里，手要提前抬"),
            ["Brackets"] = new("叠", "括号", "Brackets", "三押以上的宽押", "宽押连着来，手要张得开"),
            ["Double Stream"] = new("切", "双散", "Double Stream", "两列同时走的散点", "两列一起走，眼睛别只盯一边"),
            ["Dense Chordstream"] = new("叠", "密叠", "Dense Chordstream", "密集的多押", "多押密着来，手型不能散"),
            ["Light Chordstream"] = new("叠", "轻叠", "Light Chordstream", "稀一点的多押", "多押不算密，但一松就漏"),
            ["Chord Rolls"] = new("切", "叠滚", "Chord Rolls", "带多押的滚键", "多押还要滚，手容易别住"),

            // ---- Jacks 家族 ----
            ["Longjacks"] = new("叠", "纵连", "Longjacks", "同一列连着敲", "同列连着敲，手指会僵"),
            ["Chordjacks"] = new("叠", "叠", "Chordjacks", "多押上再连同一列", "多押上再叠同列，最容易乱"),
            ["Minijacks"] = new("叠", "小纵连", "Minijacks", "同一列连两三下", "同列连几下，容易抢拍"),
            ["Quadstream"] = new("叠", "算叠", "Quadstream", "四押连成串", "四押成串，体力掉得比准度快"),
            ["Gluts"] = new("叠", "乱纵", "Gluts", "错位的连打", "错位连打，手会找不到落点"),

            // ---- Coordination / Density / Wildcard（面）----
            ["Shield"] = new("面", "面", "Shield", "长条和单点贴着走", "按住长条还要接旁边的键，松早了就断"),
            ["Inverse"] = new("面", "反键", "Inverse", "长条和普通键反过来排", "长条和米反过来，手型要翻"),
            ["Release"] = new("面", "松键", "Release", "长条尾接单点", "长条尾上接单点，松手时机很紧"),
            ["Column Lock"] = new("面", "锁列", "Column Lock", "长条锁住一列，另一列一直点", "一列被长条锁住，另一列还要一直点"),
            ["JS Density"] = new("面", "面切", "JS Density", "长条当单点看的切", "长条头夹在切里，读谱容易慢半拍"),
            ["HS Density"] = new("面", "面强切", "HS Density", "长条当三押看的切", "长条头当三押用，手要一直提着"),
            ["DS Density"] = new("面", "面双散", "DS Density", "长条当双散看", "长条头当双散，眼睛要分两边"),
            ["DCS Density"] = new("面", "面密叠", "DCS Density", "长条当密叠看", "长条头当密叠，手型容易卡"),
            ["LCS Density"] = new("面", "面轻叠", "LCS Density", "长条当轻叠看", "长条头当轻叠，松手要准"),
            ["Jacky WC"] = new("面", "面纵", "Jacky WC", "长条加纵连", "长条里还夹纵连，手指最累"),
            ["Speedy WC"] = new("乱", "乱", "Speedy WC", "突然提速的连打", "速度突然提，前面稳后面容易抢"),
        };

        private static readonly Dictionary<string, Info> core = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Stream"] = new("切", "散点", "Stream", "单点连成一片", "单点铺开，手要一直跟"),
            ["Chordstream"] = new("切", "叠", "Chordstream", "多押连成一片", "多押连成一片，手型要稳"),
            ["Jacks"] = new("叠", "纵连", "Jacks", "同列反复敲", "同列反复敲，手指容易僵"),
            ["Coordination"] = new("面", "面", "Coordination", "长条和单点混着", "长条和单点混着，手型一直切"),
            ["Density"] = new("面", "面", "Density", "长条堆出来的密度", "长条堆着来，按住还要看下一根"),
            ["Wildcard"] = new("综合", "综合", "Wildcard", "什么都有", "什么都掺一点，没有单一解法"),
        };

        /// <summary>按 specific type 查；查不到返回 null（交给调用方退回大类）。</summary>
        public static Info? FromSpecific(string? name)
            => !string.IsNullOrWhiteSpace(name) && specific.TryGetValue(name!, out var info) ? info : null;

        /// <summary>按 core family 查。</summary>
        public static Info FromCore(string? name)
            => !string.IsNullOrWhiteSpace(name) && core.TryGetValue(name!, out var info)
                ? info
                : new Info("综合", "综合", "", "不好归类的混合段", "没有单一难点，看整体稳不稳");

        /// <summary>
        /// Jumpstream 按密度分「轻切 / 中切」：和 <c>PatternAnalyzer.buildTags</c> 同一个口径
        /// （归一化到 4K 的密度 ≥ 11 → 中切），避免她同时听到两个名字。
        /// </summary>
        public static Info Jumpstream(double density4K)
            => specific["Jumpstream"] with
            {
                Sub = density4K >= 11 ? "中切" : "轻切",
                Plain = density4K >= 11 ? "双押更密的切" : "双押夹在单点里的切",
                Eval = density4K >= 11 ? "双押更密，手要一直提着" : "双押夹在单点里，手要提前抬",
            };

        /// <summary>
        /// 这一段**吃玩家什么**（评论里当「怎么样」用，不是键型解释）。
        ///
        /// 用户 2026-12-13：「说键型怎么还要解释啊，好像玩家不知道一样」——
        /// 所以评论只用这句判断，不再把「三押连着来 / 一只手要同时管两列」这种科普念出来。
        /// </summary>
        public static string DemandOf(Info info)
        {
            if (!string.IsNullOrWhiteSpace(info.Demand))
                return info.Demand;

            return info.Sub switch
            {
                "强切" or "叠" or "切叠" or "密叠" or "轻叠" or "括号" or "算叠" => "手型容易卡",
                "纵连" or "小纵连" or "乱纵" => "手指耐力吃紧",
                "轻切" or "中切" or "对切" or "分切" or "交互" or "对拍" or "双散" or "叠滚" => "换手要快",
                "散点" or "乱" => "手速吃紧",
                "面" or "面纵" or "面切" or "面强切" or "面双散" or "面密叠" or "面轻叠"
                    or "反键" or "松键" or "锁列" or "HB" => "松手时机要准",
                "技" => "读谱吃紧",
                "锚键" => "那根手指最累",
                "楼梯" => "眼睛要跟住",
                _ => "读谱吃紧",
            };
        }

        /// <summary>把一段的英文名 + 中文名拼成给模型看的标签（英文去重）。</summary>
        public static string Label(Info info)
        {
            if (string.IsNullOrEmpty(info.Sub))
                return info.Family;

            if (string.IsNullOrEmpty(info.English) || info.Sub.Contains(info.English, StringComparison.OrdinalIgnoreCase))
                return info.Sub;

            return $"{info.Sub} {info.English}";
        }
    }
}
