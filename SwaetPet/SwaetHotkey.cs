using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Game.Database;
using osu.Game.Input.Bindings;
using osu.Game.Rulesets;
using osuTK.Input;

namespace SwaetPet
{
    /// <summary>
    /// 插件自己的按键动作。v0.5 起只保留 <see cref="SwaetAction.ToggleSettings"/>：
    /// 它仍会出现在 lazer 的「设置 → 按键设置 → swaet」里（只有这一条），
    /// 侧边栏的「快捷键」分类也会显示当前键并提供跳转。
    ///
    /// ⚠️ 枚举的数值就是写进 realm 的 ActionInt，**一旦发布就不能改顺序或数值**，
    /// 否则老玩家的按键绑定会整体错位。
    /// </summary>
    public enum SwaetAction
    {
        [System.ComponentModel.Description("打开 / 收起 swaet 侧边栏")]
        ToggleSettings = 0,

        // ⚠️ 数值 1 是**已删除**的「打开 / 关闭对话」。
        //    这个空位永远不要复用：老玩家的 realm 里可能还留着 ActionInt=1 的记录。
        // [已废弃] ToggleChat = 1,

        // v0.5 起只保留 ToggleSettings 一个默认动作。
        // 下面三个数值保留是为了旧 realm 记录能按原 ID 清理，不再注册默认键。
        [System.ComponentModel.Description("（旧）swaet 立绘显示")]
        TogglePet = 2,

        [System.ComponentModel.Description("（旧）swaet 静音")]
        ToggleMute = 3,

        [System.ComponentModel.Description("（旧）swaet 摸头")]
        HeadPat = 4,

        [System.ComponentModel.Description("（旧）swaet 换装")]
        CycleOutfit = 5,
    }

    /// <summary>
    /// 全局热键容器。走 lazer 原生的一条龙：
    ///   1. <see cref="SwaetRuleset.GetDefaultKeyBindings"/> 提供默认键；
    ///   2. 游戏启动时 <c>RealmKeyBindingStore.Register()</c> 把默认键写进 realm（RulesetName = "swaet"）；
    ///   3. 「按键设置 → swaet」里的改动写回同一批 realm 记录；
    ///   4. 本容器（DatabasedKeyBindingContainer）订阅 realm 变化，实时套用新键。
    ///
    /// 触发有两条路径：
    ///   • 正常路径：容器的 KeyDown 派发（绝大多数组合键走这条）；
    ///   • 兜底路径：每帧读 <see cref="InputManager.CurrentState"/> 里的**真实物理按键状态**做边沿检测。
    ///
    /// 为什么要兜底：只要我们的容器排在某个更靠前的容器后面，
    /// 那个容器就可能先吃掉修饰键的 KeyDown，导致容器内部累积不出完整的组合键。
    /// 轮询不看事件、只看当前按住的键，所以能补上这种漏。
    /// 两条路径用 250ms 去重，不会重复触发。
    ///
    /// ⚠️ 轮询也救不了的情况：键**根本没有进到 lazer**（比如这台机器上的 Ctrl+Shift+C，
    ///    <c>CurrentState</c> 里只剩 Ctrl/Shift）。那种情况下任何插件都拿不到，
    ///    详见 SwaetRuleset.GetDefaultKeyBindings 的说明。
    /// </summary>
    public partial class SwaetHotkeyContainer : DatabasedKeyBindingContainer<SwaetAction>, IHandleGlobalKeyboardInput
    {
        private readonly SwaetHotkeyHandler handler;

        /// <summary>上一帧各个绑定的按下状态，用来做边沿检测。</summary>
        private readonly Dictionary<IKeyBinding, bool> lastPressed = new();

        /// <param name="ruleset">必须传我们的 RulesetInfo：绑定是按 RulesetName 存的。</param>
        public SwaetHotkeyContainer(RulesetInfo ruleset)
            : base(ruleset, 0, SimultaneousBindingMode.All, KeyCombinationMatchingMode.Modifiers)
        {
            RelativeSizeAxes = Axes.Both;

            // ⚠️ 不能设 Alpha = 0：不可见控件收不到输入，也拿不到 Scheduler（已实测）
            Add(handler = new SwaetHotkeyHandler(this));
        }

        /// <summary>优先处理：lazer 的全局动作很多，排在它们前面才能稳定接住侧边栏键。</summary>
        protected override bool Prioritised => true;

        /// <summary>
        /// 全局 ESC：侧边栏（含设置 / 搜索框焦点）开着时先收起它，
        /// 不要再让游戏同时弹暂停菜单。离开侧边栏时完全不干预 ESC。
        /// </summary>
        protected override bool OnKeyDown(KeyDownEvent e)
        {
            if (e.Key == Key.Escape && SwaetPlugin.Instance.Sidebar?.IsOpen == true)
            {
                SwaetLog.Log("ESC（全局热键层）→ 收起侧边栏");
                SwaetPlugin.Instance.Sidebar.Close();
                return true;
            }

            return base.OnKeyDown(e);
        }

        /// <summary>当前真正生效的绑定（realm 里改过键就是改后的）。</summary>
        public IEnumerable<IKeyBinding> EffectiveBindings => KeyBindings ?? DefaultKeyBindings;

        protected override void LoadComplete()
        {
            base.LoadComplete();

            try
            {
                var list = EffectiveBindings.ToList();
                SwaetLog.Log($"热键容器就绪，生效绑定 {list.Count} 条：" +
                             string.Join("，", list.Select(b => $"{b.KeyCombination}=>{b.Action}")));
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "打印热键绑定失败（已忽略）");
            }
        }

