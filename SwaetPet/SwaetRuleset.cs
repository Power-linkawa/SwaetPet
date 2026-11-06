using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Platform;
using osu.Game;
using osu.Game.Beatmaps;
using osu.Game.Graphics;
using osu.Game.Overlays.Settings;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Difficulty.Preprocessing;
using osu.Game.Rulesets.Difficulty.Skills;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Objects.Drawables;
using osuTK;
using osu.Game.Rulesets.UI;

namespace SwaetPet
{
    /// <summary>
    /// 本插件对外的「外壳」。lazer 只认 Ruleset，所以我们必须提供一个。
    ///
    /// 关键点：CreateIcon() 返回的控件会被放进游戏树里，
    /// osu.Framework 的依赖注入会把 OsuGame 实例送进来 ——
    /// 我们就借这个时机把桌宠图层挂到整个游戏上（第三方 lazer 插件的标准做法）。
    /// </summary>
    public partial class SwaetRuleset : Ruleset
    {
        /// <summary>
        /// ⚠️ 这个名字会出现在**设置侧栏**（「游戏」下面的那一项）和工具栏提示里，
        /// 所以保持简短 —— 太长会被侧栏截断。详细说明写在 <c>说明.md</c> 里。
        /// 注意 realm 里的 RulesetInfo.Name 是首次注册时写下的，改了这里要配合
        /// <c>SwaetPlugin.migrateRulesetDisplayName()</c> 一起迁移。
        /// </summary>
        public override string Description => "swaet 桌宠";

        /// <summary>
        /// ⚠️ 这个值会被 lazer 存进 realm 数据库当主键，**一旦设定就不能改**！
        /// 改了会抛 "Once set, primary key properties may not be modified"，规则集直接加载失败。
        /// </summary>
        public override string ShortName => "swaet";

        /// <summary>
        /// 必须和被加载的 lazer 版本一致，否则 lazer 会拒绝加载本插件。
        /// 这个值取自本机 osu.Game.dll 里的 CURRENT_RULESET_API_VERSION；
        /// lazer 大版本更新后若这里不匹配，把新值填进来重新编译即可。
        /// </summary>
        public override string RulesetAPIVersionSupported => "2026.818.0";

        public override Drawable CreateIcon() => new SwaetIcon();

        // v0.5 起不再向 lazer 原生设置界面注册任何 swaet 功能页。
        // 原生设置里只保留按键设置中的「打开 / 收起侧边栏」一条 —— 其余设置全部在侧边栏内。
        public override RulesetSettingsSubsection? CreateSettings() => null;

        public override IEnumerable<Mod> GetModsFor(ModType type) => Array.Empty<Mod>();

        /// <summary>
        /// 插件的默认快捷键。lazer 启动时会把它们写进 realm（RulesetName = "swaet"），
        /// 之后玩家改的键也存回同一批记录。v0.5 只保留一条：
        ///   • lazer 的「设置 → 按键设置 → swaet」；
        ///   • 侧边栏「快捷键」分类里能看到当前键，并跳到上面那个原生页面修改。
        ///
        /// ⚠️ 为什么要避开 C / X / F：
        ///   实测这台机器上 Ctrl+Shift+C 里的 <c>C</c> **根本进不了 lazer 的输入状态**
        ///   （<c>InputManager.CurrentState.Keyboard</c> 里只剩 Ctrl / Shift），
        ///   说明它在 OS / 输入法层面就被截走了，任何插件都拿不到，逐帧轮询也救不回来。
        ///   Ctrl+Shift+X 同样收不到；<b>Ctrl+Shift+F 也不行 —— 微软拼音用它切换简/繁</b>。
        ///
        /// ⚠️ v0.5 默认改成 Ctrl+Shift+J，不再用 Ctrl+Shift+S：
        ///   lazer 把 Ctrl+Shift+S 默认绑给「皮肤编辑器」，在某些界面（实测进皮肤编辑器后）
        ///   我们的容器抢不到，按快捷键反而打开编辑器。J 没有系统 / 输入法 / lazer 冲突。
        ///   旧版 S 会在启动时自动迁到 J（只改恰好还是旧默认值的那条）。
        /// </summary>
        public override IEnumerable<KeyBinding> GetDefaultKeyBindings(int variant = 0)
        {
            // 编辑器变体（int.MaxValue）不要生成默认键：这个动作只用于侧边栏，
            // 编辑器里不需要。否则 lazer 每次启动都会重新补一条 Variant=2147483647 的记录，
            // 原生按键页虽然能显示玩法键，但 realm 里会反复出现一条永远用不到的重复项。
            if (variant != 0)
                yield break;

            // v0.5 起原生按键设置里**只保留这一个** swaet 动作：
            // 打开 / 收起主侧边栏。其它动作都在侧边栏的二级设置里，不再占键位。
            yield return new KeyBinding(
                new KeyCombination(InputKey.Control, InputKey.Shift, InputKey.J),
                SwaetAction.ToggleSettings);
        }

