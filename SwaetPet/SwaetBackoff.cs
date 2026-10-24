using System;

namespace SwaetPet
{
    /// <summary>
    /// 失败后的退避计时器：**失败一次就隔久一点再试**，别每帧重发请求。
    ///
    /// 真机 2026-10-24 的教训：记忆压缩在「模型没给出可用要点」时只打一行日志、
    /// `compressing` 立刻放回 false，下一帧又满足压缩条件 → 15:33 那分钟连发 8 次，
    /// 全天 52 次。每次都是真金白银的 token。
    /// </summary>
    public sealed class SwaetBackoff
    {
        private readonly long baseMs;
        private readonly long maxMs;

        private long nextAt;
        private int failures;

        public SwaetBackoff(long baseMs = 60_000, long maxMs = 30 * 60_000)
        {
            this.baseMs = Math.Max(1, baseMs);
            this.maxMs = Math.Max(this.baseMs, maxMs);
        }

        /// <summary>连续失败次数（成功后归零）。</summary>
        public int Failures => failures;

        /// <summary>下一次允许尝试的时间（<see cref="Environment.TickCount64"/> 坐标系）。</summary>
        public long NextAt => nextAt;

        public bool Ready(long now) => now >= nextAt;

        public long RemainingMs(long now) => Math.Max(0, nextAt - now);

        /// <summary>成功：重置失败次数，并在一个基础间隔内不再重复跑。</summary>
        public void Success(long now)
        {
            failures = 0;
            nextAt = now + baseMs;
        }

        /// <summary>失败：指数退避（1× / 2× / 4× …，封顶 <see cref="maxMs"/>），返回这次等多久。</summary>
        public long Fail(long now)
        {
            failures = Math.Min(failures + 1, 10);

            long delay = baseMs * (1L << Math.Min(failures - 1, 5));
            delay = Math.Min(maxMs, delay);
            nextAt = now + delay;

            return delay;
        }
    }
}
