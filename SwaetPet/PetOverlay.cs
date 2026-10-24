using System;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osu.Framework.Input.Events;
using osu.Game.Graphics;
using osuTK;
using osuTK.Graphics;

namespace SwaetPet
{
    /// <summary>
    /// 桌宠图层：一个覆盖整个游戏的全屏层，里面装着立绘和气泡。
    /// 默认鼠标穿透（不挡准星），只有在允许拖动时才吃鼠标事件。
    /// </summary>
    public partial class PetOverlay : CompositeDrawable
    {
        private readonly SwaetConfig config;
        private SwaetTextures? textures;

        /// <summary>
        /// 用来判断「设置面板是不是开着」。
        /// 开着的时候气泡会进入**预览常驻**模式 ——
        /// 主人拖「气泡横向/纵向微调」时能当场看到气泡往哪走（不然只能对着数字猜）。
        /// </summary>
        [Resolved]
        private osu.Game.Overlays.SettingsOverlay? settingsOverlay { get; set; }

        private bool previewShown;

        /// <summary>
        /// 设置页是不是开着。
        ///
        /// 两个来源（<see cref="SetSettingsPageOpen"/> 会去重，重复上报没关系）：
        ///   ① <c>settingsOverlay.State</c> 的变化 —— **权威来源**，见 LoadComplete 里的订阅；
        ///   ② 设置面板自己的 LoadComplete / Dispose —— 只在第一次打开和真正销毁时才跑，
        ///      关掉再打开时面板实例被复用，所以**单靠它一定会不同步**（实测踩到）。
        /// </summary>
        private bool settingsPageOpen;

        public void SetSettingsPageOpen(bool open)
        {
            if (settingsPageOpen == open)
                return;

            settingsPageOpen = open;
            refreshVisibility();

            if (open)
            {
                // ★ 用户明确要求：关了「立绘常驻」就不该还杵在那里。
                //   设置页开着时分两种情况：
                //     • 立绘常驻**开** → 立绘保持显示（顺便还能拖她调位置）
                //     • 立绘常驻**关** → 立绘立刻淡出，画面上只留气泡预览
                //   （真正的位置反馈是气泡预览，见 refreshVisibility 里的 PetShouldShow）
                if (!config.PetAlwaysOn)
                    petContainer.FadeTo(0f, 200, Easing.OutQuint);

                bubble.ShowPreview(bubble_preview_text);
                previewShown = true;

                // 真机验证用：把「立绘到底该不该出现」的结论打出来。
                // （这条以前写的是「立绘强制显示」，和现在的行为正好相反 —— 日志会误导排查）
                SwaetLog.Log(config.PetAlwaysOn
                    ? "设置页打开：立绘常驻已开 → 立绘保持显示 + 气泡进入预览常驻"
                    : $"设置页打开：立绘常驻未开 → 立绘隐藏（PetShouldShow={PetShouldShow}），只留气泡预览");
            }

            if (!open)
            {
                bubble.HidePreview();
                previewShown = false;
            }
        }

        private const string bubble_preview_text = "（气泡预览）拖上面的「微调」滑块，或者直接拖我 —— 位置会实时变";

        private Container petContainer = null!;
        private Sprite petSprite = null!;
        private SpeechBubble bubble = null!;

        private Texture? currentTexture;
        private string currentSpriteName = "plstand";
        private Texture? emotionTexture;
        private double emotionEndTime;

        private bool draggingPet;
        private bool draggingBubble;
        private bool petPressed;
        private Vector2 petPressPosition;
        private double petPressTime;
        private Vector2 dragOffset;

        // ==================== 拖动核对（真机验证用）====================
        // 「拖 100px 只走 53px」这类比例错误**光看代码看不出来** ——
        // 输入是屏幕空间、Position 是逻辑空间，两者差 1.875 倍（2560 / 1365），
        // 而且两个空间的大小都要真机才知道。所以拖动结束时把两边的位移都打进日志，
        // 让日志自己给出「跟手比」这个结论（1.00 = 完全跟手）。
        private Vector2 dragStartMouseScreen;
        private Vector2 dragStartLocal;
        private string dragKind = "";

        /// <summary>按下到松开的最大位移（像素），小于它就算「单击」而不是「拖动」。</summary>
        private const float click_slop = 6f;

        /// <summary>超过这个时间也不算单击（毫秒）。</summary>
        private const double click_max_ms = 600;

        // ==================== 摸摸头：蹭头判定（移植自 oc.py 的 check_head_stroke）====================
        // oc.py 的原始参数（它按绝对像素算）：
        //   HEAD_ZONE_RATIO     = 0.35   → 头部 = 立绘上方 35%
        //   HEAD_STROKE_DISTANCE = 150   → 累计移动 150px 判定一次
        //   HEAD_STROKE_COOLDOWN = 3.0   → 触发后 3 秒冷却
        //   HEAD_STROKE_DECAY    = 20    → 离开头部时每次采样衰减 20
        // 我们的立绘大小可调（0.1~1.0 屏高），固定 150px 在她很小/很大时手感会完全不同，
        // 所以把「长度」按立绘高度等比换算（150px ≈ 立绘高度的 45%），冷却与衰减照旧。

        /// <summary>头部区域占立绘高度的比例（和 oc.py 一致）。</summary>
        private const double head_zone_ratio = 0.35;

        /// <summary>累计位移达到立绘高度的这个比例就算「蹭够了」（对应 oc.py 的 150px）。</summary>
        // ⚠️ 用户反馈「摸头太容易误触」→ 从 0.45 提到 1.1（要在她头上认真蹭够一个立绘高度才算），
        //    冷却也从 3 秒加到 8 秒，离开头部时衰减更快（划过去就白划）。
        private const double head_stroke_ratio = 1.1;

