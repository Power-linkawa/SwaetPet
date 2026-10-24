using System;
using osu.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Platform;
using osuTK.Graphics;

namespace SwaetTest
{
    /// <summary>
    /// 验证一个关键假设：Alpha = 0 的控件在 osu.Framework 里不会收到 Update()，
    /// 也不会执行排进它 Scheduler 的任务（因为 IsPresent 为 false）。
    /// </summary>
    public partial class FrameTestGame : Game
    {
        public static int PresentTicks, InvisibleTicks, ScheduledRan;
        private double startedAt;

        protected override void LoadComplete()
        {
            base.LoadComplete();

            Add(new Probe { Alpha = 1, OnTick = () => PresentTicks++ });
            Add(new Probe { Alpha = 0, OnTick = () => InvisibleTicks++ });

            // 往"不可见控件"的调度器里排任务，看它会不会执行
            var invisible = new Probe { Alpha = 0 };
            Add(invisible);
            invisible.Queue(() => ScheduledRan++);

            // 可见控件作对照
            var visible = new Probe { Alpha = 1 };
            Add(visible);
            visible.Queue(() => ScheduledRan += 100);

            startedAt = Time.Current;
        }

        protected override void Update()
        {
            base.Update();

            if (Time.Current - startedAt < 700)
                return;

            Console.WriteLine($"  Alpha=1 的控件 Update 次数 : {PresentTicks}");
            Console.WriteLine($"  Alpha=0 的控件 Update 次数 : {InvisibleTicks}");
            Console.WriteLine($"  调度器任务执行情况         : {ScheduledRan}"
                              + "（100=只有可见的执行了, 1=只有不可见的执行了, 101=都执行了, 0=都没执行）");
            Exit();
        }
    }

    public partial class Probe : CompositeDrawable
    {
        public Action OnTick;

        [BackgroundDependencyLoader]
        private void load()
        {
            Size = new osuTK.Vector2(10);
            InternalChild = new Box { RelativeSizeAxes = Axes.Both, Colour = Color4.White };
        }

        /// <summary>Scheduler 是 protected，这里包一层方便测试。</summary>
        public void Queue(Action action) => Scheduler.Add(action);

        protected override void Update()
        {
            base.Update();
            OnTick?.Invoke();
        }
    }

    public static class FrameTest
    {
        public static void Run()
        {
            Console.WriteLine("[帧循环测试] 验证 Alpha=0 是否影响 Update / Scheduler");
            using var host = new HeadlessGameHost("swaet_frame_test", new HostOptions());
            host.Run(new FrameTestGame());
            Console.WriteLine();
        }
    }
}