        public override DrawableRuleset CreateDrawableRulesetWith(IBeatmap beatmap, IReadOnlyList<Mod>? mods)
            => new SwaetDummyDrawableRuleset(this, beatmap, mods);

        public override IBeatmapConverter CreateBeatmapConverter(IBeatmap beatmap)
            => new SwaetDummyConverter(beatmap, this);

        public override DifficultyCalculator CreateDifficultyCalculator(IWorkingBeatmap beatmap)
            => new SwaetDummyDifficultyCalculator(RulesetInfo, beatmap);

        /// <summary>
        /// 规则集图标：一颗白色爱心，和另外四个规则集图标（osu! / taiko / catch / mania）同一个风格。
        /// 它同时是插件挂载的入口 —— 这个控件会被放进游戏树，依赖注入会把 OsuGame 送进来。
        /// </summary>
        public partial class SwaetIcon : CompositeDrawable
        {
            public SwaetIcon()
            {
                // ⚠️ 千万不要设 Alpha = 0！
                // osu.Framework 里 IsPresent 要求 Alpha > 0，不可见的控件既不会收到 Update()，
                // 也不会执行排进它 Scheduler 的任务 —— 挂载会被静默丢掉（已实测验证）。
                Size = new osuTK.Vector2(20);
            }

            [BackgroundDependencyLoader(permitNulls: true)]
            private void load(OsuGame? game, Storage? storage, GameHost? host, osu.Game.Rulesets.RulesetStore? rulesets,
                              osu.Game.Overlays.SettingsOverlay? settingsOverlay,
                              osu.Game.Online.LocalUserStatisticsProvider? statistics,
                              osu.Game.Online.API.IAPIProvider? api,
                              osu.Framework.Bindables.IBindable<RulesetInfo>? currentRuleset,
                              osu.Game.Input.Bindings.GlobalActionContainer? globalActions,
                              osu.Game.Database.RealmAccess? realm)
            {
                // 爱心图标。SpriteIcon 默认就是白色（不设 Colour 即白色），
                // 尺寸显式给 20 保持和原来的占位一致。
                InternalChild = new SpriteIcon
                {
                    Icon = OsuIcon.Heart,
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Size = new osuTK.Vector2(20),
                };

                if (game == null || storage == null)
                {
                    SwaetLog.Error("注入失败：拿不到 OsuGame / Storage");
                    return;
                }

                SwaetLog.Log("图标已进入游戏树，开始注入");
                SwaetPlugin.Instance.Initialise(game, storage, rulesets, settingsOverlay, statistics, api, currentRuleset?.Value, globalActions, realm);

                // 注意：这里（加载线程）不能直接挂载 —— 会抛
                // InvalidThreadForMutationException: Cannot mutate the InternalChildren on a Loaded Drawable
                // 真正的挂载放在下面的 Update()（更新线程）里做。
            }

            private bool? interactive;
            private bool modeLogged;
            private Drawable? toolbarHitHost;

            private bool isInsideSettingsSidebar()
            {
                Drawable? d = this;

                while (d != null)
                {
                    if (d is osu.Game.Overlays.Settings.SettingsSection)
                        return true;

                    if (d is osu.Game.Overlays.SettingsOverlay)
                        return true;

                    d = d.Parent;
                }

                return false;
            }

            /// <summary>
            /// 找到顶部模式栏的宿主按钮（ToolbarRulesetTabButton）。
            ///
            /// 只靠图标自己的 20x20 判定，点爱心边缘会落到外层 <c>RulesetButton</c> 上，
            /// 于是既开了侧边栏、又把模式切到了空壳 swaet。这里把命中区扩到整个按钮，
            /// 让爱心四周的点击也由本图标接住并 <c>return true</c>，外层就不会再触发切模式。
            /// </summary>
            private void findToolbarHost()
            {
                Drawable? d = Parent;

                while (d != null)
                {
                    if (d.GetType().FullName == "osu.Game.Overlays.Toolbar.ToolbarRulesetTabButton")
                    {
                        toolbarHitHost = d;
                        return;
                    }

                    d = d.Parent;
                }
            }

            private void decideMode()
            {
                try
                {
                    interactive = !isInsideSettingsSidebar();

                    if (modeLogged)
                        return;

                    modeLogged = true;
                    SwaetLog.Log(interactive.Value
                        ? "图标：工具栏模式（可点：开关侧边栏 + 悬停放大）"
                        : "图标：设置侧栏模式（不可交互）");
                }
                catch (Exception e)
                {
                    interactive = true;
                    SwaetLog.Warn(e, "判断图标位置失败（按可点处理）");
                }
            }

