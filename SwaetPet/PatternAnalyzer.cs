using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Objects.Types;

namespace SwaetPet
{
    /// <summary>从谱面音符里算出来的「键型画像」。</summary>
    public class PatternProfile
    {
        public string Mode = "osu";
        public int KeyCount;
        public int Notes;
        public double DurationSeconds;
        public double AvgNps;
        public double PeakNps;

        /// <summary>处于「同列连打」里的音符占比（mania 的 jack）。</summary>
        public double JackRatio;

        /// <summary>最长同列连打长度。</summary>
        public int LongestJack;

        /// <summary>同时按下的音符占比（和弦）。</summary>
        public double ChordRatio;

        /// <summary>长条（LN / 滑条）个数占比。</summary>
        public double LnRatio;

        /// <summary>
        /// 长条在**时间上**的覆盖率（有 LN 正被按住的时间 / 总时长）。
        /// 判断「面条图 / 纯米图 / 面米混合」主要看这个，光看个数会被短 LN 骗。
        /// </summary>
        public double LnCoverage;

        /// <summary>长条密集段个数。</summary>
        public int LnSegments;

        /// <summary>左右手不均衡程度，0 = 完全均衡。</summary>
        public double HandBalance;

        /// <summary>明显偏向单手的时间占比。</summary>
        public double OneHandRatio;

        /// <summary>双押（Jump / Double）个数占比 —— 和弦里刚好 2 个键的。</summary>
        public double DoubleRatio;

        /// <summary>三押（Hand / Triple）个数占比。</summary>
        public double TripleRatio;

        /// <summary>四押及以上（Quad）个数占比。</summary>
        public double QuadRatio;

        /// <summary>小纵连（minijack）链数：长度 3~5 的同列连打。</summary>
        public int MinijackChains;

        /// <summary>纵连（long jack）链数：长度 ≥6 的同列连打。</summary>
        public int LongJackChains;

        /// <summary>出现最多的那一列（锚键列，-1 = 没算）。</summary>
        public int AnchorColumn = -1;

        /// <summary>锚键强度：用得最多的那一列占比 ÷ 平均每列占比。1 = 完全平均。</summary>
        public double AnchorStrength = 1;

        /// <summary>节奏不规则度（越大越 technical）。</summary>
        public double RhythmVariance;

        /// <summary>非主拍切分（离中位间隔偏差 &gt;25%）的占比。</summary>
        public double Syncopation;

        /// <summary>最长的高密度持续段（秒）和它的密度 —— 也就是「体力段」。</summary>
        public double StaminaSeconds;
        public double StaminaNps;
        public double StaminaStartSeconds;

        /// <summary>平均键距（非 mania 用来区分跳图 / 串图）。</summary>
        public double AvgSpacing;

        /// <summary>算出来的键型标签。</summary>
        public readonly List<string> Tags = new();

        /// <summary>
        /// 谱师 / 社区给这张图贴的原始标签（小写）。
        /// 来源都在 <c>BeatmapMetadata</c> 上，**不用联网**：
        ///   • <c>Tags</c>     —— 谱师写在 .osu 里的标签；
        ///   • <c>UserTags</c> —— 社区投票出来的标签（设置里「Beatmap tags」那一排
        ///      style:jumpstream / skillset:streams…）。</summary>
        public List<string> CommunityTags = new();

        /// <summary>每秒一个桶：密度 / 同列连打率 / 和弦率 / 长条率。</summary>
        private double[] bucketNps = Array.Empty<double>();
        private double[] bucketJack = Array.Empty<double>();
        private double[] bucketChord = Array.Empty<double>();
        private double[] bucketLn = Array.Empty<double>();

        /// <summary>把每秒桶存下来，供「当前这一段」查询。</summary>
        internal void SetBuckets(double[] nps, double[] jack, double[] chord, double[] ln)
        {
            bucketNps = nps;
            bucketJack = jack;
            bucketChord = chord;
            bucketLn = ln;
        }

