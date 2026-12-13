using System;
using System.Collections.Generic;
using System.Linq;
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
        /// 主侧边栏是否开着。侧边栏和自由立绘 / 自由气泡**互斥**：
        /// 侧边栏一开，自由层整体淡出；关掉后自由立绘按原规则恢复。
        /// </summary>
        private bool sidebarOpen;

        public void SetSidebarOpen(bool open)
        {
            if (sidebarOpen == open)
                return;

            sidebarOpen = open;

            if (open)
            {
                bubble.HideNow();
                // 自由层立即消失：不等 FadeOut，避免滑入的 380ms 里和侧边栏同屏。
                this.Alpha = 0;
            }

            refreshVisibility();

            SwaetLog.Log(open
                ? "主侧边栏打开 → 自由立绘 / 自由气泡收起"
                : "主侧边栏关闭 → 自由立绘 / 气泡恢复（按常驻与游戏状态）");
        }

        private Container petContainer = null!;
        private Sprite petSprite = null!;
        private Sprite transitionSprite = null!;
        private Sprite blinkFace = null!;
        private SpeechBubble bubble = null!;

        /// <summary>
        /// 当前立绘的「身体命中网格」：只有人物像素才算碰到她。
        /// 用户 2026-11-21：透明框会挡住游戏里的按钮，所以鼠标判定要缩小到身体。
        /// </summary>
        private SwaetHitMask? hitMask;

        /// <summary>这张命中网格对应的贴图名（换表情 / 换装时重算）。</summary>
        private string hitMaskName = "";

        /// <summary>表情切换的连号：后一次切换会取消前一次还没落地的定时器。</summary>
        private int spriteTransitionSerial;

        /// <summary>常态呼吸 / 轻微摇摆用的时间（秒）。</summary>
        private float idleSeconds;

        /// <summary>下一次眨眼的时间 / 眨眼脸层纹理。</summary>
        private double nextBlinkAt;
        private Texture? blinkTexture;

        private Texture? currentTexture;
        private string currentSpriteName = "plstand";

        /// <summary>当前装扮（default / night / sailor / cardigan / casual）。</summary>
        private string currentOutfitId = SwaetOutfits.Default;

        /// <summary>
        /// 当前站姿：hip = 一手叉腰原图；proud = 得意叉腰；coy = 装乖背手。
        /// 用户 2026-12-12：只做站姿，表情不符合姿势时切回常态。
        /// </summary>
        private string currentPoseId = SwaetPoses.Hip;

        /// <summary>上一套站姿（轮换时用来避免在两套之间来回弹）。</summary>
        private string previousPoseId = SwaetPoses.Hip;

        /// <summary>下一次检查「要不要换个站姿」的时间。</summary>
        private double nextPoseCheck;

        /// <summary>上次换站姿的时间（换太勤会抖）。</summary>
        private double lastPoseChangeAt;

        /// <summary>下一次检查“是不是该换装”的时间。</summary>
        private double nextOutfitCheck;

        private Texture? emotionTexture;
        private string? emotionSpriteName;
        private double emotionEndTime;

        /// <summary>当前装扮 id（侧边栏 / 调试用）。</summary>
        public string CurrentOutfitId => currentOutfitId;

        /// <summary>当前站姿 id（侧边栏摸身体时要用同一套判定区）。</summary>
        public string CurrentPoseId => currentPoseId;

        /// <summary>
        /// 立绘纹理变了（说话 / 表情 / 表情结束回到站立）就通知订阅者。
        /// v0.5 的侧边栏头像用这个和自由立绘保持同一张脸，而不是各画各的。
        /// </summary>
        public event Action<string>? PortraitChanged;

        /// <summary>当前真正显示的立绘资源名（表情优先于说话 / 站立）。</summary>
        public string CurrentTextureName => ResolvePortrait(
            emotionTexture != null && Time.Current < emotionEndTime
                ? emotionSpriteName ?? currentSpriteName
                : currentSpriteName);

        /// <summary>按当前站姿解析资源名；姿势没画这个状态时退回默认叉腰。</summary>
        private string ResolvePortrait(string state)
        {
            return SwaetOutfits.ResolveTexture(currentOutfitId, state, currentPoseId);
        }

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

        // ==================== 摸摸：身体部位蹭动判定 ====================
        // 用户 2026-11-15：各个部位被摸时要有对话，而且**阈值要调高、防误触**。
        //
        // 判定不再只看“在头上划了多远”，而是四道门一起过：
        //   ① 光标必须一直落在同一个部位里（离开就重置）；
        //   ② 累计位移 ≥ 立绘高度 × 部位阈值（头 0.72，小部位 0.26~0.48）；
        //   ③ 至少出现 1 次明确的左右/上下反向（直线划过不算“摸”）；
        //   ④ 持续 ≥ 380ms，且距上次摸（全局 3.5s / 同部位 7s）够久。
        //
        // 这样鼠标只是从她身上划过去、或者轻微抖一下，都不会误触。

        /// <summary>触发一次之后的全局冷却（毫秒）。</summary>
        private const double pet_cooldown_ms = 3500;

        /// <summary>同一个部位再次触发的冷却（毫秒）。</summary>
        private const double pet_part_cooldown_ms = 7000;

        /// <summary>离开部位时累计位移的衰减速度（每秒）。</summary>
        private const double pet_decay_per_second = 900;

        /// <summary>一次“摸”至少要持续的毫秒数。</summary>
        private const double pet_min_ms = 380;

        /// <summary>至少要几次明确的反向，才算来回蹭。</summary>
        private const int pet_direction_changes = 1;

        private string? strokePart;
        private double strokeDistance;
        private double strokeStartedAt;
        private Vector2? lastStrokeSample;
        private double lastPetTime;
        private int strokeDirectionChanges;
        private int lastStrokeSignX;
        private int lastStrokeSignY;

        private readonly Dictionary<string, double> lastPartPetTime = new();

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
        /// 真正的拦截由 <see cref="Contains"/> 做：只有落在她身上 / 气泡上才算这个图层吃鼠标。
        /// </summary>
        public override bool HandlePositionalInput => true;

        /// <summary>
        /// 只在她**身上**或气泡上「存在」——这是修「透明框挡住游戏点击」的关键。
        ///
        /// 整层是 <c>RelativeSizeAxes.Both</c>，默认 <c>Contains</c> 对整个屏幕都返回 true，
        /// 于是立绘周围那一大片透明区也参与输入队列：游戏里的按钮 / 滑条 / 选歌点下去先碰到我们，
        /// 要等 <c>OnMouseDown</c> 返回 false 才轮到下面 —— 实际体验就是「被透明框挡了一下」。
        /// 现在直接用 alpha 网格判身体，透明区从一开始就不在输入队列里。
        /// </summary>
        public override bool Contains(Vector2 screenSpacePos)
        {
            if (!base.Contains(screenSpacePos))
                return false;

            // 气泡是另一块矩形，单独放行（淡出后矩形还在，用 alpha 挡掉）
            if (bubble != null && bubble.Alpha > 0.01f && bubble.ReceivePositionalInputAt(screenSpacePos))
                return true;

            return HitPet(screenSpacePos);
        }

        /// <summary>
        /// 屏幕坐标是不是落在**人物身体**上（不是整张 2048 透明图）。
        ///
        /// <c>ToLocalSpace</c> 会把翻转 / 旋转 / Q 弹缩放都算进去，所以这里只做 0~1 归一化 + 查网格。
        /// 网格还没算出来（纹理刚换、解码失败）时返回 true —— 宁可整块可点，也不能让她点不到。
        /// </summary>
        private bool HitPet(Vector2 screenSpacePos)
        {
            try
            {
                if (!PetShouldShow || petSprite?.Texture == null || petSprite.Alpha <= 0.01f)
                    return false;

                Vector2 size = petSprite.DrawSize;

                if (size.X <= 1 || size.Y <= 1)
                    return true;

                Vector2 local = petSprite.ToLocalSpace(screenSpacePos);
                double u = local.X / size.X;
                double v = local.Y / size.Y;

                SwaetHitMask? mask = currentHitMask();
                return mask == null || mask.Hit(u, v);
            }
            catch
            {
                return true;
            }
        }

        /// <summary>当前表情 / 装扮对应的命中网格（按贴图名缓存，换表情才重算一次）。</summary>
        private SwaetHitMask? currentHitMask()
        {
            if (textures == null)
                return null;

            string stateName = emotionTexture != null && emotionSpriteName != null
                ? emotionSpriteName
                : currentSpriteName;

            string resolved = ResolvePortrait(stateName);

            if (resolved == hitMaskName && hitMask != null)
                return hitMask;

            hitMaskName = resolved;
            hitMask = textures.Mask(resolved);
            return hitMask;
        }

        /// <summary>语音播报（阿里云 CosyVoice），由设置里的开关控制。</summary>
        public SwaetTts? Tts { get; private set; }

        /// <summary>最近一次真的说出口的台词（用来判断“这句语音播完了”，别去收错气泡）。</summary>
        private string lastSaidText = string.Empty;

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
                    Children = new Drawable[]
                    {
                        petSprite = new Sprite
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            // ⚠️ 必须用绝对尺寸：如果开 RelativeSizeAxes 再把 Size 设成像素值，
                            // osu.Framework 会把像素当倍数（立绘会变成几百倍大）
                            FillMode = FillMode.Fit,
                        },
                        // 换表情时新表情从 0 淡入，身体保持不透明垫在下面；两张身体像素完全一样
                        transitionSprite = new Sprite
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            FillMode = FillMode.Fit,
                            Alpha = 0,
                        },
                        // 眨眼只盖眼睛（透明脸层），嘴和身体保持当前状态
                        blinkFace = new Sprite
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            FillMode = FillMode.Fit,
                            Alpha = 0,
                        },
                    },
                },
                bubble = new SpeechBubble(config)
                {
                    RelativePositionAxes = Axes.Both,
                    Anchor = Anchor.TopLeft,
                    Origin = Anchor.Centre,
                }
            };

            setSprite("plstand", instant: true);
            currentOutfitId = SwaetOutfits.Pick(config.Favor, config.OutfitOverride, DateTime.Now);
            setSprite("plstand", instant: true, force: true);
            applyPositions();

            // 语音自然播完 → 气泡不用再傻等 HoldSeconds，紧跟着收掉。
            if (Tts != null)
                Tts.Finished += onVoiceFinished;
        }

        /// <summary>语音播完：把这一句的气泡收掉（只收「当前气泡就是刚念的那句」的情况）。</summary>
        private void onVoiceFinished(string text)
        {
            try
            {
                if (bubble == null || lastSaidText.Length == 0)
                    return;

                if (!string.Equals(text, lastSaidText, StringComparison.Ordinal)
                    || !string.Equals(bubble.Text, lastSaidText, StringComparison.Ordinal))
                    return;

                bubble.HideSoon();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "语音结束后收气泡失败（已忽略）");
            }
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            blinkTexture = textures?.Get("plblink_face");
            nextBlinkAt = Time.Current + 5000;

            updateSpriteSize();
            applyPositions();
            WantedVisible = false;
            Alpha = 0;

            // 启动时允许按当前心情直接选一次站姿（只影响第一次，之后仍受 3 分钟冷却限制）
            lastPoseChangeAt = Time.Current - 180_000;

            // 开了「立绘常驻」就一进游戏就显示（主菜单/选歌界面也能看到她并拖动）
            if (config.PetAlwaysOn)
                SetVisible(true);
        }

        protected override void Update()
        {
            base.Update();

            // ⚠️ 插件的任何异常都绝不能逃进游戏主循环：否则 lazer 会把插件标记为 broken 并直接崩掉。
            try
            {
                updateSpriteSize();
                updateIdleMotion();
                updateBlink();

                // 气泡宽度由外层统一决定（不能用气泡自身的 DrawWidth，否则会每帧自我缩小）
                if (bubble != null && DrawWidth > 1)
                    bubble.Width = Math.Max(160, DrawWidth * (float)Math.Clamp(config.BubbleWidth, 0.05, 1.0));

                TickPortraitState();

                pollPetStroke();

                // Q 弹：每帧查一次鼠标有没有压在她身上
                // （原来靠 OnMouseMove，那个只有按下拖动时才来，所以「碰到变大」一直没生效）
                // ⚠️ 立绘隐藏时（设置页开着 + 没开常驻）必须判成「没碰到」——
                //    否则她会偷偷放大，而且看不见的立绘不该再吃鼠标/响应悬停。
                var mouse = GetContainingInputManager()?.CurrentState?.Mouse;
                if (mouse != null && petSprite != null)
                    updateHoverScale(HitPet(mouse.Position), mouse.Position);
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "立绘层更新异常（已忽略）");
            }
        }

        // ==================== 摸摸：身体部位蹭动判定 ====================

        /// <summary>
        /// 每帧看一遍鼠标：在同一个身体部位里来回蹭够了才判定一次。
        ///
        /// ⚠️ 故意用「每帧读输入状态」而不是 OnMouseMove：
        ///    OnMouseMove 只能拿到落在这个控件上的事件，而且在 Alpha=0（她隐藏）时
        ///    整个 Update 都不会跑 —— 正好符合「看不见就摸不到」。
        /// </summary>
        private void pollPetStroke()
        {
            // 看不见就别摸：立绘隐藏时（设置页一开就藏起来）不该再响应，
            // 否则对着空白处划两下也会触发。
            if (!PetShouldShow)
            {
                resetPetStroke();
                return;
            }

            var inputManager = GetContainingInputManager();

            if (inputManager == null)
                return;

            Vector2 cursor = inputManager.CurrentState.Mouse.Position;
            var quad = petSprite.ScreenSpaceDrawQuad;

            if (quad.Width <= 1 || quad.Height <= 1)
            {
                resetPetStroke();
                lastStrokeSample = cursor;
                return;
            }

            bool inside = cursor.X >= quad.TopLeft.X && cursor.X <= quad.BottomRight.X
                          && cursor.Y >= quad.TopLeft.Y && cursor.Y <= quad.BottomRight.Y;

            if (!inside)
            {
                resetPetStroke();
                lastStrokeSample = cursor;
                return;
            }

            double u = (cursor.X - quad.TopLeft.X) / quad.Width;
            double v = (cursor.Y - quad.TopLeft.Y) / quad.Height;

            if (config.PetFlipHorizontal)
                u = 1 - u;

            var zone = SwaetPetting.HitTest(u, v, currentPoseId);

            if (zone == null)
            {
                resetPetStroke();
                lastStrokeSample = cursor;
                return;
            }

            // 换部位 = 重新开始，之前蹭的距离不带到新部位上
            if (strokePart != zone.Id)
            {
                strokePart = zone.Id;
                strokeDistance = 0;
                strokeStartedAt = Time.Current;
                strokeDirectionChanges = 0;
                lastStrokeSignX = 0;
                lastStrokeSignY = 0;
                lastStrokeSample = cursor;
                return;
            }

            if (!lastStrokeSample.HasValue)
            {
                lastStrokeSample = cursor;
                return;
            }

            Vector2 delta = cursor - lastStrokeSample.Value;
            lastStrokeSample = cursor;

            double d = delta.Length;
            double maxStep = Math.Max(60, quad.Height * 0.55);

            // 单帧位移过大 → 光标瞬移（切窗口之类），不计入
            if (d >= 2 && d < maxStep)
            {
                strokeDistance += d;

                int signX = Math.Abs(delta.X) >= 2 ? Math.Sign(delta.X) : 0;
                int signY = Math.Abs(delta.Y) >= 2 ? Math.Sign(delta.Y) : 0;

                if (signX != 0)
                {
                    if (lastStrokeSignX != 0 && signX != lastStrokeSignX)
                        strokeDirectionChanges++;

                    lastStrokeSignX = signX;
                }

                if (signY != 0)
                {
                    if (lastStrokeSignY != 0 && signY != lastStrokeSignY)
                        strokeDirectionChanges++;

                    lastStrokeSignY = signY;
                }
            }

            double threshold = quad.Height * zone.ThresholdRatio;
            bool accepted = config.Favor >= zone.FavorRequired;

            // 好感不够时不是完全没反应，而是要求更“认真”的蹭法（少误触、也少被拒绝刷屏）
            if (!accepted)
            {
                threshold *= 1.35;
                if (strokeDirectionChanges < pet_direction_changes + 1)
                    return;
            }

            if (strokeDistance < threshold
                || strokeDirectionChanges < pet_direction_changes
                || Time.Current - strokeStartedAt < pet_min_ms
                || Time.Current - lastPetTime < pet_cooldown_ms)
            {
                return;
            }

            if (lastPartPetTime.TryGetValue(zone.Id, out double lastPart)
                && Time.Current - lastPart < pet_part_cooldown_ms)
            {
                return;
            }

            lastPetTime = Time.Current;
            lastPartPetTime[zone.Id] = Time.Current;

            double traveled = strokeDistance;
            int changes = strokeDirectionChanges;
            resetPetStroke();

            SwaetLog.Log($"在她「{zone.Name}」上蹭了 {traveled:F0}px / 反向 {changes} 次 → 判定抚摸" +
                         $"（好感 {config.Favor}，门槛 {zone.FavorRequired}，{(accepted ? "接受" : "拒绝")}）");

            SwaetPlugin.Instance.PetBodyPart(zone.Id);
        }

        private void resetPetStroke()
        {
            strokePart = null;
            strokeDistance = 0;
            strokeStartedAt = 0;
            strokeDirectionChanges = 0;
            lastStrokeSignX = 0;
            lastStrokeSignY = 0;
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

        /// <summary>
        /// 常态动效：呼吸（轻微缩放）+ 上下浮 + 极慢摇摆。
        /// 只动立绘自身，不动 petContainer —— 拖动 / Q 弹 / 吸附的坐标逻辑完全不受影响。
        /// </summary>
        private void updateIdleMotion()
        {
            idleSeconds += (float)(Time.Elapsed / 1000.0);

            float bob = MathF.Sin(idleSeconds * 1.7f) * 2.2f;
            float sway = MathF.Sin(idleSeconds * 0.65f) * 0.35f;
            float breathe = 1f + MathF.Sin(idleSeconds * 1.7f + 0.5f) * 0.006f;
            float flip = config.PetFlipHorizontal ? -1f : 1f;
            var scale = new Vector2(flip * breathe, breathe);

            petSprite.Y = bob;
            petSprite.Rotation = sway;
            petSprite.Scale = scale;

            transitionSprite.Y = bob;
            transitionSprite.Rotation = sway;
            transitionSprite.Scale = scale;

            blinkFace.Y = bob;
            blinkFace.Rotation = sway;
            blinkFace.Scale = scale;
        }

        /// <summary>偶尔眨一下眼：只盖眼睛的透明脸层，不动嘴和身体。</summary>
        private void updateBlink()
        {
            if (!PetShouldShow || blinkTexture == null || Time.Current < nextBlinkAt)
                return;

            nextBlinkAt = Time.Current + 4200 + Random.Shared.Next(3000);

            // 眨眼层只对齐了原始站姿的脸；其它装扮/表情/站姿的眼睛位置和形状不同，叠上去会错位。
            if (currentPoseId != SwaetPoses.Hip
                || currentOutfitId != SwaetOutfits.Default
                || currentSpriteName is not ("plstand" or "plstand_talk"))
                return;

            blinkFace.Texture = blinkTexture;
            blinkFace.Alpha = 0;
            blinkFace.FadeTo(1, 45, Easing.OutQuint);

            Scheduler.AddDelayed(() => blinkFace?.FadeTo(0, 85, Easing.OutQuint), 110);
        }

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

                // 侧边栏打开时，自由立绘 / 自由气泡整体让位（两组互斥）。
                bool freeVisible = petVisible && !sidebarOpen;

                bool visible = freeVisible;
                PetShouldShow = freeVisible;

                if (PetShouldShow != lastPetShouldShow)
                {
                    lastPetShouldShow = PetShouldShow;
                    SwaetLog.Log($"自由立绘{(PetShouldShow ? "显示" : "隐藏")}：" +
                                 $"立绘常驻={config.PetAlwaysOn} 侧边栏={sidebarOpen} " +
                                 $"游戏需要={wantedByGame} 图层={WantedVisible}");

                    if (!PetShouldShow)
                        sayBlockedLogged = false;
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
                // ★ 2026-11-21（用户：「加入情绪感，跟随表情变化」）：
                //   表情是延后 500ms 才换的，但语音是现在就要合成的 —— 所以这里先把情绪告诉 TTS，
                //   让「声音」和「等会儿要变的脸」对上，而不是用上一张脸的情绪。
                if (Tts != null)
                    Tts.CurrentEmotion = emotion;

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

            string state = SwaetPoses.Normalize(name);

            // ★ 用户 2026-12-12：这个姿势没画这个表情 / 情绪不符合姿势时，切回合适的站姿，
            //   不硬套。比如得意叉腰没有「害羞」，摸头会切到装乖背手。
            if (!SwaetPoses.Supports(currentPoseId, state))
            {
                string? pick = SwaetPoses.PickForEmotion(emotion);

                if (pick != null && pick != currentPoseId)
                    SetPose(pick);
            }

            emotionTexture = textures?.Get(ResolvePortrait(name));
            emotionSpriteName = name;
            emotionEndTime = Time.Current + seconds * 1000;

            if (Tts != null)
                Tts.CurrentEmotion = emotion;

            if (emotionTexture != null)
                petSprite.Texture = emotionTexture;

            PortraitChanged?.Invoke(ResolvePortrait(name));
        }

        /// <summary>
        /// 换站姿（叉腰 / 得意 / 装乖）。只在图真的存在时切；
        /// 换之前清掉摸到一半的判定，避免判定区在手下突然挪位。
        /// </summary>
        public void SetPose(string? poseId)
        {
            if (!SwaetPoses.IsKnown(poseId) || poseId == currentPoseId)
                return;

            try
            {
                string old = currentPoseId;
                previousPoseId = old;
                currentPoseId = poseId!;
                lastPoseChangeAt = Time.Current;
                resetPetStroke();

                // 旧表情跟旧姿势绑定；新姿势由外层 applyEmotion 重新给，
                // 这里先清掉，避免 SetPose 反过来又调 applyEmotion 造成递归。
                emotionTexture = null;
                emotionSpriteName = null;

                SwaetLog.Log($"站姿：{SwaetPoses.Get(old).Name} → {SwaetPoses.Get(currentPoseId).Name}");

                setSprite(currentSpriteName, instant: false, force: true);
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "换站姿失败（已忽略）");
            }
        }

        /// <summary>待切换的表情（先说话、过后再换脸）。</summary>
        private string? pendingEmotion;
        private double pendingEmotionAt;
        private double pendingEmotionSeconds;

        /// <summary>
        /// 推进表情的「到点切换 / 到点结束」。
        ///
        /// ⚠️ 必须能被侧边栏单独调用：侧边栏展开时本图层 <c>Alpha = 0</c>，
        /// osu.Framework 会把它判成 IsPresent=false，整个 <see cref="Update"/> 都不再跑。
        /// 以前把计时写死在 Update 里，结果侧边栏一开，500ms 的延后表情永远不落地，
        /// 头像就一直停在旧表情上（真机日志：展开期间只有「表情：…」，没有「立绘已切换」）。
        /// </summary>
        public void TickPortraitState()
        {
            try
            {
                TickOutfit();

                if (emotionTexture != null && Time.Current >= emotionEndTime)
                {
                    emotionTexture = null;
                    emotionSpriteName = null;

                    if (Tts != null)
                        Tts.CurrentEmotion = null;

                    setSprite(currentSpriteName, instant: true);
                }

                // 说话时点的表情：到点了才换上去
                updatePendingEmotion();

                // 闲着的时候让站姿跟着心情换（叉腰 / 得意 / 装乖）
                TickPose();
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "推进表情状态失败（已忽略）");
            }
        }

        /// <summary>
        /// 每两分钟看一眼：她这会儿闲着、没有表情、没有在说话、也没在打图时，换一次站姿。
        ///
        /// 用户 2026-12-12：「让她的三个姿势都能出现，现在只有一个姿势」——
        /// 以前只按心情挑，心情长期停在害羞 / 平静就会一直卡在同一套。
        /// 现在：心情有明显偏向就用心情那套；没有偏向、或偏向的正好是当前这套，
        /// 就按「叉腰 → 得意 → 装乖」轮换，保证三套都能轮到。
        /// </summary>
        private void TickPose()
        {
            if (Time.Current < nextPoseCheck)
                return;

            nextPoseCheck = Time.Current + 1000;

            // 侧边栏展开时自由立绘是隐藏的（WantedVisible=false），但侧边栏那张全身像
            // 还在用同一套姿势 —— 所以这里不能按「自由立绘可见」来拦，否则开着侧边栏
            // 就永远卡在同一个姿势（用户实测：「现在只有一个姿势」）。
            if (petSprite?.Texture == null)
                return;

            if (emotionTexture != null && Time.Current < emotionEndTime)
                return;

            if (pendingEmotion != null || strokePart != null)
                return;

            if (currentSpriteName != "plstand")
                return;

            if (SwaetPlugin.Instance?.Watcher?.InGameplay == true)
                return;

            if (SwaetPlugin.Instance?.Brain?.Busy == true)
                return;

            if (Time.Current - lastPoseChangeAt < 120_000)
                return;

            string moodPick = SwaetPoses.PickForMood(
                SwaetMood.ScoreOf("happy"),
                SwaetMood.ScoreOf("shy"),
                SwaetMood.ScoreOf("annoyed"),
                SwaetMood.ScoreOf("down"),
                SwaetMood.ScoreOf("tired"),
                SwaetMood.ScoreOf("worried"),
                SwaetMood.ScoreOf("eager"));

            // 心情有偏向就用心情那套；但不能和当前 / 上一套重复，否则轮换，
            // 保证三套都会出现（心情长期停在害羞时也不会只剩装乖）。
            string pick = SwaetPoses.PickForIdle(currentPoseId, previousPoseId, moodPick);

            if (pick == currentPoseId)
                return;

            if (Random.Shared.NextDouble() > 0.55)
                return;

            SetPose(pick);
        }

        /// <summary>
        /// 每秒核对一次“现在该穿哪套”：到 22 点换睡衣、到 6 点换回日常、
        /// 好感涨过门槛时也会自己换。侧边栏开着时本图层不 Update，
        /// 所以 Sidebar 每帧调 <see cref="TickPortraitState"/> 也会顺带跑到这里。
        /// </summary>
        private void TickOutfit()
        {
            if (Time.Current < nextOutfitCheck)
                return;

            nextOutfitCheck = Time.Current + 1000;

            string picked = SwaetOutfits.Pick(config.Favor, config.OutfitOverride, DateTime.Now);

            if (picked != currentOutfitId)
                RefreshOutfit();
        }

        /// <summary>
        /// 立刻按当前好感 / 时间 / 玩家指定重算装扮。
        /// force=true 用于玩家按快捷键强制切同一套（例如从 auto 切到 auto 也要刷新）。
        /// </summary>
        public void RefreshOutfit(bool force = false)
        {
            try
            {
                string picked = SwaetOutfits.Pick(config.Favor, config.OutfitOverride, DateTime.Now);

                if (!force && picked == currentOutfitId)
                    return;

                string old = currentOutfitId;
                currentOutfitId = picked;

                SwaetLog.Log($"换装：{SwaetOutfits.DisplayName(old)} → {SwaetOutfits.DisplayName(picked)}" +
                             $"（好感 {config.Favor}，{DateTime.Now:HH:mm}）");

                // 换装是整只身体变了：直接换贴图（instant），避免旧衣服半透明叠在新衣服上。
                setSprite(currentSpriteName, instant: true, force: true);

                if (emotionTexture != null && Time.Current < emotionEndTime && emotionSpriteName != null)
                {
                    double remaining = Math.Max(0.15, (emotionEndTime - Time.Current) / 1000.0);
                    applyEmotion(emotionSpriteName, remaining);
                }

                PortraitChanged?.Invoke(CurrentTextureName);
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "换装失败（已忽略）");
            }
        }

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
            "sleep" => "plsleep",
            "grabbed" => "plgrabbed",
            "watching" => "plwatching",
            _ => "plstand"
        };

        private void setSprite(string name, bool instant = false, bool force = false)
        {
            if (!force && !instant && currentSpriteName == name)
                return;

            currentSpriteName = name;
            string resolved = ResolvePortrait(name);
            var tex = textures?.Get(resolved);

            // 资源缺失（新姿势图还没画 / 名字写错）：退回默认姿势，别让立绘消失
            if (tex == null && currentPoseId != SwaetPoses.Hip)
            {
                SwaetLog.Warn($"站姿图缺失：{resolved} → 退回默认叉腰");
                currentPoseId = SwaetPoses.Hip;
                resolved = ResolvePortrait(name);
                tex = textures?.Get(resolved);
            }

            if (tex == null)
                return;

            currentTexture = tex;

            if (instant)
            {
                // 初始化 / 表情结束回站立：不走淡化，避免启动时闪一下
                spriteTransitionSerial++;
                petSprite.Texture = tex;
                petSprite.Alpha = 1;
                transitionSprite.Alpha = 0;
            }
            else
            {
                // 身体在站立表情里是同一张图，只叠一层新表情淡入，
                // 看上去就是“只有表情在变”，不会整只跳一下。
                // 换装时整只身体不同，同样用“旧身体垫底 + 新装扮淡入”，不会闪白。
                int serial = ++spriteTransitionSerial;

                // ⚠️ 旧身体不能跟着淡出：两层半透明叠在一起会让整只立绘短暂变透，
                //    深色背景上就是一次 100ms 的闪。身体保持不透明垫在下面，
                //    只让新表情层淡入；淡入完成后直接换贴图。
                petSprite.Alpha = 1;
                transitionSprite.Texture = tex;
                transitionSprite.Alpha = 0;
                transitionSprite.Scale = petSprite.Scale;
                transitionSprite.FadeTo(1, 110, Easing.OutQuint);

                Scheduler.AddDelayed(() =>
                {
                    if (serial != spriteTransitionSerial)
                        return;

                    petSprite.Texture = tex;
                    petSprite.Alpha = 1;
                    transitionSprite.Alpha = 0;
                }, 125);
            }

            updateSpriteSize();
            PortraitChanged?.Invoke(resolved);
        }

        private void updateSpriteSize()
        {
            var tex = emotionTexture ?? currentTexture;
            if (tex == null || DrawHeight <= 1)
                return;

            // 给一个正方形盒子 + FillMode.Fit，立绘自动按比例缩放
            float side = Math.Max(8, DrawHeight * (float)config.PetScaleClamped);
            var size = new Vector2(side);

            petSprite.Size = size;
            transitionSprite.Size = size;
            blinkFace.Size = size;

            // 水平翻转（把她放到右边时可以面朝中间）
            var flip = new Vector2(config.PetFlipHorizontal ? -1f : 1f, 1f);

            petSprite.Scale = flip;
            transitionSprite.Scale = flip;
            blinkFace.Scale = flip;
        }

        public void ApplyConfig()
        {
            try
            {
                updateSpriteSize();
                applyPositions();
                bubble.ApplyConfig();
                RefreshOutfit();

                // 统一走可见性计算：总开关、立绘常驻、透明度、侧边栏互斥都会在这里生效
                refreshVisibility(logWhenShown: true);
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
            if (string.IsNullOrWhiteSpace(text))
                return false;

            // ★ 2026-12-13：用户要求说话别带括号 —— 所有出口最后再清一次。
            text = SwaetVoiceGate.StripBrackets(text);

            if (string.IsNullOrWhiteSpace(text))
                return false;

            bool sidebarOpen = SwaetPlugin.Instance.Sidebar?.IsOpen == true;

            // 气泡关掉时，主侧边栏仍然可以聊天。
            if (!config.BubbleEnabled && !sidebarOpen)
                return false;

            // 她不在画面上时：不开气泡；但侧边栏开着的话，回复还是要进侧边栏。
            if (!WantedVisible || !PetShouldShow)
            {
                if (sidebarOpen)
                {
                    recordSaid(text);
                    SwaetPlugin.Instance.Sidebar?.OnSwaetSaid(text);
                    return true;
                }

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
                lastSaidText = text;

                // 主侧边栏开着时只进聊天记录，不再额外弹一个气泡（避免同一句出现两次）。
                if (sidebarOpen)
                {
                    recordSaid(text);
                    SwaetPlugin.Instance.Sidebar?.OnSwaetSaid(text);
                    SetTalking(true);
                    punchScale();
                    return true;
                }

                recordSaid(text);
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

        /// <summary>
        /// 把真正说出口的台词写进同一份 Transcript。
        /// 以前自由立绘只弹气泡、不写记忆，侧边栏历史里就看不到这些句子。
        /// </summary>
        private static void recordSaid(string text)
        {
            var memory = SwaetPlugin.Instance.Memory;

            if (memory == null)
                return;

            string trimmed = text.Trim();
            var last = memory.Transcript.LastOrDefault(m => !m.IsUser && !string.IsNullOrWhiteSpace(m.Content));

            if (last != null
                && last.AtMs > 0
                && DateTimeOffset.Now.ToUnixTimeMilliseconds() - last.AtMs <= 3000
                && string.Equals(last.Content, trimmed, StringComparison.Ordinal))
            {
                return;
            }

            memory.AddSwaet(trimmed);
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

            // ★ 2026-11-21：用身体网格判「点在她身上」，不再用整张透明图的矩形。
            bool onPet = HitPet(e.ScreenSpaceMousePosition);

            // Q 弹：鼠标碰到她就变大（先判这个，再处理拖动）
            updateHoverScale(onPet, e.ScreenSpaceMousePosition);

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
                // v0.5：点她 = 打开主侧边栏；已经开着就把光标送回输入框。
                var sidebar = SwaetPlugin.Instance.Sidebar;

                if (sidebar?.IsOpen == true)
                {
                    SwaetLog.Log("单击立绘 → 聚焦侧边栏输入框");
                    sidebar.FocusInput();
                }
                else
                {
                    SwaetLog.Log("单击立绘 → 打开主侧边栏");
                    sidebar?.Open();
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
