using System;
using System.Collections.Generic;
using System.Text;

namespace SwaetPet
{
    /// <summary>这一轮打图的累计状态（只用于「他热没热开」，不是成绩单）。</summary>
    public sealed class WarmupSnapshot
    {
        public long SessionStartMs;
        public int Plays;
        public double Seconds;
        public long Notes;
        public double FirstAcc;
        public double LastAcc;
        public double BestAcc;
        public double AvgStar;

        /// <summary>按「时间 + 强度」判断的手热程度：0 = 刚坐下，1 = 完全热开。</summary>
        public double Warmth;

        public bool WarmedUp;
    }

    /// <summary>
    /// **热身 / 游玩密度**（2026-12-12 用户第 3 条行为要求）：
    /// 「通过分析玩家当前开始游玩谱面的时间和强度，分析玩家是否热身完成，
    ///   防止她一看见打的图难度比自己水平低就压力玩家」。
    ///
    /// 为什么需要：<see cref="PlayerLevel"/> 只会拿「这张图的 rework 难度 vs 他自报水平」比；
    /// 他刚坐下打第一把、手还冷着，掉一点 acc 很正常，但旧逻辑会判「这图对你来说不算难，
    /// 打成这样比他平时差，可以损两句」—— 这就是用户说的「一看见难度低就压力」。
    ///
    /// 口径（可解释，不训练模型）：
    ///   • 一轮 = 连续打图；两把之间超过 2 小时就重新算一轮；
    ///   • 强度 = 实际打了多少秒 + 判定了多少音符（长图/密图攒得快）；
    ///   • 热开 = 打了 ≥2 把且 ≥5 分钟，或 ≥3 把且 ≥2.5 分钟，或累计判定 ≥4000 音符；
    ///   • 只影响**说话的分寸**，不影响任何难度/成绩数据。
    ///
    /// ⚠️ 状态只在进程内；osu! 重启后重新算（本轮本来也断了）。
    /// </summary>
    public static class SwaetWarmup
    {
        private const double session_gap_ms = 2 * 60 * 60 * 1000;

        private static WarmupSnapshot state = new();
        private static long lastEndMs;
        private static bool inPlay;
        private static double currentStar;
        private static double liveSeconds;
        private static long liveNotes;

        /// <summary>测试用：当前时间源（默认 TickCount64；测试可改成固定值）。</summary>
        public static Func<long> Now { get; set; } = () => Environment.TickCount64;

        public static void Reset()
        {
            state = new WarmupSnapshot();
            lastEndMs = 0;
            inPlay = false;
            currentStar = 0;
            liveSeconds = 0;
            liveNotes = 0;
        }

        /// <summary>进图时调一次（同一把重复调不会加次数）。</summary>
        public static void BeginPlay(double star, int keys, double lengthSeconds)
        {
            long now = Now();

            if (!inPlay && lastEndMs > 0 && now - lastEndMs > session_gap_ms)
                Reset();

            if (!inPlay && state.Plays == 0)
                state.SessionStartMs = now;

            if (!inPlay)
                state.Plays++;

            inPlay = true;
            liveSeconds = 0;
            liveNotes = 0;
            currentStar = star > 0 ? star : currentStar;
        }

        /// <summary>离开游玩（打完 / 退出 / 重开）时调一次；没进过图就忽略。</summary>
        public static void EndPlay(double seconds, double star, long notes, double acc, bool judged)
        {
            if (!inPlay)
                return;

            inPlay = false;
            lastEndMs = Now();

            seconds = Math.Clamp(seconds, 0, 60 * 30);
            state.Seconds += seconds;
            state.Notes += Math.Max(0, notes);
            liveSeconds = 0;
            liveNotes = 0;

            if (star > 0)
                state.AvgStar = (state.AvgStar * (state.Plays - 1) + star) / Math.Max(1, state.Plays);

            if (judged && acc > 0)
            {
                if (state.FirstAcc <= 0)
                    state.FirstAcc = acc;

                state.LastAcc = acc;
                state.BestAcc = Math.Max(state.BestAcc, acc);
            }

            Recompute();
        }