        /// <summary>
        /// 整首歌的键型画像，塞进 prompt。
        ///
        /// ⚠️ 分两段写是有意的（实测踩了两次坑）：
        ///   1. 一开始写成报表（「和弦占 55%（双押 46%，三押 8%）」）→ 她照着念，念成
        ///      「对半切加米带5成2键46、三键才8」。
        ///   2. 改成只给术语（「HB（面米混合）」）→ 她把术语当日常话说，
        ///      冒出「这段面米一混我全在看你了」这种没人听的懂的话。
        ///   所以现在：**先用大白话讲清楚，术语单独列一行并注明「只有他问起键型时才用」**。
        /// </summary>
        public string Describe(bool includeTerms = false)
        {
            if (Notes < 8)
                return "";

            var sb = new StringBuilder();

            sb.Append("【这张图（背景资料，别照念）】\n");

            // ---- 只给**玩家现成的固定说法** ----
            // ⚠️ 这里以前写的是描述性长句（「一半以上要同时按两个键」「只有零星几根长条」），
            //    结果她把这些**直译/拼装**成自造名词短语：
            //      「一起按两个的堆着」「长条堆」「散小块加两种字一块落」—— 用户说「读不懂」。
            //    所以现在只给短、现成、玩家真会说出口的词，并明确要求原样用。
            var plain = new List<string>();

            string tempo = AvgNps >= 16 ? "密度很高，整首都在飞" : AvgNps >= 11 ? "密度很高" : AvgNps >= 7 ? "密度一般" : "密度不高";
            plain.Add(tempo);

            if (ChordRatio >= 0.5)
                plain.Add(TripleRatio >= 0.15 ? "双押多，还有不少三押" : "双押多");
            else if (ChordRatio >= 0.25)
                plain.Add("时不时有双押");
            else if (ChordRatio >= 0.08)
                plain.Add("基本是单键，偶尔双押");

            if (JackRatio >= 0.3)
                plain.Add(LongJackChains > 0 ? "纵连多，还有长纵连" : "纵连多");
            else if (JackRatio >= 0.12)
                plain.Add("有小纵连");

            if (LnRatio >= 0.02)
                plain.Add(LnCoverage >= 0.4 ? "长条很多，几乎整首都在按"
                          : LnCoverage >= 0.25 ? "长条和普通键混着"
                          : "长条很少");

            if (StaminaSeconds >= 12)
                plain.Add($"第 {StaminaStartSeconds:F0} 秒往后有一大段高压，很熬人");

            if (Syncopation >= 0.2 || RhythmVariance >= 0.45)
                plain.Add("节奏碎，切分多");

            if (AnchorColumn > 0 && AnchorStrength >= 1.4)
                plain.Add($"第 {AnchorColumn} 列是锚键");

            // 社区 / 谱师的标签也并进来（只补不推翻，见 applyCommunityPlain）
            applyCommunityPlain(plain);

            foreach (string line in plain)
                sb.Append("- ").Append(line).Append('\n');

            // ---- 第二段：术语。⚠️ 默认**不给** —— 实测只要给了，她就会当日常话用
            //      （「这段面米一混我全在看你了」「上一把多押吐了」）。
            //      只有聊天路径（主人可能问键型）才 includeTerms: true。
            if (includeTerms && Tags.Count > 0)
            {
                sb.Append("（他要是问「这图什么键型」，术语是：");
                sb.Append(string.Join("、", Tags));
                sb.Append("——**只有被问到时才说这些词**）\n");
            }

            // 社区标签原文：只给**聊天**路径看（主人问「这图什么风格」时能拿出来聊）。
            // ⚠️ 不给评论路径 —— 那是英文/社区术语，混进主动开口的句子就会变成黑话（第十五轮踩坑 58）。
            if (includeTerms && CommunityTags.Count > 0)
            {
                sb.Append("（这张图社区/谱师贴的标签（别人的评价，可作参考）：");
                sb.Append(string.Join("、", CommunityTags.Take(10)));
                sb.Append("）\n");
            }

            // ⚠️ 以前这里写「平时评论就说大白话：『长条』『一起按两个』『同一个键连着点』」——
            //    那些话是**我自己造的**，她就照着学，于是满口「一起按两个的堆着」这种没人说的话。
            //    现在明确：上面的词就是标准说法，**原样用，不要翻译/改写/自造**。
            sb.Append("（上面这些就是玩家平时的说法。**要提就原样用里面的词**");
            sb.Append("（「双押多」「长条很少」「节奏碎」「纵连多」这种），");
            sb.Append("不要翻译成别的说法、不要改写成你自己造的词；用不上就干脆不提，别硬凑。）");

            return sb.ToString();
        }

        // ==================== 社区 / 谱师标签（用户建议：结合别人的评价判断键型）====================

