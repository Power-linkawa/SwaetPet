using System;
using System.Linq;
using System.Reflection;
using osu.Game;
using osu.Game.Rulesets;

namespace SwaetPet
{
    /// <summary>
    /// 防止误切模式。
    ///
    /// 背景：本插件必须提供 Ruleset，lazer 就会在工具栏给它一个模式按钮。
    /// 用户点按钮边缘时会真的切到「swaet」模式 —— 那个模式只是个空壳，
    /// 会卡在"没有选择谱面"的选歌界面（实测踩到）。
    ///
    /// 这里会持续检查：一旦当前模式**连续 3 帧**都是 swaet，就立刻切回上一个模式。
    /// （要连续几帧是为了过滤启动瞬间的抖动 —— 实测每次开机约 30 秒时 lazer 会自己
    ///   把模式恢复成上次选中的那个，会短暂地变成 swaet，那不是用户误点。）
    /// 全程反射 + 兜底，找不到成员也只是不生效，不会崩。
    /// </summary>
    public class RulesetGuard
    {
        private readonly OsuGame game;
        private object? rulesetBindable;

        private string? lastGoodShortName;
        private bool warned;

        /// <summary>连续多少帧检测到 swaet 模式（用来过滤启动瞬间的抖动）。</summary>
        private int swaetFrames;

        /// <summary>v0.5：即便仍有边缘点击漏到模式按钮，也只闪 2~3 帧并立刻回到原模式。</summary>
        private const int swaet_frames_before_restore = 3;

        public RulesetGuard(OsuGame game)
        {
            this.game = game;
            rulesetBindable = FindRulesetBindable();
        }

        public bool Available => rulesetBindable != null;

        public void Update()
        {
            try
            {
                if (rulesetBindable == null)
                {
                    rulesetBindable = FindRulesetBindable();

                    if (rulesetBindable == null)
                    {
                        if (!warned)
                        {
                            warned = true;
                            SwaetLog.Warn("没找到游戏当前的模式绑定，误切模式保护未启用");
                        }
                        return;
                    }
                }

                object? current = Get(current: null, rulesetBindable, "Value");
                string shortName = GetString(current, "ShortName");

                if (string.IsNullOrEmpty(shortName))
                    return;

                if (shortName == "swaet")
                {
                    // ⚠️ 要连续这么多帧都是 swaet 才动手：
                    // 启动瞬间模式绑定会有短暂抖动（实测开机 30 秒时误报过一次，
                    // 结果把设置界面自己顶开了）。真正的误点会一直保持，所以不受影响。
                    swaetFrames++;

                    if (swaetFrames < swaet_frames_before_restore)
                        return;

                    swaetFrames = 0;

                    // 切到空壳模式了 —— 立刻切回去，并保证侧边栏是开着的
                    // （正常点击已经由 SwaetIcon 的扩大命中区接住；这里只兜底漏网事件）。
                    SwaetLog.Log($"检测到误切到 swaet 模式，自动切回 {lastGoodShortName ?? "mania"}");

                    SwaetPlugin.Instance.Sidebar?.Open();

                    if (!string.IsNullOrEmpty(lastGoodShortName))
                        SetRuleset(lastGoodShortName!);
                }
                else
                {
                    swaetFrames = 0;
                    lastGoodShortName = shortName;
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "误切模式保护出错（已忽略）");
                rulesetBindable = null;
            }
        }

        private void SetRuleset(string shortName)
        {
            try
            {
                object? info = null;

                // 从游戏已加载的模式列表里找到目标模式
                var store = SwaetPlugin.Instance.RulesetStore;
                if (store != null)
                {
                    foreach (string memberName in new[] { "AvailableRulesets", "Rulesets" })
                    {
                        var storeType = store.GetType();
                        object? value;

                        var prop = storeType.GetProperty(memberName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        if (prop != null)
                            value = prop.GetValue(store);
                        else
                            value = storeType.GetField(memberName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(store);

                        if (value is System.Collections.IEnumerable list and not string)
                        {
                            foreach (object? item in list)
                            {
                                if (GetString(item, "ShortName") == shortName)
                                {
                                    info = item;
                                    break;
                                }
                            }
                        }

                        if (info != null)
                            break;
                    }
                }

                if (info == null)
                {
                    SwaetLog.Warn($"切回模式失败：模式列表里找不到 {shortName}");
                    return;
                }

                if (rulesetBindable is osu.Framework.Bindables.Bindable<RulesetInfo> typed)
                {
                    typed.Value = (RulesetInfo)info;
                    SwaetLog.Log($"已切回模式：{shortName} ✓");
                }
                else
                {
                    var valueProp = rulesetBindable!.GetType().GetProperty("Value", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (valueProp is { CanWrite: true })
                    {
                        valueProp.SetValue(rulesetBindable, info);
                        SwaetLog.Log($"已切回模式：{shortName} ✓");
                    }
                    else
                    {
                        SwaetLog.Warn("切回模式失败：绑定不可写");
                    }
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, $"切回模式 {shortName} 失败");
            }
        }

        private static string GetString(object? target, string name)
        {
            if (target == null)
                return "";

            try
            {
                var t = target.GetType();
                var p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (p != null)
                    return p.GetValue(target)?.ToString() ?? "";

                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (f != null)
                    return f.GetValue(target)?.ToString() ?? "";
            }
            catch
            {
            }

            return "";
        }

        private static object? Get(object? current, object target, string name)
        {
            try
            {
                var t = target.GetType();
                var p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (p != null)
                    return p.GetValue(target);

                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (f != null)
                    return f.GetValue(target);
            }
            catch
            {
            }

            return null;
        }

        /// <summary>在 OsuGame / OsuGameBase 上找当前模式的绑定（Bindable&lt;RulesetInfo&gt;）。</summary>
        private object? FindRulesetBindable()
        {
            try
            {
                for (Type? t = game.GetType(); t != null; t = t.BaseType)
                {
                    foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (f.Name != "Ruleset")
                            continue;

                        object? v = f.GetValue(game);
                        if (v != null)
                        {
                            SwaetLog.Log($"找到模式绑定（字段）：{t.Name}.{f.Name} : {f.FieldType.Name}");
                            return v;
                        }
                    }

                    foreach (var p in t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (p.Name != "Ruleset" || p.GetIndexParameters().Length > 0)
                            continue;

                        object? v = p.GetValue(game);
                        if (v != null)
                        {
                            SwaetLog.Log($"找到模式绑定（属性）：{t.Name}.{p.Name} : {p.PropertyType.Name}");
                            return v;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "查找模式绑定失败");
            }

            return null;
        }
    }
}