        /// <summary>打图中途更新（让「现在这把已经打了多久」也能算进去）。</summary>
        public static void Tick(double seconds, double star, long notes, double acc, bool judged)
        {
            if (!inPlay)
                return;

            // 不在中途累加，只在快照里把当前这把算进去（EndPlay 时再正式落账）
            currentStar = star > 0 ? star : currentStar;
            liveSeconds = Math.Clamp(seconds, 0, 60 * 30);
            liveNotes = Math.Max(0, notes);
            _ = acc;
            _ = judged;
            Recompute();
        }

        private static void Recompute()
        {
            // 当前这把还没结束：把它已经打的时间 / 判定的音符也算进去
            double seconds = state.Seconds + (inPlay ? liveSeconds : 0);
            long notes = state.Notes + (inPlay ? liveNotes : 0);
            int plays = state.Plays;

            double timeScore = Math.Clamp(seconds / 360.0, 0, 1);
            double noteScore = Math.Clamp(notes / 4000.0, 0, 1);
            state.Warmth = Math.Clamp(Math.Max(timeScore, noteScore * 0.9), 0, 1);

            state.WarmedUp = (plays >= 2 && seconds >= 300)
                             || (plays >= 3 && seconds >= 150)
                             || notes >= 4000;
        }

        public static WarmupSnapshot Snapshot() => new()
        {
            SessionStartMs = state.SessionStartMs,
            Plays = state.Plays,
            Seconds = state.Seconds,
            Notes = state.Notes,
            FirstAcc = state.FirstAcc,
            LastAcc = state.LastAcc,
            BestAcc = state.BestAcc,
            AvgStar = state.AvgStar,
            Warmth = state.Warmth,
            WarmedUp = state.WarmedUp,
        };

        public static bool WarmedUp => state.WarmedUp;

        /// <summary>给模型看的「他这轮打得怎么样」（背景，不是报表）。</summary>
        public static string DescribeForPrompt()
        {
            if (state.Plays == 0)
                return "";

            Recompute();

            var sb = new StringBuilder();
            sb.Append("【他这轮的手感（背景，不要报数字）】");

            double minutes = (state.Seconds + (inPlay ? liveSeconds : 0)) / 60.0;

            sb.Append($"这一轮第 {state.Plays} 把，累计约 {minutes:F0} 分钟");

            if (state.AvgStar > 0)
                sb.Append($"，平均打的是 {state.AvgStar:F2} 星左右的图");

            sb.Append('；');

            if (state.WarmedUp)
            {
                sb.Append("已经进入状态了");
            }
            else if (state.Plays <= 1)
            {
                sb.Append("刚坐下，还在热身");
            }
            else
            {
                sb.Append("还在热身，没到平时的手感");
            }

            if (state.LastAcc > 0 && state.FirstAcc > 0)
            {
                double delta = state.LastAcc - state.FirstAcc;

                sb.Append(delta >= 0.8 ? "；acc 比刚开打时稳了一点"
                          : delta <= -0.8 ? "；acc 比刚开打时低一点"
                          : "；acc 和刚开打时差不多");
            }

            sb.Append("。（这些只用来决定你说话的分寸，**不许**报给主人。）");
            return sb.ToString();
        }

        /// <summary>
        /// 还没热开时的「别压他」提示；热开了返回空串。
        /// 由 <see cref="PlayerLevel.DescribeForComment"/> 拼进评论材料。
        /// </summary>
        public static string LevelGuard()
        {
            Recompute();

            if (state.Plays == 0 || state.WarmedUp)
                return "";

            string stage = state.Plays <= 1 ? "这才刚坐下打第一把" : "他还在热身";

            return "（⚠️ " + stage + "，还没热身完：**就算这张图比他自报的水平低**，"
                   + "也不许说「这图对你太简单 / 这不该掉 / 以你的水平不该这样」这类压人的话；"
                   + "刚开打掉一点 acc / 断几下都正常，先按热身看，别拿水平当尺子。）";
        }
    }
}
