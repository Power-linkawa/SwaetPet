using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Localisation;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Overlays.Settings;

namespace SwaetPet
{
    /// <summary>
    /// 设置控件工厂。v0.5 的原生 <c>SettingsSubsection</c> 全部删掉，
    /// 只保留这套「读写配置 → 立刻应用 + 防抖保存」的绑定逻辑，
    /// 由 <see cref="SwaetSettingsSidebar"/> 按自己的分类重新排版。
    /// </summary>
    internal static class SwaetSettingsUi
    {
        private static readonly List<Action> refreshers = new();

        private const float row_gap = 7;

        private static SettingsItemV2 spaced(SettingsItemV2 item, float factor = 1)
        {
            item.Margin = new MarginPadding { Bottom = row_gap * factor };
            return item;
        }

        public static SwaetConfig Config => SwaetPlugin.Instance.Config!;

        public static void Register(Action refresh) => refreshers.Add(refresh);

        public static void RefreshAll()
        {
            foreach (var r in refreshers)
            {
                try
                {
                    r();
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, "刷新设置项失败（已忽略）");
                }
            }
        }

        public static void Apply()
        {
            SwaetPlugin.Instance.Brain?.Reload();
            SwaetPlugin.Instance.NotifyConfigChanged();
            RefreshAll();
        }

        private static Bindable<T> track<T>(Bindable<T> bindable, Func<T> get, Action<T> set)
        {
            bool updating = false;

            bindable.BindValueChanged(v =>
            {
                if (updating)
                    return;

                set(v.NewValue);
                Apply();
            });

            Register(() =>
            {
                updating = true;
                try
                {
                    bindable.Value = get();
                }
                finally
                {
                    updating = false;
                }
            });

            return bindable;
        }

        /// <summary>
        /// 只有真的写了提示才给 HintText 一个非空值。空字符串同样会让
        /// FormFieldCaption 生成右侧的「?」图标，看起来像每个选项都有说明。
        /// </summary>
        private static LocalisableString hintOf(string? hint)
        {
            if (hint is null || hint.Trim().Length == 0)
                return default;

            return hint;
        }

        public static SettingsItemV2 Checkbox(string caption, Func<bool> get, Action<bool> set, string? hint = null, string[]? keywords = null)
        {
            var form = new FormCheckBox
            {
                Caption = caption,
                HintText = hintOf(hint),
                Current = track(new BindableBool(get()), get, set),
            };

            return spaced(new SettingsItemV2(form)
            {
                Keywords = keywords ?? Array.Empty<string>(),
            });
        }

        public static SettingsItemV2 TextBox(string caption, Func<string> get, Action<string> set,
                                             string? hint = null, string placeholder = "", string[]? keywords = null)
        {
            var form = new FormTextBox
            {
                Caption = caption,
                HintText = hintOf(hint),
                PlaceholderText = placeholder,
                Current = track(new Bindable<string>(get() ?? ""), get, set),
            };

            return spaced(new SettingsItemV2(form)
            {
                Keywords = keywords ?? Array.Empty<string>(),
            });
        }

        public static SettingsItemV2 Dropdown(string caption, Func<string> get, Action<string> set,
                                              string[] options, string? hint = null, string[]? keywords = null)
        {
            string current = get() ?? "";

            var items = options.ToList();

            if (!string.IsNullOrWhiteSpace(current) && !items.Contains(current))
                items.Add(current);

            var form = new FormDropdown<string>
            {
                Caption = caption,
                HintText = hintOf(hint),
                Items = items,
                Current = track(new Bindable<string>(current), get, set),
            };

            return spaced(new SettingsItemV2(form)
            {
                Keywords = keywords ?? Array.Empty<string>(),
            });
        }

        public static SettingsItemV2 Slider(string caption, Func<double> get, Action<double> set,
                                            double min, double max, double step,
                                            string? hint = null, string format = "0.##", string[]? keywords = null)
        {
            var bindable = new BindableDouble(get())
            {
                MinValue = min,
                MaxValue = max,
                Precision = step,
            };

            var form = new FormSliderBar<double>
            {
                Caption = caption,
                HintText = hintOf(hint),
                Current = track(bindable, get, set),
                TooltipFormat = v => v.ToString(format),
            };

            return spaced(new SettingsItemV2(form)
            {
                Keywords = keywords ?? Array.Empty<string>(),
            });
        }

        public static SettingsButton Button(string text, Action action, bool danger = false, string[]? keywords = null)
        {
            SettingsButton button = danger
                ? new DangerousSettingsButton { Text = text }
                : new SettingsButton { Text = text };

            button.RelativeSizeAxes = Axes.X;
            button.Margin = new MarginPadding { Top = row_gap / 2, Bottom = row_gap };
            button.Action = () =>
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    SwaetLog.Error(e, "设置面板按钮出错（已忽略）");
                }
            };

            button.Keywords = keywords ?? Array.Empty<string>();
            return button;
        }

        public static SettingsItemV2 ReadOnly(string caption, Func<string> get, string? hint = null, string[]? keywords = null)
        {
            var form = new FormTextBox
            {
                Caption = caption,
                HintText = hintOf(hint),
                ReadOnly = true,
                Current = track(new Bindable<string>(get() ?? ""), get, _ => { }),
            };

            return spaced(new SettingsItemV2(form)
            {
                Keywords = keywords ?? Array.Empty<string>(),
                ShowRevertToDefaultButton = false,
            });
        }
    }
}