        /// <summary>触发一次之后的冷却（毫秒）。</summary>
        private const double head_stroke_cooldown = 8000;

        /// <summary>离开头部时累计位移的衰减速度（每秒）。</summary>
        private const double head_stroke_decay_per_second = 700;

        private double headStrokeDistance;
        private Vector2? lastStrokeSample;
        private double lastHeadPatTime;

        /// <summary>当前是否应该显示（由插件根据游戏界面决定）。</summary>
        public bool WantedVisible { get; private set; }

        /// <summary>
        /// 被强制压制显示（例如正在谱面编辑器里）。
        /// ⚠️ 立绘绝不能出现在编辑器界面，所有显示请求都要先过这一关。
        /// </summary>
        public bool Suppressed { get; private set; }

        public PetOverlay(SwaetConfig config)
        {
            this.config = config;
            RelativeSizeAxes = Axes.Both;
        }

        /// <summary>
        /// 始终参与位置输入：单击立绘要能开对话框（和是否允许拖动无关）。
        /// OnMouseDown 只有真的点在立绘/气泡上才返回 true，所以不会挡住游戏里的点击。
        /// </summary>
        public override bool HandlePositionalInput => true;

        /// <summary>语音播报（阿里云 CosyVoice），由设置里的开关控制。</summary>
        public SwaetTts? Tts { get; private set; }

        [BackgroundDependencyLoader]
        private void load(IRenderer renderer)
        {
            textures = new SwaetTextures(renderer);

            // ⚠️ 不要用依赖注入拿 AudioManager（实测 headless / 某些情况下 DI 里没有它，
            //    会导致整个 BDL 抛异常、挂载失败）。OsuGame.Audio 是 public，直接取。
            //    回调也必须走插件级的 Post（用本图层自己的 Scheduler 会在隐藏时被丢掉）。
            Tts = new SwaetTts(config, SwaetPlugin.Instance.Game?.Audio, SwaetPlugin.Instance.Post);

            InternalChildren = new Drawable[]
            {
                petContainer = new Container
                {
                    RelativePositionAxes = Axes.Both,
                    Anchor = Anchor.TopLeft,
                    Origin = Anchor.Centre,
                    Child = petSprite = new Sprite
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        // ⚠️ 必须用绝对尺寸：如果开 RelativeSizeAxes 再把 Size 设成像素值，
                        // osu.Framework 会把像素当倍数（立绘会变成几百倍大）
                        FillMode = FillMode.Fit,
                    }
                },
                bubble = new SpeechBubble(config)
                {
                    RelativePositionAxes = Axes.Both,
                    Anchor = Anchor.TopLeft,
                    Origin = Anchor.Centre,
                }
            };

            setSprite("plstand", instant: true);
            applyPositions();
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            updateSpriteSize();
            applyPositions();
            WantedVisible = false;
            Alpha = 0;

            // ★ 设置页「开着 / 关了」必须**以浮层自己的状态为准**，不能只靠设置面板上报：
            //   实测设置面板实例会被复用 —— 关掉再打开时既不会 Dispose 也不会再走 LoadComplete，
            //   于是 SetSettingsPageOpen(true) 不再执行，后果有两个：
            //     ① 气泡预览再也回不来（只有拖一下滑块走 ApplyConfig 才会回来）
            //     ② settingsPageOpen 卡在 true → 没开「立绘常驻」时关掉设置页立绘也不回来
            //   （这就是踩坑记录第 74 条说的：判断自己该不该显示的逻辑要挂在别人的 bindable 上）
            try
            {
                if (settingsOverlay != null)
                {
                    settingsOverlay.State.BindValueChanged(e => SetSettingsPageOpen(e.NewValue == Visibility.Visible), true);
                    SwaetLog.Log("设置浮层状态已订阅（设置页开/关都会立刻反映到立绘和气泡预览）");
                }
                else
                {
                    // [Resolved] 拿不到时是**静默为 null**，不写日志的话这个功能会无声失效
                    SwaetLog.Warn("没拿到 SettingsOverlay：设置页开/关只能靠设置面板上报（关掉再打开可能不同步）");
                }
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "订阅设置浮层状态失败（已忽略）");
            }