        /// <summary>
        /// ⚠️ 必须自己重写：lazer 默认的 <c>DatabasedKeyBindingContainer.ReloadMappings</c>
        /// 只要 realm 里**有任何一条**本规则集的记录，就会**整个丢弃默认值** ——
        /// 于是只要某个动作的记录被清掉（比如我们迁移旧快捷键时删掉了对话键那条），
        /// 那个动作就彻底没有绑定了（实测踩到）。
        ///
        /// 这里改成**按动作合并**：realm 里有记录的动作用玩家的记录，没有的回落到默认键。
        /// </summary>
        protected override void ReloadMappings(System.Linq.IQueryable<osu.Game.Input.Bindings.RealmKeyBinding> realmKeyBindings)
        {
            try
            {
                var defaults = DefaultKeyBindings.ToList();

                // Detach()：把 realm 托管对象脱壳成普通对象，之后随便读
                var custom = realmKeyBindings.AsEnumerable().Detach().ToList();

                var merged = new List<IKeyBinding>();

                foreach (var group in defaults.GroupBy(b => (int)b.Action))
                {
                    var userRows = custom.Where(b => b.ActionInt == group.Key)
                                         .GroupBy(b => b.KeyCombinationString)
                                         .Select(g => g.First())
                                         .Cast<IKeyBinding>()
                                         .ToList();

                    if (userRows.Count > 0)
                        merged.AddRange(userRows);
                    else
                        merged.AddRange(group.Cast<IKeyBinding>());
                }

                KeyBindings = merged;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "读取按键绑定失败，改用默认键");
                KeyBindings = DefaultKeyBindings;
            }
        }

        protected override void Update()
        {
            base.Update();

            // ⚠️ 这里**绝对不能**跟 config.Enabled（「启用桌宠」总开关）联动！
            //    快捷键里有一个就是「显示 / 隐藏立绘」，也就是它会把总开关关掉；
            //    如果处理器的 Enabled 跟着总开关走，那么一关掉立绘，
            //    **所有快捷键（包括把它开回来的那个）就全死了** —— 用户再也按不回来。
            //    （实测踩到过：Ctrl+Shift+H 关掉之后，Ctrl+Shift+H 按了没反应。）
            handler.Enabled = true;

            pollPhysicalKeys();
        }

        /// <summary>
        /// 兜底：每帧看一遍真实按下的物理键，命中绑定就触发。
        /// 这样即使 KeyDown 事件被 lazer 更靠前的容器吃掉（Ctrl+Shift+C 就是），也照样生效。
        /// </summary>
        private void pollPhysicalKeys()
        {
            if (!handler.Enabled)
                return;

            try
            {
                var inputManager = GetContainingInputManager();

                if (inputManager == null)
                    return;

                var state = inputManager.CurrentState;
                var pressed = KeyCombination.FromInputState(state);

                foreach (var binding in EffectiveBindings)
                {
                    bool down = binding.KeyCombination.IsPressed(pressed, state, KeyCombinationMatchingMode.Modifiers);

                    lastPressed.TryGetValue(binding, out bool was);
                    lastPressed[binding] = down;

                    if (down && !was)
                        handler.TryFire(binding.GetAction<SwaetAction>());
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "轮询热键失败（已忽略）");
            }
        }
    }

    /// <summary>
    /// 热键实际执行者。必须是容器的子控件：KeyBindingContainer 只会把按键派发到子树里。
    /// </summary>
    public partial class SwaetHotkeyHandler : CompositeDrawable, IKeyBindingHandler<SwaetAction>
    {
        private readonly SwaetHotkeyContainer owner;

        /// <summary>每个动作上次触发的时间，用来给「事件路径 + 轮询路径」去重。</summary>
        private readonly Dictionary<SwaetAction, double> lastFired = new();

        /// <summary>两条路径可能在极短时间里都命中，这个窗口内同一个动作只触发一次。</summary>
        private const double dedupe_ms = 250;

        public bool Enabled { get; set; } = true;

        public SwaetHotkeyHandler(SwaetHotkeyContainer owner)
        {
            this.owner = owner;
            RelativeSizeAxes = Axes.Both;
        }

        /// <summary>
        /// ⚠️ 必须声明！KeyBindingContainer 派发按键时会先构建自己的输入队列
        /// （<c>BuildNonPositionalInputQueue(queue, allowBlocking: false)</c>），
        /// 而 Drawable 只有在 <c>HandleNonPositionalInput == true</c> 时才会被放进去。
        /// 少了这一行 → 匹配上了也没有派发目标 → 容器返回 false → 键就让给了别的容器。
        /// （这个坑花了整整一轮实测才定位到。）
        /// </summary>
        public override bool HandleNonPositionalInput => true;

        public bool OnPressed(KeyBindingPressEvent<SwaetAction> e)
        {
            if (!Enabled)
                return false;

            return TryFire(e.Action);
        }

        public void OnReleased(KeyBindingReleaseEvent<SwaetAction> e)
        {
        }

        /// <summary>触发一个动作；去重后返回是否真的执行了。</summary>
        public bool TryFire(SwaetAction action)
        {
            if (!Enabled)
                return false;

            try
            {
                if (lastFired.TryGetValue(action, out double last) && Time.Current - last < dedupe_ms)
                    return false;

                lastFired[action] = Time.Current;

                switch (action)
                {
                    case SwaetAction.ToggleSettings:
                        SwaetLog.Log("热键：打开 / 收起侧边栏");
                        SwaetPlugin.Instance.Sidebar?.Toggle();
                        return true;
                }
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "处理热键时出错（已忽略）");
            }

            return false;
        }
    }
}