            public override bool HandlePositionalInput => interactive != false;

            /// <summary>
            /// 顶部模式栏里，把命中区扩大到整个 40x40 模式按钮。
            /// 这是「点爱心任何部位都只开侧边栏、不切模式」的关键。
            /// </summary>
            public override bool ReceivePositionalInputAt(Vector2 screenSpacePos)
            {
                if (toolbarHitHost != null)
                {
                    var q = toolbarHitHost.ScreenSpaceDrawQuad;

                    if (screenSpacePos.X >= q.TopLeft.X && screenSpacePos.X <= q.BottomRight.X &&
                        screenSpacePos.Y >= q.TopLeft.Y && screenSpacePos.Y <= q.BottomRight.Y)
                        return true;
                }

                return base.ReceivePositionalInputAt(screenSpacePos);
            }

            /// <summary>点工具栏上的这个图标 = 打开/关闭主侧边栏（绝不切换模式）。</summary>
            protected override bool OnClick(osu.Framework.Input.Events.ClickEvent e)
            {
                if (interactive == false)
                    return false;

                SwaetLog.Log($"爱心被点击（屏幕 {e.ScreenSpaceMousePosition}）→ 开关主侧边栏");
                SwaetPlugin.Instance.Sidebar?.Toggle();
                return true;
            }

            protected override bool OnHover(osu.Framework.Input.Events.HoverEvent e)
            {
                if (interactive == false)
                    return false;

                this.ScaleTo(1.2f, 120, Easing.OutQuint);
                return true;
            }

            protected override void OnHoverLost(osu.Framework.Input.Events.HoverLostEvent e)
            {
                if (interactive != false)
                    this.ScaleTo(1f, 200, Easing.OutQuint);

                base.OnHoverLost(e);
            }

            // 在更新线程里完成挂载：即使这个图标实例之后被回收，
            // 其它存活图标也会继续调用，直到挂载成功。
            protected override void Update()
            {
                base.Update();

                if (toolbarHitHost == null)
                    findToolbarHost();

                // 父链挂好之后再判定「我是工具栏那个还是设置侧栏那个」（只判一次）
                if (interactive == null && Parent != null)
                    decideMode();

                if (!SwaetPlugin.Instance.Mounted)
                    SwaetPlugin.Instance.TryMount();
            }
        }
    }

    /// <summary>占位用：万一有人在模式列表里选中了 swaet，也不要让游戏崩掉。</summary>
    public partial class SwaetDummyDrawableRuleset : DrawableRuleset<SwaetHitObject>
    {
        public SwaetDummyDrawableRuleset(Ruleset ruleset, IBeatmap beatmap, IReadOnlyList<Mod>? mods)
            : base(ruleset, beatmap, mods)
        {
        }

        protected override Playfield CreatePlayfield() => new SwaetDummyPlayfield();

        protected override PassThroughInputManager CreateInputManager() => new PassThroughInputManager();

        public override PlayfieldAdjustmentContainer CreatePlayfieldAdjustmentContainer()
            => new PlayfieldAdjustmentContainer();

        // 本模式不会产生任何 note（转换器返回空列表），所以这里永远不该被调用
        public override DrawableHitObject<SwaetHitObject> CreateDrawableRepresentation(SwaetHitObject hitObject)
            => throw new NotSupportedException("swaet 模式不提供可玩谱面");
    }

    public partial class SwaetHitObject : HitObject
    {
    }

    public partial class SwaetDummyPlayfield : Playfield
    {
    }

    public class SwaetDummyConverter : BeatmapConverter<SwaetHitObject>
    {
        public SwaetDummyConverter(IBeatmap beatmap, Ruleset ruleset)
            : base(beatmap, ruleset)
        {
        }

        public override bool CanConvert() => true;

        protected override IEnumerable<SwaetHitObject> ConvertHitObject(HitObject original, IBeatmap beatmap, System.Threading.CancellationToken cancellationToken)
            => Array.Empty<SwaetHitObject>();
    }

    public class SwaetDummyDifficultyCalculator : DifficultyCalculator
    {
        public SwaetDummyDifficultyCalculator(IRulesetInfo ruleset, IWorkingBeatmap beatmap)
            : base(ruleset, beatmap)
        {
        }

        protected override IEnumerable<DifficultyHitObject> CreateDifficultyHitObjects(IBeatmap beatmap, Mod[] mods)
            => Array.Empty<DifficultyHitObject>();

        protected override Skill[] CreateSkills(IBeatmap beatmap, Mod[] mods) => Array.Empty<Skill>();

        protected override DifficultyAttributes CreateDifficultyAttributes(IBeatmap beatmap, Mod[] mods, Skill[] skills)
            => new DifficultyAttributes(mods, beatmap.BeatmapInfo.StarRating);
    }
}