            // 开了「立绘常驻」就一进游戏就显示（主菜单/选歌界面也能看到她并拖动）
            if (config.PetAlwaysOn)
                SetVisible(true);
        }

        /// <summary>设置页打开后，气泡预览第一次真正显示出来时打一行它的屏幕空间范围。</summary>
        private bool bubbleQuadLogged;

        protected override void Update()
        {
            base.Update();

            // ⚠️ 插件的任何异常都绝不能逃进游戏主循环：否则 lazer 会把插件标记为 broken 并直接崩掉。
            try
            {
                updateSpriteSize();

                // 气泡宽度由外层统一决定（不能用气泡自身的 DrawWidth，否则会每帧自我缩小）
                if (bubble != null && DrawWidth > 1)
                    bubble.Width = Math.Max(160, DrawWidth * (float)Math.Clamp(config.BubbleWidth, 0.05, 1.0));

                if (emotionTexture != null && Time.Current >= emotionEndTime)
                {
                    emotionTexture = null;
                    setSprite(currentSpriteName, instant: true);
                }

                // 说话时点的表情：到点了才换上去
                updatePendingEmotion();

                pollHeadStroke();

                // Q 弹：每帧查一次鼠标有没有压在她身上
                // （原来靠 OnMouseMove，那个只有按下拖动时才来，所以「碰到变大」一直没生效）
                // ⚠️ 立绘隐藏时（设置页开着 + 没开常驻）必须判成「没碰到」——
                //    否则她会偷偷放大，而且看不见的立绘不该再吃鼠标/响应悬停。
                var mouse = GetContainingInputManager()?.CurrentState?.Mouse;
                if (mouse != null && petSprite != null)
                    updateHoverScale(PetShouldShow && petSprite.ReceivePositionalInputAt(mouse.Position), mouse.Position);

                // 设置页开着时，把气泡预览的**屏幕空间范围**打一行：
                // ① 证明预览真的显示出来了（Alpha > 0.5），② 真机验证/排查时照着这个范围直接按就行，
                //    不用再拿局部坐标 × 1.875 去猜（实测猜错过两次）。
                if (settingsPageOpen && !bubbleQuadLogged && bubble.Alpha > 0.5f && DrawWidth > 1)
                {
                    var q = bubble.ScreenSpaceDrawQuad;
                    bubbleQuadLogged = true;
                    SwaetLog.Log($"气泡预览已显示：屏幕空间范围=({q.TopLeft.X:F0},{q.TopLeft.Y:F0})-({q.BottomRight.X:F0},{q.BottomRight.Y:F0}) " +
                                 $"局部位置=({config.BubbleX:F3},{config.BubbleY:F3}) 气泡宽={bubble.Width:F0}(局部)");
                }
                else if (!settingsPageOpen)
                {
                    bubbleQuadLogged = false;
                }
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "立绘层更新异常（已忽略）");
            }
        }

        // ==================== 摸摸头：蹭头判定 ====================

        /// <summary>
        /// 每帧看一遍鼠标：在她**头部**来回蹭够了就摸头。
        /// 这是 oc.py <c>check_head_stroke</c> 的逐行移植：
        ///   • 头部 = 立绘矩形上方 <see cref="head_zone_ratio"/>（35%）那一条；
        ///   • 在头部时按帧累加位移（单帧位移过大视为瞬移，忽略）；
        ///   • 离开头部时累计值按时间衰减（oc.py 是每次采样 -20，对应约 400/秒）；
        ///   • 累计 ≥ 立绘高度 × <see cref="head_stroke_ratio"/> 且距上次触发超过
        ///     <see cref="head_stroke_cooldown"/> 毫秒 → 判定一次摸头。
        ///
        /// ⚠️ 这里故意用「每帧读输入状态」而不是 OnMouseMove：
        ///    OnMouseMove 只能拿到落在这个控件上的事件，而且在 Alpha=0（她隐藏）时
        ///    整个 Update 都不会跑 —— 正好符合「看不见就摸不到」。
        /// </summary>
        private void pollHeadStroke()
        {
            // 看不见就别摸：立绘隐藏时（设置页一开就藏起来）不该再响应蹭头，
            // 否则对着空白处划两下也会「摸摸头」。
            if (!PetShouldShow)
                return;

            var inputManager = GetContainingInputManager();

            if (inputManager == null)
                return;

            Vector2 cursor = inputManager.CurrentState.Mouse.Position;
            var quad = petSprite.ScreenSpaceDrawQuad;

            if (quad.Width <= 1 || quad.Height <= 1)
            {
                headStrokeDistance = 0;
                lastStrokeSample = cursor;
                return;
            }

            float headTop = quad.TopLeft.Y;
            float headBottom = headTop + quad.Height * (float)head_zone_ratio;

            bool inHead = cursor.X >= quad.TopLeft.X && cursor.X <= quad.BottomRight.X
                          && cursor.Y >= headTop && cursor.Y <= headBottom;

            if (!inHead)
            {
                lastStrokeSample = cursor;

                if (headStrokeDistance > 0)
                {
                    // oc.py：每次采样 -20；换算成按时间衰减，避免帧率影响手感
                    headStrokeDistance = Math.Max(0, headStrokeDistance - head_stroke_decay_per_second * Time.Elapsed / 1000.0);
                }

                return;
            }

            if (lastStrokeSample.HasValue)
            {
                double d = (cursor - lastStrokeSample.Value).Length;

                // 单帧位移过大 → 光标瞬移（切窗口之类），不计入
                if (d < Math.Max(60, quad.Height * 0.6))
                    headStrokeDistance += d;
            }

            lastStrokeSample = cursor;

            double threshold = quad.Height * head_stroke_ratio;

            if (headStrokeDistance < threshold || Time.Current - lastHeadPatTime <= head_stroke_cooldown)
                return;

            headStrokeDistance = 0;
            lastHeadPatTime = Time.Current;

            SwaetLog.Log($"在她头上蹭了 {threshold:F0}px → 判定摸头");
            SwaetPlugin.Instance.HeadPat();
        }

        // ==================== 显示控制 ====================

        /// <summary>把回调丢回游戏更新线程（AI 请求在后台线程）。</summary>
        public void Post(Action action) => Scheduler.Add(action);

        /// <summary>当前希望显示到的不透明度（设置里的「立绘透明度」，最低 0.2）。</summary>
        private float targetAlpha => (float)Math.Clamp(config.PetAlpha, 0.2, 1.0);

        /// <summary>按 WantedVisible / 透明度设置淡入淡出。</summary>
        // ==================== Q 弹 ====================

        /// <summary>鼠标压在她身上时的放大倍率。</summary>
        private const float hover_scale = 1.06f;

        private bool cursorOverPet;

        /// <summary>
        /// 鼠标碰到她 → 轻轻放大；移开 → 弹回去。
        /// 用 OutBack 缓动，收尾会略微超过再回来，就是「Q 弹」的手感。
        /// </summary>
        private void updateHoverScale(bool over, Vector2 mouseScreen)
        {
            if (cursorOverPet == over)
                return;

            cursorOverPet = over;

            // 真机验证用：碰到/移开都要留一行证据（只在状态变化时打，不会刷屏）
            var quad = petSprite.ScreenSpaceDrawQuad;
            SwaetLog.Log($"Q 弹：鼠标{(over ? "压在她身上 → 放大" : "移开 → 弹回")}（缩放 {(over ? hover_scale : 1f):F2}）" +
                         $" 鼠标=({mouseScreen.X:F0},{mouseScreen.Y:F0}) " +
                         $"她的范围=({quad.TopLeft.X:F0},{quad.TopLeft.Y:F0})-({quad.BottomRight.X:F0},{quad.BottomRight.Y:F0})");

            petContainer.ScaleTo(over ? hover_scale : 1f, 240, Easing.OutBack);
        }

        /// <summary>
        /// 每说一句话就 Q 弹一下：先涨一点 → 压一下 → 回弹。
        /// （只动 petContainer.Scale，和立绘大小/水平翻转互不干扰。）
        /// </summary>
        private void punchScale()
        {
            float target = cursorOverPet ? hover_scale : 1f;

            petContainer.ScaleTo(target * 1.10f, 90, Easing.OutQuint)
                .Then().ScaleTo(target * 0.96f, 110, Easing.OutQuint)
                .Then().ScaleTo(target, 320, Easing.OutElastic);
        }

        private void fadeToWanted()
        {
            // ★ 截图那一瞬间：整个图层透明（只影响截图，恢复后照旧）——见 SetCaptureHidden
            if (captureHidden)
            {
                this.Alpha = 0;
                return;
            }

            // 立绘单独听 PetShouldShow（设置页开着时图层留着，但立绘该藏还是藏）
            if (petContainer != null)
                petContainer.FadeTo(PetShouldShow ? 1f : 0f, 220, Easing.OutQuint);

            if (WantedVisible)
                this.FadeTo(targetAlpha, 220, Easing.OutQuint);
            else
                this.FadeOut(160, Easing.OutQuint);
        }

        /// <summary>
        /// 游戏当前需不需要她（由监视器按界面/模式决定）。
        /// 和「立绘常驻」一起决定最终显示与否，见 <see cref="refreshVisibility"/>。
        /// </summary>
        private bool wantedByGame;

        /// <summary>
        /// 立绘本身该不该出现（**不受设置页影响**）。
        /// 图层可见性和它分开：设置页开着时图层要留着（给气泡预览用），但立绘照旧听「立绘常驻」的。
        /// </summary>
        public bool PetShouldShow { get; private set; }

        /// <summary>上一次的 <see cref="PetShouldShow"/>，只在变化时打日志。</summary>
        private bool lastPetShouldShow;

        /// <summary>
        /// 重新算一次「到底该不该显示」：
        /// 游戏需要 **或** 立绘常驻 → 显示；但总开关关掉、或人在编辑器里 → 一律隐藏。
        /// </summary>
        public void refreshVisibility(bool logWhenShown = false)
        {
            try
            {
                // ⚠️ 用户明确要求：「立绘常驻」关掉之后，**选歌界面也不该出现她**。
                //    以前这里有个「评价选图时让她露面」的分支（wantedBySongSelect），
                //    结果常驻关了她在选歌界面照样杵着 —— 现在只认「游戏需要」和「立绘常驻」两个条件：
                //    没开常驻 ⇒ 只在打图 / 结算出现（这也是那个开关自己的说明）。
                bool petVisible = wantedByGame || config.PetAlwaysOn;

                // 总开关（快捷键 / 设置里的「启用桌宠」）关掉 → 无条件隐藏
                if (!config.Enabled)
                    petVisible = false;

                // 编辑器等界面：无条件藏起来（实测踩到过立绘漏进皮肤编辑器）
                if (Suppressed)
                    petVisible = false;

                // ★ 立绘本身**只按上面的规则**：用户明确要求「关了立绘常驻就不该还杵在那里」。
                //   但**图层**在设置页开着时要保持可见 —— 否则气泡预览会跟着一起透明。
                //   所以两者分开：图层可见 = 显示立绘 或（设置页开着 且 气泡没关）。
                bool visible = petVisible || (settingsPageOpen && config.BubbleEnabled);

                // 设置页开着且没开「立绘常驻」→ 立绘一律不显示（用户要求：关了常驻就不该还杵在那里）
                PetShouldShow = petVisible && !(settingsPageOpen && !config.PetAlwaysOn);

                // 立绘「显示 / 隐藏」是用户最在意的状态之一，变化时留一行日志（排查时一眼能看到）
                if (PetShouldShow != lastPetShouldShow)
                {
                    lastPetShouldShow = PetShouldShow;
                    SwaetLog.Log($"立绘{(PetShouldShow ? "显示" : "隐藏")}：" +
                                 $"立绘常驻={config.PetAlwaysOn} 设置页={settingsPageOpen} " +
                                 $"游戏需要={wantedByGame} 图层={WantedVisible}");

                    // ★ 用户要求：她**从屏幕上不见了，输入框也要跟着消失**（否则会「关不掉」）。
                    //   注意用 ForceClose：常驻模式下普通 Close() 是不给关的。
                    if (!PetShouldShow)
                    {
                        SwaetPlugin.Instance.Chat?.ForceClose();
                        sayBlockedLogged = false;
                    }
                }

                if (WantedVisible == visible)
                {
                    // 没变化也要套一次：透明度之类的改动要立刻生效
                    fadeToWanted();
                    return;
                }

                bool wasVisible = WantedVisible;
                WantedVisible = visible;

                if (visible)
                {
                    this.FadeTo(targetAlpha, 220, Easing.OutQuint);

                    if (logWhenShown && !wasVisible)
                    {
                        // 把实际几何打进日志，方便排查"看不见 / 位置不对"
                        float bubbleWidth = DrawWidth > 1
                            ? Math.Max(160, DrawWidth * (float)Math.Clamp(config.BubbleWidth, 0.05, 1.0))
                            : 0;

                        SwaetLog.Log($"立绘显示：屏幕={DrawWidth:F0}x{DrawHeight:F0} " +
                                     $"位置=({config.PetX:F2},{config.PetY:F2}) " +
                                     $"立绘尺寸={petSprite.Size.X:F0}x{petSprite.Size.Y:F0} " +
                                     $"气泡宽={bubbleWidth:F0}");
                    }
                }
                else
                {
                    this.FadeOut(160, Easing.OutQuint);
                }
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "切换立绘显示失败（已忽略）");
            }
        }

        public void SetVisible(bool visible)
        {
            wantedByGame = visible;
            refreshVisibility(logWhenShown: true);
        }

        /// <summary>
        /// **截图时把自己藏起来**（用户 2026-10-03 第 4 条：她读图时会在评论里评价**自己的立绘**，
        /// 因为「读图」截的是整个游戏画面，她自己也在里面）。
        ///
        /// 做法：临时把整个桌宠图层 alpha 置 0（**不**动 `wantedByGame`，恢复时照原样回来）。
        /// 用完必须立刻 `SetCaptureHidden(false)`。
        /// </summary>
        public void SetCaptureHidden(bool hidden)
        {
            try
            {
                captureHidden = hidden;
                captureHiddenAt = Time.Current;

                if (hidden)
                {
                    this.Alpha = 0;
                    return;
                }

                // ★ 用户 2026-10-23 第 2 条「时不时她会自动消失」的**根因就在这一行**：
                //   以前恢复时是直接按 wantedByGame 写死成 1 或 0 ——
                //   只要截图那一帧游戏"不特别需要"她（主菜单 / 选歌界面 + 立绘常驻），
                //   截完图她就变成 alpha=0；而 osu.Framework 对 Alpha=0 的 drawable
                //   **不再调用 Update()**（踩坑 #3）→ 她连自救的机会都没有，
                //   只能等下一次界面切换（GameplayWatcher 调 SetVisible）才冒出来。
                //   读图默认每 30 秒截一次，于是看起来就是"时不时消失一下又回来"。
                this.Alpha = WantedVisible ? targetAlpha : 0;
                fadeToWanted();
                refreshVisibility();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "截图时隐藏立绘失败（已忽略）");
            }
        }

        /// <summary>「她一直是透明的」从什么时候开始 / 已经补过几次 / 截图隐藏是从什么时候开始的。</summary>
        private double alphaZeroSince = -1;
        private int healCount;
        private double captureHiddenAt;

        /// <summary>
        /// **显示守护**：她该显示、却已经是透明（alpha≈0）时，自己补回来。
        ///
        /// 必须由**外部**每帧调（<see cref="SwaetIdle"/> 的 tick）：
        /// osu.Framework 对 <c>Alpha == 0</c> 的 drawable **不再调 Update()**（踩坑 #3），
        /// 所以她一旦透明就再也不会自己醒过来，只能等到下一次界面切换。
        /// </summary>
        public void HealIfInvisible()
        {
            try
            {
                double now = Time.Current;

                // ① 截图隐藏万一卡住（延时回调丢了 / 截图任务异常），最多 2.5 秒就强行松开，
                //    否则整层永远是 0 → 她彻底隐身，只能重启游戏（这是"消失"的最坏版本）。
                if (captureHidden && now - captureHiddenAt > 2500)
                {
                    captureHidden = false;
                    SwaetLog.Warn("[显示] 截图隐藏卡住了（超过 2.5 秒没恢复）→ 已自动松开");
                }

                if (!WantedVisible || !PetShouldShow || captureHidden)
                {
                    alphaZeroSince = -1;
                    return;
                }

                if (Alpha > 0.02f)
                {
                    alphaZeroSince = -1;

                    // ② 图层在、立绘却被藏起来了（petContainer=0）也补回来
                    if (petContainer != null && petContainer.Alpha <= 0.02f)
                        petContainer.FadeTo(1f, 200, Easing.OutQuint);

                    return;
                }

                if (alphaZeroSince < 0)
                    alphaZeroSince = now;

                // 连续透明 1.5 秒才算"真的丢了"：正常淡入淡出只要 160~220ms，
                // 不能去抢那段动画（否则每帧都在跟她自己的 FadeTo 打架）。
                if (now - alphaZeroSince < 1500)
                    return;

                alphaZeroSince = -1;
                healCount++;
                SwaetLog.Warn($"[显示] 她该在却一直是透明的（连续 1.5 秒 alpha≈0）→ 已自动补回来（第 {healCount} 次）");

                this.Alpha = targetAlpha;

                if (petContainer != null)
                    petContainer.Alpha = 1;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "自动补显示失败（已忽略）");
            }
        }

        /// <summary>截图隐藏标记（`refreshVisibility` 里要用，别让它把 alpha 又改回去）。</summary>
        private bool captureHidden;

        public void SetTalking(bool talking)
        {
            if (!config.TalkSprite)
                return;

            // ⚠️ 有表情（害羞 / 生气…）正在显示时不要抢：
            //    oc.py 里立绘优先级是 害羞 > 情绪 > 说话，不这样写的话
            //    摸头刚切出 plshy 就会被她开口说话顶成 plstand_talk。
            if (emotionTexture != null && Time.Current < emotionEndTime)
                return;

            try
            {
                setSprite(talking ? "plstand_talk" : "plstand");
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "切换说话立绘失败（已忽略）");
            }
        }

        /// <summary>
        /// 临时换个表情立绘，几秒后自动回到站立。
        ///
        /// <paramref name="delayMs"/> &gt; 0 时**先让她开口说话**、过一会儿才切表情
        /// （oc.py 的 TALK_BEFORE_EMOTION = 500ms），看起来才像「说着说着表情变了」。
        /// 摸头那种要即时反馈的传 0。
        /// </summary>
        public void ShowEmotion(string emotion, double seconds = SwaetEmotion.DurationMs / 1000, double delayMs = SwaetEmotion.BeforeEmotionMs)
        {
            try
            {
                if (delayMs > 0)
                {
                    // 说话立绘先顶上，表情延后
                    pendingEmotion = emotion;
                    pendingEmotionAt = Time.Current + delayMs;
                    pendingEmotionSeconds = seconds;
                    return;
                }

                applyEmotion(emotion, seconds);
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "切换表情立绘失败（已忽略）");
            }
        }

        private void applyEmotion(string emotion, double seconds)
        {
            // ⚠️ 这里要覆盖插件里**全部**的立绘，之前漏了 shy ——
            //    结果摸头切出来的是站立立绘（摸头害羞就是靠 plshy）。
            string name = emotion switch
            {
                "laugh" => "pllaugh",
                "angry" => "plangry",
                "sad" => "plsad",
                "shock" => "plshock",
                "shy" => "plshy",
                "sleep" => "plsleep",
                "grabbed" => "plgrabbed",
                "watching" => "plwatching",
                _ => "plstand"
            };

            emotionTexture = textures?.Get(name);
            emotionEndTime = Time.Current + seconds * 1000;

            if (emotionTexture != null)
                petSprite.Texture = emotionTexture;
        }

        /// <summary>待切换的表情（先说话、过后再换脸）。</summary>
        private string? pendingEmotion;
        private double pendingEmotionAt;
        private double pendingEmotionSeconds;

        /// <summary>到点了就把延后的表情换上。</summary>
        private void updatePendingEmotion()
        {
            if (pendingEmotion == null || Time.Current < pendingEmotionAt)
                return;

            string emotion = pendingEmotion;
            double seconds = pendingEmotionSeconds;

            pendingEmotion = null;
            applyEmotion(emotion, seconds);
            SwaetLog.Log($"立绘已切换：{textureNameOf(emotion)}");
        }

        private static string textureNameOf(string emotion) => emotion switch
        {
            "laugh" => "pllaugh",
            "angry" => "plangry",
            "sad" => "plsad",
            "shock" => "plshock",
            "shy" => "plshy",
            _ => "plstand"
        };

        private void setSprite(string name, bool instant = false)
        {
            if (!instant && currentSpriteName == name)
                return;

            currentSpriteName = name;
            currentTexture = textures?.Get(name);

            if (currentTexture != null)
                petSprite.Texture = currentTexture;

            updateSpriteSize();
        }

        private void updateSpriteSize()
        {
            var tex = emotionTexture ?? currentTexture;
            if (tex == null || DrawHeight <= 1)
                return;

            // 给一个正方形盒子 + FillMode.Fit，立绘自动按比例缩放
            float side = DrawHeight * (float)config.PetScaleClamped;
            petSprite.Size = new Vector2(Math.Max(8, side));

            // 水平翻转（把她放到右边时可以面朝中间）
            petSprite.Scale = new Vector2(config.PetFlipHorizontal ? -1f : 1f, 1f);
        }

        public void ApplyConfig()
        {
            try
            {
                updateSpriteSize();
                applyPositions();
                bubble.ApplyConfig();

                // 统一走可见性计算：总开关、立绘常驻、透明度都会在这里生效
                refreshVisibility(logWhenShown: true);

                // 设置页开着时，任何一次改动都把气泡预览顶回常驻状态
                // —— 拖「气泡微调」滑块走的就是这条路，所以位置变化能实时看到。
                if (settingsPageOpen)
                {
                    bubble.ShowPreview(bubble_preview_text);
                    previewShown = true;
                }
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "应用立绘设置失败（已忽略）");
            }
        }

        private void applyPositions()
        {
            float px = (float)Math.Clamp(config.PetX, 0, 1);
            float py = (float)Math.Clamp(config.PetY, 0, 1);

            // 至少让立绘的一半留在屏幕内，防止拖到看不见的地方
            if (DrawWidth > 1 && DrawHeight > 1 && petSprite != null && petSprite.Width > 0)
            {
                float halfW = petSprite.Width / 2f / DrawWidth;
                float halfH = petSprite.Height / 2f / DrawHeight;
                px = Math.Clamp(px, halfW * 0.5f, 1 - halfW * 0.5f);
                py = Math.Clamp(py, halfH * 0.5f, 1 - halfH * 0.5f);
            }

            petContainer.Position = new Vector2(px, py);

            // 气泡位置微调（设置里的两个滑块 / 也可以靠拖动，见 OnMouseMove）
            var bubbleOffset = new Vector2((float)config.BubbleOffsetX, (float)config.BubbleOffsetY);

            if (config.BubbleFollowPet)
            {
                float extra = DrawHeight * (float)config.PetScaleClamped * 0.5f + 70;
                bubble.RelativePositionAxes = Axes.None;
                bubble.Position = petContainer.Position * new Vector2(DrawWidth, DrawHeight) - new Vector2(0, extra) + bubbleOffset;
            }
            else
            {
                bubble.RelativePositionAxes = Axes.Both;
                bubble.Position = new Vector2((float)Math.Clamp(config.BubbleX, 0, 1), (float)Math.Clamp(config.BubbleY, 0, 1))
                                  + new Vector2(bubbleOffset.X / Math.Max(1, DrawWidth), bubbleOffset.Y / Math.Max(1, DrawHeight));
            }
        }

        // ==================== 说话 ====================

        /// <summary>
        /// 让她说一句。
        /// 返回 true 表示**真的说出来了**（气泡没关、而且她此刻在画面上）——
        /// 语音那边要照着这个返回值决定要不要念，不然会出现「人不在还出声」。
        /// </summary>
        public bool Say(string text)
        {
            if (!config.BubbleEnabled || string.IsNullOrWhiteSpace(text))
                return false;

            // ⚠️ 用户要求：她**从屏幕上消失之后不该再弹气泡、也不该说话**。
            //    图层隐藏（WantedVisible=false）或立绘被藏起来（设置页开着且没开常驻）都算「不在画面上」。
            if (!WantedVisible || !PetShouldShow)
            {
                if (!sayBlockedLogged)
                {
                    sayBlockedLogged = true;
                    SwaetLog.Log("她不在画面上，这次不弹气泡也不出声（图层可见=" + WantedVisible +
                                 "，立绘该显示=" + PetShouldShow + "）");
                }

                return false;
            }

            sayBlockedLogged = false;

            try
            {
                bubble.Say(text);
                SetTalking(true);
                punchScale();
                return true;
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "让她说话时出错（已忽略）");
                return false;
            }
        }

        /// <summary>「她不在画面上所以没说话」只提示一次，避免刷屏。</summary>
        private bool sayBlockedLogged;

        // ==================== 显示压制（编辑器） ====================

        /// <summary>强制隐藏 / 解除隐藏。谱面编辑器里必须调用 <c>SetSuppressed(true)</c>。</summary>
        public void SetSuppressed(bool suppressed)
        {
            Suppressed = suppressed;

            // 统一走一遍可见性计算：进编辑器立刻藏起来，出来后如果开了「立绘常驻」也会自己回来
            refreshVisibility(logWhenShown: suppressed == false);
        }

        // ==================== 单击 / 拖动 ====================

        /// <summary>
        /// 拖动结束时核对「跟手程度」。三个量都是**代码真正用到的**量：
        ///   • 鼠标位移 —— 屏幕空间（和 <c>ScreenSpaceDrawQuad</c> 同一个空间）；
        ///   • 局部位移 —— 写进 config 的 Position × DrawSize（也就是真正渲染出来的位置）；
        ///   • 屏幕/局部比 —— 两个空间的换算系数（同一个空间时 = 1.0）。
        /// 跟手比 = 局部位移 × 屏幕/局部比 ÷ 鼠标位移：
        ///   1.00 = 完全跟手 · 0.53 = 经典的「拖 100px 只走 53px」· 1.88 = 反而飞出去。
        /// </summary>
        private void logDragCheck(Vector2 mouseNow, Vector2 localNow)
        {
            try
            {
                Vector2 mouseDelta = mouseNow - dragStartMouseScreen;
                Vector2 localDelta = localNow - dragStartLocal;

                var quad = ScreenSpaceDrawQuad;
                float screenPerLocal = DrawWidth > 1 ? quad.Size.X / DrawWidth : 1f;

                float verdictX = Math.Abs(mouseDelta.X) > 1 ? localDelta.X * screenPerLocal / mouseDelta.X : float.NaN;
                float verdictY = Math.Abs(mouseDelta.Y) > 1 ? localDelta.Y * screenPerLocal / mouseDelta.Y : float.NaN;

                SwaetLog.Log($"拖动核对（{dragKind}）：鼠标屏幕位移=({mouseDelta.X:F0},{mouseDelta.Y:F0}) " +
                             $"局部位移=({localDelta.X:F0},{localDelta.Y:F0}) " +
                             $"屏幕空间={quad.Size.X:F0}x{quad.Size.Y:F0} 图层={DrawWidth:F0}x{DrawHeight:F0} " +
                             $"→ 跟手比 X={verdictX:F2} Y={verdictY:F2}（1.00 = 完全跟手）");
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "拖动核对失败（已忽略）");
            }
        }

        protected override bool OnMouseDown(MouseDownEvent e)
        {
            // 右键不再摸头：摸头改成「在她头上蹭」（和 oc.py 一样，见 pollHeadStroke）
            if (e.Button != osuTK.Input.MouseButton.Left)
                return false;

            // ⚠️ 两个「看不见就不该理」的判据都要带上：
            //    PetShouldShow —— 立绘被藏起来时（设置页开着 + 没开常驻）不该再吃鼠标/悬停；
            //    alpha > 0.01  —— 气泡淡出之后矩形还在，ReceivePositionalInputAt 照样返回 true，
            //                    于是在设置页里按住那块"空气"拖动会变成一个看不见的气泡拖动。
            bool onBubble = bubble.Alpha > 0.01f && bubble.ReceivePositionalInputAt(e.ScreenSpaceMousePosition);
            bool onPet = PetShouldShow && petSprite.ReceivePositionalInputAt(e.ScreenSpaceMousePosition);

            // Q 弹：鼠标碰到她就变大（先判这个，再处理拖动）
            updateHoverScale(onPet, e.ScreenSpaceMousePosition);

            // 「设置页里按下却没打中气泡」是最容易搞错的一步（气泡范围/alpha 到底是多少）→ 留一行日志
            if (settingsPageOpen && !onBubble)
            {
                var bq = bubble.ScreenSpaceDrawQuad;
                SwaetLog.Log($"设置页里按下 ({e.ScreenSpaceMousePosition.X:F0},{e.ScreenSpaceMousePosition.Y:F0})：" +
                             $"气泡 alpha={bubble.Alpha:F2} 气泡范围=({bq.TopLeft.X:F0},{bq.TopLeft.Y:F0})-({bq.BottomRight.X:F0},{bq.BottomRight.Y:F0})" +
                             (onPet ? " → 打中立绘" : " → 谁都没打中"));
            }

            if (onBubble)
            {
                draggingBubble = true;
                // ⚠️⚠️ 气泡的 Origin 是 **Centre**（SpeechBubble 构造里写的是 TopCentre，
                //      但 PetOverlay 里的对象初始化器把它覆盖成了 Centre）。
                //      所以参考点必须用**中心**：以前 X 用 Centre.X、Y 却用 TopLeft.Y ——
                //      X 不跳了，但按下去气泡会**往上跳半个高度**（实测：鼠标往下拖 150，
                //      气泡却整体上移了 129，跟手比 Y=-0.86）。
                var bubbleQuad = bubble.ScreenSpaceDrawQuad;
                dragOffset = bubbleQuad.Centre - e.ScreenSpaceMousePosition;

                dragKind = "气泡";
                dragStartMouseScreen = e.ScreenSpaceMousePosition;
                dragStartLocal = new Vector2((float)config.BubbleX * DrawWidth, (float)config.BubbleY * DrawHeight);
                SwaetLog.Log($"按住气泡开始拖动（alpha={bubble.Alpha:F2} 鼠标=({e.ScreenSpaceMousePosition.X:F0},{e.ScreenSpaceMousePosition.Y:F0})）");
                return true;
            }

            if (onPet)
            {
                // 记住按下的位置与时间：松开时用来区分「单击（开对话框）」和「拖动（挪位置）」
                petPressed = true;
                petPressPosition = e.ScreenSpaceMousePosition;
                petPressTime = Time.Current;

                draggingPet = config.AllowDrag;
                dragOffset = petContainer.ScreenSpaceDrawQuad.Centre - e.ScreenSpaceMousePosition;

                dragKind = "立绘";
                dragStartMouseScreen = e.ScreenSpaceMousePosition;
                dragStartLocal = new Vector2((float)config.PetX * DrawWidth, (float)config.PetY * DrawHeight);
                return true;
            }

            return false;
        }

        protected override bool OnMouseMove(MouseMoveEvent e)
        {
            if (!draggingPet && !draggingBubble)
                return false;

            // 拖到一半立绘被藏起来（例如设置页一开她就隐藏）→ 立刻作废，别拖一个看不见的东西
            if (draggingPet && !PetShouldShow)
            {
                draggingPet = false;
                petPressed = false;
                return false;
            }

            // 同理：气泡淡出之后就别再拖它了
            if (draggingBubble && bubble.Alpha <= 0.01f)
            {
                draggingBubble = false;
                return false;
            }

            // ⚠️⚠️ 两条分支都必须用**局部坐标**换算比例：Position 是按 DrawSize（逻辑 1365x768）
            //      解释的，而鼠标位置是屏幕空间（本机 2560x1440）—— 两者差 1.875 倍（实测被抓到）。
            //      立绘那条以前拿屏幕空间的 quad 大小去除，效果就是「拖 100px 只走 53px」。
            var target = e.ScreenSpaceMousePosition + dragOffset;
            var local = ToLocalSpace(target);

            var relative = new Vector2(
                Math.Clamp(local.X / Math.Max(1, DrawWidth), 0, 1),
                Math.Clamp(local.Y / Math.Max(1, DrawHeight), 0, 1));

            if (draggingPet)
            {
                config.PetX = relative.X;
                config.PetY = relative.Y;
                petContainer.Position = relative;
                if (config.BubbleFollowPet)
                    applyPositions();
            }
            else
            {
                // 拖动给的是**视觉位置**，而 BubbleX/BubbleY 是「加偏移之前」的位置 ——
                // 不把偏移减掉的话，拖完她一松手气泡就会自己跳一个偏移量。
                config.BubbleX = Math.Clamp(relative.X - config.BubbleOffsetX / Math.Max(1, DrawWidth), 0, 1);
                config.BubbleY = Math.Clamp(relative.Y - config.BubbleOffsetY / Math.Max(1, DrawHeight), 0, 1);
                bubble.RelativePositionAxes = Axes.Both;
                bubble.Position = relative;
                config.BubbleFollowPet = false;
            }

            return true;
        }

        protected override void OnMouseUp(MouseUpEvent e)
        {
            bool wasPressedOnPet = petPressed;
            bool wasDraggingPet = draggingPet;
            bool wasDraggingBubble = draggingBubble;

            draggingPet = false;
            draggingBubble = false;
            petPressed = false;

            if (wasDraggingBubble)
            {
                logDragCheck(e.ScreenSpaceMousePosition,
                    new Vector2((float)config.BubbleX * DrawWidth, (float)config.BubbleY * DrawHeight));
                SwaetPlugin.Instance.NotifyConfigChanged();
                return;
            }

            if (!wasPressedOnPet)
                return;

            float moved = (e.ScreenSpaceMousePosition - petPressPosition).Length;
            bool isClick = moved < click_slop && Time.Current - petPressTime < click_max_ms;

            if (isClick)
            {
                // ★ 单击她本人：默认是开关对话框；开了「对话常驻」就只是把光标放回输入框
                if (config.ChatAlwaysOn)
                {
                    SwaetLog.Log("单击立绘 → 聚焦对话输入框（对话常驻）");
                    SwaetPlugin.Instance.Chat?.FocusInput();
                }
                else
                {
                    SwaetLog.Log("单击立绘 → 开关对话输入框");
                    SwaetPlugin.Instance.ToggleChat();
                }
            }
            else if (wasDraggingPet)
            {
                logDragCheck(e.ScreenSpaceMousePosition,
                    new Vector2((float)config.PetX * DrawWidth, (float)config.PetY * DrawHeight));
                SwaetPlugin.Instance.NotifyConfigChanged();
            }
        }
    }
}
