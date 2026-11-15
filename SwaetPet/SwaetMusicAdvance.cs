using System;

namespace SwaetPet
{
    /// <summary>
    /// 「这一首放完了没有」的纯逻辑判断（从 <see cref="SwaetMusicPlayer"/> 里拆出来，
    /// 方便测试，也避免以后又因为面板收起 / 帧率 / 音轨循环把自动切歌弄丢）。
    ///
    /// 为什么不能只看 <c>track.IsRunning == false</c>：
    ///   • 播放器会设置 <c>track.Looping = true</c>，音轨到结尾会自己回到 0，
    ///     这时 <c>IsRunning</c> 仍然是 true；
    ///   • 真机上真正能抓到的是「位置接近结尾」或者「位置突然从接近结尾跳回开头」。
    /// </summary>
    public static class SwaetMusicAdvance
    {
        /// <summary>距离结尾多少毫秒内算“放完了”（提前一点切，避免音轨先 loop 一下）。</summary>
        public const double EndSlackMilliseconds = 350;

        /// <summary>上一帧在结尾多少毫秒以内，才允许把“位置跳回开头”当成 loop。</summary>
        public const double WrapWindowMilliseconds = 2000;

        /// <summary>两次自动切歌至少隔这么久，防止一帧多切。</summary>
        public const double MinimumGapMilliseconds = 1200;

        /// <summary>
        /// 是否应该自动切下一首。
        /// </summary>
        /// <param name="mode">当前播放模式；单曲循环不自动切。</param>
        /// <param name="position">当前播放位置（毫秒）。</param>
        /// <param name="length">曲目长度（毫秒）；太小说明长度还没读到。</param>
        /// <param name="lastPosition">上一帧的位置（毫秒）。</param>
        /// <param name="millisecondsSinceLastAdvance">距离上一次自动切歌过了多久。</param>
        public static bool ShouldAdvance(SwaetPlayMode mode, double position, double length,
                                         double lastPosition, double millisecondsSinceLastAdvance)
        {
            if (mode == SwaetPlayMode.RepeatOne)
                return false;

            if (length < 1000 || position < 0)
                return false;

            if (millisecondsSinceLastAdvance < MinimumGapMilliseconds)
                return false;

            // 已经到结尾：哪怕音轨还在跑，也直接切。
            if (position >= length - EndSlackMilliseconds)
                return true;

            // 音轨自己 loop 了：上一帧还在结尾附近，这一帧突然回到**开头**。
            // 两头都要卡：上一帧接近结尾 + 这一帧接近开头。
            // 只卡“位置变小”的话，用户把进度条从结尾拖回中间也会被当成放完。
            return lastPosition > length - WrapWindowMilliseconds
                   && position < 1500
                   && position < lastPosition - 700;
        }

        /// <summary>
        /// 音轨已经停了、但停的位置就在结尾 —— 某些音轨不会触发 loop，这也是放完了。
        /// 暂停在中间时不能算。
        /// </summary>
        public static bool StoppedAtEnd(double position, double length)
            => length >= 1000 && position >= length - EndSlackMilliseconds;
    }
}