        /// <summary>
        /// 把「谱师标签 + 社区标签」并进键型判断。
        ///
        /// 两个来源都在 <c>BeatmapMetadata</c> 上，**都不用联网**：
        ///   • <c>Tags</c>     —— 谱师写在 .osu 里的标签（本地一直有）；
        ///   • <c>UserTags</c> —— 社区投票出来的标签（设置里「Beatmap tags」那一排
        ///      style:jumpstream / skillset:streams…，lazer 拉到过就存下来了）。
        ///
        /// ⚠️ 原则：**只补不推翻**，而且必须**本地数字也对得上**才采纳 ——
        ///    社区标签可能是老版本、可能标错（实测有人给米图标 LN）。
        ///    数字连「半档门槛」都够不上就忽略，并且写日志说明，方便以后核对。
        /// </summary>
        public void ApplyCommunityTags(string? mapperTags, IEnumerable<string>? userTags = null)
        {
            try
            {
                var words = new List<string>();

                if (!string.IsNullOrWhiteSpace(mapperTags))
                    words.AddRange(mapperTags.Split(new[] { ' ', ',', '，', ';', '；', '/', '|', ':' }, StringSplitOptions.RemoveEmptyEntries));

                if (userTags != null)
                    words.AddRange(userTags);

                if (words.Count == 0)
                    return;

                var raw = new List<string>();
                var added = new List<string>();
                var rejected = new List<string>();

                foreach (string w in words)
                {
                    string word = w.Trim().ToLowerInvariant();

                    if (word.Length == 0 || raw.Contains(word))
                        continue;

                    raw.Add(word);

                    if (!tryMapTag(word, this, out string? key, out string? tag) || tag == null || key == null)
                        continue;

                    // 本地已经判过同一类 → 不重复加
                    string prefix = tag.Split('（')[0];

                    if (Tags.Any(t => t.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    if (!communitySupported(key, this))
                    {
                        rejected.Add($"{word}（本地数字不支持）");
                        continue;
                    }

                    Tags.Add(tag);
                    added.Add($"{word} → {tag}");
                }

                CommunityTags = raw;

                if (rejected.Count > 0)
                    SwaetLog.Log($"[键型] 社区标签里有些没采纳：{string.Join("、", rejected)}");

                if (added.Count > 0)
                    SwaetLog.Log($"[键型] 社区/谱师标签补上了：{string.Join("、", added)}｜原始标签：{string.Join(" ", raw)}");
                else if (raw.Count > 0)
                    SwaetLog.Log($"[键型] 社区/谱师标签与本地分析一致（没补充）：{string.Join(" ", raw)}");
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "合并社区标签失败（已忽略）");
            }
        }

        /// <summary>社区标签的「半档门槛」：本地数字至少接近我们自己的阈值，才认社区那次评价。</summary>
        private static bool communitySupported(string key, PatternProfile p) => key switch
        {
            "chord" => p.ChordRatio >= 0.05,
            "jack" => p.JackRatio >= 0.06,
            "ln" => p.LnRatio >= 0.01 || p.LnCoverage >= 0.10,
            "stream" => p.AvgNps >= 6,
            "speed" => p.PeakNps >= 8,
            "stamina" => p.StaminaSeconds >= 6 || p.AvgNps >= 9,
            "tech" => p.Syncopation >= 0.10 || p.RhythmVariance >= 0.30,
            _ => false,
        };

        /// <summary>一个标签词 →（本地指标 key, 我们术语表里的写法）。认不出来返回 false。</summary>
        private static bool tryMapTag(string word, PatternProfile p, out string? key, out string? tag)
        {
            key = null;
            tag = null;

            switch (word)
            {
                case "jumpstream":
                case "jump-stream":
                case "js":
                    key = "chord";
                    tag = p.AvgNps >= 11 ? "jumpstream（中切）" : "jumpstream（轻切）";
                    return true;

                case "chordjack":
                case "cj":
                    key = "jack";
                    tag = "chordjack（叠）";
                    return true;

                case "handstream":
                case "hs":
                    key = "chord";
                    tag = "handstream（强切）";
                    return true;

                case "chordstream":
                case "capsule":
                case "胶囊":
                    key = "chord";
                    tag = "chordstream（胶囊）";
                    return true;

                case "stream":
                case "streams":
                case "burst":
                case "bursts":
                case "散点":
                    key = "stream";
                    tag = "stream（散点）";
                    return true;

                case "jack":
                case "jacks":
                case "minijack":
                case "纵连":
                    key = "jack";
                    tag = "minijack（小纵连）";
                    return true;

                case "ln":
                case "lnt":
                case "noodle":
                case "longnote":
                case "longnotes":
                case "long-note":
                case "long-notes":
                case "面":
                case "面条":
                case "长条":
                    key = "ln";
                    tag = "LN（面）";
                    return true;

                case "rice":
                case "rc":
                case "米":
                case "纯米":
                    key = "stream";
                    tag = "Rice（米）";
                    return true;

                case "speed":
                case "sprint":
                case "手速":
                    key = "speed";
                    tag = "speed（速）";
                    return true;

                case "stamina":
                case "endurance":
                case "体力":
                    key = "stamina";
                    tag = "stamina（切）";
                    return true;

                case "technical":
                case "tech":
                case "techy":
                case "技术":
                    key = "tech";
                    tag = "tech（技）";
                    return true;

                case "anchor":
                case "anchors":
                case "锚键":
                    key = "tech";
                    tag = "anchors（锚键）";
                    return true;

                case "onehand":
                case "one-hand":
                case "handbias":
                case "偏手":
                    key = "tech";
                    tag = "hand bias（偏手）";
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// 社区标签 → **大白话**（喂给主动评论的那一段）。
        /// 只在本地分析**没提到**这个维度时才补，避免自相矛盾
        /// （本地已经说「长条很少」，社区标 LN 也不补 —— 数字优先，冲突写日志）。
        /// </summary>
        private void applyCommunityPlain(List<string> plain)
        {
            if (CommunityTags.Count == 0)
                return;

            bool hasChord = plain.Any(s => s.Contains("双押"));
            bool hasLn = plain.Any(s => s.Contains("长条"));
            bool hasJack = plain.Any(s => s.Contains("纵连"));
            bool hasDense = plain.Any(s => s.Contains("密度很高") || s.Contains("整首都在飞"));

            bool communityChord = false, communityLn = false, communityJack = false, communityStream = false;

            foreach (string w in CommunityTags)
            {
                switch (w)
                {
                    case "jumpstream":
                    case "jump-stream":
                    case "js":
                    case "handstream":
                    case "hs":
                    case "chordstream":
                    case "capsule":
                    case "chordjack":
                    case "cj":
                    case "双押":
                        communityChord = true;
                        break;
                }

                switch (w)
                {
                    case "ln":
                    case "lnt":
                    case "noodle":
                    case "longnote":
                    case "longnotes":
                    case "面":
                    case "面条":
                    case "长条":
                        communityLn = true;
                        break;
                }

                switch (w)
                {
                    case "jack":
                    case "jacks":
                    case "minijack":
                    case "chordjack":
                    case "cj":
                    case "纵连":
                        communityJack = true;
                        break;
                }

                switch (w)
                {
                    case "stream":
                    case "streams":
                    case "burst":
                    case "bursts":
                    case "speed":
                    case "sprint":
                    case "散点":
                        communityStream = true;
                        break;
                }
            }

            if (communityChord && !hasChord && ChordRatio >= 0.05)
                plain.Add("双押多");

            if (communityLn && !hasLn && (LnRatio >= 0.01 || LnCoverage >= 0.10))
                plain.Add("长条很多，几乎整首都在按");

            if (communityJack && !hasJack && JackRatio >= 0.06)
                plain.Add("纵连多");

            if (communityStream && !hasDense && AvgNps >= 6)
                plain.Add("节奏碎，切分多");
        }

        /// <summary>「现在这一段每秒多少键」——打图评论用来判断"这一段密不密"。</summary>
        public double CurrentNps(double timeMs)
        {
            if (bucketNps.Length == 0)
                return 0;

            int index = (int)(timeMs / 1000);
            int from = Math.Max(0, index - 3);
            int to = Math.Min(bucketNps.Length - 1, index + 2);

            if (to < from)
                return 0;

            double nps = 0;
            int count = 0;

            for (int i = from; i <= to; i++)
            {
                nps += bucketNps[i];
                count++;
            }

            return count > 0 ? nps / count : 0;
        }

        /// <summary>「现在这一段是什么键型」—— 实时用。</summary>
        public string DescribeCurrent(double timeMs)        {
            if (bucketNps.Length == 0)
                return "";

            int index = (int)(timeMs / 1000);

            // 往前看 3 秒 + 往后看 2 秒，代表「正在打 / 马上要打」的这一段
            int from = Math.Max(0, index - 3);
            int to = Math.Min(bucketNps.Length - 1, index + 2);

            if (to < from)
                return "";

            double nps = 0, jack = 0, chord = 0, ln = 0;
            int count = 0;

            for (int i = from; i <= to; i++)
            {
                nps += bucketNps[i];
                jack += bucketJack[i];
                chord += bucketChord[i];
                ln += bucketLn[i];
                count++;
            }

            if (count == 0 || nps <= 0)
                return "";

            nps /= count;
            jack /= count;
            chord /= count;
            ln /= count;

            // ⚠️ 这里只给**玩家现成的说法**（「很密」「双押多」「纵连多」「长条多」），
            //    不许出现自己造的短语（以前写过「同一个键要连着点」「到处要一起按两个」，
            //    结果她说出「一起按两个的堆着」这种没人懂的话）。
            string feel = nps >= PeakNps * 0.85 && nps >= 8
                ? "现在是最猛的一段"
                : nps >= 11 ? "现在很密"
                : nps >= 7 ? "现在还好"
                : "现在挺松的";

            string kind = ln >= 0.35 ? "长条多"
                          : jack >= 0.45 ? "纵连多"
                          : chord >= 0.45 ? "双押多"
                          : "";

            string body = kind.Length > 0 ? $"{feel}，{kind}" : feel;

            return $"（这段的情况：{body}——只是给你参考，可以直接不说。）";
        }
    }

    /// <summary>
    /// 从 <see cref="IBeatmap.HitObjects"/> 里算键型。
    ///
    /// mania 走列分析（jack / 和弦 / LN / 手平衡 / 体力段 / 切分），
    /// 其他模式退化成「密度 + 键距 + 长条」的通用判断（串图 / 跳图 / 连打）。
    /// </summary>
    public static class PatternAnalyzer
    {
        /// <summary>同列相邻两键间隔小于「中位间隔 × 这个系数」就算一次連打。</summary>
        private const double jack_gap_factor = 1.6;

        /// <summary>最短的 jack 链（含头）才算 jack。</summary>
        private const int min_jack_chain = 3;

        /// <summary>
        /// 分析键型 / 密度。
        ///
        /// ★ 用户 2026-10-03：「如果有其他数据没有按照加 mod 数据算，也要修理」——
        ///   这里所有指标都是**按时间**算的（NPS、体力段、jack 间隔、平均间隔），
        ///   所以必须按 mod 的 rate 把音符时间缩放（`timeScale = 1/speedRate`），
        ///   否则带 DT 打图时密度/体力会被**低估**（原版计数器是把 `musicRate` 交给
        ///   MinaCalc 算的，语义等价：按"实际播放的速率"分析这张谱）。
        /// </summary>
        public static PatternProfile? Analyze(IBeatmap beatmap, string mode, int keyCount, double speedRate = 1.0)
        {
            try
            {
                return analyze(beatmap, mode, keyCount, speedRate);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "键型分析失败（这次就不提键型了）");
                return null;
            }
        }

        /// <summary>
        /// 抽一份给 <see cref="SunnyDiff"/>（本地 rework 难度估计器）用的音符表。
        /// 列号取法和 <see cref="analyze"/> 一致：mania 直接读 <c>Column</c>，读不到就按 X 折算；
        /// 长条的尾时间进 <c>End</c>，普通键给 -1（Sunny 那边就是这么区分的）。
        /// </summary>
        public static List<SunnyDiff.Note> ExtractSunnyNotes(IBeatmap beatmap, string mode, int keyCount)
        {
            var list = new List<SunnyDiff.Note>();

            foreach (var obj in beatmap.HitObjects)
            {
                double start = obj.StartTime;
                bool isHold = obj is IHasDuration dur && dur.EndTime > start + 1;
                double end = isHold ? ((IHasDuration)obj).EndTime : -1;

                int column = 0;

                if (mode == "mania" && keyCount > 0)
                {
                    object? raw = getMember(obj, "Column");

                    if (raw != null)
                        column = Convert.ToInt32(raw);
                    else if (obj is IHasXPosition positioned)
                        column = (int)Math.Floor(positioned.X / (512.0 / keyCount));
                }

                list.Add(new SunnyDiff.Note(column, start, end));
            }

            return list;
        }

        private static PatternProfile? analyze(IBeatmap beatmap, string mode, int keyCount, double speedRate = 1.0)
        {
            var objects = beatmap.HitObjects;

            if (objects == null || objects.Count < 8)
                return null;

            bool mania = mode == "mania" && keyCount > 0;

            // ★ 按 mod 的 rate 缩放时间（DT → 时间 × 1/1.5）：密度/体力/jack 间隔全都跟着变。
            double timeScale = speedRate > 0 ? 1.0 / speedRate : 1.0;

            var notes = new List<Note>(objects.Count);

            foreach (var obj in objects)
            {
                double start = obj.StartTime * timeScale;
                double end = obj is IHasDuration duration && duration.EndTime > obj.StartTime + 1
                    ? duration.EndTime * timeScale
                    : start;

                int column = 0;

                if (mania)
                {
                    object? raw = getMember(obj, "Column");

                    if (raw != null)
                        column = Convert.ToInt32(raw);
                    else if (obj is IHasXPosition positioned && keyCount > 0)
                        column = (int)Math.Floor(positioned.X / (512.0 / keyCount));
                }

                double x = obj is IHasXPosition p ? p.X : 0;
                double y = obj is IHasPosition pos ? pos.Y : 0;

                notes.Add(new Note(start, end, column, x, y, end > start + 1));
            }

            notes.Sort((a, b) => a.Start.CompareTo(b.Start));

            var profile = new PatternProfile
            {
                Mode = mode,
                KeyCount = mania ? keyCount : 0,
                Notes = notes.Count,
            };

            double first = notes[0].Start;
            double last = notes.Max(n => n.End);
            profile.DurationSeconds = Math.Max(1, (last - first) / 1000.0);
            profile.AvgNps = notes.Count / profile.DurationSeconds;

            int seconds = (int)Math.Ceiling(profile.DurationSeconds) + 1;
            var nps = new double[seconds];
            var jack = new double[seconds];
            var chord = new double[seconds];
            var ln = new double[seconds];

            // ---- 每秒分桶 ----
            foreach (var note in notes)
            {
                int index = (int)((note.Start - first) / 1000);

                if (index >= 0 && index < seconds)
                {
                    nps[index]++;

                    if (note.IsHold)
                        ln[index]++;
                }
            }

            profile.PeakNps = nps.Length > 0 ? nps.Max() : 0;

            // ---- 和弦（同一时刻按下多个）----
            int chordNotes = 0;
            int doubleNotes = 0, tripleNotes = 0, quadNotes = 0;

            for (int i = 0; i < notes.Count;)
            {
                int j = i + 1;

                while (j < notes.Count && notes[j].Start - notes[i].Start <= 1)
                    j++;

                int groupSize = j - i;

                if (groupSize >= 2)
                {
                    chordNotes += groupSize;

                    // 社区叫法：双押 Jump/Double、三押 Hand/Triple、四押 Quad
                    if (groupSize == 2)
                        doubleNotes += groupSize;
                    else if (groupSize == 3)
                        tripleNotes += groupSize;
                    else
                        quadNotes += groupSize;

                    int index = (int)((notes[i].Start - first) / 1000);

                    if (index >= 0 && index < seconds)
                        chord[index] += groupSize;
                }

                i = j;
            }

            profile.DoubleRatio = (double)doubleNotes / notes.Count;
            profile.TripleRatio = (double)tripleNotes / notes.Count;
            profile.QuadRatio = (double)quadNotes / notes.Count;

            // ---- 锚键：用得最多的那一列比平均多多少 ----
            if (mania)
            {
                var columnCounts = new int[keyCount];

                foreach (var note in notes)
                {
                    if (note.Column >= 0 && note.Column < keyCount)
                        columnCounts[note.Column]++;
                }

                int max = 0;

                for (int column = 0; column < keyCount; column++)
                {
                    if (columnCounts[column] > max)
                    {
                        max = columnCounts[column];
                        profile.AnchorColumn = column + 1;
                    }
                }

                double averagePerColumn = notes.Count / (double)keyCount;
                profile.AnchorStrength = averagePerColumn > 0 ? max / averagePerColumn : 1;
            }

            profile.ChordRatio = (double)chordNotes / notes.Count;

            // ---- 同列连打（mania 的 jack）----
            if (mania)
            {
                var median = medianInterval(notes);
                double jackGap = Math.Max(90, median * jack_gap_factor);

                int totalJack = 0, longest = 0;

                // 先把每一列的音符下标挑出来，再一次线性扫描标记出处于连打链里的音符。
                // （一开始写成对每个音符 Any() 扫全表，5000 音符要两千多万次比较，太慢）
                var inJack = new bool[notes.Count];

                var columnIndices = new List<int>[keyCount];

                for (int i = 0; i < notes.Count; i++)
                {
                    int column = notes[i].Column;

                    if (column < 0 || column >= keyCount)
                        continue;

                    (columnIndices[column] ??= new List<int>()).Add(i);
                }

                for (int column = 0; column < keyCount; column++)
                {
                    var indices = columnIndices[column];

                    if (indices == null || indices.Count < min_jack_chain)
                        continue;

                    int runStart = 0;

                    for (int k = 1; k <= indices.Count; k++)
                    {
                        bool continues = k < indices.Count
                                         && notes[indices[k]].Start - notes[indices[k - 1]].Start <= jackGap;

                        if (continues)
                            continue;

                        int length = k - runStart;

                        if (length >= min_jack_chain)
                        {
                            for (int m = runStart; m < k; m++)
                                inJack[indices[m]] = true;

                            totalJack += length;
                            longest = Math.Max(longest, length);

                            // 社区叫法：3~5 连算小纵连（minijack），≥6 连算纵连（long jack）
                            if (length >= 6)
                                profile.LongJackChains++;
                            else
                                profile.MinijackChains++;
                        }

                        runStart = k;
                    }
                }

                profile.JackRatio = Math.Min(1, (double)totalJack / notes.Count);
                profile.LongestJack = longest;

                // 每秒的 jack 比例（用上面标记好的 inJack，线性）
                for (int i = 0; i < notes.Count; i++)
                {
                    if (!inJack[i])
                        continue;

                    int index = (int)((notes[i].Start - first) / 1000);

                    if (index >= 0 && index < seconds)
                        jack[index]++;
                }

                for (int i = 0; i < seconds; i++)
                {
                    if (nps[i] > 0)
                        jack[i] /= nps[i];
                }

                // ---- 手平衡 / 单手段 ----
                int left = 0, right = 0;
                int half = keyCount / 2;

                foreach (var note in notes)
                {
                    if (note.Column < half)
                        left++;
                    else
                        right++;
                }

                profile.HandBalance = Math.Abs(left - right) / (double)notes.Count;

                int oneHandSeconds = 0;

                for (int i = 0; i < seconds; i++)
                {
                    // 逐秒统计左右手（重扫一遍，秒数不多，够用）
                    double start = first + i * 1000.0;
                    int l = 0, r = 0;

                    foreach (var note in notes)
                    {
                        if (note.Start < start || note.Start >= start + 1000)
                            continue;

                        if (note.Column < half)
                            l++;
                        else
                            r++;
                    }

                    int total = l + r;

                    if (total >= 4 && (l == 0 || r == 0 || Math.Max(l, r) / (double)total >= 0.85))
                        oneHandSeconds++;
                }

                profile.OneHandRatio = oneHandSeconds / (double)seconds;
            }

            // ---- 长条 ----
            int holdNotes = notes.Count(n => n.IsHold);
            profile.LnRatio = (double)holdNotes / notes.Count;
            profile.LnCoverage = lnCoverage(notes, first, last);

            for (int i = 0; i < seconds; i++)
            {
                if (nps[i] > 0)
                    ln[i] /= nps[i];
            }

            profile.LnSegments = countSegments(ln, v => v >= 0.4, 3);

            // ---- 节奏不规则度 / 切分 ----
            var intervals = onsetIntervals(notes);

            if (intervals.Count >= 8)
            {
                double mean = intervals.Average();
                double variance = intervals.Sum(v => (v - mean) * (v - mean)) / intervals.Count;
                profile.RhythmVariance = mean > 0 ? Math.Sqrt(variance) / mean : 0;

                double median = medianOf(intervals);
                profile.Syncopation = intervals.Count(v => Math.Abs(v - median) > median * 0.25) / (double)intervals.Count;
            }

            // ---- 键距（非 mania 用来区分跳图和串图）----
            if (!mania || true)
            {
                double total = 0;
                int count = 0;

                for (int i = 1; i < notes.Count; i++)
                {
                    double dx = notes[i].X - notes[i - 1].X;
                    double dy = notes[i].Y - notes[i - 1].Y;
                    total += Math.Sqrt(dx * dx + dy * dy);
                    count++;
                }

                profile.AvgSpacing = count > 0 ? total / count : 0;
            }

            // ---- 体力段：最长的高密度持续段 ----
            double threshold = profile.PeakNps * 0.72;
            int bestStart = -1, bestLength = 0, currentStart = -1, currentLength = 0;

            for (int i = 0; i < seconds; i++)
            {
                if (nps[i] >= threshold && threshold > 0)
                {
                    if (currentLength == 0)
                        currentStart = i;

                    currentLength++;
                }
                else
                {
                    if (currentLength > bestLength)
                    {
                        bestLength = currentLength;
                        bestStart = currentStart;
                    }

                    currentLength = 0;
                }
            }

            if (currentLength > bestLength)
            {
                bestLength = currentLength;
                bestStart = currentStart;
            }

            if (bestStart >= 0 && bestLength > 0)
            {
                profile.StaminaStartSeconds = bestStart;
                profile.StaminaSeconds = bestLength;
                profile.StaminaNps = nps.Skip(bestStart).Take(bestLength).Average();
            }

            // ---- 打标签 ----
            buildTags(profile);

            profile.SetBuckets(nps, jack, chord, ln);

            return profile;
        }

        /// <summary>
        /// 把数值翻译成 osu!mania **社区真的在用**的叫法。
        ///
        /// ⚠️ 以前这里是我自己造的词（「和弦连打」「手速流」「节奏碎」「持久战」「纯米图」），
        ///    玩家一眼就看出不对。现在统一按社区术语：
        ///    jack/叠、minijack/小纵连、long jack/纵连、chordjack/叠、jumpjack/切叠、
        ///    stream/散点、jumpstream/轻切·中切、handstream/强切、brokenstream/碎切、
        ///    chordstream/胶囊、rice/米、LN/面、HB/面米混合、anchors/锚键、
        ///    speed/速、stamina/切、tech/技。
        /// </summary>
        private static void buildTags(PatternProfile p)
        {
            bool mania = p.KeyCount > 0;

            if (mania)
            {
                // 归一化到 4K：键位越多，同密度的单键压力越小
                double scale = 4.0 / p.KeyCount;
                double density = p.PeakNps * scale;
                double average = p.AvgNps * scale;

                // ---- 面 / 米（社区：米 = rice 普通键，面 = LN 长条）----
                // 阈值要严一点：LN 只占 2% 的图玩家仍然叫「米图」，
                // 得真有成段的面才算 HB（实测 Twin Requiem LN 2% 被判 HB 太宽松）。
                bool hasLn = p.LnRatio >= 0.1 || p.LnCoverage >= 0.25;
                bool mostlyLn = p.LnCoverage >= 0.45 || p.LnRatio >= 0.4;

                if (mostlyLn)
                    p.Tags.Add("LN（面）");
                else if (!hasLn)
                    p.Tags.Add("Rice（米）");
                else
                    p.Tags.Add("HB（面米混合）");

                // ---- 叠（jack 家族）----
                if (p.JackRatio >= 0.2 || p.LongestJack >= 6)
                {
                    if (p.ChordRatio >= 0.25)
                        p.Tags.Add("chordjack（叠）");
                    else if (p.LongJackChains > 0 && p.LongestJack >= 6)
                        p.Tags.Add("long jack（纵连）");
                    else
                        p.Tags.Add("minijack（小纵连）");
                }

                // ---- 切（stream 家族）：按和弦大小分 ----
                if (!mostlyLn && density >= 8)
                {
                    if (p.ChordRatio >= 0.45 && p.QuadRatio + p.TripleRatio >= 0.15)
                        p.Tags.Add("chordstream（胶囊）");
                    else if (p.TripleRatio >= 0.2)
                        p.Tags.Add("handstream（强切）");
                    else if (p.DoubleRatio >= 0.3)
                        // 不要写成「轻切 / 中切」—— 二选一她会自己拼成「半切」这种怪词
                        p.Tags.Add(density >= 11 ? "jumpstream（中切）" : "jumpstream（轻切）");
                    else if (p.ChordRatio < 0.12 && average >= 6)
                        p.Tags.Add("stream（散点）");
                }

                // ---- 技能向（排在 tech 前面：speed / stamina 是玩家最先问的）----
                if (density >= 12 && !mostlyLn)
                    p.Tags.Add("speed（速）");

                if (!mostlyLn && (p.StaminaSeconds >= 12 || average >= 12))
                    p.Tags.Add("stamina（切）");

                // 节奏碎（社区叫 tech / 技）
                if (p.Syncopation >= 0.22 || p.RhythmVariance >= 0.45)
                    p.Tags.Add("tech（技）");

                // ---- 锚键：有一列被反复用 ----
                if (p.AnchorStrength >= 1.4 && p.AnchorColumn > 0)
                    p.Tags.Add($"anchors（锚键：第 {p.AnchorColumn} 列）");
                else if (p.HandBalance >= 0.25 || p.OneHandRatio >= 0.2)
                    p.Tags.Add("hand bias（偏手）");

                if (p.Tags.Count == 0)
                    p.Tags.Add(average >= 5 ? "综合向" : "入门向 / 慢图");

                // 别一次甩太多标签（放 5 个，够说清又不会糊）
                if (p.Tags.Count > 5)
                    p.Tags.RemoveRange(5, p.Tags.Count - 5);
            }
            else
            {
                if (p.AvgSpacing >= 90 && p.AvgNps >= 3.5)
                    p.Tags.Add("spaced（跳图）");
                else if (p.AvgNps >= 4.5)
                    p.Tags.Add("stream（连打）");

                if (p.LnRatio >= 0.3)
                    p.Tags.Add("slider-heavy（滑条多）");

                if (p.PeakNps >= 9)
                    p.Tags.Add("burst（爆发段凶）");

                if (p.Tags.Count == 0)
                    p.Tags.Add("综合型");
            }
        }

        /// <summary>
        /// 长条在时间上的覆盖率：把每个 LN 的 [开始, 结束] 合并成若干区间，加起来除以总时长。
        /// 判断「面条图 / 纯米图 / 面米混合」用它比用个数可靠（短 LN 再多也按不住多久）。
        /// </summary>
        private static double lnCoverage(List<Note> notes, double first, double last)
        {
            double total = last - first;

            if (total <= 0)
                return 0;

            var intervals = notes.Where(n => n.IsHold).Select(n => (Start: n.Start, End: n.End))
                                 .OrderBy(i => i.Start).ToList();

            if (intervals.Count == 0)
                return 0;

            double covered = 0;
            double currentStart = intervals[0].Start;
            double currentEnd = intervals[0].End;

            for (int i = 1; i < intervals.Count; i++)
            {
                if (intervals[i].Start <= currentEnd)
                {
                    currentEnd = Math.Max(currentEnd, intervals[i].End);
                }
                else
                {
                    covered += currentEnd - currentStart;
                    currentStart = intervals[i].Start;
                    currentEnd = intervals[i].End;
                }
            }

            covered += currentEnd - currentStart;

            return Math.Clamp(covered / total, 0, 1);
        }

        private static List<double> onsetIntervals(List<Note> notes)
        {
            var result = new List<double>();
            double previous = double.NaN;

            foreach (var note in notes)
            {
                if (double.IsNaN(previous))
                {
                    previous = note.Start;
                    continue;
                }

                double delta = note.Start - previous;

                if (delta > 1)
                    result.Add(delta);

                previous = note.Start;
            }

            return result;
        }

        private static double medianInterval(List<Note> notes)
        {
            var intervals = onsetIntervals(notes);
            return intervals.Count == 0 ? 150 : medianOf(intervals);
        }

        private static double medianOf(List<double> values)
        {
            if (values.Count == 0)
                return 0;

            var sorted = values.OrderBy(v => v).ToList();
            return sorted[sorted.Count / 2];
        }

        private static int countSegments(double[] values, Func<double, bool> predicate, int minLength)
        {
            int segments = 0, run = 0;

            foreach (double value in values)
            {
                if (predicate(value))
                {
                    run++;
                }
                else
                {
                    if (run >= minLength)
                        segments++;

                    run = 0;
                }
            }

            if (run >= minLength)
                segments++;

            return segments;
        }

        // ==================== 反射小工具 ====================

        private static object? getMember(object? target, string name)
        {
            if (target == null)
                return null;

            for (Type? type = target.GetType(); type != null && type != typeof(object); type = type.BaseType)
            {
                try
                {
                    var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

                    if (property != null)
                        return property.GetValue(target);
                }
                catch
                {
                    // 换下一个
                }
            }

            return null;
        }

        private readonly record struct Note(double Start, double End, int Column, double X, double Y, bool IsHold);
    }
}
